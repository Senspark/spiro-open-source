using System;
using System.Collections.Generic;
using Spiro.Leaderboard;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Notification
{
    public static class NotificationLeaderboardTrigger
    {
        private static int _lastRank = -1;
        private static Dictionary<string, string> _lastCloseToRankContext;
        private static Dictionary<string, string> _lastOvertakenContext;
        
        public static void Initialize()
        {
            if (LeaderboardManager.Instance != null)
            {
                LeaderboardManager.Instance.OnSeasonDataRefreshed += OnSeasonDataRefreshed;
            }
        }

        public static void CheckAndScheduleLeaderboardEvents()
        {
            if (LeaderboardManager.Instance == null || !LeaderboardManager.Instance.HasMySeasonData || NotificationManager.Instance == null) return;
            var myData = LeaderboardManager.Instance.MyDataSeason;
            var list = LeaderboardManager.Instance.GetMyLeagueSeasonList();
            if (myData != null && list != null)
            {
                CheckSeasonEvents();
                if (myData.rank > 0)
                {
                    CheckRankEvents(myData, list);
                }
                else
                {
                    _lastCloseToRankContext = null;
                    NotificationManager.Instance.CancelFeatureEvent("leaderboard_close_to_rank");
                    NotificationManager.Instance.CancelFeatureEvent("leaderboard_overtaken");
                }
            }
        }

        public static Dictionary<string, string> GetRealContext(string eventId)
        {
            if (_lastCloseToRankContext == null || _lastOvertakenContext == null)
            {
                CheckAndScheduleLeaderboardEvents();
            }

            if (eventId == "leaderboard_close_to_rank")
            {
                if (_lastCloseToRankContext != null) return _lastCloseToRankContext;

                if (LeaderboardManager.Instance != null && LeaderboardManager.Instance.HasMySeasonData)
                {
                    var myData = LeaderboardManager.Instance.MyDataSeason;
                    var list = LeaderboardManager.Instance.GetMyLeagueSeasonList();
                    // Người chơi từ Rank 2 trở lên mới có thứ hạng cao hơn để bám đuổi (Top 1 và Rank <= 0 không gửi noti)
                    if (myData != null && myData.rank > 1)
                    {
                        int targetRank = myData.rank - 1;
                        RankingListInfo nextUser = list?.Find(x => x.rank == targetRank);
                        if (nextUser == null && list != null && list.Count > 0)
                        {
                            for (int r = targetRank - 1; r >= 1; r--)
                            {
                                nextUser = list.Find(x => x.rank == r);
                                if (nextUser != null)
                                {
                                    targetRank = r;
                                    break;
                                }
                            }
                        }

                        long diff = 10;
                        if (nextUser != null)
                        {
                            long rawDiff = nextUser.starCore - myData.starCore;
                            diff = rawDiff > 0 ? rawDiff : 1;
                        }

                        return new Dictionary<string, string>
                        {
                            { "X", diff.ToString() },
                            { "Rank", targetRank.ToString() }
                        };
                    }
                }
                return null;
            }
            if (eventId == "leaderboard_overtaken")
            {
                if (_lastOvertakenContext != null) return _lastOvertakenContext;
                if (LeaderboardManager.Instance != null && LeaderboardManager.Instance.HasMySeasonData)
                {
                    var list = LeaderboardManager.Instance.GetMyLeagueSeasonList();
                    if (list != null && list.Count > 0)
                    {
                        string sampleName = list[0].userName;
                        if (!string.IsNullOrEmpty(sampleName))
                        {
                            return new Dictionary<string, string> { { "Username", sampleName } };
                        }
                    }
                }
                return null;
            }
            return null;
        }

        private static void OnSeasonDataRefreshed(RankingUserInfo myData, List<RankingListInfo> list)
        {
            if (myData == null || list == null || NotificationManager.Instance == null) return;
            
            // 1. Season Time Check
            CheckSeasonEvents();

            // 2. Rank checks (using user's actual league list)
            var myLeagueList = LeaderboardManager.Instance != null ? LeaderboardManager.Instance.GetMyLeagueSeasonList() : list;
            if (myData.rank > 0)
            {
                CheckRankEvents(myData, myLeagueList ?? list);
            }
            else
            {
                _lastCloseToRankContext = null;
                NotificationManager.Instance.CancelFeatureEvent("leaderboard_close_to_rank");
                NotificationManager.Instance.CancelFeatureEvent("leaderboard_overtaken");
            }
        }

        public static void CheckSeasonEvents()
        {
            // The underlying ScheduleFeatureEvent now correctly calculates the time remaining 
            // until the target fixedDayOfMonth (1, 26, 27). We just tell it to schedule.
            NotificationManager.Instance.ScheduleFeatureEvent("season_started");
            NotificationManager.Instance.ScheduleFeatureEvent("season_ending_tomorrow");
            NotificationManager.Instance.ScheduleFeatureEvent("season_ending_today");
        }

        private static void CheckRankEvents(RankingUserInfo myData, List<RankingListInfo> list)
        {
            int currentRank = myData.rank;
            var save = Spiro.Shared.SaveManager.Get<NotificationsSaveData>();
            
            // 1. Dọn dẹp cờ overtaken khi đã qua khung 20:30 của close_to_rank (hoặc sang ngày khác)
            bool isOvertakenScheduled = false;
            if (save?.activeEventIds != null && save.activeEventIds.ContainsKey("leaderboard_overtaken"))
            {
                DateTime virtualNow = DateTime.Now.AddSeconds(CheatManager.NotificationOffsetSeconds);
                DateTime cutoffToday = new DateTime(virtualNow.Year, virtualNow.Month, virtualNow.Day, 20, 30, 0);

                if (save.lastTriggeredTimes != null && save.lastTriggeredTimes.TryGetValue("leaderboard_overtaken", out var timeStr)
                    && DateTime.TryParse(timeStr, out var overtakenTarget))
                {
                    // Nếu overtaken được hẹn cho hôm nay và hiện tại chưa vượt qua khung 20:30 hôm nay
                    if (overtakenTarget.Date == virtualNow.Date && virtualNow < cutoffToday)
                    {
                        isOvertakenScheduled = true;
                    }
                    else
                    {
                        // Đã qua khung 20:30 hoặc là sự kiện của ngày cũ -> xóa cờ
                        save.activeEventIds.Remove("leaderboard_overtaken");
                        SaveManager.Save(save);
                    }
                }
                else
                {
                    save.activeEventIds.Remove("leaderboard_overtaken");
                    SaveManager.Save(save);
                }
            }
            
            // 2. Overtaken Check
            int previousRank = (save != null && save.lastKnownRank > 0) ? save.lastKnownRank : _lastRank;
            if (previousRank > 0 && currentRank > previousRank)
            {
                // We got overtaken!
                string overtakerName = "Someone";
                var overtaker = list?.Find(x => x.rank == previousRank);
                if (overtaker != null && !string.IsNullOrEmpty(overtaker.userName)) overtakerName = overtaker.userName;

                var context = new Dictionary<string, string>
                {
                    { "Username", overtakerName }
                };
                _lastOvertakenContext = context;

                LogManager.Log($"[LeaderboardTrigger] Overtaken by {overtakerName}. Old Rank: {previousRank}, New: {currentRank}");
                NotificationManager.Instance.ScheduleFeatureEvent("leaderboard_overtaken", context);
                isOvertakenScheduled = true;
            }
            else if (previousRank > 0 && currentRank < previousRank)
            {
                // We ranked up! Cancel overtaken.
                NotificationManager.Instance.CancelFeatureEvent("leaderboard_overtaken");
                isOvertakenScheduled = false;
            }

            // 3. Close to next rank check (Only if Overtaken is not scheduled for tonight and NOT Top 1)
            if (currentRank > 1)
            {
                int targetRank = currentRank - 1;
                RankingListInfo nextRankUser = list?.Find(x => x.rank == targetRank);
                if (nextRankUser == null && list != null && list.Count > 0)
                {
                    for (int r = targetRank - 1; r >= 1; r--)
                    {
                        nextRankUser = list.Find(x => x.rank == r);
                        if (nextRankUser != null)
                        {
                            targetRank = r;
                            break;
                        }
                    }
                }

                long diff = 10;
                if (nextRankUser != null)
                {
                    long rawDiff = nextRankUser.starCore - myData.starCore;
                    diff = rawDiff > 0 ? rawDiff : 1;
                }

                var config = UnityEngine.Resources.Load<NotificationConfig>("NotificationData");
                int threshold = config != null ? config.CloseToNextRankThreshold : 10;

                if (!isOvertakenScheduled && diff <= threshold)
                {
                    var context = new Dictionary<string, string>
                    {
                        { "X", diff.ToString() },
                        { "Rank", targetRank.ToString() }
                    };
                    _lastCloseToRankContext = context;

                    LogManager.Log($"[LeaderboardTrigger] Close to next rank scheduled. Diff: {diff}, TargetRank: {targetRank}, Threshold: {threshold}");
                    NotificationManager.Instance.ScheduleFeatureEvent("leaderboard_close_to_rank", context);
                }
                else
                {
                    _lastCloseToRankContext = null;
                    NotificationManager.Instance.CancelFeatureEvent("leaderboard_close_to_rank");
                    LogManager.Log($"[LeaderboardTrigger] Cancelled close_to_rank. isOvertakenScheduled: {isOvertakenScheduled}, diff: {diff}, threshold: {threshold}");
                }
            }
            else
            {
                // Top 1 (currentRank == 1) hoặc Rank <= 0: Không nhận thông báo bám đuổi hạng
                _lastCloseToRankContext = null;
                NotificationManager.Instance.CancelFeatureEvent("leaderboard_close_to_rank");
            }

            _lastRank = currentRank;
            if (save != null && save.lastKnownRank != currentRank)
            {
                save.lastKnownRank = currentRank;
                SaveManager.Save(save);
                SaveManager.Flush();
            }
        }
    }
}
