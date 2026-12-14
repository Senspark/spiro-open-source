# Currency Text Animation

> **Status: partially enabled.** `TokenDisplay` (every currency counter in a tab's HUD) runs the
> rolling number, the "+N" pop, and the ordering against the flying reward icons. The other call
> sites — `RewardPopupController`, `PopupProfile`, `LeaderboardSceneManager` — are still on plain
> `label.text = ...`, with their animated version commented in place and marked `TEMP (animation)`;
> search that string to re-enable them.

Numbers on screen — a coin/diamond balance, zen points, star cores, a "+N" reward figure — **roll**
to their new value and get a small scale punch, instead of snapping. One reusable set of pieces
covers every tab, so a new screen never writes its own tween.

## The pieces

| Piece | File | What it is |
|---|---|---|
| `NumberTextAnimator` | `Scripts/Shared/UI/NumberTextAnimator.cs` | The effect itself. Drives one `TMP_Text`: rolls old → new, punches the scale on an increase. |
| `TMPNumberExtensions` | `Scripts/Shared/UI/TMPNumberExtensions.cs` | `label.SetNumber(v)` / `SetNumberInstant(v)` / `CountFrom(a, b)`. The one-line adoption path for existing call sites. |
| `FloatingRewardText` | `Scripts/Shared/UI/FloatingRewardText.cs` | The "+12" that pops off a counter, floats up and fades. Built in code from the counter's own TMP settings — no prefab needed. |
| `RewardFlowSequencer` | `Scripts/Shared/UI/RewardFlowSequencer.cs` | Orders the count-up against the reward icons flying at the counter. Holds a tab from the grant until the burst lands. |
| `TokenDisplay` | `Scripts/Shared/TokenDisplay.cs` | Binds a label to a `TokenType`. Listens to `BalancesManager.OnBalanceChanged` and drives the three above. |
| `ItemAnimationPopup` | `Scripts/Script/ItemAnimationPopup.cs` | Flies the reward icons, and reports take-off/landing to the sequencer. |

## Which one to use

**A currency counter in a tab's HUD** → put `TokenDisplay` on it, set `TokenType` + `AmountLabel`.
That's the whole integration: it subscribes to `BalancesManager`, rolls the number, pops the "+N",
and syncs with the flying reward icons. No per-screen code.

**A label a script already assigns** (`label.text = value.ToString()`) → change the assignment:

```csharp
// Before
zenValueText.text      = mgr.zenPoint.ToString();
starCoreValueText.text = mgr.starCore.ToString();

// After
zenValueText.SetNumber(mgr.zenPoint, NumberTextAnimator.FormatPlain);
starCoreValueText.SetNumber(mgr.starCore, NumberTextAnimator.FormatPlain);
```

`NumberTextAnimator.Attach` adds the component on demand, so **no prefab change is needed** — this
is the path for the many ad-hoc labels scattered across the tabs.

**A "+N" reward figure** that should count up from zero each time it is shown:

```csharp
rewardZenPointLabel.CountFrom(0, totalReward, prefix: "+");
```

**Anything else numeric** (a stat, a score) works too — nothing here is currency-specific except
`TokenDisplay`.

## Formats

`NumberTextAnimator.FormatGrouped` (`"N0"`, → `1,234`) is the default and what the currency HUD
uses. `NumberTextAnimator.FormatPlain` (`"0"`, → `1234`) is what the reward popups use. Formatting
goes through `CultureInfo.InvariantCulture`, so the separator doesn't change with device locale.
`prefix`/`suffix` are text around the number (`"+"`), not part of the format string.

Numbers are pure data, so none of this is localizable copy — see `docs/localization.md`.

## Syncing with the flying reward icons

`ItemAnimationPopup` flies reward icons into a HUD counter. The balance, though, changes the moment
the reward is granted, and the burst is fired by a *different* event that can be seconds — or a
whole scene swap — later:

| | Diamond purchase | Meditation reward |
|---|---|---|
| Balance changes | `ShopManager.AddTokens` → `BalancesManager.Earn` | `RewardPopupController.ReceiveZenPoint` / `ReceiveStarCore` |
| Burst starts | user dismisses the "purchase successfully" popup → `OnDiamondBuySuccess` → `ShopSceneManager.HandleDiamondBuySuccess` | user walks back to Home (+ interstitial) → `HomeSceneManager` drains `RewardAnimationQueue` |

So a counter cannot decide by looking at what is *currently* flying — at the moment the balance
moves, nothing is in the air yet. The granting side declares its intent up front instead:

```
Hold(tab, baseline)  →  balance changes  →  counter parks the new value
      ↓
BurstSpawned(tab) × N   (icons take off)
      ↓
BurstLanded(tab) × N    (last one lands)
      ↓
OnReleased(tab)  →  counter rolls baseline → new value, pops "+N"
```

`RewardFlowSequencer` owns that handshake:

- `Hold(tab, baseline, timeoutSeconds)` — **call before mutating the balance**; `baseline` is the
  number still on screen. A second grant while the tab is held keeps the first baseline, so the
  eventual "+N" covers both.
- `BurstSpawned` / `BurstLanded` — reported by `ItemAnimationPopup`; the last landing releases.
- `Release(tab)` / `ReleaseAll()` — force the end of a hold whose burst turned out not to be coming.
- `OnReleased` — what `TokenDisplay` waits on.
- `TabFor(TokenType)` — the `IconTab` that feeds a balance (Token is the diamond currency).

**Every hold is bounded by a timeout**, because a counter frozen on a stale balance is a worse
failure than an unsynced animation. `DefaultHoldSeconds` (30 s) covers a burst played on the same
screen after a popup tap; `QueuedHoldSeconds` (120 s) covers one queued for another scene. Expiry
releases the hold and logs a warning. The known ways a reserved burst never arrives are released
explicitly rather than left to time out: `PopupManager.ShowItemAnimation` when the prefab is
missing, `ItemAnimationPopup.Play` when the quantity maps to zero icons, and
`ItemAnimationPopup.OnDestroy` for icons still in the air when the popup is torn down.

`TokenDisplay.OnEnable` also honours a live hold: a counter that first appears mid-hold (the Home
HUD, after the meditation scene) shows the **baseline**, not the already-updated balance, and rolls
up when the burst lands.

### Who holds

| Grant | Held? |
|---|---|
| `ShopManager.AddTokens` (ad / no-ad / IAP diamonds) | Yes — but only while `OnDiamondBuySuccess` has a listener, i.e. only when a burst really follows |
| `AchievementInfo.GrantRewards` (diamond reward) | Yes — `PopupBuySummary` flies them on close |
| `RewardPopupController` zen point / star core | Yes, with `QueuedHoldSeconds` |
| `FirstGiftService`, cheats, fusion refunds, server sync | No — no icons fly, the counter reacts immediately |

Turn `waitForRewardAnimation` off on a counter that should always react immediately regardless.

## `TokenDisplay` inspector options

| Field | Default | Effect |
|---|---|---|
| `animateChanges` | on | Roll the number. Off = snap, the pre-animation behaviour. |
| `showFloatingGain` | on | Pop a "+N" off the counter when the balance goes up. |
| `waitForRewardAnimation` | on | Hold the count-up until the reward icons land. |
| `changeDelay` | 0 | Extra pause before the count-up starts. |

## Behaviour notes

- **The first number a label shows never rolls.** A screen opening should show the balance, not
  count up to it from zero.
- **A label hidden mid-roll comes back showing the final number** (`OnDisable` → `Complete()`).
- Rolls interpolate a normalised 0→1 float and lerp the `long` from it, so large balances stay
  exact — no float precision drift on the displayed value.
- `FloatingRewardText` is decoration: with no canvas or no usable font it does nothing rather than
  failing the flow that earned the reward.

## Where it is wired up

**Live:**

- `TokenDisplay` — any currency label carrying the component.
- `BalancesManager.Earn(..., holdForAnimation: true)` and the explicit
  `RewardFlowSequencer.Hold` calls in `RewardPopupController` — the reserving side.
- `ItemAnimationPopup` / `PopupManager.ShowItemAnimation` — the releasing side.

**Still commented out** (see the status note at the top):

- `RewardPopupController` — meditation reward popup: the zen point / star core / streak totals, the
  `+N` reward figures, and the daily-bonus count-up in `BonusAmountAnim`.
- `PopupProfile` — zen point and star core stats.
- `LeaderboardSceneManager` — the player's own season and lifetime star core.

## Inspector

`TokenDisplay` gained four serialized fields (`animateChanges`, `showFloatingGain`,
`waitForRewardAnimation`, `changeDelay`). They default to the values in the table above, so
existing prefabs need no change — a prefab only has to be touched to deviate from the defaults.
