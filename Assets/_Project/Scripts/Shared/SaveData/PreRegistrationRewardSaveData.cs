using System;

namespace Spiro.Shared
{
    [Serializable]
    public class PreRegistrationRewardSaveData : SaveData
    {
        public override string FileName => "pre_registration_reward.sav";

        public bool claimed;
    }
}
