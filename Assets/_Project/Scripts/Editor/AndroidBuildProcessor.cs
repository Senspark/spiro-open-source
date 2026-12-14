#if UNITY_EDITOR && UNITY_ANDROID
using System.IO;
using System.Xml;
using Spiro.Shared;
using UnityEditor.Android;

public class AndroidBuildProcessor : IPostGenerateGradleAndroidProject
{
    private const string HealthNamespaceUri = "http://schemas.android.com/apk/res/android";
    private const string WriteCaloriesPermission = "android.permission.health.WRITE_ACTIVE_CALORIES_BURNED";

    public int callbackOrder => 0;

    public void OnPostGenerateGradleAndroidProject(string unityLibraryPath)
    {
        RemoveWriteCaloriesPermissionIfDisabled(unityLibraryPath);
    }

    // Assets/Plugins/Android/AndroidManifest.xml unconditionally declares
    // WRITE_ACTIVE_CALORIES_BURNED (only ever needed by the dev-only WriteTestCalories cheat —
    // see AppConfig.AllowTestCaloriesWritePermission). Health permissions are sensitive on
    // Google Play and a declared-but-unused write permission can trigger Play Console's
    // permissions-declaration/justification requirement, so for store-release builds this
    // strips the permission from the *generated* manifest (not the source asset) entirely,
    // the same way iOSBuildPostProcessor omits NSHealthUpdateUsageDescription.
    private static void RemoveWriteCaloriesPermissionIfDisabled(string unityLibraryPath)
    {
        if (AppConfig.AllowTestCaloriesWritePermission) return;

        var manifestPath = Path.Combine(unityLibraryPath, "src", "main", "AndroidManifest.xml");
        if (!File.Exists(manifestPath))
        {
            LogManager.LogWarning($"[AndroidBuildProcessor] AndroidManifest.xml not found at: {manifestPath}");
            return;
        }

        var doc = new XmlDocument();
        doc.Load(manifestPath);

        var nsManager = new XmlNamespaceManager(doc.NameTable);
        nsManager.AddNamespace("android", HealthNamespaceUri);

        var node = doc.SelectSingleNode(
            $"//uses-permission[@android:name='{WriteCaloriesPermission}']", nsManager);
        if (node?.ParentNode == null)
        {
            LogManager.Log("[AndroidBuildProcessor] WRITE_ACTIVE_CALORIES_BURNED not found in generated manifest, nothing to strip.");
            return;
        }

        node.ParentNode.RemoveChild(node);
        doc.Save(manifestPath);
        LogManager.Log("[AndroidBuildProcessor] Stripped WRITE_ACTIVE_CALORIES_BURNED from generated manifest (AppConfig.AllowTestCaloriesWritePermission=false).");
    }
}
#endif
