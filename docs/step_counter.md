# Step Counter (Move + Sport Mode)

Real-time step counting during Move-mode and Sport-mode meditation sessions — both modes share the same underlying `StepSessionManager` session, so switching between them mid-session preserves the accumulated count. Steps display live on the meditate scene UI (in mode-specific UI fields — see "UI Integration") and appear in the reward popup when the session ends.

---

## How It Works

### Session Lifecycle

```
IDLE ──[StartSession]──► RUNNING ──[PauseSession]──► PAUSED ──[ResumeSession]──► RUNNING
                            │                                                         │
                         [StopSession]                                           [StopSession]
                            ▼                                                         ▼
                           IDLE                                                      IDLE
```

- **RUNNING**: steps accumulate via the platform sensor.
- **PAUSED**: step count is frozen; sensor baseline is reset on resume so pause-interval steps are excluded.
- `StopSession()` returns the final step total and transitions to IDLE.

### Pause Accuracy

When the user pauses meditation (audio stops → `OnAudioPlayStateChanged(false)`):
1. The current step total is snapshotted into `_backgroundSteps`.
2. The sensor baseline resets to the current sensor reading on resume.
3. Steps taken between pause and resume (whether in foreground or background) are excluded.

### Cross-Mode Resume

`MeditateController.OnAudioPlayStateChanged(true)` resumes `StepSessionManager.Instance.ResumeSession()` whenever `UserIntent == Move` **or** `Sport` — not just the mode that was active when the session was paused. This matters because switching modes (e.g. pausing in Move, picking Sport in the choose-mode popup, then resuming) routes through `PopupChooseMode.ApplyRestartCheck()` setting `isRestartSession = true`, which re-runs `ActivateMoveMode()`/`ActivateSportMode()` for the *new* mode — but those only re-display the UI; they don't call `ResumeSession()` themselves when the session is already `Paused` (they preserve the accumulated count instead, same as `ActivateSportMode()`'s kcal half). The unconditional `ResumeSession()` call right after covers that gap, so the shared step session always un-pauses on resume regardless of which tracking mode is now active — it does not stay stuck in `Paused` after a mode switch.

### Background Handling

| Platform | While Running in BG | On Return to FG |
|----------|---------------------|-----------------|
| Android  | `StepCounterService` (Foreground Service + `TYPE_STEP_DETECTOR`) counts steps | `StepBridge.reconcile()` queries Health Connect; falls back to service count |
| iOS      | `CMPedometer startPedometerUpdatesFromDate:` records start time | `queryPedometerData(from:to:)` returns authoritative HealthKit step count |

If the session was **Paused** when the app went to background, `NotifyBackground()` is NOT called and no background steps are reconciled on return.

---

## Architecture

```
Assets/Cocos/Scripts/Fitness/
├── IStepPlugin.cs           — platform interface
├── NullStepPlugin.cs        — editor / unsupported platforms (all no-ops)
├── AndroidStepPlugin.cs     — calls StepBridge.kt via AndroidJavaClass
├── IOSStepPlugin.cs         — calls StepPlugin.mm via DllImport("__Internal")
└── StepSessionManager.cs    — MonoBehaviour singleton; owns session state machine

Assets/Plugins/Android/StepCounter/
├── StepCounterService.kt    — Foreground Service; STEP_DETECTOR sensor; respects pause/resume
└── StepBridge.kt            — @JvmStatic bridge called from AndroidStepPlugin.cs

Assets/Plugins/iOS/StepCounter/
└── StepPlugin.mm            — Obj-C CMPedometer class + extern "C" bridge
```

### Foreground Step Reading

- **Android**: Unity Input System `StepCounter.current.stepCounter.ReadValue()` — reads `TYPE_STEP_COUNTER` (cumulative since boot). Sensor is enabled on `StartSession()` and disabled on `StopSession()`. Baseline captured at Start/Resume; delta = current − baseline.
- **iOS**: `CMPedometer startPedometerUpdatesFromDate:` fires a handler on each step, incrementing `_realtimeSteps`. `IOSStepPlugin.GetForegroundSteps()` returns this value.

---

## Permissions Required

### Android (`AndroidManifest.xml` — already added)
```xml
<uses-permission android:name="android.permission.ACTIVITY_RECOGNITION"/>
<uses-permission android:name="android.permission.FOREGROUND_SERVICE_HEALTH"/>
<uses-permission android:name="android.permission.health.READ_STEPS"/>

<queries>
    <package android:name="com.google.android.apps.healthdata" />
</queries>
```
The `<queries>` declaration is required because the app's `targetSdkVersion` (36) is subject to Android's package visibility filtering (introduced in API 30). Without it, `PackageManager` hides the Health Connect app from this app's queries even when it's installed, which makes `HealthConnectClient.getSdkStatus()` (internally a `PackageManager` query) incorrectly report `SDK_UNAVAILABLE_PROVIDER_UPDATE_REQUIRED` and silently skip straight to the sensor fallback with no permission UI ever shown.

A second manifest requirement, inside `<application>`:
```xml
<activity-alias
    android:name="ViewPermissionUsageActivity"
    android:exported="true"
    android:targetActivity="network.spiro.SpiroActivity"
    android:permission="android.permission.START_VIEW_PERMISSION_USAGE">
    <intent-filter>
        <action android:name="android.intent.action.VIEW_PERMISSION_USAGE" />
        <category android:name="android.intent.category.HEALTH_PERMISSIONS" />
    </intent-filter>
</activity-alias>
```
Health Connect requires apps to declare a permission-rationale activity before it will show its consent screen. Without this alias, `requestHealthConnectPermission()` still launches the request activity, but it immediately returns `resultCode=RESULT_OK` with an **empty granted set** — no UI is ever shown to the user, which looks identical to a silent failure unless you check the logs.

The alias above only satisfies the rationale requirement on **Android 14+** (platform-integrated Health Connect). Devices on Android 13 and below (the standalone Health Connect app, e.g. Android 11/API 30) instead check for an `androidx.health.ACTION_SHOW_PERMISSIONS_RATIONALE` intent filter, added directly on `SpiroActivity`:
```xml
<intent-filter>
    <action android:name="androidx.health.ACTION_SHOW_PERMISSIONS_RATIONALE" />
</intent-filter>
```
Both declarations are needed to cover the full OS version range — the manifest doesn't get to pick one based on the runtime OS.

**Play Console requirement (not a code change):** Google additionally requires declaring which Health Connect data types the app reads/writes (App content → Health Connect data access) — this is required even for local/debug testing. Until that declaration exists, requests can still silently resolve to an empty grant with no UI, and the app may not even appear in Health Connect's own "App permissions" list.

The runtime permission `ACTIVITY_RECOGNITION` is requested lazily via `StepSessionManager.CheckAndRequestPermission()`, which is called by `MeditateController.ActivateMoveMode()` (Move mode) or `MeditateController.ActivateSportMode()` (Sport mode) **only when the user enters that mode** (either at meditation start or after a mid-session restart). It is never requested at app launch.

**Move mode**: `StepSessionManager.CheckAndRequestPermission()` (no argument / `skipHealthConnect: false`) chains a second request right after `ACTIVITY_RECOGNITION` is granted: it awaits `_plugin.RequestHealthConnectPermission()` → `AndroidStepPlugin.RequestHealthConnectPermission()` → native `StepBridge.requestHealthConnectPermission()`, which explicitly prompts the user for the Health Connect "read steps" permission (`android.permission.health.READ_STEPS`). It resolves immediately (no UI) if the permission is already granted or Health Connect is unavailable on the device. Both prompts therefore appear back-to-back the first time the user enters Move mode, without `MeditateController` needing a separate call.

**Sport mode**: `StepSessionManager.CheckAndRequestPermission(skipHealthConnect: true)` is used instead — it requests `ACTIVITY_RECOGNITION` only and skips the HC-step dialog. The Health Connect "read steps" permission is instead bundled with "read active calories" into a **single combined Health Connect dialog**, launched by `FitnessManager.CheckAndRequestSportPermissions()` (see `fitness_calories.md`). This reduces the number of system prompts in sport mode from three dialogs (`ACTIVITY_RECOGNITION` → HC steps → HC calories) down to two (`ACTIVITY_RECOGNITION` → combined HC dialog). `MaybeShowHealthConnectInstallPrompt()` is `public` so `MeditateController.ActivateSportMode()` can call it when the combined request detects HC is unavailable.

**The launch mechanism branches on OS version** (`Build.VERSION.SDK_INT >= 34`, i.e. Android 14+):
- **Android 13 and below** (standalone Health Connect app): `PermissionController.createRequestPermissionResultContract().createIntent()` builds a real intent targeting the Health Connect app's request activity, launched via `activity.startActivityForResult()` and resolved in `SpiroActivity.onActivityResult()` → `StepBridge.onActivityResult()`.
- **Android 14+** (Health Connect built into the platform): the same `createRequestPermissionResultContract()` call internally returns AndroidX's `RequestMultiplePermissions` contract instead, because Health Connect permissions are now ordinary platform runtime permissions. Its `createIntent()` only produces a synthetic `androidx.activity.result.contract.action.REQUEST_PERMISSIONS` intent meant to be intercepted by `ComponentActivity.registerForActivityResult()` — there's no real activity that resolves it, so `startActivityForResult()` throws `ActivityNotFoundException` and the permission UI never appears (caught silently, falling back to "denied"). This is exactly what happened on a Samsung Galaxy A56 running Android 16 (API 36). The fix is to request it as a normal runtime permission instead — `ActivityCompat.requestPermissions(activity, arrayOf("android.permission.health.READ_STEPS"), ...)` — resolved via `SpiroActivity.onRequestPermissionsResult()` → `StepBridge.onRequestPermissionsResult()`. The OS still shows the Health Connect consent screen; only the launch/result plumbing differs.

The Health Connect prompt is **optional and non-blocking** — `CheckAndRequestPermission()`'s returned bool still reflects only `ACTIVITY_RECOGNITION`, so Move mode starts regardless of the Health Connect result. If the user denies it (or it's unavailable), `queryHealthConnect()` keeps returning `0` and reconciliation keeps falling back to the local `StepCounterService` sensor count exactly as before; nothing else changes.

`RequestHealthConnectPermission()` returns a `HealthConnectStatus` (`Granted` / `Denied` / `Unavailable`) rather than a plain bool, so the caller can tell "user said no" apart from "Health Connect isn't usable on this device" (`StepBridge.kt`'s `sdkStatus != HealthConnectClient.SDK_AVAILABLE` branch — covers both not-installed and needs-update). The reason travels from `StepBridge.kt`'s `PermissionCallback.onResult(granted, reason)` through `AndroidStepPlugin.PermissionProxy`, which maps `"UNAVAILABLE"`/`"ERROR"` → `Unavailable`, `"DENIED"` → `Denied`, `"GRANTED"`/`granted==true` → `Granted`. iOS and the editor/Null plugin always resolve `Granted` (not applicable there).

When `StepSessionManager.CheckAndRequestPermission()` sees `HealthConnectStatus.Unavailable`, it calls `MaybeShowHealthConnectInstallPrompt()`, which shows `PopupManager.Instance.ShowConfirmNotification("Install Health Connect", ..., onConfirm: opens the Play Store listing for `com.google.android.apps.healthdata`)` — at most `MaxHcInstallPromptShown` (2) times **ever** per device, and at most **once per app session** (guarded by the static `_hcInstallPromptShownThisSession` flag, so re-entering Move mode repeatedly within the same run doesn't re-show it). The lifetime shown-count is persisted via `SaveManager.KEY_HC_INSTALL_PROMPT_SHOWN_COUNT` (PlayerPrefs), so it survives app restarts — once the user has seen it twice across any number of app runs, it never shows again, even if Health Connect remains unavailable. This is purely a UX nudge; it doesn't change the fallback behavior described above.

### iOS (automatic — no manual Xcode step needed)
`StepPlugin.mm` only uses CoreMotion's `CMPedometer`/`CMMotionActivityManager` — it never
touches HealthKit. The only thing Apple requires for that is the `NSMotionUsageDescription`
key in `Info.plist` (otherwise the app crashes the first time step permission is requested).
`CoreMotion.framework` is already weak-linked by Unity's default iOS template, so no manual
framework setup is needed either, and no HealthKit capability/entitlement is required.

`iOSBuildPostProcessor.AddMotionUsageDescription()` (`Assets/Unity/Script/Editor/iOSBuildPostProcessor.cs`)
injects `NSMotionUsageDescription` into `Info.plist` on every iOS build, so this survives
Unity regenerating `IOS_Build` — there is nothing to set up by hand in Xcode.

On iOS the system dialog for `NSMotionUsageDescription` is triggered by `_spiro_step_request_permission()` (via `CMPedometer`) the first time the user enters Move mode. Note that `CMPedometer` step data is not available in the iOS Simulator — test on a real device.

#### Never touch `CMPedometer` outside the request/start paths

Constructing a `CMPedometer` is enough to make CoreMotion open its step-count connection
(`kCLConnectionMessageStepCountUpdate` in the device log), and on a fresh install that is what
presents the "Motion & Fitness" prompt — the prompt does **not** wait for a data query. Two
guards keep that from firing outside Move/Sport mode:

- `SpiroStep` creates `_pedometer` lazily via its `-pedometer` accessor, used only by
  `requestPermission` and `startRealtime`. `stopRealtime` / `stop` / `reconcileFrom:to:` check
  `_pedometer` for nil and no-op instead of creating it.
- `StepSessionManager.StopSession()` returns early when `State == SessionState.Idle`, so it never
  reaches the plugin at all. This matters because `MeditateController.OnDisable()` calls
  `StopSession()` unconditionally, and `ScenePrefabNavigator.PreloadScene()` instantiates the
  meditate prefab during the loading scene — one `OnEnable` → `OnDisable` cycle before the user
  has touched anything. Without the guard, every fresh install prompted for Motion & Fitness on
  the loading screen. (Android is unaffected: its `StopForeground`/`NotifyStop` never request
  `ACTIVITY_RECOGNITION` — only `AndroidStepPlugin.CheckAndRequestPermission()` does.)

### Permission Denied UX

If the user denies the permission (in either Move or Sport mode):
- `stepCountNode` (Move) / `stepSportCountNode` (Sport) stays hidden — no step counter is shown during meditation.
- `stepPermissionWarningNode` is activated — shared by both modes, since only one mode is ever active per session. Its child text (`stepPermissionWarningText`) is set once in `MeditateController.Awake()` via `UpdateStepPermissionWarningText()`, based on the build platform (`#if UNITY_IOS`):
  - Android: "Enable Physical Activity so Zen Fish can record your daily steps."
  - iOS: "Enable Motion & Fitness so Zen Fish can record your daily steps"

  The node itself is only ever shown/hidden (`SetActive`) — the text is never toggled separately.
- `StepSessionManager.StartSession()` is **not** called — no background service or sensor is started.
- The reward popup receives `0` steps (`_stepPermissionDenied = true` short-circuits the count in `MeditateController`'s end-of-session handlers), so the step count row is hidden. This check is no longer mode-specific — `RewardPopupController.ShowRewardPopup()` shows the step row whenever the value is `> 0`, regardless of which mode was active.

### Permission Settings Return

`OnOpenPermissionSettingsBtn()` (the button on `stepPermissionWarningNode`) sets
`MeditateController._stepPermissionSettingsOpened = true` before sending the user to the OS app
settings page. On the next foreground return (`OnApplicationPause(false)` →
`HandlePermissionSettingsReturn()`), if that flag is set and `UserIntent` is still Move or Sport,
`TreatStepPermissionAsGranted()` runs: it clears `_stepPermissionDenied`, hides
`stepPermissionWarningNode`, shows `stepCountNode`/`stepSportCountNode` (whichever matches the
current mode), and — if `StepSessionManager.State == Idle` — calls `StartSession()` directly,
without re-running `CheckAndRequestPermission()`. This is an optimistic, unverified "treat as
granted": no native permission dialog can reappear, and if the user didn't actually grant it in
Settings, the sensor never reports data and the step count simply stays `0`. The flag is one-shot
(consumed on the first foreground return) and is reset to `false` at the start of every new session
(`Init()`) and on restart, so a fresh open re-checks permission normally. The mirror flag/handler
for calories (`_caloriePermissionSettingsOpened` / `TreatCaloriePermissionAsGranted()`, Sport mode
only) is documented in `fitness_calories.md`.

---

## UI Integration

### Meditate Scene
`MeditateController` has dedicated `[SerializeField]` fields per mode:
```csharp
// Move mode
[SerializeField] private TextMeshProUGUI stepCountLabel;           // e.g. "1,234" + "STEPS"
[SerializeField] private TextMeshProUGUI stepUnitLabel;
[SerializeField] private GameObject stepCountNode;                 // shown only in Move mode

// Sport mode (steps) — same underlying StepSessionManager session as Move mode, just a
// different display target, since both modes can't be active at once.
[SerializeField] private TextMeshProUGUI stepSportCountLabel;
[SerializeField] private TextMeshProUGUI stepSportUnitLabel;
[SerializeField] private GameObject stepSportCountNode;

// Shared permission warning (either mode)
[SerializeField] private GameObject stepPermissionWarningNode;
[SerializeField] private TextMeshProUGUI stepPermissionWarningText; // child of stepPermissionWarningNode
```

`OnStepsUpdated(int steps)` branches on `GameModeManager.Instance.UserIntent` to write into `stepCountLabel`/`stepUnitLabel` (Move) or `stepSportCountLabel`/`stepSportUnitLabel` (Sport) — the step count itself is identical either way, only the display target differs. Sport mode additionally shows a live, polled calorie count in its own dedicated `kcalCountNode`/`kcalCountLabel`/`kcalUnitLabel` fields — see `fitness_calories.md`'s "Live In-Session Display" section. The two display paths (`OnStepsUpdated` vs. the calorie polling loop) are fully independent, with no shared UI fields between steps and calories anymore.

**Wire in Unity Editor (MeditateController prefab):**
1. Add a `GameObject` → name it `StepCountNode`, with a child `TextMeshProUGUI` named `StepCountLabel` (and a unit label).
2. Add a second `GameObject` → name it `StepSportCountNode`, with its own child `TextMeshProUGUI` labels — same hierarchy shape as `StepCountNode`, just a separate instance for Sport mode.
3. Assign all to the `MeditateController` Inspector fields (`stepCountNode`/`stepCountLabel`/`stepUnitLabel` and `stepSportCountNode`/`stepSportCountLabel`/`stepSportUnitLabel`).
4. Assign the `TextMeshProUGUI` child of `stepPermissionWarningNode` to the `stepPermissionWarningText` field — its copy is set automatically per-platform at runtime (see Permission Denied UX above), so it does not need to be edited in the prefab.

### Reward Popup
`RewardPopupController` has one new `[SerializeField]` field:
```csharp
[SerializeField] private TextMeshProUGUI rewardStepCountLabel;
```
`ShowRewardPopup()` toggles `rewardStepCountLabel`'s own GameObject directly (`SetActive(_stepCount > 0)`) — hidden whenever the step count is `0`, whether that's because the session never tracked steps, permission was denied, or genuinely zero steps were taken. There is no mode check — the row is shown for **either** Move or Sport mode sessions, as long as steps were tracked.

**Wire in Unity Editor (RewardPopupController prefab):**
1. Add a `TextMeshProUGUI` → name it `RewardStepCountLabel`.
2. Assign it to the `RewardPopupController` Inspector field.

---

## Key Files Changed

| File | Change |
|------|--------|
| `MeditateController.cs` | `ActivateMoveMode()`/`ActivateSportMode()` both check step permission before starting; in Sport mode this gates the calorie permission check too — `ActivateSportMode()` returns early (skipping `CheckAndRequestSportPermissions()` entirely) if step permission is denied, so only `stepPermissionWarningNode` shows (see `fitness_calories.md`); `stepPermissionWarningNode` shown on deny (shared by both modes); `_stepPermissionDenied` guards reward popup; `UpdateStepPermissionWarningText()` sets the warning copy per-platform on `Awake()`; `OnStepsUpdated()` branches on `UserIntent` to write `stepCountLabel`/`stepUnitLabel` (Move) vs. `stepSportCountLabel`/`stepSportUnitLabel` (Sport); end-of-session handlers always call `StepSessionManager.StopSession()` and pass the result to the reward popup regardless of mode |
| `RewardPopupController.cs` | `SetStepCount()`, `rewardStepCountLabel` show/hide based on value only (no mode check), `ResetText()` cleanup |
| `AndroidManifest.xml` | Added ACTIVITY_RECOGNITION, FOREGROUND_SERVICE_HEALTH, health.READ_STEPS, StepCounterService declaration, a `<queries>` entry for `com.google.android.apps.healthdata` (package-visibility filtering), and a `ViewPermissionUsageActivity` alias (Health Connect's required permission-rationale declaration) |
| `mainTemplate.gradle` | Added `androidx.health.connect:connect-client:1.1.0` (stable; an earlier `1.2.0-alpha01` pre-release predated the finalized API and caused `getSdkStatus()` to report `SDK_UNAVAILABLE_PROVIDER_UPDATE_REQUIRED` even with Health Connect installed) |
| `StepBridge.kt` | `requestHealthConnectPermission()` + `onActivityResult()` + `onRequestPermissionsResult()` — explicit Health Connect permission request flow, branched by `SDK_INT >= 34` (platform runtime permission on Android 14+ vs. standalone-app intent on Android 13-) |
| `SpiroActivity.kt` | `onActivityResult()` forwards to `StepBridge.onActivityResult()`; `onRequestPermissionsResult()` forwards to `StepBridge.onRequestPermissionsResult()` |
| `IStepPlugin.cs` / `AndroidStepPlugin.cs` / `IOSStepPlugin.cs` / `NullStepPlugin.cs` | Added `RequestHealthConnectPermission()` (Android implements it; others no-op `true`) |
| `StepSessionManager.cs` | `CheckAndRequestPermission()` now chains `_plugin.RequestHealthConnectPermission()` right after the sensor permission is granted; on `HealthConnectStatus.Unavailable` it calls `MaybeShowHealthConnectInstallPrompt()`, which shows `PopupManager.ShowConfirmNotification()` linking to the Health Connect Play Store listing, capped at 2 lifetime shows (persisted via `SaveManager.KEY_HC_INSTALL_PROMPT_SHOWN_COUNT`) and at most once per app session |
| `SaveManager.cs` | Added `KEY_HC_INSTALL_PROMPT_SHOWN_COUNT` key constant for the persisted Health Connect install-prompt show count |
| `iOSBuildPostProcessor.cs` | Added `AddMotionUsageDescription()` — injects `NSMotionUsageDescription` into `Info.plist` on every iOS build so `CMPedometer` permission requests don't crash; no HealthKit capability needed |
