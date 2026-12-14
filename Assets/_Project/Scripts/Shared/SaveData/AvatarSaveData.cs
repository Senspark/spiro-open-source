using System;
using Spiro.Home;

namespace Spiro.Shared
{
    [Serializable]
    public class AvatarSaveData : SaveData
    {
        public override string FileName => "avatar.sav";

        public int body;
        public int glasses;
        public int beard;
        public int emotion;
        public int hair;
        public int hat;
        public int background;
        public string clothesColor    = UserAvatarData.AvatarConstants.DEFAULT_CLOTHES_COLOR;
        public string skinColor       = UserAvatarData.AvatarConstants.DEFAULT_SKIN_COLOR;
        public string beardColor      = UserAvatarData.AvatarConstants.DEFAULT_BEARD_COLOR;
        public string hairColor       = UserAvatarData.AvatarConstants.DEFAULT_HAIR_COLOR;
        public string hatColor        = UserAvatarData.AvatarConstants.DEFAULT_HAT_COLOR;
        public string glassesColor    = UserAvatarData.AvatarConstants.DEFAULT_GLASSES_COLOR;
        public string backgroundColor = UserAvatarData.AvatarConstants.DEFAULT_BACKGROUND_COLOR;
        public string eyeColor        = UserAvatarData.AvatarConstants.DEFAULT_EYE_COLOR;

        // True when a push_avatar failed and this avatar is still unsynced. Persisted (rather than
        // kept only in AvatarManager._hasPendingPush) so the retry survives the app being killed —
        // on the next launch the flag is reloaded and the push is retried after login.
        public bool hasPendingPush;
    }
}
