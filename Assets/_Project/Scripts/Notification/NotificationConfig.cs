using System;
using System.Collections.Generic;
using UnityEngine;

namespace Spiro.Notification
{
    [Serializable]
    public class NotificationMessage
    {
        public string title;
        public string description;
        public string emotion;
    }

    [Serializable]
    public class NotificationTriggerRule
    {
        public string id;
        public string triggerCondition; // e.g. "Tank is empty", "Play Mode Calm"
        
        [Header("Scheduling Logic")]
        public bool isFixedTime; // true for Gameplay modes (e.g. 19:00)
        public int fixedHour;
        public int fixedMinute;
        public int fixedDaysOffset; // 0 for today/tomorrow, N for N days from now
        public int fixedDayOfMonth; // 0 for disabled. 1-31 for a specific day of the month.
        public float firstDelayHours; // e.g. 6 hours (used if !isFixedTime)
        public float repeatDelayHoursMin; // e.g. 72 hours (3 days)
        public float repeatDelayHoursMax; // e.g. 168 hours (7 days)
        public int maxTriggers; // 0 means unlimited
        
        [Header("Messages (Randomized)")]
        public List<NotificationMessage> messages;

        [Header("Appearance")]
        public string characterName;
        public string iconName;
    }

    [Serializable]
    public class NotificationCategory
    {
        public string categoryName; // e.g. "Decor", "Gameplay"
        public List<NotificationTriggerRule> triggers;
    }

    [CreateAssetMenu(fileName = "NotificationData", menuName = "Spiro/Notification/NotificationDataConfig")]
    public class NotificationConfig : ScriptableObject
    {
        public List<NotificationCategory> categories;
        
        [Header("Feature Settings")]
        public int CloseToNextRankThreshold = 100;
    }
}
