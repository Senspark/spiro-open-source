using System;

namespace Spiro.Shared
{
    [Serializable]
    public class ShopAdsSaveData : SaveData
    {
        public override string FileName => "shop_ads.sav";

        /// <summary>Number of rewarded-ad diamond uses consumed today. Was ShopAdsKey("diamond") — the "tab" is always "diamond" at runtime.</summary>
        public int    diamondAdsUsed;
        /// <summary>Date string (yyyy-MM-dd) of the last day the diamond ad count was reset.</summary>
        public string diamondAdsDate = "";
        public bool   meditationEnabled  = true;
        public bool   adsRewardedEnabled = true;
        public bool   adsTestMode;

        // True when a push_user_reward_ads failed and this ad-usage state is still unsynced.
        // Persisted (rather than kept only in ShopAdsManager._hasPendingPush) so the retry survives
        // the app being killed — on the next launch the flag is reloaded and retried after login.
        public bool hasPendingPush;
    }
}
