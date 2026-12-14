# Item Animation Popup

`ItemAnimationPopup` (`Assets/_Project/Scripts/Script/ItemAnimationPopup.cs`) plays a short "item fly" animation: an icon appears at a spawn point, drifts to the center, pauses, then flies off to an end point and disappears. Used to give visual feedback when the player receives items (e.g. after a purchase or reward).

## What it does

`Play(IconTab tab, int quantity, RectTransform endOverride = null)` is the public entry point (returns `UniTaskVoid`, fire-and-forget):

1. Resolves the sprite for `tab` via `iconConfig.Get(tab)?.icon`.
2. Maps the raw `quantity` to how many icons actually fly out via `CalculateQuantity(tab, quantity)` — so callers can pass the real amount (e.g. hundreds of diamonds):
   - **Currencies** (`Diamond` / `StarCore` / `ZenPoint`) scale by magnitude: `1 → 1`, `2..10 → 2`, `11..100 → 3`, `101..1000 → 4`, `>1000 → 5`.
   - **Collectibles** (`Fish` / `FishTank` / `Landscape`, and any other tab) just clamp to a max of 5 (`Mathf.Min(quantity, 5)`).
3. Spawns that many copies of the `itemObject` template **under `itemParent`** (falls back to the popup's own transform if unassigned), staggered by a **50 ms `UniTask.Delay` between each item** so they fly out one after another instead of all at once. This mirrors `EffectManager.DoAnimClaimAsync()` in the gm10 project, which awaits `UniTask.Delay(50)` after starting each item's animation.
4. Each copy runs this DOTween sequence (ported from `EffectAnim.DoAnim()` in the gm10 project):
   - Start at the current spawn point's position, sized to `scaleBegin`. The spawn point **alternates per `Play` burst** while the popup stays open: the first type spawns from `leftSpawn`, the next type from `rightSpawn`, the next from `leftSpawn` again, etc. (tracked by the `isSpawnLeft` bool; falls back to `leftSpawn` if `rightSpawn` is unassigned). It resets to `leftSpawn` when the popup closes.
   - Move to a scattered mid-point over `timeBegin` using the `curveBegin` `AnimationCurve`, while its `sizeDelta` grows to `scaleMid`. The mid-point is a random direction × random distance (`minRadiusRandom`..`maxRadiusRandom`) from this gameObject's center, so overlapping copies fan out.
   - Hold for `timeDelay`.
   - Move to the end target over `timeEnd` using the `curveEnd` `Ease`, while its `sizeDelta` shrinks to `scaleEnd`. The end target is `endOverride` if the caller supplied one; otherwise it is resolved from `tab`: `Fish`/`FishTank`/`Landscape` → `inventoryPos`, `Diamond` → `diamondPos`, `StarCore` → `starCorePos`, `ZenPoint` → `zenPointPos` (default `inventoryPos`).
   - Destroy the clone on completion (`seq.SetLink(item)` also kills the tween if the object is destroyed early), then call `OnItemFinished`.
5. **Auto-close:** a running counter `_activeItems` is incremented per spawned clone and decremented in each clone's completion callback (`OnItemFinished`). When it returns to 0 — i.e. every clone under `itemParent` has finished flying and been destroyed — the popup closes itself (`gameObject.SetActive(false)`). This correctly handles **multiple concurrent bursts** into the same popup (e.g. `ShopSceneManager` firing FishTank/Fish/Landscape one after another): each burst runs synchronously up to its first `await`, so all their first clones are counted before any completes, and the popup only closes after the last clone of the last burst is gone.

Also: when `quantity == 1` the mid-point scatter is skipped and the lone icon flies straight to center.

## Key implementation details

- **Coordinate space:** each clone is instantiated under this gameObject's `RectTransform`, so `(0,0)` is the gameObject's own center. `leftSpawn` and the end target are converted into this parent's local space via `ToLocal`, which routes through **screen space** as the common intermediary: `WorldToScreenPoint` uses the camera that renders the *source* transform's canvas, and `ScreenPointToLocalPointInRectangle` uses the camera that renders the *parent* popup's canvas (via the `CanvasCamera` helper, which returns `null` for a Screen Space - Overlay canvas). This is required because the target and the popup can live under **different canvases with different render modes** — e.g. the shop's `diamondPos` is under a Screen Space - Camera canvas (1080×1920) while the popup is Screen Space - Overlay. Using a single camera for both steps produces wildly wrong offsets.
- **End target may be null:** the per-tab targets (`inventoryPos` / `diamondPos` / `starCorePos` / `zenPointPos`) and any `endOverride` are `RectTransform`s. If the resolved target is unassigned, `ToLocal` dereferences a null and throws — assign the ones you use in the prefab Inspector.
- **Template:** `itemObject` is only a template. Keep it **inactive** in the prefab — clones are activated via `SetActive(true)`; the original should stay hidden so it isn't visible at rest.
- **Size animation** uses `DOSizeDelta` on each clone's `RectTransform` (`scaleBegin`/`scaleMid`/`scaleEnd`), so the icon's rect should not be anchor-stretched or `sizeDelta` won't map to visible size.
- **Timing** is the serialized `timeBegin` / `timeDelay` / `timeEnd`, plus a fixed 50 ms inter-item stagger in `Play`. Scatter distance is `minRadiusRandom`..`maxRadiusRandom`. Easing is the `curveBegin` `AnimationCurve` and `curveEnd` `Ease`. `rightSpawn` is currently unused (reserved for a future left/right spread).
- **Tweening:** uses DOTween (`DG.Tweening`), matching the rest of the UI (see `PopupDrop.cs`).

## Wiring

- The prefab lives at `Resources/Prefabs/Popups/ItemAnimationPopup.prefab` and is loaded/cached like any other popup.
- `PopupManager.ShowItemAnimation(IconTab tab, int quantity, RectTransform endOverride = null)` loads the popup, activates it, and calls `Play(tab, quantity, endOverride)`. The name constant is `PopupManager.ItemAnimation`.
- **Diamond purchase:** `ShopSceneManager.HandleDiamondBuySuccess` (subscribed to `ShopManager.OnDiamondBuySuccess`) calls `ShowItemAnimation(IconTab.Diamond, amount, diamondPos)`, passing the shop's own `diamondPos` `RectTransform` as the fly-to target and the real diamond `amount` (mapped to an icon count by `CalculateQuantity`). `OnDiamondBuySuccess` is **not** fired when the purchase completes; instead all three diamond paths (`HandleBuyDiamondNoAd`, `BuyDiamondFreeCoroutineAsync`, `BuyDiamondIAPCoroutineAsync`) pass it as the `onClose` of the "Purchase successfully!" notification, so the fly animation only starts **after the user dismisses that popup**. This relies on the third `Action onClose` arg added to `ShopManager.OnNotification`.
- **Item / box purchase:** the buy-success popups play the animation **themselves on close**, splitting their item list by `ShopItemResult.type` and firing **one burst per type** (skipping zero counts). `PopupBuySuccess.PlayItemAnimations` (single-item close path) and `PopupBuySummary.PlayItemAnimations` (multi-item / summary close path) both map `FishTank → IconTab.FishTank`, `Fish → IconTab.Fish`, `Landscape → IconTab.Landscape`; `PopupBuySummary` additionally handles `Diamond → IconTab.Diamond`, since summaries (achievement / daily / star-core flows) may contain diamonds — the diamond burst scales by the **total amount** summed from each item's `firstStat` (where `SummaryItemCard` reads the diamond count), not the item count. This covers single-item buys (a direct `FishTank`/`Fish`/`Landscape` purchase yields items of that same type) and boxes (`BoxFishTank` yields `FishTank` items; `BoxFishLandscape` yields a mix of `Fish` and `Landscape` items). Because the popups own the animation, `ShopSceneManager` no longer fires it — its `OnBuySuccessClosed` / `OnBuySummaryClosed` callbacks just hide the popup — so each buy animates exactly once regardless of caller (shop, fusion, walking, star-core, achievement). Each collectible type flies to the popup's `inventoryPos` target (no `endOverride`), and each count is clamped to 5 by `CalculateQuantity`.
- **Meditation session reward:** the end-of-session reward flow defers its fly-out to the Home scene so all rewards animate together once the user returns. `StreakRewardController` (streak-milestone collectibles) enqueues `FishTank`/`Fish`/`Landscape` and `RewardPopupController` enqueues `StarCore`/`ZenPoint` into the static `RewardAnimationQueue` (`Assets/_Project/Scripts/Shared/RewardAnimationQueue.cs`) as each reward is granted — **not** on their own popups. `HomeSceneManager.OnEnable` then drains the queue (`Consume()`) and fires one `ShowItemAnimation` burst per queued type, one frame later so the Home layout and the popup's fly-to targets are ready. The queue is static so the pending rewards survive the prefab swap from the meditation scene back to Home. Before firing, the drain coroutine also **waits for the leaving-gameplay interstitial to close** by polling `GameNavigationService.IsExitInterstitialInFlight` — a flag set synchronously (before the scene swap) around the exit interstitial in `GameNavigationService.ShowInterstitialIfLeavingGamePlay` and cleared when the ad flow finishes (shown *or* skipped) — so the fly-out never plays behind a full-screen ad.
- **Still test-triggered elsewhere:** `TabBarController.SetActiveTab` fires `ShowItemAnimation` with a random `IconTab` and a random quantity on every tab switch. Remove that block once all real reward triggers are hooked up.

## Inspector fields

| Field | Purpose |
|---|---|
| `iconConfig` | Maps `IconTab` → sprite. |
| `leftSpawn` | Spawn position used by the first `Play` burst (and every other burst) while the popup is open. |
| `rightSpawn` | Spawn position used by alternating `Play` bursts (2nd, 4th, …). Falls back to `leftSpawn` if unassigned. |
| `itemObject` | Icon `Image` template that is cloned per item. |
| `itemParent` | Container the clones are instantiated under; the popup auto-closes when it empties. Optional — falls back to the popup's own transform. |
| `inventoryPos` | Fly-to target for `Fish` / `FishTank` / `Landscape` (and the default). |
| `diamondPos` | Fly-to target for `Diamond`. |
| `starCorePos` | Fly-to target for `StarCore`. |
| `zenPointPos` | Fly-to target for `ZenPoint`. |
| `minRadiusRandom` / `maxRadiusRandom` | Random scatter distance range for the mid-point. |
| `scaleBegin` / `scaleMid` / `scaleEnd` | Icon `sizeDelta` at spawn / mid-point / end. |
| `timeBegin` / `timeDelay` / `timeEnd` | Durations of the move-to-mid, hold, and move-to-end phases. |
| `curveBegin` / `curveEnd` | `AnimationCurve` for the first move, `Ease` for the second. |