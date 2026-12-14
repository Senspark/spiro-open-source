using System;

namespace Spiro.Shared
{
    [Serializable]
    public class ActivitySaveData : SaveData
    {
        public override string FileName => "activity.sav";

        public ActivityType selectedActivity = ActivityType.Meditation;
    }
}
