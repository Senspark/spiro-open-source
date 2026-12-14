using Spiro.Shared;
using UnityEngine;

namespace Spiro.Notification
{
    public static class NotificationRewardTrigger
    {
        public static void CheckAndScheduleRewardEvents()
        {
            if (NotificationManager.Instance == null || DailyManager.Instance == null) return;

            // 1. Walking Reward
            if (DailyManager.Instance.GetEligibleStepRewardCount() > 0)
            {
                LogManager.Log("[RewardTrigger] -> Scheduling walking_reward_ready and walking_reward_forgotten");
                NotificationManager.Instance.ScheduleFeatureEvent("walking_reward_ready");
                NotificationManager.Instance.ScheduleFeatureEvent("walking_reward_forgotten");
            }
            else
            {
                NotificationManager.Instance.CancelFeatureEvent("walking_reward_ready");
                NotificationManager.Instance.CancelFeatureEvent("walking_reward_forgotten");
            }

            // 2. Star Core Reward
            if (DailyManager.Instance.GetEligibleStarCoreRewardCount() > 0)
            {
                LogManager.Log("[RewardTrigger] -> Scheduling starcore_reward_ready and starcore_reward_forgotten");
                NotificationManager.Instance.ScheduleFeatureEvent("starcore_reward_ready");
                NotificationManager.Instance.ScheduleFeatureEvent("starcore_reward_forgotten");
            }
            else
            {
                NotificationManager.Instance.CancelFeatureEvent("starcore_reward_ready");
                NotificationManager.Instance.CancelFeatureEvent("starcore_reward_forgotten");
            }
        }
    }
}
