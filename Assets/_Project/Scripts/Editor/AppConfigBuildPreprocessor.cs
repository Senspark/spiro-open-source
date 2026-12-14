#if UNITY_EDITOR
using Spiro.Shared;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

// AppConfig.Load() also runs via [RuntimeInitializeOnLoadMethod], but that only fires when
// entering Play mode or launching a built app — never during the build itself. Build-time-only
// readers of AppConfig (e.g. AndroidBuildProcessor stripping a manifest permission,
// callbackOrder 0) need Resources/AppConfig.json applied before that, so this runs first.
public class AppConfigBuildPreprocessor : IPreprocessBuildWithReport
{
    public int callbackOrder => -1000;

    public void OnPreprocessBuild(BuildReport report)
    {
        AppConfig.Load();
    }
}
#endif
