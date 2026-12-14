using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Hidden, persistent MonoBehaviour that force-flushes SaveManager's dirty category files at
    /// the points where the process can be killed without warning (backgrounding on mobile,
    /// editor losing focus, or a normal quit). SaveManager.Flush() debounces its actual write by
    /// a short window, so these crash-risk moments call FlushImmediate() instead, to guarantee
    /// the write completes before the process might be killed.
    ///
    /// Created automatically by SaveManager's RuntimeInitializeOnLoadMethod bootstrap — no
    /// scene/prefab wiring needed.
    /// </summary>
    internal sealed class SaveManagerLifecycle : MonoBehaviour
    {
        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus)
            {
                // App is going to background. Schedule dynamic notifications right before saving.
                // This is needed to reschedule repeating events if their previous target time elapsed.
                Spiro.Notification.NotificationStreakTrigger.CheckAndScheduleStreakEvents();
                Spiro.Notification.NotificationLeaderboardTrigger.CheckAndScheduleLeaderboardEvents();
                Spiro.Notification.NotificationEngagementTrigger.CheckAndScheduleEngagementEvents();
                Spiro.Notification.NotificationDecorTrigger.CheckAndScheduleDecorEvents();
                Spiro.Notification.NotificationManager.Instance?.ScheduleAllFixedTimeEvents();
                SaveManager.FlushImmediate();
            }
            else
            {
                // App is in foreground.
                Spiro.Notification.NotificationEngagementTrigger.CancelEngagementEvents();
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            // Mirrors OnApplicationPause for the Editor / desktop platforms, where pause events
            // are unreliable but focus-loss reliably precedes the user switching away.
            if (!hasFocus)
            {
                Spiro.Notification.NotificationStreakTrigger.CheckAndScheduleStreakEvents();
                Spiro.Notification.NotificationLeaderboardTrigger.CheckAndScheduleLeaderboardEvents();
                Spiro.Notification.NotificationEngagementTrigger.CheckAndScheduleEngagementEvents();
                SaveManager.FlushImmediate();
            }
            else
            {
                Spiro.Notification.NotificationEngagementTrigger.CancelEngagementEvents();
            }
        }

        private void OnApplicationQuit()
        {
            Spiro.Notification.NotificationStreakTrigger.CheckAndScheduleStreakEvents();
            Spiro.Notification.NotificationLeaderboardTrigger.CheckAndScheduleLeaderboardEvents();
            Spiro.Notification.NotificationEngagementTrigger.CheckAndScheduleEngagementEvents();
            SaveManager.FlushImmediate();
        }
    }
}
