using System;
using System.Collections.Generic;
using UnityEngine;

namespace Spiro.Quest
{
    [Serializable]
    public struct MonthBadgePeriod
    {
        public int month;
        public int year;

        public MonthBadgePeriod(int month, int year)
        {
            this.month = month;
            this.year = year;
        }

        public override string ToString() => $"{year:D4}-{month:D2}";
    }

    public enum MonthlyBadgeType
    {
        January = 1,
        February = 2,
        March = 3,
        April = 4,
        May = 5,
        June = 6,
        July = 7,
        August = 8,
        September = 9,
        October = 10,
        November = 11,
        December = 12
    }

    [Serializable]
    public class MonthlyChallengeBadgeEntry
    {
        [Tooltip("Loại tháng (1 = Tháng 1, ..., 12 = Tháng 12)")]
        public MonthlyBadgeType month = MonthlyBadgeType.January;

        [Tooltip("Ảnh huy hiệu khi đã mở khóa/hoàn thành (Active)")]
        public Sprite activeSprite;

        [Tooltip("Ảnh huy hiệu khi chưa mở khóa (Inactive)")]
        public Sprite inactiveSprite;

        [Tooltip("Tên huy hiệu hoặc Localization Key (vd: quest_month_1)")]
        public string title;

        [Tooltip("Mô tả huy hiệu hoặc Localization Key (vd: quest_monthly_goal_desc)")]
        public string desc;
    }

    [CreateAssetMenu(fileName = "MonthlyChallengeBadgeConfig", menuName = "Config/Monthly Challenge Badge Config")]
    public class MonthlyChallengeBadgeConfig : ScriptableObject
    {
        [Header("Badges By Month")]
        [SerializeField]
        private List<MonthlyChallengeBadgeEntry> entries = new();

        [Header("Locked Badge Visual")]
        [SerializeField]
        private Sprite lockedBadgeSprite;

        public Sprite LockedBadgeSprite
        {
            get
            {
                if (lockedBadgeSprite != null) return lockedBadgeSprite;
                return Resources.Load<Sprite>("assets/export/Refactor/Daily/lock_blue");
            }
        }

        private Dictionary<MonthlyBadgeType, MonthlyChallengeBadgeEntry> _dict;

        private void EnsureDictionary()
        {
            if (_dict != null) return;
            _dict = new Dictionary<MonthlyBadgeType, MonthlyChallengeBadgeEntry>();
            if (entries != null)
            {
                foreach (var entry in entries)
                {
                    if (entry != null)
                        _dict[entry.month] = entry;
                }
            }
        }

        public MonthlyChallengeBadgeEntry GetBadge(MonthlyBadgeType type)
        {
            EnsureDictionary();
            return _dict.TryGetValue(type, out var entry) ? entry : null;
        }

        public MonthlyChallengeBadgeEntry GetBadge(int month)
        {
            if (month >= 1 && month <= 12)
                return GetBadge((MonthlyBadgeType)month);
            return null;
        }

        public MonthlyChallengeBadgeEntry GetBadgeByPeriod(string periodUtc)
        {
            if (string.IsNullOrEmpty(periodUtc)) return null;
            // Matches "yyyy-MM" format e.g. "2026-04"
            if (DateTime.TryParse(periodUtc + "-01", out var dt))
                return GetBadge(dt.Month);
            return null;
        }

        public Sprite GetActiveSprite(MonthlyBadgeType type) => GetBadge(type)?.activeSprite;
        public Sprite GetActiveSprite(int month) => GetBadge(month)?.activeSprite;

        public Sprite GetInactiveSprite(MonthlyBadgeType type) => GetBadge(type)?.inactiveSprite;
        public Sprite GetInactiveSprite(int month) => GetBadge(month)?.inactiveSprite;

        public IReadOnlyList<MonthlyChallengeBadgeEntry> Entries => entries;

#if UNITY_EDITOR
        private void OnValidate()
        {
            _dict = null;
        }

        private void Reset()
        {
            if (entries == null || entries.Count == 0)
            {
                entries = new List<MonthlyChallengeBadgeEntry>();
                for (int i = 1; i <= 12; i++)
                {
                    entries.Add(new MonthlyChallengeBadgeEntry
                    {
                        month = (MonthlyBadgeType)i,
                        title = $"quest_month_{i}",
                        desc = "quest_monthly_goal_desc"
                    });
                }
            }
        }
#endif
    }
}
