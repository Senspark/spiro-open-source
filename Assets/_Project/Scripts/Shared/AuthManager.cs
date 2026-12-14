using System;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using Spiro.Loading;
using Spiro.Cheat;

/// <summary>
/// Handles authentication state: login status, Google account linking/unlinking,
/// account deletion, and session termination (Kick).
///
/// React equivalents:
///   IsLinked          ← services.userService.isLinked()
///   LinkGoogle        ← services.googleLoginService.linkGoogle()
///   UnlinkGoogle      ← services.googleLoginService.unlinkGoogle()
///   Kick              ← services.userService.kick(false [, isDeleted])
///
/// Integration note:
///   Google link/unlink now delegate real API calls to ServerApiCall.
///   Kick delegates credential wipeout to UserService.
/// </summary>
public class AuthManager
{
    public static AuthManager Instance { get; private set; }

    // ── Error codes ───────────────────────────────────────────────────────────
    public const string ERR_GOOGLE_ALREADY_LINKED = "GOOGLE_ACCOUNT_ALREADY_LINKED";
    public const string ERR_APPLE_ALREADY_LINKED  = "APPLE_ACCOUNT_ALREADY_LINKED";

    // ── State ─────────────────────────────────────────────────────────────────
    /// <summary>True when the user has a Google account linked (saved progress).</summary>
    public bool IsLinked { get; private set; }

    /// <summary>Alias kept for backward compatibility with existing scripts.</summary>
    public bool IsLoggedIn => IsLinked;

    /// <summary>
    /// Set when a server kick that should warn the user (showWarning) arrives before
    /// <see cref="PopupManager"/> exists — e.g. the boot-time <c>Login()</c> gets a 401 while the
    /// init chain is still ~10 managers away from creating PopupManager. Drained by
    /// <see cref="FlushPendingKick"/> once PopupManager is up (called from LoadingSceneManager
    /// right after it's created), so the warning is shown instead of being silently dropped.
    /// </summary>
    private bool _pendingKickWarning;

    public AuthManager()
    {
        Instance = this;
    }

    public UniTask InitAsync()
    {
        // Restore persisted linked state (also synced with UserService)
        IsLinked = SaveManager.Get<AuthSaveData>().isLinked;
        return UniTask.CompletedTask;
    }

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>
    /// Check whether the current user has a linked account (Google OR Apple).
    /// Calls back on the main thread.
    /// </summary>G
    public void CheckIsLinked(Action<bool> callback)
    {
        IsLinked = UserService.Instance != null
            ? UserService.Instance.IsGoogleLinked() || UserService.Instance.IsAppleLinked()
            : SaveManager.Get<AuthSaveData>().isLinked;
        callback?.Invoke(IsLinked);
    }

    /// <summary>
    /// Link a Google account to the current guest session.
    /// Delegates credential acquisition + server call to <see cref="GoogleLoginService"/>.
    /// On success, updates <see cref="IsLinked"/> and saves state via SaveManager.
    ///
    /// Callback: (success, errorCode) — errorCode is null on success.
    /// errorCode == <see cref="ERR_GOOGLE_ALREADY_LINKED"/> (409) means the Google
    /// account is already tied to a different user.
    ///
    /// Maps to React: services.googleLoginService.linkGoogle()
    /// </summary>
    public void LinkGoogle(Action<bool, string> callback)
    {
        if (GoogleLoginService.Instance == null)
        {
            LogManager.LogWarning("[AuthManager] GoogleLoginService not available.");
            callback?.Invoke(false, ErrorCodes.UnknownError);
            return;
        }

        GoogleLoginService.Instance.LinkGoogle((success, errorCode) =>
        {
            if (success)
            {
                IsLinked = true;
                var d = SaveManager.Get<AuthSaveData>();
                d.isLinked = true;
                SaveManager.Save(d);
                SaveManager.Flush();
                LogManager.Log("[AuthManager] LinkGoogle succeeded.");
            }
            else
            {
                LogManager.LogWarning($"[AuthManager] LinkGoogle failed – errorCode: {errorCode}");
            }
            callback?.Invoke(success, errorCode);
        });
    }

    /// <summary>
    /// Low-level overload: link using credentials you already have (e.g. from a
    /// server-side flow). Prefer the no-param overload in normal UI code.
    /// </summary>
    public void LinkGoogle(string googleId, string email, string jwt,
        Action<bool, string> callback)
    {
        if (ServerApiCall.Instance == null)
        {
            LogManager.LogWarning("[AuthManager] ServerApiCall not available.");
            callback?.Invoke(false, ErrorCodes.UnknownError);
            return;
        }
        _ = LinkGoogleRawAsync(googleId, email, jwt, callback);
    }

    private async Task LinkGoogleRawAsync(string googleId, string email, string jwt,
        Action<bool, string> callback)
    {
        var result = await ServerApiCall.Instance
            .GoogleApi<GoogleCredentialsResult>("link", googleId, email, jwt);

        if (result.Success)
        {
            IsLinked = true;
            var d = SaveManager.Get<AuthSaveData>();
            d.isLinked = true;
            SaveManager.Save(d);
            SaveManager.Flush();
            UserService.Instance?.SetGoogleLinked(true);
            callback?.Invoke(true, null);
        }
        else
        {
            callback?.Invoke(false, result.Error?.Code);
        }
    }

    /// <summary>
    /// Unlink the Google account from this device via <see cref="GoogleLoginService"/>.
    /// On completion (success or failure), clears <see cref="IsLinked"/> locally.
    ///
    /// Maps to React: services.googleLoginService.unlinkGoogle()
    /// </summary>
    public void UnlinkGoogle(Action<bool> callback)
    {
        if (GoogleLoginService.Instance == null)
        {
            LogManager.LogWarning("[AuthManager] GoogleLoginService not available.");
            callback?.Invoke(false);
            return;
        }

        GoogleLoginService.Instance.UnlinkGoogle(success =>
        {
            IsLinked = false;
            var d = SaveManager.Get<AuthSaveData>();
            d.isLinked = false;
            SaveManager.Save(d);
            SaveManager.Flush();
            if (success)
                LogManager.Log("[AuthManager] UnlinkGoogle succeeded.");
            else
                LogManager.LogWarning("[AuthManager] UnlinkGoogle failed – proceeding with local unlink.");
            callback?.Invoke(success);
        });
    }

    /// <summary>
    /// Link an Apple account to the current guest session, iOS only.
    /// Delegates credential acquisition + server call to <see cref="AppleLoginService"/>.
    ///
    /// Callback: (success, errorCode) — errorCode is null on success.
    /// errorCode == <see cref="ERR_APPLE_ALREADY_LINKED"/> means the Apple account is
    /// already tied to a different user.
    /// </summary>
    public void LinkApple(Action<bool, string> callback)
    {
        if (AppleLoginService.Instance == null)
        {
            LogManager.LogWarning("[AuthManager] AppleLoginService not available.");
            callback?.Invoke(false, ErrorCodes.UnknownError);
            return;
        }

        AppleLoginService.Instance.LinkApple((success, errorCode) =>
        {
            if (success)
            {
                IsLinked = true;
                var d = SaveManager.Get<AuthSaveData>();
                d.isLinked = true;
                SaveManager.Save(d);
                SaveManager.Flush();
                LogManager.Log("[AuthManager] LinkApple succeeded.");
            }
            else
            {
                LogManager.LogWarning($"[AuthManager] LinkApple failed – errorCode: {errorCode}");
            }
            callback?.Invoke(success, errorCode);
        });
    }

    /// <summary>
    /// Unlink the Apple account from this device via <see cref="AppleLoginService"/>.
    /// On completion (success or failure), clears <see cref="IsLinked"/> locally.
    /// </summary>
    public void UnlinkApple(Action<bool> callback)
    {
        if (AppleLoginService.Instance == null)
        {
            LogManager.LogWarning("[AuthManager] AppleLoginService not available.");
            callback?.Invoke(false);
            return;
        }

        AppleLoginService.Instance.UnlinkApple(success =>
        {
            IsLinked = false;
            var d = SaveManager.Get<AuthSaveData>();
            d.isLinked = false;
            SaveManager.Save(d);
            SaveManager.Flush();
            if (success)
                LogManager.Log("[AuthManager] UnlinkApple succeeded.");
            else
                LogManager.LogWarning("[AuthManager] UnlinkApple failed – proceeding with local unlink.");
            callback?.Invoke(success);
        });
    }

    /// <summary>
    /// Terminate the current session and return to the login flow.
    /// Clears credentials and restarts the LoadingScene so ChooseLoginPopup is shown.
    /// Maps to React: services.userService.kick(false, isDeleted?)
    /// </summary>
    /// <param name="isDeleted">True when called after account deletion.</param>
    public void Kick(bool isDeleted = false)
    {
        LogManager.Log($"[AuthManager] Kick – isDeleted={isDeleted}");

        GoogleLoginService.Instance?.SignOut();
        AppleLoginService.Instance?.SignOut();

        // Đẩy tracking data AI còn tồn đọng trước khi xóa state
        _ = Spiro.Meditation.AiMeditationService.Instance.PushDataOnLogout();

        // Route through the same teardown core as HandleKicked so a deliberate
        // sign-out/delete-account clears cheat state identically to a server-side kick.
        ResetAndRestart();
    }

    /// <summary>
    /// Shared teardown core for every kick/logout path: resets cheat state and restarts the
    /// login flow. Used by both <see cref="Kick"/> (deliberate logout/delete) and
    /// <see cref="HandleKicked"/> (server-side kick) so the two paths always clear the exact
    /// same state instead of drifting apart.
    /// </summary>
    private void ResetAndRestart()
    {
        IsLinked = false;
        CheatManagerApp.Instance?.ResetAllCheatState();
        LoadingSceneManager.Instance?.RestartLoginFlow();
    }

    /// <summary>
    /// Single shared entry point for reacting to a server-side kick (401 Unauthorized /
    /// invalid session), so every call site (ServerApiCall's CheckSession, ParseResponseWithStatus,
    /// the cheat panel's "test_kick" command, etc.) behaves the same way and none of them can
    /// forget to wipe credentials, reset cheat state, or restart the login flow.
    ///
    /// This is now the *only* call a kick site needs to make — it owns the whole reaction:
    /// credential teardown (delegates to UserService.Kick), the popup, and the restart.
    ///
    /// - showWarning = true  → wipe credentials, show KickedUserPopup; on "Reload" tap, reset
    ///   cheat state and restart the login flow.
    /// - showWarning = false → wipe credentials, skip the popup, reset cheat state and restart
    ///   the login flow immediately.
    /// </summary>
    public void HandleKicked(bool showWarning = true)
    {
        if (showWarning && LoadingSceneManager.Instance != null)
        {
            if (PopupManager.Instance != null)
            {
                PopupManager.Instance.ShowKickedUser(onReload: ResetAndRestart);
            }
            else
            {
                // PopupManager isn't created yet (early-boot kick: the fire-and-forget Login()
                // in SetupServerManagers gets a 401 ~10 manager setups before PopupManager is
                // constructed). Remember the warning and leave the loading screen up — do NOT
                // reset here. ResetAndRestart() cancels the rest of boot (PopupManager would then
                // never be created) and the restart path later NREs on PopupManager.Instance,
                // stranding the app on the loading screen with no popup. FlushPendingKick() shows
                // the warning once PopupManager exists.
                _pendingKickWarning = true;
                LogManager.Log("[AuthManager] Kick received before PopupManager ready — deferring warning popup.");
            }
            return;
        }

        ResetAndRestart();
    }

    /// <summary>
    /// Shows a <c>KickedUserPopup</c> that was deferred by <see cref="HandleKicked"/> because the
    /// kick arrived before <see cref="PopupManager"/> existed. Called from LoadingSceneManager
    /// right after PopupManager is created during boot. No-op when no kick is pending.
    /// </summary>
    public void FlushPendingKick()
    {
        if (!_pendingKickWarning) return;
        _pendingKickWarning = false;

        if (PopupManager.Instance != null && LoadingSceneManager.Instance != null)
            PopupManager.Instance.ShowKickedUser(onReload: ResetAndRestart);
        else
            ResetAndRestart();
    }

    // ── Backward-compat wrappers ───────────────────────────────────────────────

    /// <summary>Sign out without full account deletion.</summary>
    public void Logout() => Kick(false);

    /// <summary>
    /// Legacy wrapper: link Google account via GoogleLoginService.
    /// Prefer the <see cref="LinkGoogle(Action{bool,string})"/> overload for new code.
    /// </summary>
    public void LinkGoogleAccount(Action<bool> callback)
        => LinkGoogle((success, _) => callback?.Invoke(success));

    /// <summary>Legacy wrapper: delete account (unlink + kick).</summary>
    public void DeleteAccount(Action<bool> callback) => UnlinkGoogle(callback);
}
