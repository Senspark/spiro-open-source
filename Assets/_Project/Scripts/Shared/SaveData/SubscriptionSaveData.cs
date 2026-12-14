using System;

namespace Spiro.Shared
{
    [Serializable]
    public class SubscriptionSaveData : SaveData
    {
        public override string FileName => "subscription.sav";

        public bool hasActiveSubs;
        public bool isPremium;

        /// <summary>Product ID of a purchase whose server verification (VerifySubscription) hasn't succeeded yet. Null/empty = nothing pending. Set by SubscriptionService.VerifyPurchaseAsync on any non-success outcome, cleared once a retry succeeds.</summary>
        public string pendingVerifyProductId;
    }
}
