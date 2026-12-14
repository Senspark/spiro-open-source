using System;
using System.Collections.Generic;
using Spiro.Inventory;

/// <summary>
/// Converts between MeditationManager types (FishTank, FishInfo, LandscapeInfo)
/// and the persistent inventory manager types (FishTankData, FishData, LandscapeData).
/// The primary mismatch is Rarity: MeditationTypes use the Rarity enum while
/// inventory managers use snake_case strings ("common", "super_rare", etc.).
/// </summary>
public static class MiddleBridge
{
    // Mirrors the private FishNames array in FishManager (common/rare/super_rare fish).
    private static readonly string[] FishNames = { "fish1", "fish2", "fish3", "fish4", "fish5", "fish6" };

    // ── FishTankData → FishTank ───────────────────────────────────────────────

    public static FishTank ToFishTank(FishTankData data)
    {
        if (data == null) return null;
        var cfg = FishTankManager.GetRarityConfig(data.rarity);
        return new FishTank
        {
            id               = data.id,
            rarity           = RarityHelper.Parse(data.rarity),
            starCoreCapacity = data.starCoreCapacity,
            curStarCore      = data.curStarCore,
            decorSlot        = data.decorSlot,
            curDecorSlot     = data.curDecorSlot,
            // Copy, never share: FishTank is a throwaway view object rebuilt on every
            // MeditationManager.allFishTanks access, but handing out the FishTankData list
            // instance itself let UI code (Decor drop-in) mutate persisted inventory state by
            // accident — which is how duplicate ids got into listFish. Mutations must go through
            // FishTankManager.AddFish/RemoveFish.
            listFish         = data.listFish      != null ? new List<int>(data.listFish)      : new List<int>(),
            listLandscape    = data.listLandscape != null ? new List<int>(data.listLandscape) : new List<int>(),
            active           = data.active,
            isBackground     = data.isBackground,
            backgroundPath   = !string.IsNullOrEmpty(data.backgroundPath)
                ? data.backgroundPath
                : FishTankManager.GetRandomBackgroundPath(data.rarity),
            pedestalId       = data.pedestalId,
            minBase          = cfg?.minBase ?? 0f,
            maxBase          = cfg?.maxBase ?? 0f,
        };
    }

    public static List<FishTank> ToFishTanks(List<FishTankData> list)
    {
        if (list == null) return new List<FishTank>();
        var result = new List<FishTank>(list.Count);
        foreach (var d in list)
            result.Add(ToFishTank(d));
        return result;
    }

    // ── FishData → FishInfo ───────────────────────────────────────────────────

    public static FishInfo ToFishInfo(FishData data)
    {
        if (data == null) return null;
        Rarity rarityEnum = RarityHelper.Parse(data.rarity);
        bool isAnimated = data.rarity == "epic" || data.rarity == "legend" || data.rarity == "super_legend";
        return new FishInfo
        {
            id         = data.id,
            fishTankId = data.fishTankId,
            rarity     = rarityEnum,
            weight     = data.weight,
            bonusRate  = data.bonusRate,
            name       = data.name,
            fishSize   = data.fishSize > 0f ? data.fishSize : 1.0f,
            renderer   = new FishRendererData
            {
                type      = isAnimated ? 1 : GetFishTypeIndex(data.name),
                fin       = 1,
                tail      = 1,
                animation = isAnimated ? data.name : null,
                rarity    = RarityHelper.GetNumber(rarityEnum),
                fishSize  = data.fishSize > 0f ? data.fishSize : 1.0f,
            },
        };
    }

    public static List<FishInfo> ToFishInfoList(List<FishData> list)
    {
        if (list == null) return new List<FishInfo>();
        var result = new List<FishInfo>(list.Count);
        foreach (var d in list)
            result.Add(ToFishInfo(d));
        return result;
    }

    // ── LandscapeData → LandscapeInfo ─────────────────────────────────────────

    public static LandscapeInfo ToLandscapeInfo(LandscapeData data)
    {
        if (data == null) return null;
        Rarity rarityEnum = RarityHelper.Parse(data.rarity);
        bool useAnimation = LandscapeManager.GetRarityConfig(data.rarity)?.useAnimation ?? false;
        Creature creature = null;
        if (data.creature != null)
        {
            creature = new Creature
            {
                name         = data.creature.name,
                useAnimation = data.rarity == "epic",
            };
        }
        return new LandscapeInfo
        {
            id           = data.id,
            fishTankId   = data.fishTankId,
            rarity       = rarityEnum,
            weight       = data.weight,
            bonusRate    = data.bonusRate,
            name         = data.name,
            pedestalPos  = data.pedestalPos,
            useAnimation = useAnimation,
            creature     = creature,
        };
    }

    public static List<LandscapeInfo> ToLandscapeInfoList(List<LandscapeData> list)
    {
        if (list == null) return new List<LandscapeInfo>();
        var result = new List<LandscapeInfo>(list.Count);
        foreach (var d in list)
            result.Add(ToLandscapeInfo(d));
        return result;
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    private static int GetFishTypeIndex(string name)
    {
        int idx = Array.IndexOf(FishNames, name);
        return idx >= 0 ? idx + 1 : 1;
    }

}
