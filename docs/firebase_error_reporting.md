# Firebase Crashlytics Error Reporting

Implemented in `Assets/Unity/Script/Shared/FirebaseReporter.cs` — one shared, static reporter with two entry points:

- `FirebaseReporter.ReportApiError(ApiCallContext)` — failed HTTP calls to our server (network errors or non-2xx responses).
- `FirebaseReporter.ReportClientError(string source, Exception ex, Dictionary<string,string> extra = null)` — client-only errors caught locally that never reach the server (e.g. a Google/Apple sign-in exception), so `ReportApiError`'s HTTP-failure path wouldn't otherwise see them.

Both send a single `Crashlytics.LogException(...)` call with a structured, size-bounded message so production failures are visible remotely instead of only sitting in a device's local console log.

## API errors (`ReportApiError`)

`ServerApiCall.cs` is the single HTTP client for all server communication. Every call funnels through one low-level helper, `SendRequest()`. When a request fails, `SendRequest()` calls `FirebaseReporter.ReportApiError()` with full request/response context.

A failure is either:
- A **network-level error** (`UnityWebRequest.Result.ConnectionError` / `DataProcessingError`) — includes timeouts (see below).
- A **non-2xx HTTP response** (status code `< 200` or `>= 300`).

Reporting only happens for real server URLs — it's skipped when `BaseUrl` is the Editor (`localhost`) or Test URL, mirroring the existing `LogServerError()` editor/test-vs-production split. This avoids flooding Crashlytics with noise from a local dev server being down or restarted.

Reporting is also skipped when the response body contains the `GOOGLE_ACCOUNT_ALREADY_LINKED` error code (`IsExpectedGoogleAlreadyLinkedError()`, `ServerApiCall.cs`) — the HTTP 409 returned by the Google link/force_login flow when the Google account is already linked to another user is an expected, user-facing outcome, not a bug, so it shouldn't count against Crashlytics' non-fatal budget. The raw-body diagnostic log line still fires either way, so it stays visible locally.

### Request timeouts

Every `UnityWebRequest` now has `.timeout` set before sending (`ServerApiCall.cs`, `SendRequest()`):
- **20 seconds** for normal API calls (`DefaultRequestTimeoutSeconds`).
- **60 seconds** for `DownloadAudio` (`DownloadRequestTimeoutSeconds`) — audio file transfers can legitimately take longer on slow connections.

Without this, a request to a slow/unreachable host (e.g. a client on a far/poor network) could hang indefinitely — Unity's `completed` callback never fires, so the call never resolves and never gets reported either. With the timeout set, Unity aborts the request itself and fires `completed` with `result == ConnectionError`, which flows through the same network-error path as any other connection failure: it gets reported to Crashlytics and the awaiting `Task` resolves (via `tcs.SetException`) instead of hanging.

### What's captured

- A summary block (never truncated away — see "Size limits" below): HTTP method, URL, status code (or "N/A (network error)"), duration (ms), best-effort region, request/response timestamps, and an `ErrorCode`/`ErrorMessage` pair
- A `-- Request --` section: headers (one per line) and body (JSON pretty-printed when possible)
- A `-- Response --` section: same shape as Request
- A `-- Exception --` section with the underlying network exception message, if any (also set as `InnerException` so Crashlytics shows a real stack trace when one exists)

`ErrorCode`/`ErrorMessage` are a best-effort pull of the server's `{ error: { code, message } }` shape (`ExtractErrorInfo`, falling back to the network exception's message when there's no response body to parse). They're placed in the summary — above the raw Request/Response dumps — specifically so the *reason* for the failure survives even when the total message gets trimmed (see "Size limits"); without this, a large body could push the actual error out of the report even though `StatusCode` was still visible.

### HTML response bodies

If the response body looks like an HTML page rather than the API's expected JSON (`IsHtmlBody` — checked via a `text/html` `Content-Type` header, falling back to sniffing a leading `<!DOCTYPE html`/`<html` tag), the Response body is replaced with a short placeholder like `(HTML page, 4213 chars, omitted)` instead of being dumped in full. This covers cases like a Cloudflare block page, a proxy error page, or a misrouted request hitting a web server instead of the API — these pages are long, add nothing useful for debugging the API call, and would otherwise eat into the body/message size caps below for no benefit. Request bodies are unaffected (they're never HTML in practice).

### Redaction

Header values for `x-secret` and `x-signature`, and any JSON body field named `jwt` or `client_secret`, are masked to their last 4 characters before logging (`RedactHeaders` / `RedactBody`), applied identically to both the Request and Response sides. Firebase project console access is a broader trust boundary than the backend's, so these values are never sent in full. Body redaction is best-effort JSON parsing — if the body isn't valid JSON, it's logged as-is (there's nothing structured to redact).

## Client-side errors (`ReportClientError`)

For errors that are caught locally and never involve the server — currently wired up for the Google/Apple login flows in `GoogleLoginService.cs` / `AppleLoginService.cs`:

- Both services' `SafeRunAsync` wrapper (the fire-and-forget safety net around every public `Link*`/`Login*`/`ForceLogin*`/`Unlink*` call) reports any exception that bubbles up, tagged with the operation name, e.g. `GoogleLoginService.LoginGoogle`.
- `GoogleLoginService.GetGoogleCredentials()` reports `GoogleSignIn.SignInException` (except `Canceled` — a user backing out of the sign-in sheet isn't a bug) and any other exception from the native SDK call, tagged `GoogleLoginService.GetGoogleCredentials`, with `isSilent`/`status` as extra context.
- `AppleLoginService.GetAppleCredentials()` reports a failure to parse the native bridge's JSON result, tagged `AppleLoginService.GetAppleCredentials`.

Call it like:
```csharp
FirebaseReporter.ReportClientError("SomeService.SomeOperation", ex,
    new Dictionary<string, string> { { "isSilent", isSilent.ToString() } });
```

`extra` values are NOT redacted (only length-capped) — never pass a raw token/secret through it.

### What's captured

- Source tag, `Application.platform`, exception type, exception message
- Optional `-- Context --` section with the `extra` key/value pairs passed in
- `-- Stack Trace --` section (capped — see "Size limits")

## Size limits

Crashlytics doesn't publish a hard limit for a non-fatal exception's message, but oversized messages (e.g. a Cloudflare block page dumped verbatim as `ResponseBody`, or a header carrying a large embedded JSON blob) were observed getting silently cut off in the dashboard — losing fields like `StatusCode` that were logically "below" the oversized field. To keep every report legible and complete on the important fields:

- The summary block (method/url/status/error code/error message for API errors; source/exception type for client errors) is built first and is always short, so it survives even if the rest of the message is trimmed.
- Each header value is capped at 300 chars; the whole header block (per side) is capped at 1200 chars, with a `(N more header(s) omitted)` marker if headers overflow it. The same 300-char cap applies to `ReportClientError`'s `extra` values.
- Each API body is capped at 1500 chars (after redaction, pretty-printed as indented JSON when it parses, otherwise left as-is).
- Exception messages are capped at 500 chars; stack traces at 2000 chars.
- The entire built message is hard-capped at 6000 chars as a final safety net (`MaxTotalMessageLength`) — if everything else maxes out, this trims from the tail (Response body/Exception for API errors, Stack Trace for client errors), which is the least critical part once the summary is already in.

## Logcat truncation vs. what actually reaches Crashlytics

`SendRequest()` logs the composed report locally via `LogManager.LogWarning()` (`Debug.LogWarning` under the hood) purely for on-device visibility. On Android, Unity's `Debug.Log` → Logcat bridge truncates a single message at roughly 1024 bytes — for any non-trivial API error (headers + body on both sides) this routinely cuts the printed line off mid-response, making it look like the response body is missing.

This truncation is a Logcat-only artifact. It does **not** affect what Crashlytics receives: `FirebaseReporter.ReportApiError()` (`FirebaseReporter.cs:70`) passes the same, full `message` string directly to `Crashlytics.LogException(...)`, which goes straight into the native Crashlytics SDK and never passes through `Debug.Log`. To confirm a response body was actually captured, check the Firebase console's Crashlytics non-fatals tab, not Logcat — or use the raw-body diagnostic line below for a quick local sanity check.

`SendRequest()` also logs a short standalone line right before the full report — `[ServerApiCall] raw response body for {method} {url} (status {code}, {N} chars): {body}` — so the raw response body can be sanity-checked from Logcat alone without depending on the (truncatable) combined dump reaching that far.

## Region detection

Region is derived from the device's system locale (`CultureInfo.CurrentCulture` → `RegionInfo.TwoLetterISORegionName`), **not** real IP-based geolocation. This is a best-effort approximation — it reflects the phone's locale/region setting, not its actual network location. True IP geolocation would require a server-side lookup and is out of scope for this client-only change. (API errors only — client errors don't include region.)

## Where to look

- `Assets/Unity/Script/Shared/FirebaseReporter.cs` — builds and sends both kinds of report.
- `Assets/Unity/Script/Shared/ServerApiCall.cs` — `SendRequest()` is the API-error hook point; `ShouldReportToCrashlytics()` is the production gate; `DefaultRequestTimeoutSeconds` / `DownloadRequestTimeoutSeconds` are the timeout constants.
- `Assets/Unity/Script/Shared/GoogleLoginService.cs`, `Assets/Unity/Script/Shared/AppleLoginService.cs` — client-error hook points for login/link.

No other API method (`Push`, `Pull`, `Register`, etc.) needed changes for `ReportApiError` — they all flow through `SendRequest()`/`SendPostJson()` already, so new endpoints get this coverage automatically. Any other client-side flow with a try/catch that currently only logs locally can adopt `ReportClientError()` the same way the login services do.
