using UnityEngine;

public static class ZIndexConfig
{
    // Static images
    public const int BACKGROUND_IMAGE = -11000;
    public const int FOREGROUND_IMAGE = 95; // in front of all fish, still below the popup canvas (99)

    // Highest sortingOrder any fish may use. The popup canvas renders at 99 (PopupManager), so every
    // fish must stay strictly below it or fish would draw over open popups. FG_FISH_MAX is kept a few
    // below 99 for headroom; the whole fish/decor layout grows DOWNWARD (negative) from here, where
    // there's effectively unlimited room (sortingOrder is a 16-bit short, down to -32768).
    private const int POPUP_CANVAS_ORDER = 99;

    // Fish bands. Deliberately wide so every fish in the scene can be given a unique sortingOrder slot
    // by FishLayerRegistry — no two fish share a layer, and there's no longer any per-fish z nudge to
    // separate collisions. Each band fills a wide gap and never overlaps the decor bands below it, so
    // a fish can't steal a PEDESTAL / LANDSCAPE / CREATURE layer. Ordering back→front (all < 99):
    //   BACKGROUND_IMAGE < BG fish < PEDESTAL < LANDSCAPE < MG fish < CREATURE < FG fish < popup(99).
    private const int BG_FISH_MIN = -10000; // just above BACKGROUND_IMAGE (-11000)
    private const int BG_FISH_MAX = -8200;  // just below PEDESTAL_MIN (-8100)
    private const int MG_FISH_MIN = -6000;  // just above LANDSCAPE_MAX (-6100)
    private const int MG_FISH_MAX = -3100;  // just below CREATURE_MIN (-3000)
    private const int FG_FISH_MIN = -1900;  // just above CREATURE_MAX (-2000)
    private const int FG_FISH_MAX = 90;     // headroom below the popup canvas (POPUP_CANVAS_ORDER = 99)

    // Scene element bands
    private const int PEDESTAL_MIN = -8100;
    private const int PEDESTAL_MAX = -7100;
    private const int LANDSCAPE_MIN = -7000;
    private const int LANDSCAPE_MAX = -6100;
    private const int CREATURE_MIN = -3000;
    private const int CREATURE_MAX = -2000;

    // Band identifiers
    public const int BAND_BG = 0;
    public const int BAND_MG = 1;
    public const int BAND_FG = 2;

    private const float HALF_HEIGHT = 9.6f;

    private static int ZIndexByY(float y, int min, int max)
    {
        float t = (y + HALF_HEIGHT) / (2f * HALF_HEIGHT);
        t = Mathf.Clamp01(t);
        return Mathf.RoundToInt(max - t * (max - min));
    }

    public static int GetZIndexPedestal(float worldLayerY) =>
        ZIndexByY(worldLayerY, PEDESTAL_MIN, PEDESTAL_MAX);

    public static int GetZIndexLandscape(float worldLayerY) =>
        ZIndexByY(worldLayerY, LANDSCAPE_MIN, LANDSCAPE_MAX);

    public static int GetZIndexCreature(float worldLayerY) =>
        ZIndexByY(worldLayerY, CREATURE_MIN, CREATURE_MAX);

    public static (int min, int max) GetBandRange(int band) => band switch
    {
        BAND_BG => (BG_FISH_MIN, BG_FISH_MAX),
        BAND_MG => (MG_FISH_MIN, MG_FISH_MAX),
        BAND_FG => (FG_FISH_MIN, FG_FISH_MAX),
        _ => (FG_FISH_MIN, FG_FISH_MAX),
    };

    /// <summary>
    /// Sets sortingOrder on all Renderers (SpriteRenderer, MeshRenderer/Spine, etc.)
    /// in the hierarchy. Matches Cocos node.zIndex which orders the entire subtree.
    /// </summary>
    public static void ApplySortingOrder(GameObject go, int sortingOrder)
    {
        var order = sortingOrder;
        foreach (var renderer in go.GetComponentsInChildren<Renderer>())
        {
            renderer.sortingOrder = order;
            order++;
        }
    }
}
