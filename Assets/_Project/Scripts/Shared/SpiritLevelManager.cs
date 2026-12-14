using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Tracks the player's spirit/zen level, recent practice (RP), and fires events when levels change.
    /// Manages 21 Sub-Levels across 7 Main Levels, along with RP accumulation and decay.
    /// Source: ZenPointData.xlsx & Recent Practice (RP) specification.
    /// </summary>
    public class SpiritLevelManager
    {
        public static SpiritLevelManager Instance { get; private set; }

        // Default spirit level for a fresh account (also the InitAsync fallback).
        private const int DefaultLevel = 1;

        /// <summary>Fired when the Main Level (1 - 7) changes. Preserved for legacy systems.</summary>
        public event Action<int> OnLevelChanged;

        /// <summary>Fired when the Sub-Level (1 - 21) or Main Level (1 - 7) changes (subLevel, mainLevel).</summary>
        public event Action<int, int> OnSubLevelChanged;

        private int _level = DefaultLevel;

        /// <summary>
        /// Main Zen Level (1 - 7). Backward-compatible with existing callers.
        /// </summary>
        public int Level
        {
            get => _level;
            set
            {
                int newMainLevel = Math.Max(ZenLevelConfig.MinMainLevel, Math.Min(value, ZenLevelConfig.MaxMainLevel));
                bool changed = (_level != newMainLevel);
                _level = newMainLevel;

                // Keep SubLevel aligned within the main level boundary
                int expectedMinSub = (_level - 1) * 3 + 1;
                int expectedMaxSub = _level * 3;
                if (SubLevel < expectedMinSub || SubLevel > expectedMaxSub)
                {
                    SubLevel = expectedMinSub;
                }

                var d = SaveManager.Get<SpiritLevelSaveData>();
                d.level = _level;
                d.subLevel = SubLevel;
                SaveManager.Save(d);

                LogManager.Log($"[SpiritLevelManager] Level → {value} (Main: {_level}, Sub: {SubLevel})");

                if (changed)
                {
                    OnLevelChanged?.Invoke(_level);
                    OnSubLevelChanged?.Invoke(SubLevel, _level);
                    AchievementManager.Instance?.SetPersonalBest(AchievementType.ZenRecord, _level);
                    AchievementManager.Instance?.SetReward(AchievementType.ZenMaster, _level);
                }
            }
        }

        /// <summary>Current Sub-Level (1 - 21).</summary>
        public int SubLevel { get; private set; } = 1;

        /// <summary>Main Zen Level (1 - 7), alias of Level.</summary>
        public int MainLevel => _level;

        /// <summary>Current Recent Practice (RP) points used for level maintenance.</summary>
        public float CurrentRP { get; private set; } = 0f;

        /// <summary>All-time cumulative Zen Point earned.</summary>
        public long CumulativeZenPoint { get; private set; } = 0;

        /// <summary>Bonus Zen Point multiplier bonus rate (BZP) for the current level (e.g. 0.005 for +0.5%).</summary>
        public float ZenPointBonus => ZenLevelConfig.GetEntry(SubLevel).zenPointBonus;

        /// <summary>Star Core bonus rate for the current level (e.g. 0.01 for +1.0%).</summary>
        public float StarCoreBonus => ZenLevelConfig.GetEntry(SubLevel).starCoreBonus;

        /// <summary>Localized/Display name of current Main Level (e.g. "Awakening").</summary>
        public string MainLevelName => ZenLevelConfig.GetLocalizedMainName(MainLevel);

        /// <summary>Localized/Display name of current Sub-Level (e.g. "Awakening 1").</summary>
        public string SubLevelName => ZenLevelConfig.GetLocalizedSubName(SubLevel);

        /// <summary>RP required to maintain the current sub-level.</summary>
        public int RpRequirement => ZenLevelConfig.GetEntry(SubLevel).rpRequirement;

        public SpiritLevelManager()
        {
            Instance = this;
        }

        public async UniTask InitAsync()
        {
            var d = SaveManager.Get<SpiritLevelSaveData>();
            _level = d.level > 0 ? d.level : DefaultLevel;
            SubLevel = d.subLevel > 0 ? d.subLevel : 1;
            CurrentRP = d.currentRP;
            CumulativeZenPoint = d.cumulativeZenPoint;

            // Harmonize with NewsFeedSaveData if it has recorded cumulative Zen Point
            var newsData = SaveManager.Get<NewsFeedSaveData>();
            if (newsData != null && newsData.cumulativeEarnedZenPoint > CumulativeZenPoint)
            {
                CumulativeZenPoint = newsData.cumulativeEarnedZenPoint;
            }

            // Apply Recent Practice (RP) decay if user was inactive
            ApplyRpDecayIfInactive(DateTime.UtcNow);

            // Re-evaluate level based on loaded Zen Point and RP
            EvaluateLevel(save: true);
        }

        /// <summary>
        /// Applies Recent Practice (RP) decay if inactive for more than GracePeriodDays (2 days).
        /// Formula: RP_Decayed = Previous RP * (1 - D)^E
        /// Where D = 0.05 (5%), E = max(0, InactiveDays - GracePeriod)
        /// </summary>
        public void ApplyRpDecayIfInactive(DateTime nowUtc)
        {
            var d = SaveManager.Get<SpiritLevelSaveData>();
            if (string.IsNullOrEmpty(d.lastMeditationDate)) return;

            if (DateTime.TryParse(d.lastMeditationDate, out var lastDate))
            {
                int inactiveDays = (int)(nowUtc.Date - lastDate.Date).TotalDays;
                if (inactiveDays > ZenLevelConfig.GracePeriodDays && CurrentRP > 0f)
                {
                    int effectiveDays = inactiveDays - ZenLevelConfig.GracePeriodDays;
                    float decayedRP = CurrentRP * Mathf.Pow(1f - ZenLevelConfig.RpDecayRate, effectiveDays);

                    LogManager.Log($"[SpiritLevelManager] RP Decay applied: inactiveDays={inactiveDays}, effectiveDays={effectiveDays}, previousRP={CurrentRP:F2}, newRP={decayedRP:F2}");
                    CurrentRP = Mathf.Max(0f, decayedRP);
                    d.currentRP = CurrentRP;
                    SaveManager.Save(d);
                }
            }
        }

        /// <summary>
        /// Called when a meditation session finishes.
        /// 1. Earns RP = BaseRP (50) * completionRate.
        /// 2. Adds earned Zen Point to cumulative total.
        /// 3. Updates last meditation date and re-evaluates level.
        /// </summary>
        public void RecordMeditationSession(float completionRate, int earnedZenPoint, DateTime nowUtc)
        {
            // RP Earn = Base RP (50) * Completion Rate
            float rpEarn = ZenLevelConfig.BaseRp * Mathf.Clamp01(completionRate);
            CurrentRP += rpEarn;

            if (earnedZenPoint > 0)
            {
                CumulativeZenPoint += earnedZenPoint;
            }

            var d = SaveManager.Get<SpiritLevelSaveData>();
            d.lastMeditationDate = nowUtc.ToString("yyyy-MM-dd");
            d.currentRP = CurrentRP;
            d.cumulativeZenPoint = CumulativeZenPoint;

            LogManager.Log($"[SpiritLevelManager] RecordMeditationSession: rpEarn={rpEarn:F2}, currentRP={CurrentRP:F2}, cumulativeZP={CumulativeZenPoint}");

            EvaluateLevel(save: true);
        }

        /// <summary>
        /// Evaluates current Sub-Level and Main-Level based on cumulative Zen Point and RP maintenance.
        /// </summary>
        public void EvaluateLevel(bool save)
        {
            int newSubLevel = ZenLevelConfig.GetEffectiveSubLevel(CumulativeZenPoint, CurrentRP);
            int newMainLevel = ZenLevelConfig.GetEntry(newSubLevel).mainLevel;

            bool subChanged = (newSubLevel != SubLevel);
            bool mainChanged = (newMainLevel != _level);

            SubLevel = newSubLevel;
            _level = newMainLevel;

            if (save)
            {
                var d = SaveManager.Get<SpiritLevelSaveData>();
                d.subLevel = SubLevel;
                d.level = _level;
                d.currentRP = CurrentRP;
                d.cumulativeZenPoint = CumulativeZenPoint;
                SaveManager.Save(d);
            }

            if (mainChanged || subChanged)
            {
                LogManager.Log($"[SpiritLevelManager] Level updated → SubLevel={SubLevel} ({SubLevelName}), MainLevel={_level} ({MainLevelName})");
                OnLevelChanged?.Invoke(_level);
                OnSubLevelChanged?.Invoke(SubLevel, _level);

                if (mainChanged)
                {
                    AchievementManager.Instance?.SetPersonalBest(AchievementType.ZenRecord, _level);
                    AchievementManager.Instance?.SetReward(AchievementType.ZenMaster, _level);
                }
            }
        }

        /// <summary>
        /// Reset the spirit/zen level to its default on sign-out. Mirrors StreakManager.ClearData:
        /// clears in-memory + persisted state and refreshes UI.
        /// </summary>
        public void ClearData()
        {
            _level = DefaultLevel;
            SubLevel = 1;
            CurrentRP = 0f;
            CumulativeZenPoint = 0;

            var d = SaveManager.Get<SpiritLevelSaveData>();
            d.level = _level;
            d.subLevel = SubLevel;
            d.currentRP = 0f;
            d.lastMeditationDate = "";
            d.cumulativeZenPoint = 0;
            SaveManager.Save(d);

            var newsData = SaveManager.Get<NewsFeedSaveData>();
            if (newsData != null)
            {
                newsData.cumulativeEarnedZenPoint = 0;
                SaveManager.Save(newsData);
            }

            OnLevelChanged?.Invoke(_level);
            OnSubLevelChanged?.Invoke(SubLevel, _level);
            LogManager.Log("[SpiritLevelManager] ClearData – level and RP reset to default.");
        }

        /// <summary>Call when the scene is focused to re-fire the current level.</summary>
        public void RefreshOnFocus()
        {
            OnLevelChanged?.Invoke(_level);
            OnSubLevelChanged?.Invoke(SubLevel, _level);
        }

        /// <summary>
        /// Cheat helper: Set Zen Sub-Level directly (1 to 21).
        /// Sets SubLevel, aligns Main Level, sets CumulativeZenPoint to entry.minZenPoint,
        /// and ensures CurrentRP meets maintenance requirement so the level doesn't downgrade.
        /// </summary>
        public void CheatSetSubLevel(int targetSubLevel)
        {
            targetSubLevel = Math.Max(ZenLevelConfig.MinSubLevel, Math.Min(targetSubLevel, ZenLevelConfig.MaxSubLevel));
            var entry = ZenLevelConfig.GetEntry(targetSubLevel);

            SubLevel = targetSubLevel;
            _level = entry.mainLevel;
            CumulativeZenPoint = entry.minZenPoint;
            CurrentRP = Math.Max(CurrentRP, entry.rpRequirement);

            var d = SaveManager.Get<SpiritLevelSaveData>();
            d.subLevel = SubLevel;
            d.level = _level;
            d.cumulativeZenPoint = CumulativeZenPoint;
            d.currentRP = CurrentRP;
            d.lastMeditationDate = DateTime.UtcNow.ToString("yyyy-MM-dd");
            SaveManager.Save(d);

            var newsData = SaveManager.Get<NewsFeedSaveData>();
            if (newsData != null)
            {
                newsData.cumulativeEarnedZenPoint = CumulativeZenPoint;
                SaveManager.Save(newsData);
            }

            OnLevelChanged?.Invoke(_level);
            OnSubLevelChanged?.Invoke(SubLevel, _level);
            AchievementManager.Instance?.SetPersonalBest(AchievementType.ZenRecord, _level);
            AchievementManager.Instance?.SetReward(AchievementType.ZenMaster, _level);

            LogManager.Log($"[SpiritLevelManager] CheatSetSubLevel → SubLevel={SubLevel} ({SubLevelName}), MainLevel={_level} ({MainLevelName}), CumulativeZP={CumulativeZenPoint}, CurrentRP={CurrentRP}");
        }

        /// <summary>
        /// Cheat helper: Set Zen Main Level directly (1 to 7).
        /// </summary>
        public void CheatSetMainLevel(int targetMainLevel)
        {
            targetMainLevel = Math.Max(ZenLevelConfig.MinMainLevel, Math.Min(targetMainLevel, ZenLevelConfig.MaxMainLevel));
            int targetSub = (targetMainLevel - 1) * 3 + 1;
            CheatSetSubLevel(targetSub);
        }

        /// <summary>
        /// Cheat helper: Add to cumulative Zen Point and evaluate resulting level.
        /// </summary>
        public void CheatAddCumulativeZenPoint(long amount)
        {
            CumulativeZenPoint = Math.Max(0, CumulativeZenPoint + amount);
            int qualifiedSub = ZenLevelConfig.GetSubLevelByZenPoint(CumulativeZenPoint);
            var entry = ZenLevelConfig.GetEntry(qualifiedSub);
            CurrentRP = Math.Max(CurrentRP, entry.rpRequirement);

            var newsData = SaveManager.Get<NewsFeedSaveData>();
            if (newsData != null)
            {
                newsData.cumulativeEarnedZenPoint = CumulativeZenPoint;
                SaveManager.Save(newsData);
            }

            EvaluateLevel(save: true);
        }

        /// <summary>
        /// Cheat helper: Set exact cumulative Zen Point and evaluate resulting level.
        /// </summary>
        public void CheatSetCumulativeZenPoint(long amount)
        {
            CumulativeZenPoint = Math.Max(0, amount);
            int qualifiedSub = ZenLevelConfig.GetSubLevelByZenPoint(CumulativeZenPoint);
            var entry = ZenLevelConfig.GetEntry(qualifiedSub);
            CurrentRP = Math.Max(CurrentRP, entry.rpRequirement);

            var newsData = SaveManager.Get<NewsFeedSaveData>();
            if (newsData != null)
            {
                newsData.cumulativeEarnedZenPoint = CumulativeZenPoint;
                SaveManager.Save(newsData);
            }

            EvaluateLevel(save: true);
        }

        /// <summary>
        /// Cheat helper: Set exact Current RP and re-evaluate level.
        /// </summary>
        public void CheatSetCurrentRP(float amount)
        {
            CurrentRP = Math.Max(0f, amount);
            EvaluateLevel(save: true);
        }

        /// <summary>
        /// Cheat helper: Simulate inactivity of N days and apply decay.
        /// </summary>
        public void CheatSimulateInactivityDays(int days)
        {
            DateTime fakePastDate = DateTime.UtcNow.AddDays(-days);
            var d = SaveManager.Get<SpiritLevelSaveData>();
            d.lastMeditationDate = fakePastDate.ToString("yyyy-MM-dd");
            SaveManager.Save(d);

            ApplyRpDecayIfInactive(DateTime.UtcNow);
            EvaluateLevel(save: true);
        }

        /// <summary>
        /// Apply spirit level data received from the server.
        /// Called by ServerBackup after a successful restore.
        /// </summary>
        public void ApplyServerData(int level)
        {
            if (level <= ZenLevelConfig.MaxMainLevel)
            {
                // Server returned Main Level (1 - 7)
                Level = level;
            }
            else
            {
                // Server returned Sub-Level (1 - 21)
                SubLevel = Math.Max(ZenLevelConfig.MinSubLevel, Math.Min(level, ZenLevelConfig.MaxSubLevel));
                _level = ZenLevelConfig.GetEntry(SubLevel).mainLevel;

                var d = SaveManager.Get<SpiritLevelSaveData>();
                d.level = _level;
                d.subLevel = SubLevel;
                SaveManager.Save(d);

                OnLevelChanged?.Invoke(_level);
                OnSubLevelChanged?.Invoke(SubLevel, _level);
                AchievementManager.Instance?.SetPersonalBest(AchievementType.ZenRecord, _level);
                AchievementManager.Instance?.SetReward(AchievementType.ZenMaster, _level);
            }

            LogManager.Log($"[SpiritLevelManager] ApplyServerData – level={level} (Main: {_level}, Sub: {SubLevel})");
        }
    }
}
