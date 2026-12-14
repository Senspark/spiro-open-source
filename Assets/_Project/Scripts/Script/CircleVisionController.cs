using UnityEngine;
using UnityEngine.UI;

[ExecuteAlways]
public class CircleVisionController : MonoBehaviour
{
    public static CircleVisionController ActiveController { get; private set; }

    public Image targetImage;
    [SerializeField] private Material sourceMaterial; // ← assign the original in Inspector
    
    [Header("Pivot Target")]
    public RectTransform pivotTarget;

    [Tooltip("When ON, the circle is sized from the pivot's resolved rect (its real on-screen height) " +
             "instead of its sizeDelta, and BOTH axes are driven off that height so the mask keeps its " +
             "round shape. This lets you stretch the pivot's anchors to min 0 / max 1 (height priority) " +
             "and have the circle grow from the bottom to the top of the screen. OFF = legacy sizeDelta " +
             "width/height behaviour.")]
    public bool fitToPivotHeight = false;

    private Material runtimeMat;
    private float sizeX = 200f;
    private float sizeY = 200f;
    private Vector2 center = new Vector2(0.5f, 0.5f);

    void OnEnable()
    {
        ActiveController = this;
        Init();
        Apply();
    }

    void OnValidate()
    {
        Init();
        Apply();
    }

    void OnDisable()
    {
        if (ActiveController == this)
            ActiveController = null;
        Cleanup();
    }

    void OnDestroy()
    {
        Cleanup();
    }

    void Init()
    {
        if (targetImage == null || sourceMaterial == null) return;

        // Only create if we don't have one, or it was destroyed
        if (runtimeMat == null)
        {
            runtimeMat = Instantiate(sourceMaterial); // always from the ORIGINAL
            runtimeMat.name = sourceMaterial.name + "_Runtime";
        }

        targetImage.material = runtimeMat;
    }

    void Cleanup()
    {
        if (runtimeMat != null)
        {
            DestroyImmediate(runtimeMat);
            runtimeMat = null;
        }

        // Restore original material
        if (targetImage != null && sourceMaterial != null)
            targetImage.material = sourceMaterial;
    }

    void Update()
    {
        if (pivotTarget != null)
        {
            SetCenterFromRectTransform(pivotTarget);
            if (fitToPivotHeight)
            {
                // sizeDelta collapses to ~0 when the pivot's anchors are stretched (min 0 / max 1),
                // which would make the mask disappear; rect.height is the real resolved height in
                // either anchoring mode. Drive BOTH axes off the height so the mask stays a circle as
                // it grows from the bottom to the top of the screen (height priority).
                float h = pivotTarget.rect.height;
                sizeX = h;
                sizeY = h;
            }
            else
            {
                sizeX = pivotTarget.sizeDelta.x;
                sizeY = pivotTarget.sizeDelta.y;
            }
        }
        Apply();
    }

    void Apply()
    {
        if (runtimeMat == null) return;

        Rect rect = targetImage.rectTransform.rect;
        float w = rect.width > 0 ? rect.width : Screen.width;
        float h = rect.height > 0 ? rect.height : Screen.height;

        runtimeMat.SetFloat("_SizeX", sizeX);
        runtimeMat.SetFloat("_SizeY", sizeY);
        runtimeMat.SetVector("_RectSize", new Vector4(w, h, 0, 0));
        runtimeMat.SetVector("_Center", new Vector4(center.x, center.y, 0, 0));

        if (!Application.isPlaying)
            targetImage.SetMaterialDirty();
    }

    public Vector2 Center
    {
        get => center;
        set { center = value; Apply(); }
    }

    // Set pivot from a screen-space pixel position (e.g. Input.mousePosition or a UI element's screen pos)
    public void SetCenterFromScreenPoint(Vector2 screenPoint)
    {
        if (targetImage == null) return;
        RectTransform rt = targetImage.rectTransform;
        Canvas canvas = targetImage.canvas;
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera : null;

        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, screenPoint, cam, out Vector2 local))
        {
            Rect rect = rt.rect;
            center = new Vector2(
                (local.x - rect.xMin) / rect.width,
                (local.y - rect.yMin) / rect.height
            );
        }
    }

    // Set pivot to follow another RectTransform (e.g. a UI element at any screen size)
    public void SetCenterFromRectTransform(RectTransform target)
    {
        if (target == null || targetImage == null) return;
        Canvas canvas = targetImage.canvas;
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera : null;
        Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(cam, target.position);
        SetCenterFromScreenPoint(screenPoint);
    }

    public void SetSize(float x, float y)
    {
        if (runtimeMat == null) return;
        sizeX = x;
        sizeY = y;
        runtimeMat.SetFloat("_SizeX", sizeX);
        runtimeMat.SetFloat("_SizeY", sizeY);
        targetImage.SetMaterialDirty();
    }

    public bool IsScreenPointInClearArea(Vector2 screenPoint)
    {
        if (targetImage == null || sizeX <= 0f || sizeY <= 0f) return false;

        RectTransform rectTransform = targetImage.rectTransform;
        Canvas canvas = targetImage.canvas;
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera : null;

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screenPoint, cam, out Vector2 localPoint))
            return false;

        Rect rect = rectTransform.rect;
        Vector2 point = new Vector2(localPoint.x - rect.xMin, localPoint.y - rect.yMin);
        Vector2 centerPoint = Vector2.Scale(center, rect.size);
        Vector2 delta = point - centerPoint;
        float normalizedX = delta.x / (sizeX * 0.5f);
        float normalizedY = delta.y / (sizeY * 0.5f);

        return normalizedX * normalizedX + normalizedY * normalizedY <= 1f;
    }
}