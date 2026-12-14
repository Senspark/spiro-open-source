using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Runtime overlay UI for ColorToneFilter.
/// Drop this component on any GameObject. The panel appears immediately on Play.
/// Drag the header bar to reposition. Save the GameObject as a prefab to reuse.
/// </summary>
public class ColorToneFilterUI : MonoBehaviour
{
    [Header("Target  (auto-finds if empty)")]
    public ColorToneFilter filter;

    [Header("Panel")]
    [Tooltip("Width of the control panel in reference-resolution pixels")]
    public float panelWidth = 980f;
    [Tooltip("Canvas sorting order — must be above all game UI")]
    public int sortingOrder = 9999;

    // ── Slider refs ───────────────────────────────────────────────────────────
    Slider   _sColorValue;                                    // HSV Value
    Slider   _sIntensity,  _sSaturation, _sBrightness, _sContrast;
    Slider   _sVignette,   _sGrain,      _sScanlines,  _sChroma;
    Slider   _sPosterize,  _sEdge,       _sPixel,      _sThermal;
    TMP_Text _vColorValue;
    TMP_Text _vIntensity,  _vSaturation, _vBrightness, _vContrast;
    TMP_Text _vVignette,   _vGrain,      _vScanlines,  _vChroma;
    TMP_Text _vPosterize,  _vEdge,       _vPixel,      _vThermal;

    Image            _colorSwatch;
    ColorWheelPicker _colorWheel;
    TMP_Dropdown     _presetDropdown;
    GameObject       _panel;
    GameObject       _canvasRoot;
    Sprite           _circleSprite;
    int              _currentPresetIndex = 0;

    // ── Design tokens ─────────────────────────────────────────────────────────
    static readonly Color ColText      = Color.white;
    static readonly Color ColLabel     = new Color(0.78f, 0.82f, 0.90f, 1f);
    static readonly Color ColValue     = new Color(0.40f, 0.92f, 1.00f, 1f);
    static readonly Color ColTrack     = new Color(0.20f, 0.22f, 0.28f, 0.92f);
    static readonly Color ColFill      = new Color(0.28f, 0.62f, 1.00f, 1f);
    static readonly Color ColHandle    = new Color(0.95f, 0.97f, 1.00f, 1f);
    static readonly Color ColSection   = new Color(0.12f, 0.15f, 0.22f, 0.82f);
    static readonly Color ColHeader    = new Color(0.07f, 0.09f, 0.14f, 0.92f);
    static readonly Color ColPresetBar = new Color(0.09f, 0.11f, 0.17f, 0.80f);
    static readonly Color ColDropdown  = new Color(0.15f, 0.19f, 0.28f, 0.96f);
    static readonly Color ColResetBtn  = new Color(0.78f, 0.26f, 0.20f, 1f);
    static readonly Color ColCloseBtn  = new Color(0.55f, 0.16f, 0.16f, 1f);
    static readonly Color ColRowAlt    = new Color(0f, 0f, 0f, 0.12f);

    static readonly string[] PresetNames =
    {
        "Custom", "Warm", "Cool", "Sepia", "Night", "Dreamlike",
        "Paper", "Comic", "Pixel", "Thermal", "CRT",
    };

    // ─────────────────────────────────────────────────────────────────────────

    void Awake()
    {
        if (_canvasRoot != null) return;

        if (filter == null)
            filter = FindObjectOfType<ColorToneFilter>();

        if (filter == null)
        {
            LogManager.LogWarning("[ColorToneFilterUI] No ColorToneFilter found. Assign it in the Inspector.");
            return;
        }

        _circleSprite = MakeCircleSprite(48);
        EnsureEventSystem();
        BuildUI();
    }

    void OnEnable()
    {
        if (_panel != null) SyncFromFilter();
    }

    // ── Public panel control (used by CheatManagerApp) ────────────────────────

    public void ShowPanel()
    {
        if (_panel == null) return;
        _panel.SetActive(true);
        SyncFromFilter();
    }

    public void HidePanel() => _panel?.SetActive(false);

    // ─────────────────────────────────────────────────────────────────────────
    // UI construction
    // ─────────────────────────────────────────────────────────────────────────

    void BuildUI()
    {
        // ── Canvas ────────────────────────────────────────────────────────────
        _canvasRoot = new GameObject("ColorToneUI_Canvas");
        _canvasRoot.transform.SetParent(transform, false);

        var canvas = _canvasRoot.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;

        var scaler = _canvasRoot.AddComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080f, 1920f);
        scaler.screenMatchMode     = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight  = 0.5f;

        _canvasRoot.AddComponent<GraphicRaycaster>();

        // ── Panel (always visible, no FAB) ────────────────────────────────────
        _panel = BuildPanel(_canvasRoot.transform);
        _panel.SetActive(true);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Panel
    // ─────────────────────────────────────────────────────────────────────────

    GameObject BuildPanel(Transform parent)
    {
        // Root — NO Image component (transparent, no background)
        var panel   = NewGO("ColorTonePanel", parent);
        var panelRT = panel.GetComponent<RectTransform>();
        panelRT.anchorMin        = new Vector2(1f, 1f);
        panelRT.anchorMax        = new Vector2(1f, 1f);
        panelRT.pivot            = new Vector2(1f, 1f);
        panelRT.sizeDelta        = new Vector2(panelWidth, 1660f);
        panelRT.anchoredPosition = new Vector2(-14f, -14f);

        // ── Header / drag handle ──────────────────────────────────────────────
        const float headerH = 104f;
        var header   = NewGO("Header", panel.transform, typeof(Image), typeof(HorizontalLayoutGroup));
        var headerRT = header.GetComponent<RectTransform>();
        headerRT.anchorMin        = new Vector2(0f, 1f);
        headerRT.anchorMax        = new Vector2(1f, 1f);
        headerRT.pivot            = new Vector2(0.5f, 1f);
        headerRT.sizeDelta        = new Vector2(0f, headerH);
        headerRT.anchoredPosition = Vector2.zero;
        header.GetComponent<Image>().color = ColHeader;

        SetHLG(header.GetComponent<HorizontalLayoutGroup>(),
            new RectOffset(26, 14, 0, 0), 8f);

        var titleGO = MakeTMP(header.transform, "◈  COLOR TONE", 34f, ColText, bold: true);
        titleGO.AddComponent<LayoutElement>().flexibleWidth = 1f;
        var titleTMP = titleGO.GetComponent<TextMeshProUGUI>();
        titleTMP.alignment          = TextAlignmentOptions.MidlineLeft;
        titleTMP.enableWordWrapping = false;
        titleTMP.characterSpacing   = 1.5f;

        MakeSmallBtn(header.transform, "X", ColCloseBtn, 88f,
            () => _panel.SetActive(false));

        header.AddComponent<ColorToneUIDragger>().Target = panelRT;

        // ── Preset bar ────────────────────────────────────────────────────────
        const float presetH = 116f;
        var presetBar   = NewGO("PresetBar", panel.transform, typeof(Image), typeof(HorizontalLayoutGroup));
        var presetRT    = presetBar.GetComponent<RectTransform>();
        presetRT.anchorMin        = new Vector2(0f, 1f);
        presetRT.anchorMax        = new Vector2(1f, 1f);
        presetRT.pivot            = new Vector2(0.5f, 1f);
        presetRT.sizeDelta        = new Vector2(0f, presetH);
        presetRT.anchoredPosition = new Vector2(0f, -headerH);
        presetBar.GetComponent<Image>().color = ColPresetBar;

        SetHLG(presetBar.GetComponent<HorizontalLayoutGroup>(),
            new RectOffset(20, 20, 14, 14), 14f);

        var presetLbl = MakeTMP(presetBar.transform, "PRESET", 24f, ColLabel, bold: true);
        presetLbl.AddComponent<LayoutElement>().minWidth = 96f;
        var presetLblTMP = presetLbl.GetComponent<TextMeshProUGUI>();
        presetLblTMP.alignment          = TextAlignmentOptions.MidlineLeft;
        presetLblTMP.enableWordWrapping = false;
        presetLblTMP.characterSpacing   = 1.5f;

        _presetDropdown = BuildDropdown(presetBar.transform, PresetNames, 1f);
        _presetDropdown.onValueChanged.AddListener(OnPresetSelected);

        MakeSmallBtn(presetBar.transform, "Reset", ColResetBtn, 150f, () =>
        {
            filter.ResetToDefault();
            SyncFromFilter();
        });

        // ── Scroll view ───────────────────────────────────────────────────────
        float topOffset = headerH + presetH;
        var scrollGO = NewGO("ScrollView", panel.transform, typeof(ScrollRect));
        var scrollRT = scrollGO.GetComponent<RectTransform>();
        scrollRT.anchorMin = new Vector2(0f, 0f);
        scrollRT.anchorMax = new Vector2(1f, 1f);
        scrollRT.offsetMin = new Vector2(0f, 0f);
        scrollRT.offsetMax = new Vector2(0f, -topOffset);

        var sr = scrollGO.GetComponent<ScrollRect>();
        sr.horizontal        = false;
        sr.scrollSensitivity = 40f;
        sr.movementType      = ScrollRect.MovementType.Elastic;
        sr.elasticity        = 0.1f;

        var viewGO = NewGO("Viewport", scrollGO.transform, typeof(RectMask2D));
        StretchFill(viewGO.GetComponent<RectTransform>());
        sr.viewport = viewGO.GetComponent<RectTransform>();

        var contentGO = NewGO("Content", viewGO.transform,
            typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        var contentRT = contentGO.GetComponent<RectTransform>();
        contentRT.anchorMin = new Vector2(0f, 1f);
        contentRT.anchorMax = new Vector2(1f, 1f);
        contentRT.pivot     = new Vector2(0.5f, 1f);
        contentRT.sizeDelta = Vector2.zero;

        var cVLG = contentGO.GetComponent<VerticalLayoutGroup>();
        cVLG.padding                = new RectOffset(0, 0, 4, 16);
        cVLG.spacing                = 4f;
        cVLG.childControlWidth      = true;
        cVLG.childForceExpandWidth  = true;
        cVLG.childControlHeight     = true;
        cVLG.childForceExpandHeight = false;

        contentGO.GetComponent<ContentSizeFitter>().verticalFit =
            ContentSizeFitter.FitMode.PreferredSize;
        sr.content = contentRT;

        PopulateControls(contentGO.transform);
        return panel;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Controls
    // ─────────────────────────────────────────────────────────────────────────

    void PopulateControls(Transform content)
    {
        // ── BASE ──────────────────────────────────────────────────────────────
        AddSectionHeader(content, "BASE");
        AddColorWheelSection(content);

        (_sIntensity,  _vIntensity)  = AddSliderRow(content, "Intensity",  0f, 1f,    filter.intensity,        v => filter.intensity        = v, ColFill,                            alt: false);
        (_sSaturation, _vSaturation) = AddSliderRow(content, "Saturation", 0f, 2f,    filter.saturation,       v => filter.saturation       = v, ColFill,                            alt: true);
        (_sBrightness, _vBrightness) = AddSliderRow(content, "Brightness", 0f, 2f,    filter.brightness,       v => filter.brightness       = v, new Color(1.0f, 0.90f, 0.40f, 1f), alt: false);
        (_sContrast,   _vContrast)   = AddSliderRow(content, "Contrast",   0f, 2f,    filter.contrast,         v => filter.contrast         = v, new Color(0.75f, 0.55f, 1.0f, 1f), alt: true);

        // ── EFFECTS ───────────────────────────────────────────────────────────
        AddSectionHeader(content, "EFFECTS");

        (_sVignette,  _vVignette)  = AddSliderRow(content, "Vignette",   0f, 1f,    filter.vignetteStrength, v => filter.vignetteStrength = v, ColFill,                            alt: false);
        (_sGrain,     _vGrain)     = AddSliderRow(content, "Grain",      0f, 1f,    filter.grainIntensity,   v => filter.grainIntensity   = v, ColFill,                            alt: true);
        (_sScanlines, _vScanlines) = AddSliderRow(content, "Scanlines",  0f, 1f,    filter.scanlineStrength, v => filter.scanlineStrength = v, ColFill,                            alt: false);
        (_sChroma,    _vChroma)    = AddSliderRow(content, "Chroma",     0f, 0.05f, filter.chromaOffset,     v => filter.chromaOffset     = v, new Color(1.0f, 0.60f, 0.30f, 1f), alt: true);
        (_sPosterize, _vPosterize) = AddSliderRow(content, "Posterize",  0f, 16f,   filter.posterizeLevels,  v => filter.posterizeLevels  = v, new Color(0.45f, 0.90f, 0.55f, 1f), alt: false);
        (_sEdge,      _vEdge)      = AddSliderRow(content, "Edge",       0f, 1f,    filter.edgeStrength,     v => filter.edgeStrength      = v, ColFill,                            alt: true);
        (_sPixel,     _vPixel)     = AddSliderRow(content, "Pixel Size", 0f, 0.05f, filter.pixelSize,        v => filter.pixelSize         = v, new Color(0.75f, 0.55f, 1.0f, 1f), alt: false);
        (_sThermal,   _vThermal)   = AddSliderRow(content, "Thermal",    0f, 1f,    filter.thermalStrength,  v => filter.thermalStrength   = v, new Color(1.0f, 0.40f, 0.30f, 1f), alt: true);
    }

    // ── Section header ────────────────────────────────────────────────────────

    void AddSectionHeader(Transform parent, string title)
    {
        var go = NewGO($"Sec_{title}", parent, typeof(Image));
        go.AddComponent<LayoutElement>().minHeight = 78f;
        go.GetComponent<Image>().color = ColSection;

        var lbl   = MakeTMP(go.transform, title, 28f, new Color(0.42f, 0.84f, 1f, 1f), bold: true);
        var lblRT = lbl.GetComponent<RectTransform>();
        lblRT.anchorMin = Vector2.zero;
        lblRT.anchorMax = Vector2.one;
        lblRT.offsetMin = new Vector2(22f, 0f);
        lblRT.offsetMax = Vector2.zero;
        var lblTMP = lbl.GetComponent<TextMeshProUGUI>();
        lblTMP.alignment          = TextAlignmentOptions.MidlineLeft;
        lblTMP.enableWordWrapping = false;
        lblTMP.characterSpacing   = 2.5f;
    }

    // ── HSV color wheel section ───────────────────────────────────────────────

    void AddColorWheelSection(Transform parent)
    {
        float wheelSize = panelWidth - 36f;   // square wheel fills most of the panel width
        wheelSize = Mathf.Min(wheelSize, 480f);

        // Container
        var container = NewGO("ColorSection", parent,
            typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        container.AddComponent<LayoutElement>().flexibleWidth = 1f;
        container.GetComponent<Image>(); // no image — transparent

        var vlg = container.GetComponent<VerticalLayoutGroup>();
        vlg.padding                = new RectOffset(12, 12, 12, 12);
        vlg.spacing                = 12f;
        vlg.childControlWidth      = true;
        vlg.childForceExpandWidth  = true;
        vlg.childControlHeight     = true;
        vlg.childForceExpandHeight = false;
        container.GetComponent<ContentSizeFitter>().verticalFit =
            ContentSizeFitter.FitMode.PreferredSize;

        // ── Wheel row ─────────────────────────────────────────────────────────
        var wheelRow = NewGO("WheelRow", container.transform, typeof(HorizontalLayoutGroup));
        wheelRow.AddComponent<LayoutElement>().minHeight = wheelSize + 4f;
        SetHLG(wheelRow.GetComponent<HorizontalLayoutGroup>(),
            new RectOffset(0, 0, 0, 0), 0f, TextAnchor.MiddleCenter);

        // Wheel (RawImage with HSV texture, sized square)
        var wheelGO = NewGO("Wheel", wheelRow.transform, typeof(RawImage));
        var wheelLE = wheelGO.AddComponent<LayoutElement>();
        wheelLE.minWidth = wheelLE.preferredWidth   = wheelSize;
        wheelLE.minHeight = wheelLE.preferredHeight = wheelSize;

        var wheelTex  = MakeHSVWheelTexture(256);
        var rawImg    = wheelGO.GetComponent<RawImage>();
        rawImg.texture = wheelTex;

        // Wheel handle (small circle that follows H/S position)
        var handleGO = NewGO("WheelHandle", wheelGO.transform, typeof(Image));
        handleGO.GetComponent<Image>().color  = ColHandle;
        handleGO.GetComponent<Image>().sprite = _circleSprite;
        var handleRT = handleGO.GetComponent<RectTransform>();
        handleRT.anchorMin = new Vector2(0.5f, 0.5f);
        handleRT.anchorMax = new Vector2(0.5f, 0.5f);
        handleRT.pivot     = new Vector2(0.5f, 0.5f);
        handleRT.sizeDelta = new Vector2(38f, 38f);

        // Wheel outline ring (visual border)
        var ringGO = NewGO("WheelRing", wheelGO.transform, typeof(Image));
        ringGO.GetComponent<Image>().color  = new Color(1f, 1f, 1f, 0.18f);
        ringGO.GetComponent<Image>().sprite = MakeRingSprite(256, 6);
        StretchFill(ringGO.GetComponent<RectTransform>());

        // Attach picker behavior
        _colorWheel = wheelGO.AddComponent<ColorWheelPicker>();
        _colorWheel.Init(handleRT, filter.toneColor);
        _colorWheel.OnColorChanged += OnWheelColorChanged;

        // ── Value / brightness slider ─────────────────────────────────────────
        Color.RGBToHSV(filter.toneColor, out _, out _, out float initVal);
        (_sColorValue, _vColorValue) = AddSliderRow(container.transform,
            "Bright", 0f, 1f, initVal,
            v => _colorWheel?.SetValue(v),
            new Color(1f, 1f, 0.70f, 1f), alt: false,
            rowBg: new Color(0.10f, 0.12f, 0.18f, 0.60f));

        // ── Swatch row ────────────────────────────────────────────────────────
        var swatchRow = NewGO("SwatchRow", container.transform,
            typeof(Image), typeof(HorizontalLayoutGroup));
        swatchRow.AddComponent<LayoutElement>().minHeight = 76f;
        swatchRow.GetComponent<Image>().color =
            new Color(0.08f, 0.10f, 0.16f, 0.70f);
        SetHLG(swatchRow.GetComponent<HorizontalLayoutGroup>(),
            new RectOffset(20, 20, 12, 12), 16f);

        var swLbl = MakeTMP(swatchRow.transform, "Tone Color", 26f, ColLabel);
        swLbl.AddComponent<LayoutElement>().flexibleWidth = 1f;
        swLbl.GetComponent<TextMeshProUGUI>().alignment   = TextAlignmentOptions.MidlineLeft;

        var swatchGO = NewGO("Swatch", swatchRow.transform, typeof(Image));
        swatchGO.GetComponent<Image>().sprite = _circleSprite;
        var swLE = swatchGO.AddComponent<LayoutElement>();
        swLE.minWidth = swLE.preferredWidth   = 52f;
        swLE.minHeight = swLE.preferredHeight = 44f;
        _colorSwatch = swatchGO.GetComponent<Image>();
        _colorSwatch.color = filter.toneColor;
    }

    void OnWheelColorChanged(Color c)
    {
        if (filter == null) return;
        filter.toneColor = c;
        if (_colorSwatch) _colorSwatch.color = c;
        MarkCustom();
    }

    // ── Slider row ────────────────────────────────────────────────────────────

    (Slider slider, TMP_Text valueLabel) AddSliderRow(
        Transform parent, string labelText,
        float min, float max, float initial,
        Action<float> onChange,
        Color fillColor,
        bool alt,
        Color? rowBg = null)
    {
        var row   = NewGO($"Row_{labelText.Trim()}", parent, typeof(Image), typeof(HorizontalLayoutGroup));
        var rowLE = row.AddComponent<LayoutElement>();
        rowLE.minHeight     = 96f;
        rowLE.flexibleWidth = 1f;
        row.GetComponent<Image>().color = rowBg ?? (alt ? ColRowAlt : Color.clear);

        SetHLG(row.GetComponent<HorizontalLayoutGroup>(),
            new RectOffset(22, 22, 12, 12), 16f);
        row.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;

        // Label
        var lblGO = MakeTMP(row.transform, labelText, 26f, ColLabel);
        var lblLE = lblGO.AddComponent<LayoutElement>();
        lblLE.minWidth = lblLE.preferredWidth = 150f;
        var lblTMP = lblGO.GetComponent<TextMeshProUGUI>();
        lblTMP.alignment          = TextAlignmentOptions.MidlineLeft;
        lblTMP.enableWordWrapping = false;

        // Slider
        var slider = BuildSlider(row.transform, min, max, initial, fillColor);
        var sliderLe = slider.gameObject.AddComponent<LayoutElement>();
        sliderLe.flexibleWidth    = 1f;
        sliderLe.minHeight        = 64f;
        sliderLe.preferredHeight  = 64f;
        sliderLe.flexibleHeight   = 0f;

        // Value
        var valGO  = MakeTMP(row.transform, FmtVal(initial, max), 25f, ColValue);
        var valLE  = valGO.AddComponent<LayoutElement>();
        valLE.minWidth = valLE.preferredWidth = 96f;
        var valTMP = valGO.GetComponent<TextMeshProUGUI>();
        valTMP.alignment          = TextAlignmentOptions.MidlineRight;
        valTMP.enableWordWrapping = false;

        slider.onValueChanged.AddListener(v =>
        {
            valTMP.text = FmtVal(v, max);
            onChange?.Invoke(v);
            MarkCustom();
        });

        return (slider, valTMP);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Preset
    // ─────────────────────────────────────────────────────────────────────────

    void OnPresetSelected(int index)
    {
        if (filter == null) return;
        _currentPresetIndex = index;
        filter.preset = (ColorTonePreset)index;
        StartCoroutine(DelayedSync());
    }

    void MarkCustom()
    {
        _currentPresetIndex = 0;
        _presetDropdown?.SetValueWithoutNotify(0);
    }

    IEnumerator DelayedSync()
    {
        yield return null;
        yield return null;
        SyncFromFilter();
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Sync UI ← filter
    // ─────────────────────────────────────────────────────────────────────────

    void SyncFromFilter()
    {
        if (filter == null) return;

        // Color wheel
        if (_colorWheel != null)
        {
            Color.RGBToHSV(filter.toneColor, out float h, out float s, out float v);
            _colorWheel.SyncHSV(h, s, v);
            if (_sColorValue != null)
            {
                _sColorValue.SetValueWithoutNotify(v);
                if (_vColorValue != null) _vColorValue.text = FmtVal(v, 1f);
            }
        }
        if (_colorSwatch) _colorSwatch.color = filter.toneColor;

        // Base
        Sync(_sIntensity,  _vIntensity,  filter.intensity);
        Sync(_sSaturation, _vSaturation, filter.saturation);
        Sync(_sBrightness, _vBrightness, filter.brightness);
        Sync(_sContrast,   _vContrast,   filter.contrast);

        // Effects
        Sync(_sVignette,  _vVignette,  filter.vignetteStrength);
        Sync(_sGrain,     _vGrain,     filter.grainIntensity);
        Sync(_sScanlines, _vScanlines, filter.scanlineStrength);
        Sync(_sChroma,    _vChroma,    filter.chromaOffset);
        Sync(_sPosterize, _vPosterize, filter.posterizeLevels);
        Sync(_sEdge,      _vEdge,      filter.edgeStrength);
        Sync(_sPixel,     _vPixel,     filter.pixelSize);
        Sync(_sThermal,   _vThermal,   filter.thermalStrength);

        if (_presetDropdown != null)
            _presetDropdown.SetValueWithoutNotify(_currentPresetIndex);
    }

    void Sync(Slider s, TMP_Text t, float v)
    {
        if (s == null) return;
        s.SetValueWithoutNotify(Mathf.Clamp(v, s.minValue, s.maxValue));
        if (t != null) t.text = FmtVal(s.value, s.maxValue);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Widget builders
    // ─────────────────────────────────────────────────────────────────────────

    Slider BuildSlider(Transform parent, float min, float max, float initial, Color fill)
    {
        var go = NewGO("Slider", parent, typeof(Slider));
        go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 64f);
        var s = go.GetComponent<Slider>();
        s.minValue = min;
        s.maxValue = max;
        s.value    = initial;

        // Track background
        var trackGO = NewGO("Track", go.transform, typeof(Image));
        var trackRT = trackGO.GetComponent<RectTransform>();
        trackRT.anchorMin = new Vector2(0f, 0.5f);
        trackRT.anchorMax = new Vector2(1f, 0.5f);
        trackRT.sizeDelta = new Vector2(0f, 16f);
        trackGO.GetComponent<Image>().color = ColTrack;

        // Fill area
        var fillArea = NewGO("FillArea", go.transform);
        var faRT     = fillArea.GetComponent<RectTransform>();
        faRT.anchorMin = new Vector2(0f, 0.5f);
        faRT.anchorMax = new Vector2(1f, 0.5f);
        faRT.offsetMin = new Vector2(6f, -8f);
        faRT.offsetMax = new Vector2(-22f, 8f);

        var fillGO = NewGO("Fill", fillArea.transform, typeof(Image));
        var fillRT = fillGO.GetComponent<RectTransform>();
        fillRT.anchorMin = Vector2.zero;
        fillRT.anchorMax = new Vector2(1f, 1f);
        fillRT.offsetMin = fillRT.offsetMax = Vector2.zero;
        fillGO.GetComponent<Image>().color = fill;
        s.fillRect = fillRT;

        // Handle slide area
        var handleArea = NewGO("HandleArea", go.transform);
        var haRT       = handleArea.GetComponent<RectTransform>();
        haRT.anchorMin = new Vector2(0f, 0.5f);
        haRT.anchorMax = new Vector2(1f, 0.5f);
        haRT.offsetMin = new Vector2(14f, -32f);
        haRT.offsetMax = new Vector2(-14f, 32f);

        // Circular handle
        // NOTE: Slider.UpdateVisuals() drives the handle's vertical anchors to
        // (0..1) of the slide area, so the visible height = slideAreaHeight + sizeDelta.y.
        // Use a negative sizeDelta.y to inset the handle: -10 → 5px top + 5px bottom.
        var handleGO  = NewGO("Handle", handleArea.transform, typeof(Image));
        var handleRT  = handleGO.GetComponent<RectTransform>();
        handleRT.anchorMin = new Vector2(0f, 0f);
        handleRT.anchorMax = new Vector2(0f, 1f);
        handleRT.sizeDelta = new Vector2(48f, -10f);
        var handleImg = handleGO.GetComponent<Image>();
        handleImg.sprite = _circleSprite;
        handleImg.color  = ColHandle;

        s.handleRect     = handleRT;
        s.targetGraphic  = handleImg;
        return s;
    }

    TMP_Dropdown BuildDropdown(Transform parent, string[] options, float flexWidth)
    {
        var go = NewGO("Dropdown", parent, typeof(Image), typeof(TMP_Dropdown));
        go.GetComponent<Image>().color = ColDropdown;
        var le = go.AddComponent<LayoutElement>();
        le.flexibleWidth = flexWidth;
        le.minWidth      = 220f;   // never let the layout squeeze the list to zero width
        le.minHeight     = 88f;
        var dd = go.GetComponent<TMP_Dropdown>();

        var capGO  = MakeTMP(go.transform, "", 28f, ColText);
        var capRT  = capGO.GetComponent<RectTransform>();
        capRT.anchorMin = Vector2.zero;
        capRT.anchorMax = Vector2.one;
        capRT.offsetMin = new Vector2(18f, 0f);
        capRT.offsetMax = new Vector2(-62f, 0f);
        var capTMP = capGO.GetComponent<TextMeshProUGUI>();
        capTMP.alignment          = TextAlignmentOptions.MidlineLeft;
        capTMP.enableWordWrapping = false;
        capTMP.raycastTarget      = false;   // let clicks fall through to the dropdown itself
        dd.captionText = capTMP;

        // Dropdown arrow icon (▼) — signals this control opens a list
        var arrowBox = NewGO("ArrowBox", go.transform, typeof(Image));
        var arrowBoxRT = arrowBox.GetComponent<RectTransform>();
        arrowBoxRT.anchorMin        = new Vector2(1f, 0.5f);
        arrowBoxRT.anchorMax        = new Vector2(1f, 0.5f);
        arrowBoxRT.pivot            = new Vector2(1f, 0.5f);
        arrowBoxRT.sizeDelta        = new Vector2(56f, 56f);
        arrowBoxRT.anchoredPosition = new Vector2(-6f, 0f);
        var arrowBoxImg = arrowBox.GetComponent<Image>();
        arrowBoxImg.color        = new Color(1f, 1f, 1f, 0.10f);
        arrowBoxImg.raycastTarget = false;

        var arrowGO = MakeTMP(arrowBox.transform, "▼", 26f, ColText, bold: true);
        StretchFill(arrowGO.GetComponent<RectTransform>());
        var arrowTMP = arrowGO.GetComponent<TextMeshProUGUI>();
        arrowTMP.alignment          = TextAlignmentOptions.Center;
        arrowTMP.enableWordWrapping = false;
        arrowTMP.raycastTarget      = false;

        // Template
        var tGO = NewGO("Template", go.transform,
            typeof(ScrollRect), typeof(CanvasGroup), typeof(Image));
        tGO.GetComponent<Image>().color = new Color(0.09f, 0.11f, 0.18f, 0.97f);
        var tRT = tGO.GetComponent<RectTransform>();
        tRT.anchorMin        = new Vector2(0f, 0f);
        tRT.anchorMax        = new Vector2(1f, 0f);
        tRT.pivot            = new Vector2(0.5f, 1f);
        tRT.anchoredPosition = new Vector2(0f, 2f);
        tRT.sizeDelta        = new Vector2(0f, 460f);

        var sr = tGO.GetComponent<ScrollRect>();
        sr.horizontal = false; sr.scrollSensitivity = 20f;
        sr.movementType = ScrollRect.MovementType.Clamped;

        var vpGO = NewGO("Viewport", tGO.transform, typeof(Image), typeof(Mask));
        StretchFill(vpGO.GetComponent<RectTransform>());
        vpGO.GetComponent<RectTransform>().pivot = new Vector2(0f, 1f);
        vpGO.GetComponent<Image>().color          = new Color(0f, 0f, 0f, 0.01f);
        vpGO.GetComponent<Mask>().showMaskGraphic = false;
        sr.viewport = vpGO.GetComponent<RectTransform>();

        var ctGO = NewGO("Content", vpGO.transform);
        var ctRT = ctGO.GetComponent<RectTransform>();
        ctRT.anchorMin = new Vector2(0f, 1f);
        ctRT.anchorMax = new Vector2(1f, 1f);
        ctRT.pivot     = new Vector2(0.5f, 1f);
        ctRT.sizeDelta = new Vector2(0f, 28f);
        sr.content = ctRT;

        var itemGO = NewGO("Item", ctGO.transform, typeof(Toggle), typeof(Image));
        itemGO.GetComponent<Image>().color = Color.clear;
        var itemRT = itemGO.GetComponent<RectTransform>();
        itemRT.anchorMin = new Vector2(0f, 0.5f);
        itemRT.anchorMax = new Vector2(1f, 0.5f);
        itemRT.sizeDelta = new Vector2(0f, 80f);

        var ibGO = NewGO("Item Background", itemGO.transform, typeof(Image));
        StretchFill(ibGO.GetComponent<RectTransform>());
        ibGO.GetComponent<Image>().color = new Color(0.13f, 0.16f, 0.24f, 1f);

        var icGO = NewGO("Item Checkmark", itemGO.transform, typeof(Image));
        var icRT = icGO.GetComponent<RectTransform>();
        icRT.anchorMin = new Vector2(0f, 0.5f); icRT.anchorMax = new Vector2(0f, 0.5f);
        icRT.sizeDelta = new Vector2(22f, 22f); icRT.anchoredPosition = new Vector2(18f, 0f);
        icGO.GetComponent<Image>().color  = new Color(0.30f, 0.82f, 0.42f, 1f);
        icGO.GetComponent<Image>().sprite = _circleSprite;

        var ilGO  = MakeTMP(itemGO.transform, "", 27f, ColText);
        var ilRT  = ilGO.GetComponent<RectTransform>();
        ilRT.anchorMin = Vector2.zero; ilRT.anchorMax = Vector2.one;
        ilRT.offsetMin = new Vector2(48f, 0f); ilRT.offsetMax = new Vector2(-10f, 0f);
        var ilTMP = ilGO.GetComponent<TextMeshProUGUI>();
        ilTMP.alignment = TextAlignmentOptions.MidlineLeft;
        ilTMP.enableWordWrapping = false;

        var tog = itemGO.GetComponent<Toggle>();
        tog.targetGraphic = ibGO.GetComponent<Image>();
        tog.graphic       = icGO.GetComponent<Image>();
        dd.itemText       = ilTMP;

        tGO.SetActive(false);
        dd.template = tRT;

        dd.ClearOptions();
        var list = new List<TMP_Dropdown.OptionData>();
        foreach (var o in options) list.Add(new TMP_Dropdown.OptionData(o));
        dd.AddOptions(list);
        return dd;
    }

    Button MakeSmallBtn(Transform parent, string label, Color bg, float minW, Action onClick)
    {
        var go = NewGO($"Btn_{label}", parent, typeof(Image), typeof(Button));
        go.GetComponent<Image>().color = bg;
        var le = go.AddComponent<LayoutElement>();
        le.minWidth = le.preferredWidth   = minW;
        le.minHeight = le.preferredHeight = 80f;
        go.GetComponent<Button>().onClick.AddListener(() => onClick?.Invoke());

        var t = MakeTMP(go.transform, label, 28f, ColText);
        StretchFill(t.GetComponent<RectTransform>());
        t.GetComponent<TextMeshProUGUI>().alignment = TextAlignmentOptions.Center;
        return go.GetComponent<Button>();
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Texture / sprite generators
    // ─────────────────────────────────────────────────────────────────────────

    // Soft anti-aliased circle (used for slider handles + swatch)
    static Sprite MakeCircleSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        float c = (size - 1) * 0.5f;
        var px = new Color32[size * size];
        for (int i = 0; i < px.Length; i++)
        {
            float dx = i % size - c;
            float dy = i / size - c;
            float a  = Mathf.Clamp01(c - Mathf.Sqrt(dx * dx + dy * dy) + 1f);
            px[i] = new Color32(255, 255, 255, (byte)(a * 255));
        }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    // Thin ring outline (wheel border)
    static Sprite MakeRingSprite(int size, int thickness)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        float c  = (size - 1) * 0.5f;
        var  px  = new Color32[size * size];
        for (int i = 0; i < px.Length; i++)
        {
            float dx   = i % size - c;
            float dy   = i / size - c;
            float dist = Mathf.Sqrt(dx * dx + dy * dy);
            float a    = Mathf.Clamp01(dist - c + thickness) *
                         Mathf.Clamp01(c - dist + 1f);
            px[i] = new Color32(255, 255, 255, (byte)(a * 255));
        }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    // Full-saturation HSV wheel (H = angle, S = radius, V = 1)
    static Texture2D MakeHSVWheelTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        float c  = (size - 1) * 0.5f;
        var  px  = new Color32[size * size];
        for (int i = 0; i < px.Length; i++)
        {
            float dx   = (i % size - c) / c;
            float dy   = (i / size - c) / c;
            float dist = Mathf.Sqrt(dx * dx + dy * dy);
            if (dist > 1f)
            {
                px[i] = default;
            }
            else
            {
                float hue = (Mathf.Atan2(dy, dx) / (Mathf.PI * 2f) + 1f) % 1f;
                // Blend to white at center (saturation = 0 → white)
                Color col = Color.HSVToRGB(hue, dist, 1f);
                px[i] = new Color32(
                    (byte)(col.r * 255), (byte)(col.g * 255),
                    (byte)(col.b * 255), 255);
            }
        }
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Micro-helpers
    // ─────────────────────────────────────────────────────────────────────────

    static GameObject NewGO(string name, Transform parent, params Type[] comps)
    {
        var all = new Type[comps.Length + 1];
        all[0] = typeof(RectTransform);
        Array.Copy(comps, 0, all, 1, comps.Length);
        var go = new GameObject(name, all);
        go.transform.SetParent(parent, false);
        return go;
    }

    static GameObject MakeTMP(Transform parent, string text, float size,
        Color color, bool bold = false)
    {
        var go  = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.text      = text;
        tmp.fontSize  = size;
        tmp.color     = color;
        if (bold) tmp.fontStyle = FontStyles.Bold;
        return go;
    }

    static void StretchFill(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    static void SetHLG(HorizontalLayoutGroup hlg, RectOffset padding, float spacing,
        TextAnchor align = TextAnchor.MiddleLeft)
    {
        hlg.padding                = padding;
        hlg.spacing                = spacing;
        hlg.childAlignment         = align;
        hlg.childForceExpandHeight = true;
        hlg.childForceExpandWidth  = false;
    }

    static string FmtVal(float v, float max) =>
        max > 1.5f ? v.ToString("F1") : v.ToString("F3");

    static void EnsureEventSystem()
    {
        if (FindObjectOfType<EventSystem>() == null)
        {
            var go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
            go.AddComponent<StandaloneInputModule>();
        }
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// HSV color wheel interaction
// ─────────────────────────────────────────────────────────────────────────────

public class ColorWheelPicker : MonoBehaviour, IPointerDownHandler, IDragHandler
{
    public Action<Color> OnColorChanged;

    RectTransform _rt;
    RectTransform _handle;
    float _h, _s, _v = 1f;

    public void Init(RectTransform handle, Color initialColor)
    {
        _rt     = GetComponent<RectTransform>();
        _handle = handle;
        Color.RGBToHSV(initialColor, out _h, out _s, out _v);
        UpdateHandle();
    }

    // Called by SyncFromFilter — updates position without firing callback
    public void SyncHSV(float h, float s, float v)
    {
        _h = h; _s = s; _v = v;
        UpdateHandle();
    }

    // Called when the value/brightness slider moves
    public void SetValue(float v)
    {
        _v = v;
        Fire();
    }

    public void OnPointerDown(PointerEventData e) => PickAt(e);
    public void OnDrag(PointerEventData e)        => PickAt(e);

    void PickAt(PointerEventData e)
    {
        if (_rt == null) return;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
            _rt, e.position, e.pressEventCamera, out var local)) return;

        float halfW = _rt.rect.width  * 0.5f;
        float halfH = _rt.rect.height * 0.5f;
        float normX = local.x / halfW;
        float normY = local.y / halfH;
        float dist  = Mathf.Clamp01(Mathf.Sqrt(normX * normX + normY * normY));

        _h = (Mathf.Atan2(normY, normX) / (Mathf.PI * 2f) + 1f) % 1f;
        _s = dist;

        UpdateHandle();
        Fire();
    }

    void UpdateHandle()
    {
        if (_handle == null || _rt == null) return;
        float r     = _rt.rect.width * 0.5f;
        float angle = _h * Mathf.PI * 2f;
        _handle.anchoredPosition = new Vector2(
            Mathf.Cos(angle) * _s * r,
            Mathf.Sin(angle) * _s * r);
    }

    void Fire() => OnColorChanged?.Invoke(Color.HSVToRGB(_h, _s, _v));
}

// ─────────────────────────────────────────────────────────────────────────────
// Panel drag handler
// ─────────────────────────────────────────────────────────────────────────────

public class ColorToneUIDragger : MonoBehaviour, IBeginDragHandler, IDragHandler
{
    public RectTransform Target;
    Vector2 _offset;

    public void OnBeginDrag(PointerEventData e)
    {
        var parentRT = Target.parent as RectTransform;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            parentRT, e.position, e.pressEventCamera, out var local);
        _offset = Target.anchoredPosition - local;
    }

    public void OnDrag(PointerEventData e)
    {
        if (Target == null) return;
        var parentRT = Target.parent as RectTransform;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            parentRT, e.position, e.pressEventCamera, out var local);
        Target.anchoredPosition = local + _offset;
    }
}
