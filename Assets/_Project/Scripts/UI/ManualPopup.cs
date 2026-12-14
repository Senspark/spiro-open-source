using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Shared;
using Spiro.Meditation;
using Utilities;

/// <summary>
/// Manual meditation mode configuration popup.
///
/// Exposes three sliders (all physical range 0–1, piecewise linear mapping):
///   • BPM (bpmSlider): [0, 0.5] → [20, 100], [0.5, 1] → [100, 150]. Default = 0.5 (100 BPM).
///     Used to filter the music list to tracks within ±20 BPM (nearest track on no match).
///
///   • Fish speed (fishSpeedSlider): [0, 0.5] → multiplier [0.2, 1.0], [0.5, 1] → [1.0, 1.5].
///
///   • Landscape speed (landscapeSpeedSlider): same remap as fish speed.
///
/// Each slider also has three optional preset buttons (slow/medium/fast) that jump the
/// slider straight to an Inspector-assigned value — see PresetButtonSet.
///
/// OK button calls Apply(); the close button calls Close(). If this popup was
/// auto-opened by MeditateController.Init() (Manual mode session start), Close()
/// behaves like Apply() instead of just discarding — see SetOpenedFromInit().
///
/// Prefab path (user must create): Resources/Prefabs/Popups/ManualPopup.prefab
///   Inspector: assign bpmSlider (min=0, max=1), fishSpeedSlider (min=0, max=1),
///              landscapeSpeedSlider (min=0, max=1).
///              Wire OK button → Apply(), Close button → Close().
///              Optionally assign each slider's PresetButtonSet (slow/medium/fast
///              Button references plus the slider value each one should jump to).
/// </summary>
public class ManualPopup : MonoBehaviour
{
    /// <summary>
    /// Three preset buttons for one slider (slow/medium/fast), each jumping the slider to
    /// an Inspector-assigned value. Any button left unassigned is simply not wired.
    /// </summary>
    [System.Serializable]
    private struct PresetButtonSet
    {
        public Button slowButton;
        public Button mediumButton;
        public Button fastButton;

        public float slowValue;
        public float mediumValue;
        public float fastValue;
    }

    [SerializeField] private Slider      bpmSlider;
    [SerializeField] private Slider      fishSpeedSlider;
    [SerializeField] private Slider      landscapeSpeedSlider;

    [SerializeField] private PresetButtonSet bpmPresetButtons;
    [SerializeField] private PresetButtonSet fishSpeedPresetButtons;
    [SerializeField] private PresetButtonSet landscapeSpeedPresetButtons;

    // True when this popup was auto-opened by MeditateController.Init() (Manual mode
    // session start), where music has intentionally not started playing yet. False when
    // opened any other way (e.g. the in-session manualConfigButton). Set via
    // SetOpenedFromInit() by PopupManager.ShowManualPopup() before the popup is shown.
    private bool _openedFromInit;

    // Sliders fire onValueChanged every frame while being dragged, which would otherwise
    // vibrate dozens of times per drag. Throttle to one vibration per cooldown window, and
    // additionally require the value to have moved by more than SliderVibrateMinDelta since
    // the last vibration so slow, tiny drags don't buzz repeatedly once the cooldown expires.
    private const float SliderVibrateCooldown = 0.15f;
    private const float SliderVibrateMinDelta = 0.1f;
    private float       _lastSliderVibrateTime = float.NegativeInfinity;

    // Per-slider value at the last vibration, so the min-delta check compares each slider
    // against its own history instead of mixing values across sliders.
    private readonly Dictionary<Slider, float> _lastVibrateValue = new();

    private void Awake()
    {
        // Wired here (not SetValueWithoutNotify-triggered) so only real user drags vibrate —
        // Refresh() below uses SetValueWithoutNotify() specifically to avoid firing these.
        // OnSliderChanged() itself throttles via SliderVibrateCooldown since drag fires
        // onValueChanged every frame.
        if (bpmSlider) bpmSlider.onValueChanged.AddListener(v => OnSliderChanged(bpmSlider, v));
        if (fishSpeedSlider) fishSpeedSlider.onValueChanged.AddListener(v => OnSliderChanged(fishSpeedSlider, v));
        if (landscapeSpeedSlider) landscapeSpeedSlider.onValueChanged.AddListener(v => OnSliderChanged(landscapeSpeedSlider, v));

        WirePresetButtons(bpmSlider, bpmPresetButtons);
        WirePresetButtons(fishSpeedSlider, fishSpeedPresetButtons);
        WirePresetButtons(landscapeSpeedSlider, landscapeSpeedPresetButtons);
    }

    // Defaults for the preset values so freshly-added components are already usable —
    // only runs when the component is added/reset in the editor, never overwrites values
    // a designer has already tweaked afterwards.
    private void Reset()
    {
        bpmPresetButtons = new PresetButtonSet { slowValue = 0f, mediumValue = 0.5f, fastValue = 1f };
        fishSpeedPresetButtons = new PresetButtonSet { slowValue = 0f, mediumValue = 0.5f, fastValue = 1f };
        landscapeSpeedPresetButtons = new PresetButtonSet { slowValue = 0f, mediumValue = 0.5f, fastValue = 1f };
    }

    /// <summary>
    /// Wires a slider's three preset buttons (any of which may be unassigned) so clicking
    /// one jumps the slider straight to its assigned value via the normal onValueChanged
    /// path (vibration, Apply-on-close, etc. all behave exactly as if the user dragged it).
    /// </summary>
    private void WirePresetButtons(Slider slider, PresetButtonSet presets)
    {
        if (!slider) return;

        if (presets.slowButton) presets.slowButton.onClick.AddListener(() => slider.value = presets.slowValue);
        if (presets.mediumButton) presets.mediumButton.onClick.AddListener(() => slider.value = presets.mediumValue);
        if (presets.fastButton) presets.fastButton.onClick.AddListener(() => slider.value = presets.fastValue);
    }

    private void OnEnable()
    {
        Refresh();
    }

    private void OnSliderChanged(Slider slider, float value)
    {
        if (Time.unscaledTime - _lastSliderVibrateTime < SliderVibrateCooldown) return;
        if (_lastVibrateValue.TryGetValue(slider, out var lastValue) &&
            Mathf.Abs(value - lastValue) < SliderVibrateMinDelta) return;

        _lastSliderVibrateTime = Time.unscaledTime;
        _lastVibrateValue[slider] = value;
        VibrationHelper.Vibrate(VibrationStrength.Light);
    }

    /// <summary>
    /// Marks whether this show came from MeditateController's init flow. When true,
    /// Close() behaves like Apply() (so the session's music actually starts instead of
    /// leaving the user stuck paused with nothing applied); when false, Close() just
    /// discards changes and closes.
    /// </summary>
    public void SetOpenedFromInit(bool openedFromInit)
    {
        _openedFromInit = openedFromInit;
    }

    /// <summary>
    /// Sync sliders to the current saved ManualConfigData (called on open).
    /// Uses SetValueWithoutNotify to avoid triggering listeners.
    /// </summary>
    public void Refresh()
    {
        var data = MeditationManager.Instance.manualData ?? new ManualConfigData();

        if (bpmSlider)
        {
            bpmSlider.SetValueWithoutNotify(BpmToSlider(data.Bpm));
        }

        if (fishSpeedSlider)
        {
            fishSpeedSlider.SetValueWithoutNotify(MulToSlider(data.FishSpeed));
        }

        if (landscapeSpeedSlider)
        {
            landscapeSpeedSlider.SetValueWithoutNotify(MulToSlider(data.LandscapeSpeed));
        }
    }
    

    // ── Public UI actions ──────────────────────────────────────────────────────

    /// <summary>
    /// Wired to the OK button. Saves the current slider values, applies fish/landscape
    /// speed immediately (if in Manual mode), plays a random track from the BPM-filtered
    /// list, and closes the popup.
    /// </summary>
    public void Apply()
    {
        VibrationHelper.Vibrate();
        ApplyCore();
    }

    /// <summary>
    /// Wired to the close/cancel button.
    /// If this popup was auto-opened from MeditateController's init flow (Manual mode
    /// session start, where music intentionally hasn't started yet), Close() behaves
    /// like Apply() — otherwise it just discards unsaved changes and closes.
    /// </summary>
    public void Close()
    {
        VibrationHelper.Vibrate();

        if (_openedFromInit)
            ApplyCore();
        else
            PopupManager.Instance?.HideManualPopup();
    }

    /// <summary>
    /// Saves the current slider values, applies fish/landscape speed immediately (if in
    /// Manual mode), plays a random track from the BPM-filtered list, and closes the popup.
    /// Shared by Apply() and by Close() when opened from MeditateController's init flow.
    /// </summary>
    private void ApplyCore()
    {
        var data = new ManualConfigData
        {
            Bpm           = bpmSlider ? SliderToBpm(bpmSlider.value) : 100,
            FishSpeed     = fishSpeedSlider ? SliderToMul(fishSpeedSlider.value) : 1f,
            LandscapeSpeed = landscapeSpeedSlider ? SliderToMul(landscapeSpeedSlider.value) : 1f,
        };

        // Update in-memory state — must happen before PlayRandomMusic() below so
        // RefreshSongList/GetTracksForCurrentMode picks up the new BPM immediately.
        MeditationManager.Instance.manualData = data;

        // Apply fish/landscape speed immediately in Manual mode
        GameModeManager.Instance.SetManualSpeeds(data.FishSpeed, data.LandscapeSpeed);

        // Persist to PlayerPrefs and push to server
        _ = ManualConfigService.Save(data);

        // Play a random track from the BPM-filtered list (nearest-tempo fallback if none
        // match). Works in the Editor too — PlayMusicUnity falls back to PlayEditorFakeMusic
        // there, which still fires AudioPlayStateChanged(true) to drive the UI/timer.
        AudioController.Instance?.PlayRandomMusic();

        PopupManager.Instance?.HideManualPopup();
    }

    // ── Slider value mapping ───────────────────────────────────────────────────

    // ── BPM slider mapping ─────────────────────────────────────────────────────

    // [0.0, 0.5] → BPM [20, 100]  (mid = 100)
    // [0.5, 1.0] → BPM [100, 150]
    public static int SliderToBpm(float t) =>
        t <= 0.5f
            ? Mathf.RoundToInt(Mathf.Lerp(20f, 100f, t / 0.5f))
            : Mathf.RoundToInt(Mathf.Lerp(100f, 150f, (t - 0.5f) / 0.5f));

    public static float BpmToSlider(int bpm) =>
        bpm <= 100
            ? (bpm - 20f) / 80f * 0.5f
            : 0.5f + (bpm - 100f) / 50f * 0.5f;

    // ── Speed slider mapping ───────────────────────────────────────────────────

    // [0.0, 0.5] → multiplier [0.2, 1.0]
    // [0.5, 1.0] → multiplier [1.0, 1.5]
    public static float SliderToMul(float t) =>
        t <= 0.5f
            ? Mathf.Lerp(0.4f, 1.0f, t / 0.5f)
            : Mathf.Lerp(1.0f, 1.5f, (t - 0.5f) / 0.5f);

    public static float MulToSlider(float m) =>
        m <= 1f
            ? (m - 0.4f) / 0.8f * 0.5f
            : 0.5f + (m - 1f) / 0.5f * 0.5f;
}
