using System;
using System.Collections.Generic;
using Spiro.Inventory;

namespace Spiro.Shared
{
    [Serializable]
    public class FishTankSaveData : SaveData
    {
        public override string FileName => "fish_tank.sav";

        public List<FishTankData> fishTanks = new();
        public int nextId;
        /// <summary>Baseline of last-synced-to-server signatures (id -> signature), used to compute delta pushes.</summary>
        public Dictionary<int, string> syncSignatures = new();

        /// <summary>Persisted sort selection for the FishTank inventory sub-tab (local UI pref, not server-synced).</summary>
        public MainSortingType mainSort = MainSortingType.All;
        public SubSortingType  subSort  = SubSortingType.Newest;
    }
}
