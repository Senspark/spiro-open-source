using System;
using Spiro.Inventory;

namespace Spiro.Shared
{
    [Serializable]
    public class InventorySaveData : SaveData
    {
        public override string FileName => "inventory.sav";

        public InventoryTab selectedTab = InventoryTab.Aquarium;
        public AquariumTab  aquariumTab  = AquariumTab.FishTank;
    }
}
