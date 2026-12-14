using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Central place for build-time switches that differ between test and store-release builds.
    /// All values live in Assets/Resources/AppConfig.json — edit that file to change them.
    /// This class is just typed get/set access to that file; it holds no values of its own.
    /// </summary>
    public static class AppConfig
    {
        // Controls whether the app ever asks for HealthKit/Health Connect "write calories"
        // permission — only needed by the dev-only WriteTestCalories cheat, never by real
        // Sport-mode tracking (which only reads calories). When false:
        //   - The WriteTestCalories cheat is a no-op (CheatManagerApp / FitnessManager).
        //   - iOS never requests share/write HealthKit authorization, and Info.plist's
        //     NSHealthUpdateUsageDescription is omitted (iOSBuildPostProcessor).
        //   - Android's built manifest omits the WRITE_ACTIVE_CALORIES_BURNED permission
        //     declaration entirely (AndroidBuildProcessor).
        public static bool AllowTestCaloriesWritePermission { get; private set; }

        public static bool SkipTutorial { get; private set; }

        public static bool EnableLeaderboardTest { get; private set; }

        public static bool UseServerTest { get; private set; }

        // When true, the 15-tap version-text reveal in Settings (VersionTapReveal) gates the
        // cheat panel behind a password prompt (CheatPasswordPanel) instead of opening it
        // directly. When false (dev/QA builds), 15 taps opens the cheat panel as before.
        public static bool IsProd { get; private set; }

        // Master switch for AutoBugReporter (LoadingSceneManager's server/Crashlytics error
        // reporting). When false, ReportError() is a no-op.
        public static bool EnableAutoBugReporter { get; private set; }

        // Master feature flag for Quest System (Daily + Monthly Quests). Defaults to true.
        public static bool EnableQuestSystem { get; private set; } = true;

        // Language LocalizationService starts with when there's no saved preference yet
        // (see LocalizationSaveData.language) — edit AppConfig.json's
        // "Default_language" to switch the app's startup language for testing, no code change.
        // Defaults to "en" so callers (e.g. LocalizationService.RunSelfTest, invoked from an Editor
        // menu without Play mode) get a safe value even if Load() hasn't run yet.
        public static string DefaultLanguage { get; private set; } = "en";

        // FTUE (onboarding) version tag stamped on every tutorial_legacy_step
        // analytics event (see TutorialStepAnalytics). Bump AppConfig.json's "FtueVersion" to
        // "ftue_v4" etc. when the onboarding flow changes, so funnels can be split by version with
        // no code change. Defaults to "ftue_v3" if the JSON omits it.
        public static string FtueVersion { get; private set; } = "ftue_v3";

        [System.Serializable]
        private class AppConfigData
        {
            public bool AllowTestCaloriesWritePermission;
            public bool SkipTutorial;
            public bool EnableLeaderboardTest;
            public bool UseServerTest;
            public bool isProd;
            public bool EnableAutoBugReporter;
            public bool EnableQuestSystem = true;
            public string Default_language;
            public string FtueVersion;
        }

        // Loads the properties above from Assets/Resources/AppConfig.json. Runs automatically
        // before any scene loads (editor Play and real builds alike — see
        // RuntimeInitializeOnLoadMethod below); AppConfigBuildPreprocessor also calls this
        // directly during the Editor build pipeline, since RuntimeInitializeOnLoadMethod does
        // NOT fire during a build, only when entering Play mode or launching a built app.
        public static void Load()
        {
            var json = ResourcesLoader.LoadText(ResourcesPath.Config.AppConfig);
            if (json == null)
            {
                LogManager.LogWarning($"[AppConfig] Resources/{ResourcesPath.Config.AppConfig}.json not found; all values default to false.");
                return;
            }

            var data = JsonUtility.FromJson<AppConfigData>(json.text);

            AllowTestCaloriesWritePermission = data.AllowTestCaloriesWritePermission;
            SkipTutorial = data.SkipTutorial;
            EnableLeaderboardTest = data.EnableLeaderboardTest;
            UseServerTest = data.UseServerTest;
            IsProd = data.isProd;
            EnableAutoBugReporter = data.EnableAutoBugReporter;
            EnableQuestSystem = data.EnableQuestSystem;
            DefaultLanguage = string.IsNullOrEmpty(data.Default_language) ? "en" : data.Default_language;
            FtueVersion = string.IsNullOrEmpty(data.FtueVersion) ? "ftue_v3" : data.FtueVersion;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void LoadOnRuntimeInit()
        {
            Load();
            StartupTimer.Log("AppConfig loaded");
        }
    }
}
