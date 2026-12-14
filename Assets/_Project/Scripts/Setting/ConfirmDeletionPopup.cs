using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System;
using Spiro.Localization;
using Utilities;

namespace Spiro.Shared
{
    /// <summary>
    /// Two-step account-deletion confirmation.
    /// Step 1 (DeletionWarningPopup): ConfigureWarning  — simple "are you sure?" no input.
    /// Step 2 (ConfirmDeletionPopup): ConfigureFinalConfirm — user must type "DELETE".
    ///
    /// deleteButtonImage swaps between button_grey_medium (disabled) and
    /// button_orange_medium (enabled) as the user types.
    /// </summary>
    public class ConfirmDeletionPopup : MonoBehaviour
    {
        [Header("UI References")]
        [SerializeField] public TMP_Text       titleText;
        [SerializeField] public TMP_Text       messageText;
        [SerializeField] public GameObject     inputBG;
        [SerializeField] public TMP_InputField confirmInput;
        [SerializeField] public Button         cancelButton;
        [SerializeField] public Button         deleteButton;
        [SerializeField] public Image          deleteButtonImage;

        [SerializeField] private Sprite spriteOrange;
        [SerializeField] private Sprite spriteGrey;

        private Action _onConfirm;
        private Action _onCancel;
        private bool _isFinalConfirm;

        private LocalizedText _titleLocalized;
        private LocalizedText _messageLocalized;

        private void Awake()
        {
            _titleLocalized   = titleText   != null ? titleText.GetComponent<LocalizedText>()   : null;
            _messageLocalized = messageText != null ? messageText.GetComponent<LocalizedText>() : null;

            if (cancelButton != null) cancelButton.onClick.AddListener(HandleCancel);
            if (deleteButton != null) deleteButton.onClick.AddListener(HandleDelete);
            if (confirmInput != null) confirmInput.onValueChanged.AddListener(OnInputChanged);

            gameObject.SetActive(false);
        }

        /// <summary>Step 1 — simple warning with Proceed/Cancel, no text input.</summary>
        public void ConfigureWarning(Action onConfirm, Action onClose = null)
        {
            _isFinalConfirm = false;
            _onConfirm = onConfirm;
            _onCancel  = onClose;

            SetLabel(titleText, _titleLocalized, "delete_account");
            SetLabel(messageText, _messageLocalized,
                "this_will_permanently_delete_your_account_and_all_associated_data_this_action_cannot_be_undone");
            if (inputBG != null) inputBG.SetActive(false);

            if (deleteButton != null) deleteButton.interactable = true;
            if (deleteButtonImage != null && spriteOrange != null)
                deleteButtonImage.sprite = spriteOrange;

            var lbl = deleteButton?.GetComponentInChildren<TMP_Text>();
            SetLabel(lbl, lbl != null ? lbl.GetComponent<LocalizedText>() : null, "proceed");
        }

        /// <summary>Step 2 — requires typing "DELETE" to confirm.</summary>
        public void ConfigureFinalConfirm(Action onConfirm, Action onCancel = null)
        {
            _isFinalConfirm = true;
            _onConfirm = onConfirm;
            _onCancel  = onCancel;

            SetLabel(titleText, _titleLocalized, "confirm_delete");
            SetLabel(messageText, _messageLocalized,
                "if_you_want_to_delete_your_account_type_delete_into_the_field_below");
            if (inputBG != null) inputBG.SetActive(true);
            if (confirmInput != null) confirmInput.text = "";

            if (deleteButton != null) deleteButton.interactable = false;
            if (deleteButtonImage != null && spriteGrey != null)
                deleteButtonImage.sprite = spriteGrey;

            var lbl = deleteButton?.GetComponentInChildren<TMP_Text>();
            SetLabel(lbl, lbl != null ? lbl.GetComponent<LocalizedText>() : null, "delete");
        }

        private static void SetLabel(TMP_Text target, LocalizedText localized, string text)
        {
            if (localized != null) localized.SetText(text);
            else if (target != null) target.text = LocalizationService.Resolve(text) ?? text;
        }

        public void Show() => gameObject.SetActive(true);
        public void Hide() => gameObject.SetActive(false);

        private void OnInputChanged(string value)
        {
            bool confirmed = value.Trim().ToUpper() == "DELETE";
            if (deleteButton != null) deleteButton.interactable = confirmed;
            if (deleteButtonImage != null)
                deleteButtonImage.sprite = confirmed ? spriteOrange : spriteGrey;
        }

        private void HandleCancel()
        {
            VibrationHelper.Vibrate();
            Hide();
            _onCancel?.Invoke();
        }

        private void HandleDelete()
        {
            if (_isFinalConfirm)
            {
                string input = confirmInput != null ? confirmInput.text.Trim().ToUpper() : "";
                if (input != "DELETE") return;
            }
            VibrationHelper.Vibrate();
            Hide();
            _onConfirm?.Invoke();
        }
    }
}
