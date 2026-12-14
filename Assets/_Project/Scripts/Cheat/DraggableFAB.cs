using System;
using Spiro.Shared;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Spiro.Cheat
{
    /// <summary>
    /// Makes the FAB button freely draggable anywhere on screen.
    ///
    /// • Drag  → repositions the button; clamps inside canvas bounds.
    /// • Tap   → fires <see cref="OnTap"/>.
    ///           Unity automatically suppresses <c>OnPointerClick</c> when the pointer
    ///           has moved beyond the drag threshold, so no manual flag is needed.
    /// • Position is persisted in PlayerPrefs across sessions.
    ///
    /// ⚠ IMPORTANT: <see cref="IBeginDragHandler"/> MUST be present alongside
    ///   <see cref="IDragHandler"/>.  Unity's EventSystem chooses the drag target
    ///   by searching for <c>IBeginDragHandler</c>; without it <c>OnDrag</c> is
    ///   never routed to this object.
    ///
    /// Requires the FAB RectTransform to use a centre anchor + centre pivot
    /// (anchorMin = anchorMax = pivot = 0.5, 0.5) so that anchoredPosition
    /// equals canvas-local offset from the centre, matching the delta returned
    /// by <see cref="RectTransformUtility.ScreenPointToLocalPointInRectangle"/>.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public class DraggableFAB : MonoBehaviour,
        IPointerDownHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
    {
        // ── Events ─────────────────────────────────────────────────────────────
        /// <summary>
        /// Fired on a clean tap.
        /// Unity suppresses <c>OnPointerClick</c> automatically when a drag occurred,
        /// so this event is only raised when the user did not drag.
        /// </summary>
        public event Action OnTap;

        // ── Keys now centralised in SaveManager ────────────────────────────────

        // ── Private state ──────────────────────────────────────────────────────
        private RectTransform _rt;
        private RectTransform _canvasRT;

        // Captured on BeginDrag so OnDrag delta is always relative to drag-start
        private Vector2 _pointerStartLocal;
        private Vector2 _fabStartAnchored;

        // Set true as soon as a drag gesture starts; reset on every new press.
        // Gates OnPointerClick so releasing after a drag never opens the panel.
        private bool _wasDragged;

        // ── Lifecycle ──────────────────────────────────────────────────────────

        private void Awake()
        {
            _rt = GetComponent<RectTransform>();

            // Walk up to find the root Canvas's RectTransform
            var canvas = GetComponentInParent<Canvas>();
            _canvasRT  = canvas != null ? canvas.GetComponent<RectTransform>() : null;

            LoadPosition();
        }

        // Reset the drag flag at the very start of each new touch/click interaction.
        public void OnPointerDown(PointerEventData e)
        {
            _wasDragged = false;
        }

        // ── IBeginDragHandler ─────────────────────────────────────────────────
        // ⚠ Required — Unity resolves pointerEvent.pointerDrag by looking for
        //   IBeginDragHandler.  OnDrag will NOT fire without this.

        public void OnBeginDrag(PointerEventData e)
        {
            _wasDragged = true;   // mark: this interaction is a drag, not a tap
            _fabStartAnchored = _rt.anchoredPosition;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _canvasRT, e.position, e.pressEventCamera, out _pointerStartLocal);
        }

        // ── IDragHandler ──────────────────────────────────────────────────────

        public void OnDrag(PointerEventData e)
        {
            if (_canvasRT == null) return;

            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _canvasRT, e.position, e.pressEventCamera, out Vector2 localPoint);

            _rt.anchoredPosition = _fabStartAnchored + (localPoint - _pointerStartLocal);
            ClampToCanvas();
        }

        // ── IEndDragHandler ───────────────────────────────────────────────────

        public void OnEndDrag(PointerEventData e)
        {
            ClampToCanvas();
            SavePosition();
        }

        // ── IPointerClickHandler ──────────────────────────────────────────────
        // Unity automatically suppresses this when the pointer dragged past the
        // EventSystem.pixelDragThreshold, so we use it directly as the tap handler.

        public void OnPointerClick(PointerEventData e)
        {
            if (!_wasDragged)
                OnTap?.Invoke();
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private void ClampToCanvas()
        {
            if (_canvasRT == null) return;

            Rect    canvasRect = _canvasRT.rect;
            Vector2 halfSize   = _rt.sizeDelta * 0.5f;

            var pos = _rt.anchoredPosition;
            pos.x = Mathf.Clamp(pos.x, canvasRect.xMin + halfSize.x, canvasRect.xMax - halfSize.x);
            pos.y = Mathf.Clamp(pos.y, canvasRect.yMin + halfSize.y, canvasRect.yMax - halfSize.y);
            _rt.anchoredPosition = pos;
        }

        private void SavePosition()
        {
            var d = SaveManager.Get<CheatSaveData>();
            d.fabPosX = _rt.anchoredPosition.x;
            d.fabPosY = _rt.anchoredPosition.y;
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        private void LoadPosition()
        {
            var d = SaveManager.Get<CheatSaveData>();
            if (d.fabPosX.HasValue && d.fabPosY.HasValue)
            {
                _rt.anchoredPosition = new Vector2(d.fabPosX.Value, d.fabPosY.Value);
            }
        }
    }
}
