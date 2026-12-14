using System;

namespace Spiro.Shared
{
    [Serializable]
    public class DeviceSaveData : SaveData
    {
        public override string FileName => "device.sav";

        public string deviceInfo;
    }
}
