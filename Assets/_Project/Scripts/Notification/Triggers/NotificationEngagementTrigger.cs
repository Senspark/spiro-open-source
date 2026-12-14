using Spiro.Shared;

namespace Spiro.Notification
{
    public static class NotificationEngagementTrigger
    {
        public static void CheckAndScheduleEngagementEvents()
        {
            if (NotificationManager.Instance == null) return;
            
            LogManager.Log("[EngagementTrigger] -> App is pausing/closing. Scheduling re-engagement.");
            
            NotificationManager.Instance.ScheduleFeatureEvent("reengagement_2_days");
            NotificationManager.Instance.ScheduleFeatureEvent("reengagement_5_days");
            NotificationManager.Instance.ScheduleFeatureEvent("reengagement_7_days");
        }

        public static void CancelEngagementEvents()
        {
            if (NotificationManager.Instance == null) return;
            
            LogManager.Log("[EngagementTrigger] -> App is active. Canceling re-engagement.");

            NotificationManager.Instance.CancelFeatureEvent("reengagement_2_days");
            NotificationManager.Instance.CancelFeatureEvent("reengagement_5_days");
            NotificationManager.Instance.CancelFeatureEvent("reengagement_7_days");
        }
    }
}
