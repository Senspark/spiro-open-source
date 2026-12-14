using System;
using System.Text;
using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Runtime loader for private/deployment-specific configuration stored in
    /// <c>Assets/_Project/Resources/AppSecrets.json</c> (gitignored).
    ///
    /// Copy <c>AppSecrets.example.json</c> to <c>AppSecrets.json</c> and fill in your
    /// endpoints/keys to connect to a backend or third-party SDKs. When the file is
    /// absent or a field is left blank, safe open-source defaults are returned so the
    /// project compiles and runs in offline mode without crashing.
    /// </summary>
    public static class AppSecrets
    {
        // Public 32-byte development AES-256 key used only when saveAesKeyBase64 is not configured.
        // Intentionally distinct from any production build key.
        private static readonly byte[] PublicDevSaveAesKey =
            Encoding.UTF8.GetBytes("SPIRO_OPEN_SOURCE_DEV_AES_KEY_32");

        [Serializable]
        private class AppSecretsData
        {
            public string serverBaseUrl;
            public string serverTestBaseUrl;
            public string audioCdnBaseUrl;
            public string bugReportBaseUrl;
            public string registerSecret;
            public string saveAesKeyBase64;
            public string appLovinSdkKey;
            public string bannerAndroid;
            public string interstitialAndroid;
            public string rewardedAndroid;
            public string bannerIos;
            public string interstitialIos;
            public string rewardedIos;
            public string appsFlyerDevKey;
            public string appsFlyerIosAppId;
            public string googleWebClientId;
            public string cheatUnlockPassword;
            public string adminPanelUrl;
            public string termsOfUseUrl;
            public string privacyPolicyUrl;
            public string discordInviteUrl;
            public string telegramInviteUrl;
            public string iapDiamondPack1;
            public string iapDiamondPack2;
            public string iapDiamondPack3;
            public string iapDiamondPack4;
            public string iapMeditationPack;
        }

        private static bool _loaded;
        private static AppSecretsData _data = new AppSecretsData();
        private static byte[] _resolvedSaveKey = PublicDevSaveAesKey;

        public static string ServerBaseUrl => NormalizeUrl(GetData().serverBaseUrl);
        public static string ServerTestBaseUrl => NormalizeUrl(GetData().serverTestBaseUrl);
        public static string AudioCdnBaseUrl => NormalizeUrl(GetData().audioCdnBaseUrl);
        public static string BugReportBaseUrl => NormalizeUrl(GetData().bugReportBaseUrl);
        public static string RegisterSecret => TrimOrEmpty(GetData().registerSecret);
        public static string SaveAesKeyBase64 => TrimOrEmpty(GetData().saveAesKeyBase64);

        public static byte[] SaveAesKeyBytes
        {
            get
            {
                EnsureLoaded();
                return _resolvedSaveKey;
            }
        }

        public static string AppLovinSdkKey => TrimOrEmpty(GetData().appLovinSdkKey);
        public static string BannerAndroid => TrimOrEmpty(GetData().bannerAndroid);
        public static string InterstitialAndroid => TrimOrEmpty(GetData().interstitialAndroid);
        public static string RewardedAndroid => TrimOrEmpty(GetData().rewardedAndroid);
        public static string BannerIos => TrimOrEmpty(GetData().bannerIos);
        public static string InterstitialIos => TrimOrEmpty(GetData().interstitialIos);
        public static string RewardedIos => TrimOrEmpty(GetData().rewardedIos);
        public static string AppsFlyerDevKey => TrimOrEmpty(GetData().appsFlyerDevKey);
        public static string AppsFlyerIosAppId => TrimOrEmpty(GetData().appsFlyerIosAppId);
        public static string GoogleWebClientId => TrimOrEmpty(GetData().googleWebClientId);
        public static string CheatUnlockPassword => TrimOrEmpty(GetData().cheatUnlockPassword);
        public static string AdminPanelUrl => NormalizeUrl(GetData().adminPanelUrl);
        public static string TermsOfUseUrl => NormalizeUrl(GetData().termsOfUseUrl);
        public static string PrivacyPolicyUrl => NormalizeUrl(GetData().privacyPolicyUrl);
        public static string DiscordInviteUrl => NormalizeUrl(GetData().discordInviteUrl);
        public static string TelegramInviteUrl => NormalizeUrl(GetData().telegramInviteUrl);

        public static string IapDiamondPack1 => NonEmptyOr(GetData().iapDiamondPack1, "diamond_pack_1");
        public static string IapDiamondPack2 => NonEmptyOr(GetData().iapDiamondPack2, "diamond_pack_2");
        public static string IapDiamondPack3 => NonEmptyOr(GetData().iapDiamondPack3, "diamond_pack_3");
        public static string IapDiamondPack4 => NonEmptyOr(GetData().iapDiamondPack4, "diamond_pack_4");
        public static string IapMeditationPack => NonEmptyOr(GetData().iapMeditationPack, "meditation_pack");

        public static bool HasServerConfigured => !string.IsNullOrEmpty(ServerBaseUrl);
        public static bool HasAppLovinConfigured => !string.IsNullOrEmpty(AppLovinSdkKey);
        public static bool HasAppsFlyerConfigured => !string.IsNullOrEmpty(AppsFlyerDevKey);

        public static void Load()
        {
            _loaded = true;
            _data = new AppSecretsData();
            _resolvedSaveKey = PublicDevSaveAesKey;

            var json = ResourcesLoader.LoadText(ResourcesPath.Config.AppSecrets);
            if (json == null || string.IsNullOrWhiteSpace(json.text))
            {
                LogManager.Log($"[AppSecrets] Resources/{ResourcesPath.Config.AppSecrets}.json not found — running with empty/open-source defaults.");
                return;
            }

            try
            {
                var parsed = JsonUtility.FromJson<AppSecretsData>(json.text);
                if (parsed != null)
                    _data = parsed;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[AppSecrets] Failed to parse {ResourcesPath.Config.AppSecrets}.json: {ex.Message}. Falling back to defaults.");
                _data = new AppSecretsData();
                return;
            }

            var b64 = TrimOrEmpty(_data.saveAesKeyBase64);
            if (!string.IsNullOrEmpty(b64))
            {
                try
                {
                    var bytes = Convert.FromBase64String(b64);
                    if (bytes.Length == 32)
                    {
                        _resolvedSaveKey = bytes;
                    }
                    else
                    {
                        LogManager.LogWarning($"[AppSecrets] saveAesKeyBase64 decoded to {bytes.Length} bytes (expected 32); using public dev key.");
                    }
                }
                catch (Exception ex)
                {
                    LogManager.LogWarning($"[AppSecrets] Invalid saveAesKeyBase64 ({ex.Message}); using public dev key.");
                }
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void LoadOnRuntimeInit()
        {
            Load();
        }

        private static void EnsureLoaded()
        {
            if (!_loaded)
                Load();
        }

        private static AppSecretsData GetData()
        {
            EnsureLoaded();
            return _data;
        }

        private static string TrimOrEmpty(string value)
            => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

        private static readonly string[] PlaceholderUrlMarkers =
        {
            "your-server-url",
            "your-test-server-url",
            "your-audio-cdn-url",
            "your-bug-report-url",
            "your-admin-panel-url",
            "your-domain.com",
            "discord.gg/your-invite",
            "t.me/your-channel",
        };

        private static bool IsPlaceholderUrl(string value)
        {
            foreach (var marker in PlaceholderUrlMarkers)
            {
                if (value.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static string NormalizeUrl(string value)
        {
            var trimmed = TrimOrEmpty(value);
            if (string.IsNullOrEmpty(trimmed) || IsPlaceholderUrl(trimmed))
                return string.Empty;
            return trimmed.EndsWith("/", StringComparison.Ordinal) ? trimmed.TrimEnd('/') : trimmed;
        }

        private static string NonEmptyOr(string value, string fallback)
        {
            var trimmed = TrimOrEmpty(value);
            return string.IsNullOrEmpty(trimmed) ? fallback : trimmed;
        }
    }
}
