using System;

namespace Spiro.Shared
{
    [Serializable]
    public class AuthSaveData : SaveData
    {
        public override string FileName => "auth.sav";

        public bool isLinked;
    }
}
