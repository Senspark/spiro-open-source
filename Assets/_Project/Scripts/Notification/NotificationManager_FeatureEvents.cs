using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Notification
{
    public partial class NotificationManager
    {
        const int BaseEventId = 5000;
        const int MaxEventId = 5999;
        
        private NotificationConfig _featureConfig;
        private Dictionary<string, int> _lastScheduledDelay = new Dictionary<string, int>();

        public void LoadFeatureConfig()
        {
            if (_featureConfig == null)
            {
                _featureConfig = Resources.Load<NotificationConfig>("NotificationData");
                if (_featureConfig == null)
                {
                    LogManager.LogWarning($"{Tag} NotificationData ScriptableObject not found in Resources!");
                }
            }
        }

        public NotificationTriggerRule GetRule(string eventId)
        {
            if (_featureConfig == null) LoadFeatureConfig();
            if (_featureConfig == null) return null;

            foreach (var cat in _featureConfig.categories)
            {
                foreach (var rule in cat.triggers)
                {
                    if (rule.id == eventId) return rule;
                }
            }
            return null;
        }

        public void ScheduleFeatureEvent(string eventId, Dictionary<string, string> context = null)
        {
            if (!_serviceReady)
            {
                LogManager.LogWarning($"{Tag} Service not initialized. Cannot schedule event {eventId}.");
                return;
            }

            if (!SaveManager.Get<SettingsSaveData>().notification)
            {
                LogManager.Log($"{Tag} Notifications disabled in settings. Skipping schedule for {eventId}.");
                return;
            }

            var rule = GetRule(eventId);
            if (rule == null)
            {
                LogManager.LogWarning($"{Tag} Event {eventId} not found in ScriptableObject config.");
                return;
            }

            var save = SaveManager.Get<NotificationsSaveData>();
            if (save.lastTriggeredTimes == null) save.lastTriggeredTimes = new Dictionary<string, string>();
            if (save.activeEventIds == null) save.activeEventIds = new Dictionary<string, int>();

            // 1. Determine Target Time
            DateTime virtualNow = DateTime.Now.AddSeconds(CheatManager.NotificationOffsetSeconds);
            DateTime targetTime = virtualNow;
            int delaySeconds = 0;

            bool hasTriggeredBefore = save.lastTriggeredTimes.TryGetValue(eventId, out string lastTimeString);
            DateTime lastTarget = DateTime.MinValue;
            if (hasTriggeredBefore)
            {
                DateTime.TryParse(lastTimeString, out lastTarget);
            }
            
            if (rule.isFixedTime)
            {
                if (rule.fixedDayOfMonth > 0)
                {
                    // Calculate target time on specific day of current month
                    int daysInMonth = DateTime.DaysInMonth(virtualNow.Year, virtualNow.Month);
                    int targetDay = Mathf.Clamp(rule.fixedDayOfMonth, 1, daysInMonth);
                    
                    targetTime = new DateTime(virtualNow.Year, virtualNow.Month, targetDay, rule.fixedHour, rule.fixedMinute, 0);
                    
                    // If already passed in current month, schedule for NEXT month
                    if (targetTime.AddSeconds(60) < virtualNow)
                    {
                        var nextMonth = virtualNow.AddMonths(1);
                        int nextMonthDays = DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month);
                        int nextMonthTargetDay = Mathf.Clamp(rule.fixedDayOfMonth, 1, nextMonthDays);
                        targetTime = new DateTime(nextMonth.Year, nextMonth.Month, nextMonthTargetDay, rule.fixedHour, rule.fixedMinute, 0);
                    }
                }
                else
                {
                    targetTime = new DateTime(virtualNow.Year, virtualNow.Month, virtualNow.Day, rule.fixedHour, rule.fixedMinute, 0);
                    // If virtualNow has passed the targetTime by more than 60 seconds, skip to tomorrow.
                    while (targetTime.AddSeconds(60) < virtualNow)
                    {
                        targetTime = targetTime.AddDays(1);
                    }
                    
                    // Add fixed days offset (e.g. for re-engagement)
                    if (rule.fixedDaysOffset > 0)
                    {
                        DateTime baseDate = virtualNow.Date;
                        targetTime = new DateTime(baseDate.Year, baseDate.Month, baseDate.Day, rule.fixedHour, rule.fixedMinute, 0).AddDays(rule.fixedDaysOffset);
                    }
                }

                // For fixed-time events, delay is calculated purely from virtualNow so skipped ones don't fire.
                delaySeconds = Mathf.Max(0, Mathf.RoundToInt((float)(targetTime - virtualNow).TotalSeconds));
            }
            else
            {
                if (hasTriggeredBefore && lastTarget != DateTime.MinValue)
                {
                    if (lastTarget > DateTime.Now)
                    {
                        // Still pending in real time! Keep the same target time.
                        targetTime = lastTarget;
                    }
                    else
                    {
                        // Already fired in real time. Schedule the NEXT repeat notification.
                        float delayH = UnityEngine.Random.Range(rule.repeatDelayHoursMin, rule.repeatDelayHoursMax);
                        targetTime = DateTime.Now.AddHours(delayH);
                    }
                }
                else
                {
                    // First time ever.
                    targetTime = DateTime.Now.AddHours(rule.firstDelayHours);
                }

                // For dynamic events, we want the cheat to pop them if we fast-forward past them.
                delaySeconds = Mathf.Max(0, Mathf.RoundToInt((float)(targetTime - DateTime.Now).TotalSeconds) - CheatManager.NotificationOffsetSeconds);
            }

            // 2. Duplicate / Queue Check (cancel active one)
            if (save.activeEventIds.TryGetValue(eventId, out int existingId))
            {
                if (hasTriggeredBefore && targetTime == lastTarget && delaySeconds <= 0)
                {
                    if (_lastScheduledDelay.TryGetValue(eventId, out int lastDelay) && lastDelay <= 0)
                    {
                        LogManager.Log($"{Tag} Event {eventId} already scheduled with <= 0 delay. Skipping reschedule to avoid spam.");
                        return;
                    }
                }

                CancelLocalNotifications(new List<int> { existingId });
                LogManager.Log($"{Tag} Cancelled existing notification {existingId} for {eventId}");
            }

            // 3. Pick random message
            if (rule.messages == null || rule.messages.Count == 0)
            {
                LogManager.LogWarning($"{Tag} Event {eventId} has no messages configured.");
                return;
            }
            
            var msg = rule.messages[UnityEngine.Random.Range(0, rule.messages.Count)];

            // 4. Assign ID and Schedule
            int newId = GenerateNewEventId(save.activeEventIds.Values);
            string title = FormatString(msg.title, context);
            string desc = FormatString(msg.description, context);

            ScheduleLocalNotification(newId, title, desc, Mathf.Max(1, delaySeconds));
            
            // 5. Save state
            save.activeEventIds[eventId] = newId;
            // Record when the notification is EXPECTED to trigger, so next time we calculate from there
            save.lastTriggeredTimes[eventId] = targetTime.ToString("O");
            SaveManager.Save(save);
            SaveManager.Flush();
            
            _lastScheduledDelay[eventId] = delaySeconds;

            LogManager.Log($"{Tag} Scheduled feature event {eventId} (id {newId}) with delay {delaySeconds}s");
        }

        public void ScheduleAllFixedTimeEvents()
        {
            if (!SaveManager.Get<SettingsSaveData>().notification) return;

            LoadFeatureConfig();
            if (_featureConfig == null) return;

            foreach (var cat in _featureConfig.categories)
            {
                // Only Phase 1 Gameplay daily reminders are unconditional.
                // Other fixed-time events (Streak, Leaderboard, Re-engagement) are conditionally scheduled by their respective Triggers.
                if (cat.categoryName != "Gameplay") continue;

                foreach (var rule in cat.triggers)
                {
                    if (rule.isFixedTime)
                    {
                        ScheduleFeatureEvent(rule.id);
                    }
                }
            }
            LogManager.Log($"{Tag} Scheduled all fixed-time feature events.");
        }

        public void CheatRefreshFeatureEvents()
        {
            _lastScheduledDelay.Clear();
            NotificationDecorTrigger.CheckAndScheduleDecorEvents();
            NotificationStreakTrigger.CheckAndScheduleStreakEvents();
            NotificationLeaderboardTrigger.CheckAndScheduleLeaderboardEvents();
            ScheduleAllFixedTimeEvents();
            LogManager.Log($"{Tag} CheatRefreshFeatureEvents executed. Cleared spam filter and rescheduled decor, streak, leaderboard & fixed-time events.");
        }

        public void CancelFeatureEvent(string eventId)
        {
            var save = SaveManager.Get<NotificationsSaveData>();
            if (save.activeEventIds != null && save.activeEventIds.TryGetValue(eventId, out int existingId))
            {
                if (_serviceReady)
                    CancelLocalNotifications(new List<int> { existingId });
                save.activeEventIds.Remove(eventId);
                SaveManager.Save(save);
                SaveManager.Flush();
                LogManager.Log($"{Tag} Cancelled feature event {eventId}");
            }
        }

        public void SuspendAllFeatureEvents()
        {
            if (!_serviceReady) return;
            var save = SaveManager.Get<NotificationsSaveData>();
            if (save.activeEventIds != null && save.activeEventIds.Count > 0)
            {
                CancelLocalNotifications(new List<int>(save.activeEventIds.Values));
                LogManager.Log($"{Tag} Suspended {save.activeEventIds.Count} feature events (App is in foreground).");
            }
        }

        private int GenerateNewEventId(IEnumerable<int> activeIds)
        {
            var activeSet = new HashSet<int>(activeIds);
            for (int i = BaseEventId; i <= MaxEventId; i++)
            {
                if (!activeSet.Contains(i)) return i;
            }
            return BaseEventId;
        }

        private string FormatString(string input, Dictionary<string, string> context)
        {
            if (string.IsNullOrEmpty(input) || context == null) return input;
            string result = input;
            foreach (var kvp in context)
            {
                result = result.Replace($"{{{kvp.Key}}}", kvp.Value);
            }
            return result;
        }

        public string CheatSendFeature(string eventId)
        {
            if (!_serviceReady)
            {
                LogManager.LogWarning($"{Tag} Service not initialized. Cannot test event {eventId}.");
                return null;
            }

            var rule = GetRule(eventId);
            if (rule == null || rule.messages == null || rule.messages.Count == 0)
            {
                LogManager.LogWarning($"{Tag} Cannot cheat send {eventId} because it is not found or has no messages.");
                return null;
            }

            if (eventId == "leaderboard_close_to_rank")
            {
                var myData = Spiro.Leaderboard.LeaderboardManager.Instance != null && Spiro.Leaderboard.LeaderboardManager.Instance.HasMySeasonData
                    ? Spiro.Leaderboard.LeaderboardManager.Instance.MyDataSeason
                    : null;

                if (myData != null && myData.rank == 1)
                {
                    LogManager.Log($"{Tag} CheatSendFeature: Bạn đang là Top 1 nên không nhận thông báo bám đuổi hạng.");
                    return "[Bỏ qua] Bạn đang là Top 1 nên không nhận thông báo bám đuổi hạng!";
                }

                if (myData == null || myData.rank <= 0)
                {
                    LogManager.Log($"{Tag} CheatSendFeature: Bạn chưa có thứ hạng (Rank 0/Unranked) trong mùa giải.");
                    return "[Bỏ qua] Bạn chưa có thứ hạng (Rank 0) trong mùa giải!";
                }
            }

            var mockContext = new Dictionary<string, string>
            {
                { "X", "99" },
                { "Rank", "1" },
                { "Username", "SpiroGamer" },
                { "Achievement Name", "Master of Zen" }
            };

            var realContext = NotificationLeaderboardTrigger.GetRealContext(eventId);
            if (realContext != null)
            {
                foreach (var kvp in realContext) mockContext[kvp.Key] = kvp.Value;
            }

            var msg = rule.messages[UnityEngine.Random.Range(0, rule.messages.Count)];
            int cheatId = UnityEngine.Random.Range(8000, 8999);
            string title = FormatString(msg.title, mockContext);
            string desc = FormatString(msg.description, mockContext);

            // Luôn lên lịch đúng 10 giây (bỏ qua NotificationOffsetSeconds) để test chuẩn
            ScheduleLocalNotification(cheatId, title, desc, 10);
            LogManager.Log($"{Tag} Cheat scheduled test notification {cheatId} for {eventId} in 10s: [{title}] {desc}");
            return $"[{title}]\n{desc}";
        }

        public void CheatSendAllMessages(string eventId)
        {
            if (!_serviceReady) return;
            var rule = GetRule(eventId);
            if (rule == null || rule.messages == null || rule.messages.Count == 0)
            {
                LogManager.LogWarning($"{Tag} Cannot cheat send all messages for {eventId} because it is not found or has no messages.");
                return;
            }

            if (eventId == "leaderboard_close_to_rank")
            {
                var myData = Spiro.Leaderboard.LeaderboardManager.Instance != null && Spiro.Leaderboard.LeaderboardManager.Instance.HasMySeasonData
                    ? Spiro.Leaderboard.LeaderboardManager.Instance.MyDataSeason
                    : null;

                if (myData != null && myData.rank <= 1)
                {
                    LogManager.Log($"{Tag} CheatSendAllMessages: Người chơi là Top 1 hoặc chưa có thứ hạng (Rank {myData?.rank ?? 0}). Bỏ qua.");
                    return;
                }
            }

            var mockContext = new Dictionary<string, string>
            {
                { "X", "99" },
                { "Rank", "1" },
                { "Username", "SpiroGamer" },
                { "Achievement Name", "Master of Zen" }
            };

            var realContext = NotificationLeaderboardTrigger.GetRealContext(eventId);
            if (realContext != null)
            {
                foreach (var kvp in realContext) mockContext[kvp.Key] = kvp.Value;
            }

            int delay = 10;
            for (int i = 0; i < rule.messages.Count; i++)
            {
                var msg = rule.messages[i];
                int cheatId = UnityEngine.Random.Range(8000, 8999);
                string title = FormatString(msg.title, mockContext);
                string desc = FormatString(msg.description, mockContext);
                ScheduleLocalNotification(cheatId, title, desc, delay);
                delay += 1; // Stagger by 1 second
            }
            LogManager.Log($"{Tag} Scheduled {rule.messages.Count} test notifications for {eventId}");
        }
    }
}
