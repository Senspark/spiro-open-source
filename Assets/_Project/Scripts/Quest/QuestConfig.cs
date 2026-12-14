using System;
using System.Collections.Generic;
using UnityEngine;

namespace Spiro.Quest
{
    public enum QuestMetricType
    {
        EARN_STAR_CORES = 0,
        SESSION_COUNT = 1,
        MODE_SESSION_COUNT = 2,
        SUM_COMPLETED_DURATION_SECONDS = 3,
        SINGLE_MODE_SESSION_DURATION_SECONDS = 4
    }

    public enum QuestDifficulty
    {
        Easy = 0,
        Medium = 1,
        Hard = 2
    }

    public enum QuestDisplayUnit
    {
        RawCount = 0,
        MinutesFromSeconds = 1
    }

    [Serializable]
    public class QuestDefinition
    {
        public string questId;
        public string localizationKey;
        public int slotPosition;
        public QuestDifficulty difficulty;
        public QuestMetricType metric;
        public int targetValue;
        public int minSessionSeconds;
        public bool requireSpecificMode;
        public GameModeManager.GameMode targetMode;
        public int questPointsReward = 1;
        public QuestDisplayUnit displayUnit;
        public string iconResourcePath;
        public Sprite questIcon;

        public Sprite ResolveIcon()
        {
            if (questIcon != null) return questIcon;
            if (!string.IsNullOrEmpty(iconResourcePath))
                questIcon = Resources.Load<Sprite>(iconResourcePath);
            return questIcon;
        }
    }

    [Serializable]
    public class DailyScheduleEntry
    {
        public DayOfWeek dayOfWeekUtc;
        public string slot1QuestId = "Q21";
        public string slot2QuestId = "Q01";
        public string slot3QuestId = "Q22";
        public string slot1RewardStr = "10-Diamond";
        public string slot2RewardStr = "15-Diamond";
        public string slot3RewardStr = "25-Diamond,1-Landscape-Common";
    }

    [CreateAssetMenu(fileName = "QuestDatabase", menuName = "Spiro/Quest/Quest Database")]
    public class QuestDatabaseSO : ScriptableObject
    {
        [Header("Monthly Quest Settings")]
        public int monthlyTargetQuestPoints = 20;
        public string monthlyRewardStr = "";

        [Header("All 12 Quest Definitions")]
        public List<QuestDefinition> quests = new List<QuestDefinition>();

        [Header("7-Day UTC Schedule (Monday - Sunday)")]
        public List<DailyScheduleEntry> weeklySchedule = new List<DailyScheduleEntry>();

        private Dictionary<string, QuestDefinition> _questById;
        private Dictionary<DayOfWeek, DailyScheduleEntry> _scheduleByDay;

        public QuestDefinition GetQuest(string questId)
        {
            EnsureLookup();
            if (!string.IsNullOrEmpty(questId) && _questById.TryGetValue(questId, out var def))
                return def;
            return null;
        }

        public DailyScheduleEntry GetScheduleForDay(DayOfWeek dayOfWeek)
        {
            EnsureLookup();
            if (_scheduleByDay.TryGetValue(dayOfWeek, out var entry))
                return entry;
            return weeklySchedule.Count > 0 ? weeklySchedule[0] : null;
        }

        private void EnsureLookup()
        {
            if (_questById == null || _questById.Count != quests.Count)
            {
                _questById = new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase);
                foreach (var q in quests)
                {
                    if (q != null && !string.IsNullOrEmpty(q.questId))
                        _questById[q.questId] = q;
                }
            }

            if (_scheduleByDay == null || _scheduleByDay.Count != weeklySchedule.Count)
            {
                _scheduleByDay = new Dictionary<DayOfWeek, DailyScheduleEntry>();
                foreach (var s in weeklySchedule)
                {
                    if (s != null)
                        _scheduleByDay[s.dayOfWeekUtc] = s;
                }
            }
        }

        /// <summary>
        /// Loads QuestDatabase from Resources/Quest/QuestDatabase, or constructs the canonical
        /// 12-quest + 7-day UTC schedule database in memory if no asset is overridden.
        /// </summary>
        public static QuestDatabaseSO LoadOrCreateDefault()
        {
            var asset = Resources.Load<QuestDatabaseSO>("Quest/QuestDatabase");
            if (asset != null && asset.quests != null && asset.quests.Count > 0)
                return asset;

            var db = CreateInstance<QuestDatabaseSO>();
            db.PopulateDefaults();
            return db;
        }

        public void PopulateDefaults()
        {
            monthlyTargetQuestPoints = 20;
            monthlyRewardStr = "";

            const string IconStarCore = "assets/export/icon/Icon_Star_Core";
            const string IconAnyMode  = "assets/export/Refactor/ChooseMode/Icon_auto";
            const string IconFocus    = "assets/export/Refactor/ChooseMode/icon_focus";
            const string IconSleep    = "assets/export/Refactor/ChooseMode/icon_sleep";
            const string IconCalm     = "assets/export/Refactor/ChooseMode/icon_calm";

            quests = new List<QuestDefinition>
            {
                // ── Slot 1 (Fixed) ──
                new QuestDefinition
                {
                    questId             = "Q21",
                    localizationKey     = "quest_title_q21",
                    slotPosition        = 1,
                    difficulty          = QuestDifficulty.Easy,
                    metric              = QuestMetricType.EARN_STAR_CORES,
                    targetValue         = 20,
                    minSessionSeconds   = 0,
                    requireSpecificMode = false,
                    targetMode          = GameModeManager.GameMode.Calm,
                    questPointsReward   = 1,
                    displayUnit         = QuestDisplayUnit.RawCount,
                    iconResourcePath    = IconStarCore
                },

                // ── Slot 2 (Easy - 5 minutes in 1 session) ──
                new QuestDefinition
                {
                    questId             = "Q01",
                    localizationKey     = "quest_title_complete_5m",
                    slotPosition        = 2,
                    difficulty          = QuestDifficulty.Easy,
                    metric              = QuestMetricType.SESSION_COUNT,
                    targetValue         = 1,
                    minSessionSeconds   = 300,
                    requireSpecificMode = false,
                    targetMode          = GameModeManager.GameMode.Calm,
                    questPointsReward   = 1,
                    displayUnit         = QuestDisplayUnit.RawCount,
                    iconResourcePath    = IconAnyMode
                },
                new QuestDefinition
                {
                    questId             = "Q02",
                    localizationKey     = "quest_title_complete_5m",
                    slotPosition        = 2,
                    difficulty          = QuestDifficulty.Easy,
                    metric              = QuestMetricType.MODE_SESSION_COUNT,
                    targetValue         = 1,
                    minSessionSeconds   = 300,
                    requireSpecificMode = true,
                    targetMode          = GameModeManager.GameMode.Focus,
                    questPointsReward   = 1,
                    displayUnit         = QuestDisplayUnit.RawCount,
                    iconResourcePath    = IconFocus
                },
                new QuestDefinition
                {
                    questId             = "Q04",
                    localizationKey     = "quest_title_complete_5m",
                    slotPosition        = 2,
                    difficulty          = QuestDifficulty.Easy,
                    metric              = QuestMetricType.MODE_SESSION_COUNT,
                    targetValue         = 1,
                    minSessionSeconds   = 300,
                    requireSpecificMode = true,
                    targetMode          = GameModeManager.GameMode.Sleep,
                    questPointsReward   = 1,
                    displayUnit         = QuestDisplayUnit.RawCount,
                    iconResourcePath    = IconSleep
                },
                new QuestDefinition
                {
                    questId             = "Q17",
                    localizationKey     = "quest_title_complete_5m",
                    slotPosition        = 2,
                    difficulty          = QuestDifficulty.Easy,
                    metric              = QuestMetricType.MODE_SESSION_COUNT,
                    targetValue         = 1,
                    minSessionSeconds   = 300,
                    requireSpecificMode = true,
                    targetMode          = GameModeManager.GameMode.Calm,
                    questPointsReward   = 1,
                    displayUnit         = QuestDisplayUnit.RawCount,
                    iconResourcePath    = IconCalm
                },

                // ── Slot 3 (Medium - Accumulate 1200s / 20m) ──
                new QuestDefinition
                {
                    questId             = "Q06",
                    localizationKey     = "quest_title_accumulate_20m",
                    slotPosition        = 3,
                    difficulty          = QuestDifficulty.Medium,
                    metric              = QuestMetricType.SUM_COMPLETED_DURATION_SECONDS,
                    targetValue         = 1200,
                    minSessionSeconds   = 0,
                    requireSpecificMode = true,
                    targetMode          = GameModeManager.GameMode.Focus,
                    questPointsReward   = 1,
                    displayUnit         = QuestDisplayUnit.MinutesFromSeconds,
                    iconResourcePath    = IconFocus
                },
                new QuestDefinition
                {
                    questId             = "Q07",
                    localizationKey     = "quest_title_accumulate_20m",
                    slotPosition        = 3,
                    difficulty          = QuestDifficulty.Medium,
                    metric              = QuestMetricType.SUM_COMPLETED_DURATION_SECONDS,
                    targetValue         = 1200,
                    minSessionSeconds   = 0,
                    requireSpecificMode = true,
                    targetMode          = GameModeManager.GameMode.Sleep,
                    questPointsReward   = 1,
                    displayUnit         = QuestDisplayUnit.MinutesFromSeconds,
                    iconResourcePath    = IconSleep
                },
                new QuestDefinition
                {
                    questId             = "Q08",
                    localizationKey     = "quest_title_accumulate_20m",
                    slotPosition        = 3,
                    difficulty          = QuestDifficulty.Medium,
                    metric              = QuestMetricType.SUM_COMPLETED_DURATION_SECONDS,
                    targetValue         = 1200,
                    minSessionSeconds   = 0,
                    requireSpecificMode = true,
                    targetMode          = GameModeManager.GameMode.Calm,
                    questPointsReward   = 1,
                    displayUnit         = QuestDisplayUnit.MinutesFromSeconds,
                    iconResourcePath    = IconCalm
                },
                new QuestDefinition
                {
                    questId             = "Q22",
                    localizationKey     = "quest_title_accumulate_20m",
                    slotPosition        = 3,
                    difficulty          = QuestDifficulty.Medium,
                    metric              = QuestMetricType.SUM_COMPLETED_DURATION_SECONDS,
                    targetValue         = 1200,
                    minSessionSeconds   = 0,
                    requireSpecificMode = false,
                    targetMode          = GameModeManager.GameMode.Calm,
                    questPointsReward   = 1,
                    displayUnit         = QuestDisplayUnit.MinutesFromSeconds,
                    iconResourcePath    = IconAnyMode
                },

                // ── Slot 3 (Hard - 1200s / 20m in a single session) ──
                new QuestDefinition
                {
                    questId             = "Q09",
                    localizationKey     = "quest_title_single_session_20m",
                    slotPosition        = 3,
                    difficulty          = QuestDifficulty.Hard,
                    metric              = QuestMetricType.SINGLE_MODE_SESSION_DURATION_SECONDS,
                    targetValue         = 1200,
                    minSessionSeconds   = 1200,
                    requireSpecificMode = true,
                    targetMode          = GameModeManager.GameMode.Calm,
                    questPointsReward   = 1,
                    displayUnit         = QuestDisplayUnit.MinutesFromSeconds,
                    iconResourcePath    = IconCalm
                },
                new QuestDefinition
                {
                    questId             = "Q10",
                    localizationKey     = "quest_title_single_session_20m",
                    slotPosition        = 3,
                    difficulty          = QuestDifficulty.Hard,
                    metric              = QuestMetricType.SINGLE_MODE_SESSION_DURATION_SECONDS,
                    targetValue         = 1200,
                    minSessionSeconds   = 1200,
                    requireSpecificMode = true,
                    targetMode          = GameModeManager.GameMode.Focus,
                    questPointsReward   = 1,
                    displayUnit         = QuestDisplayUnit.MinutesFromSeconds,
                    iconResourcePath    = IconFocus
                },
                new QuestDefinition
                {
                    questId             = "Q11",
                    localizationKey     = "quest_title_single_session_20m",
                    slotPosition        = 3,
                    difficulty          = QuestDifficulty.Hard,
                    metric              = QuestMetricType.SINGLE_MODE_SESSION_DURATION_SECONDS,
                    targetValue         = 1200,
                    minSessionSeconds   = 1200,
                    requireSpecificMode = true,
                    targetMode          = GameModeManager.GameMode.Sleep,
                    questPointsReward   = 1,
                    displayUnit         = QuestDisplayUnit.MinutesFromSeconds,
                    iconResourcePath    = IconSleep
                }
            };

            weeklySchedule = new List<DailyScheduleEntry>
            {
                // Thứ Hai (Monday): Q21, Q02, Q06 | 10 Diamonds, 15 Diamonds, 25 Diamonds + 1 Common Decor
                new DailyScheduleEntry
                {
                    dayOfWeekUtc   = DayOfWeek.Monday,
                    slot1QuestId   = "Q21",
                    slot2QuestId   = "Q02",
                    slot3QuestId   = "Q06",
                    slot1RewardStr = "10-Diamond",
                    slot2RewardStr = "15-Diamond",
                    slot3RewardStr = "25-Diamond,1-Landscape-Common"
                },
                // Thứ Ba (Tuesday): Q21, Q17, Q08 | 10 Diamonds, 15 Diamonds, 25 Diamonds + 1 Common Fish
                new DailyScheduleEntry
                {
                    dayOfWeekUtc   = DayOfWeek.Tuesday,
                    slot1QuestId   = "Q21",
                    slot2QuestId   = "Q17",
                    slot3QuestId   = "Q08",
                    slot1RewardStr = "10-Diamond",
                    slot2RewardStr = "15-Diamond",
                    slot3RewardStr = "25-Diamond,1-Fish-Common"
                },
                // Thứ Tư (Wednesday): Q21, Q04, Q07 | 10 Diamonds, 15 Diamonds, 25 Diamonds + 1 Common Decor
                new DailyScheduleEntry
                {
                    dayOfWeekUtc   = DayOfWeek.Wednesday,
                    slot1QuestId   = "Q21",
                    slot2QuestId   = "Q04",
                    slot3QuestId   = "Q07",
                    slot1RewardStr = "10-Diamond",
                    slot2RewardStr = "15-Diamond",
                    slot3RewardStr = "25-Diamond,1-Landscape-Common"
                },
                // Thứ Năm (Thursday): Q21, Q02, Q10 | 10 Diamonds, 15 Diamonds, 25 Diamonds + 1 Common Fish
                new DailyScheduleEntry
                {
                    dayOfWeekUtc   = DayOfWeek.Thursday,
                    slot1QuestId   = "Q21",
                    slot2QuestId   = "Q02",
                    slot3QuestId   = "Q10",
                    slot1RewardStr = "10-Diamond",
                    slot2RewardStr = "15-Diamond",
                    slot3RewardStr = "25-Diamond,1-Fish-Common"
                },
                // Thứ Sáu (Friday): Q21, Q17, Q09 | 10 Diamonds, 15 Diamonds, 25 Diamonds + 1 Common Decor
                new DailyScheduleEntry
                {
                    dayOfWeekUtc   = DayOfWeek.Friday,
                    slot1QuestId   = "Q21",
                    slot2QuestId   = "Q17",
                    slot3QuestId   = "Q09",
                    slot1RewardStr = "10-Diamond",
                    slot2RewardStr = "15-Diamond",
                    slot3RewardStr = "25-Diamond,1-Landscape-Common"
                },
                // Thứ Bảy (Saturday): Q21, Q04, Q11 | 15 Diamonds, 25 Diamonds, 40 Diamonds + 1 Common Fish
                new DailyScheduleEntry
                {
                    dayOfWeekUtc   = DayOfWeek.Saturday,
                    slot1QuestId   = "Q21",
                    slot2QuestId   = "Q04",
                    slot3QuestId   = "Q11",
                    slot1RewardStr = "15-Diamond",
                    slot2RewardStr = "25-Diamond",
                    slot3RewardStr = "40-Diamond,1-Fish-Common"
                },
                // Chủ Nhật (Sunday): Q21, Q01, Q22 | 15 Diamonds, 25 Diamonds, 40 Diamonds + 1 Common Decor
                new DailyScheduleEntry
                {
                    dayOfWeekUtc   = DayOfWeek.Sunday,
                    slot1QuestId   = "Q21",
                    slot2QuestId   = "Q01",
                    slot3QuestId   = "Q22",
                    slot1RewardStr = "15-Diamond",
                    slot2RewardStr = "25-Diamond",
                    slot3RewardStr = "40-Diamond,1-Landscape-Common"
                }
            };

            _questById = null;
            _scheduleByDay = null;
            EnsureLookup();
        }
    }
}
