using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System;
using Spiro.Shared;

public class ConfirmationPopup : MonoBehaviour
{
    [Header("UI References")]
    [SerializeField] private TMP_Text titleText;
    [SerializeField] private TMP_Text messageText;
    
    [SerializeField] private Button confirmButton;
    [SerializeField] private TMP_Text confirmButtonLabel;
    
    [SerializeField] private Button cancelButton;
    [SerializeField] private TMP_Text cancelButtonLabel;

    private Action _onConfirm;
    private Action _onCancel;

    private void Awake()
    {
        if (confirmButton != null)
            confirmButton.onClick.AddListener(OnConfirmClicked);

        if (cancelButton != null)
            cancelButton.onClick.AddListener(OnCancelClicked);
    }

    public void Configure(string titleKey, string messageKey, string confirmKey, string cancelKey, Action onConfirm, Action onCancel)
    {
        SetText(titleText, titleKey);
        SetText(messageText, messageKey);
        
        SetText(confirmButtonLabel, confirmKey);
        SetText(cancelButtonLabel, cancelKey);

        _onConfirm = onConfirm;
        _onCancel = onCancel;
    }

    private void SetText(TMP_Text txtObj, string key)
    {
        if (txtObj == null) return;
        
        var localizedText = txtObj.GetComponent<Spiro.Localization.LocalizedText>();
        if (localizedText != null)
        {
            localizedText.SetText(key);
        }
        else
        {
            txtObj.text = Spiro.Localization.LocalizationService.Resolve(key) ?? key;
        }
    }

    private void OnConfirmClicked()
    {
        Utilities.VibrationHelper.Vibrate();
        PopupManager.Instance?.Hide(PopupManager.ConfirmationPopup);
        _onConfirm?.Invoke();
    }

    private void OnCancelClicked()
    {
        Utilities.VibrationHelper.Vibrate();
        PopupManager.Instance?.Hide(PopupManager.ConfirmationPopup);
        _onCancel?.Invoke();
    }
}
