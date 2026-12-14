#if UNITY_EDITOR && UNITY_IOS
using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Spiro.Shared;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using Debug = UnityEngine.Debug;

public class iOSBuildPostProcessor
{
    // Run after AppLovin (order 100) so we don't conflict
    private const int CallbackOrder = 200;

    private const string GoogleServiceInfoPlistPath = "Assets/GoogleService-Info.plist";

    private const string GoogleSignInPackageUrl = "https://github.com/google/GoogleSignIn-iOS";

    // Pinned to the version CocoaPods was already resolving to (">= 4.0.2"),
    // so this swap doesn't silently change the SDK version in use.
    private const string GoogleSignInPackageVersion = "9.2.0";

    private static readonly Regex GoogleSignInPodLineRegex =
        new Regex(@"^[ \t]*pod\s+['""]GoogleSignIn['""].*$\r?\n?", RegexOptions.Multiline);

    [PostProcessBuild(CallbackOrder)]
    public static void OnPostProcessBuild(BuildTarget target, string buildPath)
    {
        if (target != BuildTarget.iOS) return;

        AddGoogleSignInUrlScheme(buildPath);
        AddAudioBackgroundMode(buildPath);
        AddMotionUsageDescription(buildPath);
        AddHealthKitCapability(buildPath);
        AddSignInWithAppleCapability(buildPath);
        LinkAuthenticationServicesFramework(buildPath); // needed to compile AppleSignInPlugin.mm
        DisableAppIntentsMetadataExtraction(buildPath);
        AddGoogleSignInSpmPackage(buildPath);
        RemoveGoogleSignInPod(buildPath);
        PatchPodfilePostInstallHook(buildPath);

        // Google's EDM4U (Google.IOSResolver) generates the Podfile and runs
        // `pod install` earlier in this same build pipeline, before this
        // [PostProcessBuild(200)] callback runs. So by the time the hooks
        // above are appended to the Podfile, Pods.xcodeproj has already been
        // generated WITHOUT them - nothing re-runs pod install afterwards.
        // Re-running it here, last, guarantees Pods.xcodeproj actually
        // reflects every Podfile patch made above.
        RunPodInstall(buildPath);
    }

    private static void RunPodInstall(string buildPath)
    {
        var podfilePath = Path.Combine(buildPath, "Podfile");
        if (!File.Exists(podfilePath)) return;

        var psi = new ProcessStartInfo
        {
            FileName = "/bin/zsh",
            Arguments = "-lc \"pod install\"",
            WorkingDirectory = buildPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        using (var process = Process.Start(psi))
        {
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                Debug.LogError($"[iOSBuildPostProcessor] pod install failed (exit {process.ExitCode}):\n{stdout}\n{stderr}");
            }
            else
            {
                Debug.Log("[iOSBuildPostProcessor] Re-ran pod install after patching Podfile.");
            }
        }
    }

    private static string ResolveGoogleReversedClientId()
    {
        var envValue = Environment.GetEnvironmentVariable("IOS_GOOGLE_REVERSED_CLIENT_ID");
        if (!string.IsNullOrWhiteSpace(envValue))
            return envValue.Trim();

        if (File.Exists(GoogleServiceInfoPlistPath))
        {
            var googlePlist = new PlistDocument();
            googlePlist.ReadFromFile(GoogleServiceInfoPlistPath);
            if (googlePlist.root.values.TryGetValue("REVERSED_CLIENT_ID", out var elem))
            {
                var value = elem?.AsString()?.Trim();
                if (!string.IsNullOrEmpty(value))
                    return value;
            }
        }

        return null;
    }

    // GoogleSignIn requires the REVERSED_CLIENT_ID registered as a URL scheme so
    // the OAuth flow can redirect back into the app after browser sign-in.
    private static void AddGoogleSignInUrlScheme(string buildPath)
    {
        var reversedClientId = ResolveGoogleReversedClientId();
        if (string.IsNullOrEmpty(reversedClientId))
        {
            Debug.LogWarning("[iOSBuildPostProcessor] REVERSED_CLIENT_ID not found in IOS_GOOGLE_REVERSED_CLIENT_ID or Assets/GoogleService-Info.plist — skipping Google Sign-In URL scheme.");
            return;
        }

        var plistPath = Path.Combine(buildPath, "Info.plist");
        var plist = new PlistDocument();
        plist.ReadFromFile(plistPath);

        var root = plist.root;

        PlistElement urlTypesElement;
        root.values.TryGetValue("CFBundleURLTypes", out urlTypesElement);
        var urlTypes = urlTypesElement != null
            ? urlTypesElement.AsArray()
            : root.CreateArray("CFBundleURLTypes");

        // Check if already registered to avoid duplicates on Append builds
        foreach (var item in urlTypes.values)
        {
            var dict = item.AsDict();
            PlistElement schemesElement;
            if (!dict.values.TryGetValue("CFBundleURLSchemes", out schemesElement)) continue;
            foreach (var scheme in schemesElement.AsArray().values)
            {
                if (scheme.AsString() == reversedClientId) return;
            }
        }

        var entry = urlTypes.AddDict();
        entry.SetString("CFBundleTypeRole", "Editor");
        entry.SetString("CFBundleURLName", "com.google");
        var schemes = entry.CreateArray("CFBundleURLSchemes");
        schemes.AddString(reversedClientId);

        plist.WriteToFile(plistPath);
    }

    // AVAudioSessionCategoryPlayback keeps audio alive in background, but iOS
    // requires UIBackgroundModes/audio declared in Info.plist or the OS suspends
    // the app anyway. Also needed for lock-screen Now Playing controls.
    private static void AddAudioBackgroundMode(string buildPath)
    {
        var plistPath = Path.Combine(buildPath, "Info.plist");
        var plist = new PlistDocument();
        plist.ReadFromFile(plistPath);

        var root = plist.root;

        PlistElement modesElement;
        root.values.TryGetValue("UIBackgroundModes", out modesElement);
        var modes = modesElement != null
            ? modesElement.AsArray()
            : root.CreateArray("UIBackgroundModes");

        foreach (var mode in modes.values)
        {
            if (mode.AsString() == "audio") return;
        }

        modes.AddString("audio");

        plist.WriteToFile(plistPath);

        // Also enable the Background Modes capability in the Xcode project so
        // Xcode doesn't show a warning about the entitlement being missing.
        var pbxPath = buildPath + "/Unity-iPhone.xcodeproj/project.pbxproj";
        var proj = new PBXProject();
        proj.ReadFromFile(pbxPath);

        var targetGuid = proj.GetUnityMainTargetGuid();
        proj.AddCapability(targetGuid, PBXCapabilityType.BackgroundModes);

        proj.WriteToFile(pbxPath);
    }

    // CMPedometer/CMMotionActivityManager (StepPlugin.mm) require NSMotionUsageDescription
    // or the app crashes the first time step permission is requested. CoreMotion itself
    // is already weak-linked by Unity's default iOS template, so no framework work is needed.
    private static void AddMotionUsageDescription(string buildPath)
    {
        var plistPath = Path.Combine(buildPath, "Info.plist");
        var plist = new PlistDocument();
        plist.ReadFromFile(plistPath);

        var root = plist.root;
        if (root.values.ContainsKey("NSMotionUsageDescription")) return; // Already patched (Append build)

        root.SetString("NSMotionUsageDescription", "Used to count your steps during a walking session.");

        plist.WriteToFile(plistPath);
    }

    // HKHealthStore (FitnessPlugin.mm) requires an Info.plist usage-description key for every
    // type of access it might request, or the app crashes the first time that permission is
    // requested — NSHealthShareUsageDescription for read access (active calories query) and
    // NSHealthUpdateUsageDescription for write access. App Store validation requires both keys
    // whenever the com.apple.developer.healthkit entitlement is present, regardless of whether
    // write permission is actually requested at runtime. Unlike CoreMotion, HealthKit.framework
    // is NOT weak-linked by Unity's default iOS template, so it must be added explicitly here.
    //
    // AddCapability registers the entitlements *file reference* and CODE_SIGN_ENTITLEMENTS
    // build setting, but — confirmed by a real build failing with "could not be opened" —
    // it does NOT write the .entitlements file's content to disk. We have to do that
    // ourselves before calling AddCapability, or Xcode's signing step finds a dangling path.
    private static void AddHealthKitCapability(string buildPath)
    {
        var plistPath = Path.Combine(buildPath, "Info.plist");
        var plist = new PlistDocument();
        plist.ReadFromFile(plistPath);

        var root = plist.root;
        if (!root.values.ContainsKey("NSHealthShareUsageDescription"))
        {
            root.SetString("NSHealthShareUsageDescription",
                "Used to read active calories burned during your Sport-mode sessions.");
        }
        if (!root.values.ContainsKey("NSHealthUpdateUsageDescription"))
        {
            root.SetString("NSHealthUpdateUsageDescription",
                "Used to write workout and calorie data to Health during Sport-mode sessions.");
        }

        plist.WriteToFile(plistPath);

        var pbxPath = buildPath + "/Unity-iPhone.xcodeproj/project.pbxproj";
        var proj = new PBXProject();
        proj.ReadFromFile(pbxPath);

        // FitnessPlugin.mm's symbols are linked into UnityFramework, where Unity compiles
        // all native plugin code.
        proj.AddFrameworkToProject(proj.GetUnityFrameworkTargetGuid(), "HealthKit.framework", false);

        // Entitlements/capabilities are signed at the app-target level, matching
        // AddAudioBackgroundMode()'s existing BackgroundModes precedent.
        var mainTargetGuid = proj.GetUnityMainTargetGuid();
        var entitlementsPath = buildPath + "/Unity-iPhone/Unity-iPhone.entitlements";
        EnsureHealthKitEntitlementsFile(entitlementsPath);
        proj.AddCapability(mainTargetGuid, PBXCapabilityType.HealthKit, entitlementsPath, true);

        proj.WriteToFile(pbxPath);
    }

    // Writes (or patches, on Append builds where the file already exists with other
    // entitlements) the com.apple.developer.healthkit key into the .entitlements plist —
    // AddCapability does not create this file's content itself, only the project reference.
    private static void EnsureHealthKitEntitlementsFile(string entitlementsPath)
    {
        var dir = Path.GetDirectoryName(entitlementsPath);
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

        var plist = new PlistDocument();
        if (File.Exists(entitlementsPath))
        {
            plist.ReadFromFile(entitlementsPath);
        }

        var root = plist.root;
        if (!root.values.ContainsKey("com.apple.developer.healthkit"))
        {
            root.SetBoolean("com.apple.developer.healthkit", true);
        }

        plist.WriteToFile(entitlementsPath);
    }

    // Links AuthenticationServices.framework so AppleSignInPlugin.mm compiles even
    // while the Sign In with Apple capability/entitlement is disabled.
    private static void LinkAuthenticationServicesFramework(string buildPath)
    {
        var pbxPath = buildPath + "/Unity-iPhone.xcodeproj/project.pbxproj";
        var proj = new PBXProject();
        proj.ReadFromFile(pbxPath);
        proj.AddFrameworkToProject(proj.GetUnityFrameworkTargetGuid(), "AuthenticationServices.framework", false);
        proj.WriteToFile(pbxPath);
    }

    // AuthenticationServices.framework is a builtin OS framework — unlike HealthKit,
    // it needs no Info.plist usage-description key, just the capability/entitlement
    // and an explicit framework link (not guaranteed auto-linked by Unity's default
    // iOS template, same reasoning as HealthKit.framework above). No CocoaPods/SPM
    // work needed at all, unlike GoogleSignIn below.
    private static void AddSignInWithAppleCapability(string buildPath)
    {
        var pbxPath = buildPath + "/Unity-iPhone.xcodeproj/project.pbxproj";
        var proj = new PBXProject();
        proj.ReadFromFile(pbxPath);

        proj.AddFrameworkToProject(proj.GetUnityFrameworkTargetGuid(), "AuthenticationServices.framework", false);

        var mainTargetGuid = proj.GetUnityMainTargetGuid();
        var entitlementsPath = buildPath + "/Unity-iPhone/Unity-iPhone.entitlements";
        EnsureSignInWithAppleEntitlementsFile(entitlementsPath);
        proj.AddCapability(mainTargetGuid, PBXCapabilityType.SignInWithApple, entitlementsPath, true);

        proj.WriteToFile(pbxPath);
    }

    private static void EnsureSignInWithAppleEntitlementsFile(string entitlementsPath)
    {
        var dir = Path.GetDirectoryName(entitlementsPath);
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

        var plist = new PlistDocument();
        if (File.Exists(entitlementsPath))
        {
            plist.ReadFromFile(entitlementsPath);
        }

        var root = plist.root;
        if (!root.values.ContainsKey("com.apple.developer.applesignin"))
        {
            var values = root.CreateArray("com.apple.developer.applesignin");
            values.AddString("Default");
        }

        plist.WriteToFile(entitlementsPath);
    }

    // None of our targets ship App Intents, so this extraction step is turned
    // off as defense-in-depth on the main Xcode project (target + project
    // level). NOTE: this alone does NOT fix the "Multiple commands produce
    // ... Promises/Metadata.appintents" Archive error - confirmed via a raw
    // `xcodebuild archive` log that even with this setting applied to every
    // CocoaPods target too (via the Podfile post_install hook), Xcode still
    // scheduled the ExtractAppIntentsMetadata task for the colliding target.
    // The actual fix is removing the duplicate "Promises" producer entirely -
    // see AddGoogleSignInSpmPackage/RemoveGoogleSignInPod below.
    private static void DisableAppIntentsMetadataExtraction(string buildPath)
    {
        var pbxPath = buildPath + "/Unity-iPhone.xcodeproj/project.pbxproj";
        var proj = new PBXProject();
        proj.ReadFromFile(pbxPath);

        // GetAllTargetGuids() is internal in this Unity version's Xcode API, so
        // target the two native targets Unity actually generates by name instead.
        proj.SetBuildProperty(proj.GetUnityMainTargetGuid(), "DISABLE_APP_INTENTS_METADATA_EXTRACTION", "YES");
        proj.SetBuildProperty(proj.GetUnityFrameworkTargetGuid(), "DISABLE_APP_INTENTS_METADATA_EXTRACTION", "YES");

        // The SPM-resolved "Promises" product isn't one of our targets - setting
        // it on the project itself is what makes Xcode apply it as the base
        // config when building package dependencies too.
        proj.SetBuildProperty(proj.ProjectGuid(), "DISABLE_APP_INTENTS_METADATA_EXTRACTION", "YES");

        proj.WriteToFile(pbxPath);
    }

    // Left in as defense-in-depth in case any other pod ever vendors something
    // that collides with an SPM package the same way GoogleSignIn's PromisesSwift
    // did (see AddGoogleSignInSpmPackage/RemoveGoogleSignInPod for the actual
    // fix for that specific collision). CocoaPods only allows ONE
    // `post_install do |installer| ... end` block per Podfile - a second one
    // makes `pod install` fail with "Invalid Podfile: Specifying multiple
    // post_install hooks is unsupported" and abort, silently leaving
    // Pods.xcodeproj stale - so both pieces of logic here must stay combined
    // into a single hook, never split into a second post_install block.
    private static void PatchPodfilePostInstallHook(string buildPath)
    {
        var podfilePath = Path.Combine(buildPath, "Podfile");
        if (!File.Exists(podfilePath)) return;

        var content = File.ReadAllText(podfilePath);
        if (content.Contains("DISABLE_APP_INTENTS_METADATA_EXTRACTION")) return; // Already patched (Append build)

        const string hook = @"
post_install do |installer|
  Dir.glob(File.join(installer.sandbox.root, 'Target Support Files', 'Pods-UnityFramework', '*.xcconfig')).each do |path|
    content = File.read(path)
    modified = content
      .gsub(/ -framework [""']?FBLPromises[""']?/, '')
      .gsub(/ -framework [""']?GoogleUtilities[""']?/, '')
      .gsub(/ -framework [""']?Promises[""']?/, '')
    File.write(path, modified) if modified != content
  end

  installer.pods_project.targets.each do |target|
    target.build_configurations.each do |config|
      config.build_settings['DISABLE_APP_INTENTS_METADATA_EXTRACTION'] = 'YES'
    end
  end
end
";
        File.AppendAllText(podfilePath, hook);
    }

    // Root cause confirmed via a raw `xcodebuild archive` log: two SEPARATE
    // targets both build a product literally named "Promises" -
    //   Target 'Promises' (project 'Promises')       <- SPM, pulled in by firebase-ios-sdk
    //   Target 'PromisesSwift' (project 'Pods')       <- CocoaPods, pulled in by GoogleSignIn -> AppCheckCore
    // Both write to the same generic intermediate path during Archive, so
    // Xcode refuses to build ("Multiple commands produce ...
    // Promises/Metadata.appintents"). DISABLE_APP_INTENTS_METADATA_EXTRACTION
    // does NOT suppress this - confirmed in the same log, the task still ran
    // for PromisesSwift even with that setting applied - and the SPM-side
    // "Promises" target lives in a synthetic Xcode project Unity's PBXProject
    // API can't reach at all. So instead of suppressing either side, GoogleSignIn
    // is moved onto the SAME SPM package graph as firebase-ios-sdk: that way
    // there is only ever ONE resolved "Promises" package for the whole project,
    // not two. AppCheckCore (GoogleSignIn's only path to Promises) isn't needed
    // by anything else in the Podfile, so dropping GoogleSignIn from CocoaPods
    // removes PromisesObjC/PromisesSwift from the Pods graph entirely.
    private static void AddGoogleSignInSpmPackage(string buildPath)
    {
        var pbxPath = buildPath + "/Unity-iPhone.xcodeproj/project.pbxproj";
        if (File.ReadAllText(pbxPath).Contains(GoogleSignInPackageUrl)) return; // Already added (Append build)

        var proj = new PBXProject();
        proj.ReadFromFile(pbxPath);

        var packageGuid = proj.AddRemotePackageReferenceAtVersion(GoogleSignInPackageUrl, GoogleSignInPackageVersion);
        proj.AddRemotePackageFrameworkToProject(proj.GetUnityFrameworkTargetGuid(), "GoogleSignIn", packageGuid, false);

        proj.WriteToFile(pbxPath);
    }

    // EDM4U (Google.IOSResolver) regenerates the Podfile fresh from its own
    // dependency XML config every build, before this [PostProcessBuild(200)]
    // callback runs - so `pod 'GoogleSignIn', ...` always reappears and has to
    // be stripped every time, not just once like the idempotent hooks above.
    private static void RemoveGoogleSignInPod(string buildPath)
    {
        var podfilePath = Path.Combine(buildPath, "Podfile");
        if (!File.Exists(podfilePath)) return;

        var content = File.ReadAllText(podfilePath);
        var stripped = GoogleSignInPodLineRegex.Replace(content, "");
        if (stripped != content) File.WriteAllText(podfilePath, stripped);
    }
}
#endif
