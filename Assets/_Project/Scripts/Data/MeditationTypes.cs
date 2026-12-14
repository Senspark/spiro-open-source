using System;
using System.Collections.Generic;
using Spiro.Fusion;
using UnityEngine;
using Spiro.Shared;

// ─── Enums ───────────────────────────────────────────────────────────────────

public enum Rarity
{
    Common,
    Rare,
    SuperRare,
    Epic,
    Legend,
    SuperLegend
}

public enum PlayMode
{
    Shuffle = 0,
    NonRepeat,
    RepeatAll,
    RepeatOne,
}

public enum FishState
{
    BEGIN,
    HOME,
    NORMAL,
    TARGET,
    FEEDING, // unused as a layer-level FSM state — feeding is now a per-fish overlay, see docs/fish_system.md
    CALM,
    RELAX,
    FOCUS,
    SLEEP,
    MOVE,
    AUTO_PLAY,
    SPORT,
    MANUAL
}

public enum DropType
{
    Fish,
    Landscape
}

// ─── Rarity Helpers ──────────────────────────────────────────────────────────

public static class RarityHelper
{
    private static readonly Dictionary<Rarity, int> ToNumber = new()
    {
        { Rarity.Common, 1 },
        { Rarity.Rare, 2 },
        { Rarity.SuperRare, 3 },
        { Rarity.Epic, 4 },
        { Rarity.Legend, 5 },
        { Rarity.SuperLegend, 6 },
    };

    private static readonly Dictionary<string, Rarity> FromString = new()
    {
        { "common", Rarity.Common },
        { "rare", Rarity.Rare },
        { "super_rare", Rarity.SuperRare },
        { "epic", Rarity.Epic },
        { "legend", Rarity.Legend },
        { "super_legend", Rarity.SuperLegend },
    };

    private static readonly Dictionary<Rarity, string> ToSnake = new()
    {
        { Rarity.Common, "common" },
        { Rarity.Rare, "rare" },
        { Rarity.SuperRare, "super_rare" },
        { Rarity.Epic, "epic" },
        { Rarity.Legend, "legend" },
        { Rarity.SuperLegend, "super_legend" },
    };
    
    private static readonly Dictionary<Rarity, string> ToDisplay = new()
    {
        { Rarity.Common, "Common" },
        { Rarity.Rare, "Rare" },
        { Rarity.SuperRare, "S-Rare" },
        { Rarity.Epic, "Epic" },
        { Rarity.Legend, "Legend" },
        { Rarity.SuperLegend, "S-Legend" },
    };
    
    private static readonly Dictionary<string, float> ToScale = new()
    {
        { "common", 1.2f },
        { "rare", 1.2f },
        { "super_rare", 1.2f },
        { "epic", 1.2f },
        { "legend", 0.3f },
        { "super_legend", 0.3f },
    };
    
    private static readonly Dictionary<Rarity, FusionRarity> ToFusionRarityDict = new()
    {
        // { Rarity.Common, FusionRarity.Common },
        { Rarity.Rare, FusionRarity.Rare },
        { Rarity.SuperRare, FusionRarity.SuperRare },
        { Rarity.Epic, FusionRarity.Epic },
        { Rarity.Legend, FusionRarity.Legend },
        { Rarity.SuperLegend, FusionRarity.SuperLegend },
    };
    
    private static readonly Dictionary<FusionRarity, Rarity> FromFusionRarityDict = new()
    {
        // { FusionRarity.Common, Rarity.Common },
        { FusionRarity.Rare, Rarity.Rare },
        { FusionRarity.SuperRare, Rarity.SuperRare },
        { FusionRarity.Epic, Rarity.Epic },
        { FusionRarity.Legend, Rarity.Legend },
        { FusionRarity.SuperLegend, Rarity.SuperLegend },
    };

    public static int GetNumber(Rarity rarity) => ToNumber[rarity];
    public static Rarity Parse(string s) => FromString[s];
    public static string ToSnakeCase(Rarity r) => ToSnake[r];
    public static string ToDisplayCase(Rarity r) => ToDisplay[r];
    public static float ToSpineScale(string s) => ToScale[s];
    public static float ToSpineScale(Rarity r) => ToScale[ToSnake[r]];
    public static FusionRarity ToFusionRarity(Rarity rarity) => ToFusionRarityDict[rarity];
    public static Rarity FromFusionRarity(FusionRarity fusionRarity) => FromFusionRarityDict[fusionRarity];
    public static readonly Dictionary<Rarity, (Color topColor, Color bodyColor)> RarityColors = new()
    {
        { Rarity.Common,      (new Color32(220, 220, 220, 255), new Color32(197, 197, 197, 255)) },
        { Rarity.Rare,        (new Color32(174, 245, 165, 255), new Color32(170, 234, 117, 255)) },
        { Rarity.SuperRare,   (new Color32(189, 143, 238, 255), new Color32(151,  80, 229, 255)) },
        { Rarity.Epic,        (new Color32(250, 189, 243, 255), new Color32(251,  91, 229, 255)) },
        { Rarity.Legend,      (new Color32(225, 206, 128, 255), new Color32(246, 197,  48, 255)) },
        { Rarity.SuperLegend, (new Color32(225, 128, 130, 255), new Color32(235,  29,  69, 255)) },
    };
}

// ─── Data Classes (from MeditationData.ts) ───────────────────────────────────

[Serializable]
public class Creature
{
    public bool useAnimation;
    public string name;
}

[Serializable]
public class LandscapeDecor
{
    public int id;
    public string name;
    public float bonusRate;
    public int pedestalPos;
    public bool useAnimation;
    public Creature creature;
}

[Serializable]
public class FishDecor
{
    public int id;
    public string name;
    public float bonusRate;
}

[Serializable]
public class FishTank
{
    public int id;
    public Rarity rarity;
    public float minBase;
    public float maxBase;
    public int starCoreCapacity;
    public int curStarCore;
    public int decorSlot;
    public int curDecorSlot;
    public List<int> listFish = new();
    public List<int> listLandscape = new();
    public bool active;
    public bool isBackground;
    public string backgroundPath;
    public int pedestalId;
}

[Serializable]
public class FishInfo
{
    public int id;
    public int fishTankId;
    public Rarity rarity;
    public int weight;
    public float bonusRate;
    public string name;
    public float fishSize = 1.0f;
    public FishRendererData renderer;
}

[Serializable]
public class FishDecorWeight
{
    public int fishId;
    public int decorWeight;
}

[Serializable]
public class FishRendererData
{
    public int id = -1; // owning fish's id, so runtime buffs (e.g. feeding size) can be keyed per fish
    public int type;
    public int fin;
    public int tail;
    public string animation;
    public int rarity;
    public float fishSize = 1.0f;
}

[Serializable]
public class LandscapeInfo
{
    public int id;
    public int fishTankId;
    public Rarity rarity;
    public int weight;
    public float bonusRate;
    public string name;
    public int pedestalPos;
    public bool useAnimation;
    public Creature creature;
}

/// <summary>
/// Loaded fish sprite parts (base + fin + tail).
/// Named FishSpriteData to avoid conflict with FishData.cs (FishName enum).
/// </summary>
public class FishSpriteData
{
    public Sprite Base;
    public Sprite Fin;
    public Sprite Tail;
}

[Serializable]
public class FishInputData
{
    public int type;
    public int fin;
    public int tail;
    public string animation;
    public int rarity;
}

// ─── Data Classes (from GameDataEvent.ts) ────────────────────────────────────

[Serializable]
public class AudioData
{
    public bool isPlaying;
    public float position;
    public float duration;
    public string name;
    public string displayName;
}

[Serializable]
public class SongConfig
{
    public string    key;
    public string    displayName;
    public int       iconId;
    public bool      isDownloaded;
    public AudioMode  primaryType;
    public AudioMode? secondaryType;
    // Non-null for downloaded tracks: absolute path on disk instead of bundled asset.
    public string    localFilePath;
    // BPM from the server audio config; null when tempo data is unavailable.
    public int?      tempo;
}

[Serializable]
public class StartGameData
{
    public string gameMode;
    public bool isDecor;
    public bool isRandom;
}

[Serializable]
public class UpdateThumbnailData
{
    public string name;
    public string rarity;
}

[Serializable]
public class DropInData
{
    public DropType drop;
    public int id;
    public int fishTankId;
    public Action onFail;
}

[Serializable]
public class DropInMultipleData
{
    public DropType drop;
    public int id;
    public int fishTankId;
}

[Serializable]
public class DropInCheatData
{
    public FishItemCheat fishCheat;
    public LandscapeItemCheat landscapeCheat;
    public bool hide;
    public int fishTankId;
}

[Serializable]
public class UnequipData
{
    public DropType drop;
    public int id;
    public int fishTankId;
}

[Serializable]
public class BannerData
{
    public bool bannerEnable;
    public float paddingBottom;
}

// ─── Data Classes (from AudioController.ts) ──────────────────────────────────

[Serializable]
public class Settings
{
    public bool music;
    public bool sound;
    public bool notification;
}

// ─── Data Classes (from MeditationManager.ts) ───────────────────────────────

[Serializable]
public class Subscription
{
    public float starCoreMultiplier;
}

// ─── Data Classes (from CheatChangePedestal.ts) ──────────────────────────────

[Serializable]
public class CheatPedestalData
{
    public Rarity rarity;
    public int value;
    public int count;
}

// ─── Data Classes (from CheatChangePedestal.ts) ──────────────────────────────

[Serializable]
public class CheatScaleFishData
{
    public string fishName;
    public float fishScale;
    public Transform fishTrf;
}

// ─── Data Classes (from DecorItemCheat.ts) ───────────────────────────────────

[Serializable]
public class FishTankCreationData
{
    public Rarity rarity;
}

[Serializable]
public class FishCreationData
{
    public int fishTankId;
    public Rarity rarity;
    public string name;
    public FishRendererData renderer;
}

[Serializable]
public class LandscapeCreationData
{
    public int fishTankId;
    public Rarity rarity;
    public string name;
    public bool useAnimation;
    public Creature creature;
    public int pedestalPos;
}