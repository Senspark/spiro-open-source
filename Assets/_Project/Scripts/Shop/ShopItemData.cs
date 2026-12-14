using System;
using UnityEngine;
using Spiro.Shared;

namespace Spiro.Shop
{
    // ── Item type enum (mirrors React's ItemType from SlotManager) ──────────────
    public enum ShopItemType
    {
        FishTank,
        Fish,
        Landscape,
        BoxFishTank,
        BoxFishLandscape,
        Diamond,
        StreakFreeze,
    }

    // ── A single purchased item result ───────────────────────────────────────────
    /// <summary>
    /// Mirrors the React ItemVariant / ItemProps structure used in
    /// PopupBuySuccess, PopupBuySummary, and PopupBuyBundleSummary.
    /// </summary>
    [Serializable]
    public class ShopItemResult
    {
        public string       id;
        public ShopItemType type;
        public Rarity       rarity;
        public string       name;
        public string       displayName;
        public float        firstStat;
        public float        secondStat;
        /// <summary>-1 means "None"</summary>
        public int          containId = -1;
        /// <summary>Optional creature name for landscape items.</summary>
        public string       creatureName;
        /// <summary>Only for fish items</summary>
        public float        fishSize = 1.0f;
    }

    // ── Diamond pack definition ──────────────────────────────────────────────────
    /// <summary>
    /// Mirrors the diamondList array in ShopItem.tsx.
    /// </summary>
    [Serializable]
    public class DiamondPackData
    {
        public int    bonusAmount;
        public int    noBonusAmount;
        public string productId;
    }
}
