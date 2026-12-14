# FeedFish2 — Food-on-Path Feeding

A second feeding mechanic that spawns physical **food pellets** in the tank instead of feeding a
fish instantly. A fish is fed when it **reaches a pellet**; the pellet then disappears. The existing
feed effects (size-up buff + button countdown) are reused unchanged — only the *delivery* differs.

> Status: **Tap-1 (single pellet) and Feed-all (pellet-per-fish) implemented.** Single-tap/hold →
> `FeedFish2` (one pellet); double-tap → `FeedAllFish2` (one pellet ahead of every feedable fish).
> See *FeedAllFish2* below.

---

## Contrast with the original FeedFish

| | `FeedFish` (original) | `FeedFish2` (this feature) |
|---|---|---|
| Delivery | Picks a fish, feeds it **instantly** | Spawns a **food pellet** on the fish path |
| "Fed" trigger | Immediately on the event | When a fish **reaches** the pellet |
| After feeding | — | Pellet is **consumed** (removed; disappear-anim later) |
| Size-up + countdown | ✅ | ✅ **identical, reused** |

## The core problem it solves

Fish move **kinematically** — positions are assigned each frame along a Bézier path, with **no
physics** (no `Rigidbody2D`/`Collider2D`). So `OnTriggerEnter2D` cannot be used. Detection is done
by a **distance check** each frame, matching the rest of the fish system's manual-math style.

Pellets are parented under **WorldLayer** (via `DecorSpawnService.SpawnFood` → `WorldLayerProvider.Get()`),
the same layer the fish live in. This is deliberate: a pellet's `localPosition` is then exactly the
**sim coordinate** used by the fish, so it (a) renders among the fish with matching scale/sorting
and (b) makes the proximity check exact regardless of any WorldLayer offset/scale.

**Scene-exit cleanup (important):** WorldLayer is **session-lifetime** (created once in
`LoadingSceneManager`, never reset on scene change), so pellets are *not* children of the
`FeedingScene` prefab and are **not** destroyed when it is deactivated. `FeedingScene.OnDisable` →
`ClearAllFood()` therefore **destroys every `FishFood` immediately** (`FindObjectsByType<FishFood>` +
`Destroy`) rather than going through the in-scene `Consume()` fade — the fade both lingers into the
menu and relies on a `DOTween` `DelayedCall` that can be killed during teardown, which previously left
pellets stranded in the menu scene.

**Floating (hover) effect:** each pellet gently bobs vertically and sways horizontally around its
spawn anchor (`FishFood.ApplyFloat`, small sine offsets with a per-pellet random phase). The anchor is
captured in `Start` (after `SpawnFood` sets `localPosition`), and the float moves `localPosition`
itself — so `SimPosition` tracks the drawn position and the eat check stays exact (the offset is small
and bounded, and fish eat by proximity, not by steering toward the pellet, so nothing is destabilised).
Amplitudes/speeds are serialized on `FishFood` (`bobAmplitude`/`bobFrequency`/`swayAmplitude`/`swayFrequency`).

---

## Flow

```
(FeedButton) ──Emit(EventKey.FeedFish2)──► EventManager
        │
        ▼
FeedingScene.OnFeedFish2()                       ← owns ALL feature logic
  • FishBoidManager.GetFeedableFishInfos(buffer)  → pick a random feedable fish
  • drop pellet ahead of it on its heading        → DecorSpawnService.SpawnFood(...)
        │
        ▼  FeedingScene.Update()  (every frame while pellets exist)
  • expire pellets older than foodLifetime
  • nearest feedable fish within foodEatRadius eats it:
        FishBoidManager.TryFeedFishView(view, FISH_FEED_TIME)   ← same path as tap-feed
              └► StartFeedingFishAt → feedingTimer → FishFeeding.Feed2()
                    └► OnFed → FeedingScene.OnFishFed → (premium?) GrantFeedingSizeStack (scale-up)
        food.Consume()   ← remove pellet
```

## FeedAllFish2 (double-tap — pellet-per-fish)

Double-tap now uses the **pellet** mechanic instead of the old instant `FeedAllFish`, so all three
gestures share one presentation:

| Gesture | Event | Pellets spawned |
|---|---|---|
| Single tap / hold | `FeedFish2` | 1, ahead of a random feedable fish |
| Double tap | `FeedAllFish2` | 1 ahead of **every** feedable fish |

`FeedAllFish2` is a **premium gesture** — `OnFeedAllFish2()` early-returns unless
`SubscriptionService.Current.AllowPremiumFeed` (defense-in-depth mirroring `FeedButton`'s double-tap
gate; single-pellet `FeedFish2` stays available to all users, so `OnFeedFish2` is not gated).

`FeedingScene.OnFeedAllFish2()` loops `GetFeedableFishInfos` and calls the shared
`SpawnFoodAheadOf(fish)` helper once per fish (the same helper `OnFeedFish2` uses for one). The
per-frame eat/expire loop in `Update()` is reused verbatim — each fish swims into its own pellet and
is fed via `TryFeedFishView` + `Feed2()`. Fish already mid-feed are not in the feedable set, so they
are skipped. No food-icon / instant-feed path is involved.

> The old `FishBoidManager.FeedAllFish` (instant feed-all with the food icon, driven by
> `EventKey.FeedAllFish`) is no longer emitted by the feed button — it stays as a callable API but
> the double-tap gesture is wired to `FeedAllFish2`.

### Single tap must not double-fire with double-tap

`GestureButton` fires `OnSingleClick` **immediately** on the first tap (for responsiveness) and treats
double-tap as a "superset" of single. That superset assumption is **false** for feeding: the immediate
single `FeedFish2` drops one pellet ahead of a random fish, and a following `FeedAllFish2` drops a
pellet per fish — so the random fish ends up with **two pellets**. `FeedGestureHandler` therefore
feeds on `OnSingleClickResolved` (fires only once the double-tap window closes with no second tap, and
is cancelled by a double-tap), **not** on `OnSingleClick`, whenever advanced gestures are on
(`EnableAdvancedGestures == HasPremiumFeed`). The cost is a ~`doubleTapWindow` (0.3s) delay on a
confirmed single feed. In non-advanced mode there is no double-tap (and `OnSingleClickResolved` never
fires), so it still feeds immediately on `OnSingleClick`.

## Files

| File | Role |
|---|---|
| `Core/EventManager.cs` | Added `EventKey.FeedFish2` (payload: `float` feeding duration) |
| `Fish/FishFood.cs` | **New.** Pure pellet component: `SimPosition`, `Age`, `Consume()` (destroy now; disappear-anim hook later), plus a gentle floating/hover effect (`ApplyFloat`, bob + sway around the spawn anchor). No spawn logic — that lives in DecorSpawnService |
| `Fish/FishFeeding.cs` | **`Feed2()`** — pellet-feed presentation (no food icon, love shown immediately). **`ReleaseFeedingClaim()`** — releases `isFeeding`, called by the state machine when the feed window ends (single-clock fix). **`Feed()` now also passes `releaseFeedingOnComplete:false`** so its claim is released by the same single clock (fixes the double-feed on extended/overlapping feeds). See *Feeding presentation* below |
| `FishPathSystem/BaseFishPathState.cs` | `UpdateFeedingFish` calls `FishFeeding.ReleaseFeedingClaim()` the frame `feedingTimers[i]` reaches 0, so the claim shares one clock with the feed window (fixes the fish_6 food-icon re-show) |
| `Managers/DecorSpawnService.cs` | **New `SpawnFood(prefab, simPos)`** (returns `FishFood`): Instantiates `foodPrefab` under WorldLayer (fish/landscape convention), keeping the prefab's own art/scale; warns and returns null if no prefab. All world-object spawning goes through this one service |
| `Fish/FishBoidManager.cs` | **New public API:** `FeedableFishInfo` struct, `GetFeedableFishInfos(buffer)` (data), `TryFeedFishView(view, dur)` (feed by view). No event subscription — FishBoidManager stays a data provider |
| `UI/FeedingScene.cs` | **Owns the feature:** subscribes `FeedFish2`, spawns pellets, runs the per-frame eat/expire loop, holds tuning fields. Only active while the scene is enabled (same rule as `GrantFeedingSizeStack`) |

## Tuning (Inspector fields on `FeedingScene`)

| Field | Default | Meaning |
|---|---|---|
| `foodPrefab` | none | **Required.** Prefab Instantiated for each pellet. Set its art and **scale on the prefab itself**. No prefab → nothing spawns (warns) |
| `foodLookAhead` | 0.2 | How far ahead of the fish (world units) the pellet is dropped |
| `foodEatRadius` | 0.5 | Distance at which a fish counts as reaching / eating the pellet |
| `foodLifetime` | 8.0 | Uneaten pellets disappear after this many seconds |

> The pellet's art, scale, and sorting live on `foodPrefab` — `SpawnFood` only parents it and sets
> its position, never its scale/renderer. If the prefab already has a `FishFood` component it is
> reused; otherwise one is added at spawn.

## Feeding presentation — `Feed()` vs `Feed2()`

The pellet feed must skip the above-fish food icon (the pellet already *is* the food) and show the
love reaction sooner. Instead of adding flags to the hardcoded `FishFeeding.Feed()`, FeedFish2 gets
its **own method** — `FishFeeding.Feed2()` — leaving `Feed()` (FeedFish1) completely untouched:

| | `Feed()` (FeedFish1) | `Feed2()` (FeedFish2) |
|---|---|---|
| Food icon | shown + animated | **skipped** |
| Love icon | after the food-anim window | **immediately** |
| Scale-up (`OnFed`) | ✅ | ✅ (same) |
| Called by | state machine `UpdateFeedingFish` | `FeedingScene` directly, at eat time |

**Why calling `Feed2()` directly works:** the state machine still calls the generic `Feed()` every
frame while `feedingTimers > 0`. `FeedingScene` calls `Feed2()` in the same tick it commits the feed
(right after `TryFeedFishView` sets `feedingTimers`), so `isFeeding` flips true first and every later
`Feed()` hits its `if (isFeeding) return;` guard and no-ops. No per-fish flag, no reset, and no
changes to the FeedFish1 path.

**The claim must cover the whole feed window — one clock only.** The claim (`isFeeding`) must stay
held for as long as the feed window (`feedingTimers[i] > 0`), or the generic `Feed()` — still called
every frame — re-runs, re-shows the food icon, and re-fires `OnFed` (double scale-up). The window is
`FISH_FEED_TIME` = 3s while `Feed2`'s love anim (`LOVE_TIME` = 2s) is shorter, so `Feed2` passes love
`releaseFeedingOnComplete: false` (love never releases the claim).

> **Fixed (fish_6 food-icon bug):** `Feed2` used to release `isFeeding` itself via a separate
> `DOVirtual.DelayedCall(feedDuration, …)`. That was a **second, independent clock** for the same 3s
> window: `feedingTimers` counts frame `dt` and only ticks in `Normal`/`Target`/`Home` states, while
> the DOTween call counts real time regardless of state. They drift (start offset, missed ticks in
> non-feeding states, frame quantization), and whenever the DelayedCall released the claim *before*
> `feedingTimers` reached 0, the still-running `Feed()` slipped past the guard and re-activated the
> food icon. Slower / different-scheduled fish (e.g. `fish_6`, `speedMultiplier 0.85`) hit the gap
> deterministically; faster fish (`fish_2`) usually didn't. **Now the claim is released from a single
> source:** `Feed2` no longer schedules anything, and `BaseFishPathState.UpdateFeedingFish` calls
> `FishFeeding.ReleaseFeedingClaim()` on the exact frame `feedingTimers[i]` hits 0. `isFeeding` and
> the feed window now share one clock, so they can never drift and the icon can never re-appear.
>
> **Also fixed for the classic `Feed()` path (double-feed / double size-stack):** `Feed()` used to
> *also* release `isFeeding` via its own love animation (`ShowLoveIcon()` with the default
> `releaseFeedingOnComplete: true`) — the exact same second-clock bug. Its love window
> (`0.75*FISH_FEED_TIME + LOVE_TIME` = 4.25s) is *longer* than the 3s feed window, so a single feed
> was fine, but whenever `feedingTimers` was **extended past 4.25s** by a repeated/overlapping feed
> (hold-to-feed, or FeedAll re-arming a fish already fed), the love clock dropped `isFeeding` while
> the fish was still held, and `UpdateFeedingFish`'s per-frame `Feed()` re-fired → `OnFed` twice → the
> fish was fed twice / got two size stacks (seen as "fish_1 fed twice"). `Feed()` now passes
> `releaseFeedingOnComplete: false` too, so — exactly like `Feed2` — `ReleaseFeedingClaim` is the
> single owner of the claim. Safe because `Feed()` is only ever called from `UpdateFeedingFish`, so
> `feedingTimers` always reaches 0 and the claim is always released.

## Notes / decisions

- A fish already mid-feed is excluded via `CanFishBeFed` (a pellet won't re-feed it), matching
  the original no-double-feed behavior.
- The pellet is dropped **ahead** of a chosen fish along its velocity so it swims into it; any
  feedable fish that reaches the pellet first eats it. `foodLifetime` covers the case where the
  group re-paths away before anyone reaches it.
- Feeding never touches save data — purely runtime, same as the original.

## Extending to premium ("feed many")

`OnFeedFish2` spawns exactly one pellet. For the premium tier, spawn N pellets (loop it, or add a
`FeedAllFish2` event / a count payload) — the eat/expire loop is already count-agnostic, so no other
change is needed. Gate the premium tier with `SubscriptionService.Current.AllowPremiumFeed`, the
same flag `FeedButton` already uses for double-tap / hold.
