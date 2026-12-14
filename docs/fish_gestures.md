# Fish Screen Gestures

Screen-wide touch/mouse gestures that drive fish reactions during gameplay. This is separate from
`GestureButton` (which detects gestures on a single UI `Button`) — here the whole play area is the
input surface.

## Subscription gating

Most fish interactions are **premium** — enabled only when `SubscriptionService.HasBenefit()` is true
(checked live per gesture in `FishBoidManager`, via the `PremiumGesturesUnlocked` helper, so buying a
subscription unlocks them immediately with no re-subscribe to any event):

| Gesture | Premium? |
|---|---|
| Swipe → speed boost | ✅ premium — **FeedingScene only** |
| Double-tap → bubble | ✅ premium — **FeedingScene only** |
| Hold → growing bubble | ✅ premium — **FeedingScene only** (gating `HoldStart` alone suffices; tick/release are no-ops with no bubble) |
| Tap a **fish** → "hello" | ✅ premium — **FeedingScene only** |
| Tap **open water** → retarget the school | ❌ **free** for everyone |

A free user's tap on a fish falls through to the retarget path (the hello is skipped), so tapping
still steers the school.

**Every premium gesture is also scene-scoped: they only work in FeedingScene** — swipe boost,
double-tap bubble, hold bubble, and tap-a-fish "hello". `FishBoidManager` is shared by
DecorScene/MeditateScene/RandomFishTankScene/FeedingScene, so all four are gated on a
`_feedingGesturesEnabled` flag in addition to the premium check. Only `FeedingScene.OnEnable` opts
in — it calls `FishBoidManager.EnterScene(allowFeedingGestures: true)`; every other scene calls
`EnterScene()` with the default (`false`), and `LeaveScene()` resets it. So outside FeedingScene
swipe, double-tap and hold do nothing, and a tap on a fish falls through to retargeting the school
exactly like a tap on open water. Tap-to-retarget is the only gesture that is never scene-gated — it
still works in every gameplay scene.

## Pieces

| File | Role |
|---|---|
| `Scripts/Fish/ScreenGestureDetector.cs` | Pure C# recognizer. Reads `Input` each frame, returns the gesture seen this frame. No domain logic, no `MonoBehaviour`. |
| `Scripts/Fish/FishBoidManager.cs` | Owns one detector, polls it from `Update()`, and maps recognized gestures to fish actions. Also owns the whole bubble lifecycle (spawn, seek, pop, cleanup). |
| `Scripts/Fish/Bubble.cs` | On the bubble prefab. One method: play the authored Spine idle animation (`animationName`, default `Idle`) on a frozen hold bubble. |
| `Scripts/Fish/BubbleExplosion.cs` | On the pop-burst prefab. One method: play the authored Spine explosion animation (`animationName`, default `Explosion_01`). |

## Detector (`ScreenGestureDetector`)

Call `Poll()` once per frame; it returns a `ScreenGesture` (a `readonly struct`) whose `Type` is one
of:

`None, Tap, DoubleTap, HoldStart, HoldTick, HoldRelease, Swipe`

Each gesture also carries `WorldPos` (tap / hold / swipe-start point, in world space) and, for
`Swipe`, a normalized world-space `SwipeDir`.

Key behaviours:

- **Ignores presses that start over UI** (`EventSystem.IsPointerOverGameObject`) so buttons keep
  their own input.
- **Tap vs double-tap:** a clean quick tap is held back for `DoubleTapWindow` (0.3s). A second tap
  inside that window emits `DoubleTap`; otherwise the first tap resolves to `Tap` once the window
  closes.
- **Hold:** a stationary press past `HoldThreshold` (0.35s) emits `HoldStart`, then `HoldTick` every
  `HoldTickInterval` (1s), then `HoldRelease` on lift.
- **Swipe:** a release that travelled more than `SwipeMinDistance` (**60 dp**) with no hold emits
  `Swipe`. Any release **below** the swipe distance that never became a hold is a `Tap` — there is no
  discarded "dead-zone" band. `MoveTolerance` (**24 dp**) only governs whether a *stationary* press
  can still become a **hold**: drift past it cancels the hold (sets `moved`), but the press can still
  resolve to a tap on release.

Timing uses `Time.unscaledTime`. Movement thresholds are authored in **density-independent pixels
(dp)** and scaled to device pixels at runtime by `Screen.dpi` (`DpToPx`, Android baseline 160 dpi ⇒
1 dp = 1 px; fallback ~2.5× when `Screen.dpi` is 0). This is deliberate: the old raw-pixel constants
(15/60 px) shrank physically on high-DPI phones — 15 px ≈ 1 mm — so ordinary finger jitter exceeded
`MoveTolerance` and **taps were dropped** (the reason taps felt hard to trigger). `WorldPos`/`SwipeDir`
are converted via `Camera.main`.

## Gestures → actions (in `FishBoidManager`)

The detector is polled inside `FishBoidManager.Update()`, which only runs while a gameplay scene is
active (the `_active` gate set by `EnterScene()`/`LeaveScene()`).

### Swipe → directional speed boost

**Behaviour:** swiping speeds up every fish group already swimming roughly in the swipe direction by
+150% for up to 4 seconds — but the boost ends the instant a group turns away from the swipe
direction, so speed snaps back to normal as soon as the school changes course.

Fish move as **per-layer groups** — one layer (species) swims as a school sharing a single heading
(`ctx.pathTravelDir`), so the boost is applied per layer, not per individual fish:

1. `BoostFishSwimmingToward(swipeDir)` computes each layer's average heading from
   `controller.GetInternalVelocities()`.
2. If the angle between that heading and the swipe is within `swipeAlignAngle` (default **20°**,
   compared via `dot >= cos(angle)`), the layer's `speedBoostUntil` is set to
   `Time.time + swipeBoostDuration` and the swipe direction is stored in `speedBoostDir`.
3. In the per-layer tick, `ResolveSwipeBoost(layerInfo)` decides the multiplier: while the window is
   open **and** the group's current heading is still within `swipeAlignAngle` of `speedBoostDir` it
   returns `swipeBoostMultiplier`; once the group turns away past that angle it clears
   `speedBoostUntil` and returns `1x`. A momentarily near-zero heading keeps the boost (no false
   cancel).
4. That multiplier scales the layer's `dt`: `UpdateDt(dt * settings.speedMultiplier * boost)`.
   Because the whole tick is scaled, both movement along the path **and** fin/tail animation speed
   up naturally.

A later qualifying swipe **refreshes** the 4s window (it does not stack the multiplier). Layers that
are effectively stationary (near-zero average heading) are skipped when arming.

**Inspector config (on `FishBoidManager`, "Swipe speed boost" header):**

| Field | Default | Meaning |
|---|---|---|
| `swipeBoostMultiplier` | `2.5` | Speed multiplier for a matching group (2.5 = +150%). |
| `swipeBoostDuration` | `4` | How long the boost lasts, in seconds. |
| `swipeAlignAngle` | `20` | Max angle (degrees) between a group's heading and the swipe for it to count as swimming "toward" the swipe. |

### Tap during the intro tutorial → "just watch" prompt

`HandleTap` gives `TryShowJustWatchPrompt()` first refusal on every tap. During the intro tutorial
there is nothing in the tank to interact with yet, so instead of saying hello or retargeting, a tap
raises a rotating toast (`EventKey.ShowPopupFull`) telling the user to just watch, and **consumes the
press**. It cycles `nothing_to_do_just_watch` → `nothing_to_do_next_few_minutes` →
`watch_fish_listen_breathe`, wrapping, so repeated taps don't repeat one line.

It applies only when all of these hold:

- `GamePlayIsMeditate && !GamePlayIsDecor` — the meditate screen, not DecorScene (which sets the same
  meditate flag).
- `UserService.TutorialMainState != Done` — the user is still in the tutorial.
- The session is **not** within `JUST_WATCH_MIN_REMAINING_SECONDS` (1s) of ending —
  `MeditateController.Current.IsEndingWithin(...)`.

That last gate exists because a tap resolves ~`DoubleTapWindow` (0.3s) after the finger lifts: a tap
in the final second would raise its toast *after* the session-end handoff, landing on top of the
reward/streak popup and outliving the `HidePopupFull` emits meant to clear it
(`MeditateController.IncrementMeditateDoneCount`, `StreakPopupController.ShowStreakPopup`). In that
window the tap is still consumed — nothing to interact with either way — but no toast and **no
analytics event** are produced. `IsEndingWithin` reports false before a session starts and while the
clock is held (user pause, Tutorial V2 introduce), so those states behave as before.

Each shown prompt fires a `MeditateJustWatch` analytics event — see `docs/tutorial_analytics.md`.

### Tap → say hello to a fish, or retarget the school

A resolved `Tap` is routed by `HandleTap(worldPos)`:

- **Tap on a fish → that fish stops and says hello.** `TryHelloFishAtPoint` finds the nearest fish
  within `fishTapHitRadius` (world units) of the tap and, via `IFishBoidController.HoldFishAt`, holds
  just that one fish in place for `fishHelloHoldSeconds` (3s) with **no eating animation** (the silent
  hold — see `docs/fish_system.md`), then it resumes on its own. The greeting is a separate,
  self-timed real-time animation: `FishFeeding.SayHello(fishHelloHoldSeconds)` is fired **once** at
  tap (not driven from the per-frame feeding overlay, so it can't desync/re-trigger), showing the
  **`helloIcon`** — a child of the fish, so it scales with the fish. Because it lives under the
  flipping sprite node, `FishFeeding.LateUpdate` counters that flip (negates the icon's local X while
  `FishViewRenderer.IsSpriteMirrored()` is true) so the "Hello" text stays readable instead of
  mirroring when the fish faces left. A tap that hits a fish **always** consumes the press and never
  retargets, even if that fish is already mid-hold.
- **Tap on open water → retarget the school** (below).

Fish positions from `GetInternalPositions()` are world-space, so the hit test compares the tap point
to them directly (same convention as the bubble gestures).

**Retarget behaviour:** a tap on empty water steers every eligible fish group toward the tapped point
(only groups already facing that way respond; those that would need to flip are silently ignored
inside `TargetPathState.Enter()`).

This is wired to the detector's resolved `Tap` — **not** raw `Input.GetMouseButtonDown` — so a swipe
(which shares the same initial press) no longer retargets fish by mistake. `HandleTapRetarget()`:

- Skips retarget in random gameplay mode (`GamePlayIsRandom`).
- Skips a tap that lands within `HOME_TAP_GUARD_SEC` (0.7s) of a "move to home" trigger (tapping a
  pedestal, which fires `SetHome` → records `_homeTriggeredTime`). A timestamp guard, not a
  per-frame flag, because the gesture `Tap` resolves ~`DoubleTapWindow` (0.3s) after the press that
  fired the home trigger.

> Because a clean tap is held back for the double-tap window, retarget fires ~0.3s after the finger
> lifts. That delay is the cost of clean tap/swipe/double-tap separation; there is currently no
> screen double-tap action, so it is pure future-proofing.

### Double-tap → bubble to pop

**Behaviour:** double-tapping the play area spawns a **bubble** at that point. The bubble is offered
to the fish **exactly like a tap-to-retarget**: each group's facing gate decides whether to swim over,
and only the groups that actually commit get a speed boost and **pop** it on contact. A bubble has
**no lifetime** — it stays until a fish reaches and pops it (or the scene is left).

Flow (all in `FishBoidManager`):

1. `SpawnBubble(worldPos)` instantiates the bubble prefab at the point and records a `ScreenBubble`
   (`go` / `pos` / `bobSeed`). The prefab is **loaded from Resources** (`ResourcesPath.Fish.BubblePrefab`
   = `assets/fish/Bubble`) and cached, because `FishBoidManager` is created at runtime via
   `AddComponent` and has no Inspector to hold a prefab reference. If the prefab is missing it logs
   an error and does nothing.
2. `SeekBubble(pos, go)` behaves like tap-to-retarget: it calls `SetTarget(pos, true)` on each layer
   and lets that layer's own **facing gate** (`TargetPathState.Enter` → `GroupFacesDirection`) decide
   whether to commit — a group that would have to flip to face the bubble ignores it and keeps its
   NORMAL path. **Only** a layer that actually entered TARGET (is now swimming over) gets `seekBubble`
   set, so `ResolveSpeedBoost` applies `bubbleSeekBoost` (default **2.5×**) **only to groups genuinely
   heading to pop it** — there is no heading-angle cone. Layers already seeking a bubble, or already
   committed to another target (e.g. a user tap), are skipped.
3. `UpdateBubbles()` runs each frame: `AnyFishWithin(bubble.pos, bubbleRadius)` pops a reached
   bubble. There is **no lifetime/timeout** — an un-reached bubble persists indefinitely (only
   `ClearBubbles()` removes it when the scene is left). **Seeking is re-evaluated every frame** —
   for each still-alive bubble `UpdateBubbles` calls `SeekBubble` again, so a group that only **later**
   turns to face the bubble (e.g. after reversing direction) commits and swims over; it is **not**
   decided once at spawn. (Frozen hold bubbles get the same per-frame re-check in `UpdateGrowingBubbles`.)
   `PopBubble` plays the pop burst
   (`SpawnBubbleEffect`), **destroys the bubble GameObject**, and clears every layer's `seekBubble`,
   dropping the boost. `ClearBubbles()` wipes all bubbles when the scene is left. While a bubble is
   still resting, `ApplyBubbleFloat` gives it a slow sine bob + horizontal sway so it looks like it's
   floating instead of frozen — **visual only**: `bubble.pos` (the seek target and pop-test point)
   never moves, and each bubble carries a random `bobSeed` phase so they don't float in lockstep.

Because the boost is gated on the layer actually being in TARGET, it stays in lockstep with "swimming
over to pop the bubble": `ReconcileBubbleSeekBoosts()` runs each frame and clears `seekBubble` on any
layer that has left TARGET (arrived, or bounced back to NORMAL) without popping, so it stops boosting
and becomes eligible to re-commit next frame. `ResolveSpeedBoost` combines this with the swipe boost
(takes the stronger of the two), so a layer seeking a bubble is never slowed by an unrelated swipe check.

**Pop effect (shared by both bubble kinds):** `SpawnBubbleEffect(Vector2 pos, Vector3 bubbleScale)`
instantiates the burst prefab at `ResourcesPath.Fish.BubbleEffectPrefab` (`assets/fish/BubbleEffect`,
so the prefab must live at `Assets/_Project/Resources/assets/fish/BubbleEffect.prefab`).

The burst is a **Spine** effect, not a particle system, so sizing is plain `transform.localScale`
(Spine honours it):

```csharp
go.transform.localScale = bubbleScale * bubbleEffectScale;
```

`bubbleScale` is the popped bubble's own `transform.localScale`, passed by both call sites —
`PopBubble` for a double-tap bubble and `UpdateGrowingBubbles` for a hold bubble. A hold bubble's
scale already carries its growth multiple (`baseScale * scale`), so a big bubble makes a big pop with
no separate multiplier in the formula. `bubbleEffectScale` (Inspector, default `1`) is the single
correction knob for when the effect prefab's authored size doesn't match the bubble art.

The animation is played through the `BubbleExplosion` component on the prefab, which drives its
`SkeletonAnimation` with the `animationName` authored on that component (default `Explosion_01`).
It is set to loop, but that never shows: the instance is destroyed after one pass.

Lifetime comes from `ResolveBubbleEffectLifetime(go)`, which reads the Spine animation's `Duration` —
first from `AnimationState.GetCurrent(0)`, falling back to looking `SkeletonAnimation.AnimationName`
up in `Skeleton.Data`. If neither resolves (or the duration is `0`) it uses
`BubbleEffectFallbackLifetime` (**2s**); an exception there is reported via `AutoBugReporter` and also
falls back to 2s. If the prefab itself is missing it logs a warning and the bubble still pops.

Bursts are spawned **unparented** (world-space root objects), so that timed `Destroy` keeps running
across a scene switch — and `ScenePrefabNavigator` only deactivates the scene *prefabs*, not a loose
root object. A burst spawned in the last frames before Back would therefore keep playing on top of
HomeScene. To prevent that, every spawned burst is tracked in `bubbleEffects` and destroyed by
`DestroyBubbleEffects()` from `ClearBubbles()` on `LeaveScene()`, alongside the bubbles themselves.
The list is pruned of already-destroyed entries on each spawn so it can't grow over a long session.

**Inspector config (on `FishBoidManager`, "Double-tap bubble" header):**

The bubble prefab is **not** an Inspector field — it is loaded from Resources at
`assets/fish/Bubble` (`Assets/_Project/Resources/assets/fish/Bubble.prefab`). The remaining knobs
are serialized on the component:

| Field | Default | Meaning |
|---|---|---|
| `bubbleRadius` | `0.6` | How close (world units) a fish must get to pop the bubble. |
| `bigFishPopRadiusBonus` | `0.5` | Extra pop reach (world units) for big-fish layers (`IsBigFish()`), since the pop test uses the fish centre and a large fish's body/fins overlap the bubble before its centre reaches the radius. Applies to both bubble kinds. |
| `bubbleSeekBoost` | `2.5` | Speed multiplier for a group swimming to pop a bubble. Whether a group commits is decided by its facing gate (like tap-to-retarget), not an angle. |
| `bubbleEffectScale` | `1` | Multiplies the popped bubble's own `localScale` to size the Spine pop burst, for when the effect prefab's authored size doesn't match the bubble art. Hold-bubble bursts already carry their growth multiple in that scale. |
| `bubbleBobAmplitude` | `0.12` | Vertical float amplitude (world units) of a resting bubble — double-tap **and** frozen hold bubbles. Visual only. |
| `bubbleBobFrequency` | `0.6` | Vertical float speed, cycles per second. |
| `bubbleSwayAmplitude` | `0.06` | Horizontal float amplitude (world units). |
| `bubbleSwayFrequency` | `0.35` | Horizontal float speed, cycles per second. |

### Hold → inflate a growing bubble

**Behaviour:** pressing and holding on a point inflates a bubble that grows over time. It keeps
growing only **while the finger is down** and **bursts once it reaches its max size**; if the finger
is lifted first it **freezes in place** at its current size. Either way it also bursts the moment its
edge touches a fish. While **inflating** (finger down) fish do **not** swim over to it; **once the
finger is released** and it freezes, it becomes a fixed target and fish groups already heading toward
it swim over to pop it — the same `SeekBubble` seek/boost the double-tap bubble uses. Bursting plays
the Spine pop burst (`SpawnBubbleEffect`), sized to the bubble's current on-screen scale, then
destroys the bubble.

**Multiple hold bubbles coexist:** each hold spawns a new one, and starting a new hold does **not**
remove earlier bubbles — it just freezes whatever was still inflating. They live in a
`growingBubbles` list, separate from the double-tap `bubbles` list. Only **released** hold bubbles use
the seek/boost path (an inflating one does not). Because the screen is single-touch, at most one is
inflating at any moment (`activeGrowingBubble`); the rest are frozen and being sought / waited on.

Flow (all in `FishBoidManager`, driven by the detector's hold family):

1. `HoldStart` → `StartGrowingBubble(worldPos)` **freezes** any currently-inflating bubble (so it is
   kept, not removed), then instantiates the same bubble prefab (`ResourcesPath.Fish.BubblePrefab`),
   reads the prefab's authored scale as the `baseScale` (1x) reference, sets the local scale to
   `baseScale * holdBubbleStartScale`, caches its `SpriteRenderer`, adds it to `growingBubbles`, and
   marks it `activeGrowingBubble` with `growing = true`. All the scale knobs are **multiples of the
   prefab's authored scale**, so the prefab's designed size is respected and stays correct if it is
   re-scaled.
2. `HoldTick` → `MoveGrowingBubble(worldPos)` keeps the active bubble under the finger as it drifts
   within the detector's move tolerance. (Growth itself is per-frame, not tied to the 1s tick.)
3. Each frame `UpdateGrowingBubbles(dt)` iterates every live bubble — while `growing`, grows the
   multiple toward `holdBubbleMaxScale` at `holdBubbleGrowthRate` (multiples/sec) and applies
   `baseScale * multiple`; **once frozen** (`growing == false`) it instead floats gently around its
   anchor via `BubbleFloatOffset(bobSeed)` — the same visual-only bob/sway the double-tap bubble uses,
   with `bubble.pos` still fixed for the pop test. Each bursts when `scale >= holdBubbleMaxScale` (only reachable while still
   inflating) **or** `AnyFishWithin(pos, GrowingBubbleRadius)` is true. The pop radius comes from the
   bubble's **live rendered height** (`SpriteRenderer.bounds.size.y`) times
   `holdBubbleSpriteRadiusFraction` (default **0.15**) — the sprite is a small circle centred in a
   mostly-transparent image, so the raw quad is much larger than the drawn bubble; the fraction keeps
   the fish-touch test on the visible edge, not the padding. Bursting calls
   `SpawnBubbleEffect(pos, go.transform.localScale)` — that scale already includes the bubble's growth
   multiple, so a big bubble makes a big pop — then `Destroy`s it, mirroring `PopBubble`.
4. `HoldRelease` → `FreezeGrowingBubble()` sets the active bubble's `growing = false`, calls
   `SeekBubble(pos, go)` so groups heading toward it now swim over to pop it (identical to the
   double-tap retarget), then clears `activeGrowingBubble`; a bubble released before it hit max stays
   put and can then only be popped by a fish (it can no longer reach max on its own). When it bursts,
   `ClearSeekLinksFor(go)` drops the boost of any chasing group. `ClearBubbles()` (on `LeaveScene`)
   nulls every layer's `seekBubble` and calls `DestroyGrowingBubbles()`, which destroys every live hold
   bubble.

**Inspector config (on `FishBoidManager`, "Hold growing bubble" header):**

The bubble prefab is the same Resources-loaded `assets/fish/Bubble` used by the double-tap bubble —
not an Inspector field. The growth knobs are serialized on the component:

All scale knobs are **multiples of the prefab's authored scale** (1 = the prefab's own size), not
absolute local scale.

| Field | Default | Meaning |
|---|---|---|
| `holdBubbleStartScale` | `1` | Start size, as a multiple of the prefab scale (1 = prefab size). |
| `holdBubbleMaxScale` | `8` | Max size, as a multiple of the prefab scale; the bubble bursts once it grows this big. |
| `holdBubbleGrowthRate` | `3` | Inflation speed while held, in prefab-size multiples per second. |
| `holdBubbleSpriteRadiusFraction` | `0.15` | Visible bubble radius as a fraction of the sprite's full height — the drawn circle is centred in a mostly-transparent image, so this trims the pop radius down from the quad size to the real edge. |

**Haptics:** the whole hold gesture fires one **uniform** `VibrationHelper.VibrateDetail(millis, amp)`
— the spawn pulse in `StartGrowingBubble` and each growth-step tick in `UpdateGrowingBubbles` (every
`HoldBubbleVibrateScaleStep = 1` of growth) — so it feels like the minute `ScrollPicker`'s even
per-step rung. The values are `FishBoidManager.HoldBubbleVibrateMillis` / `HoldBubbleVibrateAmp`
(static, default `60` ms / amp `160` ≈ the old Medium; amp is on Android's 1–255 scale).

To search for a better pair, the **"Bubble Vibrate (index → ms/amp)"** cheat (group *Cheat in game*)
takes a single **index** and runs it through `FishBoidManager.SetHoldBubbleVibrateFromIndex`, which
ramps both together: `millis = min(20 + index·10, 200)`, `amp = clamp(40 + index·20, 1, 255)` (tune
those constants in `FishBoidManager` while searching). It fires a test pulse and echoes the resulting
`millis`/`amp` in the toast. It is **session-only, not persisted** — note the winning pair, then
hardcode it into the two field defaults for the release build.

> **iOS caveat:** `VibrateDetail` maps amp to just 3 discrete `UIImpactFeedbackGenerator` styles
> (≤80 Light, ≤160 Medium, else Heavy) and ignores `millis`; the full continuous sweep only applies
> on Android devices with amplitude control.

> Note: dt-scaling boosts the whole layer, including any dropped-in "free" fish that swim their own
> heading. Those are a minority and the group model is intentional; revisit only if per-fish
> directionality becomes a requirement.