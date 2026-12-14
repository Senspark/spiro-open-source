# FeedingScene

Read-only "look at your aquarium and feed it" screen. It reuses `Decor`'s spawn logic (pedestal,
fish, landscape for the currently active tank) but drops every editing feature — no drag-and-drop
item panel, no pedestal-position picker, no cheat panel, no slot counter. The only interactive
element is the `FeedButton`, which is unrelated wiring already handled independent of this script —
see `Assets/_Project/Scripts/Fish/FeedButton.cs` and `docs/fish_system.md` §5.5. For a **premium**
user a single tap emits `EventKey.FeedFish` (feeds one random fish) only once the double-tap window
(`DoubleTapWindow`, 0.3s) closes with no second tap — it is **not** fired immediately, because a
second tap turns the gesture into `EventKey.FeedAllFish` (feeds literally every fish at once), and
feeding-on-the-first-tap would then double-feed that fish (once here, again by FeedAllFish → two
feeds / two size stacks). This mirrors `FeedGestureHandler`'s deferral (see `docs/feed_fish2.md`).
A **non-premium** user has no double-tap, so their tap feeds immediately (`OnSingleClick`). Holding
past 0.35s repeats the feed-one-random-fish call once per second while held, locking the button 3s
after release; the double tap locks the button 3s. Only one of the three can fire per press (it
wires `IPointerDown`/`Up` via a runtime `EventTrigger` on the child `Button`, not `Button.onClick`).

`Assets/_Project/Scripts/UI/FeedingScene.cs`
`Assets/_Project/Resources/Prefabs/Scene/FeedingScene.prefab`

---

## How it works

- `FeedingScene.OnEnable()` (fires when the prefab root is activated by `ScenePrefabNavigator`, or
  during preload) mirrors `Decor`/`RandomFishTank`: it calls `GameplaySceneContext.EnterScene()`,
  resets `GameModeManager` to `GameMode.None`, calls `FishBoidManager.Instance.EnterScene()`, then
  `InitOnEnable()`. This logic used to live in a separate `EnableOrderFeeding` component but was
  folded directly into `FeedingScene` — see `docs/fish_system.md` §11.
- `FeedingScene.InitOnEnable()` emits `EventKey.ResetFishToBeginState`, then spawns pedestal, fish,
  and landscape one frame later (`Invoke(..., 0f)`, matching `Decor`'s timing) via
  `DecorSpawnService` — see `docs/decor_spawn_service.md`'s "who uses what" table, row
  `FeedingScene`.
- `SpawnPedestal`/`SpawnFish`/`SpawnLandscape` each independently read
  `MeditationManager.Instance.backgroundFishTank` — a computed property, not the previously-active
  tank at index 0 — because a premium subscriber can have up to 10 *active* fish tanks at once
  (`SubscriptionBenefits.MaxActiveFishTanks`) but only one of them is ever the *background* tank
  (`FishTank.isBackground`). `backgroundFishTank`'s fallback chain (no tank flagged
  `isBackground` → first active tank → first tank overall → `null` for a tank-less account)
  mirrors the existing inline logic in `MeditateController.GetCorrectBackgroundFishTank()`
  (`MeditateController.cs:825`), minus that method's `SetFishTankToDecor` side effect — persisting
  a pick as the player's saved decor selection is not appropriate for `FeedingScene`, a read-only
  viewing screen. `FeedingScene.SpawnPedestal` no-ops if `backgroundFishTank` is `null` (e.g. a
  tank-less account), instead of crashing; `SpawnFish`/`SpawnLandscape` fall back to id `-1`, which
  simply matches no fish/landscape and spawns nothing.
- `FeedingScene.OnDisable()` calls `PedestalManager.Instance.ClearPedestal()` (which also destroys
  the landscape instances parented under it), then `GameplaySceneContext.ExitScene()` and
  `FishBoidManager.Instance.LeaveScene()`.
- `FeedingScene.BackToAquarium()` emits `EventKey.ExitGame` and replays the background animation.
  It does not touch `MeditationManager.isDecor` or save landscape pedestal positions — those only
  matter for `Decor`'s editing flow, which `FeedingScene` never enters.

## Feeding size buff (persisted per fish)

Feeding a fish while `FeedingScene` is active grants it a "well fed" size buff. It is a
**subscription-only** perk and is **not tied to the food type**: any feed — normal food (`Feed()`)
or palate food (`Feed2()`) — grows the fish, as long as the user currently has the subscription
benefit.

The buff **persists** across leaving/re-entering `FeedingScene` and across app restarts: state is
saved to disk per fish id (never touches `FishData.fishSize`). Each stack is stored as an absolute
UTC expiry, so on return the size is recomputed from real elapsed time — a stack fed 5+ minutes ago
is already gone, one fed a minute ago still has ~4 minutes left. The buff is still only **applied /
visible inside `FeedingScene`** (other scenes spawn fish at their base size); it just isn't wiped
when you leave.

- The buff is granted via the shared `FishFeeding.OnFed` event. `FeedingScene` subscribes
  `FishFeeding.OnFed += OnFishFed` in `OnEnable` (and unsubscribes in `OnDisable`, so it is only
  wired while the scene is active). Both feed paths fire `OnFed` — ordinary `Feed()` (the
  `FeedRandomFish`/`FeedAllFish` boid path) and palate `Feed2()` (the food-on-path pellet path) —
  so both now grant a stack.
- `OnFishFed` gates on a live premium check (`SubscriptionService.HasBenefit()`) before calling
  `GrantFeedingSizeStack(fed)`. The check is required because single-pellet feeding and normal
  feeding are available to everyone, so reaching `OnFed` does not by itself imply a subscriber.
  `GrantFeedingSizeStack` resolves the fed fish's root node via
  `fed.GetComponentInParent<FishViewRenderer>()` (the `FishFeeding` component lives on a child
  `feeding` GameObject — see the fish prefabs under `Assets/_Project/Prefabs/Fish/*`),
  `AddComponent`s a `FishFeedingSizeStack` on that root the first time it's needed (never wired on
  the prefab itself, so this doesn't violate the no-prefab-edits rule) and calls `TryAddStack()`.
- **Authoritative state lives in `FishFeedingBuffStore` (disk-backed), not on the component.** The
  store wraps `FishFeedingBuffSaveData` (`fish_feeding_buff.sav`, a `Dictionary<int fishId,
  List<long> expiryUnixMs>`) via `SaveManager`. Up to 3 stacks per fish, each an absolute UTC expiry
  5 minutes out; expired entries are pruned on read. Grants mark the category dirty (`SaveManager.Save`,
  no explicit `Flush`) so the shared write-behind persists it on app pause/quit — per-feed feeding
  doesn't thrash the disk. There is **no clock-tamper protection** (moving the device clock changes
  the buff — accepted for a cosmetic perk).
- `Assets/_Project/Scripts/Fish/FishFeedingSizeStack.cs` is now just the in-scene **view** of that
  store for one fish: on `Start` (respawn) and on a 1s poll it reads the store's active stack count
  (keyed by `FishViewRenderer.GetFishId()`) and bakes `transform.localScale` to match — multiplying
  by `1.1` per active stack (`110% → 121% → 133%`) and dividing back as stacks expire in real time.
  `TryAddStack()` calls `FishFeedingBuffStore.AddStack`.
- **Feeding while already at 3 stacks does not grow the fish further, but is not ignored:** the store
  refreshes the *oldest* stack's expiry (the one closest to expiring) back to a full 5 minutes, so
  the buff window always tracks the **3 most recent feeds**. The feed animation plays either way,
  driven separately by `FishFeeding`.
- **Restore on entry:** `FeedingScene.SpawnFish` calls `RestoreFeedingBuffs()` after spawning — it
  first `RemoveOrphans` (drops store entries for fish the player no longer owns, per
  `MeditationManager.listFishes`), then adds a `FishFeedingSizeStack` to each spawned fish whose
  store count is `> 0`, which re-applies the size. Fish id reaches the view via
  `FishRendererData.id` → `FishBoidManager.AddFishToLayer` → `FishViewRenderer.SetFishId` →
  `IFishView.GetFishId()`.
- **Tap ("hello") hitbox scales with the buff.** The tap-a-fish gesture in
  `FishBoidManager.TryHelloFishAtPoint` used a fixed `fishTapHitRadius`, so once a fed fish grew it
  became tappable only near its (old, smaller) centre — tapping the enlarged body missed and no
  greeting bubble appeared. The hit test now multiplies the radius per fish by
  `IFishView.GetTapHitScale()`, which returns `FishFeedingSizeStack.CurrentMultiplier`
  (`1.1^stacks`, `1` when unbuffed — the *relative* buff factor, so a non-unit base prefab scale
  never inflates the hitbox). The hitbox therefore grows in step with the fish's on-screen size.
  When a tap lands on two overlapping fish, it picks the **front-most** one — the highest
  `IFishView.GetSortingOrder()` (an active child renderer's `sortingOrder`, which `FishBandController`
  assigns as a unique incrementing block per fish) — breaking exact ties by nearest centre.
- **Cheat:** the "Cheat in game" → **Reset Fish Size** cheat
  (`CheatManagerApp`, id `reset_fish_size`) clears the whole buff store
  (`FishFeedingBuffStore.ClearAll()`) and calls `FishFeedingSizeStack.ResetToBase()` on every
  on-screen fish, returning them to their base size immediately.
- Leaving `FeedingScene` destroys every fish node (`FishBoidManager.LeaveScene()` →
  `RemoveOldFishes()`), taking the dynamically-added `FishFeedingSizeStack` with it — so the buff is
  never *visible* outside `FeedingScene` (other scenes respawn fish at `FishData.fishSize` with no
  stack component). The buff *data* survives in `FishFeedingBuffStore` and is re-applied only on the
  next `FeedingScene` entry, so nothing leaks into `HomeScene` etc.

## Editor wiring still needed

The prefab (`FeedingScene.prefab`) was copied from `DecorScene.prefab`'s minimal subtree and
already has `DropFishPoint`, `DecorLandscapeController`, `FeedButton`, and `BackButton` GameObjects,
but per this project's rule against editing `.prefab` files directly, the following must be wired
in the Unity Editor:

1. Add a `FeedingScene` component to the prefab root (or wherever makes sense). It needs no other
   component alongside it — `OnEnable`/`OnDisable` bootstrap logic now lives directly on
   `FeedingScene`.
2. `BackButton`'s `OnClick` currently has a stale, unbound call to `Decor.BackToAquarium` (copied
   from `DecorScene.prefab`, target object is empty). Rebind its target to the new `FeedingScene`
   component — the method name `BackToAquarium` already matches.
3. No other Inspector fields are required — `FeedingScene` has no `[SerializeField]`s.
4. Register `"FeedingScene"` with `ScenePrefabNavigator` / add a `GameNavigationService` entry
   point (e.g. a `GoToFeeding()` method) when wiring up how players reach this screen; none exists
   yet.
