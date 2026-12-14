# Calories Burned (Sport Mode)

Active-calorie tracking during Sport-mode meditation sessions. The live in-session number is a
**local formula-based estimate** driven by step counts (height/weight/age/activity → kcal, the
way Strava-style trackers turn cadence into effort), reconciled against real Android Health
Connect data roughly once a minute. Shown live during the session via its own dedicated UI
fields, and again in the reward popup when the session ends. Sport mode also tracks steps
concurrently (see `step_counter.md`) — the two trackers are independent and run side by side, but
the calorie estimate now *consumes* the step tracker's live count as one of its inputs.

---

## How It Works

### Session Lifecycle

```
IDLE ──[StartTracking]──► RUNNING ──[StopTrackingAndGetCalories]──► IDLE
                              │↕[PauseSession / ResumeSession]
                            PAUSED
```

Same three-state shape as `StepSessionManager` (`Idle/Running/Paused`). Unlike the old design,
neither `PauseSession()` nor `ResumeSession()` makes a native query anymore — both are fully
synchronous. Pausing finalizes the in-flight local-estimate tick (so no partial progress is
lost) and freezes; resuming re-anchors the step/tick baseline and shifts the open Health-Connect
reconciliation window forward by the paused duration, so paused wall-clock time is excluded from
the next reconciliation query — the same outcome the old per-interval HC queries achieved, just
computed differently.

- `PauseSession()` — no-op unless `Running`. Runs one final estimate tick for
  `[last tick boundary, now]`, then flips `State` to `Paused`.
- `ResumeSession()` — no-op unless `Paused`. Shifts `_reconcileWindowStartUtc` forward by the
  paused duration, re-baselines the step snapshot, and flips back to `Running`.
- `CurrentDisplayedCalories` (a plain `float` property) and `StopTrackingAndGetCalories()` both
  read/return the same running total (`_displayedCalories`) — reading it is a pure in-memory
  return with no native query at all, except `StopTrackingAndGetCalories()`, which forces one
  last reconciliation against Health Connect before returning (see below).

### Why No Foreground Sensor (and no background service either)

Steps have `TYPE_STEP_COUNTER`/`TYPE_STEP_DETECTOR` — universal Android hardware sensors — so
`StepSessionManager` can show a live count and has a hardware fallback when Health Connect has no
data or permission isn't granted. **There is no equivalent sensor for active calories.** Health
Connect is the *only authoritative* source, and it's only populated by other apps/wearables
(Google Fit, Samsung Health, a paired fitness band, etc.) that explicitly write
`ActiveCaloriesBurnedRecord` data. This is exactly why the live display no longer depends on
Health Connect being populated at all — it estimates locally from steps instead, and only asks
Health Connect for a periodic sanity-check.

C# async task loops don't survive screen-off / app-backgrounded on Android (Doze mode throttles
the thread pool), so there is no attempt to keep either the estimate tick or the reconciliation
tick running while backgrounded. Instead, `FitnessManager` just remembers the wall-clock time and
step snapshot at the moment of backgrounding and, on foreground return, runs a single catch-up
pass covering the whole elapsed window — see "Background Execution (Screen-Off Support)" below.
There used to be a native background service (`CalorieEstimatorService.kt` on Android, CMPedometer
+ GCD timers in `FitnessPlugin.mm` on iOS) replicating the estimate+reconcile loop in native code;
it has been removed in favor of this simpler one-shot catch-up.

### The Estimate Formula

`FitnessEstimateConfig.EstimateKcal(stepsInWindow, windowSeconds, heightM, weightKg, ageYears, activity)`
(`Assets/Cocos/Scripts/Fitness/FitnessEstimateConfig.cs`) — a single pure static function, no
session state:

1. **Cadence**: `cadenceSpm = stepsInWindow / (windowSeconds / 60)` — steps per minute. This is
   where the step count actually drives the result, and it's the shared, sport-agnostic signal
   every sport's MET lookup is keyed on. *Steps' effect.*
2. **MET** (metabolic equivalent) — picked from a per-sport cadence-banded table keyed by
   `SportActivityType` (all 16 sports the user can pick via `SportPopup` — see the table below).
   *Activity's effect.*
3. **Age adjustment**: `ageFactor = 1.0 - (ageYears - 30) * 0.003`, clamped to `[0.7, 1.3]` — a
   small, bounded correction (metabolic rate presumed to decline slightly with age) that can
   never dominate over steps/weight/activity. *Age's effect.*
4. **Base kcal**: `kcal = MET * weightKg * (windowSeconds / 3600) * ageFactor` — the standard
   `MET * kg * hours` conversion. *Weight's effect.*
5. `stepsInWindow == 0` short-circuits to `0` — see "Fake-kcal fallback for sensor-blind sports"
   below for what `FitnessManager` does with that `0` before it reaches the display.

**Why cadence instead of a walking-stride-derived speed.** The formula used to convert steps into
a walking/running "speed" (`distance = steps * heightM * strideFactor`, then `speed = distance /
time`) and pick MET off that. That's a gait/stride assumption that only makes sense for
ambulatory sports — it breaks down for e.g. Golf (a golfer's phone registers very few steps per
minute, mostly walking between shots) or Cycling/Swim/Rowing (barely any footsteps at all).
Cadence — steps per minute — is the literal, honest thing the sensor measures, with no gait
assumption baked in, so it stays meaningful across all 16 sports. `heightM` no longer affects
which MET band gets picked (it's kept as a parameter of `EstimateKcal` only for signature
stability); `weightKg` and `ageYears` still affect the final kcal exactly as before.

**Per-sport MET table.** Each sport has its own 3 cadence thresholds (spm) marking the
low/mid/high/very-high boundaries, and its own 4 MET values, reasoned from the 2011 Compendium of
Physical Activities and banded so a sport's realistic cadence range lands inside its own tier
instead of being crushed by thresholds tuned for a faster-cadence sport. This is the mechanism
that keeps kcal fair across sports with very different natural step counts: Golf's typically low
in-round cadence still lands solidly in Golf's own low/mid band (MET 4.3–4.8, calibrated to real
golf calorie burn) rather than needing Running-level cadence to escape a MET-3.5 floor.

| Sport | Cadence thresholds (spm, low/mid/high) | MET (low/mid/high/very-high) | Kcal fallback? |
|---|---|---|---|
| Running | 163.5 / 239 / 314.5 | 3.5 / 8.3 / 9.8 / 11.5 | — |
| Soccer | 100 / 160 / 220 | 5.0 / 7.0 / 9.0 / 10.0 | — |
| Basketball | 90 / 150 / 210 | 4.5 / 6.0 / 8.0 / 9.3 | ✅ |
| Tenis | 80 / 140 / 200 | 6.0 / 7.3 / 8.0 / 9.5 | ✅ |
| Badminton | 70 / 130 / 190 | 4.5 / 5.5 / 7.0 / 8.0 | ✅ |
| Volleyball | 60 / 110 / 170 | 3.0 / 4.0 / 6.0 / 8.0 | ✅ |
| Dance | 60 / 120 / 180 | 3.0 / 4.8 / 6.5 / 7.8 | ✅ |
| Pickleball | 60 / 110 / 160 | 4.0 / 4.5 / 6.0 / 7.0 | ✅ |
| Boxing | 50 / 100 / 160 | 5.5 / 7.8 / 9.5 / 12.8 | ✅ |
| Climbing | 40 / 80 / 130 | 5.0 / 5.8 / 8.0 / 11.0 | ✅ |
| Skiing | 30 / 70 / 110 | 5.3 / 6.0 / 7.0 / 8.0 | ✅ |
| Cycling | 30 / 70 / 110 | 4.0 / 6.8 / 8.0 / 10.0 | ✅ |
| Golf | 20 / 60 / 90 | 4.3 / 4.8 / 5.5 / 6.0 | ✅ |
| Rowing | 20 / 50 / 90 | 3.5 / 7.0 / 8.5 / 12.0 | ✅ |
| Swim | 10 / 30 / 60 | 5.0 / 5.8 / 8.3 / 9.8 | ✅ |
| Strength | 10 / 30 / 60 | 3.5 / 5.0 / 6.0 / 8.0 | ✅ |

"Kcal fallback?" = `SportMetProfile.AllowKcalFallback` — see "Fake-kcal fallback for sensor-blind
sports" below for what it does and its permission gate.

Running's numbers are unchanged from before this table existed (its cadence thresholds were
back-derived from its old speed thresholds under the default height, so its kcal output at the
default profile is identical). Badminton/Pickleball/Volleyball/Climbing's bands are a best-effort
split of a narrower published MET range into 4 tiers — treat these as a first pass to tune after
real playtested sessions, not a clinical reference. `FitnessEstimateConfig.cs` is the single
canonical source of truth for this table — there is no longer a native (Kotlin/Obj-C) copy of the formula to
keep in sync, since background estimation now reuses the same C# formula via
`ApplyBackgroundCatchUp` instead of duplicating it natively (see "Background Execution" below).
Each sport's `AllowKcalFallback` flag (see "Fake-kcal fallback for sensor-blind sports" below) is
part of the same per-sport table — currently `true` for every sport except Running and Soccer,
`false` for those two.

**Sport selection**: `MeditationManager.sportMode` (set by `SportPopup`, see `sport_mode.md`) is a
plain string (e.g. `"Golf"`). `FitnessEstimateConfig.ParseSportOrDefault(string)` maps it to
`SportActivityType` via `Enum.TryParse` (case-insensitive), falling back to `Running` for a
null/empty/unrecognized value. `FitnessManager.RunEstimateTick()` resolves this fresh on every
tick (not cached at `StartTracking()`), so switching sport mid-session via the in-session config
button takes effect on the very next tick.

The app has no real user body-metric data yet (no height/weight/age/gender anywhere in
`AvatarManager`/`UserService`), so `FitnessEstimateConfig`'s `Default*` constants
(`DefaultHeightM = 1.6`, `DefaultWeightKg = 60`, `DefaultAgeYears = 30`,
`DefaultActivity = Running`) stand in as a single standard profile until the app collects real
ones. Every constant in the file — defaults, per-sport cadence/MET tables, age-adjustment slope,
tick cadences — is independently named and adjustable without touching any state-machine code, so
the formula can be refined for accuracy over time (e.g. once real per-user profile data exists,
the optional parameters can be threaded through from a real source instead of the defaults).

**Sensor-blind sports.** For sports where the phone likely isn't on-body during genuine effort
(Swim, Strength, Rowing, Cycling if the phone isn't in a pocket, low/erratic-cadence sports like
Skiing, Climbing, Golf, and ball/court sports like Basketball, Tennis, Badminton, Volleyball,
Dance, Pickleball, Boxing where cadence is bursty rather than sustained), the step sensor may
register near-zero steps even during a real session. Steps still remain the sole driver of the
*real* estimate for every sport (no separate sensor, and `EstimateKcal` itself never guesses) —
but for every sport except Running and Soccer, a tick with truly zero detected steps no longer
displays a flat `0`; see the fallback below.

### Fake-kcal fallback for sensor-blind sports

Some sports realistically produce near-zero phone steps even during genuine effort (see the list
above). Without a fallback, a full session in one of those sports with no wearable feeding Health
Connect / HealthKit would show `0` kcal the entire time, which looks broken even though the user
was clearly exercising. **Steps themselves are never faked** — only kcal, and only as a last
resort when there is nothing else to estimate from.

`FitnessEstimateConfig.EstimateFallbackKcal(windowSeconds, weightKg, ageYears, activity)` is a
second pure formula, parallel to `EstimateKcal`:

```
fallbackKcal = MetMid * weightKg * (windowSeconds / 3600) * ageFactor      // 0 if not eligible
```

It reuses the sport's own mid MET tier (`MetMid` — "doing the sport at a moderate pace") and the
same clamped age factor as `EstimateKcal`, but has no cadence signal to key off of (there were no
steps). It returns `0` for any sport whose
`SportMetProfile.AllowKcalFallback` is `false` (i.e. Running and Soccer only), so calling it
unconditionally for a non-eligible sport is a harmless no-op.

**Two gates, both must pass before this ever fires:**
1. **Zero steps this tick** (`stepDelta == 0`) — a tick with any real steps always uses the real
   `EstimateKcal` cadence-based estimate instead, never the fallback.
2. **Calorie permission is Granted** (`FitnessManager.LastPermissionState == PermissionState.Granted`
   in the foreground tick; the background service is told the same boolean, captured once when it
   starts — see below). If the user denied calorie permission, or Health Connect/HealthKit is
   unavailable, **nothing is faked**, foreground or background — behavior for a zero-step tick
   stays exactly `0`, same as before this feature. The fallback is only for the case where the
   user said yes but there's simply no data or no steps to work with.

Foreground (`FitnessManager.RunEstimateTick()`, `FitnessManager.cs`): the `stepDelta > 0` branch is
unchanged (`EstimateKcal`); the `stepDelta == 0` branch calls `EstimateFallbackKcal` only when
`LastPermissionState == Granted`, otherwise contributes `0`. Either way the result flows through
the existing `ApplyEstimateIncrement` carry-bank path unchanged, so a real Health Connect/HealthKit
reconciliation later in the session still overrides the fake exactly the same way it overrides a
real estimate: if actual kcal for the window is higher, the difference is added; if lower, the
overage is banked and quietly drained from future increments.

Background catch-up (`FitnessManager.ApplyBackgroundCatchUp`, see "Background Execution" below):
uses the same `LastPermissionState == Granted` gate, but computes both the step-based estimate and
the faked baseline for the whole elapsed background window and applies whichever is **larger**
(`Mathf.Max`) — unlike the foreground tick's strict either/or branch — since a background window
can be far longer than a 5s foreground tick, and a handful of steps scattered across it shouldn't
undercount relative to what the faked baseline alone would have produced.

**Reward-popup interaction.** `MeditateController` forces the reward-popup kcal to `0` only when
`_caloriePermissionDenied` is `true` (an explicit deny) — see "Permission Denied / Unavailable UX"
below. Since the fallback itself never fires in the denied case, this is consistent: a denied
session shows `0` for the same reason it always did, and a granted-but-no-data session now shows a
non-zero fallback-driven number instead of `0`.

#### Burst shaping: why the fallback doesn't feel like a metronome

`EstimateFallbackKcal` returns a *constant* amount every `EstimateTickIntervalSeconds` (5s) tick
(≈0.5 kcal at the default body profile). The UI displays the running total rounded to an integer
(`MeditateController.OnCaloriesUpdatedHandler`, `{kcal:N0}`), so feeding that constant straight into
`ApplyEstimateIncrement` made the visible counter advance by exactly `+1` on a perfectly regular
~9-10s cadence — predictable enough that a user could time it, which read as fake/robotic rather
than like a real sensor.

`FakeKcalBurstScheduler` (`FakeKcalBurstScheduler.cs`) sits between the two: `RunEstimateTick()`'s
fallback branch feeds the steady baseline into `_fakeBurster.Feed(baseline)` instead of applying it
directly, and only *that* method's return value goes through `ApplyEstimateIncrement`. It works by
banking the baseline into an internal buffer and holding it until a randomly-picked target burst
size is reached, then releasing the whole burst at once as a single integer jump:

- Burst size is weighted mostly 1-2 kcal, rarely 3 (`FitnessEstimateConfig.FakeBurstWeightOne` /
  `FakeBurstWeightTwo`, ~50%/40%/10% for 1/2/3) — occasional bigger jumps, never a huge one.
- A hard cap (`FitnessEstimateConfig.FakeBurstMaxHoldTicks`, 8 ticks ≈ 40s) forces a release even if
  the buffer hasn't reached its target yet, so a sport with a very low fallback rate can't stall
  the counter indefinitely.
- The very first burst of a session always targets 1 (not a random 1-3) so the counter moves
  promptly instead of the player staring at `0` through an entire held cycle at session start.
- Every kcal fed in is eventually released — nothing is dropped — so the long-run total and the
  Health Connect/HealthKit reconciliation math (`ApplyEstimateIncrement`'s carry-bank,
  `RunReconciliationTick`) see the exact same cumulative fake total as before; only its timing
  changed. `StopTrackingAndGetCalories()` calls `_fakeBurster.Flush()` after the final estimate tick
  so a partially-filled burst at session end is still added to the final total instead of lost.
- Scoped to the foreground tick only. `ApplyBackgroundCatchUp` still applies
  `EstimateFallbackKcal`'s whole-window value directly (via `Mathf.Max` against the step estimate)
  — a single catch-up pass for an entire background window has no per-tick cadence to smooth in
  the first place, so burst shaping doesn't apply there.
- `FitnessManager.StartTracking()` calls `_fakeBurster.Reset()` so each session starts its own
  independent burst cycle.

### Diagnostic logging (`[KCAL]` tag)

Every decision point in the estimate → fake → reconcile pipeline emits a `[KCAL]`-tagged trace line
via the existing `LogManager` (`Assets/Unity/Script/Shared/LogManager.cs`) — no separate logging
service, just a direct `LogManager.Log($"[KCAL] ...")` call at each site, guarded by
`FitnessEstimateConfig.VerboseKcalLogging` (`bool`, defaults `true`). Because every call still goes
through `LogManager.Log` (which itself no-ops when `LogManager.IsEnabled == false`),
`VerboseKcalLogging` only needs to be flipped to `false` to silence the extra per-tick `[KCAL]`
volume specifically — no wrapper method, no new class. Filter logcat/Xcode console with `KCAL` to
follow a session end-to-end.

What each line answers:

| Log site | What it shows |
|---|---|
| `RunEstimateTick` — `REAL step estimate` | Steps were present this tick → cadence, MET, and age factor (`FitnessEstimateConfig.DescribeEstimate`). |
| `RunEstimateTick` — `FAKE fallback (no steps)` | Zero steps but calorie permission `Granted` → the sport's `MetMid`-based baseline before burst-shaping (`FitnessEstimateConfig.DescribeFallback`). |
| `RunEstimateTick` — `NO fake` | Zero steps and permission not `Granted` → confirms nothing is faked when denied/unavailable. |
| `RunEstimateTick` (trailing line) | The increment actually applied after the carry-bank, and the running `displayedCalories`. |
| `FakeKcalBurstScheduler.Feed` — `HOLD` / `RELEASE` | Whether this tick's fake baseline was banked (still building toward a burst) or released as an integer jump, and the buffer/hold-tick state. |
| `FakeKcalBurstScheduler.Flush` | A partially-filled burst released at session end so it isn't dropped. |
| `RunReconciliationTick` — querying / HC returned | The real `actualKcal` Health Connect/HealthKit returned for the window — confirms whether real data was found at all. |
| `RunReconciliationTick` — `KEEP` / `SYNCED UP` / `SYNCED DOWN (banked)` | How the real value was reconciled: no usable HC data (local estimate stands), real data was higher (deficit added immediately), or real data was lower (overage banked, display never decreases). |
| `ApplyBackgroundCatchUp` | Same real-vs-fake breakdown for the whole background window, plus which of `Mathf.Max(stepEstimate, fakeEstimate)` won. |
| `StartTracking` / `PauseSession` / `ResumeSession` / `StopTrackingAndGetCalories` | Session-lifecycle bookends with `displayedCalories`, so the whole arc is greppable. |

### Live In-Session Display — Two Independent Ticks

`FitnessManager` runs two loops internally (started by `StartTracking()`, stopped by
`StopTrackingAndGetCalories()`), both guarded by a shared generation counter
(`_trackingGeneration`) so a stop/restart can't leave a stale loop running:

```
StartTracking() → EstimateTickLoop (every 5s)         → no HC query, pure local formula
                → ReconciliationTickLoop (every 60s)   → one HC aggregate() query
```

**Estimate tick** (`FitnessEstimateConfig.EstimateTickIntervalSeconds = 5f`): diffs
`StepSessionManager.Instance.TotalSteps` against the last tick's snapshot for the step delta,
runs the formula over the elapsed wall-clock time since the last tick, and applies the result
through the carry-over bank (below) before adding it to `_displayedCalories`. Fires
`OnCaloriesUpdated`. Skipped while `Paused`. **This is the part that's no longer chatty against
Health Connect** — it never makes a native call.

**Reconciliation tick** (`FitnessEstimateConfig.ReconciliationIntervalSeconds = 60f`): queries
`_plugin.QueryCaloriesBurned(_reconcileWindowStartUtc, now)` and compares the result against
`_estimateSinceReconcileStart` (the sum of estimate kcal already shown for that window). Like
`actualKcal`, a stale in-flight result is discarded if `_trackingGeneration` changed while awaiting:

- **Actual > estimate** — add the deficit straight to `_displayedCalories` and fire
  `OnCaloriesUpdated` (the displayed number catches up upward).
- **Actual < estimate** (and `actual > 0`) — bank the overage in `_overEstimateCarryBank`
  instead of touching `_displayedCalories`. **The displayed total never visibly decreases.** The
  next estimate tick's `ApplyEstimateIncrement` drains this bank first, before any new estimate
  kcal reaches the display — so future estimates are quietly pulled down toward reality.
- **Actual == 0 / no data** — treated as "no usable real data": no adjustment, no banking, the
  pure local estimate for that window simply stands. This is the common case on devices with no
  connected wearable.

Either way, the window then rolls forward (`_reconcileWindowStartUtc = now`,
`_estimateSinceReconcileStart = 0`). Skipped while `Paused` (the window just stays open — see
Session Lifecycle above for how pause/resume keep it correct), and the result of an in-flight
query is discarded if `_trackingGeneration` changed while awaiting (session stopped/restarted
mid-query) — same generation-counter pattern `MeditateController`'s old poll loop used,
relocated into `FitnessManager` since it now owns both loops.

`MeditateController` no longer polls anything — it subscribes to `FitnessManager.OnCaloriesUpdated`
exactly the way it already subscribes to `StepSessionManager.OnStepsUpdated`:

```csharp
FitnessManager.Instance.OnCaloriesUpdated += OnCaloriesUpdatedHandler; // InitOnEnable
FitnessManager.Instance.OnCaloriesUpdated -= OnCaloriesUpdatedHandler; // OnDisable

private void OnCaloriesUpdatedHandler(float kcal)
{
    if (kcalCountLabel) kcalCountLabel.text = $"{kcal:N0}";
    if (kcalUnitLabel) kcalUnitLabel.text = "KCAL";
}
```

`ActivateSportMode()` no longer starts/stops a polling loop (`FitnessManager.StartTracking()`/
`StopTrackingAndGetCalories()` own both internal loops directly) — it only does one immediate
synchronous label refresh via `FitnessManager.Instance.CurrentDisplayedCalories` for the case
where Sport mode is re-entered mid-session (state already `Running`/`Paused`, loops never
stopped), so the label doesn't sit blank until the next tick fires.

### Background Execution (Screen-Off Support)

There is no native background service or timer chain on either platform — backgrounding is
handled entirely by a single catch-up pass in `FitnessManager` when the app returns to the
foreground. No live kcal updates happen while the screen is off; the whole elapsed window is
estimated and reconciled in one shot on return.

**Going background** (`OnApplicationPause(true)`, `State == Running`):
- Runs one final `RunEstimateTick()` to finalize the partial foreground tick — this also anchors
  `_lastEstimateTickUtc` and `_lastStepSnapshot` to "now", which become the start of the
  background window.
- Sets `_backgroundCatchUpPending = true` and returns. No native call is made; the app is free to
  be suspended/Doze'd for as long as the OS likes.
- While this flag is set, the normal `EstimateTickLoop`/`ReconciliationTickLoop` `Task.Delay`
  continuations skip their tick bodies entirely if they happen to fire (they can't meaningfully
  run while backgrounded anyway, and skipping avoids a stray huge-elapsed-time tick racing the
  catch-up on resume).

**Returning to foreground** (`OnApplicationPause(false)`, `_backgroundCatchUpPending == true`):
- Subscribes a one-shot handler, `ApplyBackgroundCatchUp(int reconciledSteps)`, to
  `StepSessionManager.OnStepsUpdated`. `StepSessionManager` always performs its own async
  background-step reconciliation (querying Health Connect / CMPedometer for the elapsed window)
  and fires `OnStepsUpdated` once with the true post-background step total — waiting for that
  event (rather than reading `StepSessionManager.Instance.TotalSteps` immediately) is what avoids
  double-counting background steps (see "Double-counting prevention" below).

**`ApplyBackgroundCatchUp(reconciledSteps)`** — runs once, when that event fires:
1. `windowSeconds = now - _lastEstimateTickUtc` (the whole background duration);
   `stepDelta = max(0, reconciledSteps - _lastStepSnapshot)`.
2. Computes **both**:
   - `stepEstimate = FitnessEstimateConfig.EstimateKcal(stepDelta, windowSeconds, activity)`
     — `0` if `stepDelta == 0`, same formula as a foreground tick.
   - `fakeEstimate = FitnessEstimateConfig.EstimateFallbackKcal(windowSeconds, activity)` — `0`
     unless `LastPermissionState == Granted` (same permission gate as foreground).
   and applies `Mathf.Max(stepEstimate, fakeEstimate)` through the existing carry-bank
   (`ApplyEstimateIncrement`) into `_displayedCalories`, firing `OnCaloriesUpdated`. Taking the
   larger of the two — rather than the foreground tick's strict "any steps → real estimate only"
   rule — accounts for a background window being much longer than a 5s foreground tick: a
   handful of registered steps over, say, 20 minutes backgrounded shouldn't undercount a real
   session relative to what the faked baseline alone would have produced.
3. Runs one `RunReconciliationTick(...)` — the exact same Health Connect reconciliation a normal
   60s foreground tick performs — against the still-open `_reconcileWindowStartUtc` window
   (unchanged since it was left open at background-entry, same as a `Paused` session).
4. Clears `_backgroundCatchUpPending`, letting `EstimateTickLoop`/`ReconciliationTickLoop` resume
   normal ticking.

A `_trackingGeneration` staleness check discards the catch-up if the session was stopped/restarted
while the reconciliation was in flight, same pattern used elsewhere in `FitnessManager`.

**Double-counting prevention**: if `_lastStepSnapshot` were set immediately on foreground return
(before `StepSessionManager`'s own background-step reconciliation completes), `ApplyBackgroundCatchUp`
would never fire with the real total — waiting for `StepSessionManager.OnStepsUpdated` is exactly
what supplies the correctly-reconciled `reconciledSteps` argument, so `stepDelta` reflects the true
number of steps taken while backgrounded, not zero and not a double-count.

### Pause / Resume and Cross-Mode Persistence

`OnAudioPlayStateChanged()` calls `FitnessManager.Instance.PauseSession()` unconditionally on
pause and `FitnessManager.Instance.ResumeSession()` on resume when `UserIntent == Sport`. The
neighboring `StepSessionManager.Instance.ResumeSession()` call resumes when
`UserIntent == Move` **or** `Sport`, since Sport mode now tracks steps too (see
`step_counter.md`) — switching from Move to Sport (or back) while paused, then resuming,
correctly un-pauses the shared step session instead of leaving it stuck in `Paused`. Both
`ResumeSession()` methods no-op internally if the session isn't in the expected state, so it's
safe to call them regardless of which mode is currently active.

`ActivateSportMode()` mirrors `ActivateMoveMode()`'s Idle-state check: it only calls
`StartTracking()` (which resets `_displayedCalories`/`_overEstimateCarryBank` to 0) when
`FitnessManager.Instance.State == Idle`. If the state is `Paused` — meaning the user switched
away to another mode mid-session and is now switching back — `StartTracking()` is skipped
entirely, so the previously accumulated kcal carries over, and the immediate
`CurrentDisplayedCalories` refresh (above) redisplays it without waiting for a tick.

**Physical activity permission gates the Health Connect request entirely.** In
`ActivateSportMode()`, the combined Health Connect request (`CheckAndRequestSportPermissions()`)
only runs if `ACTIVITY_RECOGNITION` (checked first, see `step_counter.md`) was granted — an
early `if (!stepGranted) return;` skips it otherwise. Without step tracking there's nothing for
Sport mode to track, so there's no reason to also prompt for (or warn about) Health Connect:
only `stepPermissionWarningNode` shows, and `caloriePermissionWarningNode` stays hidden (it's
already reset to inactive by the caller before `ActivateSportMode()` runs).

Leaving the meditate screen entirely (`OnDisable()`) calls
`FitnessManager.Instance.StopTrackingAndGetCalories()` (return value discarded) alongside
`StepSessionManager.Instance.StopSession()`, fully resetting the session to `Idle` so re-entering
Sport mode later starts fresh at 0.

---

## Architecture

```
Assets/Cocos/Scripts/Fitness/
├── IFitnessPlugin.cs           — platform interface
├── NullFitnessPlugin.cs        — editor only
├── AndroidFitnessPlugin.cs     — calls FitnessBridge.kt via AndroidJavaClass
├── IosFitnessPlugin.cs         — calls FitnessPlugin.mm via DllImport("__Internal")
├── FitnessEstimateConfig.cs    — SportActivityType enum, all tunable formula constants,
│                                 the pure EstimateKcal(...) formula function
└── FitnessManager.cs           — MonoBehaviour singleton; lazy-instantiated like StepSessionManager;
                                  owns the estimate-tick and reconciliation-tick loops, plus the
                                  single background-catch-up pass on foreground return

Assets/Plugins/Android/Fitness/
├── FitnessBridge.kt                   — @JvmStatic bridge; HC aggregate query + permission check
└── HealthConnectPermissionActivity.kt — real PermissionController grant-request flow

Assets/Plugins/iOS/Fitness/
└── FitnessPlugin.mm        — HKHealthStore bridge; HKStatisticsQuery aggregate + HKQuantitySample write
```

`FitnessManager.Instance` is created on first access (own `GameObject` + `DontDestroyOnLoad`), the
same lazy pattern as `StepSessionManager` — not registered in `LoadingSceneManager`, since Sport
mode is optional. `FitnessEstimateConfig` is a plain static class with no Unity lifecycle — it's a
pure formula library, trivially testable in isolation from the MonoBehaviour/timing concerns that
live in `FitnessManager`.

---

## Permissions Required

### Android (`AndroidManifest.xml` — already added)
```xml
<uses-permission android:name="android.permission.health.READ_ACTIVE_CALORIES_BURNED" />
<uses-permission android:name="android.permission.health.WRITE_ACTIVE_CALORIES_BURNED" />

<activity
    android:name="network.spiro.HealthConnectPermissionActivity"
    android:exported="false"
    android:theme="@android:style/Theme.Translucent.NoTitleBar" />
```

Read and write are **requested independently** — granting one does not require or
imply the other. The normal Sport-mode flow requests read alongside the Health
Connect step permission in a **single combined dialog**
(`FitnessBridge.checkAndRequestSportPermissions` → `{STEP_READ, CAL_READ}`).
Write is only requested lazily, the first time the dev-only "write test calories"
cheat (see below) is used (`FitnessBridge.writeTestCalories` → `WRITE_PERMISSIONS`).
`HealthConnectPermissionActivity` is parameterized by a static `pendingPermissions`
set (alongside the existing `pendingCallback`) so all flows reuse the same
Activity instead of needing separate ones for each permission set.

The *runtime request* was always isolated to the cheat, but the manifest
*declaration* of `WRITE_ACTIVE_CALORIES_BURNED` was not — it was always present
in `Assets/Plugins/Android/AndroidManifest.xml`, regardless of whether the app
ever requested it. Since Health Connect permissions are sensitive on Google
Play, a declared-but-unused write permission can trigger Play Console's
permissions-declaration/justification flow. `AndroidBuildProcessor.cs`
(`IPostGenerateGradleAndroidProject`) now strips the
`WRITE_ACTIVE_CALORIES_BURNED` `<uses-permission>` entry from the **generated**
`unityLibrary/src/main/AndroidManifest.xml` whenever
`AppConfig.AllowTestCaloriesWritePermission` is `false` — the source asset
itself is left untouched; only the build output is patched, mirroring
`iOSBuildPostProcessor`'s Info.plist handling below. `READ_ACTIVE_CALORIES_BURNED`
and `HealthConnectPermissionActivity` are always kept.

**Unlike steps, there is no OS runtime permission (`ACTIVITY_RECOGNITION`-style) for calories** — Health Connect's own in-app grant dialog is the only gate. Steps' `StepBridge.reconcile()` only *checks* `getGrantedPermissions()` and silently falls back to the hardware sensor if not granted; that gap is invisible for steps but would be fatal for calories (everything would silently read 0 forever). So this feature implements the **real** grant flow, which in sport mode is now a combined single dialog:

1. `FitnessBridge.checkAndRequestSportPermissions()` queries `getGrantedPermissions()`.
2. If both `STEP_READ` and `CAL_READ` are already granted, it resolves immediately (no dialog).
3. Otherwise it filters to only the not-yet-granted subset, sets `HealthConnectPermissionActivity.pendingPermissions` to that subset, and launches `HealthConnectPermissionActivity` — a minimal `ComponentActivity` that calls `registerForActivityResult(PermissionController.createRequestPermissionResultContract())` before `onStart()` (which is why a dedicated Activity is needed rather than retrofitting `SpiroActivity`).
4. When the dialog closes, the adapter callback **re-queries** `getGrantedPermissions()` individually to report `(stepsGranted, caloriesGranted, hcAvailable=true)` back to `FitnessManager.CheckAndRequestSportPermissions()`. Re-querying (rather than using the single `allGranted` bool from the Activity) correctly handles partial grants (e.g., user grants steps but denies calories).
5. The result is forwarded to `MeditateController.ActivateSportMode()` via `AndroidFitnessPlugin.CombinedPermissionProxy` (an `AndroidJavaProxy` bridging the `FitnessBridge$CombinedPermissionCallback` Java interface), via a static holder (`HealthConnectPermissionActivity.pendingCallback`) that bridges the proxy across the Intent-launch boundary (proxy objects aren't `Parcelable`).

Walk mode uses the older single-calorie-only path (`FitnessBridge.checkAndRequestPermission`) — unchanged.

Also requires **Health Connect itself to be installed** on the device (bundled on Android 14+, a separate Play Store app on Android 13 and below). `FitnessBridge.isHealthConnectAvailable()` checks this; `FitnessManager.PermissionState.HealthConnectUnavailable` surfaces it.

### iOS (`Info.plist` — added by `iOSBuildPostProcessor.AddHealthKitCapability()`)
```xml
<key>NSHealthShareUsageDescription</key>
<string>Used to read active calories burned during your Sport-mode sessions.</string>
<key>NSHealthUpdateUsageDescription</key>
<string>Used to record calorie data for testing during development.</string>
```
Plus the HealthKit capability + entitlements file on the main Xcode target, and `HealthKit.framework` linked into `UnityFramework` (not weak-linked by Unity's default template, unlike CoreMotion).

Read and write authorization are requested **together** in a single `requestAuthorizationToShareTypes:readTypes:` call (`FitnessPlugin.mm`'s `requestPermission:`), unlike Android's independently-gated read/write. HealthKit's authorization API doesn't support two well-behaved incremental requests, and re-prompting UX is poor — so rather than gating write per-request, the whole `shareTypes` set is gated on a single build flag: `requestPermission:` now takes an `allowWrite` parameter (sourced from `AppConfig.AllowTestCaloriesWritePermission`, threaded through `IFitnessPlugin.CheckAndRequestPermission(bool allowWrite)` → `IosFitnessPlugin` → the native bridge). When `allowWrite` is `false` (store-release builds), `shareTypes` is an empty `NSSet`, so HealthKit never surfaces a write/share prompt to any user — only the read prompt. `iOSBuildPostProcessor.AddHealthKitCapability()` mirrors this at build time: it only adds `NSHealthUpdateUsageDescription` to Info.plist when the same flag is `true`, and removes it otherwise (Append builds included).

**Sport mode uses a separate, dedicated entry point.** Because `requestPermission:` above is shared by both Walk mode (`FitnessManager.CheckAndRequestPermission`) and Sport mode, Sport mode requests its energy read via a separate native method, `requestSportPermission:` (bridged as `_spiro_fitness_request_sport_permission`), that requests `readTypes = {activeEnergyBurned}` with an empty `shareTypes` (Sport mode never needs write) in its own `requestAuthorizationToShareTypes:readTypes:` call. `IosFitnessPlugin.CheckAndRequestSportPermissions()` calls this entry point instead of reusing `CheckAndRequestPermission(false)`; Walk mode's own calorie-only (± write) request is untouched.

### Why iOS's permission result is optimistic, not verified

Health Connect's `getGrantedPermissions()` lets Android definitively report `granted: true/false`. HealthKit has no equivalent for *read* types — `requestAuthorizationToShareTypes:readTypes:`'s completion handler only reports whether the request itself completed without a system error, never whether the user tapped Allow or Don't Allow. This is deliberate Apple privacy behavior: an app must not be able to infer a user's health data sharing choices from a denial.

`IosFitnessPlugin.CheckAndRequestPermission()` resolves `true` whenever the request completes without error — an optimistic "presumed granted," not a verified one. This is the standard HealthKit-app pattern, and the only choice that doesn't regress the feature: `MeditateController.ActivateSportMode()` gates all tracking on this boolean, so returning `false` defensively whenever iOS can't *prove* a grant would make Sport mode appear permanently broken for every iOS user. A real denial still surfaces correctly — just downstream, as `QueryCaloriesBurned` returning `0f` forever, exactly like "granted but Health has no data" (which, per the new design, now just means reconciliation keeps trusting the local estimate every minute instead of forever returning `0` to the live display).

Practical consequence: `FitnessManager.PermissionState.Denied` is effectively unreachable on iOS in normal operation (it would require `HKHealthStore.isHealthDataAvailable()` to be `NO`, or a genuine request error). "Permission denied" and "granted but zero data" collapse into the same hidden-row UI state on iOS too — but unlike Android, where that's just an unimplemented UI nicety (see Known Limitations), on iOS the collapse is unavoidable by platform design.

---

## Permission Denied / Unavailable UX

If `FitnessManager.CheckAndRequestPermission()` resolves `false` (denied or Health Connect unavailable):
- `caloriePermissionWarningNode` is activated (wire a warning message + an "Open Settings" button calling `MeditateController.OnOpenCaloriePermissionSettingsBtn()`).
- `FitnessManager.StartTracking()` is **not** called.
- The reward popup receives `0` kcal (`_caloriePermissionDenied = true` short-circuits the value in `MeditateController`'s end-of-session handlers), so the calorie row is hidden — same behavior as `0` from "granted but no data," since the UI doesn't currently distinguish the two causes (see Known Limitations). `RewardPopupController.ShowRewardPopup()` itself has no mode check — it shows the calorie row whenever the value is `> 0`.

### Re-prompting after the in-app dialog stops appearing

`CheckAndRequestPermission()` re-shows Health Connect's native grant **dialog** —
but Android's underlying runtime-permission system stops presenting that dialog
once the user has denied it a couple of times; calling it again then just silently
resolves `false`. `MeditateController.OnOpenHealthConnectSetting()` →
`FitnessManager.OpenHealthConnectSettings()` → `FitnessBridge.openHealthConnectSettings()`
is the escape hatch for that case — it deep-links straight into Health Connect's
own UI instead of asking in-app, branching on `HealthConnectClient.getSdkStatus()`:

- **`SDK_AVAILABLE`** — opens this app's permission-toggle screen directly inside
  Health Connect via the Android 14+ system action
  `"android.health.connect.action.MANAGE_HEALTH_PERMISSIONS"` (extra:
  `Intent.EXTRA_PACKAGE_NAME` = this app's package name). Falls back to Health
  Connect's own home screen (`HealthConnectClient.ACTION_HEALTH_CONNECT_SETTINGS`)
  if that action isn't handled (older OS/Health Connect versions).
- **`SDK_UNAVAILABLE_PROVIDER_UPDATE_REQUIRED`** (Health Connect not installed, or
  needs updating) — opens the Play Store listing with the onboarding flow appended:
  `market://details?id=com.google.android.apps.healthdata&url=healthconnect://onboarding`,
  falling back to the `https://play.google.com/store/apps/details?id=...` web URL
  if no Play Store app can handle `market://`.
- **`SDK_UNAVAILABLE`** (device can't support Health Connect at all) — no-op.

This is additive: `OnOpenCaloriePermissionSettingsBtn()` (generic OS app-settings
page) is unchanged and still available as the other action on
`caloriePermissionWarningNode`.

### Permission Settings Return

Tapping either `OnOpenCaloriePermissionSettingsBtn()` or `OnOpenHealthConnectSetting()` sets
`MeditateController._caloriePermissionSettingsOpened = true` before sending the user to Settings /
Health Connect. On the next foreground return (`MeditateController.OnApplicationPause(false)` →
`HandlePermissionSettingsReturn()`), if that flag is set and `UserIntent` is still `Sport`, the
controller calls `TreatCaloriePermissionAsGranted()`: it clears `_caloriePermissionDenied`, hides
`caloriePermissionWarningNode`, shows `kcalCountNode`, and — if `FitnessManager.State == Idle` —
calls `FitnessManager.StartTracking()` directly (no permission check is re-run, so no dialog can
reappear). If the user didn't actually grant it, tracking just never receives data and the kcal
label stays at `0`. The flag is one-shot: it's consumed on the first foreground return and reset to
`false` at the start of every new session (`Init()`) and on restart, so the next fresh open checks
permission normally again. The mirror flag/handler for steps (`_stepPermissionSettingsOpened` /
`TreatStepPermissionAsGranted()`) is documented in `step_counter.md`.

---

## UI Integration

### Meditate Scene
`MeditateController` has these `[SerializeField]` fields for calories:
```csharp
[SerializeField] private GameObject caloriePermissionWarningNode;
[SerializeField] private GameObject kcalCountNode;
[SerializeField] private TextMeshProUGUI kcalCountLabel;
[SerializeField] private TextMeshProUGUI kcalUnitLabel;
```
**Wire in Unity Editor (MeditateController prefab):**
1. Add a `GameObject` → name it `CaloriePermissionWarningNode`, with a child button wired to `OnOpenCaloriePermissionSettingsBtn`.
2. Add a `GameObject` → name it `KcalCountNode`, with a child `TextMeshProUGUI` named `KcalCountLabel` (and a unit label) — same hierarchy shape as `StepCountNode` (see `step_counter.md`).
3. Assign all to the `MeditateController` Inspector fields.

The live calorie count has its own dedicated UI node (`kcalCountNode`/`kcalCountLabel`/
`kcalUnitLabel`), updated via `FitnessManager.OnCaloriesUpdated` (see "Live In-Session Display"
above) rather than a poll — it no longer reuses Move mode's step fields. Sport mode's own step
display (`stepSportCountNode`/`stepSportCountLabel`/`stepSportUnitLabel`) is documented in
`step_counter.md`.

### Reward Popup
`RewardPopupController` has one new `[SerializeField]` field:
```csharp
[SerializeField] private TextMeshProUGUI rewardCalorieCountLabel;
```
Hidden when `_calorieCount == 0` (denied permission, or genuinely zero kcal) — no mode check, the row shows for any session where calories were tracked.

**Wire in Unity Editor (RewardPopupController prefab):**
1. Add a child `TextMeshProUGUI` → name it `RewardCalorieCountLabel`.
2. Assign it to the `RewardPopupController` Inspector field.

---

## Key Files Changed

| File | Change |
|------|--------|
| `FitnessEstimateConfig.cs` (new) | `SportActivityType` enum (`Running`); all tunable constants for the default body-metric profile, stride length, MET bands, age adjustment, and tick cadences; the pure `EstimateKcal(...)` formula |
| `FitnessManager.cs` | Replaced the old per-pause Health-Connect-query design with a local estimate (`EstimateTickLoop`, every 5s, no native call) reconciled against Health Connect roughly once a minute (`ReconciliationTickLoop`); `_displayedCalories` (only ever increases) + `_overEstimateCarryBank` (absorbs over-estimates without ever decreasing the display) replace `_accumulatedCalories`; `PauseSession()`/`ResumeSession()` are now synchronous; new `OnCaloriesUpdated` event and `CurrentDisplayedCalories` getter; `GetCurrentCalories()` removed; added `OnApplicationPause` handler to start/stop native background service; `OnBackgroundCaloriesUpdated` UnitySendMessage receiver; `RebaselineAfterBackground` one-shot step-snapshot handler to prevent double-counting bg steps |
| `CalorieEstimatorService.kt` (new) | Android foreground service (`foregroundServiceType=health`) running estimate + reconcile coroutine loops in Kotlin while screen is off; reads step increments from `StepCounterService`; mirrors `FitnessEstimateConfig` formula exactly; sends live updates via UnitySendMessage |
| `FitnessBridge.kt` | +`startBackgroundEstimation`, `stopBackgroundEstimation`, `getBackgroundDisplayedKcal` static methods |
| `FitnessPlugin.mm` | +background estimation via `CMPedometer` + recursive GCD `dispatch_after` timers; `startBackgroundEstimation:`, `stopBackgroundEstimation`, `getBackgroundDisplayedKcal` methods; 3 new C bridge exports |
| `IFitnessPlugin.cs` | +`StartBackgroundEstimation`, `StopBackgroundEstimation`, `GetBackgroundDisplayedKcal` |
| `AndroidFitnessPlugin.cs`, `IosFitnessPlugin.cs`, `NullFitnessPlugin.cs` | +implementations of the 3 new background estimation interface methods |
| `AndroidManifest.xml` | +`CalorieEstimatorService` service declaration (`foregroundServiceType="health"`) |
| `MeditateController.cs` | Removed `StartCaloriePolling`/`StopCaloriePolling`/`PollCaloriesLoop`/`OnCaloriesPolled`/`_caloriePollGeneration` entirely (loop ownership moved into `FitnessManager`); subscribes to `FitnessManager.OnCaloriesUpdated` in `InitOnEnable()`/`OnDisable()`, mirroring the existing `StepSessionManager.OnStepsUpdated` wiring; `ActivateSportMode()` does one immediate `CurrentDisplayedCalories` label refresh when re-entering Sport mode mid-session |
| `RewardPopupController.cs` | `SetCalorieCount()`, `rewardCalorieCountLabel` show/hide based on value only (no mode check), `ResetText()` cleanup |
| `AndroidManifest.xml` | Added `health.READ_ACTIVE_CALORIES_BURNED` / `WRITE_ACTIVE_CALORIES_BURNED`, `HealthConnectPermissionActivity` declaration |
| `FitnessBridge.kt`, `HealthConnectPermissionActivity.kt` | Native Health Connect calorie query + real permission-request flow; `writeTestCalories` insert path + generalized `pendingPermissions` for the dev-cheat write flow; `openHealthConnectSettings()` deep-link/Play-Store redirect |
| `IFitnessPlugin.cs`, `AndroidFitnessPlugin.cs`, `NullFitnessPlugin.cs` | `OpenHealthConnectSettings()` added to the platform interface (Android implementation calls into `FitnessBridge`; editor no-op) |
| `CheatManagerApp.cs` | "Fitness" cheat category — writes a fake calorie record into Health Connect (Android) / HealthKit (iOS) for testing without a wearable |
| `IosFitnessPlugin.cs` (new) | `IFitnessPlugin` implementation for iOS — `DllImport("__Internal")` + `MonoPInvokeCallback` calls into `FitnessPlugin.mm`, mirroring `IOSStepPlugin.cs`'s pattern |
| `FitnessPlugin.mm` (new) | `HKHealthStore`-based native bridge — `HKStatisticsQuery` (`HKQuantityTypeIdentifierActiveEnergyBurned`, `HKStatisticsOptionCumulativeSum`) for reads, `HKQuantitySample` + `saveObject:withCompletion:` for the dev-cheat write, `requestAuthorizationToShareTypes:readTypes:` for permission, `UIApplicationOpenSettingsURLString` for settings |
| `FitnessManager.cs` | Platform switch in `Awake()` gets a `UNITY_IOS && !UNITY_EDITOR` branch selecting `IosFitnessPlugin`; `OpenAppSettings()` gets a matching iOS branch delegating to `OpenHealthConnectSettings()` |
| `iOSBuildPostProcessor.cs` | `AddHealthKitCapability()` — adds `NSHealthShareUsageDescription` (always) and `NSHealthUpdateUsageDescription` (only when `AppConfig.AllowTestCaloriesWritePermission`) to Info.plist, links `HealthKit.framework`, adds the HealthKit capability + entitlements file |
| `AppConfig.cs` (new) | `AllowTestCaloriesWritePermission` — single build flag gating the write-calories permission surface on both platforms |
| `AndroidBuildProcessor.cs` | `RemoveWriteCaloriesPermissionIfDisabled()` — strips `WRITE_ACTIVE_CALORIES_BURNED` from the generated `AndroidManifest.xml` when the flag above is `false` |
| `IFitnessPlugin.cs`, `AndroidFitnessPlugin.cs`, `NullFitnessPlugin.cs`, `IosFitnessPlugin.cs` | `CheckAndRequestPermission()` → `CheckAndRequestPermission(bool allowWrite)` |
| `FitnessEstimateConfig.cs` | **Sport-aware formula.** `SportActivityType` expanded from `Running`-only to all 16 `SportPopup` sports; `EstimateKcal`'s intermediate signal switched from a walking-stride-derived `speedKmh` to plain cadence (`stepsInWindow / (windowSeconds/60)`), which stays meaningful for non-ambulatory sports; added a `SportMetProfile` struct + `SportProfiles` dictionary holding each sport's own 3 cadence thresholds + 4 MET values; added `ParseSportOrDefault(string)` to map `MeditationManager.sportMode` to the enum, falling back to `Running` |
| `FitnessManager.cs` | `RunEstimateTick()` resolves `MeditationManager.Instance.sportMode` via `ParseSportOrDefault` every tick and passes it into `EstimateKcal`; `OnApplicationPause(true)` passes the sport string into `StartBackgroundEstimation` |
| `IFitnessPlugin.cs`, `AndroidFitnessPlugin.cs`, `IosFitnessPlugin.cs`, `NullFitnessPlugin.cs` | `StartBackgroundEstimation` gained a `string sportName` parameter |
| `FitnessBridge.kt` | `startBackgroundEstimation` forwards `sportName` to `CalorieEstimatorService` via a new `EXTRA_SPORT_NAME` intent extra |
| `CalorieEstimatorService.kt` | Replaced the Running-only speed-banded formula with the same cadence-based, 16-sport `SPORT_PROFILES` table as `FitnessEstimateConfig.cs`; falls back to Running for an unrecognized/blank sport extra |
| `FitnessPlugin.mm` | Replaced the Running-only speed-banded formula (which also had a stale `kMetLow = 6.0f` instead of `3.5f`) with the same cadence-based, 16-sport `kSportProfiles` table; `startBackgroundEstimation:weightKg:ageYears:` gained a `sport:` (`NSString *`) parameter, resolved to a `SportMetProfile` via a `std::map<std::string, SportMetProfile>` lookup |
| `FitnessEstimateConfig.cs` | **Heart-rate-aware formula.** Added `NoHeartRateBpm`/`HeartRateValidMin/MaxBpm`/`HeartRateReferenceBpm`/`HeartRateAdjustmentPerBpm`/`HeartRateFactorMin/Max` constants; `EstimateKcal` gained a trailing optional `avgHeartRateBpm` parameter and now multiplies in a new `GetHeartRateFactor(...)` bounded correction (mirrors the existing `ageFactor` pattern) |
| `IFitnessPlugin.cs` | +`Task<float> QueryAverageHeartRate(long startMs, long endMs)` — same "0 = no usable data" sentinel convention as `QueryCaloriesBurned` |
| `FitnessManager.cs` | New cached `_lastAvgHeartRateBpm` field, reset in `StartTracking()`; `RunEstimateTick()` passes it into `EstimateKcal`; `RunReconciliationTick()` now also awaits `QueryAverageHeartRate` alongside `QueryCaloriesBurned` on the same 60s tick and refreshes the cache (after the existing generation-staleness guard) |
| `AndroidFitnessPlugin.cs` | +`QueryAverageHeartRate` + `HeartRateResultProxy` (mirrors `QueryCaloriesBurned`/`CaloriesResultProxy`) |
| `FitnessBridge.kt` | +`HR_READ` permission (Sport-mode-only — not added to Walk mode's `READ_PERMISSIONS`), added to `checkAndRequestSportPermissions`'s requested set and already-granted guard; +`queryAverageHeartRate` static method using `HeartRateRecord.BPM_AVG` aggregate |
| `CalorieEstimatorService.kt` | +HR constants (mirroring `FitnessEstimateConfig.cs`), cached `lastAvgHeartRateBpm`, `heartRateFactor(bpm)` helper multiplied into `estimateKcal(...)`; `runReconcileTick()` now also queries `queryAverageHeartRate` and refreshes the cache |
| `IosFitnessPlugin.cs` | +`QueryAverageHeartRate`; new `_spiro_fitness_request_sport_permission` entry point used by `CheckAndRequestSportPermissions()` instead of reusing `CheckAndRequestPermission(false)`, so Walk mode's request stays untouched |
| `FitnessPlugin.mm` | +`kHr*` constants (mirroring `FitnessEstimateConfig.cs`); +`requestSportPermission:` (energy+heart-rate read, no share types) and `queryAverageHeartRateFrom:to:callback:` (`HKStatisticsOptionDiscreteAverage`); +`heartRateFactor:` helper multiplied into `estimateKcal:windowSec:`; background reconcile tick nests a heart-rate `HKStatisticsQuery` inside the calorie query's completion handler and caches the result into `_bgLastAvgHeartRateBpm`; 2 new C bridge exports |
| `NullFitnessPlugin.cs` | +`QueryAverageHeartRate` → `Task.FromResult(0f)` (neutral, same as production's "no data" case) |
| `AndroidManifest.xml` | +`android.permission.health.READ_HEART_RATE` |
| `FitnessEstimateConfig.cs` | **Fake-kcal fallback for sensor-blind sports.** `SportMetProfile` gained an `AllowKcalFallback` bool (`true` for Cycling/Swim/Strength/Rowing/Skiing/Climbing/Golf, `false` otherwise); added the pure `EstimateFallbackKcal(windowSeconds, weightKg, ageYears, activity)` formula (`MetLow * weightKg * hours * ageFactor`, `0` for ineligible sports); extracted the shared `GetAgeFactor(ageYears)` helper (now used by both `EstimateKcal` and `EstimateFallbackKcal`) |
| `FitnessManager.cs` | `RunEstimateTick()`'s `stepDelta == 0` path now calls `EstimateFallbackKcal` instead of always contributing `0`, but only when `LastPermissionState == PermissionState.Granted`; `OnApplicationPause(true)` passes that same granted-bool into `StartBackgroundEstimation` |
| `IFitnessPlugin.cs`, `AndroidFitnessPlugin.cs`, `IosFitnessPlugin.cs`, `NullFitnessPlugin.cs` | `StartBackgroundEstimation` gained a trailing `bool allowKcalFallback` parameter |
| `FitnessBridge.kt` | `startBackgroundEstimation` gained an `allowKcalFallback: Boolean` param, forwarded via a new `EXTRA_ALLOW_KCAL_FALLBACK` intent extra |
| `CalorieEstimatorService.kt` | `SportMetProfile` gained `allowKcalFallback: Boolean` (mirrors the C# table); reads `EXTRA_ALLOW_KCAL_FALLBACK` in `onStartCommand`; added `fallbackKcal(windowSec)` helper; `runEstimateTick()`'s zero-step path now calls it (gated by the stored flag) instead of returning early |
| `FitnessPlugin.mm` | `SportMetProfile` struct gained `allowKcalFallback` (mirrors the C# table); `startBackgroundEstimation:...` gained an `allowKcalFallback:` param stored in `_bgAllowKcalFallback`; added `fallbackKcalForWindowSec:` helper; `runEstimateTickThenScheduleNext`'s zero-step (or pedometer-error) path now calls it when allowed; `_spiro_fitness_start_background_estimation` C bridge gained the matching `bool` param |
| `FitnessEstimateConfig.cs`, `CalorieEstimatorService.kt`, `FitnessPlugin.mm` | **Expanded fake-kcal fallback + raised baseline.** `AllowKcalFallback`/`allowKcalFallback` flipped to `true` for Dance, Boxing, Tenis, Badminton, Pickleball, Volleyball, Basketball (now `true` for every sport except Running and Soccer); `EstimateFallbackKcal`/`fallbackKcal`/`fallbackKcalForWindowSec:` switched from the sport's `MetLow` tier to its `MetMid` tier for a less conservative fallback baseline |
| `FitnessManager.cs` | **Removed native background estimation service in favor of a single C# catch-up on foreground return.** `OnApplicationPause(true)` no longer calls into native code — it just runs one final `RunEstimateTick()` and sets `_backgroundCatchUpPending = true`. `OnApplicationPause(false)` subscribes a new one-shot `ApplyBackgroundCatchUp(int reconciledSteps)` to `StepSessionManager.OnStepsUpdated` (replacing `RebaselineAfterBackground`), which estimates kcal for the whole elapsed background window using `Mathf.Max(stepEstimate, fakeEstimate)` (querying heart rate for that window), applies it via the existing `ApplyEstimateIncrement`, then runs one `RunReconciliationTick`. `EstimateTickLoop`/`ReconciliationTickLoop` now skip their tick body while `_backgroundCatchUpPending` is set. Removed `_wasRunningWhenBackgrounded`, `_bgAppliedKcal`, `OnBackgroundCaloriesUpdated` (UnitySendMessage receiver) |
| `IFitnessPlugin.cs`, `AndroidFitnessPlugin.cs`, `IosFitnessPlugin.cs`, `NullFitnessPlugin.cs` | Removed `StartBackgroundEstimation`/`StopBackgroundEstimation`/`GetBackgroundDisplayedKcal` — no longer part of the platform contract |
| `CalorieEstimatorService.kt` (deleted) | Removed entirely — the Android foreground background-estimation service is no longer needed |
| `FitnessBridge.kt` | Removed `startBackgroundEstimation`/`stopBackgroundEstimation`/`getBackgroundDisplayedKcal` static methods |
| `FitnessPlugin.mm` | Removed the entire background-estimation block: `_bg*` ivars, the `CMPedometer`-based recursive GCD estimate/reconcile timer chains, the per-sport `kSportProfiles` map + formula helpers (`estimateKcal:windowSec:`, `fallbackKcalForWindowSec:`, `heartRateFactor:`, `applyEstimateIncrement:`), and the 3 background C-bridge exports — the foreground query/permission/write entry points are untouched |
| `AndroidManifest.xml` | The `CalorieEstimatorService` `<service>` declaration is now dead and should be removed manually (see note below) |
| `FakeKcalBurstScheduler.cs` (new) | **Burst-shaped fake kcal.** Banks the flat per-tick `EstimateFallbackKcal` baseline and releases it as randomized integer bursts (mostly 1-2 kcal, rarely 3) instead of a metronomic `+1` per tick — see "Burst shaping" under "Fake-kcal fallback for sensor-blind sports" above. `Feed(baseline)` returns 0 while holding, `Flush()` drains any remainder, `Reset()` clears state for a new session |
| `FitnessEstimateConfig.cs` | Added the "Fake-kcal burst shaping" constants block: `FakeBurstWeightOne`/`FakeBurstWeightTwo` (burst-size roll weights) and `FakeBurstMaxHoldTicks` (hard cap forcing a release) |
| `FitnessManager.cs` | New `_fakeBurster` field (`FakeKcalBurstScheduler`); `StartTracking()` calls `_fakeBurster.Reset()`; `RunEstimateTick()`'s fallback branch now feeds `EstimateFallbackKcal`'s output through `_fakeBurster.Feed(...)` instead of applying it directly; `StopTrackingAndGetCalories()` applies `_fakeBurster.Flush()` after the final tick so a partially-filled burst isn't lost. `ApplyBackgroundCatchUp` is unchanged — burst shaping is foreground-tick-only |
| `FitnessEstimateConfig.cs` | **Diagnostic logging.** Added `VerboseKcalLogging` (`bool`, default `true`) toggle; added pure `DescribeEstimate(...)`/`DescribeFallback(...)` helpers that render the same intermediate values `EstimateKcal`/`EstimateFallbackKcal` compute (cadence, MET, age/HR factors) into human-readable trace strings via the shared private `GetMet`/`GetAgeFactor`/`GetHeartRateFactor` helpers — no formula drift possible |
| `FitnessManager.cs` | Added `[KCAL]`-tagged `LogManager.Log` calls (each guarded inline by `FitnessEstimateConfig.VerboseKcalLogging`, no wrapper method) at every branch of `RunEstimateTick`, `RunReconciliationTick`, `ApplyBackgroundCatchUp`, and the session-lifecycle methods — see "Diagnostic logging" above |
| `FakeKcalBurstScheduler.cs` | Added `[KCAL]`-tagged logs (same guard pattern) in `Feed(...)` (HOLD vs RELEASE) and `Flush()` (banked remainder) |

**Removed the heart-rate adjustment entirely** (supersedes the "Heart-rate-aware formula" rows above — heart rate no longer influences the kcal estimate on any platform):

| File | Change |
|---|---|
| `FitnessEstimateConfig.cs` | Removed the `NoHeartRateBpm`/`HeartRateValidMin/MaxBpm`/`HeartRateReferenceBpm`/`HeartRateAdjustmentPerBpm`/`HeartRateFactorMin/Max` constants, the `GetHeartRateFactor(...)` helper, and the `avgHeartRateBpm` parameter from `EstimateKcal`/`DescribeEstimate`; the formula is now `MET * kg * hours * ageFactor` |
| `IFitnessPlugin.cs` | Removed `Task<float> QueryAverageHeartRate(long, long)` from the platform contract |
| `FitnessManager.cs` | Removed `_lastAvgHeartRateBpm` and every `QueryAverageHeartRate` call (reconciliation tick and `ApplyBackgroundCatchUp`); the background catch-up's now-redundant pre-reconcile generation guard was dropped with the heart-rate query it protected |
| `AndroidFitnessPlugin.cs` | Removed `QueryAverageHeartRate` + `HeartRateResultProxy` |
| `IosFitnessPlugin.cs` | Removed `QueryAverageHeartRate`, the `HeartRateCallback` delegate/`_heartRateTcs`/`OnHeartRateResult`, and the `_spiro_fitness_query_avg_heart_rate` import |
| `NullFitnessPlugin.cs` | Removed the `QueryAverageHeartRate` stub |
| `FitnessBridge.kt` | Removed the `HeartRateRecord` import, `HeartRateCallback`, `HR_READ` permission (and its use in the Sport-mode combined request/guard), `queryAverageHeartRate`, and `hasGrantedHeartRatePermission` |
| `FitnessPlugin.mm` | Removed `queryAverageHeartRateFrom:to:callback:`, the heart-rate read type from `requestSportPermission:`, and the `_spiro_fitness_query_avg_heart_rate` C export |
| `AndroidManifest.xml` | Removed `android.permission.health.READ_HEART_RATE` |

---

## Testing Without a Wearable

Most test devices have no fitness app/wearable writing `ActiveCaloriesBurnedRecord`
into Health Connect, so a real query always returns `0` — which is no longer fatal to the live
display (it just means reconciliation keeps trusting the local step-based estimate every minute
instead of correcting it), but it does mean the *upward-correction* and *banked-overage* paths of
reconciliation are otherwise impossible to exercise on such a device. The **cheat panel**
(`CheatManagerApp`) has a "Fitness" category with a "Write Test Calories to Health Connect" button
(`Assets/Unity/Script/Cheat/CheatManagerApp.cs`) that inserts a fake
manual-entry calorie record via `FitnessManager.WriteTestCalories(kcal)` →
`FitnessBridge.writeTestCalories` (Kotlin). The record is tagged
`Metadata.manualEntry()` so it's identifiable as test data in Health Connect's
own UI.

The write window is chosen to match whatever window the read side will
actually query, rather than guessing a fixed lookback:
- **If a Sport-mode session is running** (the normal case — enter Sport mode,
  *then* press the cheat), each write is a **short fixed 5-second interval**
  starting at `max(_lastTestCaloriesWriteEndMs, _reconcileWindowStartUtc)`:
  - On the first press: starts at `_reconcileWindowStartUtc`, ends at `+5s`.
  - On subsequent presses in the same window: chains from the previous end,
    so records don't overlap (Health Connect deduplicates same-origin
    `ActiveCaloriesBurnedRecord` entries that overlap).
  - If `_lastTestCaloriesWriteEndMs` falls before the current
    `_reconcileWindowStartUtc` (i.e. the reconcile window advanced since the
    last write), the write re-anchors to the new window start rather than
    writing into a window the reconcile tick already closed.
  - The 5-second duration means the record is always fully contained within
    the current reconcile window (`[_reconcileWindowStartUtc, now]`), so Health
    Connect never prorates it — a record that extends *past* the query window's
    end is prorated proportionally, which caused the "I wrote 55 kcal but
    read back ~30" symptom when the old code used `endMs = now`.
  `FitnessManager` tracks `_lastTestCaloriesWriteEndMs`, reset to `null` on
  every `StartTracking()`.
- **If no session is running**, it falls back to `[now-10s, now-5s]` for
  ad-hoc testing.

Press the cheat with a value well above what the local step-based estimate would
produce for that period to exercise the *upward-correction* branch
(`actual > estimate`), or a small value to exercise the *banked-overage* branch
(`actual < estimate`).

This is gated by `AppConfig.AllowTestCaloriesWritePermission` (`Assets/Unity/Script/Shared/AppConfig.cs`) — a single flag flipped to `false` before building internal/TestFlight/store releases. When off:
- `CheatManagerApp.WriteTestCaloriesAsync` and `FitnessManager.WriteTestCalories` both early-return without calling into the native plugin at all.
- iOS never requests write/share HealthKit authorization (see above) and Info.plist omits `NSHealthUpdateUsageDescription`.
- The built Android manifest omits `WRITE_ACTIVE_CALORIES_BURNED` entirely (see above).

This is independent of `CheatManagerApp.CheatsEnabled`/`ForceDisable`, which only gates the cheat panel's FAB-reveal gesture, not this specific permission surface.

The cheat panel's write path also works on iOS via `IosFitnessPlugin.WriteTestCalories` →
`FitnessPlugin.mm`'s `writeTestCaloriesFrom:to:kcal:callback:`, which inserts an
`HKQuantitySample` for `HKQuantityTypeIdentifierActiveEnergyBurned` tagged
`HKMetadataKeyWasUserEntered` (the closest HealthKit equivalent to Health Connect's
`Metadata.manualEntry()`). See Known Limitations above re: HealthKit's overlap/dedup
behavior for repeated writes not being independently re-verified.

## Known Limitations

- **The live display is a step-count-driven estimate, not a measurement.** It assumes a single
  standard body-metric profile (`FitnessEstimateConfig.Default*`: height 1.6m, weight 60kg, age
  30) since the app doesn't collect real user height/weight/age/gender yet — the selected sport
  (`activity`) IS real, sourced from `MeditationManager.sportMode`/`SportPopup`, not a default.
  Until real per-user profile data exists and is threaded into `EstimateKcal(...)`'s optional
  parameters, the number is only as accurate as that one assumed body-metric profile is for the
  actual user; the per-sport MET table itself (see "The Estimate Formula") is a best-effort
  banding of published Compendium-of-Physical-Activities ranges, not a clinical measurement.
- **Upward corrections can lag up to ~60s behind real Health Connect data in the foreground**,
  since reconciliation is a periodic check (`ReconciliationIntervalSeconds`), not a push. A user
  with a connected wearable writing real, much-higher kcal values will see the displayed number
  jump upward once per reconciliation tick rather than smoothly.
- **No live updates while backgrounded — the whole background window is settled in one shot on
  return.** Unlike the foreground's 5s estimate / 60s reconcile cadence, `ApplyBackgroundCatchUp`
  only runs once, when the app comes back to the foreground (see "Background Execution" above).
  This means the displayed number doesn't move at all while the screen is off, then jumps once by
  the whole background period's worth of kcal on return — a deliberate simplification (no native
  background service to keep alive under Doze/suspension) in exchange for not updating live while
  backgrounded.
- **The background catch-up's step source is whatever `StepSessionManager`'s own background
  reconciliation resolves to** (Health Connect steps, falling back to the local sensor — see
  `step_counter.md`), not a fitness-specific query. If that resolves to `0` — e.g. `STEP_READ` was
  denied and no local sensor data exists either — the step-based half of `Mathf.Max(stepEstimate,
  fakeEstimate)` is `0` for the whole background window. For the 2 sports without
  `AllowKcalFallback` (Running, Soccer) this produces `0` kcal for the window (steps-first rule,
  unchanged). For the 14 fallback-eligible sports (see "Fake-kcal fallback for sensor-blind
  sports"), a granted-permission session still accrues the `MetMid`-based fallback baseline for the
  window instead of staying at `0`.
- **The displayed total never decreases, even when Health Connect's real data is genuinely lower
  than the local estimate for a window.** The difference is banked (`_overEstimateCarryBank`) and
  silently deducted from future estimate increments instead — by design, per the requirement that
  the on-screen number must only ever go up — but this means a single large over-estimate (e.g. a
  burst of unusually fast steps) can suppress the visible number's growth for a while afterward
  until the bank is paid down.
- **Most users will still see Health Connect contribute nothing**, since `ActiveCaloriesBurnedRecord`
  is only populated by other apps/wearables. This is no longer a display-blocking problem (the
  local estimate covers it), but it does mean the upward-correction and banked-overage paths are
  rarely exercised outside of the dev cheat.
- **"Permission denied" and "granted but zero data" currently collapse into the same hidden-row UI state.** `FitnessManager.PermissionState` (`Unknown`/`Granted`/`Denied`/`HealthConnectUnavailable`) is tracked internally and available for a future, more specific UI message (e.g. "Connect a fitness tracker to see calories burned" only when `Granted` but kcal is `0`), but isn't surfaced differently today.
- **Foreground-return "granted" handling is optimistic, not verified (Android and iOS alike).** See "Re-prompting after the in-app dialog stops appearing" and "Permission Settings Return" below — `MeditateController` doesn't re-query the OS after the user visits Settings/Health Connect, it just starts tracking and lets `0` speak for itself if permission wasn't actually granted.
- **Permission-result handoff uses a static holder** (`HealthConnectPermissionActivity.pendingCallback`) bridging the `Intent`-launch boundary, since `AndroidJavaProxy` callbacks aren't `Parcelable`. This assumes one permission request in flight at a time, which holds given `FitnessManager` is a singleton. If the hosting process is killed between `startActivity` and the new Activity's `onCreate`, the statics are gone — the Activity now detects that and finishes instead of crashing (see "Fixed: empty-permission-set crash after process death" below), but the awaiting C# `Task` from *before* the kill is gone with the process anyway, so there is still no timeout and nothing to resume.
- **iOS's permission-denied / granted-but-zero-data collapse is unavoidable by platform design**, not just an unimplemented UI nicety like Android's version of the same gap — see "Why iOS's permission result is optimistic, not verified" above. There is no iOS code path that can ever observe a real denial for the read permission.
- **HealthKit's overlap/dedup behavior for `WriteTestCalories` was not independently re-verified against Health Connect's confirmed same-origin dedup.** `FitnessManager.WriteTestCalories`'s existing non-overlapping-chunk strategy (chaining each write's start to the previous write's end) is safe regardless of whether HealthKit sums or dedups overlapping same-source `HKQuantitySample`s for `HKStatisticsOptionCumulativeSum` — but if iOS test-calorie totals ever look unexpectedly higher or lower than expected during manual testing, check this first by writing two deliberately *overlapping* test samples and comparing the queried total against the Health app's own breakdown.
- **The fake-kcal fallback (see above) always uses the sport's mid MET tier**, since a zero-step
  tick has no cadence signal to pick a tier from and no strong justification to guess one. This
  means a genuinely vigorous zero-step session (e.g. hard effort on a stationary bike) may still be
  under- or over-estimated by the fallback relative to actual effort — a fixed, sport-level
  baseline, not a bug — and the fallback total is still subject to real Health Connect/HealthKit
  reconciliation catching it up (or banking the overage down) if a wearable eventually reports
  different actual kcal for that window.

### Fixed: empty-permission-set crash after process death

Crashlytics signature:

```
HealthConnectPermissionActivity.onCreate
java.lang.IllegalArgumentException: At least one permission is required!
```

`HealthConnectPermissionActivity` is parameterized entirely by process-global statics
(`pendingPermissions` / `pendingCallback`) — nothing is carried in the `Intent`, because
`AndroidJavaProxy` callbacks aren't `Parcelable`. Those statics die with the process, but the
Activity record does **not**: it stays in the app's task. So if the user backgrounds the app while
the Health Connect grant dialog is up, Android kills the process, and the user relaunches, Android
recreates `HealthConnectPermissionActivity` from the saved task — with `pendingPermissions` back to
its `emptySet()` default. `onCreate` then called `requestPermissions.launch(emptySet())`, and
`HealthPermissionsRequestContract.createIntent` rejects an empty set with
`require(...) { "At least one permission is required!" }`, throwing synchronously inside `onCreate`.

Same family as the AppLovin `MaxDebugger*` and `ProxyBillingActivity` crashes documented in
`AndroidManifest.xml` — a third-party/own Activity restored from a task without the state it needs.
Fixed in the Activity rather than the manifest, because neither manifest lever fits here:
`android:noHistory` would finish us the moment Health Connect's dialog covers us (killing every real
grant flow), and `android:finishOnTaskLaunch` would cancel a legitimate in-flight grant if the user
returns via the launcher.

`onCreate` now:

1. Snapshots `pendingPermissions` into a per-instance `requestedPermissions` field, so a later
   request overwriting the statics can't change what this instance reports.
2. Returns early when `savedInstanceState != null`. If the snapshot is non-empty the process is
   still alive (a plain config change), and `ActivityResultRegistry` replays the in-flight launch —
   re-launching would pop a second dialog. If the snapshot is empty, the process died: finish
   quietly, there's no request left to make and no callback left to answer.
3. Never calls `launch()` with an empty set on the normal start path either, and wraps `launch()` in
   `try/catch` (e.g. no Activity can handle the Health Connect permission intent).

Two supporting changes keep the Unity side consistent: `onDestroy` reports a denial when
`isFinishing` (Back press, task cleared) so an awaiting C# `Task` in a *live* process can't hang, and
`deliverResult` is idempotent via a `resultDelivered` flag plus a `@Synchronized`
`consumePendingCallback()`, so the result path and the `onDestroy` bail-out can never both fire.
Callback invocation is `try/catch`-wrapped so a dead `AndroidJavaProxy` can't crash the Activity.

### Fixed: stray Choose-Mode popup re-show on user-ended Sport sessions

`OnMeditationEndedByUser()` being `async void` (to `await StopTrackingAndGetCalories()`) used to expose a latent bug: the method never set `isCompleted = true`, so `AudioController.Instance.Stop()` near the end of the method fired `AudioPlayStateChanged(false)`, and `OnAudioPlayStateChanged` re-opened the Choose-Mode popup (treating it like a pause) — *after* the reward popup was already shown.

In non-Sport modes this went unnoticed because the whole method ran synchronously: `PopupChooseMode.OnEndButtonClicked()` emits `MeditationEndByUser` then immediately calls `HideChooseMode()`, which happened to hide the stray re-show before it was ever visible. The `await` in the Sport-mode path breaks that synchronous ordering — `HideChooseMode()` already ran by the time the awaited call resolves and the reward popup is shown, leaving the Choose-Mode popup visibly re-opened with nothing left to hide it.

Fix: `OnMeditationEndedByUser()` now sets `isCompleted = true` (and stops the countdown) up front, the same guard already used by `OnTimeEnded()`/`OnBackgroundTimerExpired()`, so `OnAudioPlayStateChanged` never re-shows the popup regardless of timing.
