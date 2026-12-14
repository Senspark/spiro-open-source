using System;

namespace Spiro.Shared
{
    [Serializable]
    public class EffectsSaveData : SaveData
    {
        public override string FileName => "effects.sav";

        public Preset preset = Preset.Warm;
    }
}
