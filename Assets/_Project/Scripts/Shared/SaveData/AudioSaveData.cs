using System;
using System.Collections.Generic;

namespace Spiro.Shared
{
    [Serializable]
    public class AudioSaveData : SaveData
    {
        public override string FileName => "audio.sav";

        /// <summary>Cached from the server.</summary>
        public List<AudioConfig> configs = new();
    }
}
