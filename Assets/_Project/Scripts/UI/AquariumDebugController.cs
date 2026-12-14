using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Debug overlay controller for the VisualTest scene.
/// Attach to any scene GameObject alongside VisualTestScene.
/// </summary>
public class AquariumDebugController : MonoBehaviour
{
    // Now a persistent global service (created by LoadingSceneManager) rather than a
    // scene-embedded Inspector reference.
    private static FishBoidManager fishBoidManager => FishBoidManager.Instance;

    // ─── Repulsion Zone Circles ───────────────────────────────────────────────

    [Header("Repulsion Zones")]
    [Tooltip("Show Repulsion Circles")]
    [SerializeField] private bool showRepulsionCircles;

    [SerializeField, Range(32, 128), Tooltip("Circle Segments")]
    private int circleSegments = 64;

    private readonly List<LineRenderer> repulsionCircleRenderers = new();

    // ─── Fish Band Visibility ─────────────────────────────────────────────────

    [Header("Fish Bands")]
    [Tooltip("Background Visible")]
    [SerializeField] private bool bgVisible = true;

    [Tooltip("Midground Visible")]
    [SerializeField] private bool mgVisible = true;

    [Tooltip("Foreground Visible")]
    [SerializeField] private bool fgVisible = true;

    private bool prevBgVisible = true;
    private bool prevMgVisible = true;
    private bool prevFgVisible = true;

    // ─── Debug Arrows ─────────────────────────────────────────────────────────

    [Header("Debug Arrows")]
    [Tooltip("Show MG Arrows (velocity + repulsion)")]
    [SerializeField] private bool showDebugArrows;

    [SerializeField, Range(0.1f, 2f)]
    private float velocityArrowScale = 0.4f;

    [SerializeField, Range(10f, 500f)]
    private float repulsionArrowScale = 100f;

    private bool prevShowDebugArrows;

    // ─── Diagnostic Logging ───────────────────────────────────────────────────

    [Header("Diagnostics")]
    [Tooltip("1/sec Repulsion Log")]
    [SerializeField] private bool enableDiagnosticLog;

    private bool prevEnableDiagnosticLog;

    // ─── Boundary Visualization ─────────────────────────────────────────────

    [Header("Boundary Visualization")]
    [Tooltip("Show Boundaries")]
    [SerializeField] private bool showBoundaryVisualization;

    private bool prevShowBoundaryVisualization;

    // ─── GL Materials ─────────────────────────────────────────────────────────

    private Material glMaterial;

    void Awake()
    {
        // Unlit color shader for GL drawing
        var shader = Shader.Find("Hidden/Internal-Colored");
        glMaterial = new Material(shader)
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        glMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        glMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        glMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
        glMaterial.SetInt("_ZWrite", 0);
    }

    void Update()
    {
        if (!fishBoidManager) return;

        // Band visibility toggling (react to Inspector changes)
        if (bgVisible != prevBgVisible)
        {
            fishBoidManager.OnDebugToggleFishBandVisible("bg", bgVisible);
            prevBgVisible = bgVisible;
        }
        if (mgVisible != prevMgVisible)
        {
            fishBoidManager.OnDebugToggleFishBandVisible("mg", mgVisible);
            prevMgVisible = mgVisible;
        }
        if (fgVisible != prevFgVisible)
        {
            fishBoidManager.OnDebugToggleFishBandVisible("fg", fgVisible);
            prevFgVisible = fgVisible;
        }

        // Debug arrows toggle
        if (showDebugArrows != prevShowDebugArrows)
        {
            fishBoidManager.OnDebugToggleFishArrows(showDebugArrows);
            prevShowDebugArrows = showDebugArrows;
        }

        // Diagnostic log toggle — piggybacks on debug arrows in FishBoidManager
        // (diagnostics run only when arrows are enabled)
        if (enableDiagnosticLog != prevEnableDiagnosticLog)
        {
            if (enableDiagnosticLog && !showDebugArrows)
            {
                // Enable arrows implicitly — diagnostics require them
                showDebugArrows = true;
                fishBoidManager.OnDebugToggleFishArrows(true);
                prevShowDebugArrows = true;
            }
            prevEnableDiagnosticLog = enableDiagnosticLog;
        }

        // Repulsion circles
        UpdateRepulsionCircles();
    }

    // ─── Repulsion Circles (LineRenderer-based) ───────────────────────────────

    private void UpdateRepulsionCircles()
    {
        if (!showRepulsionCircles)
        {
            HideAllCircles();
            return;
        }

        var anchors = RepulsionAnchorRegistry.GetAll();
        float radius = fishBoidManager.RepulsionRadius;

        // Ensure we have enough LineRenderers
        while (repulsionCircleRenderers.Count < anchors.Count)
        {
            var circleGO = new GameObject($"RepulsionCircle_{repulsionCircleRenderers.Count}");
            circleGO.transform.SetParent(transform, false);
            var lr = circleGO.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = true;
            lr.startWidth = 0.05f;
            lr.endWidth = 0.05f;
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = new Color(1f, 0.24f, 0.24f, 0.6f);
            lr.endColor = new Color(1f, 0.24f, 0.24f, 0.6f);
            lr.sortingOrder = 999;
            repulsionCircleRenderers.Add(lr);
        }

        for (int i = 0; i < repulsionCircleRenderers.Count; i++)
        {
            if (i < anchors.Count)
            {
                var lr = repulsionCircleRenderers[i];
                lr.gameObject.SetActive(true);
                SetCirclePositions(lr, anchors[i].Pos, radius);
            }
            else
            {
                repulsionCircleRenderers[i].gameObject.SetActive(false);
            }
        }
    }

    private void SetCirclePositions(LineRenderer lr, Vector2 center, float radius)
    {
        lr.positionCount = circleSegments;
        float step = 2f * Mathf.PI / circleSegments;
        for (int i = 0; i < circleSegments; i++)
        {
            float angle = i * step;
            float x = center.x + Mathf.Cos(angle) * radius;
            float y = center.y + Mathf.Sin(angle) * radius;
            lr.SetPosition(i, new Vector3(x, y, 0f));
        }
    }

    private void HideAllCircles()
    {
        foreach (var lr in repulsionCircleRenderers)
        {
            if (lr) lr.gameObject.SetActive(false);
        }
    }

    // ─── Debug Arrows (GL.Lines in Game view) ─────────────────────────────────

    void OnRenderObject()
    {
        bool drawArrows = showDebugArrows && fishBoidManager;
        bool drawBounds = showBoundaryVisualization && CameraBounds.IsInitialized;
        if (!drawArrows && !drawBounds) return;

        glMaterial.SetPass(0);
        GL.PushMatrix();
        GL.MultMatrix(Matrix4x4.identity);
        GL.Begin(GL.LINES);

        if (drawArrows)
            DrawDebugArrows();

        if (drawBounds)
            DrawBoundaryRects();

        GL.End();
        GL.PopMatrix();
    }

    private void DrawDebugArrows()
    {
        var views = fishBoidManager.GetAllFishViewsFlat();

        foreach (var view in views)
        {
            var comp = view as MonoBehaviour;
            if (!comp || !comp.gameObject) continue;

            // Only draw for MG fish
            var band = comp.GetComponent<FishBandController>();
            if (!band || band.GetCurrentBand() != ZIndexConfig.BAND_MG) continue;

            var pos = (Vector2)comp.transform.localPosition;

            // Cyan velocity arrow
            var vel = fishBoidManager.GetInternalVelocityFor(view);
            if (vel.HasValue && vel.Value.sqrMagnitude > 0.0001f)
            {
                var tip = pos + vel.Value * velocityArrowScale;
                DrawArrow(pos, tip, Color.cyan);
            }

            // Yellow repulsion arrow
            var force = fishBoidManager.GetLastRepulsionFor(view);
            if (force.HasValue && force.Value.sqrMagnitude > 0.0001f)
            {
                var tip = pos + force.Value * repulsionArrowScale;
                DrawArrow(pos, tip, Color.yellow);
            }
        }
    }

    private void DrawBoundaryRects()
    {
        // Green — SafeBounds (visible area)
        DrawRect(
            -CameraBounds.HalfWidth, -CameraBounds.HalfHeight,
             CameraBounds.HalfWidth,  CameraBounds.HalfHeight,
            Color.green);

        // Yellow — MovementBounds (1.4× expanded physics boundary)
        float mHalfW = CameraBounds.HalfWidth * 1.4f;
        float mHalfH = CameraBounds.HalfHeight * 1.4f;
        DrawRect(-mHalfW, -mHalfH, mHalfW, mHalfH, Color.yellow);
    }

    private void DrawRect(float minX, float minY, float maxX, float maxY, Color color)
    {
        GL.Color(color);
        // Bottom
        GL.Vertex3(minX, minY, 0f); GL.Vertex3(maxX, minY, 0f);
        // Right
        GL.Vertex3(maxX, minY, 0f); GL.Vertex3(maxX, maxY, 0f);
        // Top
        GL.Vertex3(maxX, maxY, 0f); GL.Vertex3(minX, maxY, 0f);
        // Left
        GL.Vertex3(minX, maxY, 0f); GL.Vertex3(minX, minY, 0f);
    }

    private void DrawArrow(Vector2 from, Vector2 to, Color color)
    {
        GL.Color(color);
        GL.Vertex3(from.x, from.y, 0f);
        GL.Vertex3(to.x, to.y, 0f);

        // Arrowhead
        var dir = (to - from);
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

    // ─── Inspector Context Menu Actions ────────────────────────────────────────

    [ContextMenu("Toggle Repulsion Circles")]
    private void ToggleRepulsionCircles()
    {
        showRepulsionCircles = !showRepulsionCircles;
    }

    [ContextMenu("Toggle BG")]
    private void ToggleBG() { bgVisible = !bgVisible; }

    [ContextMenu("Toggle MG")]
    private void ToggleMG() { mgVisible = !mgVisible; }

    [ContextMenu("Toggle FG")]
    private void ToggleFG() { fgVisible = !fgVisible; }

    [ContextMenu("Toggle Debug Arrows")]
    private void ToggleDebugArrows()
    {
        showDebugArrows = !showDebugArrows;
    }

    [ContextMenu("Toggle Boundaries")]
    private void ToggleBoundaryVisualization()
    {
        showBoundaryVisualization = !showBoundaryVisualization;
    }

    [ContextMenu("Toggle Diagnostic Log")]
    private void ToggleDiagnosticLog()
    {
        enableDiagnosticLog = !enableDiagnosticLog;
    }

    [ContextMenu("Log Repulsion State Now")]
    private void LogRepulsionStateNow()
    {
        if (!fishBoidManager) return;
        var tops = RepulsionAnchorRegistry.GetAll();
        LogManager.Log($"[Debug] Repulsion anchors: {tops.Count}, Radius: {fishBoidManager.RepulsionRadius}, Strength: {fishBoidManager.RepulsionStrength}");
        foreach (var top in tops)
        {
            LogManager.Log($"  Anchor: {top.Id} at ({top.Pos.x:F1}, {top.Pos.y:F1})");
        }
        LogManager.Log($"[Debug] Total fish: {fishBoidManager.GetAllFishViewsFlat().Count}");
    }

    void OnDestroy()
    {
        if (glMaterial) DestroyImmediate(glMaterial);
        foreach (var lr in repulsionCircleRenderers)
        {
            if (lr) Destroy(lr.gameObject);
        }
        repulsionCircleRenderers.Clear();
    }
}
