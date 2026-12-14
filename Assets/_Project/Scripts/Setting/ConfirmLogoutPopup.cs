using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System;
using Spiro.Localization;

/// <summary>
/// "You will lose your progress if you sign out. Do you want to continue?"
/// Confirm = proceed with sign-out.  Cancel = dismiss.
/// </summary>
public class ConfirmLogoutPopup : MonoBehaviour
{
    [Header("UI References")]
    public TMP_Text messageText;
    public Button   confirmButton;
    public Button   cancelButton;

    private Action _onConfirm;
    private LocalizedText _messageLocalized;

    private static readonly string DefaultMessage =
        "You will lose your progress if you sign out. Do you want to continue?";

    private void Awake()
    {
        _messageLocalized = messageText != null ? messageText.GetComponent<LocalizedText>() : null;

        if (confirmButton != null) confirmButton.onClick.AddListener(OnConfirm);
        if (cancelButton  != null) cancelButton.onClick.AddListener(OnCancel);
        gameObject.SetActive(false);
    }

    // ── Public API ─────────────────────────────────────────────────────────────

    public void Configure(Action onConfirm)
    {
        _onConfirm = onConfirm;
        if (_messageLocalized != null) _messageLocalized.SetText("you_will_lose_your_progress_if_you_sign_out_do_you_want_to_continue");
        else if (messageText != null) messageText.text = DefaultMessage;
    }

    public void Show()  => gameObject.SetActive(true);
    public void Hide()  => gameObject.SetActive(false);

    // ── Private handlers ───────────────────────────────────────────────────────

    private void OnConfirm()
    {
        Hide();
        _onConfirm?.Invoke();
    }

    private void OnCancel() => Hide();
}
