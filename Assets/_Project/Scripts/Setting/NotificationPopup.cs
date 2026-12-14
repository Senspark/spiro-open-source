using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System;
using Spiro.Localization;
using Utilities;

/// <summary>
/// General-purpose notification / confirmation popup.
///
/// Two display modes (matches React PopupNotification.tsx):
///
///   Info mode  (onConfirm == null)
///     └─ Single green "OK" button centered.
///
///   Confirm mode  (onConfirm != null)
///     ├─ "No"  button  ← orange (button_orange_medium) – calls OnClose
///     └─ "Yes" button  ← green  (button_green_medium)  – calls OnConfirm
///
/// Call Configure() before Show() to set content and callbacks.
/// </summary>
public class NotificationPopup : MonoBehaviour
{
    [Header("UI References")]
    public TMP_Text titleText;
    public TMP_Text messageText;

    // ── Confirm ("Yes") button — shown only in confirm mode ──────────────────
    public Button   confirmButton;
    public TMP_Text confirmButtonLabel;

    // ── Close ("OK" / "No") button — always shown ─────────────────────────────
    public Button   closeButton;
    public TMP_Text closeButtonLabel;
    public Image    closeButtonImage;   // swapped to orange sprite in confirm mode

    // ── Sprites — wired by the builder ────────────────────────────────────────
    [Header("Button Sprites")]
    public Sprite spriteGreen;    // button_green_medium
    public Sprite spriteOrange;   // button_orange_medium

    private Action _onConfirm;
    private Action _onClose;

    private LocalizedText _titleLocalized;
    private LocalizedText _messageLocalized;
    private LocalizedText _confirmButtonLabelLocalized;
    private LocalizedText _closeButtonLabelLocalized;

    private void Awake()
    {
        _titleLocalized              = titleText          != null ? titleText.GetComponent<LocalizedText>()          : null;
        _messageLocalized            = messageText         != null ? messageText.GetComponent<LocalizedText>()       : null;
        _confirmButtonLabelLocalized = confirmButtonLabel  != null ? confirmButtonLabel.GetComponent<LocalizedText>() : null;
        _closeButtonLabelLocalized   = closeButtonLabel    != null ? closeButtonLabel.GetComponent<LocalizedText>()   : null;

        // Confirm button starts hidden; Configure() enables it when needed
        if (confirmButton != null)
            confirmButton.gameObject.SetActive(false);

        if (closeButton != null)
            closeButton.onClick.AddListener(OnClose);

        if (confirmButton != null)
            confirmButton.onClick.AddListener(OnConfirm);

        gameObject.SetActive(false);
    }

    // ── Public API ─────────────────────────────────────────────────────────────

    /// <summary>Configure the popup content and button mode.</summary>
    /// <param name="title">Header text (e.g. "confirm", "error", "success").</param>
    /// <param name="message">Body text.</param>
    /// <param name="onConfirm">
    ///   When non-null the popup enters Confirm mode:
    ///   "No" (orange) dismisses, "Yes" (green) calls this callback.
    ///   When null the popup shows a single "OK" (green) button.
    /// </param>
    /// <param name="onClose">Called when the dismiss / "No" / "OK" button is pressed.</param>
    /// <param name="confirmLabel">Label for the confirm ("Yes") button (default: "Yes").</param>
    public void Configure(string title, string message,
        Action onConfirm = null, Action onClose = null,
        string confirmLabel = "yes")
    {
        if (_titleLocalized != null) _titleLocalized.SetText(title);
        else if (titleText != null) titleText.text = title;

        if (_messageLocalized != null) _messageLocalized.SetText(message);
        else if (messageText != null) messageText.text = message;

        _onConfirm = onConfirm;
        _onClose   = onClose;

        bool hasConfirm = onConfirm != null;

        // ── Confirm ("Yes") button ────────────────────────────────────────────
        if (confirmButton != null)
        {
            confirmButton.gameObject.SetActive(hasConfirm);
            if (_confirmButtonLabelLocalized != null) _confirmButtonLabelLocalized.SetText(confirmLabel);
            else if (confirmButtonLabel != null) confirmButtonLabel.text = confirmLabel;
        }

        // ── Close button: "No" (orange) in confirm mode, "OK" (green) in info mode ──
        var closeLabel = hasConfirm ? "No" : "OK";
        if (_closeButtonLabelLocalized != null) _closeButtonLabelLocalized.SetText(hasConfirm ? "no" : "ok");
        else if (closeButtonLabel != null) closeButtonLabel.text = closeLabel;

        if (closeButtonImage != null)
        {
            if (hasConfirm && spriteOrange != null)
                closeButtonImage.sprite = spriteOrange;
            else if (!hasConfirm && spriteGreen != null)
                closeButtonImage.sprite = spriteGreen;
        }
    }

    public void Show()
    {
        gameObject.SetActive(true);
    }

    public void Hide()
    {
        gameObject.SetActive(false);
    }

    // ── Private handlers ───────────────────────────────────────────────────────

    private void OnClose()
    {
        VibrationHelper.Vibrate();
        Hide();
        _onClose?.Invoke();
    }

    private void OnConfirm()
    {
        VibrationHelper.Vibrate();
        Hide();
        _onConfirm?.Invoke();
    }
}
