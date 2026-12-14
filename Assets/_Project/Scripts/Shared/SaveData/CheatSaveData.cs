using System;

namespace Spiro.Shared
{
    [Serializable]
    public class CheatSaveData : SaveData
    {
        public override string FileName => "cheat.sav";

        public bool cheatTimeMeditation;
        public bool cheatBackground;
        public bool cheatPedestal;
        public bool cheatDecor;
        public bool cheatScaleFish;
        public bool cheatShuffle;
        public bool cheatAchievement;
        public bool cheatShowFtueProgress;
        public int cheatNotificationOffsetSeconds;
        public bool fabVisible;
        /// <summary>Null = FAB never dragged/customized — keep its prefab-authored position.</summary>
        public float? fabPosX;
        public float? fabPosY;
        public bool showPerformanceStats;
        /// <summary>Null = no override — FunnelTrackingService uses its default 60s tick.</summary>
        public float? funnelTrackingIntervalSeconds;
    }
}
