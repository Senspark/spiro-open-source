# Meditation Session Timing & Credited Time

## What it does

Drives the countdown timer for a meditation session and computes how much time the
user **actually meditated**, which is credited at session end (playtime + achievements).

A single session can be **paused and restarted with a different mode/duration** via
`PopupChooseMode`. This document explains how the timer survives that and how the
credited time is accumulated so no meditation time is ever lost.

Key file: `Assets/Cocos/Scripts/UI/MeditateController.cs`.

---

## Timer state

| Field | Meaning |
|---|---|
| `meditateTime` | **Remaining** countdown of the current segment, in seconds. Ticks down to 0. Reset to a full duration whenever a new segment starts. |
| `totalTime` | The current segment's **configured (target) duration**, in seconds. Also used as the denominator for the completion percentage in `RewardPopupController.SetMeditationTimes` (`completionPercentage = meditationTime / totalTime`). |
| `endTimestamp` | Wall-clock ms at which the current segment ends (used with `totalPausedTime`/`cheatTime` to derive `meditateTime`). |
| `totalPausedTime` | Accumulated ms spent paused within the current segment. |
| `accumulatedMeditateTime` | **Sum of actually-meditated seconds from segments abandoned by a restart.** The credited time at session end is this plus the current segment's elapsed time. |

A **segment** is one continuous countdown. Pausing and resuming the *same* session
stays within one segment (`endTimestamp`/`totalPausedTime` keep it accurate). Picking a
new mode/duration in `PopupChooseMode` starts a **new segment** (a "restart").

---

## Credited meditation time

`SetMeditationTimes(userMeditateTime, totalTime)` is called at session end. The first
argument, `userMeditateTime`, is the **actual meditated time** — it adds to
`MeditationManager.totalPlaytime` and drives achievements (SuperMeditation ≥ 300s,
QualitySession ≥ 3600s, Depth, mode sessions, etc.). The second, `totalTime`, is the
percentage denominator.

### Effect on the daily streak (`RewardPopupController` / `StreakManager`)

The **daily meditation streak advances only for sessions of at least
`MIN_TIME_FOR_STREAK` (300s / 5 min)**, and it advances **at session end**, not session start:

- `SetMeditationTimes` calls `StreakManager.IncreaseStreak("meditation")` **only when
  `meditationTime >= MIN_TIME_FOR_STREAK`**. `IncreaseStreak` is itself idempotent per UTC day, so
  a second qualifying session the same day is a no-op. This runs before the streak/reward popup is
  shown, so both display the updated count.
- The streak is **not** incremented at session start any more (`MeditateController` used to do this
  in the session-start path). That method now only reads `alreadyIncreaseToday` to set
  `isDoneFirstSession` (which end-of-session popup to show).
- `RewardPopupController.ShowRewardPopup` no longer increments the streak, and the
  `ClaimReward("meditation", increaseStreak: false)` call only marks today's streak reward claimed —
  it does **not** advance the streak (otherwise a 60–300s session with star core could bypass the
  5-min gate).
- **Popup routing:** the streak-celebration `StreakPopup` shows only on the first session of the day
  that actually counts — `!isDoneFirstSession && userMeditateTime >= MIN_TIME_FOR_STREAK`. A shorter
  first session goes straight to the reward popup (and does not advance the streak); the celebration
  appears later, on the first ≥5-min session that day.

Tutorial flows respect the gate too: a genuine tutorial meditation session ends through
`SetMeditationTimes` (so a ≥5 min tutorial session counts), while **skipping** the tutorial
(`TutorialPopup` HomePanel2 skip, `TutorialV2Popup.SkipTutorialV2`) no longer force-increments the
streak — a skip doesn't meditate, so nothing is credited.

### Effect on star-core / spirit-point rewards (`RewardPopupController`)

`userMeditateTime` also influences the end-of-session rewards, in two ways — but **not**
their base magnitude:

- **Minimum-time gate:** if `meditationTime < 60s` (`MIN_TIME_TO_GET_REWARD`), both
  `ReceiveSpiritPoint` and `ReceiveStarCore` pay `+0`.
- **Completion scaling:** `completionPercentage = min(100, meditationTime / totalTime * 100)`
  multiplies both rewards (`adjustReward = reward * completionPercentage / 100`). The
  `min(100, …)` clamp means a restarted-then-completed session caps at 100% (no over-reward
  even though `meditationTime` can exceed the final segment's `totalTime`).

The **base** reward amount instead uses `MeditationManager.Instance.meditateTime` (the
configured session duration in minutes), not `userMeditateTime`.

Because the accumulator credits the full cross-segment time, a session split by a mode
change (e.g. 40s + 30s) now correctly clears the 60s gate and scales rewards by the true
total, where previously only the final segment counted.

`userMeditateTime` is computed as `accumulatedMeditateTime + <current segment elapsed>`:

| End path | Current-segment elapsed | Credited `userMeditateTime` |
|---|---|---|
| `OnTimeEnded` (foreground timer reaches 0) | `totalTime` (segment fully elapsed) | `accumulatedMeditateTime + totalTime` |
| `OnBackgroundTimerExpired` (native timer fired while backgrounded) | `totalTime` | `accumulatedMeditateTime + totalTime` |
| `OnMeditationEndedByUser` (user ends early) | `totalTime - meditateTime` | `accumulatedMeditateTime + (totalTime - meditateTime)` |

In all paths the credited time is forced to `0` if
`CurrentTimeMs() < MeditationManager.lastCompleteMeditationTime` (anti-cheat / clock guard).
`lastCompleteMeditationTime` is a `double` UTC unix-ms epoch timestamp (previously `float`,
which only has ~2 minutes of precision at today's epoch magnitude — that rounding error could
spuriously trip this guard on legitimate back-to-back sessions, e.g. repeated cheat-time testing,
zeroing `userMeditateTime` for no real reason).

---

## Restart flow (pause → pick a new mode in `PopupChooseMode`)

1. User pauses → `OnAudioPlayStateChanged(false)` shows `ChooseMode(Pause)`.
2. User picks a mode/duration → `MeditationManager.isRestartSession = true`, audio restarts.
3. `OnAudioPlayStateChanged(true)` sees `isRestartSession` and, **before resetting the timer**,
   banks the abandoned segment's elapsed time:

   ```csharp
   accumulatedMeditateTime += Mathf.Max(0f, totalTime - meditateTime);
   ```

   then resets `meditateTime`, `totalTime`, and `endTimestamp` to the new full duration.

`accumulatedMeditateTime` is reset to `0` in `Init()` at the start of every fresh session.

### Why this exists

Before the accumulator, a restart overwrote `totalTime`/`meditateTime` with the new
duration, **discarding** everything meditated in the previous segment. On completion
`userMeditateTime = totalTime` reflected only the final segment. Multi-segment sessions
therefore under-credited playtime and could miss the ≥300s / ≥3600s achievement
thresholds. Accumulating each segment's elapsed time fixes this.

---

## Key methods

| Method | Role |
|---|---|
| `Init()` | Starts a session: resets timer state (incl. `accumulatedMeditateTime = 0`), starts countdown. |
| `SyncRemainingTime()` | Recomputes `meditateTime` from `endTimestamp`/`totalPausedTime`/`cheatTime`; ends the session when it hits 0. |
| `OnTimeEnded()` | Foreground normal completion. |
| `OnBackgroundTimerExpired()` | Completion detected after returning from background. |
| `OnMeditationEndedByUser()` | User ends the session early. |
| `OnAudioPlayStateChanged(bool)` | Pause/resume/restart hub — banks `accumulatedMeditateTime` on restart. |