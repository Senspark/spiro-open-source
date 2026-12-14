using System;
using System.Collections.Generic;
using Spiro.Inventory;

namespace Spiro.Shared
{
    [Serializable]
    public class FishSaveData : SaveData
    {
        public override string FileName => "fish.sav";

        public List<FishData> fishes = new();
        public int nextId;
        /// <summary>Baseline of last-synced-to-server signatures (id -> signature), used to compute delta pushes.</summary>
        public Dictionary<int, string> syncSignatures = new();

        /// <summary>Persisted sort selection for the Fish inventory sub-tab (local UI pref, not server-synced).</summary>
        public MainSortingType mainSort = MainSortingType.All;
        public SubSortingType  subSort  = SubSortingType.Newest;
    }
}
