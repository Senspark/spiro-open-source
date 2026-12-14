using System.Collections.Generic;
using Spiro.Meditation;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Notification
{
    public static class NotificationStreakTrigger
    {
        public static void CheckAndScheduleStreakEvents()
        {
            if (NotificationManager.Instance == null || StreakManager.Instance == null) return;

            var streakData = StreakManager.Instance.GetStreak("meditation");
            int realCount = StreakManager.Instance.GetMeditationStreakCount();
            int activeCount = streakData.streakCount;
            bool playedToday = streakData.alreadyIncreaseToday;

            var context = new Dictionary<string, string>
            {
                { "X", realCount.ToString() }
            };

            // Trigger: Streak >= 2, no session today
            if (activeCount >= 2 && !playedToday)
            {
                LogManager.Log("[StreakTrigger] -> Scheduling streak_not_played_2000 and streak_not_played_2300");
                NotificationManager.Instance.ScheduleFeatureEvent("streak_not_played_2000", context);
                NotificationManager.Instance.ScheduleFeatureEvent("streak_not_played_2300", context);
            }
            else
            {
                NotificationManager.Instance.CancelFeatureEvent("streak_not_played_2000");
                NotificationManager.Instance.CancelFeatureEvent("streak_not_played_2300");
            }

            // Trigger: Lost streak (realCount >= 2 but activeCount == 0) and hasn't played today
            // Wait, if it's broken, activeCount is 0, realCount is the old streak.
            if (realCount >= 2 && activeCount == 0 && !playedToday)
            {
                LogManager.Log("[StreakTrigger] -> Scheduling streak_lost_0630");
                NotificationManager.Instance.ScheduleFeatureEvent("streak_lost_0630");
            }
            else
            {
                NotificationManager.Instance.CancelFeatureEvent("streak_lost_0630");
            }
        }
    }
}
