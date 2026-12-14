using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Shared;
using Utilities;

namespace Spiro.Login
{
    /// <summary>
    /// Shown at first launch when no credentials exist in SaveManager.
    /// "Continue with account" calls GoogleLoginService.LoginGoogle directly —
    /// on device this triggers the Google OAuth UI; in the Unity Editor
    /// hardcoded test credentials are used so a real server call is made with
    /// no extra UI (mirrors the React WebLoginService pattern).
    /// </summary>
    public class ChooseLoginPopup : MonoBehaviour
    {
        [Header("Main Buttons")]
        [SerializeField] public Button continueWithAccountButton;
        [SerializeField] public Button playAsGuestButton;
        [SerializeField] public Button closeButton;

        [Header("Bypass Panel (unused – kept for prefab compatibility)")]
        [SerializeField] public GameObject bypassPanel;
        [SerializeField] public TMP_InputField bypassInputField;
        [SerializeField] public Button bypassLoginButton;
        [SerializeField] public Button bypassCancelButton;

        private System.Action _onAccountChosen;
        private System.Action _onGuestChosen;
        private System.Action _onClose;
        // When false, "Play as Guest" skips PerformGuestLogin and just dismisses. Used by the FTUE
        // login offer, where the user is already a guest — re-running guest login there would
        // SeedDefaultsAndPush() and wipe earned achievement counts (e.g. AquariumCurator).
        private bool _performGuestLogin = true;

        public void Configure(System.Action onAccountChosen, System.Action onGuestChosen, bool showCloseButton = false, System.Action onClose = null, bool performGuestLogin = true)
        {
            _onAccountChosen    = onAccountChosen;
            _onGuestChosen      = onGuestChosen;
            _onClose            = onClose;
            _performGuestLogin  = performGuestLogin;
            SetButtonsInteractable(true);
            if (bypassPanel != null) bypassPanel.SetActive(false);
            
            if (closeButton != null)
            {
                closeButton.gameObject.SetActive(showCloseButton);
            }
        }

        private void Awake()
        {
            continueWithAccountButton.onClick.AddListener(HandleContinueWithAccount);
            playAsGuestButton.onClick.AddListener(HandlePlayAsGuest);
            if (closeButton != null) closeButton.onClick.AddListener(HandleClose);
        }

        private void HandleClose()
        {
            VibrationHelper.Vibrate();
            PopupManager.Instance?.Hide(PopupManager.ChooseLogin);
            _onClose?.Invoke();
        }

        private void HandleContinueWithAccount()
        {
            VibrationHelper.Vibrate();
            PopupManager.Instance?.Hide(PopupManager.ChooseLogin);
#if UNITY_ANDROID && !UNITY_EDITOR
            // Apple Sign-In doesn't exist on Android — skip the provider picker
            // and go straight to Google login.
            LoginWithGoogle();
#else
            PopupManager.Instance?.ShowLoginAccount(
                onGoogleChosen: LoginWithGoogle,
                onAppleChosen:  HandleContinueWithApple,
                source:         "choose_login_continue_with_account",
                onClosed:       ShowSelf
            );
#endif
        }

        /// <summary>Re-shows this popup (e.g. the user closed LoginAccountPopup without picking a provider).</summary>
        private void ShowSelf()
        {
            PopupManager.Instance?.Show(PopupManager.ChooseLogin, "login_account_popup_closed");
        }

        private void LoginWithGoogle()
        {
            SetButtonsInteractable(false);

            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                ShowSelf();
                PopupManager.Instance?.ShowNotification(
                    "no_connection",
                    "no_network_connection_please_connect_to_the_internet_to_continue",
                    "login_google"
                );
                SetButtonsInteractable(true);
                return;
            }

            if (GoogleLoginService.Instance == null)
            {
                LogManager.LogWarning("[ChooseLoginPopup] GoogleLoginService not available.");
                LogLoginFailed("google", "service_unavailable", "login");
                ShowSelf();
                SetButtonsInteractable(true);
                return;
            }

            PopupManager.Instance?.ShowLoading(true);

            // In the Unity Editor, GoogleLoginService.LoginGoogle uses hardcoded test
            // credentials and calls the real server — no extra UI needed.
            // On device, this will trigger the Google OAuth sign-in screen.
            GoogleLoginService.Instance.LoginGoogle((success, errorCode) =>
            {
                if (success)
                {
                    //DevHoang: Reset for new account — reset main + fusion tutorials, but PRESERVE the
                    // walking / star-core / kcal states LoadFromServerAsync just pulled. A guest who already
                    // earned star cores and links a fresh Google account still runs the server restore
                    // here, so defaulting those to 0 would re-trigger the star-core tutorial the server
                    // already marked Done. (Genuinely new accounts already have 0, so this is a no-op.)
                    int walking  = (int)(UserService.Instance?.WalkingTutorialState  ?? WalkingTutorialState.NotShow);
                    int starCore = (int)(UserService.Instance?.StarCoreTutorialState ?? StarCoreTutorialState.NotShow);
                    int kcal     = (int)(UserService.Instance?.KcalTutorialState     ?? KcalTutorialState.NotShow);
                    UserService.Instance?.ApplyServerTutorialData(0, 0, walking, starCore, kcal);

                    LogManager.Log("[ChooseLoginPopup] Google login successful.");
                    _ = ServerApiCall.Instance?.Login();
                    AnalyticsManager.Instance?.LogEvent(AnalyticEvent.LoginGoogle, new Dictionary<string, object>
                    {
                        { "user_name", UserService.Instance?.GetUserName() }
                    });
                    // Not the AlreadyLinked branch, so this is a brand-new account → sign-up.
                    AnalyticsManager.Instance?.LogEvent(AnalyticEvent.Register, new Dictionary<string, object>
                    {
                        { "method",    "google" },
                        { "user_name", UserService.Instance?.GetUserName() }
                    });
                    PopupManager.Instance?.ShowLoading(false);
                    PopupManager.Instance?.Hide(PopupManager.ChooseLogin);
                    _onAccountChosen?.Invoke();
                }
                else if (errorCode == ErrorCodes.GoogleAccountAlreadyLinked)
                {
                    // Account already linked to cloud data — force-login to load it (mirrors React PopupChooseLogin)
                    LogManager.Log("[ChooseLoginPopup] Google account already linked, force loading cloud data.");
                    GoogleLoginService.Instance.ForceLoginGoogle((forceSuccess, forceErrorCode) =>
                    {
                        if (forceSuccess)
                        {
                            //DevHoang: Update for old account — force main + fusion tutorials to Done,
                            // but PRESERVE the walking / star-core / kcal states LoadFromServerAsync just pulled.
                            // Passing only two args reset those to NotShow(0) and pushed 0 back to the
                            // server, so a later star-core-earning session re-triggered the star-core
                            // tutorial the server had already marked Done.
                            int walking  = (int)(UserService.Instance?.WalkingTutorialState  ?? WalkingTutorialState.NotShow);
                            int starCore = (int)(UserService.Instance?.StarCoreTutorialState ?? StarCoreTutorialState.NotShow);
                            int kcal     = (int)(UserService.Instance?.KcalTutorialState     ?? KcalTutorialState.NotShow);
                            UserService.Instance?.ApplyServerTutorialData((int)TutorialMainState.Done, (int)FusionTutorialMainState.Done, walking, starCore, kcal);
                            UserService.Instance?.PushTutorialToServer();

                            LogManager.Log("[ChooseLoginPopup] Force login successful, cloud data loaded.");
                            _ = ServerApiCall.Instance?.Login();
                            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.LoginGoogle, new Dictionary<string, object>
                            {
                                { "user_name", UserService.Instance?.GetUserName() }
                            });
                            PopupManager.Instance?.ShowLoading(false);
                            PopupManager.Instance?.Hide(PopupManager.ChooseLogin);
                            _onAccountChosen?.Invoke();
                        }
                        else
                        {
                            LogManager.LogWarning($"[ChooseLoginPopup] Force login failed – errorCode: {forceErrorCode}");
                            LogLoginFailed("google", forceErrorCode, "force_login");
                            PopupManager.Instance?.ShowLoading(false);
                            ShowSelf();
                            PopupManager.Instance?.ShowNotification(
                                "error",
                                "failed_to_connect_to_the_server_please_try_again_later",
                                "login_google"
                            );
                            SetButtonsInteractable(true);
                        }
                    });
                }
                else
                {
                    LogManager.LogWarning($"[ChooseLoginPopup] Google login failed – errorCode: {errorCode}");
                    LogLoginFailed("google", errorCode, "login");
                    PopupManager.Instance?.ShowLoading(false);
                    ShowSelf();
                    PopupManager.Instance?.ShowNotification(
                        "error",
                        "failed_to_sign_in_with_google_please_try_again",
                        "login_google"
                    );
                    SetButtonsInteractable(true);
                }
            });
        }

        private void HandleContinueWithApple()
        {
            VibrationHelper.Vibrate();
            SetButtonsInteractable(false);

            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                ShowSelf();
                PopupManager.Instance?.ShowNotification(
                    "no_connection",
                    "no_network_connection_please_connect_to_the_internet_to_continue",
                    "login_apple"
                );
                SetButtonsInteractable(true);
                return;
            }

            if (AppleLoginService.Instance == null)
            {
                LogManager.LogWarning("[ChooseLoginPopup] AppleLoginService not available.");
                LogLoginFailed("apple", "service_unavailable", "login");
                ShowSelf();
                SetButtonsInteractable(true);
                return;
            }

            PopupManager.Instance?.ShowLoading(true);

            // In the Unity Editor, AppleLoginService.LoginApple uses hardcoded test
            // credentials and calls the real server — no extra UI needed.
            // On device, this will trigger the Sign in with Apple sheet.
            AppleLoginService.Instance.LoginApple((success, errorCode) =>
            {
                if (success)
                {
                    // Reset main + fusion tutorials, but PRESERVE the walking / star-core / kcal states
                    // LoadFromServerAsync just pulled (see the Google new-account note) — defaulting
                    // them to 0 would re-trigger the star-core tutorial for a guest-with-progress link.
                    int walking  = (int)(UserService.Instance?.WalkingTutorialState  ?? WalkingTutorialState.NotShow);
                    int starCore = (int)(UserService.Instance?.StarCoreTutorialState ?? StarCoreTutorialState.NotShow);
                    int kcal     = (int)(UserService.Instance?.KcalTutorialState     ?? KcalTutorialState.NotShow);
                    UserService.Instance?.ApplyServerTutorialData(0, 0, walking, starCore, kcal);

                    LogManager.Log("[ChooseLoginPopup] Apple login successful.");
                    _ = ServerApiCall.Instance?.Login();
                    AnalyticsManager.Instance?.LogEvent(AnalyticEvent.LoginApple, new Dictionary<string, object>
                    {
                        { "user_name", UserService.Instance?.GetUserName() }
                    });
                    // Not the AlreadyLinked branch, so this is a brand-new account → sign-up.
                    AnalyticsManager.Instance?.LogEvent(AnalyticEvent.Register, new Dictionary<string, object>
                    {
                        { "method",    "apple" },
                        { "user_name", UserService.Instance?.GetUserName() }
                    });
                    PopupManager.Instance?.ShowLoading(false);
                    PopupManager.Instance?.Hide(PopupManager.ChooseLogin);
                    _onAccountChosen?.Invoke();
                }
                else if (errorCode == ErrorCodes.AppleAccountAlreadyLinked)
                {
                    // Account already linked to cloud data — force-login to load it (mirrors the Google flow)
                    LogManager.Log("[ChooseLoginPopup] Apple account already linked, force loading cloud data.");
                    AppleLoginService.Instance.ForceLoginApple((forceSuccess, forceErrorCode) =>
                    {
                        if (forceSuccess)
                        {
                            // Force main + fusion tutorials to Done, but PRESERVE the walking / star-core /
                            // kcal states LoadFromServerAsync just pulled (see the Google force-login note) —
                            // passing only two args reset them to NotShow(0) and pushed 0 back to the server.
                            int walking  = (int)(UserService.Instance?.WalkingTutorialState  ?? WalkingTutorialState.NotShow);
                            int starCore = (int)(UserService.Instance?.StarCoreTutorialState ?? StarCoreTutorialState.NotShow);
                            int kcal     = (int)(UserService.Instance?.KcalTutorialState     ?? KcalTutorialState.NotShow);
                            UserService.Instance?.ApplyServerTutorialData((int)TutorialMainState.Done, (int)FusionTutorialMainState.Done, walking, starCore, kcal);
                            UserService.Instance?.PushTutorialToServer();

                            LogManager.Log("[ChooseLoginPopup] Apple force login successful, cloud data loaded.");
                            _ = ServerApiCall.Instance?.Login();
                            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.LoginApple, new Dictionary<string, object>
                            {
                                { "user_name", UserService.Instance?.GetUserName() }
                            });
                            PopupManager.Instance?.ShowLoading(false);
                            PopupManager.Instance?.Hide(PopupManager.ChooseLogin);
                            _onAccountChosen?.Invoke();
                        }
                        else
                        {
                            LogManager.LogWarning($"[ChooseLoginPopup] Apple force login failed – errorCode: {forceErrorCode}");
                            LogLoginFailed("apple", forceErrorCode, "force_login");
                            PopupManager.Instance?.ShowLoading(false);
                            ShowSelf();
                            PopupManager.Instance?.ShowNotification(
                                "error",
                                "failed_to_connect_to_the_server_please_try_again_later",
                                "login_apple"
                            );
                            SetButtonsInteractable(true);
                        }
                    });
                }
                else
                {
                    LogManager.LogWarning($"[ChooseLoginPopup] Apple login failed – errorCode: {errorCode}");
                    LogLoginFailed("apple", errorCode, "login");
                    PopupManager.Instance?.ShowLoading(false);
                    ShowSelf();
                    PopupManager.Instance?.ShowNotification(
                        "error",
                        "failed_to_sign_in_with_apple_please_try_again",
                        "login_apple"
                    );
                    SetButtonsInteractable(true);
                }
            });
        }

        // Login failures previously only reached the console — so a provider outage or a bad
        // client config looked identical to "nobody logged in today" in the funnel.
        private static void LogLoginFailed(string provider, string errorCode, string stage)
        {
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.LoginFailed, new Dictionary<string, object>
            {
                { "provider",   provider },
                { "error_code", errorCode ?? "unknown" },
                { "stage",      stage },
            });
        }

        private void HandlePlayAsGuest()
        {
            VibrationHelper.Vibrate();
            SetButtonsInteractable(false);

            // Skip the full guest-login setup when the caller opted out (FTUE login offer): the user
            // is already a guest there, so re-seeding would reset their achievement data. Just dismiss
            // and let the callback finish the flow.
            if (_performGuestLogin)
                PerformGuestLogin();

            PopupManager.Instance.Hide(PopupManager.ChooseLogin);
            SetButtonsInteractable(true);
            _onGuestChosen?.Invoke();
        }

        /// <summary>
        /// Creates a local guest account and performs the full guest-login setup
        /// (server registration, tutorial/playtime reset, achievement seeding, background).
        /// Shared by the "Continue as Guest" button and the boot auto-guest path
        /// (<see cref="Spiro.Loading.LoadingSceneManager"/>) so both behave identically.
        /// UI concerns (vibration, popup hide, button state) stay at the call site.
        /// </summary>
        public static void PerformGuestLogin()
        {
            // Create local guest account (no clientSecret yet — registration happens lazily)
            if (UserService.Instance != null)
            {
                UserService.Instance.CreateGuestAccount();
            }
            else
            {
                string guestName = "guest_" + System.Guid.NewGuid().ToString("N").Substring(0, 8);
                var d = SaveManager.Get<UserCredentialsSaveData>();
                d.guestName = guestName;
                d.userName  = guestName;
                SaveManager.Save(d);
                SaveManager.Flush();
            }

            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.LoginGuest, new Dictionary<string, object>
            {
                { "guest_name", UserService.Instance?.GetGuestName() },
                { "user_name",  UserService.Instance?.GetUserName() }
            });

            // Register with server, then let it know this session is active.
            // Fire-and-forget: navigation doesn't wait on either call (MakeSureAuthenticate
            // lazily retries registration on first API push if this fails).
            if (ServerApiCall.Instance != null)
            {
                AnalyticsManager.Instance?.LogEvent(AnalyticEvent.Register, new Dictionary<string, object>
                {
                    { "method",     "guest" },
                    { "guest_name", UserService.Instance?.GetGuestName() },
                    { "user_name",  UserService.Instance?.GetUserName() }
                });
                _ = RegisterGuestThenLoginAsync();
            }

            MeditationManager.Instance.ApplyServerPlaytimeData(0f);
            UserService.Instance?.ApplyServerTutorialData(0, 0);
            Meditation.StreakManager.Instance?.ClearData();
            SpiritLevelManager.Instance?.ClearData();
            // Seed the default achievement entries, re-derive the singleton-backed records
            // (SuperLevel, LongestStreak) from the now-reset singletons, and push the seeded data to
            // the server once so this guest's achievements are stored server-side (no account restore
            // exists for a guest).
            AchievementManager.Instance?.SeedDefaultsAndPush();

            BackgroundAnimation.Instance?.PlayBackground();

            LogManager.Log("[ChooseLoginPopup] Playing as guest.");
        }

        private static async Task RegisterGuestThenLoginAsync()
        {
            var response = await ServerApiCall.Instance.Register();
            if (response.Success)
            {
                _ = ServerApiCall.Instance.Login();
            }
        }

        private void SetButtonsInteractable(bool on)
        {
            continueWithAccountButton.interactable = on;
            playAsGuestButton.interactable         = on;
        }
    }
}
