using UnityEngine;
using UnityEngine.UI;
using Utilities;

/// <summary>
/// Attach to a preset-picker button. Clicking it marks its <see cref="preset"/>
/// as the selected preset in EffectManager and tells the parent EffectPopup
/// to move the selector frame here.
/// </summary>
public class EffectButton : MonoBehaviour
{
    public Preset preset;

    private void Awake()
    {
        var button = GetComponent<Button>();
        var popup = GetComponentInParent<EffectPopup>();

        button?.onClick.AddListener(() =>
        {
            VibrationHelper.Vibrate();
            EffectManager.SelectPreset(preset);
            popup?.OnButtonSelected(this);
        });
    }
}
