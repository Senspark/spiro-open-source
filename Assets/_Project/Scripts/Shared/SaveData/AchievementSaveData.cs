using System;
using System.Collections.Generic;

namespace Spiro.Shared
{
    [Serializable]
    public class AchievementSaveData : SaveData
    {
        public override string FileName => "achievement.sav";

        public List<PersonalBestData> personalBests = new();
        public List<RewardData>       rewards       = new();

        // Delta-sync baselines: type → signature as of the last successful server push. Used by
        // AchievementManager.PushToServer to send only changed entries. See delta_sync_client.md.
        public Dictionary<AchievementType, string> personalBestSignatures = new();
        public Dictionary<AchievementType, string> rewardSignatures       = new();
    }
}
