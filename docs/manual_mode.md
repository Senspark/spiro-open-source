# Manual Meditation Mode

## What it is

Manual mode lets the user directly control three parameters via the **ManualPopup**:

| Parameter | Range | Default | Effect |
|-----------|-------|---------|--------|
| BPM | 20–150 | 100 | Filters the music list to tracks whose `tempo` is within ±20 BPM. On no match, plays the nearest-tempo track(s). |
| Fish speed | 0.2–1.5× | 1× | Multiplier applied to fish movement speed in Manual mode only. |
| Landscape speed | 0.2–1.5× | 1× | Multiplier applied to Spine `skeleton.timeScale` on all `NormalLoopAnimation` landscape components in Manual mode only. |

All other meditation modes are unaffected.

---

## Slider value mapping (fish/landscape speed)

The fish and landscape sliders have a physical range of [0, 1] that maps to a multiplier of [0.2, 1.5] via a piecewise linear function:

```
[0.0, 0.5] → multiplier [0.2, 1.0]  (slow zone)
[0.5, 1.0] → multiplier [1.0, 1.5]  (fast zone)
```

Code (in `ManualPopup.cs`):
```csharp
public static float SliderToMul(float t) =>
    t <= 0.5f ? Mathf.Lerp(0.2f, 1.0f, t / 0.5f)
              : Mathf.Lerp(1.0f, 1.5f, (t - 0.5f) / 0.5f);

public static float MulToSlider(float m) =>
    m <= 1f ? (m - 0.2f) / 0.8f * 0.5f
            : 0.5f + (m - 1f) / 0.5f * 0.5f;
```

BPM uses the same 0–1 slider with a piecewise linear map (rounded to int):

```
[0.0, 0.5] → BPM [20, 100]   (middle = 100)
[0.5, 1.0] → BPM [100, 150]
```

All three sliders trigger `VibrationHelper.Vibrate(VibrationStrength.Light)` on `onValueChanged`
(haptic feedback while dragging), gated by two conditions:
- throttled to at most once per `SliderVibrateCooldown` (0.15s) — since `onValueChanged` fires
  every frame during a drag, without throttling this would vibrate dozens of times per drag.
- the slider's value must also have moved by more than `SliderVibrateMinDelta` (0.1) since that
  same slider's last vibration — this stops slow drags from buzzing every 0.15s once the
  cooldown alone would otherwise allow it. Each slider tracks its own last-vibrated value
  (`_lastVibrateValue`, keyed by `Slider`) so dragging one slider doesn't affect another's delta.

Listeners are wired in `Awake()` and only fire on real user input —
`Refresh()` uses `SetValueWithoutNotify()` to sync slider positions on popup open without
triggering vibration.

---

## Slow / medium / fast preset buttons

Each of the three sliders can optionally have three preset buttons (slow/medium/fast) that
jump the slider straight to a designer-chosen value, instead of requiring a drag.

- Defined by `ManualPopup.PresetButtonSet` (a private serializable struct): `slowButton`,
  `mediumButton`, `fastButton` (all `Button`, each optional/nullable), and `slowValue`,
  `mediumValue`, `fastValue` (the physical 0–1 slider values each button jumps to).
- One `PresetButtonSet` field per slider: `bpmPresetButtons`, `fishSpeedPresetButtons`,
  `landscapeSpeedPresetButtons` — all assigned in the Inspector.
- `Reset()` seeds new components with `slowValue=0, mediumValue=0.5, fastValue=1` (the full
  physical range) so the buttons are already usable before any per-slider tuning; a designer
  can override these per slider/button in the Inspector afterwards.
- `WirePresetButtons()` (called from `Awake()`) wires each assigned button's `onClick` to set
  `slider.value = <presetValue>` directly. This goes through the slider's normal
  `onValueChanged` path (same as a real drag), so vibration and the OK/Apply flow behave
  identically whether the user dragged the slider or tapped a preset button.
- A button left unassigned in the Inspector is simply not wired — presets are entirely
  optional per slider.

---

## How speeds are applied

### Fish speed
`GameModeManager.SetManualSpeeds(fishMul, landscapeMul)` updates `_modeData[Manual].fish.speed`.  
`NormalPathState.Update` re-reads `GameModeManager.Instance.CurrentFish.speed` **every frame**, so the change takes effect immediately without requiring a state reset — this drives fish movement speed.

The swim **animation** speed is driven separately by `FishAnimation.Update()`, which also reads `GameModeManager.Instance.CurrentFish.speed` every frame and assigns it directly to the Spine `skeleton.timeScale` (same pattern as `NormalLoopAnimation` uses for landscape, but applied in every game mode). So dragging the fish-speed slider and hitting Apply updates both movement speed and animation playback speed live, with no extra plumbing.

### Landscape speed
`NormalLoopAnimation.Update()` checks `GameModeManager.Instance.EffectiveMode` each frame. In Manual mode it writes `GameModeManager.Instance.CurrentLandscape.speed` to `skeleton.timeScale`; in all other modes `timeScale` stays 1 (unchanged behaviour).

---

## BPM music filtering

`MeditationManager.GetTracksForCurrentMode` has a Manual-mode branch (runs before the normal `AudioMode` filter):

1. Collect tracks where `tempo` is in `[bpm-20, bpm+20]` → return them.
2. No match → return the track(s) with the smallest `|tempo - bpm|`.
3. No track has tempo data → return all tracks.

`AudioController.RefreshSongList()` calls `GetTracksForCurrentMode(false)` unconditionally before any playback, so the BPM filter applies automatically to `PlayRandomMusic`, `PlayMusicByName`, and the track picker (`PopupTrackMusic`).

---

## Music entry/exit behaviour

| Situation | Behaviour |
|-----------|-----------|
| Enter meditation in Manual mode | Any home music stops; `EnterMeditationMode(keepCurrentSong:false)` sets up native controls but does **not** start playback. `ManualPopup` auto-opens via `ShowManualPopupAfterFrame()`, which calls `ShowManualPopup(openedFromInit: true)` — see below. `AudioController.Stop()` synchronously fires `AudioPlayStateChanged(false)` as a side effect — `MeditateController` guards this with `_isEnteringManualMode` so `OnAudioPlayStateChanged` does not reopen `ChooseMode(Pause)` on top of/behind the freshly-opened `ManualPopup`. The meditation countdown stays frozen (`isPaused = true` from that same guarded event) until the user applies settings below and playback actually starts. |
| User taps OK (Apply) in ManualPopup | Saves BPM/fish/landscape speed, then calls `AudioController.PlayRandomMusic()`, which re-filters the track list against the just-saved BPM and plays a random match (nearest-tempo fallback if none match). This also works in the Unity Editor — `PlayMusicUnity` falls back to `PlayEditorFakeMusic`, which still fires `AudioPlayStateChanged(true)` to drive the UI/timer the same as native playback. |
| User taps Close/X in ManualPopup **when auto-opened from session init** | `ManualPopup.Close()` checks `_openedFromInit` (set by `PopupManager.ShowManualPopup(openedFromInit: true)`) and, if true, runs the same save/apply/play logic as Apply() instead of just discarding — otherwise the session would be stuck paused with no music since playback intentionally never auto-starts in Manual mode. |
| User taps Close/X in ManualPopup **when opened via the in-session `manualConfigButton`** | `_openedFromInit` is false (set by plain `OpenManualPopup()` → `ShowManualPopup(openedFromInit: false)`), so Close() just discards unsaved slider changes and hides the popup — music already playing from a prior Apply is left untouched. |
| User opens track picker | Shows only BPM-filtered tracks. User picks one → `ChangeSong` → plays immediately. |
| Pause → Resume (no mode/time change) | Resumes normally (existing song continues). |
| Pause → change mode/time → Resume | `isRestartSession = true` → `PlayRandomMusic()` picks a random BPM-filtered track. |
| While in Manual mode, user opens track picker and picks a different track | Normal `ChangeSong` path (stop → play new track). `RefreshSongList` re-applies BPM filter so the picker only shows BPM-matching tracks. |

---

## Data persistence and server sync

**PlayerPrefs key:** `SaveManager.KEY_MANUAL_DATA = "manual_data"`  
**Format:** JSON object `{ "bpm": <int>, "fishSpeed": <float>, "landscapeSpeed": <float> }`

**Service:** `ManualConfigService` (Spiro.Meditation namespace, `Assets/Unity/Script/Meditation/ManualConfigService.cs`).  
Mirrors the `PackPurchaseService` pattern: `LoadFromPrefs()` on boot, `SyncFromServer()` async pull, `Save(data)` on Apply (writes prefs + push to server).

**Server push/pull type:** `"manual_data"` (same string for push and pull).  
Wired in:
- **Boot**: `LoadingSceneManager.cs` — `ManualConfigService.LoadFromPrefs()` then `_ = ManualConfigService.SyncFromServer()`.
- **Login restore** (`ServerBackup.LoadFromServerAsync`): `await ManualConfigService.SyncFromServer()` after `LoadTutorialAsync`.

---

## Key files

| File | Role |
|------|------|
| `Assets/Unity/Script/Meditation/ManualConfigData.cs` | Data model (`Bpm`, `FishSpeed`, `LandscapeSpeed`) with Newtonsoft attributes |
| `Assets/Unity/Script/Meditation/ManualConfigService.cs` | Persistence + server sync service |
| `Assets/Unity/Script/Shared/SaveManager.cs` | `KEY_MANUAL_DATA = "manual_data"` constant |
| `Assets/Cocos/Scripts/UI/ManualPopup.cs` | Popup MonoBehaviour (sliders, Apply, Close, `SetOpenedFromInit`/`_openedFromInit`) |
| `Assets/Unity/Script/Shared/PopupManager.cs` | `ShowManualPopup(openedFromInit)` / `HideManualPopup()` helpers |
| `Assets/Cocos/Scripts/Core/GameModeManager.cs` | `SetManualSpeeds(fishMul, landscapeMul)` |
| `Assets/Cocos/Scripts/Aquarium/CustomAnimation/NormalLoopAnimation.cs` | `Update()` drives `skeleton.timeScale` from `CurrentLandscape.speed` in Manual mode |
| `Assets/Cocos/Scripts/Managers/MeditationManager.cs` | `GetTracksForCurrentMode` BPM filter + `manualData` field |
| `Assets/Cocos/Scripts/UI/MeditateController.cs` | `manualConfigButton`, `OpenManualPopup()`, Manual-mode music skip in `Init()` |

---

## Editor setup (prefab — cannot be done by code)

1. **Create** `Resources/Prefabs/Popups/ManualPopup.prefab`:
   - Add `ManualPopup` component.
   - Add three `Slider` components, all with min=0, max=1:
     - `bpmSlider`: default value=0.5 (maps to 100 BPM).
     - `fishSpeedSlider`: default value=0.5 (maps to 1× speed).
     - `landscapeSpeedSlider`: default value=0.5 (maps to 1× speed).
   - OK button → `ManualPopup.Apply()`.
   - Close button → `ManualPopup.Close()`.
   - Optional: for any slider, add up to three preset buttons (slow/medium/fast) and assign
     them (plus each button's target slider value) to that slider's `PresetButtonSet` field
     (`bpmPresetButtons` / `fishSpeedPresetButtons` / `landscapeSpeedPresetButtons`) in the
     Inspector — no code changes needed. Unassigned buttons/sliders are skipped.

2. **On the meditate-screen prefab**, add a Button and assign it to `MeditateController.manualConfigButton` in the Inspector.  
   The button's `onClick` is wired in `Awake` (no Inspector wiring needed) and its `SetActive` state is managed in `UpdateManualConfigButton()`.

---

## Server team integration note

New push/pull type: **`manual_data`**

- **Pull** (`type: "manual_data"`): return the user's saved object, or `null`/default on first call.
- **Push** (`type: "manual_data"`, payload): persist the object per user (overwrite).
- **Payload shape:**
  ```json
  { "bpm": 100, "fishSpeed": 1.0, "landscapeSpeed": 1.0 }
  ```
  Same Push/Pull HTTP envelope as existing types (e.g. `pack_purchases`).
