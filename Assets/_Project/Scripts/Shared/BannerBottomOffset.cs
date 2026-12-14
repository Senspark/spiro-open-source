using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Shared bottom-banner height resolver. Tracks banner visibility (via
    /// <see cref="AdsManager.OnBannerVisibilityChanged"/>) and reports the banner's height in
    /// <b>canvas units</b> (banner pixels + safe-area bottom ÷ canvas scale factor) through the
    /// <c>applyCanvasHeight</c> callback; reports <c>0</c> whenever no banner is visible.
    ///
    /// Mirrors LoadingSceneManager's banner-offset flow: apply an immediate best-effort estimate
    /// from the adaptive banner height + safe area, then briefly poll <c>MaxSdk.GetBannerLayout()</c>
    /// for the exact height. In the editor it measures the simulated <c>BannerBottom</c> stub
    /// directly so the offset can be seen in Play mode.
    ///
    /// This is the reusable core that was originally inlined in <see cref="PopupBannerOffset"/>.
    /// Consumers decide what to do with the height:
    /// <list type="bullet">
    /// <item><see cref="PopupBannerOffset"/> raises a frame's bottom edge by it (lifts content above
    /// the banner).</item>
    /// <item><see cref="BackgroundAnimationUI"/> lowers the background image's bottom edge by it
    /// (extends the background down behind the banner so it still looks full-screen).</item>
    /// </list>
    /// Not a MonoBehaviour: the owning component drives <see cref="Enable"/> / <see cref="Disable"/>
    /// from its own OnEnable / OnDisable.
    /// </summary>
    public class BannerBottomOffset
    {
        private readonly Func<float> _scaleFactorProvider;
        private readonly Action<float> _applyCanvasHeight;
        private readonly Func<bool> _canApply;
        private readonly string _logTag;

        private CancellationTokenSource _bannerOffsetCts;

        /// <param name="canApply">Optional gate: when it returns false the resolver does no work (no
        /// estimate, no poll, no logging) — used to skip owners that currently have nothing to offset
        /// (e.g. a null / non-stretched target rect). Treated as always-true when null.</param>
        public BannerBottomOffset(Func<float> scaleFactorProvider, Action<float> applyCanvasHeight, string logTag, Func<bool> canApply = null)
        {
            _scaleFactorProvider = scaleFactorProvider;
            _applyCanvasHeight = applyCanvasHeight;
            _logTag = logTag;
            _canApply = canApply;
        }

        /// <summary>Subscribe and immediately sync the current banner state (a banner already showing
        /// when the owner enables won't re-fire the event).</summary>
        public void Enable()
        {
            AdsManager.OnBannerVisibilityChanged += OnBannerVisibilityChanged;
            SyncNow();
        }

        /// <summary>Unsubscribe, cancel any in-flight poll, and reset the consumer to its baseline
        /// (<c>applyCanvasHeight(0)</c>).</summary>
        public void Disable()
        {
            AdsManager.OnBannerVisibilityChanged -= OnBannerVisibilityChanged;
            _bannerOffsetCts?.Cancel();
            _bannerOffsetCts = null;
            _applyCanvasHeight(0f);
        }

        /// <summary>Re-evaluate the current banner state on demand (e.g. after the owner switches its
        /// target rect while already enabled).</summary>
        public void SyncNow()
        {
            var visible = AdsManager.Instance?.IsBannerVisible ?? false;
            OnBannerVisibilityChanged(visible, visible ? (AdsManager.Instance?.BannerHeightInPixels ?? 0f) : 0f);
        }

        private float ScaleFactor()
        {
            var sf = _scaleFactorProvider?.Invoke() ?? 1f;
            return sf > 0f ? sf : 1f;
        }

        private void OnBannerVisibilityChanged(bool visible, float bannerHeightPx)
        {
            _bannerOffsetCts?.Cancel();
            _bannerOffsetCts = null;

            // Nothing to offset for this owner right now (e.g. null / non-stretched target rect) —
            // skip entirely, matching the old frame-null short-circuit (no apply, no poll, no log).
            if (_canApply != null && !_canApply()) return;

            LogManager.Log($"[BannerOffset][{_logTag}] OnBannerVisibilityChanged visible={visible} bannerHeightPx={bannerHeightPx} Screen=({Screen.width}x{Screen.height})");

            if (!visible)
            {
                _applyCanvasHeight(0f);
                return;
            }

            var scaleFactor = ScaleFactor();

#if UNITY_EDITOR
            // In the editor there is no real MAX banner: MaxSdkUnityEditor spawns a stub
            // "BannerBottom(Clone)" — a fixed 168px-tall bar pinned to the bottom of the screen —
            // and MaxSdk.GetBannerLayout() returns Rect.zero, so the device poll below never gets a
            // real height (the offset would only ever use the rough adaptive estimate). Measure the
            // stub directly instead so the offset matches exactly what the simulated banner covers,
            // letting it be tested in Play mode. Skip the poll since it can't improve on this.
            if (TryGetEditorStubBannerHeightPx(out var stubHeightPx))
            {
                var stubCanvasHeight = (stubHeightPx + Screen.safeArea.y) / scaleFactor;
                LogManager.Log($"[BannerOffset][{_logTag}] Editor stub banner detected — stubHeightPx={stubHeightPx:F1} => canvasHeight={stubCanvasHeight:F2}");
                _applyCanvasHeight(stubCanvasHeight);
                return;
            }

            // visible==true but no stub banner is actually on screen (the editor sim reports the banner
            // visible yet didn't display the "BannerBottom" stub this episode). The device adaptive
            // estimate below is meaningless in-editor — using it would offset content for a banner that
            // isn't there (e.g. leave a popup frame lifted above an empty strip), which is only harmless
            // for consumers that extend downward (BackgroundAnimationUI) and visibly wrong for ones that
            // lift upward (PopupBannerOffset). Report 0 and stop; a later real visibility change re-fires
            // OnBannerVisibilityChanged and re-evaluates.
            LogManager.Log($"[BannerOffset][{_logTag}] Editor: banner reported visible but no stub on screen — applying 0 (no offset).");
            _applyCanvasHeight(0f);
            return;
#else
            var density = MaxSdkUtils.GetScreenDensity();
            var screenWidthDp = Screen.width / density;
            var adaptiveHeightDp = MaxSdkUtils.GetAdaptiveBannerHeight(screenWidthDp);
            var resolvedHeightPx = (adaptiveHeightDp > 0f) ? adaptiveHeightDp * density : (bannerHeightPx > 0f ? bannerHeightPx : 100f);
            var safeAreaBottomPx = Screen.safeArea.y;
            var totalOffsetPx = resolvedHeightPx + safeAreaBottomPx;
            var initialCanvasHeight = totalOffsetPx / scaleFactor;
            LogManager.Log($"[BannerOffset][{_logTag}] Initial estimate — scaleFactor={scaleFactor:F3} density={density:F3} screenWidthDp={screenWidthDp:F0} adaptiveHeightDp={adaptiveHeightDp:F1} resolvedHeightPx={resolvedHeightPx:F1} safeAreaBottomPx={safeAreaBottomPx:F0} => canvasHeight={initialCanvasHeight:F2}");
            _applyCanvasHeight(initialCanvasHeight);

            _bannerOffsetCts = new CancellationTokenSource();
            PollBannerPositionAsync(scaleFactor, _bannerOffsetCts.Token).Forget();
#endif
        }

        // Polls MaxSdk.GetBannerLayout() until the banner height stabilizes, then applies the exact
        // offset: bannerHeight*density + safeArea.y. Using layout.width to derive the adaptive height
        // avoids the Screen.height vs MaxSdk coordinate-origin mismatch that caused under/over-offset
        // per platform.
        private async UniTaskVoid PollBannerPositionAsync(float scaleFactor, CancellationToken token)
        {
            var density = MaxSdkUtils.GetScreenDensity();
            LogManager.Log($"[BannerOffset][{_logTag}] PollBannerPosition start — scaleFactor={scaleFactor:F3} density={density:F3} Screen.height={Screen.height}");
            float lastLayoutWidth = -1f;
            float elapsed = 0f;

            bool gotValidLayout = false;
            try
            {
                while (elapsed < 1.2f)
                {
                    await UniTask.Delay(50, cancellationToken: token);
                    elapsed += 0.05f;

                    if (AdsManager.Instance == null) continue;
                    var layout = AdsManager.Instance.GetBannerLayout();
                    if (layout.width <= 0f)
                    {
                        if (elapsed < 0.11f) // log first two attempts only to avoid spam
                            LogManager.Log($"[BannerOffset][{_logTag}] t={elapsed:F2}s layout not ready (width={layout.width})");
                        continue;
                    }
                    gotValidLayout = true;
                    if (Mathf.Approximately(layout.width, lastLayoutWidth)) continue;

                    lastLayoutWidth = layout.width;
                    var adaptiveHeightDp = MaxSdkUtils.GetAdaptiveBannerHeight(layout.width);
                    var bannerHeightPx = adaptiveHeightDp * density;
                    var safeAreaBottomPx = Screen.safeArea.y;
                    var totalOffsetPx = bannerHeightPx + safeAreaBottomPx;
                    var canvasHeight = totalOffsetPx / scaleFactor;
                    LogManager.Log($"[BannerOffset][{_logTag}] t={elapsed:F2}s layout=({layout.x},{layout.y} {layout.width}x{layout.height}pts) " +
                                   $"adaptiveHeightDp={adaptiveHeightDp:F1} bannerHeightPx={bannerHeightPx:F1}px safeAreaBottomPx={safeAreaBottomPx:F1}px => canvasHeight={canvasHeight:F2}");
                    _applyCanvasHeight(canvasHeight);
                }
            }
            catch (OperationCanceledException)
            {
                return; // superseded by a newer banner-visibility change or the owner disabling
            }

            if (!gotValidLayout)
                LogManager.LogWarning($"[BannerOffset][{_logTag}] Poll ended without a valid layout — GetBannerLayout() always returned height<=0. Using initial estimate only.");
        }

#if UNITY_EDITOR
        // Prefix of the GameObject MaxSdkUnityEditor instantiates from the "BannerBottom" prefab —
        // Unity clones it as "BannerBottom(Clone)". Matched by prefix (not an exact ==) so a stray
        // space or a future rename can't silently drop the editor simulation back to the estimate.
        private const string EditorStubBannerNamePrefix = "BannerBottom";

        // Measures the on-screen pixel height of the editor's simulated bottom banner. The stub root is
        // a Canvas; its content is that root's first RectTransform child (the full-width bar, 168px tall
        // in the prefab) on a ScreenSpaceOverlay + ConstantPixelSize canvas, so its world corners are
        // already screen pixels. Returns false when no *active* stub banner exists (stub ads disabled,
        // or the banner is currently hidden) so the caller falls back to the normal estimate/poll.
        private static bool TryGetEditorStubBannerHeightPx(out float heightPx)
        {
            heightPx = 0f;

            var stub = FindActiveEditorStubBanner();
            if (stub == null) return false;

            RectTransform bar = null;
            foreach (Transform child in stub.transform)
            {
                if (child is RectTransform rt) { bar = rt; break; }
            }
            if (bar == null) return false;

            var corners = new Vector3[4];
            bar.GetWorldCorners(corners); // [0]=bottom-left, [1]=top-left (screen pixels for overlay)
            heightPx = corners[1].y - corners[0].y;
            return heightPx > 0f;
        }

        // The stub banner root carries a Canvas, so scanning Canvases (rather than GameObject.Find,
        // which needs an exact active-object name) reliably locates it by name prefix even if the
        // "(Clone)" suffix/spacing varies. Only an object that's active in the hierarchy counts —
        // that's what "the banner is on" means in the editor.
        private static GameObject FindActiveEditorStubBanner()
        {
            var canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var canvas in canvases)
            {
                var go = canvas.gameObject;
                if (go.activeInHierarchy && go.name.StartsWith(EditorStubBannerNamePrefix, StringComparison.Ordinal))
                    return go;
            }
            return null;
        }
#endif
    }
}