# AppConfig

`Assets/Unity/Script/Shared/AppConfig.cs`

A static class holding build-time switches that differ between development and store/release builds. Fields are plain `static` booleans, but their values now come from `Assets/Resources/AppConfig.json` instead of being edited in code — see [Loading from JSON](#loading-from-json) below.

---

## Flags

### `AllowTestCaloriesWritePermission` (default: `false`)

Controls whether the app requests HealthKit/Health Connect **write calories** permission.

- Only needed by the dev-only `WriteTestCalories` cheat (CheatManagerApp / FitnessManager).
- When `false`:
  - The cheat is a no-op.
  - Android manifest omits the `WRITE_ACTIVE_CALORIES_BURNED` declaration (via `AndroidBuildProcessor`).
- **Set to `false` before any internal, TestFlight, or production release.**

---

### `SkipTutorial` (default: `false`)

When `true`, all four tutorial state getters in `UserService` short-circuit and return their `Done` value, regardless of what is stored in PlayerPrefs:

| Getter | Returns when `SkipTutorial = true` |
|---|---|
| `UserService.FusionTutorialMainState` | `FusionTutorialMainState.Done` |
| `UserService.FusionTutorialSubState` | `FusionTutorialSubState.Done` |
| `UserService.TutorialMainState` | `TutorialMainState.Done` |
| `UserService.TutorialSubState` | `TutorialSubState.Done` |

Setters are unaffected — PlayerPrefs state is still written and preserved. Toggling back to `false` restores normal behavior.

Useful for QA/test builds where tutorial popups should be suppressed without clearing saved progress.

---

### `EnableLeaderboardTest` (default: `false`)

When `true`, `LeaderboardManager` falls back to local hard-coded test data whenever an API call fails:

| Method | Test data source |
|---|---|
| `RefreshSeasonData` | `GetSeasonTestData()` → `ApplySeasonData()` |
| `RefreshLifetimeData` | `GetLifetimeTestData()` → `ApplyLifetimeData()` |

When `false` (default), a failed API call invokes `OnError` / `OnSeasonDataRefreshed(null, null)` / `OnLifetimeDataRefreshed(null, null)` as normal and no test data is injected.

- **Set to `false` before any internal, TestFlight, or production release.**

---

### `UseServerTest` (default: `false`)

When `true`, non-editor builds point `ServerApiCall.BaseUrl` at `UrlTest` instead of `UrlProduction` (`ServerApiCall.Awake()`). Editor Play mode always uses `UrlEditor` regardless of this flag.

- **Set to `false` before any internal, TestFlight, or production release.**

---

### `isProd` (default: `false`)

Gates how the 15-tap version-text reveal in Settings (`VersionTapReveal`, see [cheat_password_gate.md](cheat_password_gate.md)) opens the cheat panel:

- `false` (dev/QA builds): 15 taps opens the cheat panel directly, same as before this flag existed.
- `true` (store/production builds): 15 taps opens a password prompt (`CheatPasswordPanel`) instead; only the correct password opens the cheat panel.

---

## Loading from JSON

`Assets/Resources/AppConfig.json` is the source of truth for all flags above:

```json
{
    "AllowTestCaloriesWritePermission": false,
    "SkipTutorial": false,
    "EnableLeaderboardTest": false,
    "UseServerTest": false,
    "isProd": false,
    "EnableAutoBugReporter": false
}
```

`AppConfig.Load()` reads this file via `ResourcesLoader.LoadText(ResourcesPath.Config.AppConfig)` + `JsonUtility` and overwrites the static fields directly — no field is derived or overridden based on another. Any key the JSON omits keeps its in-code default (all `false`). If the file is missing entirely, `Load()` logs a warning and the in-code defaults are used unchanged.

`Load()` runs automatically in two places, so editing the JSON is enough — no recompiling or manually calling anything:

- **`[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]`** on `AppConfig` itself — fires before the first scene loads, both in Editor Play mode and in real builds on-device.
- **`AppConfigBuildPreprocessor`** (`Assets/Unity/Script/Editor/AppConfigBuildPreprocessor.cs`), an `IPreprocessBuildWithReport` with `callbackOrder = -1000` — fires at the start of the Editor build pipeline. This is needed separately because `RuntimeInitializeOnLoadMethod` does **not** fire during a build, only when Play mode or a built app starts. Build-time-only readers of `AppConfig` (e.g. `AndroidBuildProcessor` stripping the `WRITE_ACTIVE_CALORIES_BURNED` manifest permission) would otherwise still see the in-code defaults instead of the JSON values.

To change a flag: edit `Assets/Resources/AppConfig.json` and re-run/rebuild — no code change needed.
