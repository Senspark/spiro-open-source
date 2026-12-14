# Ocean Wave Reveal Transition (Unity, URP 2D)

Instructions for Claude Code: add a soft ocean-current **reveal** transition between 3D scenes/stages in this Unity project.

**What it looks like**
- Player taps **Next**: a translucent wave pushes in from the **left edge** as the edge of a big circle and sweeps to the right. It does not cover the scene: it **reveals the new scene** behind its head. The old scene is erased ahead of the wave, drifting slightly left as it goes.
- **Back**: the same mirrored (wave right to left, old scene drifts right).
- The wave is soft: brightest at the head, fading to fully transparent at the tail. Gentle, no strong splash.
- Fixed UI (header, arrows, page dots) never moves and is never covered.
- Default duration: **1.5 s**.

## How the reveal works (important)

1. On tap, grab the **current composited frame** into a RenderTexture with
   `ScreenCapture.CaptureScreenshotIntoRenderTexture`. This is a frozen snapshot of the old scene.
2. The full-screen overlay draws that snapshot (pixel-identical to the live view, so nothing visibly changes).
3. One frame later, `onSwitchScene` fires. **Clear / re-instantiate / SetActive the new scene here.** The player cannot see this because the snapshot covers the screen.
4. The circular wave edge sweeps across: ahead of the head = frozen old scene, behind the head = live new scene. The translucent wave body and rim are drawn on top.
5. The overlay is disabled and the snapshot RenderTexture is released.

So there is no visible pop, and no need to fade or slide 3D objects. Only one RenderTexture exists, and only during the transition.

### Why a backbuffer grab, not a camera render

The first implementation rendered the `AquariumCamera` into a RenderTexture (via `cam.Render()` /
`RenderPipeline.SubmitRenderRequest`). That broke on device: the aquarium gameplay is drawn on the
**Screen Space - Overlay** `GamePlay_Canvas`, which is composited *after* camera rendering and is
**invisible** to a camera→RenderTexture render. The snapshot therefore captured only the
`AquariumCamera`'s solid clear color — a flat blue screen (RGB `0.192, 0.302, 0.475`) — and the
`cam.targetTexture` juggling could also leave the live camera stuck rendering into the (then
released) RenderTexture, so the blue never went away after the sweep.

`ScreenCapture.CaptureScreenshotIntoRenderTexture` reads the final composited backbuffer, so it
includes every Screen Space - Overlay canvas and touches no camera. The one caveat is vertical
orientation: the grab is top-origin on D3D/Metal/Vulkan and bottom-origin on GLES, so the script
flips V via the `_SnapFlipY` shader float (defaulted from `SystemInfo.graphicsUVStartsAtTop`, with an
`invertSnapshotFlip` inspector escape hatch). Because the grab is the *whole* screen, any fixed UI
(header/arrows) is now part of the snapshot and appears frozen for the ~1.5 s sweep, then the live UI
shows through as the wave erases it — an acceptable trade vs. the blue-screen bug.

## Files provided (from OceanWaveTransition.zip)

| File | Put it in |
|---|---|
| `OceanWaveTransition.shader` | `Assets/Shaders/` |
| `OceanWaveTransition.cs` | `Assets/Scripts/UI/` |
| `WaveNoise.png`, `Caustics.png`, `WaterRamp.png` | `Assets/Textures/OceanWave/` |

Adjust folders to match the project's existing layout.

## 1. Texture import settings

| Texture | Wrap Mode | sRGB | Mipmaps | Alpha Is Transparency | Notes |
|---|---|---|---|---|---|
| WaveNoise | Repeat | Off | On | Off | Single-channel use (R) |
| Caustics | Repeat | Off | On | Off | Single-channel use (R) |
| WaterRamp | **Clamp** | On | **Off** | **Off** | 256x4 RGBA. X axis = head (0) to tail (1). **Alpha = opacity along the wave**, keep it (use RGBA32 or RGBA16, no compression that drops alpha) |

Use ASTC on Android/iOS for WaveNoise and Caustics. Keep WaterRamp uncompressed.

## 2. Material

1. Create `Assets/Materials/OceanWaveTransition.mat` with shader `UI/OceanWaveTransition`.
2. Assign `_NoiseTex` = WaveNoise, `_CausticTex` = Caustics, `_RampTex` = WaterRamp. Leave `_SnapTex` empty (the script sets it).
3. Keep default values at first.

## 3. Scene setup

- The snapshot is a backbuffer grab, so it does **not** matter which camera or canvas renders the
  gameplay — Screen Space - Overlay content is captured too. (There is no `sceneCamera` field any more.)
- On the overlay canvas, order siblings bottom to top:
  1. `WaveTransition`: full-screen `Image` with the material above. **Raycast Target off.**
  2. Fixed UI: header, left/right arrow buttons, page dots.
- Add `OceanWaveTransition.cs` to a manager object. Assign `waveOverlay` = the `WaveTransition` image.
- Wire buttons: Next arrow `OnClick` -> `OceanWaveTransition.Next()`, Back arrow -> `OceanWaveTransition.Back()`.
- Hook up the scene change: add a listener to `onSwitchScene(int dir)` (dir +1 = Next, -1 = Back) that clears the old objects and creates/activates the new ones. For async loading assign `switchRoutine` from code (`Func<int, IEnumerator>`); the wave waits for it.
- Use `onFinished` for anything that should happen after the reveal ends (e.g. re-enable input, update counters).

Tips for the switch step:
- Prefer pooling and `SetActive` over `Instantiate`/`Destroy`; all heavy work belongs in `onSwitchScene` / `switchRoutine`, not during the sweep.
- Disable the arrows while `IsPlaying` is true (the script already ignores taps while playing).

## 4. Shader summary

- Wave head = circle of radius `R` centered at `(_CenterX, 0)` in screen-width units; `R` grows with `_Progress`. `_BodyWidth` = head-to-tail length. Color and opacity come from `_RampTex` sampled by distance behind the head.
- Soft caustic light follows the arc and drifts with the current; a thin soft rim sits just behind the head; a faint glow sits just ahead.
- `_SnapTex` (old scene) is drawn where the head has not yet arrived, with alpha `1 - headEdge`, offset in x by `_SnapOffset` (set by the script) so it drifts away. Output is **premultiplied** (`Blend One OneMinusSrcAlpha`).
- `_Direction` +1 = Next, -1 = Back (set by the script). `_AspectY` is set from the screen size.

## 5. Tuning (material unless noted)

| Property | Effect | Default |
|---|---|---|
| `_BodyWidth` | Wave length, head to tail | 0.75 |
| `_CenterX` | Arc roundness. More negative = flatter arc, closer to 0 = rounder | -1.4 |
| `_Opacity` | Overall wave opacity | 0.9 |
| `_Caustic` | Strength of the soft light pattern | 0.3 |
| `_RimGlow` / `_RimWidth` | Soft bright edge behind the head | 0.5 / 0.07 |
| `_Softness` | Softness of the reveal edge | 0.04 |
| `_WaveHeight` | Gentle wobble on the edge | 0.03 |
| `_Speed` | Caustic drift speed | 1.0 |

Script fields: `duration` (1.5 s), `oldSceneSlide` (0.1 = old scene drifts 10% of screen width), `snapshotScale` (1 = full res; 0.5-0.75 saves memory, slightly softer old scene), `ease`.
To change the wave color or how fast the tail fades, edit `WaterRamp.png` (left = head, right = tail, alpha = opacity).

## 6. Known limits / things to verify

- Project runs on **URP 2D**. The snapshot uses `ScreenCapture.CaptureScreenshotIntoRenderTexture` (a backbuffer grab), which is pipeline-agnostic; the UI shader is CG and compiles under URP.
- If the frozen snapshot ever shows **upside-down** on a specific device, tick `invertSnapshotFlip` on the `OceanWaveTransition` component (it XORs the default `SystemInfo.graphicsUVStartsAtTop` choice).
- The whole screen (including fixed UI) is in the snapshot and appears frozen during the sweep — expected with the backbuffer-grab approach.
- If the project is in Linear color space and the snapshot looks slightly brighter/darker than the live scene, switch the RenderTexture to a matching sRGB format.
- The old scene is frozen during the 1.5 s sweep: animated or interactive 3D things in the old scene stop moving. That is expected.
- If the arc looks too round or too flat on tall phones, tune `_CenterX`.

## 7. Done when

- Next: soft wave sweeps left to right and reveals the new scene while the old scene drifts left; Back is the mirror.
- No visible pop or flash at the start (the swap is hidden under the snapshot) and none at the end.
- Wave is translucent with a visible head-to-tail fade; no hard white lines or splash.
- Header, arrows and dots stay still and are never covered.
- The overlay is disabled and the RenderTexture released after each transition; taps work normally when idle.
- No shader errors or warnings in the Console on Android and iOS builds.
