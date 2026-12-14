# Sport Mode

## What it is

Sport mode (`GameModeManager.GameMode.Sport`) already tracked steps and calories during a
session (see `docs/step_counter.md` / `docs/fitness_calories.md`). It had no way for the user
to say *which* sport they were doing. **SportPopup** adds that: a picker over 16 fixed sports —
Running, Cycling, Swim, Strength, Dance, Boxing, Tenis, Badminton, Soccer, Pickleball,
Volleyball, Basketball, Skiing, Rowing, Climbing, Golf — whose choice is stored on
`MeditationManager.sportMode`.

The sport choice now feeds `FitnessEstimateConfig.EstimateKcal` (see "The Estimate Formula" in
`docs/fitness_calories.md`): `FitnessManager.RunEstimateTick()` maps `sportMode`'s string to a
`SportActivityType` via `FitnessEstimateConfig.ParseSportOrDefault()` on every tick, and each
sport gets its own cadence-banded MET table, so the live kcal estimate reflects the selected
sport instead of always assuming Running. This also applies to native background (screen-off)
estimation on both platforms.

Unlike Manual mode's BPM/fish/landscape speeds, the chosen sport does **not** feed into
`GameModeManager` at all — `GameMode.Sport` already has a single fixed speed/fish-state mapping
regardless of which specific sport is selected. The sport choice only affects the calorie
formula; it's otherwise decoupled session metadata.

---

## Prefab structure (no per-button script needed)

`SportPopup.prefab` has a `Mode` container GameObject whose **direct children** are the 16 sport
buttons, each already named exactly as a sport (e.g. `Running`, `Tenis`) and already carrying its
own `Button` + `Image` component. `SportPopup.Awake()` scans only the **direct** children of the
assigned container (`foreach (Transform child in sportButtonsContainer.transform)` — this does
not recurse into grandchildren) and keys each `Button` by `child.name`, so the sport identifier
*is* the GameObject name — no per-button component/script (unlike `EffectButton`) is required.

---

## Selection flow: click previews, Play commits

Clicking a sport button only updates the in-popup preview:
- Vibrates (`VibrationHelper.Vibrate(VibrationStrength.Light)`).
- Moves `selectorFrame` onto the clicked button (reparent + `anchoredPosition = Vector2.zero` +
  `SetAsFirstSibling()` — same reparent trick as `EffectPopup.MoveSelectorTo`).
- Does **not** touch `MeditationManager.sportMode` yet.

Only `Play()` (the popup's confirm button) commits the selection:
```csharp
MeditationManager.Instance.sportMode = _selectedSport;
var d = SaveManager.Get<MeditationSaveData>();
d.sportMode = _selectedSport;
SaveManager.Save(d);
SaveManager.Flush();
PopupManager.Instance?.HideSportPopup();
```

`Close()` (the X button) normally just discards the unsaved selection and hides the popup —
**except** when the popup was auto-opened at session start (`_openedFromInit == true`, set via
`SetOpenedFromInit()` by `PopupManager.ShowSportPopup(openedFromInit: true)`), in which case
`Close()` behaves like `Play()` instead, so a session that auto-opened the popup never ends up
with nothing committed. This exactly mirrors `ManualPopup`'s `_openedFromInit` semantics.

`Refresh()` (called from `OnEnable()`) re-syncs `_selectedSport` and the selector frame from
`MeditationManager.Instance.sportMode` every time the popup is shown, so the previously
committed sport is pre-selected on reopen.

---

## Data persistence

**Save field:** `MeditationSaveData.sportMode` (category `Meditation`, see `docs/save_system.md`)
**Format:** plain string (the sport name, e.g. `"Cycling"`). Default: `"Running"`.

Unlike Manual mode's `ManualConfigData`/`ManualConfigService` (JSON + server push/pull),
sport mode has no server sync and no other early consumer, so persistence is intentionally
lighter-weight: `MeditationManager`'s private constructor loads it once —
```csharp
sportMode = SaveManager.Get<MeditationSaveData>().sportMode;
```
— and `SportPopup.PlayCore()` writes both the in-memory field and the saved field directly
on commit. No boot-sequence (`LoadingSceneManager`) wiring was needed. `MeditationManager.
ResetState()` resets `sportMode` back to `"Running"` (hardcoded default, not a prefs re-read),
matching how `manualData` is reset there.

---

## MeditateController integration

**Shared config button.** Rather than adding a second button, the existing
`manualConfigButton` field is reused as a single "mode config" entry point for both Manual and
Sport (the field name is unchanged in code to avoid dropping the existing Inspector reference):
- `OnConfigButtonClicked()` (wired to `manualConfigButton.onClick` in `Awake()`) dispatches by
  `GameModeManager.Instance.UserIntent`: `Manual` → `OpenManualPopup()`, `Sport` →
  `OpenSportPopup()`.
- `UpdateConfigButtonVisibility()` (renamed from `UpdateManualConfigButton`) shows the button
  when `UserIntent` is `Manual` **or** `Sport`; called from `InitOnEnable()` and
  `OnUserIntentChanged()`.

**Auto-open on session start — tracking waits for the user's pick.** In `Init()`, the
existing `isSportMode` check (alongside `isMoveMode`/`ActivateMoveMode()`) sets a pending
flag and starts `ShowSportPopupAfterFrame()`, but does **not** call `ActivateSportMode()`
directly:
```csharp
if (isSportMode)
{
    _pendingSportActivation = true;
    StartCoroutine(ShowSportPopupAfterFrame());
}
```
`ShowSportPopupAfterFrame()` mirrors `ShowManualPopupAfterFrame()` — it waits
`WaitForEndOfFrame()` (so it never overlaps with `PopupManager.HideChooseMode()` firing in the
same frame) then re-checks `UserIntent == Sport` before calling
`OpenSportPopup(openedFromInit: true)`; if `UserIntent` flipped away from Sport in that frame
(popup never shown), it clears `_pendingSportActivation` instead. `ActivateSportMode()` —
which requests step/calorie permissions and starts `StepSessionManager`/`FitnessManager`
tracking, including the elapsed-time window their kcal/step-rate math is based on — is
deferred until `PopupManager.OnPopupHidden` fires for `SportPopup` (i.e. the user pressed
Play or Close on the auto-opened popup, both of which commit via `PlayCore()`):
```csharp
private void OnSportPopupHidden(string popupName)
{
    if (popupName != PopupManager.SportPopup) return;
    if (!_pendingSportActivation) return;
    _pendingSportActivation = false;
    ActivateSportMode();
}
```
The `_pendingSportActivation` gate ensures this only fires once, for the init-triggered
popup — reopening `SportPopup` later mid-session via the config button to switch sports
does not re-run `ActivateSportMode()` (tracking is already running; see
`docs/fitness_calories.md` for how the kcal formula picks up the new sport on its own without
restarting tracking). The session restart path (`OnAudioPlayStateChanged`'s
`isRestartSession` handling) is unaffected — it reuses the already-committed sport and calls
`ActivateSportMode()` directly without reopening the popup.

Unlike Manual mode, Sport mode does **not** suppress audio autoplay on entry — there's no
BPM-style reason to withhold music, so the normal `else` autoplay branch in `Init()` is left
untouched and runs immediately regardless of when tracking activates; the Sport popup
auto-show/deferred-activation is purely additive. Since `isManual` and `isSportMode` derive
from the same `UserIntent` snapshot and are mutually exclusive, the two auto-open coroutines
can never both fire for one session.

---

## Key files

| File | Role |
|------|------|
| `Assets/Cocos/Scripts/UI/SportPopup.cs` | Popup MonoBehaviour (direct-children button scan, selector frame, Play/Close, `SetOpenedFromInit`/`_openedFromInit`) |
| `Assets/Cocos/Scripts/Managers/MeditationManager.cs` | `sportMode` field, loaded from prefs in the constructor, reset in `ResetState()` |
| `Assets/_Project/Scripts/Shared/SaveData/MeditationSaveData.cs` | `sportMode` field (category `Meditation`) |
| `Assets/Unity/Script/Shared/PopupManager.cs` | `ShowSportPopup(openedFromInit)` / `HideSportPopup()` helpers |
| `Assets/Cocos/Scripts/Fitness/FitnessEstimateConfig.cs` | Consumes `sportMode` via `ParseSportOrDefault()`; per-sport cadence/MET table (see `docs/fitness_calories.md`) |
| `Assets/Cocos/Scripts/UI/MeditateController.cs` | Shared `manualConfigButton` dispatch, `OpenSportPopup()`, Sport-mode auto-open in `Init()` |

---

## Editor setup (prefab — cannot be done by code)

1. **`SportPopup.prefab`** (already scaffolded with the 16-child `Mode` container and
   `BtnClose`/`MeditateBtn`/`frameCalm` siblings):
   - Add the `SportPopup` component to the root.
   - Assign `sportButtonsContainer` → the `Mode` node.
   - Assign `selectorFrame` → the `frameCalm` node.
   - Wire `MeditateBtn.onClick` → `SportPopup.Play()`.
   - Wire `BtnClose.onClick` → `SportPopup.Close()`.
2. **No new button needed on the meditate-screen prefab** — the button already assigned to
   `MeditateController.manualConfigButton` is reused as-is for both modes.
