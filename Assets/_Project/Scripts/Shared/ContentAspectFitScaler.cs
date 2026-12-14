using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Attach to any GameObject and assign a content RectTransform that was laid out for
    /// <see cref="referenceResolution"/> (default 1080x1920). On devices whose aspect ratio
    /// differs from the reference (e.g. iPad/tablets, which are closer to 3:4 or 4:3), the
    /// CanvasScaler's "match width" behaviour leaves less vertical room than the content was
    /// designed for, cropping the top/bottom. This scales the target down uniformly so the
    /// whole content fits inside the visible canvas area instead of being cropped.
    /// </summary>
    public class ContentAspectFitScaler : MonoBehaviour
    {
        [Tooltip("RectTransform whose content was authored for referenceResolution. It will be scaled (localScale) to fit other aspect ratios.")]
        [SerializeField] private RectTransform target;

        [Tooltip("Resolution the target's layout was originally designed for. Scale is 1x1x1 when the canvas matches this aspect ratio exactly.")]
        [SerializeField] private Vector2 referenceResolution = new Vector2(1080f, 1920f);

        [Tooltip("If false (default), the target is only ever scaled down to avoid cropping on shorter/wider screens, never scaled up past 1x on taller ones.")]
        [SerializeField] private bool allowUpscale = false;

        private RectTransform _canvasRect;
        private Vector2 _lastCanvasSize;

        private void OnEnable()
        {
            CacheCanvasRect();
            Recalculate();
        }

        private void Update()
        {
            if (_canvasRect == null)
            {
                CacheCanvasRect();
                if (_canvasRect == null)
                    return;
            }

            if (_canvasRect.rect.size != _lastCanvasSize)
                Recalculate();
        }

        private void CacheCanvasRect()
        {
            if (target == null)
            {
                LogManager.LogWarning($"[ContentAspectFitScaler] '{name}': target RectTransform is not assigned.");
                return;
            }

            var canvas = target.GetComponentInParent<Canvas>();
            _canvasRect = canvas != null ? canvas.rootCanvas.GetComponent<RectTransform>() : null;

            if (_canvasRect == null)
                LogManager.LogWarning($"[ContentAspectFitScaler] '{name}': could not find a parent Canvas for target.");
        }

        /// <summary>
        /// Recomputes and applies the fit scale. Safe to call manually after reparenting
        /// the target or changing referenceResolution at runtime.
        /// </summary>
        public void Recalculate()
        {
            if (target == null || _canvasRect == null)
                return;

            var size = _canvasRect.rect.size;
            _lastCanvasSize = size;

            if (referenceResolution.x <= 0f || referenceResolution.y <= 0f || size.x <= 0f || size.y <= 0f)
                return;

            // "Contain" fit: shrink to whichever axis is more constrained relative to the
            // reference, so the full content is always visible with no cropping.
            float scale = Mathf.Min(size.x / referenceResolution.x, size.y / referenceResolution.y);
            if (!allowUpscale)
                scale = Mathf.Min(scale, 1f);

            target.localScale = new Vector3(scale, scale, scale);
        }
    }
}
