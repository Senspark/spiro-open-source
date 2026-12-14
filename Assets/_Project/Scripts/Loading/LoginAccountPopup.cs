using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;
using Utilities;

namespace Spiro.Login
{
    /// <summary>
    /// Lets the user pick Google or Apple. Pure UI — actual login/link logic
    /// is supplied by the caller via Configure() (see ChooseLoginPopup and
    /// SettingSceneManager for the two current use sites).
    ///
    /// Closing without picking either provider (via closeButton / Hide()) never
    /// touches the caller's own buttons — callers only disable their buttons
    /// from inside the Google/Apple callbacks they pass in, so the screen that
    /// opened this popup is left fully interactive when it's dismissed.
    /// </summary>
    public class LoginAccountPopup : MonoBehaviour
    {
        [Header("Buttons")]
        [SerializeField] public Button continueWithGoogleButton;
        [SerializeField] public Button continueWithAppleButton;

        [Header("Optional Close Button")]
        [SerializeField] public Button closeButton;

        private System.Action _onGoogleChosen;
        private System.Action _onAppleChosen;
        private System.Action _onClosed;

        public void Configure(System.Action onGoogleChosen, System.Action onAppleChosen, System.Action onClosed = null)
        {
            _onGoogleChosen = onGoogleChosen;
            _onAppleChosen  = onAppleChosen;
            _onClosed       = onClosed;
            SetButtonsInteractable(true);
            ApplyApplePlatformGate();
        }

        private void Awake()
        {
            if (continueWithGoogleButton != null)
                continueWithGoogleButton.onClick.AddListener(HandleGoogleClicked);

            if (continueWithAppleButton != null)
                continueWithAppleButton.onClick.AddListener(HandleAppleClicked);

            if (closeButton != null)
                closeButton.onClick.AddListener(HandleCloseClicked);

            ApplyApplePlatformGate();
        }

        /// <summary>Hides this popup without invoking the Google/Apple callbacks. Safe to call from anywhere (e.g. a back button).</summary>
        public void Hide()
        {
            PopupManager.Instance?.Hide(PopupManager.LoginAccount);
        }

        private void HandleGoogleClicked()
        {
            VibrationHelper.Vibrate();
            Hide();
            _onGoogleChosen?.Invoke();
        }

        private void HandleAppleClicked()
        {
#if UNITY_IOS || UNITY_EDITOR     
            VibrationHelper.Vibrate();
            Hide();
            _onAppleChosen?.Invoke();
#endif
        }

        private void HandleCloseClicked()
        {
            FunnelTrackingService.Instance.SetFeatureName("");
            VibrationHelper.Vibrate();
            Hide();
            _onClosed?.Invoke();
        }

        private void SetButtonsInteractable(bool on)
        {
            if (continueWithGoogleButton != null) continueWithGoogleButton.interactable = on;
            if (continueWithAppleButton  != null) continueWithAppleButton.interactable  = on;
            if (closeButton              != null) closeButton.interactable              = on;
        }

        /// <summary>Sign in with Apple only exists on iOS (and in the Editor, for testing) — hide the button everywhere else.</summary>
        private void ApplyApplePlatformGate()
        {
            if (continueWithAppleButton == null) return;
#if UNITY_IOS || UNITY_EDITOR
            continueWithAppleButton.gameObject.SetActive(true);
#else
            continueWithAppleButton.gameObject.SetActive(false);
#endif
        }
    }
}
