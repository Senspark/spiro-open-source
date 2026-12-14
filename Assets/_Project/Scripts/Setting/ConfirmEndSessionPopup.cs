using System;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;
using Utilities;

/// <summary>
/// Confirmation dialog shown when the user taps "End" on <see cref="PopupChooseMode"/> (Pause state).
/// While it is up, PopupChooseMode is hidden. It has two buttons:
///   • btnEnd    → run the end-session action (same as PopupChooseMode's old End button) and close.
///   • btnCancel → close and re-show PopupChooseMode as it was.
/// Both actions are supplied by the caller via <see cref="Configure"/> so this popup stays a dumb
/// yes/no dialog and PopupChooseMode keeps ownership of the session/state logic.
/// </summary>
public class ConfirmEndSessionPopup : MonoBehaviour
{
    [SerializeField] private Button btnCancel;
    [SerializeField] private Button btnEnd;

    // Supplied per-open by PopupManager.ShowConfirmEndSession → PopupChooseMode.
    private Action _onEnd;
    private Action _onCancel;

    private void Awake()
    {
        if (btnEnd) btnEnd.onClick.AddListener(OnEndClicked);
        if (btnCancel) btnCancel.onClick.AddListener(OnCancelClicked);
    }

    private void OnDestroy()
    {
        if (btnEnd) btnEnd.onClick.RemoveListener(OnEndClicked);
        if (btnCancel) btnCancel.onClick.RemoveListener(OnCancelClicked);
    }

    /// <summary>Set the two callbacks for this open. Called by PopupManager before the popup is shown.</summary>
    public void Configure(Action onEnd, Action onCancel)
    {
        _onEnd = onEnd;
        _onCancel = onCancel;
    }

    private void OnEndClicked()
    {
        FtueV3StepAnalytics.TrackMeditationSessionInteraction(FtueV3Interaction.EndSessionEnd);
        VibrationHelper.Vibrate();
        PopupManager.Instance?.HideConfirmEndSession();
        _onEnd?.Invoke();
    }

    private void OnCancelClicked()
    {
        FtueV3StepAnalytics.TrackMeditationSessionInteraction(FtueV3Interaction.EndSessionCancel);
        VibrationHelper.Vibrate();
        PopupManager.Instance?.HideConfirmEndSession();
        _onCancel?.Invoke();
    }
}
