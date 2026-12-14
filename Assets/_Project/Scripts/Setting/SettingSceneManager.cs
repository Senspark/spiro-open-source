using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Notification;
using Spiro.Shared;
using Spiro.Localization;
using Utilities;

/// <summary>
/// Manages all logic for the Setting scene.
///
/// React source: app/Tab/Setting.tsx
///
/// Responsibilities
/// ────────────────
/// • Load / save Music, Sound, Notification toggles (PlayerPrefs + SettingManager)
/// • Show/hide Sign-Out vs Save-Progress button based on linked-account state
/// • Sign-Out flow     → confirm popup → kick
/// • Save Progress     → internet check → LinkGoogle → push avatar → success popup
/// • Delete Account    → deletion-warning popup → confirm-deletion popup → unlink → kick
/// • Terms / Privacy   → open URLs
/// • Discord / Telegram→ open URLs
/// • Secret title tap  → 10 taps within 5 s activates cheat overlay
/// • Version text      → Application.version + build meta
/// </summary>
public class SettingSceneManager : MonoBehaviour
{
    // ── Inspector references ──────────────────────────────────────────────────
    [Header("Toggles")]
    public Toggle musicToggle;
    public Toggle soundToggle;
    public Toggle notificationToggle;

    [Header("Switch Visual Controllers")]
    public SwitchItemController musicSwitchCtrl;
    public SwitchItemController soundSwitchCtrl;
    public SwitchItemController notifSwitchCtrl;

    [Header("Buttons")]
    public Button languageButton;
    public Button discordButton;
    public Button telegramButton;
    public Button signOutButton;
    public Button saveProgressButton;
    public Button termsButton;
    public Button privacyButton;
    public Button deleteAccountButton;
    [SerializeField] private Button loginButton;

    [Header("Version")]
    public TMP_Text versionText;

    // NOTE: Popup references are NOT stored here.
    // NotificationPopup, ConfirmLogoutPopup, DeletionWarningPopup, ConfirmDeletionPopup
    // are all loaded lazily from Resources/Prefabs/Popups/ by PopupManager.
    // Run PopupPrefabsBuilder once to create those prefab assets.

    // ── Keys now centralised in SaveManager ───────────────────────────────────

    // ── Secret tap state ──────────────────────────────────────────────────────
    private int   _titleTapCount;
    private float _lastTapTime = -999f;
    private const int   TapsNeeded       = 15;
    private const float TapResetSeconds  = 5f;

    private bool _started;

    // ── Unity lifecycle ───────────────────────────────────────────────────────

    private void OnEnable()
    {
        FunnelTrackingService.Instance.SetSceneName("setting_scene");
        // Re-sync toggles and button visibility each time the panel becomes active. InitToggles()
        // re-reads SettingsSaveData, so a settings reset that happened while away — e.g.
        // SaveManager.DeleteAll() on logout/clear-data restoring music/sound to their ON defaults —
        // is reflected in the toggle visuals instead of leaving them stale. Safe to re-run:
        // SetToggleSilent strips the old listeners before InitToggles re-adds them, so the change
        // handlers neither double-fire nor fire during the silent re-sync.
        // Guard against the first OnEnable (which fires before Start, where InitToggles runs first).
        if (_started)
        {
            InitToggles();
            RefreshLoginUI();
        }
    }

    private void Start()
    {
        InitToggles();
        InitVersion();
        BindButtons();
        RefreshLoginUI();
        _started = true;
    }

    // ── Initialization ────────────────────────────────────────────────────────


    private void InitToggles()
    {
        // Load persisted values (default ON)
        var settingsData = SaveManager.Get<SettingsSaveData>();
        bool musicOn = settingsData.music;
        bool soundOn = settingsData.sound;
        bool notifOn = settingsData.notification;

        SetToggleSilent(musicToggle,        musicOn);
        SetToggleSilent(soundToggle,        soundOn);
        SetToggleSilent(notificationToggle, notifOn);

        // Sync visuals with persisted state — snap immediately, no slide animation on load
        if (musicSwitchCtrl != null) musicSwitchCtrl.SetStateImmediate(musicOn);
        if (soundSwitchCtrl != null) soundSwitchCtrl.SetStateImmediate(soundOn);
        if (notifSwitchCtrl != null) notifSwitchCtrl.SetStateImmediate(notifOn);

        // Bind change listeners after setting initial values so we don't fire them on init
        musicToggle.onValueChanged.AddListener(OnMusicToggle);
        soundToggle.onValueChanged.AddListener(OnSoundToggle);
        notificationToggle.onValueChanged.AddListener(OnNotificationToggle);
    }

    private void InitVersion()
    {
        if (versionText != null)
        {
            // Mirrors React: `Version {nativeApplicationVersion} ({nativeBuildVersion})`
            // Application.version = versionName;  buildGUID can stand in for build code.
            var versionLocalized = versionText.GetComponent<LocalizedText>();
            if (versionLocalized != null) versionLocalized.SetText("version_label", Application.version);
            else versionText.text = LocalizationService.Format("version_label", Application.version);
        }
    }

    private void BindButtons()
    {
        if (languageButton    != null) languageButton.onClick.AddListener(OnLanguage);
        if (discordButton     != null) discordButton.onClick.AddListener(OnDiscord);
        if (telegramButton    != null) telegramButton.onClick.AddListener(OnTelegram);
        if (signOutButton     != null) signOutButton.onClick.AddListener(OnSignOut);
        if (saveProgressButton!= null) saveProgressButton.onClick.AddListener(OnSaveProgress);
        if (termsButton       != null) termsButton.onClick.AddListener(OnTerms);
        if (privacyButton     != null) privacyButton.onClick.AddListener(OnPrivacy);
        if (deleteAccountButton!= null) deleteAccountButton.onClick.AddListener(OnDeleteAccount);
        if (loginButton        != null) loginButton.onClick.AddListener(OnLogin);
    }

    // ── Login state ───────────────────────────────────────────────────────────

    /// <summary>
    /// Refresh which buttons are visible based on linked-account state.
    /// Maps to React's isLogin / setLogin state + useEffect([loadLinkedStatus]).
    /// </summary>
    private void RefreshLoginUI()
    {
        if (AuthManager.Instance == null) return;

        AuthManager.Instance.CheckIsLinked(isLinked =>
        {
            bool linked = isLinked;
            if (signOutButton       != null) signOutButton.gameObject.SetActive(linked);
            if (saveProgressButton  != null) saveProgressButton.gameObject.SetActive(!linked);
            if (deleteAccountButton != null) deleteAccountButton.gameObject.SetActive(linked);
            if (loginButton         != null) loginButton.gameObject.SetActive(!linked);
        });
    }

    // ── Toggle handlers ───────────────────────────────────────────────────────

    /// <summary>Music toggle changed – save and apply.</summary>
    public void OnMusicToggle(bool value)
    {
        var d = SaveManager.Get<SettingsSaveData>();
        d.music = value;
        SaveManager.Save(d);
        SaveManager.Flush();
        if (musicSwitchCtrl != null) musicSwitchCtrl.SetState(value);
        AudioController.Instance?.SetHomeMusicEnabled(value);
        LogManager.Log($"[SettingSceneManager] Music → {value}");
    }

    /// <summary>Sound-effects toggle changed – save and apply.</summary>
    public void OnSoundToggle(bool value)
    {
        var d = SaveManager.Get<SettingsSaveData>();
        d.sound = value;
        SaveManager.Save(d);
        SaveManager.Flush();
        if (soundSwitchCtrl != null) soundSwitchCtrl.SetState(value);
        AudioController.Instance?.SetSoundEnabled(value);
        LogManager.Log($"[SettingSceneManager] Sound → {value}");
    }

    /// <summary>Notification toggle changed – save setting and setup/disable groups.</summary>
    public void OnNotificationToggle(bool value)
    {
        var d = SaveManager.Get<SettingsSaveData>();
        d.notification = value;
        SaveManager.Save(d);
        SaveManager.Flush();
        if (notifSwitchCtrl != null) notifSwitchCtrl.SetState(value);

        if (value)
            NotificationManager.Instance?.SetupAll().Forget();
        else
            NotificationManager.Instance?.DisableNotifications().Forget();

        LogManager.Log($"[SettingSceneManager] Notifications → {value}");
    }

    // ── Button handlers ───────────────────────────────────────────────────────

    /// <summary>Opens the language selection popup (see LanguagePopupController).</summary>
    public void OnLanguage()
    {
        VibrationHelper.Vibrate();
        PopupManager.Instance?.ShowLanguagePopup();
    }

    public void OnDiscord()
    {
        VibrationHelper.Vibrate();
        var url = AppSecrets.DiscordInviteUrl;
        if (!string.IsNullOrEmpty(url)) Application.OpenURL(url);
        else LogManager.LogWarning("[SettingSceneManager] Discord invite URL is not configured in AppSecrets.json.");
    }

    public void OnTelegram()
    {
        VibrationHelper.Vibrate();
        var url = AppSecrets.TelegramInviteUrl;
        if (!string.IsNullOrEmpty(url)) Application.OpenURL(url);
        else LogManager.LogWarning("[SettingSceneManager] Telegram invite URL is not configured in AppSecrets.json.");
    }

    /// <summary>
    /// Sign-Out button.
    /// React: showNotificationPopup with title="confirm", message="...", onConfirm=confirmLogout
    /// confirmLogout: hideAllPopups → userService.kick(false)
    /// </summary>
    public void OnSignOut()
    {
        LogManager.Log("[SettingSceneManager] OnSignOut – showing confirm popup.");
        VibrationHelper.Vibrate();
        PopupManager.Instance?.ShowConfirmLogout(() =>
        {
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.SignOut, new Dictionary<string, object>
            {
                { "user_name", UserService.Instance?.GetUserName() }
            });
            PopupManager.Instance?.HideAll();
            AuthManager.Instance?.Kick(isDeleted: false);
        });
    }

    /// <summary>
    /// Save Progress (guest → linked).
    /// Shows LoginAccountPopup so the user picks Google or Apple; the actual
    /// link logic lives in LinkGoogleAccount/LinkAppleAccount below.
    /// </summary>
    private void OnSaveProgress()
    {
        FunnelTrackingService.Instance.SetFeatureName("save_my_progress");
        LogManager.Log("[SettingSceneManager] OnSaveProgress initiated.");
        VibrationHelper.Vibrate();
#if UNITY_ANDROID && !UNITY_EDITOR
        // Apple Sign-In doesn't exist on Android — skip the provider picker
        // and go straight to Google link.
        LinkGoogleAccount();
#else
        PopupManager.Instance?.ShowLoginAccount(
            onGoogleChosen: LinkGoogleAccount,
            onAppleChosen:  LinkAppleAccount,
            source:         "setting_save_progress",
            () =>
            {
                FunnelTrackingService.Instance.SetFeatureName("");
            }
        );
#endif
    }

    /// <summary>
    /// Save Progress with Google (guest → linked).
    ///
    /// Flow:
    ///   1. Check internet
    ///   2. GoogleLoginService.LinkGoogle  ← get Google credentials (editor: hardcoded; device: SDK)
    ///   3. POST /api/link_google          ← signed with clientSecret
    ///   4a. 200 OK    → save credentials, refresh UI, show success popup
    ///   4b. 409       → Google account already on another user → show conflict popup
    ///   4c. other err → show error popup
    ///
    /// React equivalent: checkInternetConnection() → googleLoginService.linkGoogle()
    /// </summary>
    private void LinkGoogleAccount()
    {
        // 1. Check internet connectivity first (mirrors checkInternetConnection())
        if (Application.internetReachability == NetworkReachability.NotReachable)
        {
            PopupManager.Instance?.ShowNotification(
                "no_connection",
                "no_network_connection_please_connect_to_the_internet_to_continue",
                "setting_link_google"
            );
            return;
        }

        // 2-4. AuthManager.LinkGoogle delegates to GoogleLoginService.LinkGoogle,
        //      which fetches Google credentials then calls ServerApiCall.GoogleApi("link").
        if (AuthManager.Instance == null)
        {
            LogManager.LogWarning("[SettingSceneManager] AuthManager not available.");
            return;
        }
        
        PopupManager.Instance?.ShowLoading(true);

        AuthManager.Instance.LinkGoogle((success, errorCode) =>
        {
            PopupManager.Instance?.ShowLoading(false);
            if (success)
            {
                Spiro.Shared.AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.LinkGoogle, new Dictionary<string, object>
                {
                    { "user_name", Spiro.Shared.UserService.Instance?.GetUserName() }
                });
                // TODO: AvatarManager.Instance?.PushStorageToServer();
                LogManager.Log("[SettingSceneManager] Google account linked, avatar push triggered.");
                RefreshLoginUI();
                PopupManager.Instance?.ShowNotification(
                    "success",
                    "progress_saved_successfully",
                    "setting_link_google"
                );
            }
            else if (errorCode == AuthManager.ERR_GOOGLE_ALREADY_LINKED)
            {
                // 409 – Google account is already tied to a different user
                ShowGoogleConflictWithRetry();
            }
            else
            {
                LogManager.LogWarning($"[SettingSceneManager] LinkGoogle failed – errorCode: {errorCode}");
                PopupManager.Instance?.ShowNotification(
                    "error",
                    "failed_to_link_google_account_please_try_again",
                    "setting_link_google"
                );
            }
        });
    }

    /// <summary>
    /// Save Progress with Apple (guest → linked), iOS only. Mirrors LinkGoogleAccount.
    /// </summary>
    private void LinkAppleAccount()
    {
        if (Application.internetReachability == NetworkReachability.NotReachable)
        {
            PopupManager.Instance?.ShowNotification(
                "no_connection",
                "no_network_connection_please_connect_to_the_internet_to_continue",
                "setting_link_apple"
            );
            return;
        }

        if (AuthManager.Instance == null)
        {
            LogManager.LogWarning("[SettingSceneManager] AuthManager not available.");
            return;
        }
        
        PopupManager.Instance?.ShowLoading(true);

        AuthManager.Instance.LinkApple((success, errorCode) =>
        {
            PopupManager.Instance?.ShowLoading(false);
            if (success)
            {
                Spiro.Shared.AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.LinkApple, new Dictionary<string, object>
                {
                    { "user_name", Spiro.Shared.UserService.Instance?.GetUserName() }
                });
                LogManager.Log("[SettingSceneManager] Apple account linked.");
                RefreshLoginUI();
                PopupManager.Instance?.ShowNotification(
                    "success",
                    "progress_saved_successfully",
                    "setting_link_apple"
                );
            }
            else if (errorCode == AuthManager.ERR_APPLE_ALREADY_LINKED)
            {
                ShowAppleConflictWithRetry();
            }
            else
            {
                LogManager.LogWarning($"[SettingSceneManager] LinkApple failed – errorCode: {errorCode}");
                PopupManager.Instance?.ShowNotification(
                    "error",
                    "failed_to_link_apple_account_please_try_again",
                    "setting_link_apple"
                );
            }
        });
    }

    /// <summary>
    /// Login button (guest only — hidden once linked). Flow mirrors "Save Progress": show the
    /// LoginAccountPopup provider picker, then run the provider's login. The key difference is
    /// what happens to data: Save Progress LINKS the guest and keeps/pushes the current data,
    /// whereas this LOGS IN to an existing account — clearing the current local data and fetching
    /// that account's data (the clear+fetch happens inside the login service's
    /// ServerBackup.LoadFromServerAsync, only on a successful auth), exactly like
    /// "Continue with account" in ChooseLoginPopup.
    /// </summary>
    private void OnLogin()
    {
        FunnelTrackingService.Instance.SetFeatureName("login");
        LogManager.Log("[SettingSceneManager] OnLogin initiated.");
        VibrationHelper.Vibrate();
#if UNITY_ANDROID && !UNITY_EDITOR
        // Apple Sign-In doesn't exist on Android — skip the provider picker
        // and go straight to Google login.
        LoginGoogleAccount();
#else
        PopupManager.Instance?.ShowLoginAccount(
            onGoogleChosen: LoginGoogleAccount,
            onAppleChosen:  LoginAppleAccount,
            source:         "setting_login",
            () =>
            {
                FunnelTrackingService.Instance.SetFeatureName("");
            }
        );
#endif
    }

    /// <summary>
    /// Log in to an existing account with Google (see <see cref="OnLogin"/>). Mirrors
    /// ChooseLoginPopup.LoginWithGoogle: an "already linked elsewhere" account is the normal
    /// case here (force-login loads its cloud data), not a conflict. No local data is cleared
    /// unless the login succeeds.
    /// </summary>
    private void LoginGoogleAccount()
    {
        if (Application.internetReachability == NetworkReachability.NotReachable)
        {
            PopupManager.Instance?.ShowNotification(
                "no_connection",
                "no_network_connection_please_connect_to_the_internet_to_continue",
                "setting_login_google"
            );
            return;
        }

        if (GoogleLoginService.Instance == null)
        {
            LogManager.LogWarning("[SettingSceneManager] GoogleLoginService not available.");
            PopupManager.Instance?.ShowNotification(
                "error",
                "failed_to_sign_in_with_google_please_try_again",
                "setting_login_google"
            );
            return;
        }

        PopupManager.Instance?.ShowLoading(true);

        GoogleLoginService.Instance.LoginGoogle((success, errorCode) =>
        {
            if (success)
            {
                // New account for this Google id — reset main + fusion tutorials, but PRESERVE the
                // walking / star-core / kcal states LoadFromServerAsync just pulled.
                ApplyNewAccountTutorialState();
                LogManager.Log("[SettingSceneManager] Google login successful.");
                _ = ServerApiCall.Instance?.Login();
                AnalyticsManager.Instance?.LogEvent(AnalyticEvent.LoginGoogle, new Dictionary<string, object>
                {
                    { "user_name", UserService.Instance?.GetUserName() }
                });
                // New account for this Google id (existing ones take the AlreadyLinked branch) → sign-up.
                AnalyticsManager.Instance?.LogEvent(AnalyticEvent.Register, new Dictionary<string, object>
                {
                    { "method",    "google" },
                    { "user_name", UserService.Instance?.GetUserName() }
                });
                FinishAccountLoginSuccess();
            }
            else if (errorCode == ErrorCodes.GoogleAccountAlreadyLinked)
            {
                // Existing account — force-login to load its cloud data (the expected path here).
                LogManager.Log("[SettingSceneManager] Google account already linked, force loading cloud data.");
                GoogleLoginService.Instance.ForceLoginGoogle((forceSuccess, forceErrorCode) =>
                {
                    if (forceSuccess)
                    {
                        // Returning account — force main + fusion tutorials to Done, PRESERVE the rest.
                        ApplyExistingAccountTutorialState();
                        LogManager.Log("[SettingSceneManager] Force login successful, cloud data loaded.");
                        _ = ServerApiCall.Instance?.Login();
                        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.LoginGoogle, new Dictionary<string, object>
                        {
                            { "user_name", UserService.Instance?.GetUserName() }
                        });
                        FinishAccountLoginSuccess();
                    }
                    else
                    {
                        LogManager.LogWarning($"[SettingSceneManager] Force login failed – errorCode: {forceErrorCode}");
                        PopupManager.Instance?.ShowLoading(false);
                        PopupManager.Instance?.ShowNotification(
                            "error",
                            "failed_to_connect_to_the_server_please_try_again_later",
                            "setting_login_google"
                        );
                    }
                });
            }
            else
            {
                LogManager.LogWarning($"[SettingSceneManager] Google login failed – errorCode: {errorCode}");
                PopupManager.Instance?.ShowLoading(false);
                PopupManager.Instance?.ShowNotification(
                    "error",
                    "failed_to_sign_in_with_google_please_try_again",
                    "setting_login_google"
                );
            }
        });
    }

    /// <summary>
    /// Log in to an existing account with Apple, iOS only (see <see cref="OnLogin"/>).
    /// Mirrors LoginGoogleAccount / ChooseLoginPopup.HandleContinueWithApple.
    /// </summary>
    private void LoginAppleAccount()
    {
        if (Application.internetReachability == NetworkReachability.NotReachable)
        {
            PopupManager.Instance?.ShowNotification(
                "no_connection",
                "no_network_connection_please_connect_to_the_internet_to_continue",
                "setting_login_apple"
            );
            return;
        }

        if (AppleLoginService.Instance == null)
        {
            LogManager.LogWarning("[SettingSceneManager] AppleLoginService not available.");
            PopupManager.Instance?.ShowNotification(
                "error",
                "failed_to_sign_in_with_apple_please_try_again",
                "setting_login_apple"
            );
            return;
        }

        PopupManager.Instance?.ShowLoading(true);

        AppleLoginService.Instance.LoginApple((success, errorCode) =>
        {
            if (success)
            {
                ApplyNewAccountTutorialState();
                LogManager.Log("[SettingSceneManager] Apple login successful.");
                _ = ServerApiCall.Instance?.Login();
                AnalyticsManager.Instance?.LogEvent(AnalyticEvent.LoginApple, new Dictionary<string, object>
                {
                    { "user_name", UserService.Instance?.GetUserName() }
                });
                // New account for this Apple id (existing ones take the AlreadyLinked branch) → sign-up.
                AnalyticsManager.Instance?.LogEvent(AnalyticEvent.Register, new Dictionary<string, object>
                {
                    { "method",    "apple" },
                    { "user_name", UserService.Instance?.GetUserName() }
                });
                FinishAccountLoginSuccess();
            }
            else if (errorCode == ErrorCodes.AppleAccountAlreadyLinked)
            {
                LogManager.Log("[SettingSceneManager] Apple account already linked, force loading cloud data.");
                AppleLoginService.Instance.ForceLoginApple((forceSuccess, forceErrorCode) =>
                {
                    if (forceSuccess)
                    {
                        ApplyExistingAccountTutorialState();
                        LogManager.Log("[SettingSceneManager] Apple force login successful, cloud data loaded.");
                        _ = ServerApiCall.Instance?.Login();
                        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.LoginApple, new Dictionary<string, object>
                        {
                            { "user_name", UserService.Instance?.GetUserName() }
                        });
                        FinishAccountLoginSuccess();
                    }
                    else
                    {
                        LogManager.LogWarning($"[SettingSceneManager] Apple force login failed – errorCode: {forceErrorCode}");
                        PopupManager.Instance?.ShowLoading(false);
                        PopupManager.Instance?.ShowNotification(
                            "error",
                            "failed_to_connect_to_the_server_please_try_again_later",
                            "setting_login_apple"
                        );
                    }
                });
            }
            else
            {
                LogManager.LogWarning($"[SettingSceneManager] Apple login failed – errorCode: {errorCode}");
                PopupManager.Instance?.ShowLoading(false);
                PopupManager.Instance?.ShowNotification(
                    "error",
                    "failed_to_sign_in_with_apple_please_try_again",
                    "setting_login_apple"
                );
            }
        });
    }

    // ── Login tutorial-state helpers (mirror ChooseLoginPopup) ─────────────────────

    /// <summary>
    /// New-account restore: reset main + fusion tutorials, but PRESERVE the walking / star-core /
    /// kcal states LoadFromServerAsync just pulled — defaulting them to 0 would re-trigger the
    /// star-core tutorial the server already marked Done for a guest-with-progress login.
    /// </summary>
    private static void ApplyNewAccountTutorialState()
    {
        int walking  = (int)(UserService.Instance?.WalkingTutorialState  ?? WalkingTutorialState.NotShow);
        int starCore = (int)(UserService.Instance?.StarCoreTutorialState ?? StarCoreTutorialState.NotShow);
        int kcal     = (int)(UserService.Instance?.KcalTutorialState     ?? KcalTutorialState.NotShow);
        UserService.Instance?.ApplyServerTutorialData(0, 0, walking, starCore, kcal);
    }

    /// <summary>
    /// Existing-account restore (force login): force main + fusion tutorials to Done, PRESERVE the
    /// walking / star-core / kcal states LoadFromServerAsync just pulled, then push to the server.
    /// </summary>
    private static void ApplyExistingAccountTutorialState()
    {
        int walking  = (int)(UserService.Instance?.WalkingTutorialState  ?? WalkingTutorialState.NotShow);
        int starCore = (int)(UserService.Instance?.StarCoreTutorialState ?? StarCoreTutorialState.NotShow);
        int kcal     = (int)(UserService.Instance?.KcalTutorialState     ?? KcalTutorialState.NotShow);
        UserService.Instance?.ApplyServerTutorialData((int)TutorialMainState.Done, (int)FusionTutorialMainState.Done, walking, starCore, kcal);
        UserService.Instance?.PushTutorialToServer();
    }

    /// <summary>
    /// Post-login success: the account's data has now replaced local data, so run the same full
    /// post-login navigation the boot account-login uses (TabBar refresh, background / subscription
    /// re-verify for the new account, then HomeScene) — just like "Continue with account".
    /// </summary>
    private void FinishAccountLoginSuccess()
    {
        PopupManager.Instance?.ShowLoading(false);
        RefreshLoginUI();
        if (Spiro.Loading.LoadingSceneManager.Instance != null)
            Spiro.Loading.LoadingSceneManager.Instance.ContinueLoginFlow();
        else
            GameNavigationService.Instance?.GoHome();
    }

    /// <summary>
    /// Delete Account – three-step flow:
    ///   Step 1: DeletionWarning  → user presses Proceed
    ///   Step 2: ConfirmDeletion  → user presses Delete
    ///   Step 3: UnlinkGoogle     → success: BeingDeletedNotification → Kick
    ///                            → failure: error notification
    ///
    /// React:
    ///   onPress → showDeletionNotificationPopup(onConfirm: continueDeletion)
    ///   continueDeletion → showConfirmDeletionPopup(onConfirm: acceptConfirmDeletion)
    ///   acceptConfirmDeletion → googleLoginService.unlinkGoogle()
    ///     success → showBeingDeletedNotificationPopup(onClose: hideAll + kick(true))
    ///     failure → showNotificationPopup(error)
    /// </summary>
    public void OnDeleteAccount()
    {
        LogManager.Log("[SettingSceneManager] OnDeleteAccount – showing deletion warning.");
        VibrationHelper.Vibrate();
        // Step 1: show deletion warning
        PopupManager.Instance?.ShowDeletionWarning(onConfirm: ProceedToDeletionConfirm);
    }

    private void ProceedToDeletionConfirm()
    {
        VibrationHelper.Vibrate();
        // Step 2: show final confirm
        PopupManager.Instance?.ShowConfirmDeletion(onConfirm: ExecuteAccountDeletion);
    }

    private void ExecuteAccountDeletion()
    {
        VibrationHelper.Vibrate();
        // Step 3: unlink whichever provider is linked, then delete account on server.
        // A user with both linked simultaneously is out of scope today; Apple is
        // checked first as an arbitrary (but harmless) precedence.
        if (Spiro.Shared.UserService.Instance?.IsAppleLinked() == true)
        {
            LogManager.Log("[SettingSceneManager] ExecuteAccountDeletion – unlinking Apple account.");
            AuthManager.Instance?.UnlinkApple(success => HandleDeletionResult(success));
        }
        else
        {
            LogManager.Log("[SettingSceneManager] ExecuteAccountDeletion – unlinking Google account.");
            AuthManager.Instance?.UnlinkGoogle(success => HandleDeletionResult(success));
        }
    }

    private void HandleDeletionResult(bool success)
    {
        if (success)
        {
            LogManager.Log("[SettingSceneManager] Account deletion succeeded.");
            Spiro.Shared.AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.DeleteAccount, new Dictionary<string, object>
            {
                { "user_name", Spiro.Shared.UserService.Instance?.GetUserName() }
            });
            PopupManager.Instance?.ShowBeingDeletedNotification(onClose: () =>
            {
                PopupManager.Instance?.HideAll();
                AuthManager.Instance?.Kick(isDeleted: true);
            });
        }
        else
        {
            LogManager.LogError("[SettingSceneManager] Account deletion failed – Unlink returned false.");
            PopupManager.Instance?.ShowNotification(
                "error",
                "an_unexpected_error_occurred_during_account_deletion_please_try_again",
                "setting_delete_account"
            );
        }
    }

    public void OnTerms()
    {
        VibrationHelper.Vibrate();
        var url = AppSecrets.TermsOfUseUrl;
        if (!string.IsNullOrEmpty(url)) Application.OpenURL(url);
        else LogManager.LogWarning("[SettingSceneManager] Terms of Use URL is not configured in AppSecrets.json.");
    }

    public void OnPrivacy()
    {
        VibrationHelper.Vibrate();
        var url = AppSecrets.PrivacyPolicyUrl;
        if (!string.IsNullOrEmpty(url)) Application.OpenURL(url);
        else LogManager.LogWarning("[SettingSceneManager] Privacy Policy URL is not configured in AppSecrets.json.");
    }

    // ── Google conflict retry loop ─────────────────────────────────────────────

    /// <summary>
    /// Show the conflict popup configured so "use another account" triggers a
    /// sign-out → 3-second wait → re-attempt link cycle.  Loops on repeated 409s
    /// until the user succeeds or taps "keep as guest".
    /// </summary>
    private void ShowGoogleConflictWithRetry()
    {
        
        PopupManager.Instance?.ShowGoogleConflict(
            onUseAnother:  () => StartCoroutine(SignOutAndRetryLink()),
            onKeepAsGuest: null   // just closes the popup – user stays as guest
        );
    }

    private IEnumerator SignOutAndRetryLink()
    {
        PopupManager.Instance?.ShowLoading(true);

        // On device: sign out so the native Google picker shows a fresh account list.
        // In the editor SignOut() is a no-op, so we wait 3 s and reuse test data.
        GoogleLoginService.Instance?.SignOut();
        yield return new WaitForSeconds(3f);

        PopupManager.Instance?.ShowLoading(false);

        if (AuthManager.Instance == null) yield break;

        AuthManager.Instance.LinkGoogle((success, errorCode) =>
        {
            if (success)
            {
                LogManager.Log("[SettingSceneManager] Google linked after retry.");
                RefreshLoginUI();
                PopupManager.Instance?.ShowNotification("success", "progress_saved_successfully", "setting_link_google_retry");
            }
            else if (errorCode == AuthManager.ERR_GOOGLE_ALREADY_LINKED)
            {
                // Still 409 – loop: let user pick yet another account
                ShowGoogleConflictWithRetry();
            }
            else
            {
                LogManager.LogWarning($"[SettingSceneManager] LinkGoogle retry failed – errorCode: {errorCode}");
                PopupManager.Instance?.ShowNotification(
                    "error",
                    "failed_to_link_google_account_please_try_again",
                    "setting_link_google_retry"
                );
            }
        });
    }

    // ── Apple conflict retry loop ──────────────────────────────────────────────

    /// <summary>Apple equivalent of ShowGoogleConflictWithRetry.</summary>
    private void ShowAppleConflictWithRetry()
    {
        PopupManager.Instance?.ShowAppleConflict(
            onUseAnother:  () => StartCoroutine(SignOutAndRetryLinkApple()),
            onKeepAsGuest: null
        );
    }

    private IEnumerator SignOutAndRetryLinkApple()
    {
        PopupManager.Instance?.ShowLoading(true);

        // Apple has no native session to sign out of — AppleLoginService.SignOut()
        // just clears the in-memory cached credential triple. In the Editor this is
        // a no-op anyway since fake credentials are reused, same as Google's path.
        Spiro.Shared.AppleLoginService.Instance?.SignOut();
        yield return new WaitForSeconds(3f);

        PopupManager.Instance?.ShowLoading(false);

        if (AuthManager.Instance == null) yield break;

        AuthManager.Instance.LinkApple((success, errorCode) =>
        {
            if (success)
            {
                LogManager.Log("[SettingSceneManager] Apple linked after retry.");
                RefreshLoginUI();
                PopupManager.Instance?.ShowNotification("success", "progress_saved_successfully", "setting_link_apple_retry");
            }
            else if (errorCode == AuthManager.ERR_APPLE_ALREADY_LINKED)
            {
                ShowAppleConflictWithRetry();
            }
            else
            {
                LogManager.LogWarning($"[SettingSceneManager] LinkApple retry failed – errorCode: {errorCode}");
                PopupManager.Instance?.ShowNotification(
                    "error",
                    "failed_to_link_apple_account_please_try_again",
                    "setting_link_apple_retry"
                );
            }
        });
    }

    /// <summary>Set a Toggle value without triggering its onValueChanged listeners.</summary>
    private static void SetToggleSilent(Toggle toggle, bool value)
    {
        if (toggle == null) return;
        toggle.onValueChanged.RemoveAllListeners();
        toggle.isOn = value;
        // Note: listeners are re-added in InitToggles after this call.
    }
}
