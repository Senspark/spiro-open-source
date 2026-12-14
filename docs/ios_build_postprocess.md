# iOS Build Post-Processing

`Assets/Unity/Script/Editor/iOSBuildPostProcessor.cs` patches the generated Xcode project/`Info.plist`/`Podfile` every time Unity builds `IOS_Build`, so manual Xcode edits don't get wiped out by the next build. Runs at `[PostProcessBuild(200)]` — after AppLovin's post-processor (order 100) to avoid stepping on its changes.

---

## What It Does

| Method | Purpose |
|---|---|
| `AddGoogleSignInUrlScheme` | Registers `REVERSED_CLIENT_ID` as a `CFBundleURLScheme` in `Info.plist` so the GoogleSignIn OAuth redirect can return to the app. |
| `AddAudioBackgroundMode` | Adds `audio` to `UIBackgroundModes` in `Info.plist` and enables the Background Modes capability on the main target, so `AVAudioSessionCategoryPlayback` actually keeps audio alive in the background / lock screen. |
| `AddMotionUsageDescription` | Adds `NSMotionUsageDescription` to `Info.plist` (required by `CMPedometer`/`CMMotionActivityManager` in `StepPlugin.mm` — see `step_counter.md`). |
| `AddSignInWithAppleCapability` | Adds the Sign In with Apple capability + `com.apple.developer.applesignin` entitlement and links `AuthenticationServices.framework` explicitly, for `AppleSignInPlugin.mm` (see `apple_account_auth.md`). Builtin OS framework — no Podfile/SPM work needed. |
| `DisableAppIntentsMetadataExtraction` | Sets `DISABLE_APP_INTENTS_METADATA_EXTRACTION = YES` on the main target, the `UnityFramework` target, and the project itself in `Unity-iPhone.xcodeproj`. Defense-in-depth only — see below, this setting does **not** actually fix the Promises collision. |
| `AddGoogleSignInSpmPackage` | Adds `GoogleSignIn-iOS` (9.2.0) as a remote SPM package on the `UnityFramework` target in `Unity-iPhone.xcodeproj`, the same mechanism already used for `firebase-ios-sdk`. This is the actual fix for the Promises collision — see below. |
| `RemoveGoogleSignInPod` | Strips the `pod 'GoogleSignIn', ...` line EDM4U writes into `Podfile` every build, since GoogleSignIn now comes from SPM instead. Not idempotency-guarded — EDM4U regenerates this line fresh every build, so it must run every time. |
| `PatchPodfilePostInstallHook` | Appends a **single** combined `post_install` hook to `Podfile` that (a) strips `-framework FBLPromises/GoogleUtilities/Promises` from `Pods-UnityFramework`'s linker flags (defense-in-depth, in case any other pod ever vendors something name-colliding with an SPM package again), and (b) sets `DISABLE_APP_INTENTS_METADATA_EXTRACTION = YES` on every CocoaPods target in `Pods.xcodeproj`. Both pieces *must* live in one hook — see below. |
| `RunPodInstall` | Runs `pod install` in `buildPath` as the very last step of the callback. Required because EDM4U (Google.IOSResolver) already generates the Podfile and runs `pod install` earlier in this same pipeline, before this `[PostProcessBuild(200)]` callback — so without this, the patches above never actually reach the generated `Pods.xcodeproj`. |

All Podfile/pbxproj-patching methods are idempotent (each checks for its own marker before re-applying), so re-running an Append build doesn't duplicate entries.

---

## App Intents Metadata Extraction Fix

**Symptom:** Archive fails with
```
Multiple commands produce '.../ArchiveIntermediates/Unity-iPhone/.../UninstalledProducts/iphoneos") Promises/Metadata.appintents'
```

**Cause:** `Promises` was vendored **twice**, by two completely separate build systems that don't know about each other:
1. CocoaPods' `GoogleSignIn` pod transitively pulled in `AppCheckCore` → `PromisesObjC`/`PromisesSwift`. The `PromisesSwift` pod's Xcode target had `productName = Promises` (confirmed in `Pods.xcodeproj/project.pbxproj`).
2. The `firebase-ios-sdk` remote SPM package (`XCRemoteSwiftPackageReference` in `Unity-iPhone.xcodeproj`, backing the `FirebaseCrashlytics`/`FirebaseRemoteConfig`/`FirebaseAnalytics`/`FirebaseCore` `XCSwiftPackageProductDependency` entries) transitively resolves its own `Promises` SPM package, building a product under that same name in a synthetic Xcode project (`project 'Promises'`) that isn't part of `Unity-iPhone.xcodeproj` at all and isn't reachable through the `PBXProject` API.

Xcode 15+'s build system runs a separate `ExtractAppIntentsMetadata` task per product, and since both products are literally named `Promises`, both tasks write to the same generic intermediate output path — hence "Multiple commands produce". It only surfaces during **Archive** (not regular builds), which is why the path goes through `UninstalledProducts`. Confirmed via a raw `xcodebuild ... archive` log (the IDE only shows a summarized error):
```
error: Multiple commands produce '...UninstalledProducts/iphoneos") Promises/Metadata.appintents>'
    note: Target 'Promises' (project 'Promises'): ExtractAppIntentsMetadata
    note: Target 'PromisesSwift' (project 'Pods'): ExtractAppIntentsMetadata
```

**`DISABLE_APP_INTENTS_METADATA_EXTRACTION` does NOT fix this**, even when applied to every target on both sides (main project, `UnityFramework`, project-level, and every CocoaPods target via the Podfile hook). The same verbose log showed `warning: duplicate output file '' on task: ExtractAppIntentsMetadata (in target 'PromisesSwift' from project 'Pods')` even with the setting present on that exact target — Xcode still scheduled the task anyway. Three iterations of this fix tried suppressing the task this way before that log proved it doesn't work; `DisableAppIntentsMetadataExtraction`/`PatchPodfilePostInstallHook`'s App-Intents setting are kept only as defense-in-depth, not as the fix.

**Actual fix:** eliminate the duplicate `Promises` producer at the source instead of suppressing either side. `GoogleSignIn` was the *only* path to `AppCheckCore`/`PromisesObjC`/`PromisesSwift` in the whole Podfile (confirmed via `Podfile.lock`), so it's moved off CocoaPods and onto the **same SPM package graph** Firebase already uses:
- `AddGoogleSignInSpmPackage` adds `https://github.com/google/GoogleSignIn-iOS` at version `9.2.0` as a remote SPM package on the `UnityFramework` target in `Unity-iPhone.xcodeproj` (via `PBXProject.AddRemotePackageReferenceAtVersion` + `AddRemotePackageFrameworkToProject`) — mirroring the existing Firebase SPM integration pattern.
- `RemoveGoogleSignInPod` strips `pod 'GoogleSignIn', ...` from the Podfile every build (EDM4U regenerates this line fresh each time, so it can't be a one-time/idempotent patch like the others).

With only one resolved `Promises` package for the entire project (SPM-only, pinned via `Package.resolved`), there's nothing left to collide. Verified end-to-end: after `pod install`, `Pods.xcodeproj` and `Podfile.lock` no longer reference `GoogleSignIn`/`AppCheckCore`/`AppAuth`/`GTMAppAuth`/`GTMSessionFetcher`/`PromisesObjC`/`PromisesSwift`/`RecaptchaInterop` at all, and a raw `xcodebuild ... archive` run completed with `** ARCHIVE SUCCEEDED **`.

**Two hard-won gotchas hit along the way:**

1. **CocoaPods only allows one `post_install` block per Podfile.** An earlier iteration added a second `post_install do |installer| ... end` block. CocoaPods rejects this outright: `pod install` fails with `Invalid Podfile: Specifying multiple post_install hooks is unsupported` and aborts *before generating anything*, so the patch silently never reached `Pods.xcodeproj`. Fix: both pieces of Ruby logic now live inside **one** combined hook (`PatchPodfilePostInstallHook`).
2. **EDM4U already runs `pod install` earlier in the same build pipeline**, before this `[PostProcessBuild(200)]` callback (`Google.IOSResolver`'s `OnPostProcessGenPodfile`/`OnPostProcessInstallPods`). So by the time this script edits the Podfile, CocoaPods has already generated `Pods.xcodeproj` *without* those changes. `RunPodInstall` closes that gap by shelling out to `pod install` as the very last step of the callback.

If this error reappears for a *different* product name, check whether a CocoaPods pod and an SPM package resolve a same-named product (or vice versa) — that's the actual pattern, not a generic SPM diamond-dependency issue, and `DISABLE_APP_INTENTS_METADATA_EXTRACTION` will not help. The fix is always to remove one side of the duplicate producer, not to suppress the colliding task.
