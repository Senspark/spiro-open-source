using System;

namespace Spiro.Shared
{
    [Serializable]
    public class SpiritLevelSaveData : SaveData
    {
        public override string FileName => "spirit_level.sav";

        // Main Level (1 - 7), preserved for legacy systems and server sync
        public int level = 1;

        // Sub-Level (1 - 21) based on ZenPointData.xlsx
        public int subLevel = 1;

        // Recent Practice (RP) points used for level maintenance
        public float currentRP = 0f;

        // UTC date string ("yyyy-MM-dd") of the last completed meditation session
        public string lastMeditationDate = "";

        // All-time cumulative Zen Point earned
        public long cumulativeZenPoint = 0;
    }
}
