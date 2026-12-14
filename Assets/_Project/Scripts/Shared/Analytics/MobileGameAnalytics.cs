using System;
using System.Collections.Generic;
using AppsFlyerSDK;
using Cysharp.Threading.Tasks;
using Firebase.Analytics;
using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Mobile analytics implementation calling Firebase Analytics and AppsFlyer SDK directly.
    /// Events logged before Firebase finishes dependency resolution are queued (bounded) and
    /// replayed once ready. When Firebase or AppsFlyer keys/configs are absent, degrades to no-op.
    /// </summary>
    public class MobileGameAnalytics : IGameAnalytics
    {
        private const int MaxPendingEvents = 200;

        private static readonly HashSet<AnalyticEvent> AppsFlyerEvents = new()
        {
            AnalyticEvent.Register,
            AnalyticEvent.TutorialFirstPremiumComplete,
            AnalyticEvent.IapInitiated,
        };

        private static readonly HashSet<AnalyticEvent> AppsFlyerOncePerInstall = new()
        {
            AnalyticEvent.Register,
            AnalyticEvent.TutorialFirstPremiumComplete,
        };

        private readonly string _deviceId;
        private readonly IAnalyticsSink _appsFlyer;
        private bool _firebaseReady;

        private readonly Dictionary<string, string> _pendingUserProperties = new();
        private readonly List<(string name, Dictionary<string, object> parameters)> _pendingEvents = new();
        private readonly List<string> _pendingScreens = new();

        public IAnalyticsSink Attribution => _appsFlyer;

        public MobileGameAnalytics()
        {
            _deviceId = $"{SystemInfo.deviceModel} - {SystemInfo.deviceName}";
            LogManager.Log("[MobileAnalytics] Initializing...");

            _appsFlyer = CreateAppsFlyerSink();
            InitFirebaseAsync().Forget();
        }

        private static IAnalyticsSink CreateAppsFlyerSink()
        {
            var devKey = AppSecrets.AppsFlyerDevKey;
            var appId = AppSecrets.AppsFlyerIosAppId;
#if UNITY_IOS
            if (string.IsNullOrEmpty(appId))
            {
                LogManager.LogWarning("[MobileAnalytics] AppsFlyer disabled — appsFlyerIosAppId is not set in AppSecrets.json");
                return NullAnalyticsSink.Instance;
            }
#else
            appId = null;
#endif
            if (string.IsNullOrEmpty(devKey))
            {
                LogManager.LogWarning("[MobileAnalytics] AppsFlyer disabled — appsFlyerDevKey is not set in AppSecrets.json");
                return NullAnalyticsSink.Instance;
            }

#if UNITY_IOS
            const bool isDebug = false;
#else
            bool isDebug = !AppConfig.IsProd;
#endif
            InitializeAppsFlyerAsync(devKey, appId, isDebug).Forget();
            return new AppsFlyerSink();
        }

        private static async UniTaskVoid InitializeAppsFlyerAsync(string devKey, string appId, bool isDebug)
        {
            try
            {
                await AppsFlyer.enableDebug(isDebug);
                await AppsFlyer.init(devKey, appId);
                await AppsFlyer.start();
                LogManager.Log("[MobileAnalytics] AppsFlyer initialized.");
            }
            catch (Exception e)
            {
                LogManager.LogError($"[MobileAnalytics] AppsFlyer init failed: {e.Message}");
            }
        }

        private async UniTaskVoid InitFirebaseAsync()
        {
            try
            {
                var ready = await FirebaseBootstrap.EnsureInitializedAsync();
                if (!ready)
                {
                    LogManager.LogWarning("[MobileAnalytics] Firebase unavailable — Firebase events will not be sent this session.");
                    return;
                }

                _firebaseReady = true;
                LogManager.Log("[MobileAnalytics] Firebase ready");
                FlushPendingUserProperties();
                FlushPendingScreensAndEvents();
            }
            catch (Exception e)
            {
                LogManager.LogError($"[MobileAnalytics] Init failed: {e.Message}");
            }
        }

        public void SetUserProperty(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;

            if (!_firebaseReady)
            {
                _pendingUserProperties[key] = value;
                return;
            }

            ApplyUserProperty(key, value);
        }

        private void FlushPendingUserProperties()
        {
            if (_pendingUserProperties.Count == 0) return;
            foreach (var kv in _pendingUserProperties)
                ApplyUserProperty(kv.Key, kv.Value);
            _pendingUserProperties.Clear();
        }

        private void FlushPendingScreensAndEvents()
        {
            if (_pendingScreens.Count > 0)
            {
                foreach (var screen in _pendingScreens)
                    SendScreenToFirebase(screen);
                _pendingScreens.Clear();
            }

            if (_pendingEvents.Count > 0)
            {
                foreach (var (name, parameters) in _pendingEvents)
                    SendEventToFirebase(name, parameters);
                _pendingEvents.Clear();
            }
        }

        private static void ApplyUserProperty(string key, string value)
        {
            try
            {
                FirebaseAnalytics.SetUserProperty(key, value);
                LogManager.Log($"[MobileAnalytics] SetUserProperty: {key}={value}");
            }
            catch (Exception e)
            {
                LogManager.LogError($"[MobileAnalytics] SetUserProperty failed '{key}': {e.Message}");
            }
        }

        public void LogScreen(string screenName)
        {
            if (string.IsNullOrEmpty(screenName)) return;

            if (!_firebaseReady)
            {
                if (_pendingScreens.Count < MaxPendingEvents)
                    _pendingScreens.Add(screenName);
                return;
            }

            SendScreenToFirebase(screenName);
        }

        private static void SendScreenToFirebase(string screenName)
        {
            try
            {
                FirebaseAnalytics.LogEvent(
                    FirebaseAnalytics.EventScreenView,
                    new Parameter(FirebaseAnalytics.ParameterScreenName, screenName));
                LogManager.Log($"[MobileAnalytics] LogScreen: {screenName}");
            }
            catch (Exception e)
            {
                LogManager.LogError($"[MobileAnalytics] LogScreen failed '{screenName}': {e.Message}");
            }
        }

        public void LogEvent(AnalyticEvent analyticEventName, Dictionary<string, object> parameters = null)
        {
            var eventName = analyticEventName.ToEventName();
            LogEvent(eventName, parameters);

            if (!AppsFlyerEvents.Contains(analyticEventName)) return;
            try
            {
                var oncePerInstall = AppsFlyerOncePerInstall.Contains(analyticEventName);
                var sentKey = $"af_sent_{eventName}";
                if (oncePerInstall && PlayerPrefs.GetInt(sentKey, 0) == 1)
                {
                    LogManager.Log($"[MobileAnalytics] AppsFlyer skipped '{eventName}' — already sent this install");
                    return;
                }

                _appsFlyer.LogEvent(eventName, ToAppsFlyerParams(parameters));
                LogManager.Log($"[MobileAnalytics] AppsFlyer LogEvent: {eventName}{(_appsFlyer.IsEnabled ? "" : " (AppsFlyer disabled — not sent)")}");

                if (oncePerInstall && _appsFlyer.IsEnabled)
                {
                    PlayerPrefs.SetInt(sentKey, 1);
                    PlayerPrefs.Save();
                }
            }
            catch (Exception e)
            {
                LogManager.LogError($"[MobileAnalytics] AppsFlyer LogEvent failed '{eventName}': {e.Message}");
            }
        }

        public void LogEvent(string eventName, Dictionary<string, object> parameters = null)
        {
            var merged = MergeParams(parameters);
            if (!_firebaseReady)
            {
                if (_pendingEvents.Count < MaxPendingEvents)
                    _pendingEvents.Add((eventName, merged));
                return;
            }

            SendEventToFirebase(eventName, merged);
        }

        private static void SendEventToFirebase(string eventName, Dictionary<string, object> parameters)
        {
            try
            {
                var fbParams = ToFirebaseParams(parameters);
                if (fbParams.Length == 0)
                    FirebaseAnalytics.LogEvent(eventName);
                else
                    FirebaseAnalytics.LogEvent(eventName, fbParams);
                LogManager.Log($"[MobileAnalytics] LogEvent: {eventName}");
            }
            catch (Exception e)
            {
                LogManager.LogError($"[MobileAnalytics] LogEvent failed '{eventName}': {e.Message}");
            }
        }

        public void LogPurchase(string itemId, string itemName, float price = 0f, string currency = "USD", int quantity = 1)
        {
            LogEvent("purchase", new Dictionary<string, object>
            {
                { "item_id",   itemId },
                { "item_name", itemName },
                { "price",     price },
                { "currency",  currency },
                { "quantity",  quantity },
            });
        }

        public void TestCrash()
        {
            LogManager.LogError("[MobileAnalytics] TestCrash called");
        }

        private static Parameter[] ToFirebaseParams(Dictionary<string, object> parameters)
        {
            if (parameters == null || parameters.Count == 0)
                return Array.Empty<Parameter>();

            var list = new List<Parameter>(parameters.Count);
            foreach (var kv in parameters)
            {
                if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;
                switch (kv.Value)
                {
                    case long l:
                        list.Add(new Parameter(kv.Key, l));
                        break;
                    case int i:
                        list.Add(new Parameter(kv.Key, (long)i));
                        break;
                    case double d:
                        list.Add(new Parameter(kv.Key, d));
                        break;
                    case float f:
                        list.Add(new Parameter(kv.Key, (double)f));
                        break;
                    case bool b:
                        list.Add(new Parameter(kv.Key, b ? 1L : 0L));
                        break;
                    default:
                        list.Add(new Parameter(kv.Key, kv.Value.ToString()));
                        break;
                }
            }
            return list.ToArray();
        }

        private static Dictionary<string, object> ToAppsFlyerParams(Dictionary<string, object> parameters)
        {
            var result = new Dictionary<string, object>();
            if (parameters == null) return result;
            foreach (var kv in parameters)
            {
                if (kv.Value == null) continue;
                result[kv.Key] = kv.Value is bool or int or long or float or double or string
                    ? kv.Value
                    : kv.Value.ToString();
            }
            return result;
        }

        private Dictionary<string, object> MergeParams(Dictionary<string, object> extra)
        {
            var result = new Dictionary<string, object>
            {
                { "device", _deviceId },
            };
            if (extra != null)
                foreach (var kv in extra)
                    result[kv.Key] = kv.Value;
            return result;
        }

        private sealed class AppsFlyerSink : IAnalyticsSink
        {
            public bool IsEnabled => true;

            public void LogEvent(string eventName, Dictionary<string, object> parameters = null)
            {
                var dict = new Dictionary<string, string>();
                if (parameters != null)
                {
                    foreach (var kv in parameters)
                    {
                        if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null)
                            dict[kv.Key] = kv.Value.ToString();
                    }
                }
                _ = AppsFlyer.logEvent(eventName, dict);
            }

            public void LogAdRevenue(string networkName, string adUnitId, string adFormat, string placement, double revenue, string currency = "USD")
            {
                try
                {
                    var adRevenueData = new AFAdRevenueData(
                        networkName ?? string.Empty,
                        MediationNetwork.ApplovinMax,
                        string.IsNullOrEmpty(currency) ? "USD" : currency,
                        revenue);

                    var extra = new Dictionary<string, string>();
                    if (!string.IsNullOrEmpty(adUnitId)) extra[AdRevenueScheme.AD_UNIT] = adUnitId;
                    if (!string.IsNullOrEmpty(adFormat)) extra[AdRevenueScheme.AD_TYPE] = adFormat;
                    if (!string.IsNullOrEmpty(placement)) extra[AdRevenueScheme.PLACEMENT] = placement;

                    _ = AppsFlyer.logAdRevenue(adRevenueData, extra);
                }
                catch (Exception ex)
                {
                    LogManager.LogWarning($"[MobileAnalytics] AppsFlyer logAdRevenue failed: {ex.Message}");
                }
            }
        }
    }
}
