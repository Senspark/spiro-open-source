using System;
using System.Collections.Generic;

namespace Spiro.Shared
{
    /// <summary>
    /// Backs the "Tester Mode" cheat (Cheat/TesterHelper.cs). Deliberately survives
    /// SaveManager.DeleteAll() (see PersistThroughLogout) so a running soak test keeps pushing data
    /// to the server across a logout/re-login or "Clear All Local Data" — it only stops when the
    /// user flips the Tester Mode toggle off in the cheat panel.
    /// </summary>
    [Serializable]
    public class TesterSaveData : SaveData
    {
        public override string FileName => "tester.sav";
        public override bool PersistThroughLogout => true;

        public bool isTesting;

        /// <summary>Per-category content hash of the last successfully-pushed "saved data" snapshot, keyed by SaveManager category name (e.g. "FishSaveData").</summary>
        public Dictionary<string, string> categorySignatures = new();
    }
}
