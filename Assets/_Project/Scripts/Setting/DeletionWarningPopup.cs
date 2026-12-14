using UnityEngine;
using UnityEngine.UI;
using Utilities;

namespace Spiro.Shared
{
    /// <summary>
    /// Step 1 of account deletion — warns the user what they are about to lose.
    /// Uses frame_dialog_long with three fixed warning paragraphs.
    /// Mirrors: app/Popups/PopupNotification.tsx → PopupDeletionNotification
    /// </summary>
    public class DeletionWarningPopup : MonoBehaviour
    {
        [SerializeField] public Button cancelButton;
        [SerializeField] public Button continueButton;

        private System.Action _onConfirm;
        private System.Action _onCancel;

        public void Configure(System.Action onConfirm, System.Action onCancel = null)
        {
            _onConfirm = onConfirm;
            _onCancel  = onCancel;
        }

        private void Awake()
        {
            if (cancelButton   != null) cancelButton.onClick.AddListener(HandleCancel);
            if (continueButton != null) continueButton.onClick.AddListener(HandleContinue);
            gameObject.SetActive(false);
        }

        public void Show() => gameObject.SetActive(true);
        public void Hide() => gameObject.SetActive(false);

        private void HandleCancel()
        {
            VibrationHelper.Vibrate();
            Hide();
            _onCancel?.Invoke();
        }

        private void HandleContinue()
        {
            VibrationHelper.Vibrate();
            Hide();
            _onConfirm?.Invoke();
        }
    }
}
