using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Scene controller for RepulsionTest.unity.
/// Spawns fake repulsion anchors and fish (all forced into MG band)
/// so midground repulsion steering can be tested in isolation.
/// Click anywhere to retarget all fish.
/// </summary>
public class RepulsionTestScene : MonoBehaviour
{
    // Now a persistent global service (created by LoadingSceneManager) rather than a
    // scene-embedded Inspector reference.
    private static FishBoidManager fishBoidManager => FishBoidManager.Instance;

    [SerializeField, Tooltip("Number of fake pedestal tops, evenly spaced along the X axis.")]
    private int pedestalCount = 2;

    [SerializeField, Tooltip("World-space gap between adjacent pedestal tops (Unity units, not pixels).")]
    private float pedestalSpacing = 6f;

    [SerializeField, Tooltip("Number of fish to spawn (all forced into MG band).")]
    private int numFish = 2;

    [SerializeField, Tooltip("Strength override. ~30 makes deflection overpower target-seeking (Cocos 3000px / PPU 100).")]
    private float testRepulsionStrength = 30f;

    [SerializeField, Tooltip("Multiplier on the per-frame repulsion delta for the yellow debug arrow.")]
    private float repulsionArrowScale = 100f;

    [SerializeField, Tooltip("Multiplier on fish velocity for the cyan debug arrow.")]
    private float velocityArrowScale = 0.4f;

    private readonly List<Vector2> pedestalTopPositions = new();
    private readonly List<FishVisualInfo> fishVisuals = new();

    private Material glMaterial;
    private const int CIRCLE_SEGMENTS = 64;

    private struct FishVisualInfo
    {
        public IFishView view;
        public GameObject node;
    }

    void Awake()
    {
        fishBoidManager?.LeaveScene();
        CreateSceneInfrastructure();

        var shader = Shader.Find("Hidden/Internal-Colored");
        glMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        glMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        glMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        glMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
        glMaterial.SetInt("_ZWrite", 0);
    }

    void Start()
    {
        Bootstrap().Forget();
    }

    void Update()
    {
        // Touch/click to retarget fish
        var pointer = Pointer.current;
        if (pointer != null && pointer.press.wasPressedThisFrame && fishBoidManager)
        {
            var cam = Camera.main;
            Vector2 screenPos = pointer.position.ReadValue();
            Vector3 mousePos = screenPos;
            mousePos.z = -cam.transform.position.z;
            var worldPos = (Vector2)cam.ScreenToWorldPoint(mousePos);

            LogManager.Log($"[Click] screen=({screenPos.x:F1},{screenPos.y:F1}) " +
                      $"target=({worldPos.x:F2},{worldPos.y:F2})");

            fishBoidManager.SetTargetForAllFish(worldPos, true);
        }

        UpdateTint();
    }

    /// <summary>
    /// Tints each fish from white (outside repulsion radius) to black (at pedestal center).
    /// Matches Cocos RepulsionTestScene.updateTint() behavior.
    /// </summary>
    private void UpdateTint()
    {
        if (!fishBoidManager || pedestalTopPositions.Count == 0) return;

        float radius = fishBoidManager.RepulsionRadius;
        if (radius < 0.001f) return;

        foreach (var fv in fishVisuals)
        {
            if (!fv.node) continue;
            var pos = (Vector2)fv.node.transform.localPosition;

            // Find minimum distance to any pedestal
            float minDist = float.MaxValue;
            foreach (var pedPos in pedestalTopPositions)
            {
                float dist = Vector2.Distance(pos, pedPos);
                if (dist < minDist) minDist = dist;
            }

            // Normalized proximity: 0 = outside radius, 1 = at center
            float t = Mathf.Clamp01(1f - minDist / radius);
            // Lerp from white (outside) to black (center)
            var color = Color.Lerp(Color.white, Color.black, t);

            foreach (var renderer in fv.node.GetComponentsInChildren<SpriteRenderer>())
            {
                renderer.color = color;
            }
        }
    }

    private void CreateSceneInfrastructure()
    {
        // WorldLayer is a plain Transform at world origin — fish are
        // SpriteRenderers in world space, not UI under Canvas.
        var worldLayerGO = new GameObject("WorldLayer");
        worldLayerGO.transform.position = Vector3.zero;
        WorldLayerProvider.Set(worldLayerGO.transform);
    }

    private async UniTaskVoid Bootstrap()
    {
        if (!fishBoidManager)
        {
            LogManager.LogError("RepulsionTestScene: FishBoidManager.Instance not available (LoadingSceneManager hasn't created it).");
            return;
        }

        DataManager.Instance.Initialize();
        MeditationManager.Instance.PreloadAll();
        await UniTask.Yield();

        // Force all fish into midground band for repulsion testing
        fishBoidManager.BgProbability = 0f;
        fishBoidManager.MgProbability = 1f;
        fishBoidManager.FgProbability = 0f;
        fishBoidManager.RepulsionStrength = testRepulsionStrength;

        SpawnFakePedestalTops();

        fishBoidManager.EnterScene();
        await UniTask.Yield();

        var types = fishBoidManager.GetAvailableFishTypes();
        var type = types.Count > 0 ? types[0] : FishName.Fish1;
        for (int i = 0; i < numFish; i++)
        {
            fishBoidManager.SpawnFish(type);
        }
        await UniTask.Yield();

        CollectFishVisuals();
        PositionCamera();
        LogDiagnostics();
    }

    private void PositionCamera()
    {
        var cam = Camera.main;
        if (!cam) return;

        // Camera at origin, pulled back on Z to clear near clip plane
        cam.transform.position = new Vector3(0f, 0f, -10f);
        // Ortho size = half world height in units so full tank is visible
        cam.orthographicSize = 9.6f; // 1920 / 100 / 2
    }

    private void LogDiagnostics()
    {
        var cam = Camera.main;
        if (cam)
        {
            LogManager.Log($"[Diag] Camera pos={cam.transform.position} orthoSize={cam.orthographicSize} ortho={cam.orthographic}");
            LogManager.Log($"[Diag] Camera viewportRect={cam.rect} pixelWidth={cam.pixelWidth} pixelHeight={cam.pixelHeight}");
        }
        else
        {
            LogManager.LogWarning("[Diag] No main camera found!");
        }

        LogManager.Log($"[Diag] FishBoidManager worldSize=({fishBoidManager.transform.localScale})");
        LogManager.Log($"[Diag] Available fish types: {fishBoidManager.GetAvailableFishTypes().Count}");
        LogManager.Log($"[Diag] Total fish: {fishBoidManager.GetTotalFishCount()}");

        foreach (var fv in fishVisuals)
        {
            if (!fv.node) continue;
            LogManager.Log($"[Diag] Fish pos={fv.node.transform.position} localPos={fv.node.transform.localPosition} scale={fv.node.transform.localScale}");
        }

        var worldLayer = WorldLayerProvider.Get();
        if (worldLayer)
            LogManager.Log($"[Diag] WorldLayer pos={worldLayer.position} scale={worldLayer.localScale}");
    }

    private void SpawnFakePedestalTops()
    {
        RepulsionAnchorRegistry.Clear();
        pedestalTopPositions.Clear();

        float totalSpan = (pedestalCount - 1) * pedestalSpacing;
        float startX = -totalSpan / 2f;

        for (int i = 0; i < pedestalCount; i++)
        {
            float x = startX + i * pedestalSpacing;
            var pos = new Vector2(x, 0f);
            pedestalTopPositions.Add(pos);
            RepulsionAnchorRegistry.Register($"repulsion_test_{i}", pos);
        }
    }

    private void CollectFishVisuals()
    {
        var views = fishBoidManager.GetAllFishViewsFlat();
        foreach (var view in views)
        {
            var comp = view as MonoBehaviour;
            if (!comp || !comp.gameObject) continue;
            fishVisuals.Add(new FishVisualInfo { view = view, node = comp.gameObject });
        }
    }

    // ─── Runtime GL drawing (visible in Game view) ──────────────────────────

    void OnRenderObject()
    {
        if (!fishBoidManager || !glMaterial) return;

        glMaterial.SetPass(0);
        GL.PushMatrix();
        GL.MultMatrix(Matrix4x4.identity);

        float radius = fishBoidManager.RepulsionRadius;

        // Red translucent repulsion circles
        GL.Begin(GL.LINES);
        GL.Color(new Color(1f, 0.24f, 0.24f, 0.6f));
        foreach (var center in pedestalTopPositions)
        {
            DrawGLCircle(center, radius);
        }
        GL.End();

        // Per-fish debug arrows
        GL.Begin(GL.LINES);
        foreach (var fv in fishVisuals)
        {
            if (!fv.node) continue;
            var pos = (Vector2)fv.node.transform.localPosition;

            // Cyan velocity arrow
            var vel = fishBoidManager.GetInternalVelocityFor(fv.view);
            if (vel.HasValue && vel.Value.sqrMagnitude > 0.0001f)
            {
                var tip = pos + vel.Value * velocityArrowScale;
                DrawGLArrow(pos, tip, Color.cyan);
            }

            // Yellow repulsion arrow
            var force = fishBoidManager.GetLastRepulsionFor(fv.view);
            if (force.HasValue && force.Value.sqrMagnitude > 0.0001f)
            {
                var tip = pos + force.Value * repulsionArrowScale;
                DrawGLArrow(pos, tip, Color.yellow);
            }
        }
        GL.End();

        GL.PopMatrix();
    }

    private static void DrawGLCircle(Vector2 center, float radius)
    {
        float step = 2f * Mathf.PI / CIRCLE_SEGMENTS;
        for (int i = 0; i < CIRCLE_SEGMENTS; i++)
        {
            float a0 = i * step;
            float a1 = (i + 1) * step;
            GL.Vertex3(center.x + Mathf.Cos(a0) * radius, center.y + Mathf.Sin(a0) * radius, 0f);
            GL.Vertex3(center.x + Mathf.Cos(a1) * radius, center.y + Mathf.Sin(a1) * radius, 0f);
        }
    }

    private static void DrawGLArrow(Vector2 from, Vector2 to, Color color)
    {
        GL.Color(color);
        GL.Vertex3(from.x, from.y, 0f);
        GL.Vertex3(to.x, to.y, 0f);

        var dir = to - from;
        float len = dir.magnitude;
        if (len < 0.01f) return;

        float headLen = Mathf.Max(len * 0.2f, 0.15f);
        var norm = dir / len;
        var perp = new Vector2(-norm.y, norm.x);
        var headBase = to - norm * headLen;
        var left = headBase + perp * headLen * 0.4f;
        var right = headBase - perp * headLen * 0.4f;

        GL.Vertex3(to.x, to.y, 0f);
        GL.Vertex3(left.x, left.y, 0f);
        GL.Vertex3(to.x, to.y, 0f);
        GL.Vertex3(right.x, right.y, 0f);
    }

    void OnDestroy()
    {
        RepulsionAnchorRegistry.Clear();
        SceneElementRegistry.Clear();
        FishBandRerollManager.Clear();
        FishLayerRegistry.Clear();
        WorldLayerProvider.Reset();
        if (glMaterial) DestroyImmediate(glMaterial);
    }
}
