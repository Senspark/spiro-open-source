using System;

namespace Spiro.Shared
{
    [Serializable]
    public class FitnessSaveData : SaveData
    {
        public override string FileName => "fitness.sav";

        public int hcInstallPromptShownCount;
    }
}
