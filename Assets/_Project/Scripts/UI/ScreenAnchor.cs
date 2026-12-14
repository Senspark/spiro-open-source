using UnityEngine;

/// <summary>
/// Positions a world-space Transform relative to screen bounds,
/// replicating Cocos Creator cc.Widget anchoring for non-UI nodes.
///
/// Uses CameraBounds (orthographic camera size × aspect) as the
/// alignment frame — matching how cc.Widget aligns relative to
/// the Cocos Canvas, while adapting to any screen dimension.
///
/// Runs once at Start — call Apply() again if needed.
/// </summary>
public class ScreenAnchor : MonoBehaviour
{
    [Header("Alignment Flags")]
    [SerializeField] bool alignLeft;
    [SerializeField] bool alignRight;
    [SerializeField] bool alignTop;
    [SerializeField] bool alignBottom;
    [SerializeField] bool alignHCenter;
    [SerializeField] bool alignVCenter;

    [Header("Margins (Cocos pixels, edge-to-edge)")]
    [SerializeField] float marginLeft;
    [SerializeField] float marginRight;
    [SerializeField] float marginTop;
    [SerializeField] float marginBottom;
    [SerializeField] float horizontalCenter;
    [SerializeField] float verticalCenter;

    [Header("Node dimensions (Cocos pixels)")]
    [SerializeField] float nodeWidth;
    [SerializeField] float nodeHeight;
    [SerializeField] float anchorX = 0.5f;
    [SerializeField] float anchorY = 0.5f;

    const float PPU = 100f;

    void Start()
    {
        Apply();
    }

    public void Apply()
    {
        if (!CameraBounds.IsInitialized)
        {
            LogManager.LogWarning($"ScreenAnchor: CameraBounds not initialized for '{name}'");
            return;
        }

        float halfW = CameraBounds.HalfWidth;
        float halfH = CameraBounds.HalfHeight;

        var pos = transform.localPosition;

        // Horizontal
        if (alignLeft && alignRight)
        {
            float leftEdge = -halfW + marginLeft / PPU;
            float rightEdge = halfW - marginRight / PPU;
            pos.x = Mathf.Lerp(leftEdge, rightEdge, anchorX);
        }
        else if (alignLeft)
        {
            float leftEdge = -halfW + marginLeft / PPU;
            pos.x = leftEdge + nodeWidth * anchorX / PPU;
        }
        else if (alignRight)
        {
            float rightEdge = halfW - marginRight / PPU;
            pos.x = rightEdge - nodeWidth * (1f - anchorX) / PPU;
        }
        else if (alignHCenter)
        {
            pos.x = horizontalCenter / PPU;
        }

        // Vertical
        if (alignTop && alignBottom)
        {
            float bottomEdge = -halfH + marginBottom / PPU;
            float topEdge = halfH - marginTop / PPU;
            pos.y = Mathf.Lerp(bottomEdge, topEdge, anchorY);
        }
        else if (alignBottom)
        {
            float bottomEdge = -halfH + marginBottom / PPU;
            pos.y = bottomEdge + nodeHeight * anchorY / PPU;
        }
        else if (alignTop)
        {
            float topEdge = halfH - marginTop / PPU;
            pos.y = topEdge - nodeHeight * (1f - anchorY) / PPU;
        }
        else if (alignVCenter)
        {
            pos.y = verticalCenter / PPU;
        }

        transform.localPosition = pos;
    }
}
