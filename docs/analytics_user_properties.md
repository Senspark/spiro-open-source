# Analytics User Properties

Firebase **user properties** set once per session by `AnalyticsManager`. Unlike event parameters,
these stick to the user and can be used as audience/comparison filters on every event in the
Firebase console.

| Property | Value | Source |
|---|---|---|
| `user_name` | The account's user name | `UserService.GetUserName()` |

## Files

| File | Role |
|---|---|
| `Shared/AnalyticsManager.cs` | Decides *what* to publish and *when* |
| `Shared/Analytics/IGameAnalytics.cs` | `SetUserProperty(key, value)` on the analytics interface |
| `Shared/Analytics/MobileGameAnalytics.cs` | Device path — calls `Firebase.Analytics.FirebaseAnalytics.SetUserProperty` |
| `Shared/Analytics/EditorAnalytics.cs` | Editor path — logs only (no Firebase in editor) |

## `user_name` — timing

`AnalyticsManager` is created **before** `UserService` in `LoadingSceneManager` (see
`docs/boot_sequence.md`), so at init time there is usually no user name yet.

- `ApplyUserNameAsync()` polls every 500 ms for `UserService.Instance?.GetUserName()`, up to a
  5-minute cap. This covers a returning user, whose name only appears once credentials are loaded
  from disk (no login event is emitted on that path).
- `EventKey.UserLogin` is also subscribed, so a first login, or a *different* account after logout,
  re-publishes the name — including after the polling cap gives up.

## Firebase readiness

`MobileGameAnalytics.SetUserProperty` may be called before `FirebaseBootstrap.EnsureInitializedAsync()`
finishes. Properties requested early are queued in `_pendingUserProperties` and replayed once
Firebase initialization succeeds, so nothing is lost. `EditorAnalytics` just logs the values.

## Adding another user property

1. Add a `const string` key on `AnalyticsManager`.
2. Call `AnalyticsManager.Instance.SetUserProperty(key, value)` — the readiness queue and the
   editor/device split are already handled.
3. Register the property name in the Firebase console (custom definitions) so it becomes usable as
   an audience/report filter.
