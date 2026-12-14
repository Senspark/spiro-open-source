using System;
using System.Collections.Generic;
using Spiro.Leaderboard;

namespace Spiro.Shared
{
    [Serializable]
    public class LeaderboardSaveData : SaveData
    {
        public override string FileName => "leaderboard.sav";

        /// Unix time (seconds, UTC) of the last SUCCESSFUL server fetch. 0 = never fetched (also
        /// reset on logout — this category doesn't persist through logout). Only stamped by a fetch,
        /// NOT by a local (balance-change) update, so local patches never move the throttle window.
        public long lastFetchUnixSeconds;

        // ── Computed leaderboard state (persisted after every update — fetch OR local patch) ──────
        // These are the manager's in-memory caches, saved so the board can be re-displayed on the
        // next launch even when that launch's fetch is throttled/skipped. Saving the *computed* state
        // (not the raw server payload) is what lets a local star-core patch survive a restart too.
        // Null/empty until the first update.

        // Season board.
        public RankingUserInfo                            myDataSeason;
        public Dictionary<League, List<RankingListInfo>>  rankListSeason;
        public CurrentSeason                              currentSeasonTime;

        // Lifetime board. lifetimeServerRows + the two server-standing values are the snapshot the
        // local simulation rebuilds from (SimulateLifetimeLocalChange), so they must be restored too
        // or the first local patch after a restart would wipe every other row.
        public RankingListInfo        myDataLifetime;
        public List<RankingListInfo>  rankListLifetime;
        public List<RankingListInfo>  lifetimeServerRows;
        public long                   lifetimeServerMyStarCore;
        public int                    lifetimeServerMyRank;

        // ── Fetch throttle (persisted, so it survives an app restart) ──────────────────────────
        // A fetch within minGapSeconds of the last successful one is skipped: the server snapshot
        // only regenerates ~every interval, so closing and reopening the app quickly and re-fetching
        // would just return the same (old) data. The gap is passed in by the caller
        // (LeaderboardManager.RefreshIntervalSeconds) so the interval stays a single source of truth.

        /// <summary>
        /// True when the fetch should be skipped: the last successful fetch was less than
        /// <paramref name="minGapSeconds"/> ago AND there is cached data to display. Never skip when
        /// there's nothing saved to show (never fetched, or a save with a stale timestamp but no
        /// board data) — otherwise the board would sit empty until the throttle window elapsed.
        /// <paramref name="secondsSinceLast"/> returns the elapsed time for logging.
        /// </summary>
        public static bool ShouldSkipFetch(long minGapSeconds, out long secondsSinceLast)
        {
            var data = SaveManager.Get<LeaderboardSaveData>();
            secondsSinceLast = NowUnix() - data.lastFetchUnixSeconds;

            var hasData = data.myDataSeason != null || data.myDataLifetime != null;
            return hasData
                   && data.lastFetchUnixSeconds > 0
                   && secondsSinceLast < minGapSeconds;
        }

        public static long NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }
}