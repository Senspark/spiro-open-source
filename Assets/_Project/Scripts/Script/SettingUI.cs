using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;

// IMPORTANT: For Resources.LoadAll to work, the asset folders must be inside a folder
// named exactly "Resources" under Assets/. In the Unity Editor Project panel, right-click
// the "Resource" folder and rename it to "Resources", then change the ResourcesPath.Setting
// constants (Assets/_Project/Scripts/Shared/ResourcesPath.cs) from "Resource/button" → "button",
// "Resource/frame" → "frame", "Resource/icon" → "icon".

public class DynamicSettingsUI : MonoBehaviour
{
    private Sprite[] _buttonSprites;
    private Sprite[] _frameSprites;
    private Sprite[] _iconSprites;

    void Start()
    {
        // Set camera background to dark navy blue
        if (Camera.main != null)
        {
            Camera.main.clearFlags = CameraClearFlags.SolidColor;
            Camera.main.backgroundColor = new Color(0.04f, 0.12f, 0.35f, 1f);
        }

        // Load sprites by exact folder (requires a "Resources" parent folder — see note above)
        _buttonSprites = ResourcesLoader.LoadAll<Sprite>(ResourcesPath.Setting.Buttons);
        _frameSprites  = ResourcesLoader.LoadAll<Sprite>(ResourcesPath.Setting.Frames);
        _iconSprites   = ResourcesLoader.LoadAll<Sprite>(ResourcesPath.Setting.Icons);

        if (_buttonSprites.Length == 0 || _frameSprites.Length == 0 || _iconSprites.Length == 0)
            LogManager.LogWarning("[SettingsUI] One or more sprite folders loaded empty. " +
                             "Ensure asset folders are inside a folder named 'Resources' in Unity.");

        // Build canvas and UI
        var canvas = CreateCanvas();
        BuildUI(canvas.transform);
    }

    // ─── Canvas ─────────────────────────────────────────────────────────────

    Canvas CreateCanvas()
    {
        var go = new GameObject("SettingsCanvas");
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(360, 800);
        scaler.matchWidthOrHeight = 0.5f;
        go.AddComponent<GraphicRaycaster>();
        return canvas;
    }

    // ─── UI Layout ──────────────────────────────────────────────────────────

    void BuildUI(Transform root)
    {
        // Solid dark-navy background panel (covers entire screen)
        var bg = MakeImage(root, null, "Background");
        bg.color = new Color(0.04f, 0.12f, 0.35f, 1f);
        StretchFull(bg.rectTransform);

        // Back button — top-left circular button
        var backBtn = MakeButton(root, GetSprite("button_back"), null, null, "BackButton");
        SetRect(backBtn, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1),
                new Vector2(15, -15), new Vector2(55, 55));

        // "SETTINGS" title — gold/yellow
        var title = MakeText(root, "SETTINGS", 26, FontStyle.Bold,
                             new Color(1f, 0.85f, 0.1f), TextAnchor.MiddleCenter, "Title");
        SetRect(title, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1),
                new Vector2(0, -45), new Vector2(220, 40));

        // Horizontal gold divider under title
        var divider = MakeImage(root, null, "Divider");
        divider.color = new Color(1f, 0.75f, 0.1f, 1f);
        SetRect(divider, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1),
                new Vector2(0, -90), new Vector2(290, 3));

        // Toggle container panel (frame_contain_setting = rounded blue panel)
        var container = MakeImage(root, GetSprite("frame_contain_setting"), "ToggleContainer");
        container.type = Image.Type.Simple;
        SetRect(container, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1),
                new Vector2(0, -100), new Vector2(310, 130));

        // Three toggles: Music, Sound, Notification
        float[] xPositions = { -100f, 0f, 100f };
        string[] toggleLabels = { "Music", "Sound", "Notification" };
        for (int i = 0; i < 3; i++)
            BuildToggle(container.transform, toggleLabels[i], xPositions[i]);

        // "Join our Discord" green button with Discord icon
        var discordBtn = BuildSocialButton(root, "Join our Discord",
            GetSprite("button_green_medium"), GetSprite("icon_discord"), "DiscordButton");
        SetRect(discordBtn, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1),
                new Vector2(0, -252), new Vector2(270, 52));

        // "Join our Telegram" green button with Telegram icon
        var telegramBtn = BuildSocialButton(root, "Join our Telegram",
            GetSprite("button_green_medium"), GetSprite("icon_tg"), "TelegramButton");
        SetRect(telegramBtn, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1),
                new Vector2(0, -314), new Vector2(270, 52));

        // "Save my progress" blue button
        var saveBtn = MakeButton(root, GetSprite("button_blue_medium"), "Save my progress", null, "SaveButton");
        SetRect(saveBtn, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1),
                new Vector2(0, -376), new Vector2(270, 52));

        // Terms of Use — yellow link text (bottom-left)
        var terms = MakeText(root, "Terms of Use", 14, FontStyle.Normal,
                             new Color(1f, 0.88f, 0.15f), TextAnchor.MiddleCenter, "TermsOfUse");
        SetRect(terms, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1),
                new Vector2(-75, -448), new Vector2(110, 28));
        terms.gameObject.AddComponent<Button>();

        // Privacy Policy — yellow link text (bottom-right)
        var privacy = MakeText(root, "Privacy Policy", 14, FontStyle.Normal,
                               new Color(1f, 0.88f, 0.15f), TextAnchor.MiddleCenter, "PrivacyPolicy");
        SetRect(privacy, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1),
                new Vector2(75, -448), new Vector2(110, 28));
        privacy.gameObject.AddComponent<Button>();

        // Version text — bottom-center, faint
        var version = MakeText(root, "Version ()", 12, FontStyle.Normal,
                               new Color(0.55f, 0.65f, 0.95f, 0.75f), TextAnchor.MiddleCenter, "VersionText");
        SetRect(version, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0),
                new Vector2(0, 35), new Vector2(200, 28));
    }

    // ─── Toggle Group ────────────────────────────────────────────────────────

    void BuildToggle(Transform parent, string label, float localX)
    {
        var groupGO = new GameObject(label + "Toggle");
        groupGO.transform.SetParent(parent, false);
        var groupRect = groupGO.AddComponent<RectTransform>();
        groupRect.sizeDelta = new Vector2(85, 110);
        groupRect.anchoredPosition = new Vector2(localX, 0);

        // Label (teal text above switch)
        var labelTxt = MakeText(groupGO.transform, label, 13, FontStyle.Bold,
                                new Color(0.4f, 1f, 0.88f), TextAnchor.MiddleCenter, "Label");
        var lr = labelTxt.GetComponent<RectTransform>();
        lr.sizeDelta = new Vector2(85, 22);
        lr.anchoredPosition = new Vector2(0, 32);

        // Switch track background (shows ON or OFF sprite)
        var switchImg = MakeImage(groupGO.transform, GetSprite("button_switch_on"), "SwitchTrack");
        switchImg.type = Image.Type.Simple;
        switchImg.preserveAspect = false;
        var sr = switchImg.GetComponent<RectTransform>();
        sr.sizeDelta = new Vector2(72, 34);
        sr.anchoredPosition = new Vector2(0, 0);

        // Knob circle (button_switch_way = green circle)
        var knob = MakeImage(switchImg.transform, GetSprite("button_switch_way"), "Knob");
        knob.type = Image.Type.Simple;
        var kr = knob.GetComponent<RectTransform>();
        kr.sizeDelta = new Vector2(30, 30);
        kr.anchoredPosition = new Vector2(16, 0);   // right = ON position

        // "ON" text on the switch track
        var stateText = MakeText(switchImg.transform, "ON", 11, FontStyle.Bold,
                                 Color.white, TextAnchor.MiddleCenter, "StateLabel");
        var str = stateText.GetComponent<RectTransform>();
        str.sizeDelta = new Vector2(32, 30);
        str.anchoredPosition = new Vector2(-14, 0);

        // Toggle component — updates visuals on value change
        var toggle = groupGO.AddComponent<Toggle>();
        toggle.targetGraphic = switchImg;
        toggle.isOn = true;

        toggle.onValueChanged.AddListener(isOn =>
        {
            switchImg.sprite = GetSprite(isOn ? "button_switch_on" : "button_switch_off");
            kr.anchoredPosition = new Vector2(isOn ? 16f : -16f, 0f);
            stateText.text = isOn ? "ON" : "OFF";
        });
    }

    // ─── Social Button (icon + centred label) ────────────────────────────────

    RectTransform BuildSocialButton(Transform parent, string label, Sprite bg, Sprite icon, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = bg;
        img.type = Image.Type.Simple;

        if (icon != null)
        {
            var iconImg = MakeImage(go.transform, icon, "Icon");
            iconImg.type = Image.Type.Simple;
            iconImg.preserveAspect = true;
            var ir = iconImg.GetComponent<RectTransform>();
            ir.anchorMin = new Vector2(0, 0.5f);
            ir.anchorMax = new Vector2(0, 0.5f);
            ir.pivot     = new Vector2(0, 0.5f);
            ir.anchoredPosition = new Vector2(12, 0);
            ir.sizeDelta = new Vector2(32, 32);
        }

        var txt = MakeText(go.transform, label, 18, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter, "Label");
        var tr = txt.GetComponent<RectTransform>();
        tr.anchorMin = Vector2.zero;
        tr.anchorMax = Vector2.one;
        tr.offsetMin = Vector2.zero;
        tr.offsetMax = Vector2.zero;

        return go.GetComponent<RectTransform>();
    }

    // ─── Factory helpers ─────────────────────────────────────────────────────

    Image MakeImage(Transform parent, Sprite sprite, string goName = "Image")
    {
        var go = new GameObject(goName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        return img;
    }

    Text MakeText(Transform parent, string content, int fontSize, FontStyle style,
                  Color color, TextAnchor anchor, string goName = "Text")
    {
        var go = new GameObject(goName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        go.transform.SetParent(parent, false);
        var txt = go.GetComponent<Text>();
        txt.text      = content;
        txt.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        txt.fontSize  = fontSize;
        txt.fontStyle = style;
        txt.color     = color;
        txt.alignment = anchor;
        return txt;
    }

    RectTransform MakeButton(Transform parent, Sprite bg, string label, Sprite icon, string goName = "Button")
    {
        var go = new GameObject(goName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = bg;
        img.type   = Image.Type.Simple;

        if (!string.IsNullOrEmpty(label))
        {
            var txt = MakeText(go.transform, label, 18, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter, "Label");
            var tr = txt.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = Vector2.zero;
            tr.offsetMax = Vector2.zero;
        }
        return go.GetComponent<RectTransform>();
    }

    // ─── Layout helpers ──────────────────────────────────────────────────────

    void SetRect(Component c, Vector2 ancMin, Vector2 ancMax, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        var r = c.GetComponent<RectTransform>();
        r.anchorMin       = ancMin;
        r.anchorMax       = ancMax;
        r.pivot           = pivot;
        r.anchoredPosition = pos;
        r.sizeDelta       = size;
    }

    void StretchFull(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
    }

    // ─── Sprite lookup ───────────────────────────────────────────────────────

    /// <summary>Finds a sprite by its exact asset name across all loaded sprite arrays.</summary>
    Sprite GetSprite(string exactName)
    {
        foreach (var arr in new[] { _buttonSprites, _frameSprites, _iconSprites })
        {
            if (arr == null) continue;
            foreach (var s in arr)
                if (s != null && s.name == exactName) return s;
        }
        LogManager.LogWarning($"[SettingsUI] Sprite '{exactName}' not found. " +
                         "Check asset name and Resources folder setup.");
        return null;
    }
}