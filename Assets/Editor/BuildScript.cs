using UnityEditor;
using UnityEditor.Build.Reporting;
using System;
using UnityEngine;

public class BuildScript
{
    const string SCENE = "Assets/_Project/Scenes/MainScene.unity";

    static void ApplyKeystoreSettings()
    {
        string keystorePath = Environment.GetEnvironmentVariable("ANDROID_KEYSTORE_PATH");
        string keystorePass = Environment.GetEnvironmentVariable("ANDROID_KEYSTORE_PASS");
        string keyAlias     = Environment.GetEnvironmentVariable("ANDROID_KEY_ALIAS");
        string keyPass      = Environment.GetEnvironmentVariable("ANDROID_KEY_PASS");

        if (string.IsNullOrWhiteSpace(keystorePath))
        {
            PlayerSettings.Android.useCustomKeystore = false;
            Debug.LogWarning("[BuildScript] ANDROID_KEYSTORE_PATH is not set; building with Unity debug keystore.");
            return;
        }

        PlayerSettings.Android.useCustomKeystore = true;
        PlayerSettings.Android.keystoreName = keystorePath.Trim();
        PlayerSettings.Android.keystorePass = keystorePass ?? string.Empty;
        PlayerSettings.Android.keyaliasName = keyAlias ?? string.Empty;
        PlayerSettings.Android.keyaliasPass = keyPass ?? string.Empty;
    }

    public static void BuildAPK()
    {
        ApplyKeystoreSettings();
        EditorUserBuildSettings.buildAppBundle = false;

        System.IO.Directory.CreateDirectory("Builds/Android");
        // Delete any stale output from a previous run so a failed build can never be
        // mistaken for a fresh one by whatever just checks "does the output file exist".
        if (System.IO.File.Exists("Builds/Android/spiro.apk"))
            System.IO.File.Delete("Builds/Android/spiro.apk");

        var options = new BuildPlayerOptions
        {
            scenes = new[] { SCENE },
            locationPathName = "Builds/Android/spiro.apk",
            target = BuildTarget.Android,
            options = BuildOptions.None
        };

        var report = BuildPipeline.BuildPlayer(options);
        int exitCode = report.summary.result == BuildResult.Succeeded ? 0 : 1;
        if (exitCode != 0)
            UnityEngine.Debug.LogError("[BuildScript] APK build FAILED");
        else
            UnityEngine.Debug.Log("[BuildScript] APK build SUCCESS → Builds/Android/spiro.apk");

        EditorApplication.Exit(exitCode);
    }

    public static void BuildAAB()
    {
        ApplyKeystoreSettings();
        EditorUserBuildSettings.buildAppBundle = true;

        System.IO.Directory.CreateDirectory("Builds/Android");
        // Delete any stale output from a previous run so a failed build can never be
        // mistaken for a fresh one by whatever just checks "does the output file exist".
        if (System.IO.File.Exists("Builds/Android/spiro.aab"))
            System.IO.File.Delete("Builds/Android/spiro.aab");

        var options = new BuildPlayerOptions
        {
            scenes = new[] { SCENE },
            locationPathName = "Builds/Android/spiro.aab",
            target = BuildTarget.Android,
            options = BuildOptions.None
        };

        var report = BuildPipeline.BuildPlayer(options);
        int exitCode = report.summary.result == BuildResult.Succeeded ? 0 : 1;
        if (exitCode != 0)
            UnityEngine.Debug.LogError("[BuildScript] AAB build FAILED");
        else
            UnityEngine.Debug.Log("[BuildScript] AAB build SUCCESS → Builds/Android/spiro.aab");

        EditorApplication.Exit(exitCode);
    }

    public static void BuildIOS()
    {
        System.IO.Directory.CreateDirectory("Builds/iOS");

        var options = new BuildPlayerOptions
        {
            scenes = new[] { SCENE },
            locationPathName = "Builds/iOS/spiro",
            target = BuildTarget.iOS,
            options = BuildOptions.None
        };

        var report = BuildPipeline.BuildPlayer(options);
        int exitCode = report.summary.result == BuildResult.Succeeded ? 0 : 1;
        if (exitCode != 0)
            UnityEngine.Debug.LogError("[BuildScript] iOS Xcode project export FAILED");
        else
            UnityEngine.Debug.Log("[BuildScript] iOS Xcode project export SUCCESS → Builds/iOS/spiro");

        EditorApplication.Exit(exitCode);
    }
}
