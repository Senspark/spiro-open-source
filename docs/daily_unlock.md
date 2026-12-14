# Daily Data & Unlocks

Documents the daily system managed by `DailyManager` (`daily.sav`): the per-day counters
(`StarCore` / `Step` / `Kcal` and their checkpoint claims, reset at 00:00 UTC) and the all-time
first-time-unlock progress for daily features. This page currently focuses on the **feature-gate
unlocks**; extend it as more daily data is added.

## First-time feature gates (Star Core, Feeding, Kcal & Walking)

Four daily features are gated behind one-time "first-time user experience" (FTUE) unlocks tracked by
`DailyManager`. Each entry point checks its unlock before opening; until the requirement is met,
tapping it shows a DropPopup toast (`EventManager.Instance.Emit(EventKey.ShowPopupFull, "<key>")`).

All unlock values are **all-time** — they do **not** reset at day rollover (unlike
`StarCore` / `Step` / `Kcal`), are persisted in `daily.sav`, loaded **unconditionally** in
`DailyManager.Load()` (before the date-match check, so they survive midnight resets and
`SimulateNewDay`), and are only cleared on sign-out (`DailyManager.ClearData`). **Once a value
reaches its threshold it is frozen and can never decrease**, so the feature never re-locks.

## Star Core unlock

- **Threshold:** `DailyManager.StarCoreUnlockThresholdMinutes` = **50** minutes (float, fractional).
- **Accumulator:** `DailyManager.StarCoreUnlock` (float minutes), persisted in
  `DailySaveData.starCoreUnlock`.
  - `AddStarCoreUnlock(float minutes)` — adds a session's minutes (no-op for `<= 0`), then `Save()`.
    It only ever adds, so it's monotonic; the `StarCoreUnlock` property setter additionally clamps to
    `>= threshold` once unlocked so it can't drop back below.
  - `IsStarCoreUnlocked` — `true` once `_starCoreUnlock >= StarCoreUnlockThresholdMinutes`.
- **How it accumulates:** `RewardPopupController.SetMeditationTimes(...)` runs at session end and
  already adds the session's `playtimeDelta` (minutes) into `totalPlaytime` / `dailyPlaytime`; the
  same delta is fed into the accumulator via `DailyManager.Instance?.AddStarCoreUnlock(playtimeDelta)`.
  So Star Core progress advances in step with total playtime.
- **Gate:** `ButtonHandler`, case `NavigateToStarCoreScene` — checks `IsStarCoreUnlocked` before
  showing the daily Star Core tutorial popup or navigating to `StarCoreScene`; otherwise emits the
  toast key `star_core_ftue_condition` (EN: "Accumulate 50 minutes of playtime across Zen Fish modes
  to unlock").

## Feeding unlock

- **Threshold:** `DailyManager.FeedingUnlockThresholdCount` = **10** fish (int).
- **Progress:** `DailyManager.FeedingUnlock` (int), persisted in `DailySaveData.feedingUnlock`. It's
  the **most fish equipped in any single Fish Tank** — i.e. the largest group of fish sharing the
  same `fishTankId` (fish with `fishTankId == -1` are not in a tank and are ignored).
  - `FishManager.GetMaxFishInSingleTank()` computes that max from the current fish list.
  - `RefreshFeedingUnlock()` recomputes it from FishManager. While below the threshold the value
    tracks the current max (can rise and fall as fish are equipped/removed); once it reaches the
    threshold it's frozen and returns early, so later removals can't re-lock the feature.
  - `IsFeedingUnlocked` — `true` once `_feedingUnlock >= FeedingUnlockThresholdCount`.
  - **Refreshed on fish change:** `FishManager.AddFishTank` / `RemoveFishTank` call
    `RefreshFeedingUnlock()` on their committing call (`save == true`). Batched calls (`save == false`)
    skip it — their single trailing `Save()` covers persistence and the Feeding gate recomputes on
    demand — to avoid redundant work per loop iteration.
- **Gate:** `ButtonHandler`, case `NavigateToFeedingScene` — calls `RefreshFeedingUnlock()` then
  checks `IsFeedingUnlocked` before navigating to `FeedingScene`; otherwise emits the toast key
  `feeding_ftue_condition` (EN: "Equip 10 fish in a Fish Tank to unlock this feature").

## Kcal unlock (two requirements)

Unlike the others, the Kcal feature needs **both** of these met (`IsKcalUnlocked` ANDs them):

- **Kcal:** `DailyManager.KcalUnlock` (int) ≥ `KcalUnlockThresholdCount` (**100**) — kcal burned in
  **Sport** mode. Persisted in `DailySaveData.kcalUnlock`.
- **Time:** `DailyManager.KcalTimeUnlock` (float minutes) ≥ `KcalTimeUnlockThresholdMinutes` (**30**)
  — playtime in **Sport** mode. Persisted in `DailySaveData.kcalTimeUnlock`.

Both accumulate via `AddKcalUnlock(int)` / `AddKcalTimeUnlock(float)`, which are monotonic and freeze
once their threshold is reached (they can't decrease). They're fed from
`RewardPopupController.ShowRewardPopup()` at session end:

- `AddKcalUnlock(RoundToInt(_calorieCount))` alongside the daily-kcal update (only Sport produces
  calories).
- `AddKcalTimeUnlock(meditationTime / 60f)` when `GameModeManager.UserIntent` is `Sport`.

- **Gate:** `ButtonHandler`, case `NavigateToKcalScene` — first the existing premium/benefit check
  (`SubscriptionService.HasBenefit()` → Subscription popup), **then** `IsKcalUnlocked`; if not both
  met it emits the toast key `kcal_ftue_condition` (EN: "Accumulate 30 minutes across Sport mode.\n
  Accumulate 100 kcal across Sport mode.").

## Walking unlock (two requirements)

Like Kcal, the Walking feature needs **both** requirements met (`IsWalkingUnlocked` ANDs them), but
progress accumulates across **Walk _and_ Sport** modes (not Sport only):

- **Steps:** `DailyManager.WalkingUnlock` (int) ≥ `WalkingUnlockThresholdCount` (**1000**) — steps
  taken across Walk and Sport modes. Persisted in `DailySaveData.walkingUnlock`.
- **Time:** `DailyManager.WalkingTimeUnlock` (float minutes) ≥ `WalkingTimeUnlockThresholdMinutes`
  (**30**) — playtime across Walk and Sport modes. Persisted in `DailySaveData.walkingTimeUnlock`.

Both accumulate via `AddWalkingUnlock(int)` / `AddWalkingTimeUnlock(float)`, which are monotonic and
freeze once their threshold is reached (they can't decrease). They're fed from
`RewardPopupController.ShowRewardPopup()` at session end:

- `AddWalkingUnlock(_stepCount)` alongside the daily-step update, whenever `_stepCount > 0` (steps are
  reported regardless of mode).
- `AddWalkingTimeUnlock(meditationTime / 60f)` when `GameModeManager.UserIntent` is `Move` (**Walk**
  mode) **or** `Sport`.

- **Gate:** `ButtonHandler`, case `NavigateToWalkingScene` — first the existing premium/benefit check
  (`SubscriptionService.HasBenefit()` → Subscription popup), **then** `IsWalkingUnlocked` (before the
  Walking tutorial popup / `WalkingScene` navigation); if not both met it emits the toast key
  `walking_ftue_condition` (EN: "Accumulate 30 minutes across Walk and Sport modes.\nAccumulate 1,000
  steps across Walk and Sport modes.").

## Daily checkpoint reward claim (per-checkpoint)

Each daily feature scene (`WalkingSceneManager` / `StarCoreSceneManager` / `KcalSceneManager`) shows a
progress slider plus a row of `DailyItemCell`s, one per checkpoint threshold (5 each, from
`DailyManager.StepThresholds` / `StarCoreThresholds` / `KcalThresholds`). There is **no scene-level
"claim all" button** — claiming is per checkpoint, driven by each cell's own `claimBtn`.

**Cell (`DailyItemCell`)** owns the tap:
- `SetCheckpoint(threshold, label)` sets the number; `SetComplete(curValue, isClaimed)` records
  `_reached = curValue >= threshold` and `_isClaimed`, and drives the icons (`claimedIcon` when
  claimed, `chestIcon` when not, `lockedIcon` overlaid when not claimed **and** not reached).
- `SetClaimHandler(index, Action<int>)` wires the cell to its scene manager (the manager passes its
  own `OnClaim*Checkpoint` method group, so there's no per-cell closure allocation).
- On `claimBtn` click (`OnClaimClicked`): if the cell is **already claimed or not yet reached it
  returns** (a no-op tap); otherwise it **vibrates** (`VibrationHelper.Vibrate()`) and invokes the
  handler with its index.
- `MarkClaimed()` flips just this one cell to the claimed visual (show `claimedIcon`, hide
  `chestIcon`/`lockedIcon`) — the underlying counter is unchanged by a claim, so the reached/slider
  state never moves.

**Scene manager** (`OnClaim{Step,StarCore,Kcal}Checkpoint(int index)`):
1. Defensively re-checks eligibility (index in range, `!cp.isClaimed`, `current >= cp.threshold`).
2. Checks there's at least one empty Fish-Tank slot (`FishTankManager.MAX_SLOT - GetTotalSlotCount()`);
   if none, shows the `not_enough_slot_please_fusion_first` notification and returns.
3. Claims exactly that checkpoint via `DailyManager.Claim{Step,StarCore,Kcal}Checkpoint(index)` (sets
   the one `isClaimed` bit + `Save()` → debounced server push).
4. Creates the single reward item (`ShopManager.CreateItems(DailyManager.Get*RewardType(index), 1)` —
   the last threshold gives a `BoxFishTank`, the rest a `BoxFishLandscape`) and shows it in
   `PopupBuySummary`.
5. Calls `dailyItems[index].MarkClaimed()` — **only that cell** is updated, not a full `Init()`.

`DailyManager.GetEligible*RewardCount()` is still used elsewhere (Home red dots, reward
notifications); only the old `ClaimEligible*Rewards` "claim all" path is no longer wired from the
scene managers.

**Live refresh on daily reset.** Each scene manager builds its UI once in `OnEnable` → `Init()`. If
the screen is left open across the daily rollover (the `ClockCountdown` label reaching 0 at UTC
midnight), the counters/checkpoints are wiped by `DailyManager.ResetData()` but the already-built UI
would keep showing the previous day's progress. To avoid that, `DailyManager` fires an
`OnDailyReset` event at the end of `ResetData()` (so it covers both the real midnight reset from
`ScheduleMidnightResetAsync` and `SimulateNewDay`), and each of the three scene managers subscribes
`Init` to it in `OnEnable` (unsubscribes in `OnDisable`) — rebuilding the slider, progress text and
all cells the instant the day rolls over.

To test this without waiting for real UTC midnight, use the **"Simulate Reset in 5s"** cheat
(`CheatManagerApp`, **Daily** group, order 9, id `daily_simulate_reset_5s`): it calls
`DailyManager.SimulateResetAfter(5f)`, which waits 5 seconds and then runs `SimulateNewDay()`. Open a
daily screen (Kcal / Star Core / Walking), tap the cheat, and watch the slider / progress text /
cells rebuild when the reset fires. (The `ClockCountdown` label still shows the real remaining time —
only the reset is simulated, not the clock.) The existing **"Simulate New Day"** cheat (order 8) does
the same reset immediately with no delay.

## Cheat: "Set All FTUE Ready"

An action cheat (`CheatManagerApp`, **Daily** group, order 12, id `set_all_ftue_ready`) forces every
first-time feature unlock to its threshold in one tap via `DailyManager.MarkAllFtueUnlocked()`, which
sets `_starCoreUnlock` / `_feedingUnlock` / `_kcalUnlock` / `_kcalTimeUnlock` / `_walkingUnlock` /
`_walkingTimeUnlock` to their thresholds and persists once. Since each accumulator is frozen at/above
its threshold elsewhere, the features stay permanently unlocked afterwards.

## Cheat: "Show FTUE progress"

A toggle cheat (`CheatManagerApp`, **Daily** group, order 11, id `show_ftue_progress`, default off)
overlays the per-mode FTUE progress counters on the Home HUD for debugging. Its state persists in
`CheatSaveData.cheatShowFtueProgress`.

`HomeSceneManager.RefreshScene()` calls `RefreshFtueProgress()`, which reads the flag and, when on,
reveals and fills four `TextMeshProUGUI` labels (`progressStarCore`, `progressKcal`,
`progressFeeding`, `progressWalking` — serialized on the HomeScene prefab):

- `progressStarCore` → `"{StarCoreUnlock:0}/{StarCoreUnlockThresholdMinutes:0}"` (real data, e.g. `12/50`).
- `progressFeeding` → `"{FeedingUnlock}/{FeedingUnlockThresholdCount}"` (real data, e.g. `7/10`).
- `progressKcal` (two requirements) → `"{KcalUnlock}/{KcalUnlockThresholdCount}\n{KcalTimeUnlock:0}/{KcalTimeUnlockThresholdMinutes:0}"`
  — kcal on the first line, minutes on the second (e.g. `40/100` / `12/30`).
- `progressWalking` (two requirements) → `"{WalkingUnlock}/{WalkingUnlockThresholdCount}\n{WalkingTimeUnlock:0}/{WalkingTimeUnlockThresholdMinutes:0}"`
  — steps on the first line, minutes on the second (e.g. `600/1000` / `12/30`).

When the flag is off, all four labels are hidden (`SetActive(false)`).

## Server sync (follows the account)

`DailyManager` mirrors its state to the server so daily progress follows the logged-in account, the
same way `BalancesManager` / `ShopAdsManager` / `StreakManager` do. Two API `type`s carry it:
**`push_user_daily`** (write) and **`user_daily`** (read). The wire contract lives in
`Assets/_Project/Plan/daily_sync_server.md`; the client DTO is `Spiro.Shared.ServerDailyData`
(`ServerBackup.cs`, JSON field names are authoritative).

**What syncs (full daily state):** `date`, the per-day counters `starCore` / `step` / `kcal`, the
three claimed bitmasks `starCoreClaimedMask` / `stepClaimedMask` / `kcalClaimedMask`, and the
all-time accumulators `feedingUnlock` / `kcalUnlock` / `kcalTimeUnlock` / `walkingUnlock` /
`walkingTimeUnlock`, plus a `lastUpdate` unix-ms stamp. The claimed masks + `date` are included so a
restore can't let a player re-claim a checkpoint they already claimed today.
**Not synced:** the Star Core *unlock* progress — it's derived from `PlaytimeSaveData.totalPlaytime`
(`DailyManager.StarCoreUnlock`), not stored in `daily.sav`, and playtime syncs on its own path.

**Push (`DailyManager.PushToServerAsync`)** sends the *full* current snapshot (not a delta), so a
failed push is safely resent as-is. It's fired **debounced (2 s)** from `Save()` — a burst of claims
/ counter updates collapses into one push. A failed push sets `DailySaveData.hasPendingPush` (survives
an app kill); `PendingSyncCoordinator` retries it once any push proves the network/auth path healthy.
`Save(push: false)` is used where a write must **not** hit the server: `ClearData()` (sign-out — would
clobber the outgoing account; it also cancels the debounce and clears the pending flag) and
`ApplyServerData()` (the state just came *from* the server).

**Pull (`ServerBackup.LoadDailyAsync` → `DailyManager.ApplyServerData`)** runs during the login
restore. The five `*Unlock` accumulators always apply; the per-day fields + masks apply **only if the
server snapshot's `date` equals the current UTC day**, otherwise they reset to a fresh day — the same
same-UTC-day rule `ShopAdsManager.ApplyServerData` uses. The server therefore needs **no** midnight
reset job: a stale `date` is simply discarded client-side.

## Daily-feature tutorial states (separate sync path)

Once a daily feature is unlocked (above), tapping its entry point shows a one-time **tutorial popup**
(`DailyTutorialPopup` → the info popup). Whether that popup has already been shown is tracked by three
enum states on `UserService` — **not** in `daily.sav` and **not** part of the `user_daily` sync:

- `WalkingTutorialState`, `StarCoreTutorialState`, `KcalTutorialState`
  (`NotShow` → `ReadyToShow` → `Done`), persisted in `TutorialSaveData` (`tutorial.sav`).

These ride the **tutorial** sync path (`push_tutorial` / `user_tutorial`), not the daily one. Each
`UserService` setter writes `tutorial.sav` and fires `PushTutorialToServer()`
(`ServerApiCall.PushTutorialAsync`), which sends all five tutorial states —
`tutorialMainState`, `fusionTutorialMainState`, `walkingTutorialState`, `starCoreTutorialState`,
`kcalTutorialState` — in one push. The pull returns them via `ServerBackup.LoadTutorialAsync` →
`UserService.ApplyServerTutorialData`, which also preserves the pulled walking/star-core/kcal states
across the account-link paths in `ChooseLoginPopup` (Google/Apple, new-account and force-login).

**Server requirement (kcal):** the client already pushes `kcalTutorialState`, but the server must also
**persist it from `push_tutorial`** and **return it in the `user_tutorial` pull** (camelCase key
`kcalTutorialState`, default `0`/`NotShow` for existing users), alongside the walking/star-core fields
it already stores. Without this, a completed Kcal tutorial is lost on any server restore and re-shows.
Walking/star-core already work this way; this closes the same gap for kcal. The client half
(`ServerTutorialData.KcalTutorialState`, `LoadTutorialAsync`, the four `ChooseLoginPopup` preserve
paths) is implemented.

## Key files

- `Assets/_Project/Scripts/Script/DailyManager.cs` — both accumulators, thresholds, load/save/clear,
  `RefreshFeedingUnlock`, freeze-at-threshold logic, per-checkpoint claim (`Claim*Checkpoint` +
  `Get*RewardType`), and server sync (`PushToServerAsync` / `ApplyServerData`, debounced push,
  `hasPendingPush` retry).
- `Assets/_Project/Scripts/Script/DailyItemCell.cs` — one checkpoint cell: icon states + its own
  `claimBtn` (guards already-claimed/not-reached, vibrates, calls back to the scene manager).
- `Assets/_Project/Scripts/Script/{Walking,StarCore,Kcal}SceneManager.cs` — per-checkpoint claim
  handlers (`OnClaim*Checkpoint`), slider/progress, cell wiring (no scene-level "claim all" button).
- `Assets/_Project/Scripts/Shared/ServerBackup.cs` — `ServerDailyData` DTO + `LoadDailyAsync` pull.
- `Assets/_Project/Plan/daily_sync_server.md` — server endpoint spec (`push_user_daily` /
  `user_daily`) for the server team.
- `Assets/_Project/Scripts/Inventory/FishManager.cs` — `GetMaxFishInSingleTank()`.
- `Assets/_Project/Scripts/Shared/SaveData/DailySaveData.cs` — `starCoreUnlock` / `feedingUnlock` /
  `kcalUnlock` / `kcalTimeUnlock` / `walkingUnlock` / `walkingTimeUnlock` fields.
- `Assets/_Project/Scripts/UI/RewardPopupController.cs` — feeds session minutes into the Star Core
  accumulator, kcal/time into the Kcal accumulators, and steps/time into the Walking accumulators.
- `Assets/_Project/Scripts/Shared/ButtonHandler.cs` — `NavigateToStarCoreScene` /
  `NavigateToFeedingScene` / `NavigateToKcalScene` / `NavigateToWalkingScene` gates.
- `Assets/_Project/Scripts/Home/HomeSceneManager.cs` — `RefreshFtueProgress()` cheat overlay.
- `Assets/_Project/Scripts/Cheat/CheatManagerApp.cs` — "Show FTUE progress" toggle cheat and "Set All
  FTUE Ready" action cheat.
- `Assets/_Project/Scripts/Shared/SaveData/CheatSaveData.cs` — `cheatShowFtueProgress` persisted flag.
- `Assets/_Project/Resources/Localization/*.json` + `Test/localization.csv` — `star_core_ftue_condition`,
  `feeding_ftue_condition`, `kcal_ftue_condition`, `walking_ftue_condition`.