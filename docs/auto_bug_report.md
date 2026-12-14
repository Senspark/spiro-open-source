# Auto Bug Reporter

Implemented in `Assets/_Project/Scripts/Shared/AutoBugReporter.cs` — a static class in the **global
namespace** (like `LogManager`), so it can be called without a `using` statement.

It is used from exactly one place: `LoadingSceneManager.cs`. Every `catch` block in that file calls
`AutoBugReporter.ReportError(source, ex)` so a boot failure is reported instead of silently aborting
or only showing up in local device logs.

## Enable/disable flag

Gated by `AppConfig.EnableAutoBugReporter` (`Assets/_Project/Resources/AppConfig.json`). When `false`,
`ReportError` is a no-op. Flip it in `AppConfig.json` (no code change needed) to disable reporting
entirely, e.g. for a build where the report endpoint isn't ready yet.

## What it does

- **Reports errors caught in `LoadingSceneManager`.** `AutoBugReporter.ReportError(source, ex)` —
  call this from a `catch` block, e.g.:
  ```csharp
  catch (Exception ex)
  {
      AutoBugReporter.ReportError("LoadingSceneManager.PreloadAndNavigateAsync", ex);
  }
  ```
- **Sends to the server first, Crashlytics as fallback.** See below.

There is no breadcrumb/flow tracking and no global uncaught-exception hook — this is deliberately
scoped to explicit `catch` blocks in `LoadingSceneManager` only. It is not called from any other file.

## Report flow

1. A `catch` block in `LoadingSceneManager` calls `AutoBugReporter.ReportError(source, ex)`.
2. A plain JSON POST is sent directly to the server — **no auth headers, no HMAC signature, no
   secret** (unlike `ServerApiCall`, which signs every request). This endpoint is intentionally
   unauthenticated.
3. If the server responds HTTP 200 with `{ "data": { "success": true } }` → done.
4. If the server is unreachable, times out, errors, or doesn't return `data.success: true` **and**
   the current server is production (`ShouldReportToFirebase()` — mirrors `ServerApiCall`'s
   editor/test gate for `FirebaseReporter.ReportApiError`) → fall back to
   `FirebaseReporter.ReportClientError(source, ex)` (Crashlytics). On the Editor or test server, a
   failed report is just logged and dropped — errors there are expected (the local/test backend may
   not be running or may not have the report endpoint yet) and shouldn't pollute Crashlytics.

`ReportError` is fire-and-forget — it never rethrows and never blocks the caller.

### Payload sent to the server

```json
{
  "source": "LoadingSceneManager.PreloadAndNavigateAsync",
  "error": "<exception message>",
  "stackTrace": "...",
  "platform": "Android",
  "deviceModel": "Pixel 7",
  "appVersion": "1.4.2",
  "guestName": "guest_a1b2c3",
  "timeUtc": "2026-07-09T10:03:12.512Z"
}
```

`guestName` is read from `UserService.Instance?.GetGuestName()` at report time and will be `null` if
the user hasn't registered/logged in yet (or if the error happens during very early boot, before
`UserService` exists) — send it as-is, don't assume it's always present.

### Endpoint

`AutoBugReporter.BugReportPath` is currently the placeholder `"/api/bug-report"`. It reuses the same
base-URL logic as `ServerApiCall` (`localhost:8333` in the Editor; `AppConfig.UseServerTest` picks
between the test/production host otherwise). **Update the `BugReportPath` const once the backend
route is finalized** — everything else (payload shape, fallback logic) stays the same.

## Where it's wired up

Only `LoadingSceneManager.cs` — every `catch (Exception ex)` block in `CheckAuthAndNavigateAsync`,
`LoadTabBarAndNavigateAsync`, `PreloadAndNavigateAsync`, and `PostBootAsync` calls
`AutoBugReporter.ReportError(...)`. It is intentionally **not** called from any other file
(`ServerApiCall`, `PurchaseManager`, etc. no longer call it — do not add new call sites elsewhere).

## Design notes

- Lives in the **global namespace** (no `namespace` wrapper) so it can be called without adding a
  `using` — matching the existing `LogManager` convention.
- Reuses `FirebaseReporter.ReportClientError` (internal, `Spiro.Shared`) for the fallback path rather
  than duplicating Crashlytics logic — `AutoBugReporter.cs` has `using Spiro.Shared;` for this.
- The direct-POST helper is written inline in this file (per the "keep it simple, no shared secret"
  requirement) rather than reusing `ServerApiCall`'s private `SendPostJson`/`GetHeaders` helpers,
  which are private to that class and always sign the request.
- No Unity Editor asset/prefab changes were needed or made.
