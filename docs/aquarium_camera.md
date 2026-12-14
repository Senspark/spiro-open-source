# Camera gating (Main Camera vs AquariumCamera)

`MainScene` (the single persistent scene) contains two **base** URP cameras, both at depth `-1`:

| Camera | Tag | Ortho size | Clear | Role |
|---|---|---|---|---|
| **Main Camera** | `MainCamera` (`Camera.main`) | 9.6 (set at boot) | Solid blue `(0.192, 0.302, 0.475)` | Always on. Renders the whole aquarium (world background scaled to it via `BackgroundAnimation.ScaleToFillCamera`, which reads `Camera.main`) plus the Screen Space - Camera UI canvas. Drives `CameraBounds`. |
| **AquariumCamera** | Untagged | 9.6 | Solid blue (same) | Secondary. Only needed while the **ocean-wave transition animation** runs. |

## The problem

Both cameras ship **enabled by default** in the scene, and both are base cameras that clear to the
same solid blue. With two base cameras rendering to the screen at the same depth, the second one's
clear double-renders over the first — which is where the stray blue "skybox" color came from.

## The rule

- **Main Camera is on all the time** — nothing disables it (`Camera.main` must always resolve).
- **AquariumCamera is on only while the ocean-wave transition animation is playing.**

## How it's enforced (code only — no scene edits)

`OceanWaveTransition.SetAquariumCameraEnabled(bool)` resolves the camera by name once
(`GameObject.Find("AquariumCamera")`, cached) and toggles the **Camera component's** `enabled` (not
the GameObject, so it stays findable). Callers:

- `LoadingSceneManager.CreateSceneInfrastructure()` → `SetAquariumCameraEnabled(false)` at boot, next
  to where `Camera.main` is configured. This overrides the scene's enabled-by-default state so the
  secondary camera starts off.
- `OceanWaveTransition.Run()` → `true` at the start of the sweep, `false` when it ends (plus an
  `OnDestroy` safety-off if the component is torn down mid-sweep).

Because the toggle is component-level and the camera lives in the persistent `MainScene`, the cached
reference never goes stale.

## Notes

- `Camera.main` keeps returning the Main Camera regardless (tag-based), even while AquariumCamera is
  enabled during the animation.
- Entering the Decor screen does **not** enable the AquariumCamera; the Decor view (and Meditate /
  Feeding / RandomFishTank) render through the always-on Main Camera. The secondary camera only
  comes on for the wave sweep.
- Both cameras still clear to solid blue in the Inspector. If a future change needs them to coexist
  cleanly during the sweep without one wiping the other, adjust AquariumCamera's clear flags / depth
  in the scene (an Inspector change) — the gating here only controls *when* it renders.