# Streak System

`StreakManager` (`Meditation/StreakManager.cs`) tracks per-activity daily streaks and any
streak-related consumables, persisting to the `streak.sav` save category and syncing with the
server via `push_streak` / `user_streak`.

Today it covers:

- **Activity streaks** — `meditation` and `walk` daily counts (`streakCount`, `lastActivityDate`,
  `claimed`), one entry per activity. Incremented once per UTC day via `IncreaseStreak(activity)`,
  claimed via `ClaimReward(activity)`.
- **Streak freeze** — a purchasable consumable counter (`freezeCount`), automatically spent to
  bridge missed days and keep a streak alive (see [Counting, breaking & freeze restore](#counting-breaking--freeze-restore)).
- **Day history** — the status of the latest 7 days as an `int[7]` (`daysStatus`), one
  `StreakDayStatus` per day (see [Day history](#day-history)).
- **Recovery window** — the in-progress streak-recovery state (`recoveryWindowStartDate` +
  `recoveryTimeAccumulated`), synced so a partial recovery survives a re-login / device switch (see
  [Streak Recovery](#streak-recovery)).

More streak types/features are expected over time; keep the sync model consistent — each concept is
its own typed entry in the `push_streak` / `user_streak` payload list, and its own field on
`StreakSaveData`.

## Streak Freeze

A **streak freeze** is a consumable item the user buys in the shop with diamonds (token currency).
It is not an inventory item (no fish-tank/fish/landscape slot) — it is a single global counter,
`freezeCount`, owned by `StreakManager` and intended to protect a streak from resetting after a
missed day.

- **Price:** 100 diamonds (`ShopManager.PriceStreakFreeze`).
- **Storage:** `StreakSaveData.freezeCount` (the `streak.sav` save category), mirrored in memory by
  `StreakManager._freezeCount`.
- **Sync:** pushed/pulled alongside the meditation & walk streak state as a dedicated
  `"freeze"` entry in the `push_streak` / `user_streak` payload.
- **Default / max:** every account (including guests) starts at 0. The cap is
  `StreakManager.MaxFreeze` (2); once the count reaches it the shop hides the item — see
  [Cap & shop hiding](#cap--shop-hiding).

### Shop Side

The shop grid instantiates one streak-freeze cell from its **own dedicated prefab**
(`streakFreezeItem`, not the generic `unitShopItem`) and initializes it through a dedicated path
(not the generic `{1, 10}` `InitializeUnitCells` loop), in `ShopSceneManager`:

```csharp
// InstantiateUnitItemGrid()
_streakFreezeCells = InstantiateUnitCells(streakFreezeItem, 1);

// InitializeUnitItemCells()
InitializeStreakFreezeCells();
```

`InitializeStreakFreezeCells` uses the dedicated `ShopUnitCell.SetData` **streak overload**
(`SetData(itemType, price, remainAds, maxAds, cellIndex, ownedCount, maxCount, buyAction)`), which:

- **does not set the tab icon** — the `streakFreezeItem` prefab bakes its own icon (so it may not even
  wire `iconImage`);
- shows the **owned count** in `quantityText` as the localized `owned` key — `"owned {0}/{1}"`, with
  `{0}` = current freezes (`StreakManager.GetFreezeCount()`) and `{1}` = `StreakManager.MaxFreeze`;
- **disables the buy button** (`buyButton.interactable = ownedCount < maxCount`) once the user is at
  the cap — the cell stays visible (button greyed out) rather than being hidden.

The full unit cells (box packs) still use the 7-arg overload that sets the icon + a plain numeric
quantity. Title, ads/token icon, price and buy action are shared via a private `ApplyCommon` helper.

Pressing Buy routes through the standard unit-item path:
`OnUnitItemPressed` → `ShopManager.HandleBuyItem(ShopItemType.StreakFreeze, 1, 100)` →
`BuyItemCoroutine`.

`BuyItemCoroutine` runs the normal balance check, then:

- **Slot check is skipped** — `GetEmptySlotCount(StreakFreeze)` returns `int.MaxValue`, because a
  freeze has no inventory slot limit.
- `CreateItems(StreakFreeze, quantity)` calls `StreakManager.Instance?.AddFreeze(quantity)` and
  returns synthetic `ShopItemResult` objects (used only to satisfy the "something was created"
  success guard — nothing displays them).
- Tokens are deducted, then — unlike other unit items — **no buy-success popup is shown**. Instead
  it fires `OnNotification("notification", "purchase_successfully", null)`, i.e. just the
  "purchase successfully" toast, the same feedback as a diamond purchase.

Because no `OnBuySuccess` fires, the shop-cell refresh (updating the owned count + buy-button state)
is triggered directly in `ShopSceneManager.OnUnitItemPressed` after the (synchronous) `HandleBuyItem`
returns, not in `HandleBuySuccess`.

The shop cell icon is **baked into the `streakFreezeItem` prefab** (the dedicated overload no longer
looks it up via `IconConfig` at runtime — unlike the generic unit cells, which still resolve their
icon from `IconConfig`). `ShopAssetLoader.LoadItemSprite` still special-cases `StreakFreeze` to
`assets/export/Refactor/Streak/Icon_Freeze` for any other item-icon lookups.

### StreakManager Side

```csharp
public const int MaxFreeze = 2;    // cap; 0 owned by default

public int  GetFreezeCount();      // current owned count
public bool IsFreezeMaxed();       // _freezeCount >= MaxFreeze
public void AddFreeze(int amount); // increment (clamped to MaxFreeze), persist, and push
public void SetFreeze(int value);  // set directly (clamped to [0, MaxFreeze]), persist, and push
```

`AddFreeze` delegates to `SetFreeze(_freezeCount + amount)` and no-ops for `amount <= 0`.
`SetFreeze` clamps to `[0, MaxFreeze]`, and both no-op (no save/push) when the clamped value already
matches the current count. `SaveFreeze()` writes `StreakSaveData.freezeCount`, flushes, and pushes.

`ClearData()` resets `freezeCount` to 0 along with the streak counts (single push at the end).

### Cap & shop cell state

The count is capped at `MaxFreeze` (2) — `SetFreeze`/`AddFreeze` clamp to it, so buying can never
exceed the cap. `ShopSceneManager.RefreshStreakFreezeCell()` re-applies the cell state (via
`InitializeStreakFreezeCells`): the `owned {n}/{max}` count and the buy button, which is **disabled**
once `ownedCount >= maxCount`. The cell **stays visible** at the cap (button greyed out) rather than
being hidden. It runs when the grid is built (`InitializeUnitItemCells`), on every shop open
(`OnEnable`), and immediately after a streak-freeze purchase (`OnUnitItemPressed`, since no buy-success
popup fires for it), so the count and button state update as soon as a freeze is bought. Because the
cell no longer toggles visibility, its content height is constant and it needs **no layout rebuild**.
The diamond rewarded-ad cell still uses the "rebuild only when the row is removed" rule:
`HandleDiamondAdSuccess` rebuilds the shop content only on the final watch that exhausts the quota
(`GetShopAdsData("diamond") == 0`), when `InitializeDiamondPackCells` hides the index-0 cell.

Separately from those toggles, the shop always re-fits its content once on init (`Start`, after all
cells are built) and on every reopen (`OnEnable`) via `RebuildShopContentSettled()` — the nested
ContentSizeFitters otherwise leave the scroll content height stale on first open until some later
cell toggle rebuilds it. The `OnEnable` re-fit is skipped when a scroll-to-diamond is pending (a
`GoToShop` from the BuyDiamondPopup), since that path positions the scroll itself and the rebuild
would snap it back to the top. `RebuildShopContentSettled()` rebuilds immediately and again at
end-of-frame so the height settles even before layout dirty flags flush.

### Cheats

`CheatManagerApp` registers these in the **"Streak"** group:

- **`change_streak` — "Change Streak"** (order 0): takes an amount and calls
  `StreakManager.SetMeditationStreak(v)` (last date → yesterday so it can still be increased today).
  It also **rebuilds `daysStatus` from the value** via `BuildDaysFromStreak` — the most recent `v`
  days Checked, the rest UnChecked, all Checked once `v >= 7`. e.g. 3 → `[1,1,1,0,0,0,0]`,
  7+ → `[1,1,1,1,1,1,1]`.
- **`set_streak_freeze` — "Set Streak Freeze"** (order 1): takes an amount and calls
  `StreakManager.SetFreeze(v)` (clamps to `[0, MaxFreeze]`, persists, pushes), reporting the applied
  value.
- **`skip_streak_days` — "Skip Streak Days"** (order 2): calls `StreakManager.SkipMeditationDays(N)`,
  which backdates the last meditation by N days so the next ≥5-min session hits the freeze-restore
  path. `N=1` → yesterday (no gap); `N=2` → 1 missed day (needs 1 freeze); etc. The toast reports the
  missed-day count and current freeze count. Typical test flow: **Change Streak** → **Set Streak
  Freeze** → **Skip Streak Days** → meditate 5 min and watch the restore.
- **`streak_next_day` — "Simulate Next Day"** (order 3, no input): `SkipMeditationDays(1)` — sets the
  last meditation to yesterday, so the streak is intact but today isn't counted yet; a 5-min session
  then continues it (+1, no gap/freeze). For testing the normal daily-continuation flow.

## Counting, breaking & freeze restore

The meditation streak counts only **Checked** days — Freeze/Recovery occupy a day slot but never add
to the count. The count changes only when a qualifying session (≥5 min) calls
`IncreaseStreak("meditation")` from `RewardPopupController` at session end.

**Broken streak shows 0 from game start.** A streak is *broken* when a full day was missed —
`_meditationLastDate` is neither today nor yesterday (`IsMeditationStreakBroken`). On load the
displayed streak (`MeditationManager.streak`, and `GetStreak().streakCount`) is forced to **0**, but
the real count is kept in `_meditationStreakCount` and `daysStatus` is left untouched, so the next
session can still restore it. `GetMeditationStreakCount()` keeps returning the real value (achievement
records must not drop).

**`IncreaseStreak("meditation")`** resolves the gap since the last active day, and **returns a
`MeditationStreakOutcome`** so the reward flow can pick the right popup:

| Case | Count | `daysStatus` | Freezes | Outcome |
|---|---|---|---|---|
| Already counted today (no-op) / walk | — | — | — | `NoChange` |
| Last active = yesterday (continuation) | `+1` | append `Checked` | — | `Continued` |
| Gap of N missed days, `freezeCount >= N` | `+1` (real count preserved) | append N × `Freeze` then `Checked` | `-N` | `FreezeCovered` |
| Gap freezes can't cover, or first-ever | reset to `1` | `[1,0,0,0,0,0,0]` | — | `Reset` |

`daysStatus` is a rolling buffer (`AppendDays`): once full it drops the oldest day so "today" stays
at the last index. Example — streak 3 `[1,1,1,0,0,0,0]`, miss 1 day, hold 2 freezes → consume 1
(→1 left), streak → 4, `daysStatus` → `[1,1,1,2,1,0,0]`. With 0 freezes the same gap resets to
streak 1, `[1,0,0,0,0,0,0]`.

`IncreaseStreak` persists the freeze + day-history changes locally (no push), then lets
`SetActivityState` fire a single `push_streak` whose payload already reflects the updated in-memory
fields. `walk` keeps the plain "+1 if yesterday else 1" rule with no day-history/freeze handling.

### Session-end popup flow (RewardPopupController owns it)

`MeditateController` no longer touches the streak — it just calls
`RewardPopupController.SetMeditationTimes(...)` then `RewardPopupController.PresentSessionResult()` at
every session-end path (natural completion, background completion, user-ended). All streak logic lives
in `RewardPopupController`:

- `SetMeditationTimes` advances the streak only when `meditationTime >= MIN_TIME_FOR_STREAK` (300s,
  **actual** meditated time — so quitting early never counts), and stores the returned
  `MeditationStreakOutcome`. Sub-threshold sessions store `NoChange` (the streak is ignored).
- `PresentSessionResult` shows the first popup from that outcome:
  - `Continued` / `Reset` → `StreakPopupController.ShowStreakPopup()` (Reset shows the fresh streak of 1);
  - `FreezeCovered` → `StreakFreezeController.ShowFreezePopup()`;
  - `NoChange` (same-day repeat or sub-threshold) → `ShowRewardPopup()` directly.
- The streak/freeze popups chain onward to the reward popup on their own Continue button
  (`StreakPopupController.OnContinueBtnClicked` → reward popup or `StreakRewardController` on a x5
  milestone; `StreakFreezeController` → `StreakPopupController` → reward popup), so the visual order is
  always **Streak/Freeze → Reward**.
- `RewardPopupController.HideAll()` hides the reward + streak + freeze popups; `MeditateController`
  calls it at session init/teardown so nothing lingers into the next session.

**Daily streak bonus is gated on the same increase-streak success.** The once-per-day streak bonus
multiplier on star core & zen point (`dailyBonus = 1 + BASE·(1 + streak^0.7)` in `ReceiveStarCore` /
`ReceiveZenPoint`) now applies only when this session actually advanced the streak — i.e.
`_streakOutcome != NoChange` (`streakIncreased`), the same condition as the increase. Previously it
was gated on `!alreadyClaimedToday`, so a 60–300 s session (rewarded but below the streak threshold)
could grab the bonus and mark the day claimed even though the streak never moved. Streak idempotency
(`lastDate == today` → `NoChange`) still guarantees the bonus fires at most once per day. The
`ClaimReward("meditation", increaseStreak: false)` bookkeeping runs under the same gate.

## Day History

The status of the latest 7 days is stored as `StreakSaveData.daysStatus` (`int[7]`), mirrored in
memory by `StreakManager._daysStatus`. Ordering is oldest → newest. Each entry is a
`StreakDayStatus` value:

| Value | `StreakDayStatus` | Meaning |
|---|---|---|
| 0 | `UnChecked` | no activity that day (default) |
| 1 | `Checked` | streak day completed |
| 2 | `Freeze` | a streak-freeze protected the day |
| 3 | `Recovery` | streak recovered that day |

**First-time seed:** when the history has never been populated (all-UnChecked on load), `Load()`
derives it from the current meditation streak via `BuildDaysFromStreak` — the most recent `streak`
days are `Checked`, the rest `UnChecked` (all 7 `Checked` when streak >= 7). Examples: streak 0 →
`[0,0,0,0,0,0,0]`, streak 3 → `[1,1,1,0,0,0,0]`, streak >= 7 → `[1,1,1,1,1,1,1]`. The seed is saved
locally (no push at boot); a later `user_streak` pull still overwrites it via `ApplyServerData`. A
populated example with freeze/recovery is `[1,1,2,1,0,0,0]`.

```csharp
public const int DaysHistoryLength = 7;

public int[] GetDaysStatus();                              // copy, oldest → newest
public void  SetDaysStatus(int[] status);                  // replace whole array, persist + push
public void  SetDayStatus(int index, StreakDayStatus s);   // set one day, persist + push
```

Both setters coerce/validate length via `NormalizeDays` (always exactly 7 entries; missing entries
default to 0) and no-op when nothing changes. `SaveDays()` writes `StreakSaveData.daysStatus`,
flushes, and pushes.

### Streak popup rendering

`StreakPopupController.ShowStreakPopup` reads `GetDaysStatus()` to render the 7 day cells (mapping
each `StreakDayStatus` onto `StreakDayCell`'s checked / freeze / recovery visuals). Because
Freeze/Recovery occupy a day slot **without** advancing the streak count, the array — not `streak` —
drives which cells are filled:

- **streak ≤ 7 (sliding window):** "today" is anchored at the last filled (non-UnChecked) cell
  (`LastFilledIndex`), which can be further right than `streak - 1`; day labels are walked backward
  from there and each cell's status is `dayStatus[i]`. e.g. Fri, streak 3: `[1,1,1,0,0,0,0]` →
  Wed✓ Thu✓ Fri✓ …; `[1,1,2,2,1,0,0]` → Mon✓ Tue✓ Wed(freeze) Thu(freeze) Fri✓ … (both streak 3,
  but the second spans 5 days).
- **streak > 7 (fixed Mon→Sun week):** columns are Monday (col 0) .. Sunday (col 6); today's
  `DayOfWeek` is mapped onto that Monday-first index via `todayCol = (todayIndex + 6) % 7`
  (Sun→6, Mon→0 … Sat→5). This week's days up to and including today take the most recent array
  entries (last entry = today, one step back per earlier column); days after today are UnChecked.
  e.g. Wed, streak 8, `[…,C,C,C]` → Mon✓ Tue✓ Wed✓ Thu…Sun UnChecked; a perfect Sunday (streak 10,
  `[C,C,C,C,C,C,C]`) fills all seven Mon✓…Sun✓.

> Note: `daysStatus` is not yet populated from real daily activity — until that's wired, `Load()`'s
> first-time seed (all recent days `Checked` up to the streak) keeps the popup identical to the old
> streak-count-only rendering. See [Roadmap](#roadmap--not-yet-wired).

### Weekly perfect-week award (`MasterOfConsistency`)

A **perfect week** is now **7 consecutive `Checked` days** — no longer a fixed Mon→Sun calendar week.
It is evaluated **at check-time** inside `StreakManager.IncreaseStreak` (via `EvaluateWeeklyConsistency`),
so it fires the moment the 7th consecutive day is completed rather than on a Sunday popup open.
`StreakPopupController` no longer grants it.

**`firstDayChecked` anchor.** `StreakManager` owns a `string _firstDayChecked` (`"yyyy-MM-dd"`, `""` =
no active run) marking the **first day of the current unbroken `Checked` run**. On each meditation
`IncreaseStreak` (after today is appended to the history as `Checked`):

- **Start of a new run** — today is the first `Checked` day after a gap: the previous history day is
  not `Checked` (a `Freeze`/`Recovery`/reset preceded it), *or* the anchor was cleared by the previous
  week's award. → `_firstDayChecked = today`.
- **Continuing a run** — when the run spans a full window of consecutive `Checked` days
  (`DaysPassed(_firstDayChecked, today) == DaysHistoryLength - 1` **and** every `daysStatus[i] ==
  Checked`), grant the reward once and **clear the anchor** so the next `Checked` day begins a fresh,
  **non-overlapping** week (a 14-day streak → 2 awards, days 1–7 and 8–14):
  - `AchievementManager.UpdateReward(MasterOfConsistency)` — +1, fired via the achievement delta push.

The anchor is persisted as `StreakSaveData.firstDayChecked` and synced on the `"days"` server entry
(unix-ms; `null` = no active run). `SaveDays()` writes both `daysStatus` and `firstDayChecked` and
pushes the full streak state; `ClearData()` resets it to `""`, and the `change_streak` cheat
(`SetMeditationStreak(value)`) anchors it to the streak's first day (`today - value`, `""` when
`value == 0`) so a cheated streak is immediately perfect-week-testable. Exposed API:

```csharp
public string GetFirstDayChecked();        // "" when no active run (managed internally by IncreaseStreak)
```

> **Migration.** Older saves have no `firstDayChecked`; it loads as `""`. The next `Checked`
> meditation seeds it (the `IsNullOrEmpty` guard treats an empty anchor as the start of a new run), so
> the perfect-week count simply restarts from the next session after the update — no back-fill.

## Streak Recovery

When a meditation streak **breaks** (a full day missed — `IsMeditationStreakBroken`), the user can
restore it by accumulating **`RecoveryTargetSeconds` = 1800 s (30 min)** of actual meditation within
a **`RecoveryWindowDays` = 7-day** Recovery Window, instead of losing the streak or spending freezes.

State (owned by `StreakManager`, persisted in `StreakSaveData`):

- `recoveryWindowStartDate` — ISO-8601 `O`-format start of the active window (`""` = none).
- `recoveryTimeAccumulated` — actual meditation seconds accumulated so far.

`AddRecoveryTime(durationSeconds)` (called once per session end from `RewardPopupController`) drives it:

- streak **not** broken → clears any stale window (and pushes), returns `NoChange`;
- gap is coverable by freezes and not already recovering → bypass recovery (returns `NoChange`, the
  freeze restore happens in `IncreaseStreak`);
- otherwise → start the window (or restart if expired), add the session time, and:
  - accumulated **≥ 1800 s** → `RestoreStreakFromRecovery` (fills the missed days with
    `StreakDayStatus.Recovery`, closes the gap by setting last date to yesterday), optionally
    `IncreaseStreak` if today already had a valid session, returns `RecoverySucceeded`;
  - still short → persist + push progress, returns `RecoveryProgressed`.

`GetRecoveryTimeAccumulated()` returns 0 once the window is expired; `IsRecoveryWindowExpired()`,
`GetRecoveryDaysLeft()`, and `GetRecoveryTimeLeft()` recompute from the start date. The UI
(`StreakRecoveryController`) reads these and calls `ClearRecoveryWindow()` when done.

**Sync:** the window is pushed/pulled as the `"recovery"` server entry (see [Server Sync](#server-sync))
so a partial recovery survives a re-login / device switch — previously it was device-local only.

## Server Sync

The whole streak state is pushed/pulled as one list of `ServerStreakEntry`, one entry per concept,
keyed by `Type`. `PushToServerAsync` sends five:

```csharp
new ServerStreakEntry { Type = "meditation", StreakCount, LastActivityDate, Claimed }
new ServerStreakEntry { Type = "walk",       StreakCount, LastActivityDate, Claimed }
new ServerStreakEntry { Type = "freeze",     StreakCount = _freezeCount }        // date/claimed unused
new ServerStreakEntry { Type = "days",       DaysStatus  = _daysStatus, FirstDayChecked }  // int[7] + perfect-week anchor
new ServerStreakEntry { Type = "recovery",   RecoveryStartDate, RecoveryTimeAccumulated } // window start + accumulated seconds
```

`ServerStreakEntry` carries a `DaysStatus` (`int[]`, JSON `"daysStatus"`) and a `FirstDayChecked`
(`long?` unix-ms, JSON `"firstDayChecked"`) — both used only by the `"days"` entry. `FirstDayChecked`
is unix-ms of `_firstDayChecked`'s date (`null` when there's no active run); it's converted on push
via `DateToUnixMs(_firstDayChecked)` and `ApplyServerData` reads it back via
`DateTimeOffset.FromUnixTimeMilliseconds(...).UtcDateTime.ToString("yyyy-MM-dd")`.

It also carries a `RecoveryStartDate` (`long?` unix-ms, JSON `"recoveryStartDate"`) and a
`RecoveryTimeAccumulated` (`float` seconds, JSON `"recoveryTimeAccumulated"`) — both used only by the
`"recovery"` entry. `RecoveryStartDate` is `null` when there's no active window;
`RecoveryTimeAccumulated` is the actual meditation seconds accumulated toward the 1800 s target
(`0` when no window). `RecoveryStartUnixMs()` converts the locally-stored ISO-8601 `O`-format window
start to unix-ms on push, and `ApplyServerData` converts it back with
`DateTimeOffset.FromUnixTimeMilliseconds(...).UtcDateTime.ToString("O")` on pull.

`ApplyServerData` (called by `ServerBackup` after a `user_streak` pull) switches on `Type` and writes
each entry into its in-memory field + `StreakSaveData` (the `"days"` branch runs `NormalizeDays` on
the received array and restores `firstDayChecked`; the `"recovery"` branch restores the window start +
accumulated time). A new streak concept adds one more entry here and one branch in `ApplyServerData`
— the payload shape doesn't otherwise change.

The server must accept every `Type` sent on `push_streak` and echo it back on `user_streak`; the
`"recovery"` type is the newest addition (server spec: `_Project/Plan/streak_recovery_sync_server.md`).
It's backward-compatible: old clients don't send/read it, and new clients tolerate its absence on pull.

### When the recovery window is pushed

`SaveRecovery()` writes `recoveryWindowStartDate` + `recoveryTimeAccumulated` and pushes. Because
`PushToServerAsync` always includes the current recovery fields, any streak push carries them, but
the recovery-specific pushes fire when the window itself changes:

- **progress** — `AddRecoveryTime` accumulates time and, on the `RecoveryProgressed` branch, pushes
  the updated window (start + seconds);
- **cleared on success** — after recovery completes, `RestoreStreakFromRecovery` / `IncreaseStreak`
  push the restored streak, then `StreakRecoveryController` calls `ClearRecoveryWindow()` which pushes
  the now-empty window;
- **cleared when intact** — if a session runs while the streak is not broken but a stale window
  exists, `AddRecoveryTime` clears it and pushes.

`ClearData()` resets the recovery window with the rest of the streak state (single push at the end
via `SaveDays()`).

## Key Files

| File | Role |
|---|---|
| `Meditation/StreakManager.cs` | Owns `_freezeCount`, `_daysStatus`, `_firstDayChecked` & the recovery window; `StreakDayStatus` / `MeditationStreakOutcome` enums; freeze + day-history API; recovery window (`AddRecoveryTime`, `RecoveryStartUnixMs`, `ClearRecoveryWindow`); `GetFirstDayChecked` + `EvaluateWeeklyConsistency` (perfect-week grant); `IncreaseStreak` counting/break/freeze-restore (returns the outcome); broken→display-0; push/pull of the `freeze` / `days` / `recovery` entries |
| `Shared/SaveData/StreakSaveData.cs` | `freezeCount`, `daysStatus`, `firstDayChecked`, `recoveryWindowStartDate` & `recoveryTimeAccumulated` fields in the `streak.sav` category |
| `Shared/ServerBackup.cs` | `ServerStreakEntry` DTO (incl. `DaysStatus`, `FirstDayChecked`, `RecoveryStartDate` & `RecoveryTimeAccumulated`); `ApplyServerData` handles the `freeze` / `days` / `recovery` entries |
| `_Project/Plan/streak_recovery_sync_server.md` | Server-team spec for the `recovery` streak entry |
| `Shop/ShopManager.cs` | `PriceStreakFreeze`; `StreakFreeze` case in `CreateItems`; slot-check bypass |
| `Shop/ShopSceneManager.cs` | Instantiates & initializes the streak-freeze shop cell; `RefreshStreakFreezeCell` hides it at the cap |
| `Shop/ShopItemData.cs` | `ShopItemType.StreakFreeze`; `ShopAssetLoader` icon path |
| `Cheat/CheatManagerApp.cs` | `set_streak_freeze`, `skip_streak_days` & `streak_next_day` cheats in the "Streak" group |
| `UI/RewardPopupController.cs` | Owns the session-end streak flow: `SetMeditationTimes` advances the streak (≥300s actual) & stores the outcome; `PresentSessionResult` shows Streak/Freeze/Reward popup; `HideAll` resets them |
| `UI/StreakPopupController.cs` | Renders the 7 day cells from `GetDaysStatus()` (sliding window ≤7 / fixed Mon→Sun week >7); Continue → reward popup / `StreakRewardController`. (Perfect-week award moved to `StreakManager.IncreaseStreak`.) |
| `UI/StreakFreezeController.cs` | Freeze-covered reveal popup (Spine flame + DOTween); Continue hands off to `StreakPopupController` |
| `UI/MeditateController.cs` | Session lifecycle only — calls `SetMeditationTimes` + `PresentSessionResult` / `HideAll`; no streak logic |
| `Script/StreakDayCell.cs` | `SetDay(dayKey, isChecked, isFreeze, isRecovery)` — the per-cell visual |

## Roadmap / Not Yet Wired

- **Analytics** — the `StreakFreeze` buy does not log a dedicated `AnalyticEvent` (the analytics
  switch in `BuyItemCoroutine` returns `null` for it).
- **Seed heuristic** — `Load()`'s first-time seed treats an all-UnChecked `daysStatus` as "never
  populated". Now that `IncreaseStreak` writes real history, a genuine all-missed week could be
  re-seeded from the streak on next boot; revisit with an explicit "seeded" flag if that becomes a
  problem.
- **More streak types** — future streak concepts should follow the same pattern: a field on
  `StreakSaveData`, in-memory state + a `Save*`/getter in `StreakManager`, and a typed entry in the
  `push_streak` / `user_streak` payload.