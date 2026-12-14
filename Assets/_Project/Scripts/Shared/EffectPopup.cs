using Spiro.Shared;
using UnityEngine;
using Utilities;

/// <summary>
/// Root of the effect-preset picker popup. Tracks the EffectButton children
/// and moves the selector frame to whichever one is selected/applied.
/// </summary>
public class EffectPopup : MonoBehaviour
{
    [SerializeField] private RectTransform selectorFrame;

    private EffectButton[] _buttons;

    private void Awake()
    {
        _buttons = GetComponentsInChildren<EffectButton>(true);
    }

    private void OnEnable()
    {
        EffectManager.SelectPreset(EffectManager.CurrentPreset);
        SelectButtonForPreset(EffectManager.CurrentPreset);
    }

    public void OnButtonSelected(EffectButton button) => MoveSelectorTo(button);

    /// <summary>Hook this up to the popup's Apply button.</summary>
    public void Apply(){
        VibrationHelper.Vibrate();
        EffectManager.ApplySelectedPreset();
        PopupManager.Instance?.HideEffect();
    }

    /// <summary>Hook this up to the popup's close button.</summary>
    public void Close()
    {
        if (!MeditateController.Current.IsCompleted)
        {
            var mode = GameModeManager.Instance.UserIntent;
            FunnelTrackingService.Instance.SetFeatureName(mode != GameModeManager.GameMode.None
                ? $"meditate_{mode}"
                : $"meditate");
        }
        VibrationHelper.Vibrate();
        PopupManager.Instance?.HideEffect();
    }

    private void SelectButtonForPreset(Preset preset)
    {
        foreach (var btn in _buttons)
        {
            if (btn.preset == preset)
            {
                MoveSelectorTo(btn);
                break;
            }
        }
    }

    private void MoveSelectorTo(EffectButton button)
    {
        if (selectorFrame == null) return;

        selectorFrame.SetParent(button.transform, false);
        selectorFrame.anchoredPosition = Vector2.zero;
        selectorFrame.SetAsFirstSibling();
    }
}
