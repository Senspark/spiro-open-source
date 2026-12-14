using System;
using System.Collections.Generic;

namespace Spiro.Shared
{
    [Serializable]
    public class DailyQuestSlotProgress
    {
        public int slotIndex;
        public string questId = "";
        public int currentProgress;
        public bool isCompleted;
        public bool isPointGranted;
        public bool isChestClaimed;
        public string rewardStr = "";
    }

    [Serializable]
    public class QuestSaveData : SaveData
    {
        public override string FileName => "quest.sav";

        /// <summary>UTC date string (yyyy-MM-dd) of the active daily quest set.</summary>
        public string dailyDateUtc = "";

        /// <summary>Highest UTC date string (yyyy-MM-dd) observed, guarding against device clock rollback.</summary>
        public string lastObservedUtcDate = "";

        /// <summary>Active 3 daily quest slots for the current UTC day.</summary>
        public List<DailyQuestSlotProgress> dailySlots = new List<DailyQuestSlotProgress>();

        /// <summary>UTC month string (yyyy-MM) of the active monthly quest period.</summary>
        public string monthlyPeriodUtc = "";

        /// <summary>Quest points accumulated in the current UTC month.</summary>
        public int monthlyQuestPoints;

        /// <summary>True once the current month's milestone reward has been claimed.</summary>
        public bool isMonthlyRewardClaimed;

        /// <summary>List of UTC month periods ("yyyy-MM") whose monthly milestone reward has been claimed.</summary>
        public List<string> claimedMonthlyPeriods = new List<string>();

        /// <summary>Day offset applied by QA cheat tools to simulate day/month rollovers.</summary>
        public int cheatDayOffset;
    }
}
