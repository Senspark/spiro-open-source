using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Google;
using UnityEngine;

namespace Spiro.Shared
{
    public class GoogleLoginService
    {
        public static GoogleLoginService Instance { get; private set; }

        private string WebClientId => AppSecrets.GoogleWebClientId;

        public GoogleLoginService()
        {
            Instance = this;
        }

        public async UniTask InitAsync()
        {
        }

        // ── Public API ────────────────────────────────────────────────────────

        public void LinkGoogle(Action<bool, string> callback)
            => _ = SafeRunAsync(nameof(LinkGoogle), () => LinkGoogleAsync(callback), callback);

        public void LoginGoogle(Action<bool, string> callback)
            => _ = SafeRunAsync(nameof(LoginGoogle), () => LoginGoogleAsync(callback), callback);

        public void ForceLoginGoogle(Action<bool, string> callback)
            => _ = SafeRunAsync(nameof(ForceLoginGoogle), () => ForceLoginGoogleAsync(callback), callback);

        public void UnlinkGoogle(Action<bool> callback)
            => _ = SafeRunAsync(nameof(UnlinkGoogle), () => UnlinkGoogleAsync(callback), callback);

        public void SignOut()
        {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            GoogleSignIn.DefaultInstance.SignOut();
#endif
            _isSigningIn    = false;
            _cachedGoogleId = null;
            _cachedEmail    = null;
            _cachedJwt      = null;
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
                LogManager.LogWarning($"[GoogleLoginService] Unhandled error: {ex}");
                FirebaseReporter.ReportClientError($"GoogleLoginService.{operation}", ex);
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
                LogManager.LogWarning($"[GoogleLoginService] Unhandled error: {ex}");
                FirebaseReporter.ReportClientError($"GoogleLoginService.{operation}", ex);
                callback?.Invoke(false);
            }
        }

        // ── Async implementations ─────────────────────────────────────────────

        private async Task LinkGoogleAsync(Action<bool, string> callback)
        {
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

            var (googleId, email, jwt, credErr) = await GetGoogleCredentials(isSilent: false);
            if (credErr != null) { callback?.Invoke(false, credErr); return; }

            var result = await CallGoogleApi<GoogleCredentialsResult>("link", googleId, email, jwt);
            if (result == null) { callback?.Invoke(false, ErrorCodes.UnknownError); return; }

            if (result.Success && result.Data != null)
            {
                UserService.Instance?.SaveGoogleCredentials(
                    result.Data.GuestName,
                    result.Data.ClientSecret,
                    result.Data.UserName);
                UserService.Instance?.SaveGoogleAuthInfo(googleId, email, jwt);
                callback?.Invoke(true, null);
            }
            else
            {
                callback?.Invoke(false, result.Error?.Code);
            }
        }

        private async Task LoginGoogleAsync(Action<bool, string> callback)
        {
            var (googleId, email, jwt, credErr) = await GetGoogleCredentials(isSilent: false);
            if (credErr != null) { callback?.Invoke(false, credErr); return; }

            var result = await CallGoogleApi<GoogleCredentialsResult>("login", googleId, email, jwt);
            if (result == null) { callback?.Invoke(false, ErrorCodes.UnknownError); return; }

            if (result.Success && result.Data != null)
            {
                if (result.Data.Code == ErrorCodes.GoogleAccountAlreadyLinked)
                {
                    // login_google now returns HTTP 200 with data.code set (instead of an
                    // HTTP 409) when the Google account is already linked elsewhere — surface
                    // the same error code the 409 path used to, so the existing force-login
                    // flow in ChooseLoginPopup fires unchanged.
                    callback?.Invoke(false, ErrorCodes.GoogleAccountAlreadyLinked);
                    return;
                }

                UserService.Instance?.SaveGoogleCredentials(
                    result.Data.GuestName,
                    result.Data.ClientSecret,
                    result.Data.UserName);
                UserService.Instance?.SaveGoogleAuthInfo(googleId, email, jwt);
                if (ServerBackup.Instance != null)
                    await ServerBackup.Instance.LoadFromServerAsync(result.Data.UserName ?? "unknown");
                callback?.Invoke(true, null);
            }
            else
            {
                callback?.Invoke(false, result.Error?.Code);
            }
        }

        private async Task ForceLoginGoogleAsync(Action<bool, string> callback)
        {
            // Force-login is only ever invoked right after LoginGoogle/LinkGoogle just
            // obtained a fresh credential triple for this same account (e.g. on a 409
            // "already linked" response) — reuse it instead of asking the native SDK
            // again, which avoids a redundant SignInSilently() call that has been
            // observed to hang indefinitely right after a SignOut()+SignIn() cycle.
            string googleId, email, jwt;
            if (!string.IsNullOrEmpty(_cachedGoogleId) && !string.IsNullOrEmpty(_cachedEmail) && !string.IsNullOrEmpty(_cachedJwt))
            {
                googleId = _cachedGoogleId;
                email    = _cachedEmail;
                jwt      = _cachedJwt;
            }
            else
            {
                string credErr;
                (googleId, email, jwt, credErr) = await GetGoogleCredentials(isSilent: true);
                if (credErr != null) { callback?.Invoke(false, credErr); return; }
            }

            var result = await CallGoogleApi<GoogleCredentialsResult>("force_login", googleId, email, jwt);
            if (result == null) { callback?.Invoke(false, ErrorCodes.UnknownError); return; }

            if (result.Success && result.Data != null)
            {
                UserService.Instance?.SaveGoogleCredentials(
                    result.Data.GuestName,
                    result.Data.ClientSecret,
                    result.Data.UserName);
                UserService.Instance?.SaveGoogleAuthInfo(googleId, email, jwt);
                if (ServerBackup.Instance != null)
                    await ServerBackup.Instance.LoadFromServerAsync(result.Data.UserName ?? "unknown");
                FirstGiftService.Instance?.MarkGiftGiven();
                callback?.Invoke(true, null);
            }
            else
            {
                callback?.Invoke(false, result.Error?.Code);
            }
        }

        private async Task UnlinkGoogleAsync(Action<bool> callback)
        {
            if (ServerApiCall.Instance == null) { callback?.Invoke(false); return; }

            // No fresh Google sign-in needed anymore: the id/email/JWT saved at
            // login/link/force-login time are reused here. The server compares the JWT
            // against the one stored on the account record at link time, so no Google
            // round-trip is required to unlink.
            var googleId = UserService.Instance?.GetGoogleId();
            var email    = UserService.Instance?.GetGoogleEmail();
            var jwt      = UserService.Instance?.GetGoogleJwt();

            LogManager.Log($"[GoogleLoginService] Unlink – stored auth info: " +
                           $"googleId={(string.IsNullOrEmpty(googleId) ? "<empty>" : googleId)}, " +
                           $"email={(string.IsNullOrEmpty(email) ? "<empty>" : email)}, " +
                           $"hasJwt={!string.IsNullOrEmpty(jwt)}, " +
                           $"guestName={(string.IsNullOrEmpty(UserService.Instance?.GetGuestName()) ? "<empty>" : UserService.Instance.GetGuestName())}, " +
                           $"hasClientSecret={!string.IsNullOrEmpty(UserService.Instance?.GetClientSecret())}, " +
                           $"isAuthenticated={UserService.Instance?.IsAuthenticated()}");

            if (string.IsNullOrEmpty(jwt) || string.IsNullOrEmpty(googleId) || string.IsNullOrEmpty(email))
            {
                LogManager.LogWarning("[GoogleLoginService] No stored Google auth info — cannot unlink.");
                callback?.Invoke(false);
                return;
            }

            if (string.IsNullOrEmpty(UserService.Instance?.GetGuestName()) ||
                string.IsNullOrEmpty(UserService.Instance?.GetClientSecret()))
            {
                LogManager.LogWarning(
                    "[GoogleLoginService] Unlink – guestName/clientSecret missing locally; " +
                    "the request will be sent with blank x-username/x-secret headers and the server will likely reject it.");
            }

            var result = await ServerApiCall.Instance
                .GoogleApi<GoogleMessageResult>("unlink", googleId, email, jwt);

            if (!result.Success)
            {
                LogManager.LogWarning(
                    $"[GoogleLoginService] unlink API failed – code: {result.Error?.Code}, message: {result.Error?.Message}");
            }

            UserService.Instance?.SetGoogleLinked(false);
            UserService.Instance?.ClearGoogleAuthInfo();
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            try
            {
                EnsureConfigured();
                GoogleSignIn.DefaultInstance.SignOut();
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[GoogleLoginService] SignOut error during unlink: {ex.Message}");
            }
#endif
            callback?.Invoke(result.Success);
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private async Task<ApiResponse<T>> CallGoogleApi<T>(
            string operation, string googleId, string email, string jwt)
        {
            if (ServerApiCall.Instance == null) return null;
            return await ServerApiCall.Instance.GoogleApi<T>(operation, googleId, email, jwt);
        }

        private void ShowErrorPopup(string message)
        {
            PopupManager.Instance?.ShowNotification("error", message, "google_login_service");
        }

        private const long JwtExpirySafetyMarginSeconds = 60;

        private static bool IsJwtStale(string jwt) => JwtUtil.IsStale(jwt, JwtExpirySafetyMarginSeconds);

        private bool EnsureConfigured()
        {
            var clientId = WebClientId;
            if (string.IsNullOrEmpty(clientId))
            {
                LogManager.LogWarning("[GoogleLoginService] googleWebClientId is not configured in AppSecrets.json.");
                return false;
            }

            if (GoogleSignIn.Configuration == null)
            {
                GoogleSignIn.Configuration = new GoogleSignInConfiguration
                {
                    WebClientId = clientId,
                    RequestIdToken = true,
                    RequestEmail = true,
                    UseGameSignIn = false,
                };
            }
            return true;
        }

        private bool _isSigningIn = false;

        // Only guards SignInSilently(): there is no user in the loop there, so a native
        // hang would freeze the caller forever with nothing to recover it. The
        // interactive SignIn() path deliberately has NO timeout — see GetGoogleCredentials.
        private const int SilentSignInTimeoutMs = 15000;

        private string _cachedGoogleId;
        private string _cachedEmail;
        private string _cachedJwt;

        private async Task<(string googleId, string email, string jwt, string error)>
            GetGoogleCredentials(bool isSilent)
        {
#if UNITY_EDITOR
            await Task.Yield();
            if (!EditorService.HasGoogleTestAccount)
            {
                LogManager.LogError(
                    "[GoogleLoginService] No editor test Google account configured. " +
                    "Open Tools ▸ Login ▸ Edit Editor Test Accounts and fill in the Google Email, Google ID and Jwt fields, then try again.");
                return (null, null, null, ErrorCodes.UnknownError);
            }
            return (EditorService.GoogleId, EditorService.GoogleEmail, EditorService.SharedJwt, null);
#elif UNITY_ANDROID || UNITY_IOS
            if (_isSigningIn) return (null, null, null, ErrorCodes.UnknownError);
            _isSigningIn = true;
            try
            {
                // The native SDK has been observed to hand back a cached GoogleSignInUser
                // (with an already-expired IdToken) on SignIn() right after a SignOut(),
                // instead of minting a fresh token — reproduces as: logout, then log back
                // in with the same Google account. SignOut() alone doesn't clear that
                // cached session; Disconnect() does. So: try once normally, and if the
                // token we get back is already stale, force a Disconnect() and retry once
                // (interactive sign-in only — there's no UI to recover a silent attempt).
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    if (!EnsureConfigured())
                        return (null, null, null, ErrorCodes.UnknownError);

                    Task<GoogleSignInUser> signInTask;
                    if (isSilent)
                    {
                        signInTask = GoogleSignIn.DefaultInstance.SignInSilently();
                    }
                    else
                    {
                        GoogleSignIn.DefaultInstance.SignOut();  // resets theInstance + theConfiguration
                        EnsureConfigured();                      // re-set config for fresh DefaultInstance
                        await Task.Delay(1000);
                        signInTask = GoogleSignIn.DefaultInstance.SignIn();
                    }

                    // Silent re-auth only: SignInSilently() has been observed to hang
                    // indefinitely (never returning, never throwing) and there's no UI to
                    // recover it, so keep a wall-clock guard on that path.
                    //
                    // The interactive path gets NO timeout on purpose. The clock used to
                    // start the instant the native account picker appeared, so anyone who
                    // spent longer than 15s in it — adding a new Google account, 2FA,
                    // accepting Google's consent screens — was failed with
                    // "Sign-in timed out" and had their perfectly valid credentials
                    // discarded. Task.Delay keeps ticking while the app is backgrounded by
                    // the native UI, and Task.WhenAny latches whichever task finished
                    // first, so the error surfaced the moment the app came back to the
                    // foreground even though SignIn() had already succeeded. There is a
                    // user in the loop here who can always cancel the sheet, so waiting
                    // as long as they need is the correct behaviour.
                    if (isSilent)
                    {
                        var timeoutTask   = Task.Delay(SilentSignInTimeoutMs);
                        var completedTask = await Task.WhenAny(signInTask, timeoutTask);
                        if (completedTask == timeoutTask)
                        {
                            LogManager.LogWarning("[GoogleLoginService] Silent sign-in timed out");
                            // Nothing will ever await signInTask now — observe it so a late
                            // fault doesn't resurface as an UnobservedTaskException.
                            _ = signInTask.ContinueWith(t => _ = t.Exception,
                                                        TaskContinuationOptions.OnlyOnFaulted);
                            return (null, null, null, ErrorCodes.UnknownError);
                        }
                    }

                    var user = await signInTask;

                    if (user == null || string.IsNullOrEmpty(user.UserId))
                    {
                        LogManager.LogWarning("[GoogleLoginService] Sign-in returned null or invalid user");
                        return (null, null, null, ErrorCodes.UnknownError);
                    }

                    if (string.IsNullOrEmpty(user.IdToken))
                    {
                        LogManager.LogWarning("[GoogleLoginService] No IdToken returned — ensure RequestIdToken is enabled");
                        return (null, null, null, ErrorCodes.UnknownError);
                    }

                    if (IsJwtStale(user.IdToken))
                    {
                        // Diagnostic only: if exp is far from "now", the device clock (not the
                        // SDK) is the likely culprit — no amount of Disconnect()/retry fixes that.
                        if (JwtUtil.TryGetExpiry(user.IdToken, out var exp))
                        {
                            var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                            LogManager.LogWarning(
                                $"[GoogleLoginService] Stale IdToken – exp={exp}, deviceNow={nowUnix}, diffSeconds={exp - nowUnix}");
                        }

                        if (isSilent || attempt > 0)
                        {
                            LogManager.LogWarning("[GoogleLoginService] SDK returned a stale IdToken; giving up.");
                            return (null, null, null, ErrorCodes.UnknownError);
                        }

                        LogManager.LogWarning("[GoogleLoginService] SDK returned a stale IdToken; forcing Disconnect() and retrying once.");
                        try
                        {
                            GoogleSignIn.DefaultInstance.Disconnect();
                        }
                        catch (Exception ex)
                        {
                            LogManager.LogWarning($"[GoogleLoginService] Disconnect() threw during stale-token recovery: {ex.Message}");
                        }
                        // Disconnect() is fire-and-forget on the native side; give the revoke a
                        // moment to land before the retry's SignOut()/SignIn() races it and picks
                        // the same stale cached session back up.
                        await Task.Delay(1000);
                        continue;
                    }

                    _cachedGoogleId = user.UserId;
                    _cachedEmail    = user.Email;
                    _cachedJwt      = user.IdToken;

                    return (user.UserId, user.Email, user.IdToken, null);
                }

                return (null, null, null, ErrorCodes.UnknownError);
            }
            catch (GoogleSignIn.SignInException ex)
            {
                LogManager.LogWarning($"[GoogleLoginService] SignIn cancelled or failed: {ex.Status}");
                // Don't report a user-initiated cancel — everything else (network, timeout,
                // developer/internal error, ...) is worth seeing in Crashlytics.
                if (ex.Status != GoogleSignInStatusCode.Canceled)
                {
                    FirebaseReporter.ReportClientError("GoogleLoginService.GetGoogleCredentials", ex,
                        new Dictionary<string, string> { { "isSilent", isSilent.ToString() }, { "status", ex.Status.ToString() } });
                }
                return (null, null, null, ErrorCodes.UnknownError);
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[GoogleLoginService] SignIn error: {ex.Message}");
                FirebaseReporter.ReportClientError("GoogleLoginService.GetGoogleCredentials", ex,
                    new Dictionary<string, string> { { "isSilent", isSilent.ToString() } });
                return (null, null, null, ErrorCodes.UnknownError);
            }
            finally
            {
                _isSigningIn = false;
            }
#else
            await Task.Yield();
            return (null, null, null, ErrorCodes.UnknownError);
#endif
        }
    }
}
