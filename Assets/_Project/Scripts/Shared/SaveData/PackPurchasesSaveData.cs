using System;
using System.Collections.Generic;
using Spiro.Shop;

namespace Spiro.Shared
{
    [Serializable]
    public class PackPurchasesSaveData : SaveData
    {
        public override string FileName => "pack_purchases.sav";

        public List<PackPurchaseItem> items = new();
    }
}
