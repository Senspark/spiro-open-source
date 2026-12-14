using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Spiro.Meditation;
using Spiro.Shared;
using UnityEngine;
#if UNITY_ANDROID
using Unity.Notifications.Android;
#elif UNITY_IOS
using Unity.Notifications.iOS;
#endif

namespace Spiro.Notification
{
    public partial class NotificationManager
    {
        public static NotificationManager Instance { get; private set; }

        // GroupNotify2 subscribes here. Fire with NotifyMeditationComplete().
        public static event Action OnUserCompleteMeditation;

        private const string Tag = "[Notification]";
        private const string AndroidChannelId = "spiro_reminders";

        private bool _serviceReady;
        private bool _initialized;
        private bool _callbacksRegistered;

        public async UniTask InitAsync()
        {
            Instance = this;
            await Initialize();
        }

        // ── Public API ─────────────────────────────────────────────────────────────

        public async UniTask Initialize()
        {
            LogManager.Log($"{Tag} Initialize called.");
            try
            {
                InitializePlatformCenter();
                _serviceReady = true;

                bool notifEnabled = SaveManager.Get<SettingsSaveData>().notification;
                LogManager.Log($"{Tag} Notification setting enabled={notifEnabled}");

                // Always hook triggers even if notif is currently off (so they start working when it's turned on)
                NotificationLeaderboardTrigger.Initialize();
                if (DailyManager.Instance != null)
                {
                    DailyManager.Instance.OnProgressChanged -= NotificationRewardTrigger.CheckAndScheduleRewardEvents;
                    DailyManager.Instance.OnProgressChanged += NotificationRewardTrigger.CheckAndScheduleRewardEvents;
                }

                if (!notifEnabled)
                {
                    LogManager.Log($"{Tag} Notifications disabled in settings — cancelling any existing.");
                    await DisableNotifications();
                    return;
                }

                _initialized = true;
                LogManager.Log($"{Tag} Launching SetupNotifications...");
                SetupNotifications().Forget();
            }
            catch (Exception e)
            {
                LogManager.LogError($"{Tag} Initialize failed with exception: {e}");
            }
        }

        public async UniTask SetupAll()
        {
            LogManager.Log($"{Tag} SetupAll called.");
            if (!_initialized) { LogManager.Log($"{Tag} Initialize() not yet complete — SetupAll skipped (Initialize will handle it)."); return; }
            if (!_serviceReady) { LogManager.LogWarning($"{Tag} Service not initialized. Skipping SetupAll."); return; }
            await SetupNotifications();
        }

        public async UniTask<bool> RequestPermissionAsync()
        {
            LogManager.Log($"{Tag} RequestPermissionAsync called.");
            var d = SaveManager.Get<NotificationsSaveData>();
            d.permissionAsked = false;
            SaveManager.Save(d);
            SaveManager.Flush();

            bool granted = false;
            if (_serviceReady)
            {
#if UNITY_EDITOR
                LogManager.Log($"{Tag} Bypassing AskPermission in Editor.");
                granted = true;
#else
                granted = await AskPermissionPlatformAsync();
                if (!granted)
                {
                    LogManager.Log($"{Tag} OS Permission denied or previously denied. Opening Settings...");
                    Application.OpenURL("app-settings:");
                }
#endif
            }
            await SetupAll();
            return granted;
        }

        public async UniTask DisableNotifications()
        {
            LogManager.Log($"{Tag} DisableNotifications called.");
            if (!_serviceReady) { LogManager.LogWarning($"{Tag} Service not initialized. Skipping DisableNotifications."); return; }

            var d = SaveManager.Get<NotificationsSaveData>();
            var allIds = new List<int>();

            if (d.activeEventIds != null) allIds.AddRange(d.activeEventIds.Values);
            for (int i = 5000; i <= 5999; i++) allIds.Add(i);
            for (int i = 8000; i <= 8999; i++) allIds.Add(i);
            for (int i = 1000; i <= 3050; i++) allIds.Add(i);

            LogManager.Log($"{Tag} Cancelling {allIds.Count} notification id(s)...");

            try
            {
                CancelAllLocalNotifications(allIds);
                LogManager.Log($"{Tag} CancelNotification done. Clearing saved keys...");

                d.activeEventIds = new();
                d.lastTriggeredTimes = new();
                SaveManager.Save(d);
                SaveManager.Flush();
                LogManager.Log($"{Tag} All notifications cancelled and data cleared.");
            }
            catch (Exception e)
            {
                LogManager.LogError($"{Tag} Failed to disable notifications: {e}");
            }

            await UniTask.CompletedTask;
        }

        private static string GroupNameForId(int id) => id switch
        {
            >= 5000 and <= 5999 => "feature",
            _                   => "unknown",
        };

        private static void LogNotificationOpened(int id, string extraData)
        {
            LogManager.Log($"{Tag} Notification clicked – id={id} extraData={extraData}");
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.NotificationOpened, new Dictionary<string, object>
            {
                { "notification_id", id },
                { "group",           GroupNameForId(id) },
                { "extra_data",      extraData ?? string.Empty },
            });
        }

        public static void NotifyMeditationComplete()
        {
            OnUserCompleteMeditation?.Invoke();
            NotificationStreakTrigger.CheckAndScheduleStreakEvents();
        }

        // ── Private ────────────────────────────────────────────────────────────────

        async UniTask SetupNotifications()
        {
            LogManager.Log($"{Tag} SetupNotifications started.");
            bool hasPermission = CanShowNotification();

            if (!hasPermission)
            {
                LogManager.LogWarning($"{Tag} Setup skipped — no permission. Permission must be requested explicitly via RequestPermissionAsync().");
                return;
            }

            LogManager.Log($"{Tag} Permission OK.");
            ScheduleAllFixedTimeEvents();
            await UniTask.CompletedTask;
        }

        // ── Platform integration (`com.unity.mobile.notifications`) ────────────────

        private void InitializePlatformCenter()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            AndroidNotificationCenter.Initialize();
            var channel = new AndroidNotificationChannel
            {
                Id = AndroidChannelId,
                Name = "Spiro Reminders",
                Importance = Importance.Default,
                Description = "Daily meditation and aquarium reminders",
            };
            AndroidNotificationCenter.RegisterNotificationChannel(channel);

            if (!_callbacksRegistered)
            {
                _callbacksRegistered = true;
                AndroidNotificationCenter.OnNotificationReceived += data =>
                {
                    if (data != null)
                        LogNotificationOpened(data.Id, data.Notification.IntentData);
                };
            }

            var lastIntent = AndroidNotificationCenter.GetLastNotificationIntent();
            if (lastIntent != null)
                LogNotificationOpened(lastIntent.Id, lastIntent.Notification.IntentData);
#elif UNITY_IOS && !UNITY_EDITOR
            if (!_callbacksRegistered)
            {
                _callbacksRegistered = true;
                iOSNotificationCenter.OnNotificationReceived += notif =>
                {
                    if (notif != null && int.TryParse(notif.Identifier, out var parsedId))
                        LogNotificationOpened(parsedId, notif.Data);
                };
            }

            var lastNotif = iOSNotificationCenter.GetLastRespondedNotification();
            if (lastNotif != null && int.TryParse(lastNotif.Identifier, out var lastId))
                LogNotificationOpened(lastId, lastNotif.Data);
#endif
        }

        private static bool CanShowNotification()
        {
#if UNITY_EDITOR
            return true;
#elif UNITY_ANDROID
            return AndroidNotificationCenter.UserPermissionToPost == PermissionStatus.Allowed;
#elif UNITY_IOS
            var settings = iOSNotificationCenter.GetNotificationSettings();
            return settings.AuthorizationStatus == AuthorizationStatus.Authorized
                || settings.AuthorizationStatus == AuthorizationStatus.Provisional;
#else
            return false;
#endif
        }

        private static async UniTask<bool> AskPermissionPlatformAsync()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (AndroidNotificationCenter.UserPermissionToPost == PermissionStatus.Allowed)
                return true;

            var req = new PermissionRequest();
            while (req.Status == PermissionStatus.RequestPending)
                await UniTask.Yield();
            return req.Status == PermissionStatus.Allowed;
#elif UNITY_IOS && !UNITY_EDITOR
            const AuthorizationOption options = AuthorizationOption.Alert | AuthorizationOption.Badge | AuthorizationOption.Sound;
            using var req = new AuthorizationRequest(options, true);
            while (!req.IsFinished)
                await UniTask.Yield();
            return req.Granted;
#else
            await UniTask.CompletedTask;
            return true;
#endif
        }

        private static void ScheduleLocalNotification(int id, string title, string description, int delaySeconds)
        {
            int safeDelay = Mathf.Max(1, delaySeconds);
#if UNITY_ANDROID && !UNITY_EDITOR
            var notification = new AndroidNotification
            {
                Title = title,
                Text = description,
                FireTime = DateTime.Now.AddSeconds(safeDelay),
            };
            AndroidNotificationCenter.SendNotificationWithExplicitID(notification, AndroidChannelId, id);
#elif UNITY_IOS && !UNITY_EDITOR
            var notification = new iOSNotification
            {
                Identifier = id.ToString(),
                Title = title,
                Body = description,
                ShowInForeground = true,
                Trigger = new iOSNotificationTimeIntervalTrigger
                {
                    TimeInterval = TimeSpan.FromSeconds(safeDelay),
                    Repeats = false,
                },
            };
            iOSNotificationCenter.ScheduleNotification(notification);
#endif
        }

        private static void CancelLocalNotifications(IEnumerable<int> ids)
        {
            if (ids == null) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            foreach (var id in ids)
                AndroidNotificationCenter.CancelNotification(id);
#elif UNITY_IOS && !UNITY_EDITOR
            foreach (var id in ids)
            {
                var key = id.ToString();
                iOSNotificationCenter.RemoveScheduledNotification(key);
                iOSNotificationCenter.RemoveDeliveredNotification(key);
            }
#endif
        }

        private static void CancelAllLocalNotifications(IEnumerable<int> ids)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            AndroidNotificationCenter.CancelAllNotifications();
#elif UNITY_IOS && !UNITY_EDITOR
            iOSNotificationCenter.RemoveAllScheduledNotifications();
            iOSNotificationCenter.RemoveAllDeliveredNotifications();
#else
            CancelLocalNotifications(ids);
#endif
        }
    }
}
