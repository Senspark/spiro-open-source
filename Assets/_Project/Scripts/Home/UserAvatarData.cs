using UnityEngine;

namespace Spiro.Home
{
    /// <summary>
    /// Mirrors UserAvatar type and AvatarManager constants from React.
    /// Stored via AvatarManager → SaveManager.
    /// </summary>
    [System.Serializable]
    public struct UserAvatarData
    {
        public int body;
        public int glasses;
        public int beard;
        public int emotion;
        public int hair;
        public int hat;
        public int background;

        public string clothesColor;
        public string skinColor;
        public string beardColor;
        public string hairColor;
        public string hatColor;
        public string glassesColor;
        public string backgroundColor;
        public string eyeColor;

        /// <summary>
        /// Parses a server avatar string into UserAvatarData.
        /// Format: "body-glasses-beard-emotion-hair-hat-clothesColor-skinColor-beardColor-hairColor-hatColor-glassesColor-backgroundColor-eyeColor-background"
        /// Mirrors serverToStorage() from src/Types/AvatarData.ts.
        /// </summary>
        public static UserAvatarData ParseFromServer(string serverAvatar)
        {
            if (string.IsNullOrEmpty(serverAvatar)) return Default();

            var parts = serverAvatar.Split('-');

            int SafeInt(int i)
            {
                if (i >= parts.Length) return 0;
                return Mathf.Max(int.TryParse(parts[i], out int v) ? v : 0, 0);
            }

            // Colors may come back with or without the leading '#' ("FF0000" vs "#FF0000");
            // ColorUtility.TryParseHtmlString needs the '#', otherwise the part renders white.
            string SafeStr(int i, string fallback)
            {
                if (i >= parts.Length || string.IsNullOrEmpty(parts[i])) return fallback;
                return parts[i].StartsWith("#") ? parts[i] : "#" + parts[i];
            }

            return new UserAvatarData
            {
                body         = SafeInt(0),
                glasses      = SafeInt(1),
                beard        = SafeInt(2),
                emotion      = SafeInt(3),
                hair         = SafeInt(4),
                hat          = SafeInt(5),
                clothesColor = SafeStr(6,  AvatarConstants.DEFAULT_CLOTHES_COLOR),
                skinColor    = SafeStr(7,  AvatarConstants.DEFAULT_SKIN_COLOR),
                beardColor   = SafeStr(8,  AvatarConstants.DEFAULT_BEARD_COLOR),
                hairColor    = SafeStr(9,  AvatarConstants.DEFAULT_HAIR_COLOR),
                hatColor     = SafeStr(10, AvatarConstants.DEFAULT_HAT_COLOR),
                glassesColor = SafeStr(11, AvatarConstants.DEFAULT_GLASSES_COLOR),
                backgroundColor = SafeStr(12, AvatarConstants.DEFAULT_BACKGROUND_COLOR),
                eyeColor     = SafeStr(13, AvatarConstants.DEFAULT_EYE_COLOR),
                background   = SafeInt(14),
            };
        }

        /// <summary>
        /// Serializes this avatar into the server string format (inverse of <see cref="ParseFromServer"/>).
        /// Format: "body-glasses-beard-emotion-hair-hat-clothesColor-skinColor-beardColor-hairColor-hatColor-glassesColor-backgroundColor-eyeColor-background"
        /// Mirrors storageToServer() from src/Types/AvatarData.ts.
        /// </summary>
        public string ToServerString() => string.Join("-", new[]
        {
            body.ToString(),
            glasses.ToString(),
            beard.ToString(),
            emotion.ToString(),
            hair.ToString(),
            hat.ToString(),
            clothesColor,
            skinColor,
            beardColor,
            hairColor,
            hatColor,
            glassesColor,
            backgroundColor,
            eyeColor,
            background.ToString(),
        });

        public static UserAvatarData Default() => new UserAvatarData
        {
            body         = 0,
            glasses      = 0,
            beard        = 0,
            emotion      = 0,
            hair         = 0,
            hat          = 0,
            background   = 0,
            clothesColor = AvatarConstants.DEFAULT_CLOTHES_COLOR,
            skinColor    = AvatarConstants.DEFAULT_SKIN_COLOR,
            beardColor   = AvatarConstants.DEFAULT_BEARD_COLOR,
            hairColor    = AvatarConstants.DEFAULT_HAIR_COLOR,
            hatColor     = AvatarConstants.DEFAULT_HAT_COLOR,
            glassesColor = AvatarConstants.DEFAULT_GLASSES_COLOR,
            backgroundColor = AvatarConstants.DEFAULT_BACKGROUND_COLOR,
            eyeColor     = AvatarConstants.DEFAULT_EYE_COLOR,
        };

        public static class AvatarConstants
        {
            public const string DEFAULT_CLOTHES_COLOR = "#8B6BC4";
            public const string DEFAULT_SKIN_COLOR = "#F6E5D7";
            public const string DEFAULT_BEARD_COLOR = "#1C1C1C";
            public const string DEFAULT_HAIR_COLOR = "#1C1C1C";
            public const string DEFAULT_HAT_COLOR = "#8B6BC4";
            public const string DEFAULT_GLASSES_COLOR = "#8B6BC7";
            public const string DEFAULT_BACKGROUND_COLOR = "#F2F2F2";
            public const string DEFAULT_EYE_COLOR = "#4A4A4A";
        }
    }
}
