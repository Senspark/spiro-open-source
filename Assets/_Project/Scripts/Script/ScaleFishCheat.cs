using Spiro.Shared;
using Spiro.Localization;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class ScaleFishCheat : MonoBehaviour
{
    [SerializeField] private Slider scaleSlider;
    [SerializeField] private TextMeshProUGUI scaleLabel;

    private Transform fishTrf;
    private string fishName = "Fish_name";
    private float fishScale = 0.1f;

    // Constants
    private const float MIN_SCALE = 0f;
    private const float MAX_SCALE = 0.2f;
    private const float STEP = 0.01f;

    private void OnEnable()
    {
        // 0.1 maps to 0.5 progress
        scaleSlider.value = 0.1f / MAX_SCALE;
        scaleLabel.text = LocalizationService.Format("fish_scale_debug", fishName, fishScale);

        EventManager.Instance.On<CheatScaleFishData>(EventKey.ScaleFish, OnSetScaleFish);
        scaleSlider.onValueChanged.AddListener(OnSliderChange);
    }

    private void OnDisable()
    {
        EventManager.Instance.Off<CheatScaleFishData>(EventKey.ScaleFish, OnSetScaleFish);
        scaleSlider.onValueChanged.RemoveListener(OnSliderChange);
    }

    private void OnSliderChange(float progress)
    {
        if (fishTrf == null) return;

        var rawValue = progress * MAX_SCALE;                           // 0-1 → 0-0.2
        var stepped = Mathf.Round(rawValue / STEP) * STEP;           // snap to 0.01
        var clamped = Mathf.Round(stepped * 100f) / 100f;            // fix float precision

        scaleLabel.text = LocalizationService.Format("fish_scale_debug", fishName, clamped);

        var scale = fishTrf.localScale;
        scale.y = clamped;
        scale.x = -clamped;
        fishTrf.localScale = scale;

        fishScale = clamped;
    }

    private void OnSetScaleFish(CheatScaleFishData data)
    {
        fishName = data.fishName;
        fishScale = data.fishScale;
        fishTrf = data.fishTrf;
        
        scaleSlider.value = fishScale / MAX_SCALE;
        scaleLabel.text = LocalizationService.Format("fish_scale_debug", fishName, fishScale);
    }

    public void OnScaleSaveBtn()
    {
        if (fishTrf == null) return;

        ServerApiCall.Instance.SaveFishScale(fishName, fishScale);
        EventManager.Instance.Emit(EventKey.ShowPopupFull, $"Saved {fishName} with scale {fishScale:F2} done!");
    }
}