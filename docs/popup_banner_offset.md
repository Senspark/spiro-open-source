# Popup Banner Offset

Lifts a popup's content above the bottom **banner ad** so buttons/content near the bottom aren't
hidden behind it. Implemented once in `PopupBannerOffset` and applied automatically to (almost)
every `PopupManager` popup.

## Shared resolver: `BannerBottomOffset`

The banner-height **resolution** (estimate + poll + editor stub) lives in
`BannerBottomOffset` (`Assets/_Project/Scripts/Shared/BannerBottomOffset.cs`) — a plain (non-`MonoBehaviour`)
helper, not a component. It tracks `AdsManager.OnBannerVisibilityChanged` and reports the current
banner height in **canvas units** (banner px + safe-area bottom ÷ canvas scale factor) via an
`applyCanvasHeight` callback, reporting `0` when no banner is visible. The owning component drives
it with `Enable()` / `Disable()` / `SyncNow()` from its own lifecycle, supplies a
`scaleFactorProvider`, and **decides the direction**:

- `PopupBannerOffset` *raises* a frame's bottom edge by the height (lift content above the banner).
- `BackgroundAnimationUI` *lowers* the background image's bottom edge by the height (extend the
  stretched background down behind the banner so it still looks full-screen). Its parent frame is
  raised to make room for the banner, so the stretched image would otherwise leave a gap below it;
  lowering `offsetMin.y` by the banner height (`original - height`) fills it back down behind the
  banner. Guarded to only act on a vertically stretched image (`anchorMin.y == 0 && anchorMax.y == 1`).

## How it works

`PopupBannerOffset` (`Assets/_Project/Scripts/Shared/PopupBannerOffset.cs`) is a `MonoBehaviour`
that raises a target **frame** RectTransform's `offsetMin.y` by the banner height (resolved by its
`BannerBottomOffset`), mirroring `LoadingSceneManager`'s banner-offset flow:

1. On enable, subscribe to `AdsManager.OnBannerVisibilityChanged` and immediately sync the current
   banner state (a banner already showing when the popup opens won't re-fire the event).
2. When a banner is visible, apply an **immediate best-effort estimate** from the adaptive banner
   height (`MaxSdkUtils.GetAdaptiveBannerHeight`) + `Screen.safeArea.y`, divided by the canvas
   scale factor.
3. Then briefly **poll `MaxSdk.GetBannerLayout()`** (~1.2 s) for the exact height and re-apply, so
   the offset is precise once the SDK reports a stable layout. Deriving the height from
   `layout.width` avoids the `Screen.height` vs MaxSdk coordinate-origin mismatch.
4. When the banner hides, it resets the frame to its captured design-time baseline.

### Editor (Play mode) — simulated banner

On device the height comes from the MAX SDK. In the **editor** there is no real banner: when stub
ads are enabled, `MaxSdkUnityEditor` instantiates a stub **`BannerBottom(Clone)`** — a fixed 168px-tall
bar pinned to the bottom of the screen — and `MaxSdk.GetBannerLayout()` returns `Rect.zero`, so the
poll in step 3 never gets a real height (the frame would only ever use the rough adaptive estimate).

So under `#if UNITY_EDITOR`, `OnBannerVisibilityChanged` measures that stub directly
(`TryGetEditorStubBannerHeightPx`) and lifts the frame by its exact on-screen pixel height (÷ canvas
scale factor), skipping the poll. The stub's bar is the stub's first `RectTransform` child on a
ScreenSpaceOverlay + ConstantPixelSize canvas, so its world corners are already screen pixels. This
lets the offset be **seen and tested in Play mode** without a build.

If the banner is reported visible but **no stub is actually on screen** (the editor sim says
`IsBannerVisible == true` yet didn't display the `BannerBottom` stub this episode), the resolver
reports **0** — it does **not** fall through to the device adaptive estimate. In the editor the stub
is the only banner that exists, so an estimate there would offset content for a banner that isn't
present. That mistake is invisible for a consumer that extends *downward* (`BackgroundAnimationUI`
just runs the background to the screen bottom) but visibly wrong for one that lifts *upward*
(`PopupBannerOffset` left a popup frame floating above an empty strip). Reporting 0 keeps both
correct; a later real visibility change re-fires `OnBannerVisibilityChanged` and re-evaluates. (On
device this case can't be distinguished the same way — a banner that loads *after* the first
`ToggleBanner(true)` doesn't re-fire the event because `SetBannerVisible` is guarded by
`if (IsBannerVisible == visible) return;` — so the device path deliberately keeps the estimate as its
safety net and the estimate/poll flow is unchanged.)

**No stacking across repeated opens.** Two things guarantee the offset can never accumulate:
- The apply is **absolute** — `offsetMin.y = _frameOriginalBottom + canvasHeight`, not `+=` — where
  `_frameOriginalBottom` is captured **once, before any offset is applied**.
- `OnDisable` restores the frame to that baseline, so every reopen starts from the clean design
  position and any later baseline (re)capture (e.g. via `SetFrame` switching frames) can only ever
  read the true design value.

The poll runs on a `CancellationTokenSource` that is cancelled/replaced on every visibility change
and on `OnDisable`.

### Frame resolution

- **Auto (default):** the content child is resolved the same way `PopupManager.PopupAnimator` picks
  the panel to animate — first child, skipping a leading `"Dim"` overlay.
- **Explicit:** a popup can call `GetComponent<PopupBannerOffset>()?.SetFrame(frame)` (from its
  `OnEnable`) to target a specific RectTransform. `SetFrame` is order-independent — if auto-resolution
  already lifted a different frame first, it reverts that one to baseline before switching.

**Offsettable-frame guard (self-protection).** Because it drives `offsetMin.y`, the component only
acts on a **vertically stretched** frame — `anchorMin.y == 0 && anchorMax.y == 1`, where `offsetMin.y`
genuinely is the bottom inset (e.g. the tutorial/loading full-height containers). Any other frame
(center-anchored / fixed-size dialog, `anchorMin.y == anchorMax.y`) is rejected in both auto-resolve
and `SetFrame`: `_frame` becomes null and the component is a **complete no-op** for that popup. This
is why writing `offsetMin.y` on such a frame is avoided — it shifts/resizes the rect instead of
moving it and, with a `ContentSizeFitter` + the popup's per-open `ForceRebuildLayoutImmediate`, drifts
the position upward on each reopen (the bug that prompted this guard, seen on `InventoryPopup`). So
center-anchored popups no longer need to be hand-added to the exclusion list below — they self-skip.

## Wiring: applied to all popups

`PopupManager.GetOrLoad` attaches it to every popup instance right after `PopupAnimator`:

```csharp
instance.AddComponent<PopupAnimator>();
if (!BannerOffsetExcluded.Contains(popupName))
    instance.AddComponent<PopupBannerOffset>();
```

This is runtime-only (no prefab edits). **Excluded** popups (`BannerOffsetExcluded`):

| Popup | Why excluded |
|---|---|
| `LoadingOverlay` | Full-screen overlay. |
| `Drop`           | Persistent toast host. |
| `PopupComment`   | Bottom sheet with internal banner offset handling. |
| `InformationPopup` | Hides the banner entirely while open (`InformationPopup.OnEnable` calls `AdsManager.ToggleBanner(false)`, restored on close) and uses the full screen, so it must not be lifted. |

Add a popup's name constant to `BannerOffsetExcluded` if lifting distorts its layout.

## Popups that target an explicit frame

`TutorialPopup`, `FusionTutorialPopup`, and `ItemAnimationPopup` keep a serialized `frame` and call
`SetFrame(frame)` in `OnEnable` (they previously each duplicated the full estimate/poll logic — now
removed). Any other popup can do the same if its content container isn't the auto-resolved first child.

## Key files

| File | Role |
|---|---|
| `Shared/BannerBottomOffset.cs` | Shared banner-height resolver (estimate + poll + editor stub); reports canvas-unit height via callback |
| `Shared/PopupBannerOffset.cs` | The popup component — owns a `BannerBottomOffset` and raises a frame's bottom edge; frame resolution + baseline/reset |
| `Shared/PopupManager.cs` | Auto-attaches it in `GetOrLoad`; `BannerOffsetExcluded` list |
| `Shared/AdsManager.cs` | `OnBannerVisibilityChanged`, `IsBannerVisible`, `BannerHeightInPixels`, `GetBannerLayout()` |
| `Aquarium/BackgroundAnimationUI.cs` | Owns a `BannerBottomOffset` and lowers the background image's bottom edge (opposite direction) |
| `Fusion/TutorialPopup.cs`, `Fusion/FusionTutorialPopup.cs`, `Script/ItemAnimationPopup.cs` | Configure an explicit frame via `SetFrame` |