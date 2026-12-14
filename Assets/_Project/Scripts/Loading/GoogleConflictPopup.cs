using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Shared;
using Utilities;

namespace Spiro.Login
{
    /// <summary>
    /// Shown when POST /api/link_google returns 409 — the Google account is already
    /// tied to a different Spiro account.
    /// Bypass mode: no server calls. "Continue as guest" just hides this popup.
    /// "Login another account" clears credentials and re-shows ChooseLogin.
    /// </summary>
    public class GoogleConflictPopup : MonoBehaviour
    {
        [SerializeField] public Button   continueAsGuestButton;
        [SerializeField] public Button   loginAnotherAccountButton;
        [SerializeField] public TMP_Text loginAnotherButtonLabel;

        private bool _isProcessing;
        private System.Action _onUseAnotherOverride;
        private System.Action _onKeepAsGuestOverride;
        private string _loginAnotherLabel = "Login another\n account";

        private void Awake()
        {
            continueAsGuestButton.onClick.AddListener(HandleContinueAsGuest);
            loginAnotherAccountButton.onClick.AddListener(HandleLoginAnotherAccount);
        }

        /// <summary>
        /// Inject custom callbacks and optional button label for use-another-account and keep-as-guest.
        /// When set, overrides the default Loading-scene behavior.
        /// </summary>
        public void Configure(System.Action onUseAnother, System.Action onKeepAsGuest, string loginAnotherLabel = null)
        {
            _onUseAnotherOverride  = onUseAnother;
            _onKeepAsGuestOverride = onKeepAsGuest;
            if (loginAnotherLabel != null)
                _loginAnotherLabel = loginAnotherLabel;
            if (loginAnotherButtonLabel != null)
                loginAnotherButtonLabel.text = _loginAnotherLabel;
        }

        private void HandleContinueAsGuest()
        {
            VibrationHelper.Vibrate();
            PopupManager.Instance.Hide(PopupManager.GoogleConflict);
            var cb = _onKeepAsGuestOverride;
            _onUseAnotherOverride  = null;
            _onKeepAsGuestOverride = null;
            cb?.Invoke();
        }

        private void HandleLoginAnotherAccount()
        {
            if (_isProcessing) return;
            _isProcessing = true;
            SetProcessing(true);

            VibrationHelper.Vibrate();
            PopupManager.Instance.Hide(PopupManager.GoogleConflict);
            _isProcessing = false;
            SetProcessing(false);

            if (_onUseAnotherOverride != null)
            {
                var cb = _onUseAnotherOverride;
                _onUseAnotherOverride  = null;
                _onKeepAsGuestOverride = null;
                cb.Invoke();
            }
            else
            {
                // Default (Loading scene) behavior: clear credentials and re-show ChooseLogin
                UserService.Instance?.ClearUserData();
                PopupManager.Instance.ShowChooseLogin(
                    onAccountChosen: () => { },
                    onGuestChosen:   () => { },
                    source:          "google_conflict_retry"
                );
            }
        }

        private void SetProcessing(bool processing)
        {
            if (loginAnotherButtonLabel != null)
                loginAnotherButtonLabel.text = processing ? "Processing..." : _loginAnotherLabel;
            continueAsGuestButton.interactable     = !processing;
            loginAnotherAccountButton.interactable = !processing;
        }

        private IEnumerator ReflashPopup()
        {
            gameObject.SetActive(false);
            yield return new WaitForSeconds(0.5f);
            gameObject.SetActive(true);
            _isProcessing = false;
            SetProcessing(false);
        }
    }
}
