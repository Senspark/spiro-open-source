using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Lifts a popup's content frame above the bottom banner ad so content/buttons near the bottom
    /// aren't hidden behind it. Attached automatically to every PopupManager popup (see
    /// <c>PopupManager.GetOrLoad</c>, minus the overlays that must fill the screen), and usable
    /// explicitly by a popup that wants to target a specific frame via <see cref="SetFrame"/>.
    ///
    /// Mirrors LoadingSceneManager's banner-offset flow (previously duplicated in TutorialPopup /
    /// FusionTutorialPopup): apply an immediate best-effort estimate from the adaptive banner height
    /// + safe area, then poll <c>MaxSdk.GetBannerLayout()</c> briefly for the exact height.
    ///
    /// The frame is raised by increasing its <see cref="RectTransform.offsetMin"/> y, so it is meant
    /// for a bottom-stretched content frame (the common popup container). If no frame is set
    /// explicitly, it auto-resolves the content child the same way PopupManager's PopupAnimator does
    /// (first child, skipping a leading "Dim" overlay).
    /// </summary>
    public class PopupBannerOffset : MonoBehaviour
    {
        private const string DimChildName = "Dim";

        private RectTransform _frame;
        private bool _frameResolved;

        // Design-time bottom offset of the frame, captured once before any offset is applied so the
        // banner offset is always relative to it (never stacked on a previously-applied offset).
        private float _frameOriginalBottom;
        private bool _originalBottomCaptured;

        // Shared estimate + poll + editor-stub banner-height resolver; reports the banner height in
        // canvas units via ApplyBannerCanvasHeight (0 when no banner). See BannerBottomOffset.
        private BannerBottomOffset _bannerOffset;

        private BannerBottomOffset BannerOffset => _bannerOffset ??= new BannerBottomOffset(
            scaleFactorProvider: () =>
            {
                var canvas = _frame != null ? _frame.GetComponentInParent<Canvas>() : null;
                return canvas != null ? canvas.scaleFactor : 1f;
            },
            applyCanvasHeight: ApplyBannerCanvasHeight,
            logTag: name,
            canApply: () => _frame != null);

        /// <summary>
        /// Explicitly set the frame to lift, overriding auto-resolution. Safe to call from a popup's
        /// OnEnable regardless of component execution order — it re-captures the baseline and re-syncs
        /// immediately when this component is already active.
        /// </summary>
        public void SetFrame(RectTransform frame)
        {
            // Only offsettable frames are accepted; anything else disables the offset (see
            // IsOffsettableFrame). This keeps SetFrame from lifting a center-anchored dialog.
            var validated = IsOffsettableFrame(frame) ? frame : null;
            if (validated == _frame && _frameResolved) return;

            // If auto-resolution already lifted a different frame (component-order race), revert that
            // one to its baseline before switching, so we never leave a stray offset behind.
            if (_frame != null && _originalBottomCaptured) ApplyBannerCanvasHeight(0f);

            _frame = validated;
            _frameResolved = true;
            _originalBottomCaptured = false;
            CaptureOriginalBottom();
            if (isActiveAndEnabled) BannerOffset.SyncNow();
        }

        private void OnEnable()
        {
            ResolveFrameIfNeeded();
            CaptureOriginalBottom();

            // Subscribe for later changes and sync the current state now, since a banner already
            // showing when the popup opens won't re-fire the event.
            BannerOffset.Enable();
        }

        private void OnDisable()
        {
            // Unsubscribe, cancel any in-flight poll, and restore the frame to its design-time
            // baseline (ApplyBannerCanvasHeight(0)) so every reopen starts from a clean position.
            // Combined with the absolute apply, this makes it impossible for the banner offset to
            // accumulate across repeated opens, and guarantees any later baseline (re)capture reads
            // the true design value, never an already-offset one.
            BannerOffset.Disable();
        }

        // Auto-resolve the content child the same way PopupAnimator does: first child, skipping a
        // leading "Dim" overlay. No-op once a frame has been resolved or set explicitly. A resolved
        // frame that isn't offsettable (see IsOffsettableFrame) is dropped to null so this component
        // stays a no-op for that popup.
        private void ResolveFrameIfNeeded()
        {
            if (_frameResolved) return;
            _frameResolved = true;

            Transform panel = null;
            if (transform.childCount > 0)
            {
                panel = transform.GetChild(0);
                if (panel.name == DimChildName && transform.childCount > 1)
                    panel = transform.GetChild(1);
            }

            var rt = panel as RectTransform;
            _frame = IsOffsettableFrame(rt) ? rt : null;
            if (rt != null && _frame == null)
                LogManager.Log($"[BannerOffset][{name}] Frame '{rt.name}' is not vertically stretched — skipping banner offset for this popup.");
        }

        // True only when raising offsetMin.y cleanly lifts the frame's bottom edge — i.e. the frame is
        // vertically stretched (anchorMin.y == 0, anchorMax.y == 1), the layout that offsetMin.y is a
        // bottom inset of. Center-anchored / fixed-size dialog frames (anchorMin.y == anchorMax.y) are
        // rejected: writing offsetMin.y there shifts/resizes the rect instead of moving it and, with a
        // ContentSizeFitter + per-open layout rebuilds, drifts the position upward on each reopen.
        private static bool IsOffsettableFrame(RectTransform rt) =>
            rt != null &&
            Mathf.Approximately(rt.anchorMin.y, 0f) &&
            Mathf.Approximately(rt.anchorMax.y, 1f);

        private void CaptureOriginalBottom()
        {
            if (_originalBottomCaptured || _frame == null) return;
            _frameOriginalBottom = _frame.offsetMin.y;
            _originalBottomCaptured = true;
        }

        // Raises the frame's bottom edge by canvasHeight (in canvas units) relative to its design-time
        // baseline, so the content sits just above the banner.
        private void ApplyBannerCanvasHeight(float canvasHeight)
        {
            if (_frame == null) return;
            var offsetMin = _frame.offsetMin;
            offsetMin.y = _frameOriginalBottom + canvasHeight;
            _frame.offsetMin = offsetMin;
        }
    }
}