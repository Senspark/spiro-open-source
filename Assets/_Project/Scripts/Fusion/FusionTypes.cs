using System;
using System.Collections.Generic;
using UnityEngine;
using Spiro.Shared;

namespace Spiro.Fusion
{
    // ── Fusion item type (mirrors React's ItemType from SlotManager) ─────────────
    /// <summary>
    /// All item types supported by the Fusion scene.
    /// Mirrors: ItemType = 'fishTank' | 'fish' | 'landscape' | 'sneaker' | 'insole'
    /// </summary>
    public enum FusionItemType
    {
        FishTank,
        Fish,
        Landscape,
        Sneaker,
        Insole
    }

    // ── Rarity enum ──────────────────────────────────────────────────────────────
    /// <summary>
    /// Rarities available in Fusion.
    /// Mirrors: 'rare' | 'super_rare' | 'epic' | 'legend' | 'super_legend'
    /// </summary>
    public enum FusionRarity
    {
        Rare,
        SuperRare,
        Epic,
        Legend,
        SuperLegend
    }

    // ── Rarity display info ───────────────────────────────────────────────────────
    /// <summary>
    /// Static metadata per rarity (name, rarity string key, icon path, frame path).
    /// Mirrors: rarityList[] in Fusion.tsx.
    /// </summary>
    [Serializable]
    public class RarityInfo
    {
        public FusionRarity rarity;
        public string       name;
        public string       rarityKey;   // e.g. "rare", "super_rare"
        public string       iconPath;    // Resources.Load path for rarity icon
        public string       framePath;   // Resources.Load path for fusion frame
        public Color        labelColor;
    }

    // ── FusionInfo (computed per rarity tier) ─────────────────────────────────────
    /// <summary>
    /// Computed fusion state for a single rarity tier.
    /// Mirrors: FusionInfoExtendedType in Fusion.tsx.
    /// Produced by FusionSceneManager.CalculateFusion().
    /// </summary>
    [Serializable]
    public class FusionInfo
    {
        public bool   canFusion;
        public int    material;
        public int    remainder;
        public int    fusionRate;    // 0–100 %
        public int    fusionCount;
        public float  cost;
        public string materialRarity;
        public bool   isShowSubFrame;
    }

    // ── FusionItemResult ──────────────────────────────────────────────────────────
    /// <summary>
    /// A single item returned from a fusion network call.
    /// Mirrors: ItemVariant / the object returned by manager.fusion() in React.
    /// </summary>
    [Serializable]
    public class FusionItemResult
    {
        public int           id;
        public FusionItemType itemType;
        public FusionRarity  rarity;
        public string        name;
        public string        displayName;
        public float         firstStat;
        public float         secondStat;
        public int           containId = -1;
        public string        creatureName;
        public float         fishSize = 1.0f;
    }

    // ── Static lookup tables ──────────────────────────────────────────────────────
    /// <summary>
    /// Shared static data: rarity list, cost tables, label colours.
    /// Mirrors: rarityList, rarityFusionCost, rarityFusionFishLandscapeCost,
    ///          rarityLabelColors in Fusion.tsx.
    /// </summary>
    public static class FusionData
    {
        // Rarity order (index 0 = Rare, index 4 = SuperLegend)
        public static readonly List<RarityInfo> RarityList = new List<RarityInfo>
        {
            new RarityInfo {
                rarity    = FusionRarity.Rare,
                name      = "Rare",
                rarityKey = "rare",
                iconPath  = ResourcesPath.Fusion.RarityRare,
                framePath = ResourcesPath.Fusion.FrameRare,
                labelColor = new Color(0.200f, 0.655f, 0.067f) // #33a711
            },
            new RarityInfo {
                rarity    = FusionRarity.SuperRare,
                name      = "Super Rare",
                rarityKey = "super_rare",
                iconPath  = ResourcesPath.Fusion.RaritySuperRare,
                framePath = ResourcesPath.Fusion.FrameSuperRare,
                labelColor = new Color(0.365f, 0.153f, 0.749f) // #5d27bf
            },
            new RarityInfo {
                rarity    = FusionRarity.Epic,
                name      = "Epic",
                rarityKey = "epic",
                iconPath  = ResourcesPath.Fusion.RarityEpic,
                framePath = ResourcesPath.Fusion.FrameEpic,
                labelColor = new Color(0.961f, 0.224f, 0.553f) // #f5398d
            },
            new RarityInfo {
                rarity    = FusionRarity.Legend,
                name      = "Legend",
                rarityKey = "legend",
                iconPath  = ResourcesPath.Fusion.RarityLegend,
                framePath = ResourcesPath.Fusion.FrameLegend,
                labelColor = new Color(0.976f, 0.675f, 0.000f) // #f9ac00
            },
            new RarityInfo {
                rarity    = FusionRarity.SuperLegend,
                name      = "Super Legend",
                rarityKey = "super_legend",
                iconPath  = ResourcesPath.Fusion.RaritySuperLegend,
                framePath = ResourcesPath.Fusion.FrameSuperLegend,
                labelColor = new Color(0.820f, 0.059f, 0.145f) // #d10f25
            },
        };

        // Cost per fusion for FishTank / Sneaker
        // Mirrors: rarityFusionCost in Fusion.tsx
        public static readonly Dictionary<string, float> RarityFusionCost = new Dictionary<string, float>
        {
            { "rare",         50f  },
            { "super_rare",   77f  },
            { "epic",         90f  },
            { "legend",      152f  },
            { "super_legend", 254f },
        };

        // Cost per fusion for Fish / Landscape / Insole
        // Mirrors: rarityFusionFishLandscapeCost in Fusion.tsx
        public static readonly Dictionary<string, float> RarityFusionFishLandscapeCost = new Dictionary<string, float>
        {
            { "rare",         25f  },
            { "super_rare",   38f  },
            { "epic",         45f  },
            { "legend",       76f  },
            { "super_legend", 127f },
        };

        /// <summary>Returns true when this item type uses the FishTank/Sneaker cost table.</summary>
        public static bool UseHighCostTable(FusionItemType itemType)
            => itemType == FusionItemType.FishTank || itemType == FusionItemType.Sneaker;

        /// <summary>Get tier cost for the given rarity key and item type.</summary>
        public static float GetTierCost(string rarityKey, FusionItemType itemType)
        {
            var table = UseHighCostTable(itemType) ? RarityFusionCost : RarityFusionFishLandscapeCost;
            return table.TryGetValue(rarityKey, out float c) ? c : 0f;
        }

        /// <summary>Generic fallback icon path for a FusionItemType.</summary>
        public static string GetItemIconPath(FusionItemType itemType)
        {
            switch (itemType)
            {
                case FusionItemType.FishTank:  return ResourcesPath.Icon.FishTank;
                case FusionItemType.Fish:      return ResourcesPath.Icon.Fish;
                case FusionItemType.Landscape: return ResourcesPath.Icon.Landscape;
                case FusionItemType.Sneaker:   return ResourcesPath.Icon.Sneaker;
                case FusionItemType.Insole:    return ResourcesPath.Icon.Insole;
                default:                      return ResourcesPath.Icon.FishTank;
            }
        }

        /// <summary>
        /// Loads the actual sprite for a FusionItemResult, mirroring the path logic used
        /// in PopupInventoryFish and PopupInventoryLandscape.
        /// Falls back to the generic icon if no specific image is found.
        /// </summary>
        public static Sprite LoadItemSprite(FusionItemResult item)
        {
            Sprite spr = null;

            if (item.itemType == FusionItemType.Fish)
            {
                // Basic fish (fish1–fish6) use Type_N_full naming
                int basicIndex = item.name switch
                {
                    "fish1" => 1, "fish2" => 2, "fish3" => 3,
                    "fish4" => 4, "fish5" => 5, "fish6" => 6,
                    _ => 0
                };
                if (basicIndex > 0)
                    spr = ResourcesLoader.LoadSprite(ResourcesPath.Fish.Full(basicIndex));
                // Epic / Legend / Super-Legend fish live in subfolders
                if (spr == null)
                {
                    string rk = RarityToKey(item.rarity);
                    if (rk == "epic" || rk == "legend" || rk == "super_legend")
                        spr = ResourcesLoader.LoadSprite(ResourcesPath.Fish.Rarity(rk, item.name));
                }
                // Generic fish folder fallback
                if (spr == null) spr = ResourcesLoader.LoadSprite(ResourcesPath.Fish.Named(item.name));
            }
            else if (item.itemType == FusionItemType.Landscape)
            {
                string rk = RarityToKey(item.rarity);
                // Legend / Super-Legend landscapes live in subfolders
                if (rk == "legend" || rk == "super_legend")
                    spr = ResourcesLoader.LoadSprite(ResourcesPath.Landscape.Rarity(rk, item.name));
                // Common landscapes folder fallback
                if (spr == null) spr = ResourcesLoader.LoadSprite(ResourcesPath.Landscape.Named(item.name));
            }

            // Final fallback: generic item icon
            if (spr == null) spr = ResourcesLoader.LoadSprite(GetItemIconPath(item.itemType));
            return spr;
        }

        /// <summary>Converts FusionRarity enum to its string key (e.g. "super_legend").</summary>
        public static string RarityToKey(FusionRarity rarity) => rarity switch
        {
            FusionRarity.Rare        => "rare",
            FusionRarity.SuperRare   => "super_rare",
            FusionRarity.Epic        => "epic",
            FusionRarity.Legend      => "legend",
            FusionRarity.SuperLegend => "super_legend",
            _                        => "rare",
        };

    }
}

