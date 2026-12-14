using UnityEngine;

/// <summary>
/// Attach this to any GameObject to get Up/Down buttons in the Inspector
/// that reorder it among its siblings in the Hierarchy.
/// </summary>
public class HierarchyMover : MonoBehaviour
{
    public void MoveUp()
    {
        int index = transform.GetSiblingIndex();
        if (index > 0)
            transform.SetSiblingIndex(index - 1);
    }

    public void MoveDown()
    {
        int index = transform.GetSiblingIndex();
        int lastIndex = transform.parent != null
            ? transform.parent.childCount - 1
            : transform.gameObject.scene.rootCount - 1;

        if (index < lastIndex)
            transform.SetSiblingIndex(index + 1);
    }
}
