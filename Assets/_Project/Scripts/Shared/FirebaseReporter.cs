using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Firebase.Crashlytics;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>Diagnostic snapshot of a single failed HTTP call, for FirebaseReporter.ReportApiError.</summary>
    internal class ApiCallContext
    {
        public string Method;
        public string Url;
        public Dictionary<string, string> RequestHeaders;
        public string RequestBody;
        public DateTime RequestTimeUtc;
        public DateTime ResponseTimeUtc;
        public int? StatusCode; // null = network-level failure, no HTTP response received
        public Dictionary<string, string> ResponseHeaders;
        public string ResponseBody;
        public Exception Exception; // underlying network exception, if any
    }

    /// <summary>Wraps a formatted API failure dump so Crashlytics shows it as a distinct issue with a real stack trace when one exists.</summary>
    internal class ApiCallException : Exception
    {
        public ApiCallException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>Wraps a formatted client-side failure (e.g. Google/Apple sign-in) so Crashlytics groups it separately from API failures.</summary>
    internal class ClientErrorException : Exception
    {
        public ClientErrorException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Reports errors to Firebase Crashlytics with structured, size-bounded context:
    /// - <see cref="ReportApiError"/>: failed HTTP calls (network errors or non-2xx responses),
    ///   called from ServerApiCall.SendRequest().
    /// - <see cref="ReportClientError"/>: client-only errors caught locally (e.g. a Google/Apple
    ///   sign-in exception) that never reach the server, so ReportApiError's HTTP-failure path
    ///   wouldn't otherwise see them.
    /// See docs/firebase_error_reporting.md for what's captured and why.
    /// </summary>
    internal static class FirebaseReporter
    {
        private static readonly string[] SensitiveHeaderKeys = { "x-secret", "x-signature" };
        private static readonly string[] SensitiveBodyFields = { "jwt", "client_secret" };
        private const int MaxHeaderValueLength = 300;
        private const int MaxHeaderBlockLength = 1200;
        private const int MaxBodyLength = 1500;
        private const int MaxExceptionMessageLength = 500;
        private const int MaxStackTraceLength = 2000;

        // Crashlytics doesn't publish a hard limit for a non-fatal exception's message, but
        // oversized messages (e.g. a Cloudflare block page dumped verbatim as ResponseBody)
        // get silently cut off in the dashboard. Cap the whole report well under that so the
        // summary line (method/url/status/duration, or source/exception type) at the top
        // always survives intact.
        private const int MaxTotalMessageLength = 6000;

        public static void ReportApiError(ApiCallContext ctx)
        {
            try
            {
                var message = BuildApiErrorMessage(ctx);
                LogManager.LogWarning($"[FirebaseReporter] Sending API error to Crashlytics:\n{message}");
                Crashlytics.LogException(new ApiCallException(message, ctx.Exception));
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[FirebaseReporter] Failed to report API error: {ex.Message}");
            }
        }

        /// <summary>
        /// Reports a client-side error caught locally (not an HTTP failure) — e.g. a native
        /// Google/Apple sign-in exception during login/link. <paramref name="extra"/> is
        /// optional free-form context (attempt number, isSilent, etc.); its values get the
        /// same length cap as header values but are NOT redacted, so don't pass raw
        /// tokens/secrets in it.
        /// </summary>
        public static void ReportClientError(string source, Exception ex, Dictionary<string, string> extra = null)
        {
            if (ex == null) return;
            try
            {
                var message = BuildClientErrorMessage(source, ex, extra);
                LogManager.LogWarning($"[FirebaseReporter] Sending client error to Crashlytics:\n{message}");
                Crashlytics.LogException(new ClientErrorException(message, ex));
            }
            catch (Exception reportEx)
            {
                LogManager.LogWarning($"[FirebaseReporter] Failed to report client error: {reportEx.Message}");
            }
        }

        private static string BuildApiErrorMessage(ApiCallContext ctx)
        {
            // Summary block first and kept short — this is the part that must never be
            // pushed out by a large body/header dump, so it always shows even if the
            // dashboard truncates the rest of the message.
            var sb = new StringBuilder();
            sb.AppendLine("API request failed");
            sb.AppendLine($"Method: {ctx.Method}");
            sb.AppendLine($"Url: {ctx.Url}");
            sb.AppendLine($"StatusCode: {(ctx.StatusCode.HasValue ? ctx.StatusCode.Value.ToString() : "N/A (network error)")}");
            sb.AppendLine($"DurationMs: {(ctx.ResponseTimeUtc - ctx.RequestTimeUtc).TotalMilliseconds:F0}");
            sb.AppendLine($"Region: {GetDeviceRegion()}");
            sb.AppendLine($"RequestTime: {ctx.RequestTimeUtc:O}");
            sb.AppendLine($"ResponseTime: {ctx.ResponseTimeUtc:O}");

            // Short, capped error summary pulled up next to StatusCode — the server's
            // { error: { code, message } } shape (if any) or the network exception's message.
            // Kept here, above the raw dumps, so it survives even if MaxTotalMessageLength
            // ends up trimming the Request/Response sections below.
            var (errorCode, errorMessage) = ExtractErrorInfo(ctx.ResponseBody);
            sb.AppendLine($"ErrorCode: {errorCode ?? "N/A"}");
            sb.AppendLine($"ErrorMessage: {TruncateTo(errorMessage ?? ctx.Exception?.Message, MaxHeaderValueLength) ?? "N/A"}");

            sb.AppendLine();
            sb.AppendLine("-- Request --");
            sb.Append("Headers:\n").Append(FormatHeaders(RedactHeaders(ctx.RequestHeaders)));
            sb.Append("Body:\n").Append(Indent(TruncateTo(FormatBody(RedactBody(ctx.RequestBody)), MaxBodyLength))).AppendLine();

            sb.AppendLine();
            sb.AppendLine("-- Response --");
            sb.Append("Headers:\n").Append(FormatHeaders(RedactHeaders(ctx.ResponseHeaders)));
            var responseBodyText = IsHtmlBody(ctx.ResponseBody, ctx.ResponseHeaders)
                ? $"(HTML page, {ctx.ResponseBody.Length} chars, omitted)"
                : TruncateTo(FormatBody(RedactBody(ctx.ResponseBody)), MaxBodyLength);
            sb.Append("Body:\n").Append(Indent(responseBodyText)).AppendLine();

            if (ctx.Exception != null)
            {
                sb.AppendLine();
                sb.AppendLine("-- Exception --");
                sb.AppendLine(TruncateTo(ctx.Exception.Message, MaxExceptionMessageLength));
            }

            return TruncateTo(sb.ToString(), MaxTotalMessageLength);
        }

        private static string BuildClientErrorMessage(string source, Exception ex, Dictionary<string, string> extra)
        {
            // Same "short summary first" principle as BuildApiErrorMessage — source and
            // exception type/message always survive even if the stack trace gets trimmed.
            var sb = new StringBuilder();
            sb.AppendLine("Client-side error");
            sb.AppendLine($"Source: {source}");
            sb.AppendLine($"Platform: {Application.platform}");
            sb.AppendLine($"ExceptionType: {ex.GetType().FullName}");
            sb.AppendLine($"Message: {TruncateTo(ex.Message, MaxExceptionMessageLength)}");

            if (extra != null && extra.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("-- Context --");
                foreach (var kv in extra)
                    sb.AppendLine($"  {kv.Key}: {TruncateTo(kv.Value, MaxHeaderValueLength)}");
            }

            if (!string.IsNullOrEmpty(ex.StackTrace))
            {
                sb.AppendLine();
                sb.AppendLine("-- Stack Trace --");
                sb.AppendLine(TruncateTo(ex.StackTrace, MaxStackTraceLength));
            }

            return TruncateTo(sb.ToString(), MaxTotalMessageLength);
        }

        private static Dictionary<string, string> RedactHeaders(Dictionary<string, string> headers)
        {
            if (headers == null) return null;
            var result = new Dictionary<string, string>(headers.Count);
            foreach (var kv in headers)
            {
                var isSensitive = false;
                foreach (var key in SensitiveHeaderKeys)
                    if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) { isSensitive = true; break; }
                result[kv.Key] = isSensitive ? Mask(kv.Value) : kv.Value;
            }
            return result;
        }

        /// <summary>Best-effort pull of the server's { error: { code, message } } shape (see
        /// ServerApiCall's ParseResponseWithStatus) for the summary line. Returns (null, null)
        /// when the body isn't JSON or has no "error" object — never throws.</summary>
        private static (string code, string message) ExtractErrorInfo(string responseBody)
        {
            if (string.IsNullOrEmpty(responseBody)) return (null, null);
            try
            {
                var error = JToken.Parse(responseBody)["error"];
                return (error?["code"]?.Value<string>(), error?["message"]?.Value<string>());
            }
            catch
            {
                return (null, null);
            }
        }

        /// <summary>True if the response looks like an HTML page (e.g. a Cloudflare block page or
        /// proxy error page) rather than the API's expected JSON — checked via Content-Type header
        /// first, falling back to sniffing the body's leading tag. Used to avoid dumping the whole
        /// page into the report, since it's usually long and never useful for debugging the API call.</summary>
        private static bool IsHtmlBody(string body, Dictionary<string, string> headers)
        {
            if (headers != null)
            {
                foreach (var kv in headers)
                {
                    if (string.Equals(kv.Key, "Content-Type", StringComparison.OrdinalIgnoreCase) &&
                        kv.Value != null && kv.Value.IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }

            if (string.IsNullOrEmpty(body)) return false;
            var trimmed = body.TrimStart();
            return trimmed.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
        }

        private static string RedactBody(string body)
        {
            if (string.IsNullOrEmpty(body)) return body;
            try
            {
                var token = JToken.Parse(body);
                RedactJsonRecursive(token);
                return token.ToString(Newtonsoft.Json.Formatting.None);
            }
            catch
            {
                // Not JSON (or unexpected shape) — nothing structured to redact, return as-is.
                return body;
            }
        }

        private static void RedactJsonRecursive(JToken token)
        {
            if (token is JObject obj)
            {
                foreach (var prop in obj.Properties())
                {
                    var isSensitive = false;
                    foreach (var key in SensitiveBodyFields)
                        if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase)) { isSensitive = true; break; }

                    if (isSensitive && prop.Value.Type == JTokenType.String)
                        prop.Value = Mask(prop.Value.Value<string>());
                    else
                        RedactJsonRecursive(prop.Value);
                }
            }
            else if (token is JArray arr)
            {
                foreach (var item in arr)
                    RedactJsonRecursive(item);
            }
        }

        private static string Mask(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            const int keep = 4;
            return value.Length <= keep ? "***" : $"***{value.Substring(value.Length - keep)}";
        }

        /// <summary>One header per line, indented, each value capped so a single oversized
        /// header (e.g. Cloudflare's nested `report-to` JSON) can't dominate the report.</summary>
        private static string FormatHeaders(Dictionary<string, string> headers)
        {
            if (headers == null || headers.Count == 0) return "  (none)\n";
            var sb = new StringBuilder();
            var omitted = 0;
            foreach (var kv in headers)
            {
                var line = $"  {kv.Key}: {TruncateTo(kv.Value, MaxHeaderValueLength)}\n";
                if (sb.Length + line.Length > MaxHeaderBlockLength) { omitted++; continue; }
                sb.Append(line);
            }
            if (omitted > 0) sb.Append($"  …({omitted} more header(s) omitted)\n");
            return sb.ToString();
        }

        /// <summary>Pretty-prints JSON bodies (indented) for readability; non-JSON bodies pass through as-is.</summary>
        private static string FormatBody(string body)
        {
            if (string.IsNullOrEmpty(body)) return "(empty)";
            try
            {
                var token = JToken.Parse(body);
                return token.ToString(Newtonsoft.Json.Formatting.Indented);
            }
            catch
            {
                return body;
            }
        }

        private static string Indent(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (var i = 0; i < lines.Length; i++)
                lines[i] = "  " + lines[i];
            return string.Join("\n", lines);
        }

        private static string TruncateTo(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value)) return value;
            return value.Length <= maxLength ? value : value.Substring(0, maxLength) + "…(truncated)";
        }

        /// <summary>Best-effort region from the device's system locale. Not real IP geolocation.</summary>
        private static string GetDeviceRegion()
        {
            try
            {
                var culture = CultureInfo.CurrentCulture;
                return !culture.IsNeutralCulture
                    ? new RegionInfo(culture.Name).TwoLetterISORegionName
                    : culture.Name;
            }
            catch
            {
                return "unknown";
            }
        }
    }
}
