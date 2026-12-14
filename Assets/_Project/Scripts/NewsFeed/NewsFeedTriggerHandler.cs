using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.NewsFeed
{
    /// <summary>
    /// Handles automatic news feed posting triggered by in-game events
    /// based on the specification in Data_new_feed (Items 1, 2, 3, 4, 7, 8, 9, 10).
    /// 
    /// Includes milestone threshold calculation and deduplication logic
    /// via NewsFeedSaveData so the same milestone is never posted twice.
    /// </summary>
    public class NewsFeedTriggerHandler
    {
        private static NewsFeedTriggerHandler _instance;
        public static NewsFeedTriggerHandler Instance => _instance ??= new NewsFeedTriggerHandler();

        private INewsFeedService _service;
        private readonly HashSet<string> _inFlightTriggers = new HashSet<string>();

        public NewsFeedTriggerHandler()
        {
            _instance = this;
        }

        public void SetService(INewsFeedService service)
        {
            _service = service;
        }

        private INewsFeedService GetService()
        {
            return _service ?? NewsFeedSceneManager.Service ?? (INewsFeedService)RealNewsFeedService.Instance;
        }

        private string GetPlayerName()
        {
            return UserService.Instance?.GetUserName() ?? "You";
        }

        /// <summary>
        /// Asynchronously publishes a news feed milestone item and marks it as triggered ONLY
        /// when the server call succeeds. Prevents duplicate concurrent in-flight publishes.
        /// If the network request fails, the milestone is not marked, allowing it to retry later.
        /// </summary>
        private async UniTaskVoid TriggerMilestoneAsync(string key, NewsFeedType type, Dictionary<string, string> placeholders)
        {
            if (string.IsNullOrEmpty(key))
            {
                LogManager.LogWarning("[NewsFeedTrigger] TriggerMilestoneAsync called with null/empty key!");
                return;
            }

            var saveData = SaveManager.Get<NewsFeedSaveData>();
            if (saveData == null)
            {
                LogManager.LogError($"[NewsFeedTrigger] NewsFeedSaveData is NULL in SaveManager! Cannot process key='{key}'.");
                return;
            }

            if (saveData.HasTriggered(key))
            {
                LogManager.Log($"[NewsFeedTrigger] [SKIP] Milestone key='{key}' was ALREADY triggered and saved. Skipping duplicate publish.");
                return;
            }

            if (!_inFlightTriggers.Add(key))
            {
                LogManager.LogWarning($"[NewsFeedTrigger] [IN-FLIGHT] Milestone key='{key}' is already currently publishing. Skipping concurrent call.");
                return;
            }

            try
            {
                var service = GetService();
                if (service == null)
                {
                    LogManager.LogError($"[NewsFeedTrigger] GetService() returned NULL! Cannot publish {type} with key='{key}'.");
                    return;
                }

                LogManager.Log($"[NewsFeedTrigger] 🚀 SENDING Publish: type={type}, key='{key}', placeholders: {JsonConvert.SerializeObject(placeholders)}");
                bool success = await service.PostFeedItemAsync(type, placeholders);
                if (success)
                {
                    saveData = SaveManager.Get<NewsFeedSaveData>();
                    if (saveData != null)
                    {
                        saveData.MarkTriggered(key);
                        SaveManager.Save(saveData);
                        LogManager.Log($"[NewsFeedTrigger] ✅ SUCCESS & MARKED: key='{key}', type={type} successfully recorded in news_feed.sav");
                    }
                }
                else
                {
                    LogManager.LogError($"[NewsFeedTrigger] ❌ FAILED Publish: type={type}, key='{key}'. Milestone NOT marked; will retry next check.");
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[NewsFeedTrigger] ❌ EXCEPTION publishing {type} with key='{key}': {ex}");
            }
            finally
            {
                _inFlightTriggers.Remove(key);
            }
        }

        /// <summary>
        /// Force test any trigger directly without checking save data. Returns true if server accepts it.
        /// </summary>
        public async UniTask<bool> ForceTestTriggerAsync(NewsFeedType type, Dictionary<string, string> placeholders)
        {
            var service = GetService();
            if (service == null)
            {
                LogManager.LogError($"[NewsFeedTrigger] ForceTestTriggerAsync failed: GetService() is null.");
                return false;
            }

            LogManager.Log($"[NewsFeedTrigger] [FORCE TEST] Testing publish for {type}...");
            bool ok = await service.PostFeedItemAsync(type, placeholders);
            LogManager.Log($"[NewsFeedTrigger] [FORCE TEST] Result for {type}: {(ok ? "✅ SUCCESS" : "❌ FAILED")}");
            return ok;
        }

        public async UniTaskVoid ForceTestTriggerVoidAsync(NewsFeedType type, Dictionary<string, string> placeholders)
        {
            await ForceTestTriggerAsync(type, placeholders);
        }

        public void ForceTestTrigger(NewsFeedType type, Dictionary<string, string> placeholders)
        {
            ForceTestTriggerVoidAsync(type, placeholders).Forget();
        }

        public async UniTaskVoid TestAllTriggersVoidAsync()
        {
            await TestAllTriggersAsync();
        }

        /// <summary>
        /// Generates a comprehensive debug diagnostic report of the News Feed trigger system.
        /// </summary>
        public string DumpDebugInfo()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("═══════════════════════════════════════════════════════════");
            sb.AppendLine("          NEWS FEED TRIGGER SYSTEM DEBUG DUMP              ");
            sb.AppendLine("═══════════════════════════════════════════════════════════");

            // 1. Server & Auth Info
            string serverUrl = ServerApiCall.Instance != null ? ServerApiCall.Instance.BaseUrl : ServerApiCall.DefaultBaseUrl;
            string guestName = UserService.Instance != null ? UserService.Instance.GetGuestName() : "(null)";
            string userName = UserService.Instance != null ? UserService.Instance.GetUserName() : "(null)";
            bool hasSecret = UserService.Instance != null && !string.IsNullOrEmpty(UserService.Instance.GetClientSecret());
            sb.AppendLine($"[SERVER] BaseUrl: {serverUrl}");
            sb.AppendLine($"[USER] Guest: {guestName} | User: {userName} | HasClientSecret: {hasSecret}");

            // 2. Balances
            long starCoreBal = BalancesManager.Instance != null ? BalancesManager.Instance.StarCore : -1;
            long zenPointBal = BalancesManager.Instance != null ? BalancesManager.Instance.ZenPoint : -1;
            sb.AppendLine($"[BALANCES] StarCore: {starCoreBal:N0} | ZenPoint: {zenPointBal:N0}");

            // 3. Save Data
            var saveData = SaveManager.Get<NewsFeedSaveData>();
            if (saveData == null)
            {
                sb.AppendLine("[SAVE DATA] ❌ NewsFeedSaveData is NULL in SaveManager!");
            }
            else
            {
                sb.AppendLine($"[SAVE DATA] Cumulative StarCore: {saveData.cumulativeEarnedStarCore:N0}");
                sb.AppendLine($"[SAVE DATA] Cumulative ZenPoint:  {saveData.cumulativeEarnedZenPoint:N0}");
                sb.AppendLine($"[SAVE DATA] Quality Sessions (>=60m): {saveData.totalQualitySessions}");

                sb.AppendLine("[SAVE DATA] Mode Sessions Count:");
                if (saveData.modeSessionCounts == null || saveData.modeSessionCounts.Count == 0)
                {
                    sb.AppendLine("   (none recorded)");
                }
                else
                {
                    foreach (var msc in saveData.modeSessionCounts)
                        sb.AppendLine($"   - {msc.mode}: {msc.count} sessions");
                }

                int trigCount = saveData.triggeredMilestones?.Count ?? 0;
                sb.AppendLine($"[SAVE DATA] Triggered Milestones List ({trigCount} total):");
                if (trigCount == 0)
                {
                    sb.AppendLine("   (none triggered yet)");
                }
                else
                {
                    foreach (var key in saveData.triggeredMilestones)
                        sb.AppendLine($"   - [X] {key}");
                }

                // 4. Analysis against current balance
                long totalStarCore = Math.Max(saveData.cumulativeEarnedStarCore, Math.Max(0, starCoreBal));
                var starMilestones = GetAllReachedStarCoreMilestones(totalStarCore);
                sb.AppendLine($"[ANALYSIS] StarCore Milestones for total={totalStarCore}:");
                if (starMilestones.Count == 0)
                {
                    sb.AppendLine("   (No milestones reached yet, need >= 100)");
                }
                else
                {
                    foreach (var m in starMilestones)
                    {
                        string k = $"star_core_{m}";
                        bool trig = saveData.HasTriggered(k);
                        sb.AppendLine($"   - M_{m}: {(trig ? "✅ TRIGGERED" : "⚠️ UNTRIGGERED (PENDING)")}");
                    }
                }

                long totalZenPoint = Math.Max(saveData.cumulativeEarnedZenPoint, Math.Max(0, zenPointBal));
                var zenMilestones = GetAllReachedZenPointMilestones(totalZenPoint);
                sb.AppendLine($"[ANALYSIS] ZenPoint Milestones for total={totalZenPoint}:");
                if (zenMilestones.Count == 0)
                {
                    sb.AppendLine("   (No milestones reached yet, need >= 500)");
                }
                else
                {
                    foreach (var m in zenMilestones)
                    {
                        string k = $"zen_point_{m}";
                        bool trig = saveData.HasTriggered(k);
                        sb.AppendLine($"   - M_{m}: {(trig ? "✅ TRIGGERED" : "⚠️ UNTRIGGERED (PENDING)")}");
                    }
                }
            }

            sb.AppendLine("═══════════════════════════════════════════════════════════");
            string report = sb.ToString();
            LogManager.Log(report);
            Debug.Log(report);
            return report;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  ITEM 1 & 2: MEDITATION SESSIONS & QUALITY SESSIONS
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Called when a meditation session is completed.
        /// Evaluates per-mode session milestone (Item 1) and quality session milestone (Item 2).
        /// </summary>
        /// <param name="mode">The meditation mode name (e.g. Focus, Relax, Calm, Sleep, Sport, Move, Manual).</param>
        /// <param name="durationSeconds">Actual meditation time in seconds.</param>
        public void OnMeditationSessionCompleted(string mode, float durationSeconds)
        {
            try
            {
                if (string.IsNullOrEmpty(mode)) mode = "Meditation";

                var saveData = SaveManager.Get<NewsFeedSaveData>();
                if (saveData == null)
                {
                    LogManager.LogError("[NewsFeedTrigger] OnMeditationSessionCompleted: NewsFeedSaveData is null!");
                    return;
                }

                // 1. Per-mode session milestone (Item 1: 10, 30, 50, +50...)
                int count = saveData.IncrementModeSessionCount(mode);
                SaveManager.Save(saveData);
                LogManager.Log($"[NewsFeedTrigger] OnMeditationSessionCompleted: mode='{mode}', duration={durationSeconds:F1}s, newModeCount={count}, isStandardMilestone={IsStandardMilestone(count)}");

                if (IsStandardMilestone(count))
                {
                    string key = $"session_{mode}_{count}";
                    var placeholders = new Dictionary<string, string>
                    {
                        { "x", GetPlayerName() },
                        { "y", count.ToString() },
                        { "mode", mode }
                    };

                    TriggerMilestoneAsync(key, NewsFeedType.Milestone1, placeholders).Forget();
                }

                // 2. Quality session milestone (Item 2: duration >= 60 minutes = 3600 seconds)
                const float QualityThresholdSeconds = 3600f;
                if (durationSeconds >= QualityThresholdSeconds)
                {
                    saveData.totalQualitySessions++;
                    SaveManager.Save(saveData);
                    int qCount = saveData.totalQualitySessions;
                    LogManager.Log($"[NewsFeedTrigger] Quality session reached ({durationSeconds:F1}s >= {QualityThresholdSeconds}s). totalQualitySessions={qCount}, isMilestone={IsStandardMilestone(qCount)}");

                    if (IsStandardMilestone(qCount))
                    {
                        string key = $"quality_{qCount}";
                        var placeholders = new Dictionary<string, string>
                        {
                            { "x", GetPlayerName() },
                            { "y", qCount.ToString() }
                        };

                        TriggerMilestoneAsync(key, NewsFeedType.Milestone2, placeholders).Forget();
                    }
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[NewsFeedTrigger] Error in OnMeditationSessionCompleted: {ex}");
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  ITEM 3: NEW ACHIEVEMENT COMPLETED
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Called when the player completes a new achievement (Item 3).
        /// </summary>
        /// <param name="achievementName">Display name of the achievement.</param>
        public void OnAchievementUnlocked(string achievementName)
        {
            try
            {
                if (string.IsNullOrEmpty(achievementName)) return;

                var saveData = SaveManager.Get<NewsFeedSaveData>();
                if (saveData == null) return;

                LogManager.Log($"[NewsFeedTrigger] OnAchievementUnlocked: '{achievementName}'");
                string key = $"achievement_{achievementName}";
                var placeholders = new Dictionary<string, string>
                {
                    { "x", GetPlayerName() },
                    { "Achievement name", achievementName },
                    { "achievement_name", achievementName }
                };

                TriggerMilestoneAsync(key, NewsFeedType.Achievement, placeholders).Forget();
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[NewsFeedTrigger] Error in OnAchievementUnlocked: {ex}");
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  ITEM 4: STREAK MILESTONE
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Called when the player's streak increases (Item 4: 10, 30, 50, +50 days).
        /// </summary>
        /// <param name="streakDays">The new streak day count.</param>
        public void OnStreakUpdated(int streakDays)
        {
            try
            {
                LogManager.Log($"[NewsFeedTrigger] OnStreakUpdated: streakDays={streakDays}, isMilestone={IsStandardMilestone(streakDays)}");
                if (!IsStandardMilestone(streakDays)) return;

                var saveData = SaveManager.Get<NewsFeedSaveData>();
                if (saveData == null) return;

                string key = $"streak_{streakDays}";
                var placeholders = new Dictionary<string, string>
                {
                    { "x", GetPlayerName() },
                    { "y", streakDays.ToString() }
                };

                TriggerMilestoneAsync(key, NewsFeedType.Streak, placeholders).Forget();
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[NewsFeedTrigger] Error in OnStreakUpdated: {ex}");
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  ITEM 9 & 10: CUMULATIVE EARNED STAR CORE & ZEN POINTS
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Called whenever Star Cores are earned by the player.
        /// Accumulates total earned and checks milestones: 100, 200, 500, +500 (Item 9).
        /// </summary>
        public void OnStarCoreEarned(long amount = 0)
        {
            try
            {
                var saveData = SaveManager.Get<NewsFeedSaveData>();
                if (saveData == null)
                {
                    LogManager.LogError("[NewsFeedTrigger] OnStarCoreEarned: SaveManager.Get<NewsFeedSaveData>() is null!");
                    return;
                }

                if (amount > 0)
                    saveData.cumulativeEarnedStarCore += amount;

                long currentBalance = BalancesManager.Instance != null ? BalancesManager.Instance.StarCore : 0;
                long total = Math.Max(saveData.cumulativeEarnedStarCore, currentBalance);
                if (total > saveData.cumulativeEarnedStarCore) saveData.cumulativeEarnedStarCore = total;
                SaveManager.Save(saveData);

                var milestones = GetAllReachedStarCoreMilestones(total);
                LogManager.Log($"[NewsFeedTrigger] OnStarCoreEarned(amount={amount}): currentBalance={currentBalance}, cumulativeTotal={total}, reachedMilestones=[{string.Join(", ", milestones)}]");

                foreach (var milestone in milestones)
                {
                    string key = $"star_core_{milestone}";
                    var placeholders = new Dictionary<string, string>
                    {
                        { "x", GetPlayerName() },
                        { "y", milestone.ToString("N0") }
                    };

                    TriggerMilestoneAsync(key, NewsFeedType.Milestone3, placeholders).Forget();
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[NewsFeedTrigger] Error in OnStarCoreEarned: {ex}");
            }
        }

        /// <summary>
        /// Called whenever Zen Points are earned by the player.
        /// Accumulates total earned and checks milestones: 500, 1000, 2000, +2000 (Item 10).
        /// </summary>
        public void OnZenPointEarned(long amount = 0)
        {
            try
            {
                var saveData = SaveManager.Get<NewsFeedSaveData>();
                if (saveData == null)
                {
                    LogManager.LogError("[NewsFeedTrigger] OnZenPointEarned: SaveManager.Get<NewsFeedSaveData>() is null!");
                    return;
                }

                if (amount > 0)
                    saveData.cumulativeEarnedZenPoint += amount;

                long currentBalance = BalancesManager.Instance != null ? BalancesManager.Instance.ZenPoint : 0;
                long total = Math.Max(saveData.cumulativeEarnedZenPoint, currentBalance);
                if (total > saveData.cumulativeEarnedZenPoint) saveData.cumulativeEarnedZenPoint = total;
                SaveManager.Save(saveData);

                var milestones = GetAllReachedZenPointMilestones(total);
                LogManager.Log($"[NewsFeedTrigger] OnZenPointEarned(amount={amount}): currentBalance={currentBalance}, cumulativeTotal={total}, reachedMilestones=[{string.Join(", ", milestones)}]");

                foreach (var milestone in milestones)
                {
                    string key = $"zen_point_{milestone}";
                    var placeholders = new Dictionary<string, string>
                    {
                        { "x", GetPlayerName() },
                        { "y", milestone.ToString("N0") }
                    };

                    TriggerMilestoneAsync(key, NewsFeedType.Milestone4, placeholders).Forget();
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[NewsFeedTrigger] Error in OnZenPointEarned: {ex}");
            }
        }

        /// <summary>
        /// Synchronizes and triggers any untriggered milestones based on the player's current balances.
        /// </summary>
        public void CheckBalanceMilestones()
        {
            LogManager.Log("[NewsFeedTrigger] CheckBalanceMilestones() called -> evaluating StarCore and ZenPoint balances.");
            OnStarCoreEarned(0);
            OnZenPointEarned(0);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  ITEM 7 & 8: LEADERBOARD RANKING
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Called when the season ends and player finished in top 1, 2, or 3 of a league (Item 7).
        /// </summary>
        public void OnSeasonEndRanking(int rank, string league, string seasonId)
        {
            try
            {
                LogManager.Log($"[NewsFeedTrigger] OnSeasonEndRanking: rank=#{rank}, league='{league}', seasonId='{seasonId}'");
                if (rank < 1 || rank > 3) return;

                var saveData = SaveManager.Get<NewsFeedSaveData>();
                if (saveData == null) return;

                string key = $"rank_season_{seasonId}_{league}_{rank}";
                var placeholders = new Dictionary<string, string>
                {
                    { "x", GetPlayerName() },
                    { "y", rank.ToString() },
                    { "league", league ?? "League" },
                    { "League", league ?? "League" }
                };

                TriggerMilestoneAsync(key, NewsFeedType.Ranking1, placeholders).Forget();
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[NewsFeedTrigger] Error in OnSeasonEndRanking: {ex}");
            }
        }

        /// <summary>
        /// Called when the player reaches top 1, 2, or 3 of a league in-season (Item 8).
        /// </summary>
        public void OnInSeasonRankReached(int rank, string league, string leaderboardName)
        {
            try
            {
                LogManager.Log($"[NewsFeedTrigger] OnInSeasonRankReached: rank=#{rank}, league='{league}', board='{leaderboardName}'");
                if (rank < 1 || rank > 3) return;

                var saveData = SaveManager.Get<NewsFeedSaveData>();
                if (saveData == null) return;

                string key = $"rank_inseason_{league}_{leaderboardName}_{rank}";
                var placeholders = new Dictionary<string, string>
                {
                    { "x", GetPlayerName() },
                    { "y", rank.ToString() },
                    { "league", league ?? "League" },
                    { "League", league ?? "League" },
                    { "leaderboard", leaderboardName ?? "Leaderboard" },
                    { "Leaderboard", leaderboardName ?? "Leaderboard" }
                };

                TriggerMilestoneAsync(key, NewsFeedType.Ranking2, placeholders).Forget();
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[NewsFeedTrigger] Error in OnInSeasonRankReached: {ex}");
            }
        }

        /// <summary>
        /// Sequentially tests all 8 news feed triggers by calling the server directly.
        /// Returns a detailed summary of each trigger's result.
        /// </summary>
        public async UniTask<string> TestAllTriggersAsync()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== STARTING FULL TRIGGER TEST SUITE (9 TYPES) ===");
            string name = GetPlayerName();

            // 1. MilestoneSessions
            var p1 = new Dictionary<string, string> { { "x", name }, { "y", "10" }, { "mode", "Focus" } };
            bool ok1 = await ForceTestTriggerAsync(NewsFeedType.Milestone1, p1);
            sb.AppendLine($"1. MilestoneSessions (10 Focus): {(ok1 ? "✅ PASS" : "❌ FAIL")}");
            await UniTask.Delay(300);

            // 2. MilestoneQuality
            var p2 = new Dictionary<string, string> { { "x", name }, { "y", "10" } };
            bool ok2 = await ForceTestTriggerAsync(NewsFeedType.Milestone2, p2);
            sb.AppendLine($"2. MilestoneQuality (10 quality sessions): {(ok2 ? "✅ PASS" : "❌ FAIL")}");
            await UniTask.Delay(300);

            // 3. Achievement
            var p3 = new Dictionary<string, string> { { "x", name }, { "Achievement name", "Meditation Master" }, { "achievement_name", "Meditation Master" } };
            bool ok3 = await ForceTestTriggerAsync(NewsFeedType.Achievement, p3);
            sb.AppendLine($"3. Achievement (Meditation Master): {(ok3 ? "✅ PASS" : "❌ FAIL")}");
            await UniTask.Delay(300);

            // 4. Streak
            var p4 = new Dictionary<string, string> { { "x", name }, { "y", "10" } };
            bool ok4 = await ForceTestTriggerAsync(NewsFeedType.Streak, p4);
            sb.AppendLine($"4. Streak (10 Days): {(ok4 ? "✅ PASS" : "❌ FAIL")}");
            await UniTask.Delay(300);

            // 5. MilestoneStarCore
            var p5 = new Dictionary<string, string> { { "x", name }, { "y", "100" } };
            bool ok5 = await ForceTestTriggerAsync(NewsFeedType.Milestone3, p5);
            sb.AppendLine($"5. MilestoneStarCore (100): {(ok5 ? "✅ PASS" : "❌ FAIL")}");
            await UniTask.Delay(300);

            // 6. MilestoneZenPoint
            var p6 = new Dictionary<string, string> { { "x", name }, { "y", "500" } };
            bool ok6 = await ForceTestTriggerAsync(NewsFeedType.Milestone4, p6);
            sb.AppendLine($"6. MilestoneZenPoint (500): {(ok6 ? "✅ PASS" : "❌ FAIL")}");
            await UniTask.Delay(300);

            // 7. RankingSeasonEnd
            var p7 = new Dictionary<string, string> { { "x", name }, { "y", "1" }, { "league", "Diamond" }, { "League", "Diamond" } };
            bool ok7 = await ForceTestTriggerAsync(NewsFeedType.Ranking1, p7);
            sb.AppendLine($"7. RankingSeasonEnd (Rank #1 Diamond): {(ok7 ? "✅ PASS" : "❌ FAIL")}");
            await UniTask.Delay(300);

            // 8. RankingInSeason
            var p8 = new Dictionary<string, string> { { "x", name }, { "y", "1" }, { "league", "Diamond" }, { "League", "Diamond" }, { "leaderboard", "Weekly" }, { "Leaderboard", "Weekly" } };
            bool ok8 = await ForceTestTriggerAsync(NewsFeedType.Ranking2, p8);
            sb.AppendLine($"8. RankingInSeason (Rank #1 Weekly): {(ok8 ? "✅ PASS" : "❌ FAIL")}");
            await UniTask.Delay(300);

            // 9. ShareItem
            var p9 = new Dictionary<string, string> { { "x", name }, { "rarity", "Legendary" }, { "item_type", "Fish" }, { "item_name", "Golden Koi" }, { "Item", "Golden Koi" } };
            bool ok9 = await ForceTestTriggerAsync(NewsFeedType.ShareItem, p9);
            sb.AppendLine($"9. ShareItem (Legendary Golden Koi): {(ok9 ? "✅ PASS" : "❌ FAIL")}");

            sb.AppendLine("=== FINISHED FULL TRIGGER TEST SUITE ===");
            string summary = sb.ToString();
            LogManager.Log(summary);
            Debug.Log(summary);
            return summary;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  MILESTONE CALCULATION HELPERS
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Standard milestone logic for sessions, quality sessions, and streak:
        /// 10, 30, 50, and thereafter every 50 (100, 150, 200, ...).
        /// </summary>
        public static bool IsStandardMilestone(int count)
        {
            if (count == 10 || count == 30 || count == 50) return true;
            if (count > 50 && count % 50 == 0) return true;
            return false;
        }

        /// <summary>
        /// Star Core milestones: 100, 200, 500, then every 500 (1000, 1500, 2000, ...).
        /// Returns all milestone thresholds achieved by the total amount.
        /// </summary>
        public static List<long> GetAllReachedStarCoreMilestones(long total)
        {
            var milestones = new List<long>();
            if (total >= 100) milestones.Add(100);
            if (total >= 200) milestones.Add(200);
            if (total >= 500) milestones.Add(500);
            for (long m = 1000; m <= total; m += 500)
            {
                milestones.Add(m);
            }
            return milestones;
        }

        /// <summary>
        /// Zen Point milestones: 500, 1000, 2000, then every 2000 (4000, 6000, 8000, ...).
        /// Returns all milestone thresholds achieved by the total amount.
        /// </summary>
        public static List<long> GetAllReachedZenPointMilestones(long total)
        {
            var milestones = new List<long>();
            if (total >= 500) milestones.Add(500);
            if (total >= 1000) milestones.Add(1000);
            if (total >= 2000) milestones.Add(2000);
            for (long m = 4000; m <= total; m += 2000)
            {
                milestones.Add(m);
            }
            return milestones;
        }
    }
}
