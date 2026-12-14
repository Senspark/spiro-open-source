using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;

namespace Spiro.Shared
{
    // Static singleton that wraps IGameAnalytics.
    // Created by LoadingSceneManager at boot. Access via AnalyticsManager.Instance.
    // Platform selection: UNITY_EDITOR → EditorAnalytics, device → MobileGameAnalytics.
    public class AnalyticsManager
    {
        public static AnalyticsManager Instance { get; private set; }

        /// <summary>Firebase user property holding this account's user name.</summary>
        public const string UserPropertyUserName = "user_name";

        // How long we keep waiting for a user name at boot before giving up. A login that happens
        // later is still picked up through EventKey.UserLogin, so this only bounds the polling.
        private const int UserNameWaitTimeoutMs = 5 * 60 * 1000;
        private const int UserNamePollIntervalMs = 500;

        private IGameAnalytics _analytics;

        public AnalyticsManager()
        {
            Instance = this;
        }

        public async UniTask InitAsync()
        {
#if UNITY_EDITOR
            LogManager.Log("[AnalyticsManager] Using EditorAnalytics");
            _analytics = new EditorAnalytics();
#else
            LogManager.Log("[AnalyticsManager] Using MobileGameAnalytics");
            _analytics = new MobileGameAnalytics();
#endif
            // Re-apply the user name whenever an account signs in (first login, or a different
            // account after logout).
            EventManager.Instance.On(EventKey.UserLogin, HandleUserLogin);

            // Closes the app_open funnel: tracks foreground time / screens visited and fires
            // app_closed when the app is quit.
            AppSessionAnalytics.Bootstrap();

            // Fire-and-forget: the user name may not exist yet at boot.
            ApplyUserPropertiesAsync().Forget();
        }

        public void LogScreen(string screenName)
        {
            if (_analytics == null) { LogManager.LogWarning("[AnalyticsManager] LogScreen skipped — not initialized"); return; }
            _analytics.LogScreen(screenName);
        }

        public void LogEvent(AnalyticEvent analyticEventName, Dictionary<string, object> parameters = null)
        {
            LogManager.Log($"[AnalyticsManager] LogEvent: {analyticEventName.ToEventName()} {FormatParams(parameters)}");
            if (_analytics == null) { LogManager.LogWarning("[AnalyticsManager] LogEvent skipped — not initialized"); return; }
            _analytics.LogEvent(analyticEventName, parameters);
        }

        /// <summary>
        /// Logs an event by its final wire name. Reserved for names that can't be a fixed
        /// <see cref="AnalyticEvent"/> member (see <c>FunnelTrackingService</c>); everything else
        /// must go through the enum overload so it stays in <c>analytics_events.csv</c>.
        /// </summary>
        public void LogEvent(string eventName, Dictionary<string, object> parameters = null)
        {
            if (string.IsNullOrEmpty(eventName)) { LogManager.LogWarning("[AnalyticsManager] LogEvent skipped — empty event name"); return; }
            LogManager.Log($"[AnalyticsManager] LogEvent: {eventName} {FormatParams(parameters)}");
            if (_analytics == null) { LogManager.LogWarning("[AnalyticsManager] LogEvent skipped — not initialized"); return; }
            _analytics.LogEvent(eventName, parameters);
        }

        private static string FormatParams(Dictionary<string, object> parameters)
        {
            if (parameters == null || parameters.Count == 0) return "{}";
            return "{ " + string.Join(", ", parameters.Select(kv => $"{kv.Key}={kv.Value}")) + " }";
        }

        public void LogPurchase(string itemId, string itemName, float price = 0f, string currency = "USD", int quantity = 1)
        {
            if (_analytics == null) { LogManager.LogWarning("[AnalyticsManager] LogPurchase skipped — not initialized"); return; }
            _analytics.LogPurchase(itemId, itemName, price, currency, quantity);
        }

        public void TestCrash()
        {
            if (_analytics == null) { LogManager.LogWarning("[AnalyticsManager] TestCrash skipped — not initialized"); return; }
            _analytics.TestCrash();
        }

        /// <summary>
        /// Attribution leg (e.g. AppsFlyer) for AdsManager. Never null.
        /// </summary>
        public IAnalyticsSink Attribution =>
            _analytics?.Attribution ?? NullAnalyticsSink.Instance;

        public void SetUserProperty(string key, string value)
        {
            if (_analytics == null) { LogManager.LogWarning($"[AnalyticsManager] SetUserProperty skipped — not initialized ({key})"); return; }
            _analytics.SetUserProperty(key, value);
        }

        private async UniTaskVoid ApplyUserPropertiesAsync()
        {
            try
            {
                await ApplyUserNameAsync();
            }
            catch (Exception e)
            {
                LogManager.LogWarning($"[AnalyticsManager] ApplyUserPropertiesAsync error: {e.Message}");
            }
        }

        /// <summary>
        /// Waits for UserService to exist and to hold a user name, then publishes it.
        /// UserService is created *after* analytics in LoadingSceneManager, and for a returning
        /// user the name only appears once credentials are loaded from disk — hence the poll.
        /// </summary>
        private async UniTask ApplyUserNameAsync()
        {
            var waited = 0;
            while (string.IsNullOrEmpty(UserService.Instance?.GetUserName()))
            {
                if (waited >= UserNameWaitTimeoutMs)
                {
                    LogManager.LogWarning("[AnalyticsManager] Gave up waiting for a user name — will retry on login");
                    return;
                }
                await UniTask.Delay(UserNamePollIntervalMs);
                waited += UserNamePollIntervalMs;
            }

            PublishUserName();
        }

        private void HandleUserLogin()
        {
            PublishUserName();
        }

        private void PublishUserName()
        {
            var userName = UserService.Instance?.GetUserName();
            if (string.IsNullOrEmpty(userName)) return;
            SetUserProperty(UserPropertyUserName, userName);
        }
    }
}
