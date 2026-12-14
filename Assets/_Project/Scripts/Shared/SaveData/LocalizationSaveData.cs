using System;

namespace Spiro.Shared
{
    [Serializable]
    public class LocalizationSaveData : SaveData
    {
        public override string FileName => "localization.sav";

        // The user's chosen UI language is a device/app preference, not session data — it must
        // survive logout, kick, and account deletion (see SaveData.PersistThroughLogout).
        public override bool PersistThroughLogout => true;

        public string language = "";
    }
}
