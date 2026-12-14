using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;

// IMPORTANT: Assets must live inside a folder named exactly "Resources" under Assets/.
// Current layout expected: Assets/Resources/Resource/icon/, .../frame/, .../button/, etc.
// If you rename Assets/Resource/ → Assets/Resources/, update the path constants below
// from "Resource/icon" → "icon", "Resource/frame" → "frame", etc.
public class TestBuildHomeScene : MonoBehaviour
{
    // ── Resource paths (relative to any "Resources" folder in Assets/) ──────
    private const string ICON_PATH   = "assets/export/icon";
    private const string FRAME_PATH  = "assets/export/frame";
    private const string BUTTON_PATH = "assets/export/button";
    private const string SHOP_PATH   = "assets/export/shop";

    // ── Sprite loader with error logging ────────────────────────────────────
    private Sprite LoadSprite(string path)
    {
        var sp = ResourcesLoader.LoadSprite(path);
        if (sp == null)
            LogManager.LogError($"[HomeSceneUI] Failed to load sprite: '{path}' — " +
                           "check path and ensure texture type is 'Sprite' in Import Settings.");
        return sp;
    }

    void Start()
    {
        // ── Canvas ──────────────────────────────────────────────────────────
        var canvasGO = new GameObject("HomeCanvas");
        var canvas   = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode        = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(360, 800);
        scaler.matchWidthOrHeight  = 0.5f;

        canvasGO.AddComponent<GraphicRaycaster>();
        var root = canvasGO.transform;

        // ── Light-grey background ────────────────────────────────────────────
        var bg = MakeImage(root, null, "Background");
        bg.color = new Color(0.92f, 0.93f, 0.95f, 1f);
        StretchFull(bg.rectTransform);

        // ── Header bar ───────────────────────────────────────────────────────
        BuildHeader(root);

        // ── VIP Subscription badge ───────────────────────────────────────────
        BuildVipBadge(root);

        // ── PLAY & Shuffle buttons ───────────────────────────────────────────
        BuildPlayArea(root);

        // ── Bottom navigation bar ────────────────────────────────────────────
        BuildBottomNav(root);
    }

    // ── Header ──────────────────────────────────────────────────────────────

    void BuildHeader(Transform root)
    {
        var header = MakeImage(root, null, "Header");
        header.color = Color.white;
        var hRT = header.rectTransform;
        hRT.anchorMin        = new Vector2(0, 1);
        hRT.anchorMax        = new Vector2(1, 1);
        hRT.pivot            = new Vector2(0.5f, 1f);
        hRT.offsetMin        = Vector2.zero;
        hRT.offsetMax        = Vector2.zero;
        hRT.sizeDelta        = new Vector2(0, 60);

        // Avatar icon — left
        var avatar = MakeImage(hRT, LoadSprite(ICON_PATH + "/icon_user_login"), "Avatar");
        avatar.preserveAspect = true;
        var aRT = avatar.rectTransform;
        aRT.anchorMin = new Vector2(0, 0.5f);
        aRT.anchorMax = new Vector2(0, 0.5f);
        aRT.pivot     = new Vector2(0, 0.5f);
        aRT.anchoredPosition = new Vector2(10, 0);
        aRT.sizeDelta = new Vector2(40, 40);

        // Settings icon — right
        var settings = MakeImage(hRT, LoadSprite(ICON_PATH + "/icon_setting"), "Settings");
        settings.preserveAspect = true;
        var sRT = settings.rectTransform;
        sRT.anchorMin = new Vector2(1, 0.5f);
        sRT.anchorMax = new Vector2(1, 0.5f);
        sRT.pivot     = new Vector2(1, 0.5f);
        sRT.anchoredPosition = new Vector2(-10, 0);
        sRT.sizeDelta = new Vector2(36, 36);

        // Token row — centered
        var tokensGO = new GameObject("Tokens");
        tokensGO.transform.SetParent(hRT, false);
        var tokRT = tokensGO.AddComponent<RectTransform>();
        tokRT.anchorMin = new Vector2(0.5f, 0.5f);
        tokRT.anchorMax = new Vector2(0.5f, 0.5f);
        tokRT.pivot     = new Vector2(0.5f, 0.5f);
        tokRT.anchoredPosition = Vector2.zero;
        tokRT.sizeDelta        = new Vector2(220, 50);

        var hlg = tokensGO.AddComponent<HorizontalLayoutGroup>();
        hlg.childAlignment       = TextAnchor.MiddleCenter;
        hlg.spacing              = 6f;
        hlg.childForceExpandWidth  = false;
        hlg.childForceExpandHeight = false;

        // Three currency tokens: diamond (purple), star-core (blue), spirit-point (gold)
        BuildTokenItem(tokensGO.transform, ICON_PATH + "/icon_diamond",      "316");
        BuildTokenItem(tokensGO.transform, ICON_PATH + "/Icon_Star_Core",    "0");
        BuildTokenItem(tokensGO.transform, ICON_PATH + "/icon_spirit_point", "0");
    }

    void BuildTokenItem(Transform parent, string iconPath, string value)
    {
        var item = new GameObject("Token");
        item.transform.SetParent(parent, false);

        var hlg = item.AddComponent<HorizontalLayoutGroup>();
        hlg.childAlignment       = TextAnchor.MiddleCenter;
        hlg.spacing              = 2f;
        hlg.childForceExpandWidth  = false;
        hlg.childForceExpandHeight = false;

        var csf = item.AddComponent<ContentSizeFitter>();
        csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        csf.verticalFit   = ContentSizeFitter.FitMode.PreferredSize;

        // Icon (left of frame)
        var iconImg = MakeImage(item.transform, LoadSprite(iconPath), "TokenIcon");
        iconImg.preserveAspect = true;
        iconImg.rectTransform.sizeDelta = new Vector2(24, 24);
        var iconLE = iconImg.gameObject.AddComponent<LayoutElement>();
        iconLE.preferredWidth  = 24;
        iconLE.preferredHeight = 24;

        // Frame background containing value text
        var frameGO  = new GameObject("TokenFrame");
        frameGO.transform.SetParent(item.transform, false);
        var frameImg = frameGO.AddComponent<Image>();
        frameImg.sprite = LoadSprite(FRAME_PATH + "/frame_amount");
        frameImg.type   = Image.Type.Sliced;
        var frameRT = frameGO.GetComponent<RectTransform>();
        frameRT.sizeDelta = new Vector2(50, 26);
        var frameLE = frameGO.AddComponent<LayoutElement>();
        frameLE.preferredWidth  = 50;
        frameLE.preferredHeight = 26;

        // Value text inside frame
        var valGO  = new GameObject("Value");
        valGO.transform.SetParent(frameGO.transform, false);
        var valRT  = valGO.AddComponent<RectTransform>();
        valRT.anchorMin = Vector2.zero;
        valRT.anchorMax = Vector2.one;
        valRT.offsetMin = Vector2.zero;
        valRT.offsetMax = Vector2.zero;
        var valTxt = valGO.AddComponent<Text>();
        valTxt.text      = value;
        valTxt.fontSize  = 16;
        valTxt.fontStyle = FontStyle.Bold;
        valTxt.alignment = TextAnchor.MiddleCenter;
        valTxt.color     = Color.white;
        valTxt.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    // ── VIP Badge ────────────────────────────────────────────────────────────

    void BuildVipBadge(Transform root)
    {
        var vipGO = new GameObject("VIP_Badge");
        vipGO.transform.SetParent(root, false);
        var vipRT = vipGO.AddComponent<RectTransform>();
        vipRT.anchorMin        = new Vector2(0, 1);
        vipRT.anchorMax        = new Vector2(0, 1);
        vipRT.pivot            = new Vector2(0, 1);
        vipRT.anchoredPosition = new Vector2(8, -62);  // just below header
        vipRT.sizeDelta        = new Vector2(72, 88);

        var vlg = vipGO.AddComponent<VerticalLayoutGroup>();
        vlg.childAlignment       = TextAnchor.UpperCenter;
        vlg.spacing              = 2f;
        vlg.childForceExpandWidth  = true;
        vlg.childForceExpandHeight = false;

        // Circular frame
        var circleGO  = new GameObject("Circle");
        circleGO.transform.SetParent(vipGO.transform, false);
        var circleImg = circleGO.AddComponent<Image>();
        circleImg.sprite = LoadSprite(SHOP_PATH + "/shop_sub_frame_circle");
        circleImg.type   = Image.Type.Simple;
        circleImg.preserveAspect = true;
        var circleLE = circleGO.AddComponent<LayoutElement>();
        circleLE.preferredWidth  = 64;
        circleLE.preferredHeight = 64;

        // VIP lotus icon centered inside circle
        var vipIconGO  = new GameObject("VIP_Icon");
        vipIconGO.transform.SetParent(circleGO.transform, false);
        var vipIconImg = vipIconGO.AddComponent<Image>();
        vipIconImg.sprite = LoadSprite(SHOP_PATH + "/shop_sub_icon_vip");
        vipIconImg.type   = Image.Type.Simple;
        vipIconImg.preserveAspect = true;
        var vipIconRT  = vipIconGO.GetComponent<RectTransform>();
        vipIconRT.anchorMin = new Vector2(0.1f, 0.15f);
        vipIconRT.anchorMax = new Vector2(0.9f, 0.85f);
        vipIconRT.offsetMin = Vector2.zero;
        vipIconRT.offsetMax = Vector2.zero;

        // "Subscription" teal label
        var subLabelGO  = new GameObject("Sub_Label");
        subLabelGO.transform.SetParent(vipGO.transform, false);
        var subLabelImg = subLabelGO.AddComponent<Image>();
        subLabelImg.color = new Color(0.05f, 0.6f, 0.75f, 1f);
        var subLabelLE = subLabelGO.AddComponent<LayoutElement>();
        subLabelLE.preferredWidth  = 72;
        subLabelLE.preferredHeight = 18;

        var subTxtGO = new GameObject("Sub_Text");
        subTxtGO.transform.SetParent(subLabelGO.transform, false);
        var subTxtRT = subTxtGO.AddComponent<RectTransform>();
        subTxtRT.anchorMin = Vector2.zero;
        subTxtRT.anchorMax = Vector2.one;
        subTxtRT.offsetMin = Vector2.zero;
        subTxtRT.offsetMax = Vector2.zero;
        var subTxt = subTxtGO.AddComponent<Text>();
        subTxt.text      = "Subscription";
        subTxt.fontSize  = 9;
        subTxt.fontStyle = FontStyle.Bold;
        subTxt.alignment = TextAnchor.MiddleCenter;
        subTxt.color     = Color.white;
        subTxt.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    // ── Play Area ────────────────────────────────────────────────────────────

    void BuildPlayArea(Transform root)
    {
        // PLAY button — wide, bottom-center (offset left to leave room for shuffle)
        var playGO  = new GameObject("PlayButton");
        playGO.transform.SetParent(root, false);
        var playImg = playGO.AddComponent<Image>();
        playImg.sprite = LoadSprite(BUTTON_PATH + "/button_green_extra_long");
        playImg.type   = Image.Type.Sliced;
        playGO.AddComponent<Button>().targetGraphic = playImg;
        var playRT = playGO.GetComponent<RectTransform>();
        playRT.anchorMin        = new Vector2(0.5f, 0);
        playRT.anchorMax        = new Vector2(0.5f, 0);
        playRT.pivot            = new Vector2(0.5f, 0);
        playRT.anchoredPosition = new Vector2(-32, 78);
        playRT.sizeDelta        = new Vector2(180, 52);

        var playTxtGO = new GameObject("PlayText");
        playTxtGO.transform.SetParent(playGO.transform, false);
        var playTxtRT = playTxtGO.AddComponent<RectTransform>();
        playTxtRT.anchorMin = Vector2.zero;
        playTxtRT.anchorMax = Vector2.one;
        playTxtRT.offsetMin = Vector2.zero;
        playTxtRT.offsetMax = Vector2.zero;
        var playTxt = playTxtGO.AddComponent<Text>();
        playTxt.text      = "PLAY";
        playTxt.fontSize  = 28;
        playTxt.fontStyle = FontStyle.Bold;
        playTxt.alignment = TextAnchor.MiddleCenter;
        playTxt.color     = Color.white;
        playTxt.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        // Shuffle button — right of PLAY
        var shuffleGO  = new GameObject("ShuffleButton");
        shuffleGO.transform.SetParent(root, false);
        var shuffleImg = shuffleGO.AddComponent<Image>();
        shuffleImg.sprite = LoadSprite(BUTTON_PATH + "/button_green_medium");
        shuffleImg.type   = Image.Type.Sliced;
        shuffleGO.AddComponent<Button>().targetGraphic = shuffleImg;
        var shuffleRT = shuffleGO.GetComponent<RectTransform>();
        shuffleRT.anchorMin        = new Vector2(0.5f, 0);
        shuffleRT.anchorMax        = new Vector2(0.5f, 0);
        shuffleRT.pivot            = new Vector2(0, 0);
        shuffleRT.anchoredPosition = new Vector2(104, 78);
        shuffleRT.sizeDelta        = new Vector2(52, 52);

        var shuffleIconGO = new GameObject("ShuffleIcon");
        shuffleIconGO.transform.SetParent(shuffleGO.transform, false);
        var shuffleIconImg = shuffleIconGO.AddComponent<Image>();
        shuffleIconImg.sprite = LoadSprite(ICON_PATH + "/icon_shuffle");
        shuffleIconImg.preserveAspect = true;
        var shuffleIconRT = shuffleIconGO.GetComponent<RectTransform>();
        shuffleIconRT.anchorMin = new Vector2(0.15f, 0.15f);
        shuffleIconRT.anchorMax = new Vector2(0.85f, 0.85f);
        shuffleIconRT.offsetMin = Vector2.zero;
        shuffleIconRT.offsetMax = Vector2.zero;
    }

    // ── Bottom Navigation Bar ────────────────────────────────────────────────

    void BuildBottomNav(Transform root)
    {
        var navGO  = new GameObject("BottomNav");
        navGO.transform.SetParent(root, false);
        var navImg = navGO.AddComponent<Image>();
        navImg.sprite = LoadSprite(FRAME_PATH + "/frame_navigate");
        if (navImg.sprite == null)
        {
            // Fallback: solid dark-brown bar if sprite missing
            navImg.color = new Color(0.45f, 0.27f, 0.07f, 1f);
        }
        navImg.type = Image.Type.Sliced;
        var navRT = navGO.GetComponent<RectTransform>();
        navRT.anchorMin = new Vector2(0, 0);
        navRT.anchorMax = new Vector2(1, 0);
        navRT.pivot     = new Vector2(0.5f, 0);
        navRT.offsetMin = Vector2.zero;
        navRT.offsetMax = Vector2.zero;
        navRT.sizeDelta = new Vector2(0, 68);

        var hlg = navGO.AddComponent<HorizontalLayoutGroup>();
        hlg.childAlignment       = TextAnchor.MiddleCenter;
        hlg.padding              = new RectOffset(8, 8, 4, 4);
        hlg.spacing              = 0;
        hlg.childForceExpandWidth  = true;
        hlg.childForceExpandHeight = true;

        // (iconPath, label, isActive)
        var items = new (string icon, string label, bool active)[]
        {
            (ICON_PATH + "/icon_leaderboard", "Leaderboard", false),
            (ICON_PATH + "/icon_community",   "Community",   false),
            (ICON_PATH + "/icon_home",        "Home",        true),
            (ICON_PATH + "/icon_shop",        "Shop",        false),
            (ICON_PATH + "/icon_inventory",   "Inventory",   false),
        };

        foreach (var (icon, label, active) in items)
            BuildNavItem(navGO.transform, icon, label, active);
    }

    void BuildNavItem(Transform parent, string iconPath, string label, bool active)
    {
        var itemGO = new GameObject("Nav_" + label);
        itemGO.transform.SetParent(parent, false);

        var vlg = itemGO.AddComponent<VerticalLayoutGroup>();
        vlg.childAlignment       = TextAnchor.MiddleCenter;
        vlg.spacing              = 1f;
        vlg.childForceExpandWidth  = false;
        vlg.childForceExpandHeight = false;

        var iconImg = MakeImage(itemGO.transform, LoadSprite(iconPath), "NavIcon");
        iconImg.preserveAspect = true;
        iconImg.color = active ? Color.white : new Color(1f, 1f, 1f, 0.65f);
        iconImg.rectTransform.sizeDelta = new Vector2(30, 30);
        var iconLE = iconImg.gameObject.AddComponent<LayoutElement>();
        iconLE.preferredWidth  = 30;
        iconLE.preferredHeight = 30;

        var lblGO  = new GameObject("NavLabel");
        lblGO.transform.SetParent(itemGO.transform, false);
        var lblRT  = lblGO.AddComponent<RectTransform>();
        lblRT.sizeDelta = new Vector2(64, 13);
        var lblLE  = lblGO.AddComponent<LayoutElement>();
        lblLE.preferredWidth  = 64;
        lblLE.preferredHeight = 13;
        var lblTxt = lblGO.AddComponent<Text>();
        lblTxt.text      = label;
        lblTxt.fontSize  = active ? 11 : 10;
        lblTxt.fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
        lblTxt.alignment = TextAnchor.MiddleCenter;
        lblTxt.color     = active ? Color.white : new Color(1f, 1f, 1f, 0.65f);
        lblTxt.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    Image MakeImage(Transform parent, Sprite sprite, string name)
    {
        var go  = new GameObject(name);
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.type = Image.Type.Simple;
        if (sprite != null) img.sprite = sprite;
        return img;
    }

    void StretchFull(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}

