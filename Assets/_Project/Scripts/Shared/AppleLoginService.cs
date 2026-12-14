using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AOT;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;

namespace Spiro.Shared
{
    public class AppleLoginService
    {
        public static AppleLoginService Instance { get; private set; }

        public AppleLoginService()
        {
            Instance = this;
        }

        public async UniTask InitAsync()
        {
        }

        // ── Public API ────────────────────────────────────────────────────────

        public void LinkApple(Action<bool, string> callback)
            => _ = SafeRunAsync(nameof(LinkApple), () => LinkAppleAsync(callback), callback);

        public void LoginApple(Action<bool, string> callback)
            => _ = SafeRunAsync(nameof(LoginApple), () => LoginAppleAsync(callback), callback);

        public void ForceLoginApple(Action<bool, string> callback)
            => _ = SafeRunAsync(nameof(ForceLoginApple), () => ForceLoginAppleAsync(callback), callback);

        public void UnlinkApple(Action<bool> callback)
            => _ = SafeRunAsync(nameof(UnlinkApple), () => UnlinkAppleAsync(callback), callback);

        // No native session to sign out of — ASAuthorizationAppleIDProvider has no
        // such API — this just clears the in-memory cache used by ForceLoginApple.
        public void SignOut()
        {
            _isSigningIn         = false;
            _cachedAppleId       = null;
            _cachedAppleEmail    = null;
            _cachedIdentityToken = null;
        }

        // Ensures a fire-and-forget async call can never silently swallow an exception
        // and leave the caller's callback (and any UI waiting on it) hanging forever.
        // Also reports the exception to Crashlytics — this is a client-only failure (it
        // never reached the server), so FirebaseReporter.ReportApiError's HTTP-failure path
        // wouldn't otherwise see it.
        private async Task SafeRunAsync(string operation, Func<Task> action, Action<bool, string> callback)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[AppleLoginService] Unhandled error: {ex}");
                FirebaseReporter.ReportClientError($"AppleLoginService.{operation}", ex);
                callback?.Invoke(false, ErrorCodes.UnknownError);
            }
        }

        private async Task SafeRunAsync(string operation, Func<Task> action, Action<bool> callback)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[AppleLoginService] Unhandled error: {ex}");
                FirebaseReporter.ReportClientError($"AppleLoginService.{operation}", ex);
                callback?.Invoke(false);
            }
        }

        // ── Async implementations ─────────────────────────────────────────────

        private async Task LinkAppleAsync(Action<bool, string> callback)
        {
#if !UNITY_IOS && !UNITY_EDITOR
            await Task.Yield();
            callback?.Invoke(false, ErrorCodes.AppleNotSupportedOnPlatform);
            return;
#else
            if (UserService.Instance != null && !UserService.Instance.IsAuthenticated())
            {
                if (ServerApiCall.Instance == null) { callback?.Invoke(false, ErrorCodes.UnknownError); return; }
                var regResult = await ServerApiCall.Instance.Register();
                if (!regResult.Success)
                {
                    callback?.Invoke(false, regResult.Error?.Code ?? ErrorCodes.UnknownError);
                    return;
                }
            }

            var (appleId, email, identityToken, fullName, credErr) = await GetAppleCredentials(isSilent: false);
            if (credErr != null) { callback?.Invoke(false, credErr); return; }

            var result = await CallAppleApi<AppleCredentialsResult>("link", appleId, email, identityToken, fullName);
            if (result == null) { callback?.Invoke(false, ErrorCodes.UnknownError); return; }

            if (result.Success && result.Data != null)
            {
                if (result.Data.Code == ErrorCodes.AppleAccountAlreadyLinked)
                {
                    callback?.Invoke(false, ErrorCodes.AppleAccountAlreadyLinked);
                    return;
                }

                UserService.Instance?.SaveAppleCredentials(
                    result.Data.GuestName,
                    result.Data.ClientSecret,
                    result.Data.UserName);
                UserService.Instance?.SaveAppleAuthInfo(appleId, email, identityToken, fullName);
                callback?.Invoke(true, null);
            }
            else
            {
                callback?.Invoke(false, result.Error?.Code);
            }
#endif
        }

        private async Task LoginAppleAsync(Action<bool, string> callback)
        {
#if !UNITY_IOS && !UNITY_EDITOR
            await Task.Yield();
            callback?.Invoke(false, ErrorCodes.AppleNotSupportedOnPlatform);
            return;
#else
            var (appleId, email, identityToken, fullName, credErr) = await GetAppleCredentials(isSilent: false);
            if (credErr != null) { callback?.Invoke(false, credErr); return; }

            var result = await CallAppleApi<AppleCredentialsResult>("login", appleId, email, identityToken, fullName);
            if (result == null) { callback?.Invoke(false, ErrorCodes.UnknownError); return; }

            if (result.Success && result.Data != null)
            {
                if (result.Data.Code == ErrorCodes.AppleAccountAlreadyLinked)
                {
                    // Both link_apple and login_apple_v2 signal "already linked elsewhere"
                    // via HTTP 200 + data.code (never the 409 path Google's link uses) —
                    // surface the same error code so the force-login flow fires unchanged.
                    callback?.Invoke(false, ErrorCodes.AppleAccountAlreadyLinked);
                    return;
                }

                UserService.Instance?.SaveAppleCredentials(
                    result.Data.GuestName,
                    result.Data.ClientSecret,
                    result.Data.UserName);
                UserService.Instance?.SaveAppleAuthInfo(appleId, email, identityToken, fullName);
                if (ServerBackup.Instance != null)
                    await ServerBackup.Instance.LoadFromServerAsync(result.Data.UserName ?? "unknown");
                callback?.Invoke(true, null);
            }
            else
            {
                callback?.Invoke(false, result.Error?.Code);
            }
#endif
        }

        private async Task ForceLoginAppleAsync(Action<bool, string> callback)
        {
#if !UNITY_IOS && !UNITY_EDITOR
            await Task.Yield();
            callback?.Invoke(false, ErrorCodes.AppleNotSupportedOnPlatform);
            return;
#else
            // Unlike Google, Apple has no silent-reauth API at all — ForceLoginApple can
            // only ever succeed by reusing the (appleId, email, identityToken) triple the
            // immediately-preceding LoginApple/LinkApple call just cached (on an "already
            // linked elsewhere" response). If nothing is cached there is no fallback to
            // attempt — fail immediately rather than presenting another interactive sheet
            // unprompted.
            if (string.IsNullOrEmpty(_cachedAppleId) || string.IsNullOrEmpty(_cachedIdentityToken))
            {
                callback?.Invoke(false, ErrorCodes.AppleForceLoginNoCachedCredentials);
                return;
            }

            var appleId       = _cachedAppleId;
            var email         = _cachedAppleEmail;
            var identityToken = _cachedIdentityToken;

            var result = await CallAppleApi<AppleCredentialsResult>("force_login", appleId, email, identityToken);
            if (result == null) { callback?.Invoke(false, ErrorCodes.UnknownError); return; }

            if (result.Success && result.Data != null)
            {
                UserService.Instance?.SaveAppleCredentials(
                    result.Data.GuestName,
                    result.Data.ClientSecret,
                    result.Data.UserName);
                UserService.Instance?.SaveAppleAuthInfo(appleId, email, identityToken);
                if (ServerBackup.Instance != null)
                    await ServerBackup.Instance.LoadFromServerAsync(result.Data.UserName ?? "unknown");
                FirstGiftService.Instance?.MarkGiftGiven();
                callback?.Invoke(true, null);
            }
            else
            {
                callback?.Invoke(false, result.Error?.Code);
            }
#endif
        }

        private async Task UnlinkAppleAsync(Action<bool> callback)
        {
#if !UNITY_IOS && !UNITY_EDITOR
            await Task.Yield();
            callback?.Invoke(false);
            return;
#else
            if (ServerApiCall.Instance == null) { callback?.Invoke(false); return; }

            // No native round-trip needed: the id/email/identityToken saved at
            // login/link/force-login time are reused here, same as UnlinkGoogleAsync.
            var appleId       = UserService.Instance?.GetAppleId();
            var email         = UserService.Instance?.GetAppleEmail();
            var identityToken = UserService.Instance?.GetAppleIdentityToken();

            if (string.IsNullOrEmpty(identityToken) || string.IsNullOrEmpty(appleId))
            {
                LogManager.LogWarning("[AppleLoginService] No stored Apple auth info — cannot unlink.");
                callback?.Invoke(false);
                return;
            }

            var result = await ServerApiCall.Instance
                .AppleApi<AppleMessageResult>("unlink", appleId, email, identityToken);

            if (result.Success)
            {
                UserService.Instance?.SetAppleLinked(false);
                UserService.Instance?.ClearAppleAuthInfo();
            }
            else
            {
                LogManager.LogWarning(
                    $"[AppleLoginService] unlink API failed – code: {result.Error?.Code}, message: {result.Error?.Message}");
            }

            callback?.Invoke(result.Success);
#endif
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private async Task<ApiResponse<T>> CallAppleApi<T>(
            string operation, string appleId, string email, string identityToken, string fullName = null)
        {
            if (ServerApiCall.Instance == null) return null;
            return await ServerApiCall.Instance.AppleApi<T>(operation, appleId, email, identityToken, fullName);
        }

        private const long JwtExpirySafetyMarginSeconds = 60;

        private bool _isSigningIn;
        private string _cachedAppleId;
        private string _cachedAppleEmail;
        private string _cachedIdentityToken;

        private async Task<(string appleId, string email, string identityToken, string fullName, string error)>
            GetAppleCredentials(bool isSilent)
        {
#if UNITY_EDITOR
            await Task.Yield();
            if (!EditorService.HasAppleTestAccount)
            {
                LogManager.LogError(
                    "[AppleLoginService] No editor test Apple account configured. " +
                    "Open Tools ▸ Login ▸ Edit Editor Test Accounts and fill in the Apple Email, Apple ID and Jwt fields, then try again.");
                return (null, null, null, null, ErrorCodes.UnknownError);
            }
            // Cache the triple here too, mirroring the UNITY_IOS branch below — otherwise
            // ForceLoginApple (called after an "already linked elsewhere" response) finds
            // nothing cached and fails before ever reaching the server.
            _cachedAppleId       = EditorService.AppleId;
            _cachedAppleEmail    = EditorService.AppleEmail;
            _cachedIdentityToken = EditorService.SharedJwt;
            return (EditorService.AppleId, EditorService.AppleEmail, EditorService.SharedJwt, null, null);
#elif UNITY_IOS
            // Apple has no SignInSilently() equivalent — _spiro_apple_sign_in always shows
            // the system UI. A "silent" request can only ever be satisfied from the cached
            // triple set by the most recent interactive call; if nothing is cached there is
            // no native fallback to attempt.
            if (isSilent)
            {
                if (!string.IsNullOrEmpty(_cachedAppleId) && !string.IsNullOrEmpty(_cachedIdentityToken))
                    return (_cachedAppleId, _cachedAppleEmail, _cachedIdentityToken, null, null);
                return (null, null, null, null, ErrorCodes.AppleForceLoginNoCachedCredentials);
            }

            if (_isSigningIn) return (null, null, null, null, ErrorCodes.UnknownError);
            _isSigningIn = true;
            try
            {
                // No timeout here on purpose. The only path that reaches the native sheet
                // is the interactive one (isSilent is served from the cache above), and the
                // clock used to start the instant the system UI appeared — so anyone who
                // spent longer than 15s in it (adding a new Apple ID, 2FA, the consent
                // screen) was failed with "Sign-in timed out" and had their perfectly valid
                // credentials discarded. Worse on iOS: AppleSignInPlugin.mm calls
                // UnityPause(true) before performRequests, so the timeout continuation
                // couldn't even run until Unity resumed — the error appeared right as the
                // user came back to the game from a *successful* sign-in.
                //
                // Awaiting the bridge directly can't hang: ASAuthorizationController always
                // resolves through didCompleteWithAuthorization or didCompleteWithError
                // (cancel included), and both invoke the callback.
                var json = await IosAppleSignInBridge.SignInAsync();
                AppleSignInResult parsed;
                try { parsed = JsonConvert.DeserializeObject<AppleSignInResult>(json); }
                catch (Exception ex)
                {
                    LogManager.LogWarning($"[AppleLoginService] Failed to parse native result: {ex.Message}");
                    FirebaseReporter.ReportClientError("AppleLoginService.GetAppleCredentials", ex,
                        new Dictionary<string, string> { { "isSilent", isSilent.ToString() } });
                    return (null, null, null, null, ErrorCodes.UnknownError);
                }

                if (parsed == null || !parsed.Success)
                {
                    LogManager.LogWarning($"[AppleLoginService] Sign-in failed – errorCode: {parsed?.ErrorCode}");
                    return (null, null, null, null, ErrorCodes.UnknownError);
                }

                if (string.IsNullOrEmpty(parsed.UserId) || string.IsNullOrEmpty(parsed.IdentityToken))
                {
                    LogManager.LogWarning("[AppleLoginService] Sign-in returned no userId/identityToken");
                    return (null, null, null, null, ErrorCodes.UnknownError);
                }

                if (JwtUtil.IsStale(parsed.IdentityToken, JwtExpirySafetyMarginSeconds))
                {
                    // No Disconnect()-equivalent retry exists on Apple's side (unlike
                    // Google's observed cached-stale-session bug) — a stale token here is
                    // an edge case, just fail.
                    LogManager.LogWarning("[AppleLoginService] Native SDK returned a stale identityToken.");
                    return (null, null, null, null, ErrorCodes.UnknownError);
                }

                // Apple only returns email/fullName on the FIRST authorization for this
                // Apple ID + app pair — every later call must reuse whatever was cached
                // earlier (this session, or a previous session via UserService) rather
                // than overwrite it with the now-absent value. This must happen here,
                // where the outgoing request body is built, not only when saving the
                // response.
                var email = parsed.Email ?? _cachedAppleEmail ?? UserService.Instance?.GetAppleEmail();
                var fullName = parsed.FullName ?? UserService.Instance?.GetAppleFullName();
                if (!string.IsNullOrEmpty(parsed.Email)) _cachedAppleEmail = parsed.Email;

                _cachedAppleId       = parsed.UserId;
                _cachedIdentityToken = parsed.IdentityToken;

                return (parsed.UserId, email, parsed.IdentityToken, fullName, null);
            }
            finally
            {
                _isSigningIn = false;
            }
#else
            await Task.Yield();
            return (null, null, null, null, ErrorCodes.AppleNotSupportedOnPlatform);
#endif
        }

        private class AppleSignInResult
        {
            [JsonProperty("success")]           public bool   Success           { get; set; }
            [JsonProperty("userId")]            public string UserId            { get; set; }
            [JsonProperty("email")]             public string Email             { get; set; }
            [JsonProperty("fullName")]          public string FullName          { get; set; }
            [JsonProperty("identityToken")]     public string IdentityToken     { get; set; }
            [JsonProperty("authorizationCode")] public string AuthorizationCode { get; set; }
            [JsonProperty("errorCode")]         public string ErrorCode         { get; set; }
        }

#if UNITY_IOS && !UNITY_EDITOR
        // ── Native bridge ─────────────────────────────────────────────────────
        // Mirrors IosFitnessPlugin.cs's DllImport + AOT.MonoPInvokeCallback +
        // static-TaskCompletionSource pattern. No UnitySendMessage — not this
        // project's convention for custom .mm plugins.
        private static class IosAppleSignInBridge
        {
            [System.Runtime.InteropServices.DllImport("__Internal")]
            private static extern void _spiro_apple_sign_in(SignInCallback cb);

            [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
            private delegate void SignInCallback(string json);

            private static TaskCompletionSource<string> _signInTcs;

            [MonoPInvokeCallback(typeof(SignInCallback))]
            private static void OnSignInResult(string json)
            {
                _signInTcs?.TrySetResult(json);
                _signInTcs = null;
            }

            public static Task<string> SignInAsync()
            {
                _signInTcs = new TaskCompletionSource<string>();
                _spiro_apple_sign_in(OnSignInResult);
                return _signInTcs.Task;
            }
        }
#endif
    }
}
