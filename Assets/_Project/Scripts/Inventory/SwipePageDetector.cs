using UnityEngine;
using UnityEngine.EventSystems;
using Spiro.Shared;

namespace Spiro.Inventory
{
    /// <summary>
    /// Detects a horizontal swipe gesture and triggers page navigation on the
    /// nearest parent that implements <see cref="IPageNavigable"/>.
    ///
    /// Works with any paginated panel — AquariumInventoryPanel, PopupFusionInventoryMain, etc.
    ///
    /// Swipe left  → NextPage()
    /// Swipe right → PreviousPage()
    /// </summary>
    [RequireComponent(typeof(UnityEngine.UI.Image))]
    public class SwipePageDetector : MonoBehaviour,
        IBeginDragHandler, IEndDragHandler, IDragHandler
    {
        [Tooltip("Minimum horizontal drag distance (in pixels, screen-space) to trigger a page change.")]
        public float swipeThreshold = 50f;

        [Tooltip("Maximum vertical drift allowed (relative to horizontal delta) before the swipe is ignored.")]
        [Range(0f, 1f)]
        public float maxVerticalRatio = 0.75f;

        // ── Internal ──────────────────────────────────────────────────────────
        private IPageNavigable _panel;
        private Vector2        _beginPos;
        private bool           _dragging;

        // ── Lifecycle ─────────────────────────────────────────────────────────

        private void Start()
        {
            _panel = GetComponentInParent<IPageNavigable>();
            if (_panel == null)
                LogManager.LogWarning("[SwipePageDetector] No IPageNavigable found in parent hierarchy. " +
                                 "Make sure the panel implements IPageNavigable.");
        }

        // ── IDragHandler (required so IBeginDrag / IEndDrag are forwarded through the UI hierarchy) ──

        public void OnDrag(PointerEventData eventData)
        {
            // Intentionally empty — we only need Begin/End.
            // IDragHandler must be present for the event system to call
            // IBeginDragHandler / IEndDragHandler on this object.
        }

        // ── IBeginDragHandler ─────────────────────────────────────────────────

        public void OnBeginDrag(PointerEventData eventData)
        {
            _beginPos = eventData.position;
            _dragging  = true;
        }

        // ── IEndDragHandler ───────────────────────────────────────────────────

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!_dragging) return;
            _dragging = false;

            if (_panel == null) return;

            Vector2 delta = eventData.position - _beginPos;
            float absH = Mathf.Abs(delta.x);
            float absV = Mathf.Abs(delta.y);

            // Ignore if below threshold or too vertical
            if (absH < swipeThreshold) return;
            if (absV > absH * maxVerticalRatio) return;

            if (delta.x < 0f)
                _panel.NextPage();      // swipe left → go forward
            else
                _panel.PreviousPage();  // swipe right → go back
        }
    }
}

