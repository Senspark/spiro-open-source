using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Spiro.Shop;
using Spiro.NewsFeed;
using UnityEngine;
using UnityEngine.Networking;

namespace Spiro.Shared
{
    // ══════════════════════════════════════════════════════════════════════════════
    // Error codes  (mirrors ERROR_CODES in ServerApiCall.ts)
    // ══════════════════════════════════════════════════════════════════════════════
    public static class ErrorCodes
    {
        public const string GoogleAccountAlreadyLinked = "GOOGLE_ACCOUNT_ALREADY_LINKED";
        public const string Kick                       = "KICK";
        public const string NotAuthenticated           = "NOT_AUTHENTICATED";
        public const string InvalidResponse            = "INVALID_RESPONSE";
        public const string ClientError                = "CLIENT_ERROR";
        public const string AuthError                  = "AUTH_ERROR";
        public const string ServerError                = "SERVER_ERROR";
        public const string UnknownError               = "UNKNOWN_ERROR";
        public const string RegistrationFailed         = "REGISTRATION_FAILED";
        public const string RegistrationError          = "REGISTRATION_ERROR";
        public const string ApiReadError               = "API_READ_ERROR";
        public const string ApiWriteError              = "API_WRITE_ERROR";
        public const string ApiDownloadError           = "API_DOWNLOAD_ERROR";
        public const string ApiAudioConfigError        = "API_AUDIO_CONFIG_ERROR";
        public const string LinkGoogleError            = "LINK_GOOGLE_ERROR";
        public const string ForceLinkGoogleError       = "FORCE_LINK_GOOGLE_ERROR";
        public const string UsernameExists             = "USERNAME_EXISTS";
        public const string InvalidRequestData         = "INVALID_REQUEST_DATA";
        public const string NoInternetConnection       = "NO_INTERNET_CONNECTION";
        public const string AppleAccountAlreadyLinked  = "APPLE_ACCOUNT_ALREADY_LINKED";
        public const string LinkAppleError             = "LINK_APPLE_ERROR";
        public const string ForceLinkAppleError        = "FORCE_LINK_APPLE_ERROR";
        public const string AppleNotSupportedOnPlatform        = "APPLE_NOT_SUPPORTED_ON_PLATFORM";
        public const string AppleForceLoginNoCachedCredentials = "APPLE_FORCE_LOGIN_NO_CACHED_CREDENTIALS";
    }

    // ══════════════════════════════════════════════════════════════════════════════
    // Shared response types
    // ══════════════════════════════════════════════════════════════════════════════

    /// <summary>Generic API response wrapper. Mirrors ApiResponse&lt;T&gt; in TypeScript.</summary>
    public class ApiResponse<T>
    {
        public bool     Success { get; set; }
        public T        Data    { get; set; }
        public ApiError Error   { get; set; }

        public static ApiResponse<T> Ok(T data)
            => new ApiResponse<T> { Success = true, Data = data };

        public static ApiResponse<T> Fail(string code, string message)
            => new ApiResponse<T> { Success = false, Error = new ApiError { Code = code, Message = message } };
    }

    public class ApiError
    {
        public string Code    { get; set; }
        public string Message { get; set; }
    }

    /// <summary>Mirrors RegisterResult in TypeScript.</summary>
    public class RegisterResult
    {
        [JsonProperty("guest_name")]    public string GuestName    { get; set; }
        [JsonProperty("client_secret")] public string ClientSecret { get; set; }
        [JsonProperty("created_at")]    public string CreatedAt    { get; set; }
    }

    /// <summary>Mirrors GoogleCredentialsResult in TypeScript.</summary>
    public class GoogleCredentialsResult
    {
        [JsonProperty("guest_name")]    public string GuestName    { get; set; }
        [JsonProperty("client_secret")] public string ClientSecret { get; set; }
        [JsonProperty("user_name")]     public string UserName     { get; set; }
        [JsonProperty("code")]          public string Code         { get; set; }
    }

    /// <summary>Mirrors GoogleMessageResult in TypeScript.</summary>
    public class GoogleMessageResult
    {
        [JsonProperty("message")] public string Message { get; set; }
    }

    /// <summary>
    /// Apple's analog of GoogleCredentialsResult. Kept as a separate type rather than
    /// reusing GoogleCredentialsResult since the two are independent server contracts
    /// that currently happen to look alike.
    /// </summary>
    public class AppleCredentialsResult
    {
        [JsonProperty("guest_name")]    public string GuestName    { get; set; }
        [JsonProperty("client_secret")] public string ClientSecret { get; set; }
        [JsonProperty("user_name")]     public string UserName     { get; set; }
        [JsonProperty("code")]          public string Code         { get; set; }
    }

    public class AppleMessageResult
    {
        [JsonProperty("message")] public string Message { get; set; }
    }

    /// <summary>Server response body for the change_name endpoint.</summary>
    public class ChangeNameResult
    {
        [JsonProperty("success")] public bool Success { get; set; }
    }

    /// <summary>Server response body for the is_ready_test endpoint (see Cheat/TesterHelper.cs).</summary>
    public class IsReadyTestResult
    {
        [JsonProperty("ready")] public bool Ready { get; set; }
    }

    /// <summary>
    /// Server response body for the pre_register/claim endpoint.
    /// Success == true only the first time this call grants the reward (eligible
    /// account, not yet claimed); false means nothing to grant (ineligible account
    /// created on/after release, or already claimed by a previous call).
    /// </summary>
    public class PreRegistrationClaimResult
    {
        [JsonProperty("success")] public bool Success { get; set; }
    }

    /// <summary>
    /// Response body for POST /api/community/friend_profile — another user's public
    /// profile plus the follow relationship between them and the current user.
    /// </summary>
    public class UserProfileResult
    {
        [JsonProperty("user_name")]      public string UserName      { get; set; }
        [JsonProperty("guest_name")]     public string GuestName     { get; set; }
        [JsonProperty("avatar")]         public string Avatar        { get; set; }     
        [JsonProperty("following")]      public int    Following     { get; set; }
        [JsonProperty("follower")]       public int    Follower      { get; set; }
        [JsonProperty("session")]        public int    Session       { get; set; }   
        [JsonProperty("mutual_friends")] public int    MutualFriends { get; set; }
        [JsonProperty("is_following")]   public bool   IsFollowing   { get; set; }
        [JsonProperty("is_follow_me")]   public bool   IsFollowMe    { get; set; }
        /// <summary>True when this user has an active subscription benefit (drives the profile VIP badge). False when not sent.</summary>
        [JsonProperty("have_benefit")]   public bool   HaveBenefit   { get; set; }
        /// <summary>Public stats block. Null when the endpoint doesn't send it (e.g. follow_data list entries).</summary>
        [JsonProperty("overview")]       public UserProfileOverview Overview { get; set; }
        /// <summary>
        /// Public achievements (same shape as user_achievement). Only type / count / progress / date
        /// (rewards) and type / maxCount / date (personal bests) are sent — see ViewedAchievements
        /// for the defaults filled in. Null when the endpoint doesn't send it.
        /// </summary>
        [JsonProperty("achievement")]    public ServerAchievementData Achievement { get; set; }
        /// <summary>
        /// Zen Point earned per day over the last 7 UTC days, oldest first, today last (always 7
        /// entries from the server). Null when the endpoint doesn't send it (e.g. follow_data list entries).
        /// </summary>
        [JsonProperty("weekly_progress")] public List<DailyZenPoint> WeeklyProgress { get; set; }
    }

    /// <summary>One day of "weekly_progress": <see cref="Date"/> is "YYYY-MM-DD" in UTC.</summary>
    public class DailyZenPoint
    {
        [JsonProperty("date")]      public string Date     { get; set; }
        [JsonProperty("zen_point")] public int    ZenPoint { get; set; }
    }

    /// <summary>Response body for POST /api/community/my_daily_zenpoint.</summary>
    public class MyDailyZenpointResult
    {
        [JsonProperty("weekly_progress")] public List<DailyZenPoint> WeeklyProgress { get; set; }
    }

    /// <summary>The "overview" stats block of <see cref="UserProfileResult"/>.</summary>
    public class UserProfileOverview
    {
        [JsonProperty("streak")]         public int Streak        { get; set; }
        [JsonProperty("zen_point")]      public int ZenPoint      { get; set; }
        [JsonProperty("star_core")]      public int StarCore      { get; set; }
        [JsonProperty("total_playtime")] public int TotalPlaytime { get; set; }
    }

    /// <summary>
    /// One suggested user from POST /api/community/find_friend.
    /// TODO(backend): confirm is_follow_me semantics vs is_following (value was cut off in the
    /// API doc screenshot) and whether guest_name is always present or only for guest accounts
    /// (drives the UI name fallback).
    /// </summary>
    public class FindFriendUser
    {
        [JsonProperty("user_name")]      public string UserName      { get; set; }
        [JsonProperty("guest_name")]     public string GuestName     { get; set; }
        [JsonProperty("mutual_friends")] public int    MutualFriends { get; set; }
        [JsonProperty("is_following")]   public bool   IsFollowing   { get; set; }
        [JsonProperty("is_follow_me")]   public bool   IsFollowMe    { get; set; }
        [JsonProperty("avatar")]         public string Avatar        { get; set; }     
    }

    /// <summary>
    /// Response body for POST /api/community/find_friend. Up to FindFriendMaxUsers entries, in
    /// server ranking order — no pagination, and callers must render Users as-is (never re-sort):
    /// the server owns the ranking and may change it without a client update.
    /// Users may be empty when there is nobody left to suggest.
    /// </summary>
    public class FindFriendResult
    {
        /// <summary>Server-side cap on suggestions per call. Informational only — not enforced here.</summary>
        public const int FindFriendMaxUsers = 50;

        [JsonProperty("users")] public List<FindFriendUser> Users { get; set; } = new List<FindFriendUser>();

        /// <summary>
        /// Total number of matching users the server reports for POST /api/community/search, used for
        /// the result-header count. It can exceed <see cref="Users"/>.Count (Users is a single page),
        /// so the header must show this, not the rendered list length. Absent (0) for find_friend
        /// suggestions, which don't display a count.
        /// </summary>
        [JsonProperty("max_user")] public int MaxUser { get; set; }

        /// <summary>True when the server has more search pages beyond this one; pass
        /// <see cref="NextCursor"/> to the next SearchCommunity call to fetch them. (POST /api/community/search.)</summary>
        [JsonProperty("has_more")] public bool HasMore { get; set; }

        /// <summary>Cursor for the next search page, or null when <see cref="HasMore"/> is false.</summary>
        [JsonProperty("next_cursor")] public string NextCursor { get; set; }
    }

    /// <summary>Which follow endpoint to hit: Follow → add_friend, Unfollow → remove_friend.</summary>
    public enum FollowAction
    {
        Follow,
        Unfollow
    }

    /// <summary>
    /// Request body for POST /api/community/follow_data. With MyProfile = true the server uses the
    /// caller from the signed headers and ignores TargetGuestName. Cursors are opaque server
    /// strings: pass null for the first page, or a next_*_cursor from a previous FollowDataResult
    /// to load the following page of that list. Each cursor pages its own list independently.
    /// </summary>
    public class FollowDataRequest
    {
        [JsonProperty("my_profile")]        public bool   MyProfile       { get; set; }
        [JsonProperty("target_guest_name")] public string TargetGuestName { get; set; }
        [JsonProperty("following_cursor")]  public string FollowingCursor { get; set; }
        [JsonProperty("follower_cursor")]   public string FollowerCursor  { get; set; }
    }

    /// <summary>
    /// Response body for POST /api/community/follow_data — one page of each of the target's
    /// following and follower lists. Entries share the friend_profile shape (UserProfileResult;
    /// fields the endpoint does not send stay at their defaults). NextFollowingCursor /
    /// NextFollowerCursor are opaque and null once the matching HasMore* is false; feed them back
    /// into FollowDataRequest as-is. GetFollowData normalises both lists to non-null.
    /// </summary>
    public class FollowDataResult
    {
        [JsonProperty("following")]             public List<UserProfileResult> Following          { get; set; } = new List<UserProfileResult>();
        [JsonProperty("follower")]              public List<UserProfileResult> Follower           { get; set; } = new List<UserProfileResult>();
        [JsonProperty("following_total")]       public int    FollowingTotal      { get; set; }
        [JsonProperty("follower_total")]        public int    FollowerTotal       { get; set; }
        [JsonProperty("has_more_following")]    public bool   HasMoreFollowing    { get; set; }
        [JsonProperty("has_more_follower")]     public bool   HasMoreFollower     { get; set; }
        [JsonProperty("next_following_cursor")] public string NextFollowingCursor { get; set; }
        [JsonProperty("next_follower_cursor")]  public string NextFollowerCursor  { get; set; }
    }

    /// <summary>
    /// Response body for POST /api/community/add_friend and remove_friend. IsFollowing only
    /// echoes the action that was sent (add → true, remove → false); it is NOT re-read from the
    /// database, so treat it as "request succeeded", never as the latest server truth.
    /// </summary>
    public class FollowResult
    {
        [JsonProperty("is_following")] public bool IsFollowing { get; set; }
    }

    /// <summary>
    /// Response body for POST /api/community/dismiss_suggestion. IsDismissed is true once the
    /// server has removed the target from the current user's friend suggestions.
    /// </summary>
    public class DismissSuggestionResult
    {
        [JsonProperty("is_dismissed")] public bool IsDismissed { get; set; }
    }

    /// <summary>Response body for POST /api/community/friend_count — the current user's friend total,
    /// used to drive the CommunityBuilder reward (see AchievementManager.UpdateCommunityBuilderFromServerAsync).</summary>
    public class FriendCountResult
    {
        [JsonProperty("friend_count")] public int FriendCount { get; set; }
    }

    /// <summary>Response body for POST /api/community/like_count — the current user's like total,
    /// used to drive the OceanResonance reward (see AchievementManager.UpdateOceanResonanceFromServerAsync).</summary>
    public class LikeCountResult
    {
        [JsonProperty("like_count")] public int LikeCount { get; set; }
    }

    /// <summary>Response body for /api/iap/verify_subscription and /api/iap/subscription_status.</summary>
    public class SubscriptionStatusResult
    {
        /// <summary>True if EITHER of the user's subscription plans (monthly or yearly) is currently active.</summary>
        [JsonProperty("isSubscribed")]     public bool   IsSubscribed    { get; set; }
        [JsonProperty("status")]           public string Status          { get; set; }
        [JsonProperty("expiry_time")]      public string ExpiryTime      { get; set; }
        /// <summary>Which product id (ShopIAPManager.MonthlySubsPack / YearlySubsPack) is the active plan, when IsSubscribed is true. Null/empty if none.</summary>
        [JsonProperty("active_product_id")] public string ActiveProductId { get; set; }
    }

    /// <summary>Mirrors AudioConfig in TypeScript.</summary>
    public class AudioConfig
    {
        [JsonProperty("id")]           public int     Id          { get; set; }
        [JsonProperty("key")]          public string  Key         { get; set; }
        [JsonProperty("display_name")] public string  DisplayName { get; set; }
        [JsonProperty("mode")]           public string  Mode          { get; set; }
        [JsonProperty("secondary_mode")] public string  SecondaryMode { get; set; }
        [JsonProperty("duration")]     public float?  Duration    { get; set; }
        [JsonProperty("size")]         public string  Size        { get; set; }
        [JsonProperty("tempo")]        public int?    Tempo       { get; set; }
    }

    public enum AudioMode
    {
        Relax,
        Focus,
        Calm,
        Move,
        Sleep,
        Sport,
        Manual,
    }

    // ══════════════════════════════════════════════════════════════════════════════
    // ServerApiCall
    // ══════════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Central HTTP client for all server communication.
    ///
    /// Mirrors ServerApiCall.ts exactly:
    ///   Initialize()      ← initialize()
    ///   Register()        ← register()
    ///   Health()          ← health()
    ///   Login()           ← login()
    ///   CheckSession()    ← checkSession()
    ///   Push&lt;T&gt;()         ← push&lt;T&gt;()
    ///   Pull&lt;T&gt;()         ← pull&lt;T&gt;()
    ///   ChangeName()      ← changeName()
    ///   Leaderboard&lt;T&gt;() ← leaderboard&lt;T&gt;()
    ///   DownloadAudio()   ← downloadAudio()
    ///   GetAudioConfig()  ← getAudioConfig()
    ///   GoogleApi&lt;T&gt;()   ← googleApi&lt;T&gt;()
    ///
    /// Requires:
    ///   • com.unity.nuget.newtonsoft-json  (Package Manager)
    ///   • UserService singleton on the same persistent GameObject or accessible scene
    /// </summary>
    public class ServerApiCall
    {
        public static ServerApiCall Instance { get; private set; }

        // ── Config ─────────────────────────────────────────────────────────────────
        [Header("Server Configuration")]
        [Tooltip("Resolved from AppSecrets (Resources/AppSecrets.json) or a cheat override.")]
        public string BaseUrl;

        private const string LocalTestDeviceId   = "editor";
        private const string StorageKeyDeviceInfo = "device-info";

        // ── Request timeouts (seconds) ──────────────────────────────────────────────
        private const int DefaultRequestTimeoutSeconds  = 20;
        private const int DownloadRequestTimeoutSeconds = 60; // audio downloads can legitimately take longer
        private const int ProbeRequestTimeoutSeconds    = 6;  // reachability check of a hand-typed URL

        private static string RegisterSecret => AppSecrets.RegisterSecret;

        // ── Runtime state ──────────────────────────────────────────────────────────
        private string     _deviceId;
        private string     _deviceName;   // mirrors deviceName in TypeScript (brand + model)
        private Task<bool> _loginTask;
        private Task<ApiResponse<RegisterResult>> _registerTask;

        /// <summary>Serialises add_friend / remove_friend per target (see FollowUser).</summary>
        private FollowRequestCoordinator _followCoordinator;

        private UserService UserSvc => UserService.Instance;

        // ── Lifecycle ──────────────────────────────────────────────────────────────

        // True only when the last push_playtime_v2 attempt failed and its minutes are still
        // unsynced (kept in PlaytimeSaveData.pendingPlaytimeDelta). Gates the PendingSyncCoordinator
        // flush so it only retries a real, known-failed delta.
        private bool _hasPendingPlaytimePush;

        public ServerApiCall()
        {
            Instance = this;
            PendingSyncCoordinator.Register(() => _hasPendingPlaytimePush ? (Task)PushPlaytimeDeltaAsync(0f) : Task.CompletedTask);
        }

        public async UniTask InitAsync()
        {
            BaseUrl = DefaultBaseUrl;

            // A URL saved by the "Change Server" cheat wins over the built-in one, but only if it
            // still answers /api/health. Probing it once here (before any real call is made) means
            // a server that has since gone away can never brick the app: the override is dropped
            // and this launch continues on the built-in URL exactly like a normal build.
            var cheatUrl = CheatServerUrl;
            if (!string.IsNullOrEmpty(cheatUrl))
            {
                if (await ProbeServerAsync(cheatUrl))
                {
                    BaseUrl = cheatUrl;
                    LogManager.Log($"[ServerApiCall] Using cheat server URL {cheatUrl}");
                }
                else
                {
                    LogManager.LogWarning(
                        $"[ServerApiCall] Cheat server URL {cheatUrl} is unreachable — clearing it " +
                        $"and falling back to {BaseUrl}.");
                    ClearCheatServerUrl();
                }
            }

            _deviceName = InitializeDeviceName();

            await Initialize();
        }

        // ── Cheat server-URL override ("Change Server", Admin cheat group) ─────────

        /// <summary>The URL this build ships with (from AppSecrets.json), ignoring any cheat override.</summary>
        public static string DefaultBaseUrl =>
            AppConfig.UseServerTest && !string.IsNullOrEmpty(AppSecrets.ServerTestBaseUrl)
                ? AppSecrets.ServerTestBaseUrl
                : AppSecrets.ServerBaseUrl;

        /// <summary>
        /// Base URL used only for GET /audio/{hash} (audio file downloads). Configured via
        /// <c>audioCdnBaseUrl</c> in <c>Resources/AppSecrets.json</c>.
        /// </summary>
        public static string AudioDownloadBaseUrl => AppSecrets.AudioCdnBaseUrl;

        private static bool HasBaseUrl(string url) => !string.IsNullOrEmpty(url);

        /// <summary>
        /// Friendly label for the server actually in use right now (<see cref="Instance"/>'s live
        /// <see cref="BaseUrl"/>, falling back to <see cref="DefaultBaseUrl"/> before the singleton
        /// exists) — for read-only display, e.g. the "Current Server" DEV cheat row.
        /// </summary>
        public static string CurrentServerDisplayName =>
            DescribeServerUrl(Instance != null ? Instance.BaseUrl : DefaultBaseUrl);

        private static string DescribeServerUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return "Not Configured (Offline)";
            if (!string.IsNullOrEmpty(AppSecrets.ServerBaseUrl) && url == AppSecrets.ServerBaseUrl) return "Production Server";
            if (!string.IsNullOrEmpty(AppSecrets.ServerTestBaseUrl) && url == AppSecrets.ServerTestBaseUrl) return "Test Server";
            return url;
        }

        /// <summary>
        /// Persisted cheat override, or null when there is none. Cleared by any sign-out wipe
        /// (SaveManager.DeleteAll) as well as by a failed startup probe, so the app falls back to
        /// <see cref="DefaultBaseUrl"/> in both cases.
        /// </summary>
        public static string CheatServerUrl
        {
            get
            {
                var url = SaveManager.Get<ServerSaveData>().cheatBaseUrl;
                return string.IsNullOrEmpty(url) ? null : url;
            }
        }

        /// <summary>
        /// Persists <paramref name="url"/> as the server to use from now on and switches the live
        /// <see cref="BaseUrl"/> over immediately, so the sign-in that follows already talks to it.
        /// Caller is responsible for having verified reachability first (see
        /// <see cref="ProbeServerAsync"/>) and must call this AFTER any SaveManager.DeleteAll(),
        /// which would otherwise wipe what was just written.
        /// </summary>
        public static void SetCheatServerUrl(string url)
        {
            var data = SaveManager.Get<ServerSaveData>();
            data.cheatBaseUrl = url;
            SaveManager.Save(data);
            SaveManager.Flush();

            if (Instance != null) Instance.BaseUrl = url;
            LogManager.Log($"[ServerApiCall] Cheat server URL set to {url}");
        }

        /// <summary>
        /// Drops the cheat override and switches the live <see cref="BaseUrl"/> back to
        /// <see cref="DefaultBaseUrl"/> immediately, so callers don't have to wait for the next
        /// app launch (SetCheatServerUrl mirrors this by setting BaseUrl live on the way in).
        /// </summary>
        public static void ClearCheatServerUrl()
        {
            var data = SaveManager.Get<ServerSaveData>();
            if (!string.IsNullOrEmpty(data.cheatBaseUrl))
            {
                data.cheatBaseUrl = null;
                SaveManager.Save(data);
                SaveManager.Flush();
            }

            if (Instance != null) Instance.BaseUrl = DefaultBaseUrl;
        }

        /// <summary>
        /// Validates a hand-typed server URL and returns it in the canonical form stored in
        /// <see cref="ServerSaveData.cheatBaseUrl"/> (no trailing slash, no path/query), or null
        /// when it isn't a usable http/https URL. A missing scheme is assumed to be http, since
        /// dev servers are typically typed as "localhost:8333".
        /// </summary>
        public static string NormalizeServerUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;

            var text = raw.Trim();
            if (!text.Contains("://")) text = "http://" + text;

            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
            if (string.IsNullOrEmpty(uri.Host)) return null;

            return uri.GetLeftPart(UriPartial.Authority);
        }

        /// <summary>
        /// True when <paramref name="baseUrl"/> answers GET {baseUrl}/api/health with 200 or 304.
        /// 304 is accepted alongside 200 because a caching layer (CDN/proxy) in front of the API can
        /// legitimately answer a conditional GET with "not modified" — that still means the server is
        /// up and the endpoint exists, just that it skipped resending a body.
        /// Deliberately does NOT go through <see cref="SendRequest"/>: probing a URL that may well
        /// be wrong is an expected failure, not something to report to Crashlytics.
        /// </summary>
        public static Task<bool> ProbeServerAsync(string baseUrl, int timeoutSeconds = ProbeRequestTimeoutSeconds)
        {
            var tcs = new TaskCompletionSource<bool>();

            UnityWebRequest req = null;
            try
            {
                req = UnityWebRequest.Get($"{baseUrl}/api/health");
                req.timeout = timeoutSeconds;
                req.SendWebRequest().completed += _ =>
                {
                    var ok = req.result == UnityWebRequest.Result.Success &&
                             (req.responseCode == 200 || req.responseCode == 304);
                    LogManager.Log($"[ServerApiCall] Health probe {req.url} → result={req.result} " +
                                   $"status={req.responseCode} reachable={ok}");
                    req.Dispose();
                    tcs.SetResult(ok);
                };
            }
            catch (Exception ex)
            {
                // A URL that UnityWebRequest itself rejects (unsupported scheme, unparseable host)
                // is just an unreachable server as far as the caller is concerned — not a bug to
                // report, since the URL was typed by hand in the cheat panel.
                LogManager.LogWarning($"[ServerApiCall] Health probe of {baseUrl} could not be sent: {ex.Message}");
                req?.Dispose();
                tcs.TrySetResult(false);
            }

            return tcs.Task;
        }

        /// <summary>
        /// Load (or generate) device-ID and kick off the first login attempt.
        /// Mirrors: serverApiCall.initialize()
        /// </summary>
        public async Task Initialize()
        {
            var deviceData = SaveManager.Get<DeviceSaveData>();
            _deviceId = deviceData.deviceInfo;
            if (string.IsNullOrEmpty(_deviceId))
            {
                _deviceId = GenerateDeviceId();
                deviceData.deviceInfo = _deviceId;
                SaveManager.Save(deviceData);
                SaveManager.Flush();
            }

            if (!HasBaseUrl(BaseUrl))
            {
                LogManager.LogWarning("[ServerApiCall] ServerBaseUrl is not configured (copy AppSecrets.example.json to AppSecrets.json). Running in offline mode.");
                return;
            }

            LogManager.Log($"[ServerApiCall] Connecting to {BaseUrl}");
            _ = Login();
        }

        // Errors on local/test are expected (server may be down); only escalate on production URL.
        // A cheat-selected URL is a dev server by definition, so it never escalates either.
        // How many server_error events this app run may send. An offline device fails every push
        // it attempts, so an uncapped event would flood analytics (and the user's data plan) with
        // thousands of identical rows — the first few are enough to see that the endpoint is down.
        private const int MaxServerErrorEventsPerSession = 20;
        private int _serverErrorEventCount;

        /// <summary>
        /// Reports a failed push/pull as the <c>server_error</c> analytics event. Failures used to
        /// reach only the console and Crashlytics, so a backend outage was invisible in the funnel
        /// — you could see logins drop without seeing why.
        /// </summary>
        private void LogServerErrorEvent(string direction, string type, string errorCode, long statusCode)
        {
            // NOT_AUTHENTICATED is the expected steady state before login completes, not an outage.
            if (errorCode == ErrorCodes.NotAuthenticated) return;
            if (_serverErrorEventCount >= MaxServerErrorEventsPerSession) return;
            _serverErrorEventCount++;

            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ServerError, new Dictionary<string, object>
            {
                { "direction",   direction },
                { "endpoint",    type },
                { "error_code",  errorCode ?? ErrorCodes.UnknownError },
                { "status_code", statusCode },
            });
        }

        private void LogServerError(string message)
        {
            if (string.IsNullOrEmpty(BaseUrl) || !AppConfig.IsProd || BaseUrl != DefaultBaseUrl)
                LogManager.LogWarning(message);
            else
                LogManager.LogError(message);
        }

        // ── Private helpers ────────────────────────────────────────────────────────

        /// <summary>
        /// Returns the brand + model name of the device.
        /// Mirrors initializeDeviceName() in TypeScript (expo-device).
        /// </summary>
        private static string InitializeDeviceName()
        {
            try
            {
                var model = SystemInfo.deviceModel; // e.g. "iPhone14,3" or "Samsung SM-G991B"
                return string.IsNullOrEmpty(model) ? "Unknown" : model;
            }
            catch
            {
                return "Unknown";
            }
        }

        private string GenerateDeviceId() => LocalTestDeviceId;

        /// <summary>
        /// Returns the value used for both the x-device header and the signature.
        /// Mirrors getDeviceHeaderValue() in TypeScript: deviceName || deviceId || LOCAL_TEST_DEVICE_ID
        /// </summary>
        private string GetDeviceHeaderValue()
            => !string.IsNullOrEmpty(_deviceName) ? _deviceName
             : !string.IsNullOrEmpty(_deviceId)   ? _deviceId
             : LocalTestDeviceId;

        /// <summary>
        /// Returns the device locale string, e.g. "en-US".
        /// Mirrors getDeviceLocale() in TypeScript.
        /// </summary>
        private static string GetDeviceLocale()
        {
            try
            {
                return CultureInfo.CurrentCulture.Name.Length > 0
                    ? CultureInfo.CurrentCulture.Name
                    : "en-US";
            }
            catch
            {
                return "en-US";
            }
        }

        private string GenerateSignature(string secret, string timestamp, string body)
        {
            // mirrors generateSignature() – uses getDeviceHeaderValue() as deviceId (same as x-device)
            var deviceId   = GetDeviceHeaderValue();
            var username   = UserSvc?.GetGuestName() ?? "0";
            var ts         = timestamp ?? "0";
            var bodyVal    = string.IsNullOrEmpty(body) ? "0" : body;

            var signatureData = deviceId + username + ts + bodyVal;
            return CreateHmacSha256Hex(signatureData, secret);
        }

        private Dictionary<string, string> GetHeaders(string secret, string body)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
            return new Dictionary<string, string>
            {
                ["x-device"]    = GetDeviceHeaderValue(),
                ["x-locate"]    = GetDeviceLocale(),          // mirrors 'x-locate' in TypeScript
                ["x-timestamp"] = now,
                ["x-signature"] = GenerateSignature(secret, now, body),
                ["x-username"]  = UserSvc?.GetGuestName() ?? "",
                ["x-secret"]    = secret
            };
        }

        private static string CreateHmacSha256Hex(string data, string key)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key));
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
            return BitConverter.ToString(hash).Replace("-", "").ToLower();
        }

        /// <summary>
        /// Plain (unkeyed) SHA-256 hex digest, used to derive the GET /api/audio/{hash} route
        /// segment from a song key. The server computes the same hash over
        /// lowercase(trim(name)), so callers must normalize the input identically before hashing.
        /// </summary>
        private static string ComputeSha256Hex(string data)
        {
            using var sha256 = SHA256.Create();
            var hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(data));
            return BitConverter.ToString(hash).Replace("-", "").ToLower();
        }

        // ── Authentication check (mirrors makeSureAuthenticate) ────────────────────

        private async Task<ApiResponse<T>> MakeSureAuthenticate<T>()
        {
            if (!HasBaseUrl(BaseUrl))
            {
                LogManager.LogWarning("[ServerApiCall] ServerBaseUrl is not configured — skipping server call.");
                return ApiResponse<T>.Fail(ErrorCodes.NotAuthenticated,
                    "Server URL is not configured (offline mode).");
            }

            if (string.IsNullOrEmpty(UserSvc?.GetGuestName()))
            {
                LogManager.LogWarning("[ServerApiCall] Guest name missing – skipping server call.");
                return ApiResponse<T>.Fail(ErrorCodes.NotAuthenticated,
                    "Your account has been logged in from another device. Please log in again.");
            }

            if (string.IsNullOrEmpty(UserSvc?.GetClientSecret()))
            {
                await Register();
                if (string.IsNullOrEmpty(UserSvc?.GetClientSecret()))
                    return ApiResponse<T>.Fail(ErrorCodes.NotAuthenticated,
                        "Not authenticated. Please register first.");
            }

            return null; // null = no error, proceed
        }

        // ══════════════════════════════════════════════════════════════════════════
        // Public API methods
        // ══════════════════════════════════════════════════════════════════════════

        // ── Register ───────────────────────────────────────────────────────────────

        /// <summary>
        /// Register a new guest account on the server.
        /// Mirrors: serverApiCall.register()
        /// Concurrent callers wait on the same in-flight request instead of failing.
        /// </summary>
        public Task<ApiResponse<RegisterResult>> Register()
        {
            if (_registerTask != null)
            {
                LogManager.Log("[ServerApiCall] Registration already in progress, waiting…");
                return _registerTask;
            }

            _registerTask = RunRegister();
            return _registerTask;
        }

        private async Task<ApiResponse<RegisterResult>> RunRegister()
        {
            if (!HasBaseUrl(BaseUrl))
            {
                LogManager.LogWarning("[ServerApiCall] Register skipped — ServerBaseUrl is not configured.");
                _registerTask = null;
                return ApiResponse<RegisterResult>.Fail(ErrorCodes.RegistrationError, "Server URL is not configured.");
            }

            try
            {
                var bodyObj  = new { guest_name = UserSvc?.GetGuestName() ?? "" };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(RegisterSecret, bodyJson);

                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/register", bodyJson, headers);
                var response = ParseResponseWithStatus<RegisterResult>(statusCode, json);

                if (response.Success && response.Data != null)
                {
                    UserSvc?.SaveCredentials(
                        response.Data.GuestName,
                        response.Data.ClientSecret,
                        response.Data.GuestName);
                }
                else
                {
                    LogManager.LogWarning($"[ServerApiCall] Registration failed: {response.Error?.Message}");
                }

                return response;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[ServerApiCall] Registration error: {ex}");
                return ApiResponse<RegisterResult>.Fail(ErrorCodes.RegistrationError, ex.Message);
            }
            finally
            {
                _registerTask = null;
            }
        }

        // ── Health ─────────────────────────────────────────────────────────────────

        /// <summary>
        /// Simple health check. Returns true when the server responds 200.
        /// Mirrors: serverApiCall.health()
        /// </summary>
        public async Task<bool> Health()
        {
            if (!HasBaseUrl(BaseUrl)) return false;

            try
            {
                var (statusCode, _) = await SendRequest(
                    UnityWebRequest.Get($"{BaseUrl}/api/health"));
                return statusCode == 200;
            }
            catch (Exception ex)
            {
                return false;
            }
        }

        // ── Login ──────────────────────────────────────────────────────────────────

        /// <summary>
        /// Authenticate with the server using existing credentials.
        /// Mirrors: serverApiCall.login()
        /// </summary>
        public Task<bool> Login()
        {
            if (!HasBaseUrl(BaseUrl))
            {
                LogManager.LogWarning("[ServerApiCall] Login skipped — ServerBaseUrl is not configured.");
                return Task.FromResult(false);
            }

            if (_loginTask != null)
            {
                LogManager.Log("[ServerApiCall] Login already in progress, waiting…");
                return _loginTask;
            }

            if (string.IsNullOrEmpty(UserSvc?.GetGuestName()) ||
                string.IsNullOrEmpty(UserSvc?.GetClientSecret()))
            {
                LogManager.LogWarning("[ServerApiCall] Cannot login: missing guest name or client secret.");
                return Task.FromResult(false);
            }

            _loginTask = RunLogin();
            return _loginTask;
        }

        private async Task<bool> RunLogin()
        {
            try
            {
                var bodyJson = "{}";
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/login", bodyJson, headers);

                if (statusCode == 401)
                {
                    AuthManager.Instance?.HandleKicked(true);
                    return false;
                }

                var result = ParseResponseWithStatus<bool>(statusCode, json);
                // A successful login proves the network/auth path works just as well as a successful
                // push does, so it drives the same pending-flush. This is the only trigger some
                // managers get: UserService is constructed before ServerApiCall exists, so its own
                // boot-time retry can't send anything, and if its tutorial state is the only thing
                // left unsynced no other push would ever fire to notify the coordinator.
                if (result.Success)
                {
                    PendingSyncCoordinator.NotifyPushSucceeded();
                    _ = Spiro.Meditation.AiMeditationService.Instance.PullConfigAsync();
                }
                return result.Success;
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] Login error: {ex}");
                return false;
            }
            finally
            {
                _loginTask = null;
            }
        }

        // ── CheckSession ───────────────────────────────────────────────────────────

        /// <summary>
        /// Verify the current session is still valid on the server.
        /// Returns true if the session is OK (or if the server is unreachable).
        /// Returns false only when the server explicitly rejects the session (401).
        /// Mirrors: serverApiCall.checkSession(isKick, showWarning)
        /// </summary>
        public async Task<bool> CheckSession(bool isKick = true, bool showWarning = true)
        {
            if (!HasBaseUrl(BaseUrl))
            {
                return true; // offline mode: do not kick the user
            }

            if (string.IsNullOrEmpty(UserSvc?.GetGuestName()))
            {
                LogManager.LogWarning("[ServerApiCall] Missing guest name – cannot check session.");
                return true;
            }

            try
            {
                var bodyJson = "{}";
                var headers  = GetHeaders(UserSvc.GetClientSecret() ?? "", bodyJson);
                var (statusCode, _) = await SendPostJson($"{BaseUrl}/api/check_session", bodyJson, headers);

                if (statusCode == 401)
                {
                    if (isKick)
                    {
                        // HandleKicked now owns credential teardown (UserService.Kick) itself.
                        AuthManager.Instance?.HandleKicked(showWarning);
                    }
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] CheckSession error: {ex}");
                return true; // network failure = still OK, same as TypeScript
            }
        }

        // ── Push ───────────────────────────────────────────────────────────────────

        /// <summary>
        /// Write data to the server.
        /// Mirrors: serverApiCall.push&lt;T&gt;(type, payload)
        /// </summary>
        public async Task<ApiResponse<T>> Push<T>(string type, object payload = null)
        {
            var authErr = await MakeSureAuthenticate<T>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj  = new { type, payload = payload ?? new { } };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/push", bodyJson, headers);
                var resp = ParseResponseWithStatus<T>(statusCode, json);
                // A successful push proves the network/auth path currently works — use that moment to
                // opportunistically flush any other manager's delta left unsynced by a previously-failed
                // push, rather than waiting for the next app boot's Load().
                if (resp.Success) PendingSyncCoordinator.NotifyPushSucceeded();
                else LogServerErrorEvent("push", type, resp.Error?.Code, statusCode);
                return resp;
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] Push error: {ex}");
                LogServerErrorEvent("push", type, ErrorCodes.ApiWriteError, 0);
                return ApiResponse<T>.Fail(ErrorCodes.ApiWriteError, ex.Message);
            }
        }

        // ── Pull ───────────────────────────────────────────────────────────────────

        /// <summary>
        /// Read data from the server.
        /// Mirrors: serverApiCall.pull&lt;T&gt;(type, payload)
        /// </summary>
        public async Task<ApiResponse<T>> Pull<T>(string type, object payload = null)
        {
            var authErr = await MakeSureAuthenticate<T>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj  = new { type, payload = payload ?? new { } };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/pull", bodyJson, headers);
                var resp = ParseResponseWithStatus<T>(statusCode, json);
                if (!resp.Success) LogServerErrorEvent("pull", type, resp.Error?.Code, statusCode);
                return resp;
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] Pull error: {ex}");
                LogServerErrorEvent("pull", type, ErrorCodes.ApiReadError, 0);
                return ApiResponse<T>.Fail(ErrorCodes.ApiReadError, ex.Message);
            }
        }
        
        // ── AI ─────────────────────────────────────────────────────────────────────

        public async Task<ApiResponse<object>> PushAi(Spiro.Meditation.AiPushRequest payload)
        {
            var authErr = await MakeSureAuthenticate<object>();
            if (authErr != null) return authErr;

            try
            {
                var bodyJson = JsonConvert.SerializeObject(payload);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/ai/push", bodyJson, headers);
                return ParseResponseWithStatus<object>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] PushAi error: {ex}");
                return ApiResponse<object>.Fail(ErrorCodes.ApiWriteError, ex.Message);
            }
        }

        public async Task<ApiResponse<Spiro.Meditation.AiPullResponseData>> PullAi()
        {
            var authErr = await MakeSureAuthenticate<Spiro.Meditation.AiPullResponseData>();
            if (authErr != null) return authErr;

            try
            {
                var headers = GetHeaders(UserSvc.GetClientSecret() ?? "", "");
                using var req = UnityWebRequest.Get($"{BaseUrl}/api/ai/pull");
                foreach (var h in headers)
                    req.SetRequestHeader(h.Key, h.Value);

                var (statusCode, json) = await SendRequest(req, headers);
                return ParseResponseWithStatus<Spiro.Meditation.AiPullResponseData>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] PullAi error: {ex}");
                return ApiResponse<Spiro.Meditation.AiPullResponseData>.Fail(ErrorCodes.ApiReadError, ex.Message);
            }
        }
        
        // ── Total Playtime ─────────────────────────────────────────────────────────
        
        /// <summary>
        /// Push total playtime (in minutes) to the server.
        /// </summary>
        public async Task<ApiResponse<object>> PushPlaytimeAsync(float totalPlaytime)
        {
            var payload = totalPlaytime;
            var resp = await Push<object>("push_playtime", payload);
            if (!resp.Success)
                LogServerError($"[ServerApiCall] PushPlaytime failed: {resp.Error?.Message}");
            return resp;
        }

        /// <summary>
        /// Push a playtime delta (in minutes) to the server. The v2 endpoint ADDS this delta to the
        /// stored total server-side rather than overwriting it with an absolute value, so a stale or
        /// behind local total can never clobber the server's running total.
        /// Unlike the other managers' full-state pushes, a delta can't simply be "resent as-is" on
        /// retry — minutes from a failed push are folded into
        /// <see cref="PlaytimeSaveData.pendingPlaytimeDelta"/> and included in the next attempt
        /// (whether that's the next session's delta or a PendingSyncCoordinator-triggered retry with
        /// deltaMinutes=0), so a failed push never silently loses playtime.
        /// </summary>
        public async Task<ApiResponse<object>> PushPlaytimeDeltaAsync(float deltaMinutes)
        {
            var playtimeData = SaveManager.Get<PlaytimeSaveData>();
            float toSend = playtimeData.pendingPlaytimeDelta + deltaMinutes;
            if (toSend <= 0f) return ApiResponse<object>.Ok(null); // nothing unsent to push

            var resp = await Push<object>("push_playtime_v2", toSend);
            if (resp.Success)
            {
                playtimeData.pendingPlaytimeDelta = 0f;
                _hasPendingPlaytimePush = false;
            }
            else
            {
                playtimeData.pendingPlaytimeDelta = toSend;
                _hasPendingPlaytimePush = true;
                LogServerError($"[ServerApiCall] PushPlaytimeDelta failed: {resp.Error?.Message}");
            }
            SaveManager.Save(playtimeData);
            SaveManager.Flush();
            return resp;
        }

        // ── Tutorial ──────────────────────────────────────────────────────────────

        /// <summary>
        /// Push tutorial states to the server.
        /// Mirrors: serverApiCall.push("push_tutorial", payload)
        /// </summary>
        public async Task<ApiResponse<object>> PushTutorialAsync(int tutorialMainState, int fusionTutorialMainState, int walkingTutorialState = 0, int starCoreTutorialState = 0, int kcalTutorialState = 0)
        {
            var payload = new { tutorialMainState, fusionTutorialMainState, walkingTutorialState, starCoreTutorialState, kcalTutorialState };
            var resp = await Push<object>("push_tutorial", payload);
            if (!resp.Success)
                LogServerError($"[ServerApiCall] PushTutorial failed: {resp.Error?.Message}");
            return resp;
        }

        /// <summary>
        /// Pull tutorial states from the server.
        /// Mirrors: serverApiCall.pull("user_tutorial")
        /// </summary>
        public async Task<ApiResponse<ServerTutorialData>> PullTutorialAsync()
        {
            var resp = await Pull<ServerTutorialData>("user_tutorial");
            if (!resp.Success)
                LogServerError($"[ServerApiCall] PullTutorial failed: {resp.Error?.Message}");
            return resp;
        }

        // ── ChangeName ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Update the user's display name on the server.
        /// Mirrors: serverApiCall.changeName(newUserName)
        /// </summary>
        public async Task<ApiResponse<ChangeNameResult>> ChangeName(string newUserName)
        {
            var authErr = await MakeSureAuthenticate<ChangeNameResult>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj  = new { user_name = newUserName };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/change_name", bodyJson, headers);
                return ParseResponseWithStatus<ChangeNameResult>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] ChangeName error: {ex}");
                return ApiResponse<ChangeNameResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        // ── Community ──────────────────────────────────────────────────────────────

        /// <summary>
        /// Fetch another user's public profile (display name + follow counts + the follow
        /// relationship with the current user) by their guest name.
        /// POST /api/community/friend_profile
        /// </summary>
        public async Task<ApiResponse<UserProfileResult>> GetUserProfile(string targetGuestName)
        {
            if (string.IsNullOrWhiteSpace(targetGuestName))
            {
                Debug.LogError("IsNullOrWhiteSpace");
                return ApiResponse<UserProfileResult>.Fail(ErrorCodes.ClientError, "target_guest_name is required.");
            }

            var authErr = await MakeSureAuthenticate<UserProfileResult>();
            if (authErr != null)
            {
                Debug.LogError("authErr != null");
                return authErr;
            }

            try
            {
                var bodyObj  = new { target_guest_name = targetGuestName };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/friend_profile", bodyJson, headers);
                return ParseResponseWithStatus<UserProfileResult>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] GetUserProfile error: {ex}");
                return ApiResponse<UserProfileResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        /// <summary>
        /// Fetch the current user's Zen Point earned per day over the last 7 UTC days (the same
        /// list as friend_profile's weekly_progress, without the rest of the profile). Only counts
        /// what was already pushed with push_balance_v2.
        /// POST /api/community/my_daily_zenpoint
        /// </summary>
        public async Task<ApiResponse<MyDailyZenpointResult>> GetMyDailyZenpoint()
        {
            var authErr = await MakeSureAuthenticate<MyDailyZenpointResult>();
            if (authErr != null) return authErr;

            try
            {
                var bodyJson = "{}";
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/my_daily_zenpoint", bodyJson, headers);
                return ParseResponseWithStatus<MyDailyZenpointResult>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] GetMyDailyZenpoint error: {ex}");
                return ApiResponse<MyDailyZenpointResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        /// <summary>
        /// Fetch the server's current friend suggestions for the current user (identified by the
        /// signed headers; the body is always an empty JSON object). Each call returns a fresh
        /// top-N snapshot — there is no offset/cursor, so "load more" means calling this again.
        /// A successful response with an empty Users list is a valid empty state, not an error.
        /// POST /api/community/find_friend
        /// </summary>
        public async Task<ApiResponse<FindFriendResult>> FindFriend()
        {
            var authErr = await MakeSureAuthenticate<FindFriendResult>();
            if (authErr != null) return authErr;

            try
            {
                var bodyJson = "{}";
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/find_friend", bodyJson, headers);
                var resp = ParseResponseWithStatus<FindFriendResult>(statusCode, json);

                // Normalise so callers can rely on a non-null list (server may omit "users").
                if (resp.Success && resp.Data == null)
                    return ApiResponse<FindFriendResult>.Ok(new FindFriendResult());
                if (resp.Success && resp.Data.Users == null)
                    return ApiResponse<FindFriendResult>.Ok(new FindFriendResult { Users = new List<FindFriendUser>() });

                return resp;
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] FindFriend error: {ex}");
                return ApiResponse<FindFriendResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        /// <summary>
        /// Search community users by name. <paramref name="keyword"/> is the search string (expected
        /// already lowercased by the caller, see FindFriendSearch); it is trimmed here and must be
        /// 3 to 100 characters after trimming. <paramref name="cursor"/> pages the results — null or
        /// "" requests the first page (sent as cursor=null), otherwise pass the next-page cursor from
        /// a previous result. Results share the find_friend user shape; a successful response with an
        /// empty Users list is a valid empty result, not an error.
        /// POST /api/community/search
        /// Body: { "keyword": "<3-100 chars>", "cursor": null|"<cursor>" }
        /// </summary>
        public async Task<ApiResponse<FindFriendResult>> SearchCommunity(string keyword, string cursor = null)
        {
            keyword = (keyword ?? string.Empty).Trim();
            if (keyword.Length < 3 || keyword.Length > 100)
                return ApiResponse<FindFriendResult>.Fail(ErrorCodes.ClientError, "keyword must be 3 to 100 characters after trim.");

            var authErr = await MakeSureAuthenticate<FindFriendResult>();
            if (authErr != null) return authErr;

            try
            {
                // cursor: omitted / null / "" all mean the first page — normalise "" to null.
                var bodyObj  = new { keyword = keyword, cursor = string.IsNullOrEmpty(cursor) ? null : cursor };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/search", bodyJson, headers);
                var resp = ParseResponseWithStatus<FindFriendResult>(statusCode, json);

                // Normalise so callers can rely on a non-null list (server may omit "users").
                if (resp.Success && resp.Data == null)
                    return ApiResponse<FindFriendResult>.Ok(new FindFriendResult());
                if (resp.Success && resp.Data.Users == null)
                    return ApiResponse<FindFriendResult>.Ok(new FindFriendResult { Users = new List<FindFriendUser>() });

                return resp;
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] SearchCommunity error: {ex}");
                return ApiResponse<FindFriendResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        /// <summary>
        /// Fetch one page of a user's following and follower lists.
        /// <paramref name="myProfile"/> = true targets the current user (no guest name needed);
        /// otherwise <paramref name="targetGuestName"/> is required and rejected locally with
        /// INVALID_REQUEST_DATA when empty. Pass null cursors for the first page, or the
        /// next_*_cursor values from a previous result to load more of that list — the two lists
        /// page independently. Server-side INVALID_REQUEST_DATA (400) and network failures come back
        /// as a failed ApiResponse, never as an exception.
        /// POST /api/community/follow_data
        /// </summary>
        public async Task<ApiResponse<FollowDataResult>> GetFollowData(
            bool myProfile, string targetGuestName = null, string followingCursor = null, string followerCursor = null)
        {
            if (!myProfile && string.IsNullOrWhiteSpace(targetGuestName))
                return ApiResponse<FollowDataResult>.Fail(ErrorCodes.InvalidRequestData, "target_guest_name is required when my_profile is false.");

            var authErr = await MakeSureAuthenticate<FollowDataResult>();
            if (authErr != null) return authErr;

            try
            {
                var request = new FollowDataRequest
                {
                    MyProfile       = myProfile,
                    TargetGuestName = myProfile ? null : targetGuestName,
                    FollowingCursor = followingCursor,
                    FollowerCursor  = followerCursor,
                };
                var bodyJson = JsonConvert.SerializeObject(request);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/follow_data", bodyJson, headers);
                var resp = ParseResponseWithStatus<FollowDataResult>(statusCode, json);
                return resp.Success ? ApiResponse<FollowDataResult>.Ok(NormaliseFollowData(resp.Data)) : resp;
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] GetFollowData error: {ex}");
                return ApiResponse<FollowDataResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        /// <summary>Callers can rely on non-null lists even if the server omits one (or the whole data object).</summary>
        private static FollowDataResult NormaliseFollowData(FollowDataResult data)
        {
            if (data == null) return new FollowDataResult();
            if (data.Following != null && data.Follower != null) return data;

            return new FollowDataResult
            {
                Following           = data.Following ?? new List<UserProfileResult>(),
                Follower            = data.Follower  ?? new List<UserProfileResult>(),
                FollowingTotal      = data.FollowingTotal,
                FollowerTotal       = data.FollowerTotal,
                HasMoreFollowing    = data.HasMoreFollowing,
                HasMoreFollower     = data.HasMoreFollower,
                NextFollowingCursor = data.NextFollowingCursor,
                NextFollowerCursor  = data.NextFollowerCursor,
            };
        }

        /// <summary>
        /// Follow or unfollow <paramref name="targetGuestName"/>.
        ///
        /// Rapid taps on the same user are collapsed by <see cref="FollowRequestCoordinator"/>:
        /// at most one add/remove request is in flight per target, and only the last requested
        /// state is sent once the in-flight one completes. Different targets run in parallel.
        /// Both endpoints are idempotent, so re-sending the current state is harmless.
        ///
        /// The returned task completes with the outcome of the request that settled the caller's
        /// desired state — a failure means the UI should roll back to the last server-known state.
        /// Following yourself is rejected locally with INVALID_REQUEST_DATA (the UI should already
        /// hide the button on the own profile).
        /// POST /api/community/add_friend | /api/community/remove_friend
        /// </summary>
        public Task<ApiResponse<FollowResult>> FollowUser(string targetGuestName, FollowAction action)
        {
            if (string.IsNullOrWhiteSpace(targetGuestName))
                return Task.FromResult(ApiResponse<FollowResult>.Fail(ErrorCodes.InvalidRequestData, "target_guest_name is required."));

            if (targetGuestName == UserSvc?.GetGuestName())
                return Task.FromResult(ApiResponse<FollowResult>.Fail(ErrorCodes.InvalidRequestData, "You cannot follow yourself."));

            _followCoordinator ??= new FollowRequestCoordinator(SendFollowRequestAsync);
            return _followCoordinator.Request(targetGuestName, action);
        }

        /// <summary>Raw, un-coalesced call. Only FollowRequestCoordinator should call this.</summary>
        private async Task<ApiResponse<FollowResult>> SendFollowRequestAsync(string targetGuestName, FollowAction action)
        {
            var authErr = await MakeSureAuthenticate<FollowResult>();
            if (authErr != null) return authErr;

            var endpoint = action == FollowAction.Follow ? "add_friend" : "remove_friend";
            try
            {
                var bodyObj  = new { target_guest_name = targetGuestName };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/{endpoint}", bodyJson, headers);
                return ParseResponseWithStatus<FollowResult>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] {endpoint}({targetGuestName}) error: {ex}");
                return ApiResponse<FollowResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        /// <summary>
        /// Remove a user from the current user's friend suggestions. Success means
        /// resp.Success &amp;&amp; resp.Data?.IsDismissed == true. Dismissing yourself is rejected
        /// locally with INVALID_REQUEST_DATA.
        /// POST /api/community/dismiss_suggestion
        /// </summary>
        public async Task<ApiResponse<DismissSuggestionResult>> DismissSuggestion(string targetGuestName)
        {
            if (string.IsNullOrWhiteSpace(targetGuestName))
                return ApiResponse<DismissSuggestionResult>.Fail(ErrorCodes.InvalidRequestData, "target_guest_name is required.");

            if (targetGuestName == UserSvc?.GetGuestName())
                return ApiResponse<DismissSuggestionResult>.Fail(ErrorCodes.InvalidRequestData, "You cannot dismiss yourself.");

            var authErr = await MakeSureAuthenticate<DismissSuggestionResult>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj  = new { target_guest_name = targetGuestName };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/dismiss_suggestion", bodyJson, headers);
                return ParseResponseWithStatus<DismissSuggestionResult>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] DismissSuggestion({targetGuestName}) error: {ex}");
                return ApiResponse<DismissSuggestionResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        /// <summary>
        /// Fetch the current user's friend total (identified by the signed headers). Drives the
        /// CommunityBuilder reward — see AchievementManager.UpdateCommunityBuilderFromServerAsync.
        /// POST /api/community/friend_count
        /// Body: { "all_friend": true }
        /// </summary>
        public async Task<ApiResponse<FriendCountResult>> GetFriendCount(bool allFriend = true)
        {
            var authErr = await MakeSureAuthenticate<FriendCountResult>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj  = new { all_friend = allFriend };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/friend_count", bodyJson, headers);
                return ParseResponseWithStatus<FriendCountResult>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] GetFriendCount error: {ex}");
                return ApiResponse<FriendCountResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        /// <summary>
        /// Fetch the current user's like total (identified by the signed headers). Drives the
        /// OceanResonance reward — see AchievementManager.UpdateOceanResonanceFromServerAsync.
        /// POST /api/community/like_count
        /// Body: { "all_like": true }
        /// </summary>
        public async Task<ApiResponse<LikeCountResult>> GetLikeCount(bool allLike = true)
        {
            var authErr = await MakeSureAuthenticate<LikeCountResult>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj  = new { all_like = allLike };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/like_count", bodyJson, headers);
                return ParseResponseWithStatus<LikeCountResult>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] GetLikeCount error: {ex}");
                return ApiResponse<LikeCountResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        // ── Community Post / News Feed (POST /api/community/post/...) ──────────────
        // Spec: community_api_post_system.md

        /// <summary>
        /// 1. Tải danh sách bài viết từ feed (phân trang bằng cursor).
        /// POST /api/community/post/feed
        /// </summary>
        public async Task<ApiResponse<CommunityPostFeedResponseData>> GetCommunityFeedAsync(string cursor = null)
        {
            var authErr = await MakeSureAuthenticate<CommunityPostFeedResponseData>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj = new CommunityPostFeedRequest { cursor = cursor };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/post/feed", bodyJson, headers);
                return ParseResponseWithStatus<CommunityPostFeedResponseData>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] GetCommunityFeed error: {ex}");
                return ApiResponse<CommunityPostFeedResponseData>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        /// <summary>
        /// 2. Đăng một post mới lên feed.
        /// POST /api/community/post/publish
        /// </summary>
        public async Task<ApiResponse<CommunityPostPublishResponseData>> PublishCommunityPostAsync(string type, string data = "")
        {
            var authErr = await MakeSureAuthenticate<CommunityPostPublishResponseData>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj = new CommunityPostPublishRequest
                {
                    type = type,
                    data = data ?? string.Empty
                };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/post/publish", bodyJson, headers);
                return ParseResponseWithStatus<CommunityPostPublishResponseData>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] PublishCommunityPost error: {ex}");
                return ApiResponse<CommunityPostPublishResponseData>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        /// <summary>
        /// 3. Like hoặc bỏ like một post (Idempotent).
        /// POST /api/community/post/like
        /// </summary>
        public async Task<ApiResponse<CommunityPostLikeResponseData>> LikeCommunityPostAsync(long postId, bool isLike)
        {
            var authErr = await MakeSureAuthenticate<CommunityPostLikeResponseData>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj = new CommunityPostLikeRequest
                {
                    postId = postId,
                    isLike = isLike
                };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/post/like", bodyJson, headers);
                return ParseResponseWithStatus<CommunityPostLikeResponseData>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] LikeCommunityPost({postId}, isLike={isLike}) error: {ex}");
                return ApiResponse<CommunityPostLikeResponseData>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        /// <summary>
        /// 4. Comment vào một post (chỉ post của chính mình hoặc bạn bè hai chiều).
        /// POST /api/community/post/comment
        /// </summary>
        public async Task<ApiResponse<CommunityPostCommentResponseData>> PostCommunityCommentAsync(long postId, string content)
        {
            var authErr = await MakeSureAuthenticate<CommunityPostCommentResponseData>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj = new CommunityPostCommentRequest
                {
                    postId = postId,
                    content = content?.Trim() ?? string.Empty
                };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/post/comment", bodyJson, headers);
                return ParseResponseWithStatus<CommunityPostCommentResponseData>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] PostCommunityComment({postId}) error: {ex}");
                return ApiResponse<CommunityPostCommentResponseData>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        /// <summary>
        /// 5. Lấy danh sách comment của một post (mới nhất lên trước, phân trang cursor).
        /// POST /api/community/post/comments
        /// </summary>
        public async Task<ApiResponse<CommunityPostCommentsResponseData>> GetCommunityCommentsAsync(long postId, string cursor = null)
        {
            var authErr = await MakeSureAuthenticate<CommunityPostCommentsResponseData>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj = new CommunityPostCommentsRequest
                {
                    postId = postId,
                    cursor = cursor
                };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/community/post/comments", bodyJson, headers);
                return ParseResponseWithStatus<CommunityPostCommentsResponseData>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] GetCommunityComments({postId}) error: {ex}");
                return ApiResponse<CommunityPostCommentsResponseData>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        // ── IsReadyTest ────────────────────────────────────────────────────────────

        /// <summary>
        /// Boot-time check for the Tester Mode cheat (see Cheat/TesterHelper.cs): asks the server
        /// whether it still has a cached testing session for the current user before resuming the
        /// push loop. Own dedicated endpoint, same shape as ChangeName — not routed through the
        /// generic Push/Pull(type, payload) pair, which are reserved for game-data sync.
        /// POST /api/is_ready_test
        /// </summary>
        public async Task<ApiResponse<IsReadyTestResult>> IsReadyTest()
        {
            var authErr = await MakeSureAuthenticate<IsReadyTestResult>();
            if (authErr != null) return authErr;

            try
            {
                var bodyJson = "{}";
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/is_ready_test", bodyJson, headers);
                return ParseResponseWithStatus<IsReadyTestResult>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] IsReadyTest error: {ex}");
                return ApiResponse<IsReadyTestResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        // ── PreRegistrationReward ─────────────────────────────────────────────────

        /// <summary>
        /// Checks and, if eligible, claims the pre-registration reward for the current
        /// user. See docs/pre_registration_reward.md for the caller-side flow
        /// (only called once login is confirmed and the tutorial is done).
        /// POST /api/pre_register/claim
        /// </summary>
        public async Task<ApiResponse<PreRegistrationClaimResult>> ClaimPreRegistrationReward()
        {
            var authErr = await MakeSureAuthenticate<PreRegistrationClaimResult>();
            if (authErr != null) return authErr;

            try
            {
                var bodyJson = "{}";
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/pre_register/claim", bodyJson, headers);
                return ParseResponseWithStatus<PreRegistrationClaimResult>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] ClaimPreRegistrationReward error: {ex}");
                return ApiResponse<PreRegistrationClaimResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        // ── Leaderboard ────────────────────────────────────────────────────────────

        /// <summary>
        /// Fetch a leaderboard by type key.
        /// Mirrors: serverApiCall.leaderboard&lt;T&gt;(leaderboardType)
        /// </summary>
        public async Task<ApiResponse<T>> Leaderboard<T>(string leaderboardType)
        {
            await UserSvc.WaitForUserNameAsync();

            var authErr = await MakeSureAuthenticate<T>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj  = new { type = leaderboardType, payload = new { } };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/{leaderboardType}", bodyJson, headers);
                return ParseResponseWithStatus<T>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] Leaderboard error: {ex}");
                return ApiResponse<T>.Fail(ErrorCodes.ApiReadError, ex.Message);
            }
        }

        // ── DownloadAudio ──────────────────────────────────────────────────────────

        /// <summary>
        /// Downloads an audio file straight to <paramref name="destPath"/> and returns that path.
        /// Mirrors: serverApiCall.downloadAudio(name)
        ///
        /// Uses the public, unauthenticated GET /api/audio/{hash} endpoint, where {hash} is the
        /// lowercase hex SHA-256 digest of the trimmed, lowercased song key. No signature/device/
        /// timestamp headers are sent — this route is intentionally unsigned so it can be cached
        /// by a CDN. The older signed POST /api/audio still exists server-side but is no longer
        /// used by this client.
        ///
        /// Uses <see cref="DownloadHandlerFile"/> so the response body streams from the socket to
        /// disk on UnityWebRequest's own worker thread: the several-MB payload never becomes a
        /// managed byte[]/string, so a "download all" batch produces no large-object allocations
        /// (and therefore no GC spikes) on the main thread. The previous
        /// DownloadHandlerBuffer → Base64 → decode → WriteAllBytes path allocated the payload three
        /// times per track, which is what made the UI hitch even though the awaits were non-blocking.
        ///
        /// The body is written to a sibling ".part" file and only moved into place on a 200, so a
        /// failed/aborted download can never leave a truncated file that later reads as "downloaded".
        /// </summary>
        public async Task<ApiResponse<string>> DownloadAudioToFile(string name, string destPath)
        {
            // var authErr = await MakeSureAuthenticate<string>();
            // if (authErr != null) return authErr;

            if (!HasBaseUrl(AudioDownloadBaseUrl))
            {
                LogManager.LogWarning("[ServerApiCall] DownloadAudio skipped — AudioCdnBaseUrl is not configured.");
                return ApiResponse<string>.Fail(ErrorCodes.ApiDownloadError, "Audio CDN URL is not configured.");
            }

            var partPath = destPath + ".part";
            try
            {
                var hash = ComputeSha256Hex(name.Trim().ToLowerInvariant());

                LogManager.Log($"Download music: {AudioDownloadBaseUrl}/api/audio/{hash}");
                using var req = UnityWebRequest.Get($"{AudioDownloadBaseUrl}/audio/{hash}");
                req.downloadHandler = new DownloadHandlerFile(partPath) { removeFileOnAbort = true };

                var (statusCode, _) = await SendRequest(req, null, DownloadRequestTimeoutSeconds);

                if (statusCode != 200)
                {
                    TryDeleteFile(partPath);
                    return ApiResponse<string>.Fail(ErrorCodes.ApiDownloadError,
                        $"Server responded with status {statusCode}");
                }

                // File.Move can block on slow storage; keep it off the main thread too.
                await UniTask.RunOnThreadPool(() =>
                {
                    if (File.Exists(destPath)) File.Delete(destPath);
                    File.Move(partPath, destPath);
                });

                return ApiResponse<string>.Ok(destPath);
            }
            catch (Exception ex)
            {
                TryDeleteFile(partPath);
                LogServerError($"[ServerApiCall] DownloadAudio error: {ex}");
                return ApiResponse<string>.Fail(ErrorCodes.ApiDownloadError, ex.Message);
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[ServerApiCall] failed to clean up '{path}': {ex.Message}");
            }
        }

        // ── GetAudioConfig ─────────────────────────────────────────────────────────

        /// <summary>
        /// Fetch the list of available audio tracks.
        /// Mirrors: serverApiCall.getAudioConfig()
        /// </summary>
        public async Task<ApiResponse<List<AudioConfig>>> GetAudioConfig()
        {
            var authErr = await MakeSureAuthenticate<List<AudioConfig>>();
            if (authErr != null) return authErr;

            try
            {
                var headers = GetHeaders(UserSvc.GetClientSecret() ?? "", "");

                using var req = UnityWebRequest.Get($"{BaseUrl}/api/audio_config");
                foreach (var h in headers)
                    req.SetRequestHeader(h.Key, h.Value);

                var (statusCode, json) = await SendRequest(req, headers);
                return ParseResponseWithStatus<List<AudioConfig>>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] GetAudioConfig error: {ex}");
                return ApiResponse<List<AudioConfig>>.Fail(ErrorCodes.ApiAudioConfigError, ex.Message);
            }
        }

        // ── GoogleApi ──────────────────────────────────────────────────────────────

        /// <summary>
        /// Generic handler for all Google authentication operations.
        /// Mirrors: serverApiCall.googleApi&lt;T&gt;(operation, googleId, email, jwt)
        /// </summary>
        public async Task<ApiResponse<T>> GoogleApi<T>(
            string operation, string googleId, string email, string jwt)
        {
            if (!HasBaseUrl(BaseUrl))
            {
                LogManager.LogWarning("[ServerApiCall] GoogleApi skipped — ServerBaseUrl is not configured.");
                return ApiResponse<T>.Fail(ErrorCodes.UnknownError, "Server URL is not configured.");
            }

            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                PopupManager.Instance?.ShowNotification(
                    "no_connection",
                    "no_internet_connection_please_try_again",
                    "server_api_google");
                return ApiResponse<T>.Fail(ErrorCodes.NoInternetConnection, "No internet connection.");
            }

            var config = GetGoogleOperationConfig(operation);
            if (config == null)
                return ApiResponse<T>.Fail(ErrorCodes.UnknownError,
                    $"Unknown Google operation: {operation}");

            try
            {
                LogManager.Log($"[ServerApiCall] {config.LogMessage} Google account: {email}");

                var bodyObj  = new { google_id = googleId, email, jwt };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);

                var secret  = config.UseClientSecret
                    ? (UserSvc.GetClientSecret() ?? "")
                    : RegisterSecret;
                var headers = GetHeaders(secret, bodyJson);
                headers["Content-Type"] = "application/json";

                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/{config.Endpoint}", bodyJson, headers);
                return ParseResponseWithStatus<T>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] {config.LogMessage} Google error: {ex}");
                return ApiResponse<T>.Fail(config.ErrorCode, ex.Message);
            }
        }

        // ── AppleApi ───────────────────────────────────────────────────────────────

        /// <summary>
        /// Generic handler for all Apple authentication operations. Mirrors GoogleApi&lt;T&gt;.
        /// Unlike Google, "account already linked elsewhere" is signalled the same way for
        /// BOTH "link" and "login" — HTTP 200 with data.code == ErrorCodes.AppleAccountAlreadyLinked
        /// — so this never relies on ParseResponseWithStatus's shared 409 branch (which hardcodes
        /// Google-specific error text and is used by several unrelated endpoints).
        /// </summary>
        public async Task<ApiResponse<T>> AppleApi<T>(
            string operation, string appleId, string email, string identityToken, string fullName = null)
        {
            if (!HasBaseUrl(BaseUrl))
            {
                LogManager.LogWarning("[ServerApiCall] AppleApi skipped — ServerBaseUrl is not configured.");
                return ApiResponse<T>.Fail(ErrorCodes.UnknownError, "Server URL is not configured.");
            }

            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                PopupManager.Instance?.ShowNotification(
                    "no_connection",
                    "no_internet_connection_please_try_again",
                    "server_api_apple");
                return ApiResponse<T>.Fail(ErrorCodes.NoInternetConnection, "No internet connection.");
            }

            var config = GetAppleOperationConfig(operation);
            if (config == null)
                return ApiResponse<T>.Fail(ErrorCodes.UnknownError,
                    $"Unknown Apple operation: {operation}");

            try
            {
                LogManager.Log($"[ServerApiCall] {config.LogMessage} Apple account: {email}");

                var bodyObj  = new { apple_id = appleId, email, identity_token = identityToken, full_name = fullName };
                var bodyJson = JsonConvert.SerializeObject(bodyObj,
                    new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });

                var secret  = config.UseClientSecret
                    ? (UserSvc.GetClientSecret() ?? "")
                    : RegisterSecret;
                var headers = GetHeaders(secret, bodyJson);
                headers["Content-Type"] = "application/json";

                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/{config.Endpoint}", bodyJson, headers);
                return ParseResponseWithStatus<T>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] {config.LogMessage} Apple error: {ex}");
                return ApiResponse<T>.Fail(config.ErrorCode, ex.Message);
            }
        }

        // ── SaveFishScale ──────────────────────────────────────────────────────────

        /// <summary>
        /// Save fish scale data to the server.
        /// Mirrors: serverApiCall.saveFishScale(data)
        /// </summary>
        public async Task SaveFishScale(string scaleName, float scale)
        {
            if (!HasBaseUrl(BaseUrl)) return;

            var userName = UserSvc?.GetUserName() ?? "";
            var bodyObj  = new { userName, scale, name = scaleName };
            var bodyJson = JsonConvert.SerializeObject(bodyObj);
            try
            {
                using var req = new UnityWebRequest($"{BaseUrl}/api/save_fish_scale", "POST");
                var bytes = Encoding.UTF8.GetBytes(bodyJson);
                req.uploadHandler   = new UploadHandlerRaw(bytes);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                await SendRequest(req);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] SaveFishScale error: {ex}");
            }
        }

        // ── CheckIsPremium ─────────────────────────────────────────────────────────

        /// <summary>
        /// Checks if the current user is premium by calling /api/premium/is_premium.
        /// Returns true if premium, false if not, null if server call fails.
        /// Mirrors: serverApiCall.checkIsPremium()
        /// </summary>
        public async Task<bool?> CheckIsPremium()
        {
            if (!HasBaseUrl(BaseUrl)) return null;

            var guestName    = UserSvc?.GetGuestName();
            var clientSecret = UserSvc?.GetClientSecret();

            if (string.IsNullOrEmpty(guestName) || string.IsNullOrEmpty(clientSecret))
            {
                LogManager.LogWarning("[ServerApiCall] Cannot check is_premium: missing guest name or client secret.");
                return null;
            }

            try
            {
                var bodyJson = "{}";
                var headers  = GetHeaders(clientSecret, bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/premium/is_premium_v2", bodyJson, headers);

                if (statusCode != 200)
                {
                    LogManager.LogWarning($"[ServerApiCall] /api/premium/is_premium_v2 failed: {statusCode}");
                    return null;
                }

                if (string.IsNullOrEmpty(json)) return null;

                JObject obj;
                try { obj = JObject.Parse(json); }
                catch { return null; }

                var isPremium = obj["data"]?["isPremium"]?.Value<bool?>();
                if (isPremium == null)
                {
                    LogManager.LogWarning("[ServerApiCall] Unexpected /api/premium/is_premium_v2 response format");
                }
                return isPremium;
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] CheckIsPremium error: {ex}");
                return null;
            }
        }

        // ── VerifySubscription ─────────────────────────────────────────────────────

        /// <summary>
        /// Registers a Google Play purchase token with the server immediately after purchase.
        /// POST /api/iap/verify_subscription
        /// </summary>
        public async Task<ApiResponse<SubscriptionStatusResult>> VerifySubscription(
            string purchaseToken, string subscriptionId)
        {
            var authErr = await MakeSureAuthenticate<SubscriptionStatusResult>();
            if (authErr != null) return authErr;

            try
            {
                var bodyObj  = new { purchase_token = purchaseToken, subscription_id = subscriptionId, platform = GetPlatformString() };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/iap/verify_subscription", bodyJson, headers);
                return ParseResponseWithStatus<SubscriptionStatusResult>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] VerifySubscription error: {ex}");
                return ApiResponse<SubscriptionStatusResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        // ── CheckSubscriptionStatus ────────────────────────────────────────────────

        /// <summary>
        /// Reads the server's last-known subscription state (updated by Google Play notifications).
        /// POST /api/iap/subscription_status
        /// </summary>
        public async Task<ApiResponse<SubscriptionStatusResult>> CheckSubscriptionStatus()
        {
            var authErr = await MakeSureAuthenticate<SubscriptionStatusResult>();
            if (authErr != null) return authErr;

            try
            {
                // product_ids tells the server which of the user's plans to check — monthly and
                // yearly are interchangeable, so the server should return isSubscribed=true if
                // either one is currently active.
                var bodyObj = new
                {
                    platform    = GetPlatformString(),
                    product_ids = new[] { ShopIAPManager.MonthlySubsPack, ShopIAPManager.YearlySubsPack },
                };
                var bodyJson = JsonConvert.SerializeObject(bodyObj);
                var headers  = GetHeaders(UserSvc.GetClientSecret(), bodyJson);
                var (statusCode, json) = await SendPostJson($"{BaseUrl}/api/iap/subscription_status", bodyJson, headers);
                return ParseResponseWithStatus<SubscriptionStatusResult>(statusCode, json);
            }
            catch (Exception ex)
            {
                LogServerError($"[ServerApiCall] CheckSubscriptionStatus error: {ex}");
                return ApiResponse<SubscriptionStatusResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }
        }

        // ══════════════════════════════════════════════════════════════════════════
        // HTTP helpers
        // ══════════════════════════════════════════════════════════════════════════

        /// <summary>POST JSON and return the response body string. Throws on network error.</summary>
        private async Task<string> PostJson(string url, string bodyJson,
            Dictionary<string, string> extraHeaders = null)
        {
            var (_, body) = await SendPostJson(url, bodyJson, extraHeaders);
            return body;
        }

        private async Task<(int statusCode, string body)> SendPostJson(
            string url, string bodyJson, Dictionary<string, string> extraHeaders)
        {
            using var req = new UnityWebRequest(url, "POST");
            var bytes = Encoding.UTF8.GetBytes(bodyJson);
            req.uploadHandler   = new UploadHandlerRaw(bytes);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");

            if (extraHeaders != null)
                foreach (var h in extraHeaders)
                    if (h.Key != "Content-Type")
                        req.SetRequestHeader(h.Key, h.Value);

            return await SendRequest(req, extraHeaders);
        }

        /// <summary>
        /// Sends a UnityWebRequest and returns (statusCode, responseBody).
        /// Uses a TaskCompletionSource to bridge Unity's coroutine model to async/await.
        /// Aborts after <paramref name="timeoutSeconds"/> so a stuck/unreachable host can't hang forever.
        /// On network error or non-2xx response (outside Editor/Test), reports full request/response
        /// context to Firebase Crashlytics via FirebaseReporter.ReportApiError.
        /// </summary>
        private static Task<(int, string)> SendRequest(
            UnityWebRequest req,
            Dictionary<string, string> requestHeadersForLog = null,
            int timeoutSeconds = DefaultRequestTimeoutSeconds)
        {
            var tcs = new TaskCompletionSource<(int, string)>();
            req.timeout = timeoutSeconds;
            var requestTimeUtc = DateTime.UtcNow;

            req.SendWebRequest().completed += _ =>
            {
                var responseTimeUtc = DateTime.UtcNow;
                var isNetworkError = req.result == UnityWebRequest.Result.ConnectionError ||
                                      req.result == UnityWebRequest.Result.DataProcessingError;
                var statusCode = (int)req.responseCode;
                var isHttpError = !isNetworkError && (statusCode != 200);

                if (isNetworkError)
                {
                    // "Cannot connect to destination host" with the server seeing no incoming
                    // connection at all almost always means the OS routed this request over the
                    // wrong network interface (e.g. cellular data instead of the LAN Wi-Fi), not
                    // that the server was actually unreachable. Application.internetReachability
                    // reports which transport Unity/Android currently considers active, which is
                    // the cheapest way to confirm that without adb.
                    LogManager.LogWarning(
                        $"[ServerApiCall] network error for {req.method} {req.url}: '{req.error}' " +
                        $"(durationMs={(responseTimeUtc - requestTimeUtc).TotalMilliseconds:F0}, " +
                        $"internetReachability={Application.internetReachability})");
                }

                if ((isNetworkError || isHttpError) && ShouldReportToCrashlytics(req.url))
                {
                    var responseBodyText = isNetworkError ? null : ReadResponseText(req);

                    // Standalone diagnostic line, separate from FirebaseReporter's combined dump below —
                    // makes it easy to confirm from Logcat alone whether the response body was actually
                    // captured, without hunting through (or losing) the tail of a long multi-section log.
                    LogManager.LogWarning(
                        $"[ServerApiCall] raw response body for {req.method} {req.url} " +
                        $"(status {statusCode}, {responseBodyText?.Length ?? -1} chars): {responseBodyText}");

                    if (!IsExpectedGoogleAlreadyLinkedError(responseBodyText))
                    {
                        FirebaseReporter.ReportApiError(new ApiCallContext
                        {
                            Method            = req.method,
                            Url               = req.url,
                            RequestHeaders    = requestHeadersForLog,
                            RequestBody       = TryDecodeUploadBody(req),
                            RequestTimeUtc    = requestTimeUtc,
                            ResponseTimeUtc   = responseTimeUtc,
                            StatusCode        = isNetworkError ? (int?)null : statusCode,
                            ResponseHeaders   = isNetworkError ? null : req.GetResponseHeaders(),
                            ResponseBody      = responseBodyText,
                            Exception         = isNetworkError ? new Exception(req.error) : null,
                        });
                    }
                }

                if (isNetworkError)
                {
                    tcs.SetException(new Exception(req.error));
                }
                else
                {
                    tcs.SetResult((statusCode, ReadResponseText(req) ?? ""));
                }
            };

            return tcs.Task;
        }

        /// <summary>
        /// Response body as text, or null when the handler can't produce one.
        /// DownloadHandlerFile (used by DownloadAudioToFile, which streams straight to disk and
        /// therefore keeps nothing in memory) throws NotSupportedException from both .text and
        /// .data, so it must never be read blindly here — every request funnels through SendRequest,
        /// including the error/Crashlytics path.
        /// </summary>
        private static string ReadResponseText(UnityWebRequest req)
        {
            if (req.downloadHandler == null || req.downloadHandler is DownloadHandlerFile) return null;
            try
            {
                return req.downloadHandler.text;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[ServerApiCall] could not read response body for {req.url}: {ex.Message}");
                return null;
            }
        }

        /// <summary>Production-only gate for Crashlytics reporting (mirrors LogServerError's editor/test check).</summary>
        private static bool ShouldReportToCrashlytics(string url)
            => AppConfig.IsProd
               && !string.IsNullOrEmpty(url)
               && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
               && string.IsNullOrEmpty(CheatServerUrl);

        /// <summary>
        /// "Google account already linked elsewhere" (HTTP 409 on link/force_login, see
        /// ParseResponseWithStatus's 409 branch) is an expected, user-facing outcome of the
        /// link flow — not a bug — so it's excluded from Crashlytics to avoid drowning real
        /// failures in noise. Matched via a raw substring check on the response body since the
        /// error code is checked here before any JSON parsing happens.
        /// </summary>
        private static bool IsExpectedGoogleAlreadyLinkedError(string responseBody)
            => !string.IsNullOrEmpty(responseBody) &&
               responseBody.Contains(ErrorCodes.GoogleAccountAlreadyLinked);

        private static string TryDecodeUploadBody(UnityWebRequest req)
        {
            try
            {
                var data = req.uploadHandler?.data;
                return data != null ? Encoding.UTF8.GetString(data) : null;
            }
            catch
            {
                return null;
            }
        }

        // ══════════════════════════════════════════════════════════════════════════
        // Response parsing
        // ══════════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Full status-code-aware response parsing. Mirrors parseResponse() in TypeScript
        /// including 401→kick, 409, 400, 500 handling.
        /// Used by Push, Pull, ChangeName, Leaderboard, GetAudioConfig, GoogleApi.
        /// </summary>
        private ApiResponse<T> ParseResponseWithStatus<T>(int statusCode, string json)
        {
            if (statusCode != 200 && (string.IsNullOrEmpty(json) ||
                !json.TrimStart().StartsWith("{")))
                return ApiResponse<T>.Fail(ErrorCodes.InvalidResponse, "Invalid response format");

            JObject obj;
            try { obj = JObject.Parse(json); }
            catch { return ApiResponse<T>.Fail(ErrorCodes.InvalidResponse, "Invalid JSON"); }

            if (statusCode == 200)
            {
                var dataToken = obj["data"];
                T data = dataToken != null ? dataToken.ToObject<T>() : default;
                return ApiResponse<T>.Ok(data);
            }

            // Determine error code from HTTP status (mirrors parseResponse in TS)
            string errorCode;
            string errorMsg;

            switch (statusCode)
            {
                case 400:
                    // TODO(backend): confirm the INVALID_REQUEST_DATA body shape — assumed to be
                    // {"error":{"code":"INVALID_REQUEST_DATA","message":"..."}} like USERNAME_EXISTS.
                    var bodyCode = obj["error"]?["code"]?.Value<string>() ?? "";
                    var bodyMsg  = obj["error"]?["message"]?.Value<string>();
                    switch (bodyCode)
                    {
                        case ErrorCodes.UsernameExists:
                            errorCode = ErrorCodes.UsernameExists;
                            errorMsg  = "Username already exists.";
                            break;
                        case ErrorCodes.InvalidRequestData:
                            errorCode = ErrorCodes.InvalidRequestData;
                            errorMsg  = string.IsNullOrEmpty(bodyMsg) ? "Invalid request data" : bodyMsg;
                            break;
                        default:
                            errorCode = ErrorCodes.ClientError;
                            errorMsg  = "Invalid request";
                            break;
                    }
                    break;
                case 401:
                    errorCode = ErrorCodes.Kick;
                    errorMsg  = "Your account has been logged in from another device.";
                    // HandleKicked now owns credential teardown (UserService.Kick) itself.
                    AuthManager.Instance?.HandleKicked(true);
                    break;
                case 403:
                    errorCode = ErrorCodes.AuthError;
                    errorMsg  = "Authentication required";
                    break;
                case 409:
                    errorCode = ErrorCodes.GoogleAccountAlreadyLinked;
                    errorMsg  = "This Google account is already linked to another user. Please load cloud data or use different account";
                    break;
                case 500:
                    errorCode = ErrorCodes.ServerError;
                    errorMsg  = "Unexpected server error";
                    break;
                default:
                    errorCode = ErrorCodes.UnknownError;
                    errorMsg  = "An unknown error occurred";
                    break;
            }

            // Override with body error if present (mirrors TS: if (data.error) { ... })
            var bodyErr = obj["error"];
            if (bodyErr != null)
            {
                errorCode = bodyErr["code"]?.Value<string>()    ?? errorCode;
                errorMsg  = bodyErr["message"]?.Value<string>() ?? errorMsg;
            }

            return ApiResponse<T>.Fail(errorCode, errorMsg);
        }

        // ══════════════════════════════════════════════════════════════════════════
        // Utility helpers
        // ══════════════════════════════════════════════════════════════════════════

        private static string GetPlatformString()
            => Application.platform == RuntimePlatform.IPhonePlayer ? "ios" : "android";

        // ── Google operation config ────────────────────────────────────────────────

        private class GoogleOpConfig
        {
            public string Endpoint         { get; set; }
            public string LogMessage       { get; set; }
            public string ErrorCode        { get; set; }
            public bool   UseClientSecret  { get; set; }
        }

        private static GoogleOpConfig GetGoogleOperationConfig(string operation)
        {
            return operation switch
            {
                "link" => new GoogleOpConfig
                {
                    Endpoint        = "link_google",
                    LogMessage      = "Linking",
                    ErrorCode       = ErrorCodes.LinkGoogleError,
                    UseClientSecret = true
                },
                "login" => new GoogleOpConfig
                {
                    Endpoint        = "login_google_v2",
                    LogMessage      = "Login with",
                    ErrorCode       = ErrorCodes.LinkGoogleError,
                    UseClientSecret = false
                },
                "force_login" => new GoogleOpConfig
                {
                    Endpoint        = "force_login_google",
                    LogMessage      = "Force linking",
                    ErrorCode       = ErrorCodes.ForceLinkGoogleError,
                    UseClientSecret = false
                },
                "unlink" => new GoogleOpConfig
                {
                    Endpoint        = "un_link_google",
                    LogMessage      = "Unlinking",
                    ErrorCode       = ErrorCodes.LinkGoogleError,
                    UseClientSecret = true
                },
                _ => null
            };
        }

        // ── Apple operation config ─────────────────────────────────────────────────

        private class AppleOpConfig
        {
            public string Endpoint         { get; set; }
            public string LogMessage       { get; set; }
            public string ErrorCode        { get; set; }
            public bool   UseClientSecret  { get; set; }
        }

        private static AppleOpConfig GetAppleOperationConfig(string operation)
        {
            return operation switch
            {
                "link" => new AppleOpConfig
                {
                    Endpoint        = "link_apple",
                    LogMessage      = "Linking",
                    ErrorCode       = ErrorCodes.LinkAppleError,
                    UseClientSecret = true
                },
                "login" => new AppleOpConfig
                {
                    Endpoint        = "login_apple_v2",
                    LogMessage      = "Login with",
                    ErrorCode       = ErrorCodes.LinkAppleError,
                    UseClientSecret = false
                },
                "force_login" => new AppleOpConfig
                {
                    Endpoint        = "force_login_apple",
                    LogMessage      = "Force linking",
                    ErrorCode       = ErrorCodes.ForceLinkAppleError,
                    UseClientSecret = false
                },
                "unlink" => new AppleOpConfig
                {
                    Endpoint        = "un_link_apple",
                    LogMessage      = "Unlinking",
                    ErrorCode       = ErrorCodes.LinkAppleError,
                    UseClientSecret = true
                },
                _ => null
            };
        }
    }
}

