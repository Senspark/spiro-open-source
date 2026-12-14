using UnityEngine;
using UnityEngine.EventSystems;

public class LandscapeController : MonoBehaviour, IDragHandler, IBeginDragHandler, IEndDragHandler
{
    private bool isDragging;
    public bool enabledDrag;
    private ICustomBehavior landscapeBehavior;

    void Awake()
    {
        // Find ICustomBehavior on this node
        var behaviors = GetComponents<MonoBehaviour>();
        foreach (var b in behaviors)
        {
            if (b is ICustomBehavior behavior)
            {
                landscapeBehavior = behavior;
                landscapeBehavior.Initialize(transform);
                break;
            }
        }
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (!enabledDrag) return;
        isDragging = true;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (!isDragging || !enabledDrag) return;
        // Drag handling — move node with touch
        transform.position += (Vector3)eventData.delta;
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        isDragging = false;
    }
}
