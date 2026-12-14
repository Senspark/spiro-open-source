using System;

namespace Spiro.Shared
{
    [Serializable]
    public class UserCredentialsSaveData : SaveData
    {
        public override string FileName => "user_credentials.sav";

        public string guestName;
        public string clientSecret;
        public string userName;
        public bool   googleLinked;
        public string googleJwt;
        public string googleId;
        public string googleEmail;
        public bool   appleLinked;
        public string appleIdentityToken;
        public string appleId;
        public string appleEmail;
        public string appleFullName;
    }
}
