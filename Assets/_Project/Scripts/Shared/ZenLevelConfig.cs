using System;
using Spiro.Localization;

namespace Spiro.Shared
{
    [Serializable]
    public struct ZenLevelEntry
    {
        public int subLevel;          // 1 - 21
        public int mainLevel;         // 1 - 7
        public string mainName;       // "Awakening", "Discovery", etc.
        public string subName;        // "Awakening 1", "Awakening 2", etc.
        public long minZenPoint;      // Min Zen Point threshold
        public long maxZenPoint;      // Max Zen Point threshold
        public float starCoreBonus;   // e.g. 0.005f (+0.5%)
        public float zenPointBonus;   // BZP: e.g. 0.005f (+0.5%)
        public int rpRequirement;     // RP required to maintain this level

        public ZenLevelEntry(
            int subLevel,
            int mainLevel,
            string mainName,
            string subName,
            long minZenPoint,
            long maxZenPoint,
            float starCoreBonus,
            float zenPointBonus,
            int rpRequirement)
        {
            this.subLevel = subLevel;
            this.mainLevel = mainLevel;
            this.mainName = mainName;
            this.subName = subName;
            this.minZenPoint = minZenPoint;
            this.maxZenPoint = maxZenPoint;
            this.starCoreBonus = starCoreBonus;
            this.zenPointBonus = zenPointBonus;
            this.rpRequirement = rpRequirement;
        }
    }

    /// <summary>
    /// Configuration table containing all 21 Sub-Levels and 7 Main Levels of Zen Level,
    /// along with bonus rates and maintenance RP thresholds.
    /// Source: ZenPointData.xlsx
    /// </summary>
    public static class ZenLevelConfig
    {
        public const int MinSubLevel = 1;
        public const int MaxSubLevel = 21;
        public const int MinMainLevel = 1;
        public const int MaxMainLevel = 7;

        // Base RP earned per 100% completion
        public const float BaseRp = 50f;

        // RP Decay rate per effective inactive day (5%)
        public const float RpDecayRate = 0.05f;

        // Days before decay begins
        public const int GracePeriodDays = 2;

        public static readonly ZenLevelEntry[] Entries = new ZenLevelEntry[]
        {
            new ZenLevelEntry(1,  1, "Awakening",     "Awakening 1",         0,   150, 0.000f, 0.000f,   0),
            new ZenLevelEntry(2,  1, "Awakening",     "Awakening 2",       151,   300, 0.005f, 0.005f,   0),
            new ZenLevelEntry(3,  1, "Awakening",     "Awakening 3",       301,   480, 0.005f, 0.005f,  25),
            new ZenLevelEntry(4,  2, "Discovery",     "Discovery 1",       481,   672, 0.010f, 0.005f,  40),
            new ZenLevelEntry(5,  2, "Discovery",     "Discovery 2",       673,   867, 0.010f, 0.010f,  55),
            new ZenLevelEntry(6,  2, "Discovery",     "Discovery 3",       868,  1075, 0.015f, 0.010f,  70),
            new ZenLevelEntry(7,  3, "Inner Peace",   "Inner Peace 1",    1076,  1322, 0.020f, 0.010f,  85),
            new ZenLevelEntry(8,  3, "Inner Peace",   "Inner Peace 2",    1323,  1626, 0.020f, 0.015f, 100),
            new ZenLevelEntry(9,  3, "Inner Peace",   "Inner Peace 3",    1627,  1984, 0.025f, 0.015f, 115),
            new ZenLevelEntry(10, 4, "Harmony",       "Harmony 1",        1985,  2381, 0.030f, 0.015f, 130),
            new ZenLevelEntry(11, 4, "Harmony",       "Harmony 2",        2382,  2857, 0.030f, 0.020f, 145),
            new ZenLevelEntry(12, 4, "Harmony",       "Harmony 3",        2858,  3428, 0.035f, 0.020f, 160),
            new ZenLevelEntry(13, 5, "Expansion",     "Expansion 1",      3429,  4148, 0.040f, 0.020f, 175),
            new ZenLevelEntry(14, 5, "Expansion",     "Expansion 2",      4149,  5019, 0.040f, 0.025f, 190),
            new ZenLevelEntry(15, 5, "Expansion",     "Expansion 3",      5020,  6073, 0.045f, 0.025f, 205),
            new ZenLevelEntry(16, 6, "Acceptance",    "Acceptance 1",     6074,  7105, 0.050f, 0.025f, 220),
            new ZenLevelEntry(17, 6, "Acceptance",    "Acceptance 2",     7106,  8313, 0.050f, 0.030f, 235),
            new ZenLevelEntry(18, 6, "Acceptance",    "Acceptance 3",     8314,  9726, 0.055f, 0.030f, 250),
            new ZenLevelEntry(19, 7, "Transcendence", "Transcendence 1",  9727, 11477, 0.060f, 0.030f, 265),
            new ZenLevelEntry(20, 7, "Transcendence", "Transcendence 2", 11478, 13543, 0.060f, 0.035f, 280),
            new ZenLevelEntry(21, 7, "Transcendence", "Transcendence 3", 13544, 15981, 0.065f, 0.035f, 295),
        };

        /// <summary>
        /// Retrieves the entry for a given sub-level (1 to 21). Clamped within bounds.
        /// </summary>
        public static ZenLevelEntry GetEntry(int subLevel)
        {
            int index = Math.Max(MinSubLevel, Math.Min(subLevel, MaxSubLevel)) - 1;
            return Entries[index];
        }

        /// <summary>
        /// Returns localized sub-level display name (e.g. "Awakening 1" or translated).
        /// Key pattern: "zen_level_name_{mainName}" -> e.g. "zen_level_name_awakening".
        /// </summary>
        public static string GetLocalizedSubName(int subLevel)
        {
            var entry = GetEntry(subLevel);
            string mainKey = $"zen_level_name_{entry.mainName.ToLowerInvariant().Replace(" ", "_")}";
            string resolvedMain = LocalizationService.Resolve(mainKey, TextCaseOption.UpperFirst);
            if (!string.IsNullOrEmpty(resolvedMain))
            {
                int subIndex = ((entry.subLevel - 1) % 3) + 1;
                return $"{resolvedMain} {subIndex}";
            }
            return entry.subName;
        }

        /// <summary>
        /// Returns localized main level display name (e.g. "Awakening" or translated).
        /// </summary>
        public static string GetLocalizedMainName(int mainLevel)
        {
            int sampleSub = (Math.Max(MinMainLevel, Math.Min(mainLevel, MaxMainLevel)) - 1) * 3 + 1;
            var entry = GetEntry(sampleSub);
            string mainKey = $"zen_level_name_{entry.mainName.ToLowerInvariant().Replace(" ", "_")}";
            string resolvedMain = LocalizationService.Resolve(mainKey, TextCaseOption.UpperFirst);
            return !string.IsNullOrEmpty(resolvedMain) ? resolvedMain : entry.mainName;
        }

        /// <summary>
        /// Finds the qualified Sub-Level (1-21) strictly based on cumulative Zen Point.
        /// </summary>
        public static int GetSubLevelByZenPoint(long zenPoint)
        {
            if (zenPoint <= 0) return MinSubLevel;

            for (int i = Entries.Length - 1; i >= 0; i--)
            {
                if (zenPoint >= Entries[i].minZenPoint)
                {
                    return Entries[i].subLevel;
                }
            }

            return MinSubLevel;
        }

        /// <summary>
        /// Calculates the effective Sub-Level considering both accumulated Zen Point (unlock threshold)
        /// and current RP (maintenance requirement). If RP is insufficient to maintain the unlocked tier,
        /// the level falls back to the highest tier whose RP requirement is satisfied.
        /// </summary>
        public static int GetEffectiveSubLevel(long zenPoint, float currentRp)
        {
            int potentialSubLevel = GetSubLevelByZenPoint(zenPoint);

            // Check maintenance requirement from potential level downwards
            for (int level = potentialSubLevel; level >= MinSubLevel; level--)
            {
                var entry = GetEntry(level);
                if (currentRp >= entry.rpRequirement)
                {
                    return level;
                }
            }

            return MinSubLevel;
        }

        /// <summary>
        /// Calculates progress towards the next sub-level tier (0.0f to 1.0f).
        /// </summary>
        public static float GetTierProgress(long zenPoint, int subLevel, out long currentInTier, out long tierTotal)
        {
            var entry = GetEntry(subLevel);
            if (subLevel >= MaxSubLevel)
            {
                currentInTier = Math.Max(0, zenPoint - entry.minZenPoint);
                tierTotal = Math.Max(1, entry.maxZenPoint - entry.minZenPoint);
                return 1f;
            }

            long range = entry.maxZenPoint - entry.minZenPoint + 1;
            tierTotal = Math.Max(1, range);
            currentInTier = Math.Max(0, Math.Min(range, zenPoint - entry.minZenPoint));
            return (float)currentInTier / tierTotal;
        }
    }
}
