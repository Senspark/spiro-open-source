using System;

namespace Spiro.Shared
{
    [Serializable]
    public class MiscSaveData : SaveData
    {
        public override string FileName => "misc.sav";

        /// Count of completed meditation sessions (time-ended or user-ended), regardless of
        /// how the session ended. Used to gate the first interstitials after install — see
        /// AdsManager.ShowInterstitial.
        public int meditateDoneCount;
    }
}
