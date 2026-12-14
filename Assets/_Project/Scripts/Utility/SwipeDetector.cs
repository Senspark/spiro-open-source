using System;
using UnityEngine;
using UnityEngine.EventSystems;

public class SwipeDetector : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    public Action onSwipeLeftCallback;
    public Action onSwipeRightCallback;

    private float swipeThreshold = 50f;
    private Vector2 touchStartPos;
    private bool swipeDetected;

    public void OnBeginDrag(PointerEventData eventData)
    {
        touchStartPos = eventData.position;
        swipeDetected = false;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (swipeDetected) return;

        Vector2 currentPos = eventData.position;
        float dx = currentPos.x - touchStartPos.x;
        float dy = currentPos.y - touchStartPos.y;

        if (Mathf.Abs(dx) > Mathf.Abs(dy) && Mathf.Abs(dx) > swipeThreshold)
        {
            swipeDetected = true;

            if (dx > 0) onSwipeRightCallback?.Invoke();
            else onSwipeLeftCallback?.Invoke();
        }
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        swipeDetected = false;
    }
}
