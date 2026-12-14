using System;

namespace Spiro.Shared
{
    [Serializable]
    public class SettingsSaveData : SaveData
    {
        public override string FileName => "settings.sav";

        public bool music        = true;
        public bool sound        = true;
        public bool notification = true;
    }
}
