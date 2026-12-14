# Fish System — Quick Reference

Keep this file short. Update it whenever a state, path rule, or flip rule changes.

---

## 1. What the system is

A **path-following schooling fish simulation** running on plain `Vector2` data.
For each fish **type** there is one `FishPathController` (a "layer") that:

1. Owns flat arrays of fish (`FishPathContext.positions / velocities / fishViews`).
2. Runs a state machine (`FishPathStateManager`) every frame.
3. The active state moves fish along bezier paths, then pushes `FishViewData` to each `FishViewRenderer` for smooth interpolated rendering.

**Separation of concerns:** path logic never touches Unity nodes; `FishViewRenderer` never does physics.

```
FishBoidManager  (MonoBehaviour, persistent singleton — FishBoidManager.Instance)
  └── for each FishBoidSetting2 (= fish type)
        └── FishPathController  (implements IFishBoidController)
              ├── FishPathContext   (positions, velocities, offsets, circleAngles)
              └── FishPathStateManager
                    └── active IFishPathState  (one per FishState enum value)
```

All new files are in `Assets/_Project/Scripts/FishPathSystem/`.

---

## 2. Boundaries

| Name | Description | Source |
|---|---|---|
| `SafeBounds` | Visible screen area — fish are "on screen" when inside | `CameraBounds.HalfWidth/Height * 2` |
| `MovementBounds` | Expanded outer area (1.4× SafeBounds) — fish clamp here | `SafeBounds * 1.4` |
| Padding zone | Ring between SafeBounds and MovementBounds — all path destinations land here | Computed |

---

## 3. Path-following (NORMAL state core)

1. A shared quadratic Bézier path runs from the group's current center to a **random point in the padding zone** on one of the four edges.
2. Each frame `pathDist += maxSpeed * speedMul * dt`; the group center is sampled at `t = pathDist / pathLen`.
3. Each fish sits at `groupCenter + localToWorld(formationOffset[i], travelDir)` (V-formation behind the leader). *Free (dropped-in) fish are excluded from this — they follow their own solo path.*
4. `ApplySeparation` gently pushes overlapping fish apart.
5. **Re-path trigger**: when ALL *formation* fish are fully outside `SafeBounds` **and** `pathDist > 25%`, the opposite padding edge is chosen and a new bezier is generated. Fish never re-path while visible. If the path overshoots its end before the group clears the screen, the group center **glides** along the last heading (virtual center is **not clamped to MovementBounds** — individual fish positions are still clamped separately). This allows trailing fish to advance to the edge and exit SafeBounds. When re-pathing, the virtual center is snapped to `GetAveragePosition()` so the new bezier starts from actual fish positions. A hard cap (`MAX_PATH_PROGRESS_FRACTION = 2`) forces re-path if the group stalls.

Formation offsets are in path-local space (X = along travel, Y = perpendicular) and **shuffled only on re-path** (off-screen). On-screen state transitions (TARGET / HOME entry) use `ExtendFormationOffsets`, which keeps existing fish at their current slots and only fills new ones.

> A swipe gesture can temporarily scale a matching layer's tick (`dt`), speeding up groups already swimming toward the swipe direction — see **`docs/fish_gestures.md`**.

---

## 4. States

| State | Behavior |
|---|---|
| `BEGIN` | Waits in `Update` until the first fish is added (controller is empty at construction), then → `NORMAL`. This ensures the path anchors at real spawn positions, not (0,0). |
| `NORMAL` | Core path-following (see §3); on Enter redirects to current GameMode state |
| `CALM / SLEEP / MOVE / SPORT / RELAX / MANUAL` | Same as NORMAL. `speedMul` is **re-read live from `GameModeManager.CurrentFish.speed` every frame** in `Update()`, so AutoPlay mode-changes take effect immediately without a path reset. The path is preserved on state entry if `ctx.hasPath` is set. |
| `FOCUS` | NORMAL with tighter formation (`groupSpread × 0.5`) |
| `TARGET` | Tap-to-target: when user taps the screen, groups that face the tap direction move there as a school; groups that would need to flip are silently ignored (facing gate in `TargetPathState.Enter()`). Fish move along a **straight-line** path (curvature = 0) at `speedMul = 1.8f`. **Mid-flight lock**: `canChange = false` from the moment a valid target is accepted until the exit-blend completes — new taps are fully ignored. Direction transition is smoothed via `smoothedTravelDir` (`DIR_SMOOTH_SPEED = 2`), which also drives `groupFlipState` to prevent mid-turn snap-flips. **Mode change cancels**: if the game mode changes mid-flight, TARGET exits to NORMAL and the path is preserved. On arrival, a zero-curvature exit bezier is built straight along `entryChordDir` so the fish continue in the same heading. Fish remain in TARGET for `EXIT_BLEND_DURATION = 0.5 s` with speed ramping back to the game-mode speed before handing off to NORMAL. |
| `HOME` | Fish swim to a fixed home point at `speedMul = 1.8f` (boosted like TARGET), circle it for `HOME_STAY_DURATION = 16 s`, then rejoin the formation. Entry is gated by the same whole-group facing gate as TARGET (`GroupFacesDirection`) — groups facing away are silently ignored. While in HOME (`canChange = false`), TARGET commands are ignored; game-mode changes cancel to NORMAL immediately. **Per-fish arrival**: each fish individually leaves the formation (tracked by `fishDetached[i]`) when its own distance to `homeTarget` drops below `PER_FISH_ARRIVE_DIST = 2.5f` — the leader detaches first, rear fish last. After detaching, a fish drifts independently toward homeTarget; when within `CIRCLE_RADIUS` it locks onto the orbit by angle from its current direction (no teleport). The stay timer starts when the *last* fish leaves formation. On exit, `PrepareExitPath` builds a straight exit bezier from the average orbit tangent so NORMAL inherits a no-flip heading and fish rejoin formation immediately. |
| `AUTO_PLAY` | Resolves `EffectiveMode`, calls `SetFishState`, changes to resolved state. |

**Feeding is not a layer-level state anymore** — see §4a below. `FishState.FEEDING` still
exists in the enum (unused) but nothing ever transitions a layer's FSM into it.

---

## 4a. Feeding — a per-fish overlay, not a layer state

Feeding used to be implemented as a 13th layer-wide FSM state (`FeedingPathState`): feeding even
one fish forced the *entire layer's* `current` state to `FEEDING` and set `canChange = false` for
the whole layer for the ~3s feed duration, blocking TARGET/HOME/anything else for every fish in
that layer even though only one was actually held.

Feeding is now implemented the same way dropped-in free fish already work (§5) — a per-fish
overlay that sits **on top of** whatever layer state is active, instead of replacing it:

- `FishPathContext.feedingTimers: List<float>` — one entry per fish, index-aligned with every
  other per-fish list. `<= 0` = not being fed; `> 0` = seconds remaining. Kept in lockstep by
  `FishPathController`'s constructor, `AddFish`, `RemoveFish`, and `ClearAllFish` exactly like
  `freePaths`/`circleAngles`.
- `BaseFishPathState.UpdateFeedingFish(int i, float dt)` — called at the very top of the
  per-fish loop in `NormalPathState`, `TargetPathState`, and `HomePathState` (checked **before**
  `UpdateFreeFish`, so a free/dropped-in fish that gets fed pauses and eats instead of continuing
  its solo bezier). While the timer is still positive it holds the fish at zero velocity and
  plays the feed animation (`view.GetFishFeeding().Feed()`), same as before. On the exact frame
  the timer expires it also calls `view.GetFishFeeding().ReleaseFeedingClaim()`, so the pellet
  feed's `isFeeding` lock (set by `Feed2`) is released by the **same clock** that gates `Feed()` —
  this is the fix for the fish_6 food-icon bug where a separately-timed DOTween release could drop
  the lock while `feedingTimers[i]` was still `> 0`, letting the per-frame `Feed()` re-show the food
  icon (see `docs/feed_fish2.md`). On that same expiry frame it re-derives `groupOffset[i]` from the fish's real current position
  relative to `ctx.pathGroupCenter`/`ctx.pathTravelDir` — because the group's shared bezier kept
  advancing the whole time this fish sat still, its old fixed offset would otherwise evaluate far
  ahead of where it actually is (a one-frame teleport) the instant it falls into the ordinary
  formation-follow branch immediately afterward, in that same frame. It then returns `false` (not
  `true`) on that expiry frame specifically, so the fish resumes motion immediately instead of
  sitting frozen for one wasted extra frame.
- `NormalPathState`/`TargetPathState`/`CalmPathState`/`SleepPathState`/`MovePathState`/
  `FocusPathState`/`SportPathState`/`ManualPathState`/`RelaxPathState` (the last seven inherit
  `NormalPathState.Update()` unmodified) never see their `current` state change because of a
  feed — the layer keeps running exactly the state it was already in the whole time, and every
  other fish in that layer keeps swimming/schooling/responding to TARGET/HOME taps normally.
- **HOME needs one extra rule**: a fish that gets fed while still `!fishDetached[i]` (still
  traveling toward home, hasn't started orbiting yet) must still count toward `anyStillGoing` for
  that frame — otherwise the group can conclude "everyone has arrived" while this fish is frozen
  mid-swim, which stops `AdvanceGroupPath` and permanently freezes `pathGroupCenter`, marooning
  the fish near its feed spot once released instead of letting it reach home. An
  already-**detached** (orbiting) fish that gets fed needs no special handling — pausing its
  orbit for the hold and resuming after is correct as-is.
- `IFishBoidController.CanFishBeFed(int fishIndex)` replaces the old whole-layer
  `CanBeFeeding()` gate — a specific fish is feedable iff its own timer is `<= 0`, regardless of
  whether other fish in the same layer are mid-feed or the layer is mid-TARGET/HOME.
- `GetAveragePosition()`, `GetAverageVelocity()`, and `AllFishOutsideSafeBounds()` all exclude
  actively-fed fish (`IsBeingFed(i)`) the same way they already excluded free fish — otherwise a
  frozen fish's stale position would pollute group-average math every frame for the whole hold
  (this matters now specifically because NORMAL/TARGET/HOME keep running their normal per-frame
  logic around a held fish, unlike the old design where FEEDING was a total side-excursion).

### Silent hold (freeze without eating) — `HoldFishAt`

The same overlay doubles as a generic "freeze one fish in place" primitive with **no eating
visual**, used by the tap-a-fish "say hello" gesture (see `docs/fish_gestures.md`):

- `ctx.feedShowAnim: List<bool>` is index-aligned with `feedingTimers` (kept in lockstep at every
  add/remove/clear site in `FishPathController`). `true` (default) = the hold plays
  `FishFeeding.Feed()` (food icon + eat anim); `false` = a silent hold.
- `IFishBoidController.HoldFishAt(int fishIndex, float duration)` sets that fish's `feedingTimers`
  like feeding but flips `feedShowAnim` to `false`. Because it reuses `feedingTimers`,
  `CanFishBeFed` still gates it and everything above (group-average exclusion, HOME arrival rule,
  the expiry `groupOffset` re-derive) applies unchanged — it is the exact same zero-velocity hold.
- In `UpdateFeedingFish`, while `feedShowAnim[i] == false` the `Feed()` call is simply skipped — the
  fish freezes with no eating visual. On expiry a silent hold resets its flag back to `true` and
  skips `ReleaseFeedingClaim()` (it never claimed). `StartFeedingFishesAt` sets `feedShowAnim = true`,
  so a real feed always shows the eat anim regardless of a prior silent hold on that slot.
- The greeting icon is **not** driven from here. `FishFeeding.SayHello(duration)` is fired **once**,
  in real time, at tap (`FishBoidManager.TryHelloFishAtPoint`) — decoupled from this speed-scaled
  per-frame clock. Driving it from `UpdateFeedingFish` was wrong: the hold timer counts down in the
  sim's scaled `dt` while DOTween runs in real time, so the self-timed icon would finish early, drop
  its guard, and get re-triggered every frame (the icon popping 2–3 times).

---

## 5. Free (dropped-in) fish

When a fish is placed by the user directly onto the decor scene (explicit drop, e.g. via `DecorItemController.EmitDropIn`), it is registered as a **free swimmer** in `FreeFishPath`. While free, the fish:

- Follows an independent solo bezier (opposite-edge re-path when it leaves `SafeBounds`)
- Is **excluded** from the school formation and never snaps to `center + formationOffset`
- Is excluded from `GetAveragePosition`, `GetAverageVelocity`, and `AllFishOutsideSafeBounds` — the group's path is unaffected
- **Is still eligible to be fed** — the feeding overlay (§4a) is checked *before* `UpdateFreeFish` in every state's per-fish loop, so a free fish that gets fed is held at zero velocity and plays the feed animation exactly like a formation fish, instead of continuing along its free bezier while "eating". Its `FreeFishPath` (`ctx.freePaths[i]`) is left untouched during the hold, so once feeding ends it just resumes that same solo path via the normal `UpdateFreeFish` call right after.
- **Never joins the formation.** Once the fish's current free-swim leg finishes (`allOut || stalled` in `UpdateFreeFish`), it always picks a fresh random opposite-edge leg and keeps free-swimming — a dropped-in fish stays a solo swimmer (red debug bezier) for as long as it exists on the layer, regardless of whether a shared group path (`ctx.hasPath`) exists. There is no formation-slot catch-up/settle step and no code path that clears `ctx.freePaths[i]` back to `null`; the only ways a fish's `freePaths` entry becomes non-free are the ones set at creation time in `FishPathController.AddFish` (i.e. it was never marked as a drop-in in the first place).

`FishPathController.AddFish` receives `isDropIn: true` from `FishBoidManager.AddFishToLayer` when `position.HasValue` (the user-provided drop position). Cluster-spawned fish (position not provided) are always formation fish (`isDropIn: false`).

---

## 5.5 Scene-wide feeding pool (FishBoidManager.FeedRandomFish)

Feeding is triggered scene-wide (`EventKey.FeedFish` → `FishBoidManager.FeedRandomFish`), not
per-layer, and must not repeat a fish until every fish in the scene — across **all** layers/groups,
not just one — has been fed once:

- `FeedRandomFish` builds a flat pool of every fish across every layer, filtered per-fish by
  `controller.CanFishBeFed(f)` (§4a) — a layer is never excluded wholesale anymore, so a layer
  with 5 fish where 1 is already mid-feed still offers its other 4 as candidates. The pool is
  further filtered against `fedFishThisCycle` (a `HashSet<IFishView>`, tracked by view identity
  so it survives index shifts from adds/removes). One fish is picked at random from what's left
  and marked fed.
- When the filtered pool is empty (every eligible fish has been fed this cycle), the set is
  cleared and the full pool is used — the cycle restarts.
- The manager then calls `controller.StartFeedingFishAt(fishIndex, feedingDuration)`, which sets
  `ctx.feedingTimers[fishIndex]` directly — no FSM/`ChangeState` call involved at all.
- `fedFishThisCycle` is cleared in both `EnterScene()` and `LeaveScene()`, so leaving (or
  re-entering) any scene that owns the shared `FishBoidManager` — including `FeedingScene` —
  resets the cycle.

**`FishBoidManager.FeedAllFish`** (`EventKey.FeedAllFish`) feeds literally every fish in every
layer at the same time: it first clears `fedFishThisCycle` (resetting the no-repeat pool), then
for every layer, calls `controller.StartFeedingFishesAt(allIndices, feedingDuration)` with
**every** fish index in that layer, setting each one's `ctx.feedingTimers` entry independently —
every fed fish is held in place and plays its feeding animation simultaneously, same as before,
just without any layer-FSM involvement.

**Feed-all and a single feed resolve identically once each fish's timer expires** — there is no
separate "feed-all" branch or catch-up/sprint phase for either case. `UpdateFeedingFish` (§4a),
for each fed fish about to be released, first re-derives its `groupOffset` from its actual current
position (`PathGenerator.WorldToLocal(pos - pathGroupCenter, pathTravelDir)`) — because
`pathGroupCenter` kept advancing for the rest of the group the whole time this fish sat still and
its *old* offset would otherwise evaluate far ahead of its real position — then falls straight
into the ordinary "non-fed fish" formation-follow branch that same frame, landing on
`ctx.pathGroupCenter + groupOffset` on the **same shared bezier that was already in progress before
feeding started** — `ctx.pathP0/P1/P2` are never touched by feeding at all; only
`ctx.pathDist`/`ctx.pathGroupCenter` keep advancing along that unchanged curve throughout the hold
(see the "Advance the shared path" block, which runs every frame regardless of how many fish are
held). Because the offset was just re-derived from its real position, this lands the fish back
where it actually is instead of snapping it forward, and because feeding never builds a new
path/direction, the sprite can never flip because of feeding either — the only thing that changes
is where along the *existing* path the group has reached. This applies uniformly whether one fish
was fed or the whole layer.

**`FeedButton`** (`Assets/_Project/Scripts/Fish/FeedButton.cs`) drives both events from one
button: a tap emits `FeedFish` (one random fish) immediately on release — it does not wait out
the double-tap window, so a single tap never feels delayed; only the button *lock*
(`FishConfig.COUNT_DOWN`) is deferred until that window closes with no second tap. Holding past
0.35s repeats `FeedFish` once per second for as long as the button is held (locks 3s after
release). A second tap inside the window instead emits `FeedAllFish` (feeds literally every fish,
a superset of the one already fed by the first tap, so nothing is double-spent) and locks the
button for 3s. Only one of the three resolutions can fire per press — see
`docs/feeding_scene.md`.

---

## 6. Whole-group facing gate (TARGET / HOME)

`BaseFishPathState.GroupFacesDirection` is a **strict horizontal half-plane check** — there is no tolerance band. A target is accepted only if it lies on the same side of the group (`x >= 0` vs `x < 0` relative to the group's average position) as the group is currently drawn facing. Anything on the opposite side is silently rejected, so the group can never be sent "moonwalking" toward a target behind it, nor later snap-flip mid-flight to face one.

- **Vertical exception**: if `toTarget` is within `FishPathConfig.FACING_GATE_VERTICAL_EPSILON` (≈1.1°) of straight up/down, the target imposes no horizontal preference and is always accepted.
- **Facing source**: `GroupIsFacingLeft()` reads the *actual* sprite flip state (`IFishView.IsFacingLeft()`) of each formation fish (free/dropped-in fish excluded) and majority-votes. This is robust when the school's movement heading is near-vertical and the velocity x-sign is noisy. Falls back to `avgVelocity.x` (when moving ≥ 15% of maxSpeed) or `ctx.pathTravelDir.x` only if there are no formation views yet or the vote ties.

Horizontal facing itself is never changed by the gate or by TARGET/HOME — it only changes via the NORMAL edge-exit re-path (a fish that leaves the visible area and re-enters from the opposite edge may come back facing the other way). This is intentional and unaffected by the gate.

For tap-to-target specifically: `SetTargetForAllFish` broadcasts to all layers; each layer's `TargetPathState.Enter()` independently applies the facing gate, so only layers already pointed toward the tap respond.

---

## 7. Pedestal repulsion (midground band)

`FishBoidManager.ApplyMidgroundRepulsion` modifies `ctx.velocities[i]` after each `UpdateDt` call. `FishPathController.UpdateDt` detects the external velocity delta at the start of the next frame and applies it as a position nudge (`positions[i] += delta * dt`) so pedestals still deflect fish without any change to `FishBoidManager`.

---

## 8. Rendering

`FishViewRenderer` receives `FishViewData` each frame:
- **position**: lerped toward `targetPosition` at `smoothFactor`
- **rotation**: clamped ±50°, hysteresis flip bands at 15° (solo) / 25° (flock)
- **forceFlip**: when set by the path state (group fish only), overrides per-fish flip hysteresis so the whole school shares one flip decision. `NormalPathState`, `TargetPathState`, and `HomePathState`'s formation-follow branch each track a `groupFlipState` (25° hysteresis on travel direction) and pass it to all formation fish whenever the group has more than one member. Since feeding is now a per-fish overlay (§4a) that never changes which layer state is active, a fed fish's groupmates keep getting `forceFlip` from whichever state was already running the whole time — there's no separate feeding-specific flip tracking to keep in sync anymore, and no handoff-time flip risk (see the old, now-superseded, pitfalls-table rows in §12 that this replaced).
- **`IFishView.IsDebugEnabled()`**: exposes the `FishViewRenderer.isDebug` inspector checkbox to path-state code — enable per-fish in the Inspector to diagnose a specific fish's movement without flooding the log for the whole tank.
- **freeRotation**: set `true` during HOME circling — unclamped sprite rotation
- **animation speed**: `FishAnimation` (on the animated fish's `SkeletonAnimation`) independently polls `GameModeManager.Instance.CurrentFish.speed` every frame and assigns it directly to Spine `skeleton.timeScale` — same pattern as `NormalLoopAnimation` for landscapes (`Assets/Cocos/Scripts/Aquarium/CustomAnimation/NormalLoopAnimation.cs`), but applied in every game mode, not just Manual, since `GameModeManager` already computes a per-mode fish speed multiplier. No velocity plumbing from `FishViewRenderer` is involved — the old `SetVelocity`/`MoveFast` clip-switching mechanism was removed as dead code.

---

## 9. Key tuning

| Constant | Location | Default | Effect |
|---|---|---|---|
| `DEFAULT_CURVATURE` | `FishPathConfig` | `1.5` | Max perpendicular bezier offset (world units) |
| `MIN_PATH_PROGRESS_FRACTION` | `FishPathConfig` | `0.25` | Minimum path fraction before off-screen re-path is allowed |
| `MAX_PATH_PROGRESS_FRACTION` | `FishPathConfig` | `2.0` | Hard cap: force re-path even if group hasn't fully cleared screen |
| `groupSpread` | `FishPathParameters` | `perceptionRadius × 0.5` from `FishBoidSetting2` | Fish spread in formation |
| `separationRadius` | `FishPathParameters` | from `FishBoidSetting2` | Min fish-to-fish distance |
| `maxSpeed` | `FishPathParameters` | from `FishBoidSetting2` | Top speed (world units/s) |
| `SIN_SPEED / SIN_AMPLITUDE / SIN_FREQUENCY` | `FishPathConfig` | `0.8 / 0.5 / 0.7` | Archived sin-wave shape (used by `RelaxSinPathState`, not active) |
| `CIRCLE_RADIUS / CIRCLE_SPEED` | `FishPathConfig` | `1.5 / 1.0` | HOME orbit size and speed |

---

## 10. Spawn clustering

On first open, fish of the same species spawn in a tight cluster at a random safe-zone
location so they look like a group from frame 1:

- The **first fish** of a layer picks a random anchor across the full safe zone
  (`safe.width * spawnRadiusMultiplier`; default multiplier 0.5 ⇒ ±half-width = full
  visible range). Different species layers pick independent anchors, so multiple species
  appear at different locations.
- Each **subsequent fish** of the same layer spawns within `BASE_SPREAD` radius of the
  group centroid so they start together.
- The explicit drop-in (cheat / add-one-fish with a given position) is unchanged.
- `BeginPathState` **waits in Update** until the first fish is present, then transitions
  to `NORMAL`. This prevents `InitNewPath` from anchoring at (0,0) before any fish exist
  and allows the path to start at the real clustered spawn positions.
- `ClearAllFish` (called by `RemoveOldFishes` on scene re-open) resets `ctx.hasPath` and
  `ctx.pathDist` so a re-spawned group always builds a fresh path.
- `FishViewRenderer.SetStartRotation` applies the per-fish spawn rotation/flip
  **synchronously** (not deferred a frame) so it can't land after — and stomp — a group
  flip decision made by `NormalPathState` on a later frame. See §10a.

### 10a. Warm-up on scene open (no visible settle)

Without warm-up, the first several *rendered* frames after a spawn call show fish popping
into their cluster, then flipping/rotating/re-grouping as BEGIN → NORMAL spins up and the
position/rotation/flip lerps converge — because Unity only yields render control at a
coroutine `yield return` or at the end of the current `Update`/`Invoke` callback, this
settling used to happen live on-screen.

Every screen that does an initial batch spawn calls `FishBoidManager.WarmUpSimulation()`
**right after** spawning all fish (and after emitting `ResetFishToBeginState`), so the sim
converges before that frame renders:

- `MeditateController.SpawnFish()` (meditation screen)
- `Decor.SpawnFish()` (aquarium decor screen)
- `RandomFishTank.DoRandomFishTank()` (random-tank preview screen)

Single drop-in spawns (`fishBoidManager.SpawnFish(name, renderer, spawnPoint)` from cheat
panels / `DecorItemController` drop-in, which tween the fish in from above with `DOTween`)
are intentionally animated and are **not** warmed up.

- `WarmUpSimulation(frames = 40, dt = 1/60)` runs `frames` fixed-dt ticks of the same loop
  as `FishBoidManager.Update()` (`layerInfo.controller.UpdateDt(...)` then
  `ApplyMidgroundRepulsion`), skipping only `FishBandRerollManager.Tick` (z-band assignment
  already happened per-fish in `AttachBandController` during spawn; rerolling here would be
  pointless and could reshuffle bands before the player ever sees them).
- This drives BEGIN → NORMAL → several path-follow ticks synchronously, so
  `smoothedTravelDir`, `groupFlipState`, position lerp, rotation lerp, and the flip-scale
  lerp (`FLIP_SMOOTH_FACTOR = 0.1`, so error after n ticks ≈ `0.9^n`; `0.9^40 ≈ 1.5%`) are
  all converged by the time the frame renders.
- 40 ticks ≈ 0.67 s of simulated swim — comfortably under `MAX_PATH_PROGRESS_FRACTION = 2`,
  so warm-up never triggers a spurious re-path.
- Because `SetStartRotation` is now synchronous (§10), the pose it sets is the *starting*
  pose warm-up converges from, instead of a delayed overwrite arriving after warm-up/first
  render.

## 11. Setup (no prefab changes needed)

- `FishViewRenderer` stays on all fish prefabs unchanged — no new component required.
- `FishBoidManager` is a **single persistent singleton** created once at boot by
  `LoadingSceneManager.SetupFishBoidManager()` (`new GameObject("FishBoidManager") +
  AddComponent<FishBoidManager>()`, `DontDestroyOnLoad` in its own `Awake()`), shared by
  `DecorScene`, `MeditateScene`, `RandomFishTankScene`, and `FeedingScene` instead of each scene
  embedding its own copy. Consumers access it via `FishBoidManager.Instance` — no Inspector wiring.
- **Per-scene lifecycle** is driven explicitly by each scene's own `OnEnable`/`OnDisable`
  (`Decor`, `MeditateController`, `RandomFishTank`, `FeedingScene`) — not by the manager's own
  Unity `OnEnable`/`OnDisable` (the manager's GameObject is never disabled). This used to be
  split out into separate per-scene `EnableOrder*` components; that indirection was removed and
  the calls now live directly in each scene manager:
  - `EnterScene()` — clears any leftover fish from the previous scene, re-subscribes
    `EventManager` events (`FeedFish`, `MoveToHome`), resets the scene-wide feeding cycle
    (§5.5), and re-`Init()`s this scene's layers.
    Called from `Decor/MeditateController/RandomFishTank/FeedingScene.OnEnable`.
  - `LeaveScene()` — unsubscribes events, clears all fish, and resets the scene-wide feeding
    cycle (§5.5), then the manager goes idle (its `Update()` early-returns) until the next
    `EnterScene()`. Called from `Decor/MeditateController/RandomFishTank/FeedingScene.OnDisable`.
- Fish prefabs and `FishBoidSetting2` asset references are unchanged.
- To tune feel: adjust `DEFAULT_CURVATURE` in `FishPathConfig.cs` or `BASE_SPREAD` /
  `BASE_SEPARATION` / `BASE_SPEED` in `FishPathConfig.cs`.

---

## 12. Common pitfalls

| Symptom | Cause | Fix |
|---|---|---|
| Fish never re-path | Path end point inside SafeBounds | Check `MovementBounds > SafeBounds`; ensure padding ring exists |
| Fish flip on TARGET | Group velocity dot < 0 threshold | Facing gate filtering working correctly — expected behavior |
| Fish overlap tightly | `separationRadius` too small | Increase `separationRadius` in `FishBoidSetting2` |
| RELAX looks same as NORMAL | Intentional — RELAX is now a plain bezier state; restore `RelaxSinPathState` if sin-wave behavior is needed |
| All species groups appear at screen center | Path initialized before first fish added | Fixed: BEGIN waits in Update; ClearAllFish resets hasPath |
| Fish jump/teleport on mode change | StartPathState rebuilt path every Enter | Fixed: path preserved if ctx.hasPath && offsets match fish count |
| Fish gather toward center on switching to Relax | Old gathering phase | N/A — RELAX now uses normal bezier path like CALM/SLEEP |
| Fish freeze after target/home tap (facing gate reject) | canChange=false blocked NORMAL fallback | Fixed: set canChange=true before each early-return changeState(NORMAL) call |
| Fish facing away from tap still respond (flip and swim there) | Gate used dot-product only; fish moving mostly vertically could pass dot check even when target would trigger a horizontal flip | Fixed: gate now checks sprite-flip hysteresis thresholds (±25° from 90°) BEFORE the dot check; nearly-stationary fallback uses pathTravelDir instead of always-pass. **Superseded** — see next row. |
| Group facing right still accepted top-left/bottom-left targets (moonwalk or mid-flight snap-flip) | The ±25°/hemisphere gate had a 90°–115° gap where `wouldFlip` didn't trigger yet the dot-product hemisphere check still passed, so wrong-side targets slipped through | Fixed: `GroupFacesDirection` now does a strict horizontal half-plane check (no tolerance band) against `GroupIsFacingLeft()` (real sprite flip state, majority-voted), with only near-vertical targets (`FACING_GATE_VERTICAL_EPSILON`) exempt |
| Rotation snaps immediately when entering TARGET | pathTravelDir jumped to new direction at Enter(); groupFlipState could change in first Update frame | Fixed: smoothedTravelDir lerps from entry direction toward pathTravelDir (DIR_SMOOTH_SPEED=2, slower); groupFlipState and rotation are based on smoothedTravelDir |
| New tap interrupts fish already mid-flight to a target | FishPathStateManager.ChangeState re-entered TARGET directly without calling CanChangeState when current==target | Fixed: re-entry now checks current.CanChangeState(newState) first; canChange=false blocks all new taps from entry through exit-blend completion |
| Fish flip or snap after reaching target and exiting to NORMAL | Exit bezier had curvature so its tangent differed from entryChordDir; NORMAL saw an angle jump | Fixed: both the approach path and exit bezier use curvature = 0, so pathTravelDir stays on the chord direction throughout; EXIT_BLEND_DURATION gives smoothedTravelDir time to align before handoff |
| Whole group jumps when entering TARGET or HOME | GenerateFormationOffsets reshuffled all slots on entry | Fixed: ExtendFormationOffsets preserves existing slots, only fills new ones |
| Fish teleport at screen edge during re-path | pathGroupCenter snapped to pathP2 on re-path | Fixed: removed snap; group glides along heading until AllFishOutsideSafeBounds |
| Fish re-paths while still partially on screen | `progressFraction >= 1f` triggered re-path | Fixed: re-path only triggers on AllFishOutsideSafeBounds check (with MAX_PATH cap) |
| Dropped fish teleports into school formation | AddFish always pulled fish into center+offset | Fixed: drop-in fish registered as FreeFishPath, swims independently, and never joins the formation at all — it keeps taking fresh free-swim legs for as long as it exists on the layer, so there is no join/teleport moment to guard against — see §5 |
| AutoPlay fish re-paths at SafeBounds edge instead of outside it | `MeditateController.OnEffectiveModeChanged` emitted `ResetFishToBeginState` on music/time change, rebuilding path from current (edge) position | Fixed: removed reset emission; `speedMul` is read live in `NormalPathState.Update()` each frame |
| Fish stuck in FEEDING forever, no feeding animation, blocks all future state changes on that layer | `PickFedFish` excludes free/dropped-in fish; if a layer has zero non-free fish when feed is triggered, `feedingFish` is never set and `canChange` stays false forever (no exit path existed) | **Superseded** — feeding is no longer a layer-wide FSM state at all (§4a), so this whole failure class (a stuck layer-wide lock) is structurally impossible now: `ctx.feedingTimers[i]` is a plain per-fish countdown with no lock semantics, and a layer with zero feedable fish simply yields zero feed candidates in `FishBoidManager.FeedRandomFish` rather than ever entering a stuck state |
| Fish visibly spawn, group, and flip fast on scene open before settling into normal swimming | `SetStartRotation` deferred its flip a frame via `UniTask.DelayFrame(1)`, landing after NORMAL's group flip and overwriting it; and the BEGIN→NORMAL spin-up plus position/rotation/flip lerps played out live over the first rendered frames | Fixed: `SetStartRotation` applies synchronously; every initial batch-spawn site (`MeditateController.SpawnFish`, `Decor.SpawnFish`, `RandomFishTank.DoRandomFishTank`) calls `FishBoidManager.WarmUpSimulation()` after spawning so everything converges before the first frame renders — see §10a |
| A new batch-spawn screen added later still shows the settle glitch | `WarmUpSimulation()` must be called explicitly per spawn site — it isn't automatic inside `FishBoidManager.SpawnFish` | Call `fishBoidManager.WarmUpSimulation()` once after the spawn loop (and any `ResetFishToBeginState` emit) completes, before returning control to Unity — see §10a for the current call sites |
| A lone fed fish (no schooling groupmates) on Decor flips right after feeding ends | `PromoteFedFishToFreePath` chose the resume edge from `preFeedingDir` (pre-feed velocity); a vertical or near-zero pre-feed heading could point the new solo path toward the opposite horizontal side from the sprite's actual facing, so the renderer flipped to catch up | **Superseded twice over** — `PromoteFedFishToFreePath` was removed when the catch-up-sprint mechanism was dropped, and `FeedingPathState` itself no longer exists (§4a); a fed fish now simply resumes whichever per-fish branch (formation-follow or free-swim) it was already in via `UpdateFeedingFish`'s fall-through, so this code path no longer exists |
| A fish that just dropped in, or just finished being fed, can't be fed again while its free-swim path (shown as the red debug bezier) is still running | `PickFedFish` excluded every `IsFreeFish` candidate outright, so free/dropped-in fish were permanently ineligible until they fully settled into formation | Fixed at the time by no longer excluding free fish from the candidate pool, and checking the feed hold *before* `UpdateFreeFish` in the per-fish loop. Still true today under the new overlay design: `CanFishBeFed` never excludes free fish, and `UpdateFeedingFish` is checked before `UpdateFreeFish` in every state's per-fish loop (§4a) |
| Leaving a scene mid-feed (e.g. `FeedingScene` → Home → Decor before the ~3s feed timer elapses) makes a brand-new fish in the next scene immediately start playing the feed animation, unprompted | Historically: the layer-wide `FeedingPathState.canChange` lock meant `ClearAllFish()` wiped the fish arrays but left the FSM parked mid-feed with a stale fed-index set, and the next scene's fish at that same index inherited it | **Superseded** — feeding is no longer layer-FSM state at all, so there's no FSM lock to strand; the risk narrows to `ctx.feedingTimers` itself surviving teardown, which `ClearAllFish()` now explicitly `Clear()`s (§4a) before a fresh fish ever reuses that index |
| Catch-up fish still looked like it "teleported" on rejoin after position was already made continuous | Two separate bugs, both fixed at the time: (1) arrival was detected using the *previous* frame's position against the slot; (2) the old feeding state never set `forceFlip` | **Superseded** — the entire catch-up-sprint mechanism was removed; a fed fish always resumes the exact bezier/direction it was already on, and `forceFlip` sync is unaffected by feeding since the layer state itself never changes (§4a, §8) |
| A fed fish (or the whole group, for feed-all) snapped/teleported forward the instant feeding ended | `pathGroupCenter` keeps advancing every frame regardless of who's held, but a held fish's position stays frozen at zero velocity throughout the hold; its old fixed `groupOffset` evaluated against the far-advanced `pathGroupCenter` the moment it rejoined formation, producing a one-frame jump | Fixed: `UpdateFeedingFish` (§4a) re-derives each fed fish's `groupOffset` from its actual current position right before releasing it, on the very same frame, so it lands back on its current position instead of jumping |
| A fish fed while still en route to a HOME target (not yet orbiting) could get permanently marooned near its feed spot instead of ever reaching home | Naively checking the feeding overlay first and `continue`-ing (mirroring NORMAL/TARGET) skips the `!fishDetached[i]` branch entirely for that frame, so a still-traveling fed fish never contributes to `anyStillGoing` — if it was the last fish still in formation, the group concludes "everyone arrived," stops `AdvanceGroupPath`, and freezes `pathGroupCenter`; the fish's `groupOffset` is later re-derived against a `pathGroupCenter` that will never move again | Fixed: `HomePathState.Update()`'s per-fish loop explicitly counts a held-but-not-yet-detached fish (`wasFed && !fishDetached[i]`) toward `anyStillGoing` before `continue`ing (§4a) |
| Random fish appear frozen in the background behind the Home scene after an account login | Fish are parented to the persistent `WorldLayer` (not a scene prefab), so they survive a scene switch and are only destroyed by `RemoveOldFishes()` (via a gameplay scene's `Enter`/`LeaveScene`). `Update()` only animates while `_active` is true, but `WarmUpSimulation()` positions fish regardless of `_active`. When a gameplay scene's deferred spawn + warm-up (e.g. RandomFishTank's 2-frame-delayed `DoRandomFishTank`) lands around the account-login `NavigateTo("HomeScene")` jump, fish get placed with `_active == false` and no follow-up `RemoveOldFishes()`, so Home inherits a static school. Home never owns the fish sim (`HomeSceneManager` never calls `EnterScene`/`LeaveScene`). | Fixed: `HomeSceneManager.OnEnable` defensively calls `FishBoidManager.Instance?.RemoveOldFishes()` so Home can never inherit an orphaned, un-animated school regardless of the spawn/navigation race |
