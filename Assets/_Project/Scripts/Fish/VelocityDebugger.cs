using UnityEngine;

/// <summary>
/// Standalone component for visualizing fish velocity as an arrow in the Scene view.
/// Attach to a fish GameObject or a dedicated debug node.
/// Updated each frame by FishViewRenderer or FishBoidManager.
/// </summary>
public class VelocityDebugger : MonoBehaviour
{
    [SerializeField] private bool showArrows = true;
    [SerializeField] private float arrowScale = 1.0f;
    [SerializeField] private float arrowheadSize = 15f;
    [SerializeField] private Color arrowColor = Color.red;

    private Vector2 lastVelocity;
    private Vector2 lastWorldPosition;
    private bool hasData;

    /// <summary>
    /// Update velocity visualization data.
    /// Called by FishViewRenderer or FishBoidManager every frame.
    /// </summary>
    public void UpdateVelocity(Vector2 velocity, Vector2 worldPosition)
    {
        lastVelocity = velocity;
        lastWorldPosition = worldPosition;
        hasData = true;
    }

    public void SetShowArrows(bool show)
    {
        showArrows = show;
    }

#if UNITY_EDITOR
    void OnDrawGizmos()
    {
        if (!showArrows || !hasData) return;

        float arrowLength = lastVelocity.magnitude * arrowScale;
        if (arrowLength < 1f) return;

        var origin = (Vector3)lastWorldPosition;
        var direction = ((Vector3)lastVelocity).normalized;
        var tip = origin + direction * arrowLength;

        Gizmos.color = arrowColor;

        // Arrow shaft
        Gizmos.DrawLine(origin, tip);

        // Arrowhead (two lines forming a V)
        float angle = Mathf.Atan2(direction.y, direction.x);
        float headAngle = 0.5f; // radians (~28 degrees)

        var left = tip - new Vector3(
            Mathf.Cos(angle + headAngle),
            Mathf.Sin(angle + headAngle),
            0f) * arrowheadSize;

        var right = tip - new Vector3(
            Mathf.Cos(angle - headAngle),
            Mathf.Sin(angle - headAngle),
            0f) * arrowheadSize;

        Gizmos.DrawLine(tip, left);
        Gizmos.DrawLine(tip, right);
    }
#endif
}
