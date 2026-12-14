using System;
using System.Collections.Generic;

namespace Spiro.Shared
{
    [Serializable]
    public class FusionSaveData : SaveData
    {
        public override string FileName => "fusion.sav";

        public List<int> mainSelectedIds = new();
        public List<int> subSelectedIds  = new();
        public float subRate;
    }
}
