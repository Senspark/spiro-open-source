# Tutorial Step Analytics

Firebase tracking for the main onboarding tutorial (the 21 `TutorialSubState` steps:
`HomePanel1` → … → `RewardPanel` → `Done`). Fusion/daily tutorials are **not** covered here.

> **ftue_v4 (current onboarding):** for users on the `QuestionFTUE` flow the decorate-tutorial steps
> below (`HomePanel1`…`ToHome`) are logged with `ftue_version = "ftue_v4"` and `step_index` =
> `TutorialSubState + 12` (12–26); every other legacy step is suppressed. The full ftue_v4 step table
> (questionnaire, pure meditation, offer, notification, login) lives in
> `Shared/Analytics/FtueV4Tutorial.cs` and `docs/analytics_events.md`.

## What is logged

**One event per tap.** Every tap the user makes during a step fires its own `t_tutorial_legacy_step` event.
So `HomePanel1` (a 6-line dialogue) produces **6 events**, and a single-tap action step produces
**1 event**. Each event carries only which step it belongs to — there is no per-tap counter field.

| Field | Value |
|---|---|
| event name | `t_tutorial_legacy_step` (`AnalyticEvent.TutorialLegacyStep`) |
| `step_index` | `(int)` of the step currently being tapped (0 = `HomePanel1`) |
| `step_name` | enum name of that step, e.g. `"ToDropFish"` |
| `content` | **only on the 5 info-dialogue steps** (`HomePanel1`, `InventoryPanel1`, `HomePanel2`, `MeditatePanel`, `RewardPanel`) — the **localization key** of the dialogue line shown on screen when tapped (stable across languages). Absent on every single-tap action step. |

`step_index` lets Firebase sort the funnel and compute drop-off; `step_name` is the human-readable
label.

The 5 info-dialogue steps (`HomePanel1`, `InventoryPanel1`, `HomePanel2`, `MeditatePanel`,
`RewardPanel`) carry an extra `content` field — the **localization key** of the line the user is
tapping through — so their per-line events distinguish which line each tap advanced past, and group
by key regardless of the active language. `TutorialDialogue.CurrentDialogueContentForTracking()`
supplies it via `DialogueKeyAt(_index)` (the authored line lowercased with spaces → underscores, the
same key `ShowDialogue` feeds to `LocalizedText`) — **not** `tutorialText.text`, which would be the
localized copy and so differ per language. `RegisterTap(content)` adds the field only when it is
non-null, so the single-tap action steps pass `null` and emit no `content`.

The premium (Tutorial V2) flow carries the same `content` field on its two dialogue substeps —
`Introduce` and `EndSession` (the auto-entered `ToWaitFinish` has no tap, so no content). These fire
`t_tutorial_legacy_step` via `RegisterPremiumTap`; `TutorialDialogue.PremiumDialogueContentForTracking()`
supplies `content` the same way — the localization **key** (`DialogueKeyAt`) — as a merged `extra` field.

To count *how many* interactions happened, **count the events** (rows) for a `step_name`.

## Full step reference

All 21 steps in order. **Events per step** = how many `t_tutorial_legacy_step` events that step fires when the
user taps straight through (= number of taps). The 5 `*Panel`
steps are multi-line info dialogues (`TutorialDialogue`) — one event per line; every `To*` step is a
single highlighted tap/toggle — one event. These counts come from `TutorialPopup.prefab` and change
if a designer edits the dialogue lines.

| step_index | step_name | Type | Events | What the step is |
|---:|---|---|---:|---|
| 0 | `HomePanel1` | Info dialogue (6 lines) | 6 | Opening intro panel on Home |
| 1 | `ToInventory` | Action tap | 1 | Tap through to the Inventory screen |
| 2 | `InventoryPanel1` | Info dialogue (3 lines) | 3 | Intro panel inside Inventory |
| 3 | `ToFishTankSelect` | Action tap | 1 | Select a fish tank |
| 4 | `ToDecorate` | Action tap | 1 | Enter decorate mode |
| 5 | `ToManage1` | Action tap | 1 | Manage step (1) |
| 6 | `ToSelectDecor` | Action tap | 1 | Pick a landscape |
| 7 | `ToDropDecor` | Action tap | 1 | Drop the landscape into the tank |
| 8 | `ToChoosePedestal` | Action tap | 1 | Choose a pedestal |
| 9 | `ToManage2` | Action tap | 1 | Manage step (2) |
| 10 | `ToSelectFishTab` | Action tap | 1 | Open the fish tab |
| 11 | `ToSelectFish` | Action tap | 1 | Pick a fish |
| 12 | `ToDropFish` | Action tap | 1 | Drop the fish into the tank |
| 13 | `ToBack` | Action tap | 1 | Go back |
| 14 | `ToHome` | Action tap | 1 | Return Home (flips main state → `Tutorial2`) |
| 15 | `HomePanel2` | Info dialogue (6 lines) | 6 | Second intro panel on Home |
| 16 | `ToPlay` | Action tap | 1 | Tap Play |
| 17 | `MeditatePanel` | Info dialogue (5 lines) | 5 | Intro panel on the meditation screen |
| 18 | `ToMeditate` | Action tap | 1 | Start meditating |
| 19 | `ToFinishMeditate` | Action tap | 1 | Wait for the session, then advance from the reward/streak popup |
| 20 | `RewardPanel` | Info dialogue (4 lines) | 4 | Reward panel; last tap flips main state → `Done` |
| 21 | `Done` | — (terminal) | — | Tutorial finished — logged once as a terminal event, no taps |

A full straight-through playthrough fires **40 events** total (24 from the 5 dialogue steps + 16 from
the 16 single-tap steps), plus one terminal `Done` event. The last step a user reached is the max
`step_index` seen.

## Where it fires

`TutorialStepAnalytics.RegisterTap()`
(`Assets/_Project/Scripts/Shared/Analytics/TutorialStepAnalytics.cs`) is the single place the event is
sent. It reads the current `UserService.TutorialSubState` and fires the `t_tutorial_legacy_step` event
immediately — once per tap.

`RegisterTap()` is called at the three places that t_register a tutorial tap, right before the
`EventKey.TutorialNext` emit (so the tutorial is still on the current step when the event is built):

| Source | File | Events |
|---|---|---|
| Tutorial panel button/toggle | `TutorialObject.TryAdvanceTutorial` | 1 tap → 1 event |
| Dialogue lines | `TutorialDialogue.ShowDialogue` | one event **per line, fired when that line becomes visible** (not on tap), so an N-line dialogue → N events |
| Pedestal equip | `PedestalController.EquipButton` | 1 tap → 1 event |

Dialogue steps fire **on show, not on tap**: `TutorialDialogue.ShowDialogue` calls `RegisterTap`
(free) / `RegisterPremiumTap` (V2) the moment each line is displayed — the first line when the panel
opens, each later line when the "next" tap reveals it (the final tap only emits `EventKey.TutorialNext`,
since the last line already fired when shown). This keeps the event's `content` in sync with the line
actually on screen. The per-step event count is unchanged (N lines → N events).

**First-line events are deferred by one frame** (`ReportLineShownNextFrame`). A panel is shown on the
same tap that switches scenes (e.g. `ToInventory` → `InventoryScene`, `ToPlay` → `MeditateScene`), and
that navigation's `LogScreen` may run *after* the panel appears depending on button-listener order —
so reporting the first line immediately attributed it to the previous screen (e.g. `InventoryPanel1`
logged `screen = HomeScene`). Waiting one frame lets the tap's navigation + `LogScreen` land first, so
the event carries the correct scene. Later lines report immediately (no scene change on those taps).

The terminal `Done` step is logged once via `RegisterStepDone()` when the tutorial completes.

Tracking is skipped when `AppConfig.SkipTutorial` is on or (for `RegisterTap`) once the state reaches
`Done`. Resets and jumps (new-game → `HomePanel1`, sign-out → `Done`, server restore) don't call
`RegisterTap()`, so they produce no events.

## "Just watch" taps during the tutorial meditation (`MeditateJustWatch`)

During the tutorial meditation session there is nothing on screen to interact with yet, so tapping
the aquarium doesn't steer the fish or trigger a "hello" — instead a rotating *"just watch"* prompt
is shown (see `docs/fish_gestures.md` / `FishBoidManager.TryShowJustWatchPrompt`). Each time that
prompt is shown we fire a `t_tutorial_legacy_step` event so the funnel can see how often users poke at the
tank instead of just watching.

This **reuses the `t_tutorial_legacy_step` event** but is **not** routed through `TutorialStepAnalytics.RegisterTap()`
— it is emitted directly from `FishBoidManager.TryShowJustWatchPrompt()`
(`Assets/_Project/Scripts/Fish/FishBoidManager.cs`), right before the prompt is shown. Because
`step_name` is a literal string rather than an enum name, **analysts must filter on `step_name` to
separate the two sources**:

| Field | Value for `MeditateJustWatch` |
|---|---|
| event name | `t_tutorial_legacy_step` (same event as the step taps) |
| `step_index` | `(int)UserService.TutorialSubState` at tap time — in practice **19** (`ToFinishMeditate`), since the session runs during that step |
| `step_name` | the literal string `"MeditateJustWatch"` (**not** an enum name, unlike the step-tap events) |

**Premium (Tutorial V2) flow:** the same tap during the V2 first-premium meditation fires the same
`t_tutorial_legacy_step` event, but the `step_index` is read from a different source — branched on
`GameNavigationService.GamePlayIsTutorialV2`, it uses `step_index = (int)UserService.TutorialV2SubState`
(in practice `ToWaitFinish` = 1) instead of `TutorialSubState`, with the same `step_name = "MeditateJustWatch"`.
Both the free and premium tutorials now share this one `t_tutorial_legacy_step` event — the branch only
changes which substate enum `step_index` comes from. See the premium step events for the rest of V2.

Gating: fires only while `GameNavigationService.GamePlayIsMeditate && !GamePlayIsDecor` **and**
`UserService.TutorialMainState != Done` (i.e. the tutorial meditation, not the Decor scene and not a
post-tutorial session), **and** only while the session is more than
`JUST_WATCH_MIN_REMAINING_SECONDS` (1s) from ending — a tap resolves ~0.3s after the finger lifts, so
one made in the final second would show its prompt after the session-end handoff. Such a tap is
consumed silently: no prompt, and **no event**. Expect a small shortfall in `MeditateJustWatch`
counts versus raw taps for this reason. The prompt text rotates through three localization keys
(`nothing_to_do_just_watch`, `nothing_to_do_next_few_minutes`, `watch_fish_listen_breathe`) but the
event does **not** carry which line was shown.

Because `step_name` is a free string here rather than a `TutorialSubState` enum name, any query that
maps `step_index`→step must exclude `step_name = "MeditateJustWatch"` (or filter it in separately).

## Taps on buttons that stay interactable during the tutorial (`TrackInteraction`)

At step `ToFinishMeditate` (19) several buttons are **intentionally** left tappable — this is by design,
not a leak in the tutorial mask. To measure how often users poke at them (instead of just finishing
the session), each of these buttons fires a `t_tutorial_legacy_step` event via the shared helper
`TutorialStepAnalytics.TrackInteraction(string stepName)`
(`Assets/_Project/Scripts/Shared/Analytics/TutorialStepAnalytics.cs`).

`TrackInteraction` is a **no-op outside the tutorial** (`TutorialMainState == Done` or
`AppConfig.SkipTutorial`), so the same call sites are silent in normal play. Fields: `step_index` =
`(int)TutorialSubState`, `step_name` = the literal string below.

Most of these interactions happen at step `ToFinishMeditate` (so `step_index` = **19** in practice), but
the two `skip_*` events are the exception: they fire from wherever the user hit Skip, so their
`step_index` is the origin substep — **0** (`HomePanel1`) or **15** (`HomePanel2`), never 19.

`TrackInteraction` also takes an optional `extra` dictionary merged into the payload for
per-interaction data (avoid the reserved `step_index`/`step_name` keys).
`ChooseModeMinutePicker` uses it to add `minutes` = the picked minute value,
`RewardPanelContinue` adds `Star_core` / `Zen_point` = the current star core / zen point totals
(`MeditationManager.Instance.starCore` / `.zenPoint`), and `StreakPanelContinue` adds `streak` =
the current streak count (`MeditationManager.Instance.streak`).

| step_name | Button (prefab) | Screen | Handler |
|---|---|---|---|
| `MeditatePlaySound` | PlaySound | MeditateScene | `MeditateController.PauseMeditationByButton` |
| `MeditateTrackMusic` | TrackMusicBtn | MeditateScene | `MeditateController.OnTrackMusicButtonClicked` |
| `RewardPanelContinue` | Continue (reward/streak popup) | MeditateScene | `MeditateController.BackToMenu` (only reached via the Continue button tap). Carries extra `Star_core` / `Zen_point` fields = current star core / zen point totals. |
| `StreakPanelContinue` | Continue (streak popup) | MeditateScene | `StreakPopupController.OnContinueBtnClicked`. Carries an extra `streak` field = current streak count. |
| `ChooseModeCalm` | Calm | ChooseMode popup | `ModeButton.OnButtonClicked` (unlocked path, `mode == Calm`) |
| `ChooseModeFocus` | Focus | ChooseMode popup | `ModeButton.OnButtonClicked` (unlocked path, `mode == Focus`) |
| `ChooseModeResume` | Play/Resume (Pause state) | ChooseMode popup | `PopupChooseMode.OnResumeButtonClicked` — the "play"-looking Resume button shown when the popup is opened mid-session (pause) at step 19; the Start-state `OnMeditateButtonClicked` button is only shown at step 18, so it is not the step-19 button |
| `ChooseModeEnd` | End | ChooseMode popup | `PopupChooseMode.OnEndButtonClicked` |
| `ChooseModeMinutePicker` | MinutePicker | ChooseMode popup | `PopupChooseMode` minute-picker `onValueChanged` (one event per user-settled scroll; `ScrollPicker.SetValue` does not invoke it, so programmatic sets don't fire). Carries an extra `minutes` field = the picked minute value. |
| `skip_tutorial_HomePanel_1` | Skip (tutorial dialogue) | HomeScene tutorial popup | `TutorialPopup.SkipTutorialV1`, stage-1 branch (`EventKey.TutorialSkip`, from `HomePanel1`). Skips only the first half then jumps to the Meditate tutorial (advances `TutorialMainState` → `Tutorial2`). Fires before state mutation, so `step_index` = **0** (`HomePanel1`). |
| `skip_tutorial_HomePanel_2` | Skip (tutorial dialogue) | HomeScene tutorial popup | `TutorialPopup.SkipTutorialV1`, stage-2 branch (from `HomePanel2`). Skips the whole tutorial (`TutorialMainState` → `Done`). Fires before state mutation, so `step_index` = **15** (`HomePanel2`). A separate `RegisterStepDone` event (with `step_name = "Done"`) also fires right after, once the state has been set to `Done`. |

`ChooseModeCalm`/`ChooseModeFocus` share one call site — `ModeButton.OnButtonClicked` builds the name
as `"ChooseMode" + mode`, so any other unlocked mode would produce `ChooseMode<Mode>` too, but only
Calm/Focus are unlocked during onboarding. Same filtering caveat as `MeditateJustWatch`: these
`step_name`s are literal strings (not enum names), so exclude them when mapping `step_index`→step.

## Premium (Tutorial V2) interactions (`TrackPremiumInteraction`)

The premium analog of `TrackInteraction`: fires a **`tutorial_legacy_step`** event with a literal
`step_name` for a button that isn't a normal step-advance, while `step_index` stays the live
`(int)UserService.TutorialV2SubState`. No-op once past `Done` or when `AppConfig.SkipTutorial` is on.
Same filtering caveat — `step_name` is a literal string, not a `TutorialV2SubState` enum name.

| step_name | Button (prefab) | Screen | Handler |
|---|---|---|---|
| `skip_tutorial` | Skip (tutorial dialogue) | TutorialV2 popup | `TutorialV2Popup.SkipTutorialV2` (`EventKey.TutorialSkip`). Skips the whole premium tutorial (`TutorialV2SubState` → `Done`). Fires before state mutation, so `step_index` is the origin substep — **0** (`Introduce`), **1** (`ToWaitFinish`), or **2** (`EndSession`). A separate `RegisterPremiumStepDone` event (with `step_name = "Done"`) also fires right after. |

## Notes / gotchas

- The meditation screen (`MeditateController`) is fully decoupled from the tutorial state machine —
  it never advances `TutorialSubState`. Step `ToFinishMeditate` only advances when the user taps the
  next button on the reward/streak popup, not when the timer ends. If a user cancels the tutorial
  meditation midway, the reward/streak popup still shows (`OnMeditationEndedByUser`), so the step can
  still be advanced normally; the substate is never left stranded. There is currently **no** separate
  "cancelled midway" event — add one in `OnMeditationEndedByUser` (gated by
  `TutorialMainState != Done`) if that signal is needed.
- All tracking is skipped when `AppConfig.SkipTutorial` is on.
