# ContentAspectFitScaler

`Assets/Unity/Script/Shared/ContentAspectFitScaler.cs`

## What it does

Scales an assigned content `RectTransform` down so it always fits fully inside the visible canvas area, instead of being cropped on devices whose screen aspect ratio differs from the resolution the UI was designed for.

This project's canvases use `CanvasScaler` in `ScaleWithScreenSize` mode with a `1080x1920` reference resolution and "match width" behaviour (see `PopupManager.cs`, `ColorToneFilterUI.cs`). Matching width keeps the canvas exactly `1080` units wide on every device, but the *height* available in canvas units shrinks on devices that are wider relative to their height than `1080:1920` (e.g. iPads/tablets around 3:4 or 4:3). Content authored to fill the full `1920`-unit height then overflows the visible canvas and gets cropped at the top and bottom. `ContentAspectFitScaler` shrinks that content uniformly so it all stays visible.

## How it works

- On `OnEnable()`, it finds the root `Canvas` above the assigned `target` (`target.GetComponentInParent<Canvas>().rootCanvas`) and reads that canvas's own `RectTransform.rect.size`. Because of how `CanvasScaler` works, this size is already the canvas's actual size *in reference-resolution units* (e.g. `1080 x 1440` on a tablet instead of `1080 x 1920`), so no manual `Screen.width`/`Screen.height` math is needed.
- Computes a "contain" fit scale: `Mathf.Min(canvasSize.x / referenceResolution.x, canvasSize.y / referenceResolution.y)`. This is the same idea as fitting an image inside a box while preserving aspect ratio — whichever axis is more constrained relative to the reference determines the scale.
- By default (`allowUpscale = false`) the scale is also clamped to `1` max, so the target never gets *larger* than its authored size on devices taller/narrower than the reference (where there'd otherwise be extra room, not cropping).
- Applies the result to `target.localScale` (uniform X/Y/Z).
- `Update()` cheaply compares the canvas's current size against the last computed size and calls `Recalculate()` again if it changed (handles orientation changes, Android multi-window/foldable resizes, or Editor Game-view resizing during testing).

## Usage

1. Add `ContentAspectFitScaler` to any GameObject (it does not need to be on the same object as the content it scales).
2. In the Inspector, assign `target` to the `RectTransform` that holds the content currently being cropped on tablets (e.g. the screen's root content container).
3. Leave `referenceResolution` at `1080x1920` unless that content was authored for a different reference resolution.
4. Leave `allowUpscale` off unless you specifically want the content to grow past its authored size on taller/narrower-than-reference screens.

## Notes

- This only adjusts `localScale` on the target — it does not reposition it. If the target isn't centered within its parent, scaling down can shift how it appears relative to siblings; pair it with appropriate anchoring if needed.
- It assumes the target is parented (directly or indirectly) under a `Canvas` that has a `CanvasScaler` — if no parent `Canvas` is found, it logs a warning via `LogManager` and skips scaling.
- This script does not edit any prefab/scene; it must be added to a GameObject and have `target` assigned in the Unity Editor (Inspector → Add Component).
