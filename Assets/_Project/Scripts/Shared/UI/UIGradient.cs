using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Attach this to the same GameObject as a UI Image (or any Graphic).
/// Uses Unity's built-in Gradient type, so the Inspector gives you the native
/// gradient editor — starts with 2 colors, and you can add more stops anytime
/// by clicking inside the gradient bar.
/// </summary>
[RequireComponent(typeof(Graphic))]
[AddComponentMenu("UI/Effects/UI Gradient")]
public class UIGradient : BaseMeshEffect
{
    public enum GradientDirection
    {
        Vertical,
        Horizontal,
        Angle
    }

    [Tooltip("Edit color stops here. Starts with 2, click inside the bar to add more.")]
    [SerializeField]
    private Gradient gradient = new Gradient
    {
        colorKeys = new[]
        {
            new GradientColorKey(Color.white, 0f),
            new GradientColorKey(Color.blue, 1f)
        },
        alphaKeys = new[]
        {
            new GradientAlphaKey(1f, 0f),
            new GradientAlphaKey(1f, 1f)
        }
    };

    [SerializeField] private GradientDirection direction = GradientDirection.Vertical;

    [Tooltip("Only used when Direction is set to Angle. 0 = left-to-right, 90 = bottom-to-top.")]
    [Range(0f, 360f)]
    [SerializeField] private float angle = 0f;

    public Gradient Gradient
    {
        get => gradient;
        set { gradient = value; graphic.SetVerticesDirty(); }
    }

    public GradientDirection Direction
    {
        get => direction;
        set { direction = value; graphic.SetVerticesDirty(); }
    }

    public float Angle
    {
        get => angle;
        set { angle = value; graphic.SetVerticesDirty(); }
    }

    public override void ModifyMesh(VertexHelper vh)
    {
        if (!IsActive() || gradient == null) return;

        int count = vh.currentVertCount;
        if (count == 0) return;

        var vertex = new UIVertex();

        // Find bounds of the mesh
        float minX = float.MaxValue, maxX = float.MinValue;
        float minY = float.MaxValue, maxY = float.MinValue;

        for (int i = 0; i < count; i++)
        {
            vh.PopulateUIVertex(ref vertex, i);
            var pos = vertex.position;
            if (pos.x < minX) minX = pos.x;
            if (pos.x > maxX) maxX = pos.x;
            if (pos.y < minY) minY = pos.y;
            if (pos.y > maxY) maxY = pos.y;
        }

        float width = maxX - minX;
        float height = maxY - minY;

        // Precompute direction vector for angle mode
        float rad = angle * Mathf.Deg2Rad;
        Vector2 dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
        Vector2 center = new Vector2((minX + maxX) * 0.5f, (minY + maxY) * 0.5f);
        float halfDiagProjection = Mathf.Abs(dir.x) * width * 0.5f + Mathf.Abs(dir.y) * height * 0.5f;

        for (int i = 0; i < count; i++)
        {
            vh.PopulateUIVertex(ref vertex, i);

            float t;
            switch (direction)
            {
                case GradientDirection.Horizontal:
                    t = width > 0f ? (vertex.position.x - minX) / width : 0f;
                    break;

                case GradientDirection.Angle:
                    Vector2 relative = (Vector2)vertex.position - center;
                    float projection = Vector2.Dot(relative, dir);
                    t = halfDiagProjection > 0f
                        ? (projection + halfDiagProjection) / (2f * halfDiagProjection)
                        : 0f;
                    break;

                case GradientDirection.Vertical:
                default:
                    t = height > 0f ? (vertex.position.y - minY) / height : 0f;
                    break;
            }

            Color gradientColor = gradient.Evaluate(Mathf.Clamp01(t));
            vertex.color = gradientColor * vertex.color; // multiply keeps existing alpha/tint from the Image
            vh.SetUIVertex(vertex, i);
        }
    }

#if UNITY_EDITOR
    protected override void OnValidate()
    {
        base.OnValidate();
        if (graphic != null) graphic.SetVerticesDirty();
    }
#endif
}
