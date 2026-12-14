using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// ─── Settings ────────────────────────────────────────────────────────────────

[Serializable]
public struct ColorToneSettings
{
    public Color toneColor;
    [Range(0f, 1f)]  public float intensity;
    [Range(0f, 2f)]  public float saturation;
    [Range(0f, 2f)]  public float brightness;
    [Range(0f, 2f)]  public float contrast;
    [Range(0f, 1f)]    public float vignetteStrength;
    [Range(0f, 1f)]    public float grainIntensity;
    [Range(0f, 1f)]    public float scanlineStrength;
    [Range(0f, 0.05f)] public float chromaOffset;
    [Range(0f, 16f)]   public float posterizeLevels;
    [Range(0f, 1f)]    public float edgeStrength;
    [Range(0f, 0.05f)] public float pixelSize;
    [Range(0f, 1f)]    public float thermalStrength;

    public static ColorToneSettings Default() => new ColorToneSettings
    {
        toneColor = Color.white, intensity = 0f,
        saturation = 1f, brightness = 1f, contrast = 1f,
        vignetteStrength = 0f, grainIntensity = 0f,
        scanlineStrength = 0f, chromaOffset = 0f,
        posterizeLevels = 0f, edgeStrength = 0f,
        pixelSize = 0f, thermalStrength = 0f,
    };
}

// ─── Presets ─────────────────────────────────────────────────────────────────

public enum ColorTonePreset
{
    Custom,
    Warm, Cool, Sepia, Night, Dreamlike,
    Paper, Comic, Pixel, Thermal, CRT,
}

// ─── MonoBehaviour controller ─────────────────────────────────────────────────

[ExecuteAlways]
public class ColorToneFilter : MonoBehaviour
{
    public static ColorToneFilter Current { get; private set; }

    [Header("Filter Settings")]
    public ColorTonePreset preset   = ColorTonePreset.Custom;
    public Color  toneColor         = Color.white;
    [Range(0f, 1f)] public float intensity   = 0f;
    [Range(0f, 2f)] public float saturation  = 1f;
    [Range(0f, 2f)] public float brightness  = 1f;
    [Range(0f, 2f)] public float contrast    = 1f;

    [Header("Creative Effects")]
    [Range(0f, 1f)]    public float vignetteStrength = 0f;
    [Range(0f, 1f)]    public float grainIntensity   = 0f;
    [Range(0f, 1f)]    public float scanlineStrength = 0f;
    [Range(0f, 0.05f)] public float chromaOffset     = 0f;
    [Range(0f, 16f)]   public float posterizeLevels  = 0f;
    [Range(0f, 1f)]    public float edgeStrength      = 0f;
    [Range(0f, 0.05f)] public float pixelSize         = 0f;
    [Range(0f, 1f)]    public float thermalStrength   = 0f;

    [Header("UI Overlay Fallback")]
    [Tooltip("Enable to also tint Screen Space Overlay canvases (not affected by the render pass)")]
    public bool  useOverlayFallback = false;
    [Range(0f, 1f)] public float overlayAlpha = 0.35f;

    Canvas m_OverlayCanvas;
    Image  m_OverlayImage;

    void Awake()
    {
        LogManager.Log("[ColorTone] ColorToneFilter.Awake()");
    }

    void Start()
    {
        var activePipeline = GraphicsSettings.currentRenderPipeline;
        int qualityLevel   = QualitySettings.GetQualityLevel();
        LogManager.Log($"[ColorTone] Start — Quality={qualityLevel} ({QualitySettings.names[qualityLevel]}), Pipeline={activePipeline?.name ?? "NULL"}");

        if (activePipeline is UniversalRenderPipelineAsset urpAsset)
        {
            var field = typeof(UniversalRenderPipelineAsset)
                .GetField("m_RendererDataList",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var list = field?.GetValue(urpAsset) as ScriptableRendererData[];
            if (list == null || list.Length == 0)
            {
                LogManager.LogWarning("[ColorTone] m_RendererDataList is null or empty");
            }
            else
            {
                for (int i = 0; i < list.Length; i++)
                {
                    var rd = list[i];
                    if (rd == null) { LogManager.Log($"[ColorTone]   RendererData[{i}] = null"); continue; }
                    LogManager.Log($"[ColorTone]   RendererData[{i}] = {rd.name}, features={rd.rendererFeatures.Count}");
                    for (int j = 0; j < rd.rendererFeatures.Count; j++)
                    {
                        var f = rd.rendererFeatures[j];
                        if (f == null)
                            LogManager.LogWarning($"[ColorTone]     Feature[{j}] = NULL — class was stripped by IL2CPP");
                        else
                            LogManager.Log($"[ColorTone]     Feature[{j}] = {f.GetType().Name}: '{f.name}', active={f.isActive}");
                    }
                }
            }
        }
        else
        {
            LogManager.LogWarning($"[ColorTone] Pipeline is not URP! Type={activePipeline?.GetType().Name ?? "null"}");
        }
    }

    void OnEnable()
    {
        Current = this;
        LogManager.Log("[ColorTone] ColorToneFilter.OnEnable() — Current set");
        if (useOverlayFallback) CreateOverlay();
    }

    void OnDisable()
    {
        if (Current == this) Current = null;
        DestroyOverlay();
    }

    void Update()
    {
        if (preset != ColorTonePreset.Custom)
        {
            ApplyPreset();
            preset = ColorTonePreset.Custom;
#if UNITY_EDITOR
            if (!Application.isPlaying)
                UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        if (useOverlayFallback)
        {
            if (m_OverlayCanvas == null) CreateOverlay();
            if (m_OverlayImage != null)
            {
                var c = toneColor;
                c.a = overlayAlpha * intensity;
                m_OverlayImage.color = c;
            }
        }
        else if (m_OverlayCanvas != null)
        {
            DestroyOverlay();
        }
    }

    void ApplyPreset()
    {
        switch (preset)
        {
            case ColorTonePreset.Warm:
                toneColor = new Color(1f, 0.75f, 0.4f);
                intensity = 0.35f; saturation = 1.1f; brightness = 1.05f; contrast = 1.05f;
                ResetEffects(); break;

            case ColorTonePreset.Cool:
                toneColor = new Color(0.4f, 0.6f, 1f);
                intensity = 0.30f; saturation = 0.9f; brightness = 0.95f; contrast = 1.05f;
                ResetEffects(); break;

            case ColorTonePreset.Sepia:
                toneColor = new Color(1f, 0.85f, 0.6f);
                intensity = 0.60f; saturation = 0.2f; brightness = 0.90f; contrast = 1.10f;
                ResetEffects(); break;

            case ColorTonePreset.Night:
                toneColor = new Color(0.2f, 0.3f, 0.6f);
                intensity = 0.50f; saturation = 0.4f; brightness = 0.60f; contrast = 1.20f;
                ResetEffects(); break;

            case ColorTonePreset.Dreamlike:
                toneColor = new Color(0.9f, 0.7f, 1f);
                intensity = 0.40f; saturation = 1.3f; brightness = 1.10f; contrast = 0.90f;
                ResetEffects(); break;

            case ColorTonePreset.Paper:
                toneColor = new Color(1f, 0.95f, 0.82f);
                intensity = 0.25f; saturation = 0.2f; brightness = 1.10f; contrast = 1.40f;
                edgeStrength = 0.70f; grainIntensity = 0.25f; vignetteStrength = 0.35f;
                scanlineStrength = 0f; chromaOffset = 0f; posterizeLevels = 0f;
                pixelSize = 0f; thermalStrength = 0f; break;

            case ColorTonePreset.Comic:
                toneColor = Color.white;
                intensity = 0f; saturation = 1.5f; brightness = 1.05f; contrast = 1.30f;
                posterizeLevels = 5f; edgeStrength = 0.65f;
                vignetteStrength = 0f; grainIntensity = 0f; scanlineStrength = 0f;
                chromaOffset = 0f; pixelSize = 0f; thermalStrength = 0f; break;

            case ColorTonePreset.Pixel:
                toneColor = Color.white;
                intensity = 0f; saturation = 1.2f; brightness = 1.0f; contrast = 1.10f;
                pixelSize = 0.005f; posterizeLevels = 8f;
                vignetteStrength = 0f; grainIntensity = 0f; scanlineStrength = 0f;
                chromaOffset = 0f; edgeStrength = 0f; thermalStrength = 0f; break;

            case ColorTonePreset.Thermal:
                toneColor = Color.white;
                intensity = 0f; saturation = 0f; brightness = 1.0f; contrast = 1.0f;
                thermalStrength = 1.0f;
                vignetteStrength = 0.20f; grainIntensity = 0.05f;
                scanlineStrength = 0f; chromaOffset = 0f;
                edgeStrength = 0f; pixelSize = 0f; posterizeLevels = 0f; break;

            case ColorTonePreset.CRT:
                toneColor = new Color(0.85f, 1f, 0.80f);
                intensity = 0.18f; saturation = 1.15f; brightness = 0.88f; contrast = 1.25f;
                scanlineStrength = 0.55f; chromaOffset = 0.004f; vignetteStrength = 0.55f;
                grainIntensity = 0.06f;
                edgeStrength = 0f; pixelSize = 0f; posterizeLevels = 0f; thermalStrength = 0f; break;
        }
    }

    void ResetEffects()
    {
        vignetteStrength = 0f; grainIntensity = 0f; scanlineStrength = 0f;
        chromaOffset = 0f; posterizeLevels = 0f; edgeStrength = 0f;
        pixelSize = 0f; thermalStrength = 0f;
    }

    void CreateOverlay()
    {
        var go = new GameObject("_ColorToneOverlay") { hideFlags = HideFlags.DontSave };
        DontDestroyOnLoad(go);

        m_OverlayCanvas = go.AddComponent<Canvas>();
        m_OverlayCanvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        m_OverlayCanvas.sortingOrder = 32767;
        go.AddComponent<CanvasScaler>();
        go.AddComponent<GraphicRaycaster>();

        var imgGo = new GameObject("_Tint") { hideFlags = HideFlags.DontSave };
        imgGo.transform.SetParent(go.transform, false);
        var rect       = imgGo.AddComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        m_OverlayImage               = imgGo.AddComponent<Image>();
        m_OverlayImage.color         = Color.clear;
        m_OverlayImage.raycastTarget = false;
    }

    void DestroyOverlay()
    {
        if (m_OverlayCanvas != null)
            DestroyImmediate(m_OverlayCanvas.gameObject);
        m_OverlayCanvas = null;
        m_OverlayImage  = null;
    }

    public void ResetToDefault()
    {
        preset         = ColorTonePreset.Custom;
        toneColor      = Color.white;
        intensity      = 0f; saturation = 1f; brightness = 1f; contrast = 1f;
        vignetteStrength = 0f; grainIntensity = 0f; scanlineStrength = 0f;
        chromaOffset   = 0f; posterizeLevels = 0f; edgeStrength = 0f;
        pixelSize      = 0f; thermalStrength = 0f;
        overlayAlpha   = 0.35f;
    }
}

#if UNITY_EDITOR
[UnityEditor.CustomEditor(typeof(ColorToneFilter))]
public class ColorToneFilterEditor : UnityEditor.Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        UnityEditor.EditorGUILayout.Space(6);
        if (GUILayout.Button("Reset to Default", GUILayout.Height(28)))
        {
            var filter = (ColorToneFilter)target;
            UnityEditor.Undo.RecordObject(filter, "Reset ColorToneFilter");
            filter.ResetToDefault();
            UnityEditor.EditorUtility.SetDirty(filter);
        }
    }
}
#endif
