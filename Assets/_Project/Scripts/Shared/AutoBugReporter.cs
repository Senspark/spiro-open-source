using System;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Spiro.Shared; // FirebaseReporter, AppConfig
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Bug/crash reporter used only from <c>LoadingSceneManager</c>'s catch blocks (boot is the one
/// place a failure here is unrecoverable enough to need a dedicated report).
///
/// Usage (from LoadingSceneManager only, no `using` needed — this class lives in the global namespace):
///   catch (Exception ex) { AutoBugReporter.ReportError("LoadingSceneManager.Boot", ex); }
///
/// Behavior: POST the error directly to the server (plain POST body, no auth headers/secret —
/// this endpoint is intentionally unauthenticated). If the server call fails, times out, or
/// doesn't report success, falls back to FirebaseReporter.ReportClientError.
///
/// See docs/auto_bug_report.md for the full design.
/// </summary>
public static class AutoBugReporter
{
    // Placeholder path — update once the backend route is finalized.
    private const string BugReportPath = "/api/bug-report";

    private const int RequestTimeoutSeconds = 15;

    /// <summary>
    /// Report an error caught in LoadingSceneManager's own try/catch, e.g.:
    ///   catch (Exception ex) { AutoBugReporter.ReportError("LoadingSceneManager.Boot", ex); }
    /// Fire-and-forget — does not rethrow, does not block the caller. Sends to the server first;
    /// if that doesn't succeed, falls back to Crashlytics.
    /// </summary>
    public static void ReportError(string source, Exception ex)
    {
        if (ex == null || !AppConfig.EnableAutoBugReporter) return;
        ReportAsync(source, ex).Forget();
    }

    private static async Task ReportAsync(string source, Exception ex)
    {
        try
        {
            LogManager.LogWarning($"[AutoBugReporter] Reporting error from '{source}': {ex.Message}");

            var reachedServer = await TryReportToServerAsync(source, ex);
            if (!reachedServer && ShouldReportToFirebase())
                ReportToFirebase(source, ex);
        }
        catch (Exception reportEx)
        {
            // Reporting itself must never throw or crash the app.
            LogManager.LogWarning($"[AutoBugReporter] Failed to report error: {reportEx.Message}");
        }
    }

    /// <summary>
    /// Plain POST, no headers/secret — matches the request from the user: "not need have header
    /// or secret or anything just send post request". Returns true only when the server replied
    /// HTTP 200 with a JSON body containing "data": { "success": true }.
    /// </summary>
    private static async Task<bool> TryReportToServerAsync(string source, Exception ex)
    {
        try
        {
            var payload = new
            {
                source,
                error = ex.Message,
                stackTrace = ex.StackTrace,
                platform = Application.platform.ToString(),
                deviceModel = SystemInfo.deviceModel,
                appVersion = Application.version,
                guestName = UserService.Instance?.GetGuestName(),
                timeUtc = DateTime.UtcNow.ToString("O"),
            };
            var baseUrl = GetBaseUrl();
            if (string.IsNullOrEmpty(baseUrl))
                return false;

            var bodyJson = JsonConvert.SerializeObject(payload);

            using var req = new UnityWebRequest(baseUrl + BugReportPath, "POST");
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(bodyJson));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = RequestTimeoutSeconds;

            var tcs = new TaskCompletionSource<bool>();
            req.SendWebRequest().completed += _ =>
            {
                var isNetworkError = req.result == UnityWebRequest.Result.ConnectionError ||
                                      req.result == UnityWebRequest.Result.DataProcessingError;
                if (isNetworkError || req.responseCode != 200)
                {
                    tcs.SetResult(false);
                    return;
                }

                try
                {
                    var responseText = req.downloadHandler?.text;
                    var success = !string.IsNullOrEmpty(responseText) &&
                                  JObject.Parse(responseText)["data"]?["success"]?.Value<bool>() == true;
                    tcs.SetResult(success);
                }
                catch
                {
                    tcs.SetResult(false);
                }
            };

            return await tcs.Task;
        }
        catch
        {
            // Network unreachable, serialization failure, etc. — treat as "did not reach server".
            return false;
        }
    }

    private static void ReportToFirebase(string source, Exception ex)
    {
        try
        {
            FirebaseReporter.ReportClientError(source, ex);
        }
        catch (Exception firebaseEx)
        {
            LogManager.LogWarning($"[AutoBugReporter] Firebase fallback failed: {firebaseEx.Message}");
        }
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private static string GetBaseUrl()
    {
        // Follow the "Change Server" cheat when one is active, so reports land on the same
        // server the app is actually talking to (see ServerApiCall.CheatServerUrl).
        var cheatUrl = ServerApiCall.CheatServerUrl;
        if (!string.IsNullOrEmpty(cheatUrl)) return cheatUrl;

        return !string.IsNullOrEmpty(AppSecrets.BugReportBaseUrl)
            ? AppSecrets.BugReportBaseUrl
            : AppSecrets.ServerBaseUrl;
    }

    /// <summary>
    /// Production-only gate for the Firebase fallback.
    /// </summary>
    private static bool ShouldReportToFirebase()
    {
        // A cheat-selected server is a dev server — same reasoning as the prod check below.
        if (!string.IsNullOrEmpty(ServerApiCall.CheatServerUrl)) return false;

        return AppConfig.IsProd && !string.IsNullOrEmpty(GetBaseUrl());
    }

    // Minimal fire-and-forget helper so this file doesn't need a UniTask dependency
    // just for a couple of async Task calls.
    private static async void Forget(this Task task)
    {
        try { await task; }
        catch (Exception ex) { LogManager.LogWarning($"[AutoBugReporter] Unhandled task error: {ex.Message}"); }
    }
}
