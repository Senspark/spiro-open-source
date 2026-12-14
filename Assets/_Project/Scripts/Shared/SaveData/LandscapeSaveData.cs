using System;
using System.Collections.Generic;
using Spiro.Inventory;

namespace Spiro.Shared
{
    [Serializable]
    public class LandscapeSaveData : SaveData
    {
        public override string FileName => "landscape.sav";

        public List<LandscapeData> landscapes = new();
        public int nextId;
        /// <summary>Baseline of last-synced-to-server signatures (id -> signature), used to compute delta pushes.</summary>
        public Dictionary<int, string> syncSignatures = new();

        /// <summary>Persisted sort selection for the Landscape inventory sub-tab (local UI pref, not server-synced).</summary>
        public MainSortingType mainSort = MainSortingType.All;
        public SubSortingType  subSort  = SubSortingType.Newest;
    }
}
