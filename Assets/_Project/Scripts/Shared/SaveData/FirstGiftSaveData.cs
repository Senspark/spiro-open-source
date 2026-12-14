using System;

namespace Spiro.Shared
{
    [Serializable]
    public class FirstGiftSaveData : SaveData
    {
        public override string FileName => "first_gift.sav";

        public bool firstGiftGiven;
    }
}
