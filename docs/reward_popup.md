# Reward Popup

`Assets/_Project/Scripts/UI/RewardPopupController.cs`

The popup shown after a meditation session finishes. It reports what the user
earned (Star Core, Spirit Point, streak) plus session stats (steps, calories),
awards those currencies, and syncs them to the balance managers / server.

## Entry point

`ShowRewardPopup()` is the public entry called when a session ends. It:

0. Hides any meditation-flow popups that may still be open behind the reward
   popup — `SportPopup`, `ManualPopup`, `TrackMusicPopup` and `EffectPopup` —
   via `PopupManager` (each `Hide*` is a no-op if that popup was never opened).
1. Increases the meditation streak (`StreakManager.IncreaseStreak`).
2. `SyncFromManagers()` — pulls current balances, streak and spirit level into
   `MeditationManager` so the reward math uses live values.
3. Fills the step / calorie labels (hidden when the value is 0) and pushes step
   count into `DailyManager`.
4. Calls `ShowReward()` + `ShowTotalStat()`, activates the popup GameObject.
5. Logs the `ReceiveReward` analytics event with the earned amounts.

The daily reward popup (`StreakPopupController.ShowStreakPopup()` in
`Assets/_Project/Scripts/UI/StreakPopupController.cs`) — shown at session end,
before this popup in the flow — performs the same step 0 hide of `SportPopup`,
`ManualPopup`, `TrackMusicPopup` and `EffectPopup`, so the meditation-flow
popups are cleared whichever reward popup opens first. It additionally emits
`EventKey.HidePopupFull` to dismiss any `DropPopup` toast before activating
itself: the session-end path already emits that once
(`MeditateController.IncrementMeditateDoneCount`), but the reward flow then
awaits the calorie query (`FitnessManager.StopTrackingAndGetCalories`), and a
toast raised during that gap would otherwise sit on top of the popup.

## Star Core vs Spirit Point sections

The popup has two independent currency sections, each a GameObject container
toggled on/off per reward:

| Field | Container | Shown when |
|---|---|---|
| `starCore` | Star Core reward block | `starCoreClaim > 0` |
| `spiritPoint` | Spirit Point reward block | `spiritPointClaim > 0` |

`ShowReward()` drives it:

```csharp
if (mgr.activeFishTanks.Count > 0)
    starCoreClaim = ReceiveStarCore();

int spiritPointClaim = ReceiveSpiritPoint(starCoreClaim > 0);

if (starCore)    starCore.SetActive(starCoreClaim > 0);
if (spiritPoint) spiritPoint.SetActive(spiritPointClaim > 0);
```

- **Star Core** is only earned when the user has active fish tanks
  (`mgr.activeFishTanks.Count > 0`), computed in `ReceiveStarCore()`.
- **Spirit Point** is always computed in `ReceiveSpiritPoint()` but returns 0
  (and stays hidden) when `meditationTime < MIN_TIME_TO_GET_REWARD` (60s).
- So the popup shows only Star Core, only Spirit Point, or both, depending on
  which of the two returned a value > 0.

> History: this replaced an earlier `rewardNode1` / `rewardNode2` design where
> node1 was a Spirit-Point-only layout and node2 a Star-Core+Spirit-Point
> layout, with duplicated `rewardSpiritPointLabel1/2` and
> `bonusRewardSpiritPointLabel1/2`. Those are now single fields
> (`rewardSpiritPointLabel`, `bonusRewardSpiritPointLabel`) shared by the one
> Spirit Point section.

## Labels

| Field | Purpose |
|---|---|
| `rewardStarCoreLabel` | Star Core amount `+N` |
| `rewardSpiritPointLabel` | Spirit Point amount `+N` |
| `bonusRewardStarCoreLabel` | Animated streak-bonus overlay for Star Core |
| `bonusRewardSpiritPointLabel` | Animated streak-bonus overlay for Spirit Point |
| `rewardStreakCount` / `rewardStreakLabel` | Streak count + "Day(s) streak" text |
| `rewardStepCountLabel` / `rewardCalorieCountLabel` | Session steps / kcal (hidden at 0) |

### Bonus animation

When a first-of-day streak bonus and/or the focus bonus applies (`bonus != 1`
or `focusBonusRate > 0`), `BonusAmountAnim()` shows the base amount (reward
after the completion-% scale-down, before either bonus) in the main label,
fades in the bonus overlay label with the combined streak+focus bonus amount,
then counts the main label up to `base + bonus` over the same window. When
neither bonus applies, the label just shows `+total` directly.

### Focus bonus

`GetFocusBonusRate()` returns an extra multiplier based on session completion
`%` (`completionPercentage`), applied only when `meditationTime >=
FOCUS_BONUS_MIN_TIME` (10 minutes):

| Completion % | Bonus |
|---|---|
| < 50% | none |
| 50-69% | +15% |
| 70-89% | +20% |
| 90-99% | +25% |
| 100% | +30% |

It stacks multiplicatively with the streak bonus and applies to **both**
Star Core and Spirit Point: `totalReward = adjustReward * streakBonus * (1 +
focusBonusRate)`. Under 10 minutes meditated, or under 50% completion, yields
no focus bonus regardless of the other. The rate is also logged per-session in
the `ReceiveReward` analytics event as `focus_bonus_pct`.

## Reward math (summary)

- **Spirit Point** (`ReceiveSpiritPoint`): sums per-fish-tank rolls between
  `min/maxBase` scaled by meditate time and spirit level, applies each tank's
  bonus rate, scales by completion %, then a streak bonus on the first claim of
  the day (only when Star Core was also earned), then the focus bonus.
- **Star Core** (`ReceiveStarCore`): per-fish-tank rolls weighted by rarity,
  base, spirit level, and the **actual time meditated** (`actualTime =
  meditationTime / 60f`, in minutes) — *not* the chosen target `meditateTime`,
  so the payout depends on how long the user actually meditated rather than the
  completion % of the target. Multiplied by subscription multiplier; streak
  bonus on first daily claim; focus bonus (which still uses completion %);
  clamped to `GetMaxStarCoreCanClaim()`. Also pushes `push_ranking` to the
  server and updates achievements.

Both write the resulting balance back to `BalancesManager` and `MeditationManager`.

### Estimating mine speed outside a session

`FishTankManager.GetMineSpeed(int fishTankId)`
(`Assets/_Project/Scripts/Inventory/FishTankManager.cs`) mirrors the per-tank
half of the `ReceiveStarCore()` formula above (rarity weight × base range ×
spirit-level term × this tank's fish/landscape bonus rate × subscription
multiplier), with `meditateTime` factored out to 1 minute and the
`Random.Range(minAmount, maxAmount)` roll replaced by its midpoint, then the
per-minute result is divided by 60 to return a per-second rate. It can be
called any time (not just during an active session) to show an estimated
Star Core mine speed (per second) for a given tank. It intentionally excludes
the session-only factors `ReceiveStarCore` applies *after* summing across all
active tanks — streak bonus, daily-claim bonus, completion % — since those
aren't properties of a single tank.

## Reward fly-out animation (deferred to Home)

The popup shows the earned amounts as `+N` labels, but it does **not** play the
`ItemAnimationPopup` fly-out itself. Instead `ShowReward()` enqueues the earned
currencies into the static `RewardAnimationQueue`
(`Assets/_Project/Scripts/Shared/RewardAnimationQueue.cs`):

```csharp
Spiro.Shared.RewardAnimationQueue.Enqueue(IconTab.StarCore, starCoreClaim);
Spiro.Shared.RewardAnimationQueue.Enqueue(IconTab.ZenPoint, spiritPointClaim);
```

`StreakRewardController` likewise enqueues its streak-milestone collectibles
(`FishTank` / `Fish` / `Landscape`). When the user leaves the session and the
Home prefab re-activates, `HomeSceneManager.OnEnable` drains the queue and plays
one fly-out burst per queued type, so all rewards from both popups animate
together on Home. See `docs/item_animation_popup.md` for the drain details.
`Enqueue` ignores amounts `<= 0`, so hidden (zero) currency sections queue nothing.

## Prefab wiring

`starCore`, `spiritPoint`, `rewardSpiritPointLabel` and
`bonusRewardSpiritPointLabel` are `[SerializeField]` — they must be assigned on
the reward popup prefab in the Inspector. Both `starCore` and `spiritPoint`
containers should start **inactive** in the prefab, since `ShowReward()` only
calls `SetActive(true/false)` based on the computed reward and relies on the
prefab default between shows.