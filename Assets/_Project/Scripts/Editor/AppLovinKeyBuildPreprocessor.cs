#if UNITY_EDITOR
using System;
using Spiro.Shared;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Spiro.Editor
{
    /// <summary>
    /// Injects the AppLovin MAX SDK key into <see cref="AppLovinSettings"/> for player builds
    /// from the <c>APPLOVIN_SDK_KEY</c> environment variable (or local <c>AppSecrets.json</c>)
    /// and clears it back out after the build so <c>AppLovinSettings.asset</c> stays secret-free in git.
    /// </summary>
    public class AppLovinKeyBuildPreprocessor : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        public int callbackOrder => -100;

        private static bool _injectedDuringBuild;
        private static bool _previousQualityServiceEnabled;

        public void OnPreprocessBuild(BuildReport report)
        {
            _injectedDuringBuild = false;

            var settings = AppLovinSettings.Instance;
            if (settings == null) return;

            var envKey = Environment.GetEnvironmentVariable("APPLOVIN_SDK_KEY");
            var resolvedKey = !string.IsNullOrWhiteSpace(envKey)
                ? envKey.Trim()
                : AppSecrets.AppLovinSdkKey;

            _previousQualityServiceEnabled = settings.QualityServiceEnabled;

            if (string.IsNullOrEmpty(resolvedKey))
            {
                if (!settings.QualityServiceEnabled) return;

                settings.QualityServiceEnabled = false;
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssets();
                _injectedDuringBuild = true;
                Debug.Log("[AppLovinKeyBuildPreprocessor] Disabled AppLovin Quality Service for build without SDK key.");
                return;
            }

            settings.SdkKey = resolvedKey;
            settings.QualityServiceEnabled = true;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            _injectedDuringBuild = true;
            Debug.Log("[AppLovinKeyBuildPreprocessor] Injected AppLovin SDK key for build.");
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            if (!_injectedDuringBuild) return;
            _injectedDuringBuild = false;

            var settings = AppLovinSettings.Instance;
            if (settings == null) return;

            settings.SdkKey = string.Empty;
            settings.QualityServiceEnabled = _previousQualityServiceEnabled;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            Debug.Log("[AppLovinKeyBuildPreprocessor] Cleared temporary AppLovin SDK key after build.");
        }
    }
}
#endif
