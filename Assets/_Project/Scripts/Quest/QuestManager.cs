using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Spiro.Inventory;
using Spiro.Shared;
using Spiro.Shop;
using UnityEngine;

namespace Spiro.Quest
{
    /// <summary>
    /// Singleton managing Daily Quests (3 slots rotating by UTC DayOfWeek),
    /// Monthly Quest point accumulation, chest reward granting, and UTC day/month rollovers.
    /// Persists exclusively to quest.sav via SaveManager.
    /// </summary>
    public class QuestManager
    {
        public static QuestManager Instance { get; private set; }

        public event Action OnQuestStateChanged;

        public QuestDatabaseSO Database { get; private set; }

        private QuestSaveData _saveData;
        private bool _isSubscribed;

        public QuestManager()
        {
            Instance = this;
        }

        public static QuestManager EnsureInstance()
        {
            if (Instance == null)
            {
                Instance = new QuestManager();
                Instance.InitSync();
            }
            else if (Instance.Database == null || Instance._saveData == null)
            {
                Instance.InitSync();
            }
            return Instance;
        }

        public void InitSync()
        {
            try
            {
                Database = QuestDatabaseSO.LoadOrCreateDefault();
                Load();
                BindEvents();
                CheckAndResetUtcPeriods(syncStarCoreFromDaily: true);
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[QuestManager] InitSync failed: {ex.Message}");
            }
        }

        public async UniTask InitAsync()
        {
            InitSync();
            await UniTask.CompletedTask;
        }

        private void Load()
        {
            try
            {
                _saveData = SaveManager.Get<QuestSaveData>();
                if (_saveData.dailySlots == null)
                    _saveData.dailySlots = new List<DailyQuestSlotProgress>();
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[QuestManager] Failed to load QuestSaveData, initializing fresh state: {ex.Message}");
                _saveData = new QuestSaveData();
                SaveManager.Save(_saveData);
            }
        }

        private void Save()
        {
            if (_saveData == null) return;
            SaveManager.Save(_saveData);
            SaveManager.Flush();
        }

        private void BindEvents()
        {
            if (_isSubscribed) return;
            _isSubscribed = true;

            RewardPopupController.OnSessionCompleted += HandleSessionCompleted;
            if (DailyManager.Instance != null)
            {
                DailyManager.Instance.OnProgressChanged += HandleDailyProgressChanged;
                DailyManager.Instance.OnDailyReset += HandleDailyMidnightReset;
            }
        }

        public void ClearData()
        {
            _saveData = new QuestSaveData();
            SaveManager.Save(_saveData);
            SaveManager.Flush();
            CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);
            OnQuestStateChanged?.Invoke();
        }

        // ══════════════════════════════════════════════════════════════════════════
        //  UTC TIME & PERIOD ROLLOVER
        // ══════════════════════════════════════════════════════════════════════════

        public DateTime EffectiveUtcNow
        {
            get
            {
                int offset = _saveData != null ? _saveData.cheatDayOffset : 0;
                return DateTime.UtcNow.AddDays(offset);
            }
        }

        public string CurrentDayUtcString => EffectiveUtcNow.ToString("yyyy-MM-dd");
        public string CurrentMonthUtcString => EffectiveUtcNow.ToString("yyyy-MM");

        public TimeSpan TimeUntilNextUtcDay
        {
            get
            {
                var now = EffectiveUtcNow;
                var nextMidnight = now.Date.AddDays(1);
                var diff = nextMidnight - now;
                return diff > TimeSpan.Zero ? diff : TimeSpan.Zero;
            }
        }

        public TimeSpan TimeUntilNextUtcMonth
        {
            get
            {
                var now = EffectiveUtcNow;
                var firstOfNextMonth = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
                var diff = firstOfNextMonth - now;
                return diff > TimeSpan.Zero ? diff : TimeSpan.Zero;
            }
        }

        /// <summary>
        /// True if the device clock has been rolled backwards before the last observed UTC date.
        /// </summary>
        public bool IsClockRolledBack()
        {
            if (_saveData == null || string.IsNullOrEmpty(_saveData.lastObservedUtcDate))
                return false;
            return string.CompareOrdinal(CurrentDayUtcString, _saveData.lastObservedUtcDate) < 0;
        }

        /// <summary>
        /// Checks whether the UTC day or UTC month has rolled over and resets Daily / Monthly
        /// state accordingly. Returns true if any state changed.
        /// </summary>
        public bool CheckAndResetUtcPeriods(bool syncStarCoreFromDaily = true)
        {
            if (!AppConfig.EnableQuestSystem || _saveData == null) return false;
            if (Database == null) Database = QuestDatabaseSO.LoadOrCreateDefault();

            string todayUtc = CurrentDayUtcString;
            string monthUtc = CurrentMonthUtcString;

            // Clock rollback guard: do not reset or advance progress while device date is behind lastObservedUtcDate
            if (!string.IsNullOrEmpty(_saveData.lastObservedUtcDate) &&
                string.CompareOrdinal(todayUtc, _saveData.lastObservedUtcDate) < 0)
            {
                LogManager.LogWarning($"[QuestManager] Clock rollback detected: current={todayUtc}, lastObserved={_saveData.lastObservedUtcDate}");
                return false;
            }

            bool dirty = false;

            if (string.CompareOrdinal(todayUtc, _saveData.lastObservedUtcDate) > 0)
            {
                _saveData.lastObservedUtcDate = todayUtc;
                dirty = true;
            }

            // Monthly reset at 00:00 UTC on the 1st of the month
            if (_saveData.monthlyPeriodUtc != monthUtc)
            {
                _saveData.monthlyPeriodUtc = monthUtc;
                _saveData.monthlyQuestPoints = 0;
                _saveData.isMonthlyRewardClaimed = false;
                dirty = true;
                LogManager.Log($"[QuestManager] Monthly quest reset for period {monthUtc}");
            }

            // Daily reset at 00:00 UTC every day (unclaimed chest rewards from previous day are lost)
            if (_saveData.dailyDateUtc != todayUtc || _saveData.dailySlots == null || _saveData.dailySlots.Count != 3)
            {
                _saveData.dailyDateUtc = todayUtc;
                RebuildDailySlotsForDay(EffectiveUtcNow.DayOfWeek);
                dirty = true;
                LogManager.Log($"[QuestManager] Daily quests initialized for {todayUtc} ({EffectiveUtcNow.DayOfWeek})");
            }

            // Sync Q21 (EARN_STAR_CORES) with DailyManager.Instance.StarCore when on the real UTC day
            if (syncStarCoreFromDaily && _saveData.cheatDayOffset == 0 && DailyManager.Instance != null)
            {
                if (UpdateStarCoreQuestProgressInternal(DailyManager.Instance.StarCore))
                    dirty = true;
            }

            if (dirty)
            {
                Save();
                OnQuestStateChanged?.Invoke();
            }

            return dirty;
        }

        private void RebuildDailySlotsForDay(DayOfWeek dayOfWeek)
        {
            var schedule = Database.GetScheduleForDay(dayOfWeek);
            string q1 = schedule != null ? schedule.slot1QuestId : "Q21";
            string q2 = schedule != null ? schedule.slot2QuestId : "Q01";
            string q3 = schedule != null ? schedule.slot3QuestId : "Q22";

            string r1 = schedule != null ? schedule.slot1RewardStr : "10-Diamond";
            string r2 = schedule != null ? schedule.slot2RewardStr : "15-Diamond";
            string r3 = schedule != null ? schedule.slot3RewardStr : "25-Diamond,1-Landscape-Common";

            _saveData.dailySlots = new List<DailyQuestSlotProgress>
            {
                new DailyQuestSlotProgress { slotIndex = 0, questId = q1, rewardStr = r1 },
                new DailyQuestSlotProgress { slotIndex = 1, questId = q2, rewardStr = r2 },
                new DailyQuestSlotProgress { slotIndex = 2, questId = q3, rewardStr = r3 },
            };
        }

        // ══════════════════════════════════════════════════════════════════════════
        //  PUBLIC QUERIES
        // ══════════════════════════════════════════════════════════════════════════

        public IReadOnlyList<DailyQuestSlotProgress> DailySlots
        {
            get
            {
                CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);
                return _saveData?.dailySlots ?? (IReadOnlyList<DailyQuestSlotProgress>)Array.Empty<DailyQuestSlotProgress>();
            }
        }

        public int MonthlyQuestPoints => _saveData?.monthlyQuestPoints ?? 0;
        public int MonthlyTargetQuestPoints => Database != null ? Database.monthlyTargetQuestPoints : 20;
        public bool IsMonthlyGoalReached => MonthlyQuestPoints >= MonthlyTargetQuestPoints;
        public bool IsMonthlyRewardClaimed => _saveData?.isMonthlyRewardClaimed ?? false;

        /// <summary>
        /// Checks whether the monthly challenge badge for a given month (1..12) is unlocked.
        /// Defaults to current UTC year if year is not specified.
        /// </summary>
        public bool IsMonthBadgeUnlocked(int month, int year = 0)
        {
            if (_saveData == null) return false;
            if (year <= 0) year = EffectiveUtcNow.Year;
            string period = $"{year:D4}-{month:D2}";
            if (period == _saveData.monthlyPeriodUtc)
                return IsMonthlyGoalReached || _saveData.isMonthlyRewardClaimed;
            return _saveData.claimedMonthlyPeriods != null && _saveData.claimedMonthlyPeriods.Contains(period);
        }

        /// <summary>
        /// Returns all unlocked month badges sorted from most recent (newest year/month) to oldest.
        /// </summary>
        public List<MonthBadgePeriod> GetUnlockedMonthBadges()
        {
            var list = new List<MonthBadgePeriod>();
            if (_saveData == null) return list;

            var periods = new HashSet<string>();
            if (_saveData.claimedMonthlyPeriods != null)
            {
                for (int i = 0; i < _saveData.claimedMonthlyPeriods.Count; i++)
                {
                    var p = _saveData.claimedMonthlyPeriods[i];
                    if (!string.IsNullOrEmpty(p)) periods.Add(p);
                }
            }

            if ((IsMonthlyGoalReached || _saveData.isMonthlyRewardClaimed) && !string.IsNullOrEmpty(_saveData.monthlyPeriodUtc))
            {
                periods.Add(_saveData.monthlyPeriodUtc);
            }

            foreach (var period in periods)
            {
                var parts = period.Split('-');
                if (parts.Length == 2 && int.TryParse(parts[0], out int y) && int.TryParse(parts[1], out int m))
                {
                    list.Add(new MonthBadgePeriod(m, y));
                }
            }

            // Sort descending: highest year first, then highest month first
            list.Sort((a, b) =>
            {
                int cmp = b.year.CompareTo(a.year);
                if (cmp != 0) return cmp;
                return b.month.CompareTo(a.month);
            });

            return list;
        }

        /// <summary>
        /// True when at least one daily quest chest is ready to claim.
        /// Monthly quest has no claim button/rewards (only milestone completion).
        /// Used by HomeSceneManager.RefreshRedDot().
        /// </summary>
        public bool HasClaimableReward()
        {
            if (!AppConfig.EnableQuestSystem || _saveData == null) return false;
            CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);

            if (_saveData.dailySlots != null)
            {
                for (int i = 0; i < _saveData.dailySlots.Count; i++)
                {
                    var slot = _saveData.dailySlots[i];
                    if (slot != null && slot.isCompleted && !slot.isChestClaimed)
                        return true;
                }
            }

            return false;
        }

        // ══════════════════════════════════════════════════════════════════════════
        //  EVENT HANDLERS & PROGRESS EVALUATION
        // ══════════════════════════════════════════════════════════════════════════

        private void HandleDailyMidnightReset()
        {
            CheckAndResetUtcPeriods(syncStarCoreFromDaily: true);
        }

        private void HandleDailyProgressChanged()
        {
            if (!AppConfig.EnableQuestSystem || _saveData == null) return;
            if (IsClockRolledBack()) return;

            CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);

            if (DailyManager.Instance != null)
            {
                if (UpdateStarCoreQuestProgressInternal(DailyManager.Instance.StarCore))
                {
                    Save();
                    OnQuestStateChanged?.Invoke();
                }
            }
        }

        private bool UpdateStarCoreQuestProgressInternal(int totalDailyStarCores)
        {
            if (_saveData?.dailySlots == null || totalDailyStarCores <= 0) return false;
            bool changed = false;

            for (int i = 0; i < _saveData.dailySlots.Count; i++)
            {
                var slot = _saveData.dailySlots[i];
                if (slot == null || slot.isCompleted) continue;

                var def = Database.GetQuest(slot.questId);
                if (def == null || def.metric != QuestMetricType.EARN_STAR_CORES) continue;

                int clamped = Mathf.Clamp(totalDailyStarCores, 0, def.targetValue);
                if (clamped > slot.currentProgress)
                {
                    slot.currentProgress = clamped;
                    changed = true;
                }

                if (slot.currentProgress >= def.targetValue)
                {
                    CompleteSlotAndGrantPointInternal(slot, def);
                    changed = true;
                }
            }

            return changed;
        }

        public void HandleSessionCompleted(float durationSeconds, GameModeManager.GameMode mode)
        {
            try
            {
                if (!AppConfig.EnableQuestSystem || _saveData == null) return;
                if (durationSeconds < 1f) return;
                if (IsClockRolledBack()) return;

                CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);

                if (_saveData.dailySlots == null) return;

                int wholeSeconds = Mathf.FloorToInt(durationSeconds);
                if (wholeSeconds < 1) return;

                bool changed = false;

                for (int i = 0; i < _saveData.dailySlots.Count; i++)
                {
                    var slot = _saveData.dailySlots[i];
                    if (slot == null || slot.isCompleted) continue;

                    var def = Database.GetQuest(slot.questId);
                    if (def == null) continue;

                    // Check mode requirement
                    if (def.requireSpecificMode && def.targetMode != mode)
                        continue;

                    // Check minimum session duration requirement
                    if (def.minSessionSeconds > 0 && wholeSeconds < def.minSessionSeconds)
                        continue;

                    switch (def.metric)
                    {
                        case QuestMetricType.SESSION_COUNT:
                        case QuestMetricType.MODE_SESSION_COUNT:
                            slot.currentProgress = Mathf.Min(def.targetValue, slot.currentProgress + 1);
                            changed = true;
                            break;

                        case QuestMetricType.SUM_COMPLETED_DURATION_SECONDS:
                            slot.currentProgress = Mathf.Min(def.targetValue, slot.currentProgress + wholeSeconds);
                            changed = true;
                            break;

                        case QuestMetricType.SINGLE_MODE_SESSION_DURATION_SECONDS:
                            if (wholeSeconds >= def.targetValue)
                            {
                                slot.currentProgress = def.targetValue;
                                changed = true;
                            }
                            break;
                    }

                    if (slot.currentProgress >= def.targetValue)
                    {
                        CompleteSlotAndGrantPointInternal(slot, def);
                        changed = true;
                    }
                }

                if (changed)
                {
                    Save();
                    OnQuestStateChanged?.Invoke();
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[QuestManager] HandleSessionCompleted error: {ex.Message}");
            }
        }

        /// <summary>
        /// Marks a daily quest slot as completed and automatically adds +1 Quest Point
        /// into Monthly Quest immediately (guaranteed once per slot per day via isPointGranted).
        /// </summary>
        private void CompleteSlotAndGrantPointInternal(DailyQuestSlotProgress slot, QuestDefinition def)
        {
            slot.currentProgress = def.targetValue;
            slot.isCompleted = true;

            if (!slot.isPointGranted)
            {
                slot.isPointGranted = true;
                int pointsToAdd = Mathf.Max(1, def.questPointsReward);
                int prevMonthly = _saveData.monthlyQuestPoints;
                int targetMonthly = MonthlyTargetQuestPoints;

                _saveData.monthlyQuestPoints = Mathf.Min(targetMonthly, _saveData.monthlyQuestPoints + pointsToAdd);

                LogManager.Log($"[QuestManager] Quest {slot.questId} (Slot {slot.slotIndex + 1}) completed! " +
                               $"+{pointsToAdd} Quest Point → Monthly {_saveData.monthlyQuestPoints}/{targetMonthly}");

                AnalyticsManager.Instance?.LogEvent(AnalyticEvent.DailyQuestCompleted, new Dictionary<string, object>
                {
                    { "quest_id",             slot.questId },
                    { "slot_index",           slot.slotIndex + 1 },
                    { "difficulty",           def.difficulty.ToString().ToLowerInvariant() },
                    { "monthly_points_after", _saveData.monthlyQuestPoints }
                });

                if (prevMonthly < targetMonthly && _saveData.monthlyQuestPoints >= targetMonthly)
                {
                    _saveData.isMonthlyRewardClaimed = true;
                    if (_saveData.claimedMonthlyPeriods == null)
                        _saveData.claimedMonthlyPeriods = new List<string>();
                    if (!string.IsNullOrEmpty(_saveData.monthlyPeriodUtc) && !_saveData.claimedMonthlyPeriods.Contains(_saveData.monthlyPeriodUtc))
                        _saveData.claimedMonthlyPeriods.Add(_saveData.monthlyPeriodUtc);

                    AnalyticsManager.Instance?.LogEvent(AnalyticEvent.MonthlyQuestCompleted, new Dictionary<string, object>
                    {
                        { "month_utc",     _saveData.monthlyPeriodUtc },
                        { "target_points", targetMonthly }
                    });
                }
            }
        }

        // ══════════════════════════════════════════════════════════════════════════
        //  CHEST & MONTHLY REWARD CLAIMING
        // ══════════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Claims the chest reward for a completed daily quest slot (0, 1, or 2).
        /// Quest Point was already granted automatically on quest completion; opening the chest
        /// grants the configured items/diamonds and transitions the chest to the opened state.
        /// </summary>
        public bool ClaimDailyChest(int slotIndex, out List<ShopItemResult> grantedItems, out string errorNotificationKey)
        {
            grantedItems = null;
            errorNotificationKey = null;

            CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);

            if (_saveData?.dailySlots == null || slotIndex < 0 || slotIndex >= _saveData.dailySlots.Count)
                return false;

            var slot = _saveData.dailySlots[slotIndex];
            if (slot == null || !slot.isCompleted || slot.isChestClaimed)
                return false;

            int requiredSlots = CountNonDiamondRewards(slot.rewardStr);
            if (requiredSlots > 0)
            {
                int emptySlots = Mathf.Max(0, FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
                if (requiredSlots > emptySlots)
                {
                    errorNotificationKey = "not_enough_slot_please_fusion_first";
                    return false;
                }
            }

            slot.isChestClaimed = true;
            Save();

            grantedItems = GrantRewards(slot.rewardStr, $"quest_daily_slot{slotIndex + 1}");

            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.DailyQuestChestClaimed, new Dictionary<string, object>
            {
                { "quest_id",   slot.questId },
                { "slot_index", slotIndex + 1 },
                { "reward",     slot.rewardStr ?? "" }
            });

            OnQuestStateChanged?.Invoke();
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
            return true;
        }

        /// <summary>
        /// Monthly quest has no rewards to claim (only automatic milestone completion at 20 points).
        /// Retained for API compatibility.
        /// </summary>
        public bool ClaimMonthlyReward(out List<ShopItemResult> grantedItems, out string errorNotificationKey)
        {
            grantedItems = null;
            errorNotificationKey = null;
            return false;
        }

        /// <summary>
        /// Counts non-diamond inventory items in a reward string ("25-Diamond,1-Landscape-Common" -> 1).
        /// Mirrors AchievementInfo.CountNonDiamondRewards.
        /// </summary>
        public static int CountNonDiamondRewards(string rewardsStr)
        {
            if (string.IsNullOrEmpty(rewardsStr)) return 0;

            int total = 0;
            foreach (var segment in rewardsStr.Split(','))
            {
                var parts = segment.Trim().Split('-');
                if (parts.Length < 2) continue;
                if (!int.TryParse(parts[0], out int quantity) || quantity <= 0) continue;
                if (parts[1].IndexOf("Diamond", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                total += quantity;
            }
            return total;
        }

        /// <summary>
        /// Parses a reward string ("10-Diamond", "25-Diamond,1-Landscape-Common", "25-Diamond,1-Fish-Common"),
        /// grants currency/items via BalancesManager / FishManager / LandscapeManager / FishTankManager,
        /// and returns ShopItemResult cards (ordered with Diamonds first) for PopupBuySummary.
        /// </summary>
        public static List<ShopItemResult> GrantRewards(string rewardsStr, string currencySource)
        {
            var results = new List<ShopItemResult>();
            if (string.IsNullOrEmpty(rewardsStr)) return results;

            bool fishTankCreated  = false;
            bool fishCreated      = false;
            bool landscapeCreated = false;

            foreach (var segment in rewardsStr.Split(','))
            {
                var parts = segment.Trim().Split('-');
                if (parts.Length < 2) continue;
                if (!int.TryParse(parts[0], out int quantity) || quantity <= 0) continue;
                string type = parts[1];
                string rarity = parts.Length >= 3 && Enum.TryParse<Rarity>(parts[2], true, out var parsedRarity)
                    ? RarityHelper.ToSnakeCase(parsedRarity)
                    : "common";

                if (type.IndexOf("FishTank", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var created = FishTankManager.Instance?.CreateFishTankWithRarity(quantity, rarity, save: false);
                    if (created == null) continue;
                    fishTankCreated = true;
                    foreach (var t in created)
                    {
                        var cfg = FishTankManager.GetConfig(t.rarity);
                        results.Add(new ShopItemResult
                        {
                            id          = t.id.ToString(),
                            type        = ShopItemType.FishTank,
                            rarity      = RarityHelper.Parse(t.rarity),
                            name        = "fish tank",
                            displayName = t.name,
                            firstStat   = t.starCoreCapacity,
                            secondStat  = cfg.decorSlot,
                            containId   = -1,
                        });
                    }
                }
                else if (type.IndexOf("Fish", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var created = FishManager.Instance?.CreateFishWithRarity(quantity, rarity, save: false);
                    if (created == null) continue;
                    fishCreated = true;
                    foreach (var f in created)
                    {
                        var cfg = FishManager.GetConfig(f.rarity);
                        results.Add(new ShopItemResult
                        {
                            id          = f.id.ToString(),
                            type        = ShopItemType.Fish,
                            rarity      = RarityHelper.Parse(f.rarity),
                            name        = f.name,
                            displayName = f.displayName,
                            firstStat   = cfg.bonusRate,
                            secondStat  = f.weight,
                            containId   = f.fishTankId,
                            fishSize    = f.fishSize,
                        });
                    }
                }
                else if (type.IndexOf("Landscape", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         type.IndexOf("Decor", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var created = LandscapeManager.Instance?.CreateLandscapeWithRarity(quantity, rarity, save: false);
                    if (created == null) continue;
                    landscapeCreated = true;
                    foreach (var l in created)
                    {
                        var cfg = LandscapeManager.GetConfig(l.rarity);
                        results.Add(new ShopItemResult
                        {
                            id           = l.id.ToString(),
                            type         = ShopItemType.Landscape,
                            rarity       = RarityHelper.Parse(l.rarity),
                            name         = l.name,
                            displayName  = l.displayName,
                            firstStat    = cfg.bonusRate,
                            secondStat   = l.weight,
                            containId    = l.fishTankId,
                            creatureName = l.creature?.name,
                        });
                    }
                }
                else if (type.IndexOf("Diamond", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    results.Add(new ShopItemResult
                    {
                        id          = "",
                        type        = ShopItemType.Diamond,
                        rarity      = RarityHelper.Parse(rarity),
                        name        = "diamond",
                        displayName = "Diamond",
                        firstStat   = quantity,
                        secondStat  = quantity,
                    });
                    if (BalancesManager.Instance != null)
                    {
                        BalancesManager.Instance.Earn(TokenType.Token, quantity, currencySource, holdForAnimation: true);
                    }
                }
            }

            if (fishTankCreated) FishTankManager.Instance?.Save();
            if (fishCreated) FishManager.Instance?.Save();
            if (landscapeCreated) LandscapeManager.Instance?.Save();

            if (results.Exists(r => r.type == ShopItemType.Diamond) &&
                results.Exists(r => r.type != ShopItemType.Diamond))
            {
                var ordered = new List<ShopItemResult>(results.Count);
                ordered.AddRange(results.FindAll(r => r.type == ShopItemType.Diamond));
                ordered.AddRange(results.FindAll(r => r.type != ShopItemType.Diamond));
                results = ordered;
            }

            return results;
        }

        // ══════════════════════════════════════════════════════════════════════════
        //  QA CHEAT METHODS
        // ══════════════════════════════════════════════════════════════════════════

        public void CheatCompleteSlot(int slotIndex)
        {
            CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);
            if (_saveData?.dailySlots == null || slotIndex < 0 || slotIndex >= _saveData.dailySlots.Count) return;

            var slot = _saveData.dailySlots[slotIndex];
            var def = Database.GetQuest(slot.questId);
            if (def == null) return;

            CompleteSlotAndGrantPointInternal(slot, def);
            Save();
            OnQuestStateChanged?.Invoke();
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
        }

        public void CheatAddMonthlyPoints(int delta)
        {
            CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);
            if (_saveData == null) return;

            int prev = _saveData.monthlyQuestPoints;
            _saveData.monthlyQuestPoints = Mathf.Clamp(_saveData.monthlyQuestPoints + delta, 0, MonthlyTargetQuestPoints);
            if (prev < MonthlyTargetQuestPoints && _saveData.monthlyQuestPoints >= MonthlyTargetQuestPoints)
            {
                _saveData.isMonthlyRewardClaimed = true;
                if (_saveData.claimedMonthlyPeriods == null)
                    _saveData.claimedMonthlyPeriods = new List<string>();
                if (!string.IsNullOrEmpty(_saveData.monthlyPeriodUtc) && !_saveData.claimedMonthlyPeriods.Contains(_saveData.monthlyPeriodUtc))
                    _saveData.claimedMonthlyPeriods.Add(_saveData.monthlyPeriodUtc);
            }
            Save();
            OnQuestStateChanged?.Invoke();
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
        }

        public void CheatSimulateNextUtcDay(int days = 1)
        {
            if (_saveData == null) return;
            _saveData.cheatDayOffset += Mathf.Max(1, days);
            CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);
            Save();
            OnQuestStateChanged?.Invoke();
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
        }

        public void CheatSimulateNextUtcMonth()
        {
            if (_saveData == null) return;
            var now = EffectiveUtcNow;
            var nextMonth = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
            int daysToNextMonth = Mathf.Max(1, (int)(nextMonth.Date - now.Date).TotalDays);
            CheatSimulateNextUtcDay(daysToNextMonth);
        }

        public void CheatUnlockMonthBadge(int month, int year = 0)
        {
            if (_saveData == null) return;
            if (year <= 0) year = EffectiveUtcNow.Year;
            string period = $"{year:D4}-{month:D2}";
            if (_saveData.claimedMonthlyPeriods == null)
                _saveData.claimedMonthlyPeriods = new List<string>();
            if (!_saveData.claimedMonthlyPeriods.Contains(period))
                _saveData.claimedMonthlyPeriods.Add(period);
            if (period == _saveData.monthlyPeriodUtc)
                _saveData.isMonthlyRewardClaimed = true;
            Save();
            OnQuestStateChanged?.Invoke();
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
        }

        public void CheatLockMonthBadge(int month, int year = 0)
        {
            if (_saveData == null) return;
            if (year <= 0) year = EffectiveUtcNow.Year;
            string period = $"{year:D4}-{month:D2}";
            if (_saveData.claimedMonthlyPeriods != null)
                _saveData.claimedMonthlyPeriods.Remove(period);
            if (period == _saveData.monthlyPeriodUtc)
                _saveData.isMonthlyRewardClaimed = false;
            Save();
            OnQuestStateChanged?.Invoke();
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
        }

        public void CheatSetUnlockedBadgesCount(int count)
        {
            if (_saveData == null) return;
            if (_saveData.claimedMonthlyPeriods == null)
                _saveData.claimedMonthlyPeriods = new List<string>();

            _saveData.claimedMonthlyPeriods.Clear();
            _saveData.isMonthlyRewardClaimed = false;

            count = Mathf.Clamp(count, 0, 12);
            int curMonth = EffectiveUtcNow.Month;
            int curYear = EffectiveUtcNow.Year;

            for (int i = 0; i < count; i++)
            {
                int m = curMonth - i;
                int y = curYear;
                while (m <= 0)
                {
                    m += 12;
                    y -= 1;
                }
                string period = $"{y:D4}-{m:D2}";
                _saveData.claimedMonthlyPeriods.Add(period);
                if (period == _saveData.monthlyPeriodUtc)
                    _saveData.isMonthlyRewardClaimed = true;
            }

            Save();
            OnQuestStateChanged?.Invoke();
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
        }

        public void CheatClearAllMonthlyBadges()
        {
            if (_saveData == null) return;
            if (_saveData.claimedMonthlyPeriods != null)
                _saveData.claimedMonthlyPeriods.Clear();
            _saveData.isMonthlyRewardClaimed = false;
            _saveData.cheatDayOffset = 0;
            _saveData.lastObservedUtcDate = "";
            _saveData.monthlyPeriodUtc = "";
            Save();
            CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);
            Save();
            OnQuestStateChanged?.Invoke();
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
        }

        public bool IsInScenario2029Cheat => _saveData != null && _saveData.cheatDayOffset > 500;

        /// <summary>
        /// Bật / Tắt kịch bản 2029 chỉ bằng 1 nút bấm (Toggle).
        /// Bấm lần 1: Bật kịch bản 2029 (2027: 2 badges, 2028: 1 badge, 2029: 0 badges).
        /// Bấm lần 2: Reset sạch sẽ đưa về thời gian thực 2026.
        /// </summary>
        public bool CheatToggleScenario2029()
        {
            if (IsInScenario2029Cheat)
            {
                CheatResetDateOffset();
                return false;
            }
            else
            {
                CheatSetupScenario2029();
                return true;
            }
        }

        /// <summary>
        /// Cheat thiết lập kịch bản: Năm 2027 có 2 badge, 2028 có 1 badge, chuyển thời gian sang năm 2029 (0 badge).
        /// </summary>
        public void CheatSetupScenario2029()
        {
            if (_saveData == null) return;
            if (_saveData.claimedMonthlyPeriods == null)
                _saveData.claimedMonthlyPeriods = new List<string>();

            _saveData.claimedMonthlyPeriods.Clear();
            _saveData.isMonthlyRewardClaimed = false;

            // 2027: 2 badges (Tháng 3, Tháng 8)
            _saveData.claimedMonthlyPeriods.Add("2027-03");
            _saveData.claimedMonthlyPeriods.Add("2027-08");

            // 2028: 1 badge (Tháng 5)
            _saveData.claimedMonthlyPeriods.Add("2028-05");

            // Dịch thời gian sang năm 2029 (giữ nguyên tháng & ngày hiện tại)
            var targetUtc = new DateTime(2029, DateTime.UtcNow.Month, Math.Min(DateTime.UtcNow.Day, 28), 12, 0, 0, DateTimeKind.Utc);
            _saveData.cheatDayOffset = (int)(targetUtc.Date - DateTime.UtcNow.Date).TotalDays;

            CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);
            Save();
            OnQuestStateChanged?.Invoke();
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
        }

        /// <summary>
        /// Reset lại ngày giả lập về thời gian thực (cheatDayOffset = 0) và xóa các badge test.
        /// </summary>
        public void CheatResetDateOffset()
        {
            if (_saveData == null) return;
            _saveData.cheatDayOffset = 0;
            _saveData.lastObservedUtcDate = "";
            _saveData.monthlyPeriodUtc = "";
            if (_saveData.claimedMonthlyPeriods != null)
                _saveData.claimedMonthlyPeriods.Clear();
            _saveData.isMonthlyRewardClaimed = false;
            Save();
            CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);
            Save();
            OnQuestStateChanged?.Invoke();
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
        }

        public bool CheatForceSetSlotQuest(int slotIndex, string questId)
        {
            CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);
            if (_saveData?.dailySlots == null || slotIndex < 0 || slotIndex >= _saveData.dailySlots.Count) return false;
            var def = Database.GetQuest(questId);
            if (def == null) return false;

            var slot = _saveData.dailySlots[slotIndex];
            slot.questId = def.questId;
            slot.currentProgress = 0;
            slot.isCompleted = false;
            slot.isPointGranted = false;
            slot.isChestClaimed = false;
            Save();
            OnQuestStateChanged?.Invoke();
            return true;
        }

        public void CheatResetAllQuests()
        {
            _saveData = new QuestSaveData();
            _saveData.cheatDayOffset = 0;
            _saveData.lastObservedUtcDate = "";
            Save();
            SaveManager.Flush();
            CheckAndResetUtcPeriods(syncStarCoreFromDaily: true);
            Save();
            OnQuestStateChanged?.Invoke();
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
        }
    }
}
