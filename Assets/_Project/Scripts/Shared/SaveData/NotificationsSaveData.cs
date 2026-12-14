using System;
using System.Collections.Generic;

namespace Spiro.Shared
{
    [Serializable]
    public class NotificationsSaveData : SaveData
    {
        public override string FileName => "notifications.sav";

        public Dictionary<string, int>    group1Ids  = new();
        public Dictionary<string, string> group1Test = new();
        public string                     group2Id;
        public string                     group2Test;
        public Dictionary<string, int>    group3Ids  = new();
        public Dictionary<string, string> group3Test = new();
        /// <summary>Cheat-only, not cleared by DisableNotifications.</summary>
        public string cheatNow;
        public string cheatAfter;
        public bool   permissionAsked;
        public Dictionary<string, string> lastTriggeredTimes = new();
        public Dictionary<string, int> activeEventIds = new();
        public int lastKnownRank = -1;
    }
}
