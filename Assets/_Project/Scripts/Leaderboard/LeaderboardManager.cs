using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Spiro.Home;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Leaderboard
{
    // Plain C# singleton (no MonoBehaviour, not on any prefab) — the same shape as AchievementManager.
    // Lazily self-creates on first access like FitnessManager; the fetch loop + balance subscription
    // are started once at boot via InitializeSharedData (called from LoadingSceneManager).
    public class LeaderboardManager
    {
        // ── Singleton ─────────────────────────────────────────────────────────
        private static LeaderboardManager _instance;
        public static LeaderboardManager Instance => _instance ??= new LeaderboardManager();

        // ── State ─────────────────────────────────────────────────────────────

        private const int    RefreshIntervalSeconds = 120; // 2 minutes, mirrors React's REFRESH_INTERVAL
        private const int    MaxLeagueSize          = 200; // mirrors React's MAX_LEAGUE_SIZE
        private const int    LeagueCount            = 6;   // Bronze=0 … Mega=5
        private const string ConfigResourcePath     = "LeaderboardConfig"; // Assets/_Project/Resources/LeaderboardConfig.asset

        // Loaded from Resources in the constructor (no serialized field — this manager isn't a
        // MonoBehaviour on a prefab anymore). The asset keeps its GUID, so the AchievementInfo /
        // AchievementItemCell serialized references to it are unaffected.
        private readonly LeaderboardConfig _config;

        private League _currentLeague;
        private CurrentSeason _currentSeasonTime;
        private RankingUserInfo _myDataSeason;
        private RankingListInfo _myDataLifetime;
        
        private Dictionary<League, List<RankingListInfo>> _rankListSeason = new ();
        private List<RankingListInfo>  _rankListLifetime = new ();

        // Persistent 120s refresh loop + one-time bootstrap guard. The loop runs for the whole app
        // session (see InitializeSharedData) regardless of whether the Leaderboard screen is open —
        // an async loop keeps ticking on an inactive GameObject, unlike a coroutine.
        private CancellationTokenSource _refreshCts;
        private bool _bootstrapped;

        // Snapshot of the last fetched lifetime board — the server's own row list (stable-sorted by
        // star core desc, ranked 1..N) plus the user's server standing. On a fetch we fully trust the
        // server; a local star-core change between fetches is simulated on top of THIS snapshot (see
        // SimulateLifetimeLocalChange), never on the previously-simulated list, so repeated
        // simulations don't accumulate drift. Every fetch replaces it via ApplyLifetimeData.
        private List<RankingListInfo> _lifetimeServerRows = new ();
        private long _lifetimeServerMyStarCore;
        private int  _lifetimeServerMyRank = -1;

        // Every name the current user has renamed away from this session. A server fetch only refreshes
        // every 2 minutes (RefreshIntervalSeconds), so a fetch that lands shortly after a rename can
        // still list the user under a previous name — the server snapshot hasn't regenerated yet. These
        // stale rows are re-mapped onto the current identity (name + avatar) while parsing each fetch,
        // see NormalizeMyRowIdentity. Cleared on sign-out (ResetState).
        private readonly List<string> _oldUserNames = new ();

        // Session cache mapping "<userName>|<avatar>" -> resolved guest_name from /api/community/search
        // when the leaderboard endpoint did not supply guestName directly. Cleared on sign-out.
        private readonly Dictionary<string, string> _resolvedGuestNameCache = new ();

        // Baseline for delta-tracking the star-core balance (null until first observed). Used to
        // tell a genuine earn from a spend — see ConsumePositiveStarCoreDelta. Season-only: the
        // lifetime board no longer tracks deltas, it always mirrors the raw balance directly.
        private long? _lastKnownStarCoreBalance;

        // ── Events ────────────────────────────────────────────────────────────

        public event Action<League> OnLeagueChanged;
        public event Action<CurrentSeason> OnSeasonTimeLoaded;
        public event Action<RankingUserInfo, List<RankingListInfo>> OnSeasonDataRefreshed;
        public event Action<RankingListInfo, List<RankingListInfo>> OnLifetimeDataRefreshed;
        public event Action<string> OnError;

        public League CurrentLeague  => _currentLeague;
        public bool HasPrevLeague => _currentLeague > 0;
        public bool HasNextLeague => _currentLeague < League.Mega;

        // The user's own actual season league (as opposed to CurrentLeague, which is just the
        // league currently being browsed in the UI). Used to default the browsed league to the
        // user's own on tab-open, instead of always Bronze.
        public League MyLeague => _myDataSeason?.league ?? League.Bronze;
        public bool HasMySeasonData => _myDataSeason != null;
        public RankingUserInfo MyDataSeason => _myDataSeason;

        public List<RankingListInfo> GetMyLeagueSeasonList()
        {
            if (_myDataSeason != null && _rankListSeason.TryGetValue(_myDataSeason.league, out var l) && l != null && l.Count > 0)
                return l;
            if (_rankListSeason.TryGetValue(_currentLeague, out var curr) && curr != null && curr.Count > 0)
                return curr;
            foreach (var bucket in _rankListSeason.Values)
            {
                if (bucket != null && bucket.Count > 0) return bucket;
            }
            return new List<RankingListInfo>();
        }

        // Last season time from the most recent fetch. Cached so the countdown can be re-applied when
        // the user returns to the Season tab (LocalizedText re-renders its key without the one-off
        // countdown args on re-enable, so the text must be re-set). Null until the first fetch.
        public CurrentSeason CurrentSeasonTime => _currentSeasonTime;

        private LeaderboardManager()
        {
            _instance = this;
            _currentLeague = League.Bronze;

            _config = Resources.Load<LeaderboardConfig>(ConfigResourcePath);
            if (_config == null)
                LogManager.LogWarning($"[LeaderboardManager] LeaderboardConfig not found at Resources/{ConfigResourcePath}.");
        }

        // NOTE: This manager isn't a MonoBehaviour and isn't tied to the Leaderboard screen at all. It
        // is bootstrapped once at boot (see InitializeSharedData), so opening/closing the screen
        // neither starts nor stops the fetch loop. The screen (LeaderboardSceneManager) simply reads
        // the already-cached data on open via LeaderboardManager.Instance.

        // Fires immediately whenever the star-core balance changes (e.g. a meditation reward, a
        // shop purchase, a cheat grant), so the user's own rank/list position is patched locally
        // instead of waiting for the next 2-minute server fetch. Subscribed persistently in
        // InitializeSharedData, so it runs even while the leaderboard screen is closed (the cached
        // data is then ready to render immediately on the next open); if the screen is open, the
        // refresh events it fires repaint the list live.
        // Season: only a genuine increase (earn) is ever applied — a decrease (spend) is
        // deliberately ignored, since the season board must never go down, only up.
        // Lifetime: always mirrors the raw current balance directly (see RefreshMyLifetimeFromLocalBalance) —
        // no delta tracking, so it can move down as well as up when the balance itself does. A zero
        // balance is left unranked (rank "-"), like season, rather than force-placed at the bottom.
        private void HandleBalanceChanged(BalanceData data)
        {
            if (data.Type != TokenType.StarCore) return;

            var myName = UserService.Instance?.GetUserName() ?? "";
            if (string.IsNullOrEmpty(myName)) return;

            // Consume the delta first (always, so the earn baseline advances even when we skip below),
            // then only patch the SEASON board while the season is live. Outside the season window
            // (upcoming or ended) a star-core change must not touch the season standing — an ended
            // season is frozen at its final server value and an upcoming one hasn't opened for scoring.
            // The lifetime board is season-independent and always mirrors the balance, so it's still
            // refreshed regardless.
            var increase       = ConsumePositiveStarCoreDelta(data.Amount);
            bool outsideSeason = IsOutsideSeason();
            if (!outsideSeason && increase > 0) ApplyLocalSeasonStarCoreIncrease(increase);

            RefreshMyLifetimeFromLocalBalance();

            // Feed the locally re-ranked standing into the personal-best rank records, just like the
            // server-fetch path (ApplySeasonData / ApplyLifetimeData) does — so earning star cores
            // improves SeasonRankRecord / HighestRankRecord immediately, not only on the next fetch.
            // Both records only ever accept a strictly better (smaller/higher-tier) rank, so a spend
            // that worsens the lifetime rank here is rejected and can never drag a record down. The
            // season record is skipped outside the season for the same reason its board is.
            if (!outsideSeason && _myDataSeason != null)
                AchievementManager.Instance?.UpdateHighestSeasonRank((int)_myDataSeason.league, _myDataSeason.rank);
            if (_myDataLifetime != null)
                AchievementManager.Instance?.UpdateHighestOverallRank(_myDataLifetime.rank);

            // Local (balance-change) patch — persist the recomputed state so it survives a restart,
            // but don't stamp the fetch time (a local patch must not move the throttle window).
            SaveToDisk(stampFetchTime: false);
        }

        // Compares the new star-core balance against the last one we observed and returns only the
        // positive part of the difference (0 for a decrease, e.g. spending on the shop/fusion, or
        // for the very first observation which just establishes the baseline). This is what lets the
        // leaderboard track "how much did the user actually earn" instead of "what's the balance
        // right now" — the balance can dip from spending without ever pulling the leaderboard down.
        private long ConsumePositiveStarCoreDelta(long currentBalance)
        {
            if (_lastKnownStarCoreBalance == null)
            {
                _lastKnownStarCoreBalance = currentBalance;
                return 0;
            }

            var delta = currentBalance - _lastKnownStarCoreBalance.Value;
            _lastKnownStarCoreBalance = currentBalance;
            return delta > 0 ? delta : 0;
        }

        // Adds a confirmed star-core increase on top of whatever is currently cached (server value
        // or a previous local bump) for the season board. Never called with a negative/zero amount
        // that would need to decrease anything — RefreshMySeasonDataLocal only replaces when the
        // candidate is strictly greater than what's cached, which a cached+increase value always is.
        private void ApplyLocalSeasonStarCoreIncrease(long increase)
        {
            var myName = UserService.Instance?.GetUserName() ?? "";
            if (string.IsNullOrEmpty(myName)) return;

            if (_myDataSeason != null) RefreshMySeasonDataLocal(_myDataSeason.starCore + increase, myName);
        }

        // Lifetime reflects the current star-core balance directly (it can move up or down with the
        // balance). Between server fetches this is simulated on top of the last server snapshot so a
        // change shows immediately; the next fetch fully trusts the server again (see
        // SimulateLifetimeLocalChange / ApplyLifetimeData).
        private void RefreshMyLifetimeFromLocalBalance()
        {
            var myName = UserService.Instance?.GetUserName() ?? "";
            if (string.IsNullOrEmpty(myName)) return;

            SimulateLifetimeLocalChange(BalancesManager.Instance?.StarCore ?? 0, myName);
        }

        private void StartAutoRefreshLoop()
        {
            _refreshCts?.Cancel();
            _refreshCts?.Dispose();
            _refreshCts = new CancellationTokenSource();
            AutoRefreshLoopAsync(_refreshCts.Token).Forget();
        }

        // Always-on refresh loop: re-fetches both boards every RefreshIntervalSeconds for the whole
        // app session, independent of whether the Leaderboard screen is open. Delays first, so the
        // initial per-login fetch is owned by LoadingSceneManager.LoadTabBarAndNavigateAsync and this
        // loop only supplies the later periodic refreshes. Calls DoFetchAsync directly (bypassing the
        // FetchSharedDataAsync throttle) — the loop is itself the interval cadence, so it should never
        // be throttled against its own previous tick.
        private async UniTaskVoid AutoRefreshLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                var canceled = await UniTask
                    .Delay(TimeSpan.FromSeconds(RefreshIntervalSeconds), cancellationToken: token)
                    .SuppressCancellationThrow();
                if (canceled || token.IsCancellationRequested) return;
                await DoFetchAsync();
            }
        }

        // Sets the league currently being browsed in the leaderboard UI. This is the view state
        // (reset to Bronze on tab select, moved by Prev/NextLeague) — NOT the user's own standing,
        // so it must not grant tier achievements. Those are granted from the user's real league in
        // ApplySeasonData via GrantLeagueTierAchievements.
        public void SetCurrentLeague(League league)
        {
            _currentLeague = league;
        }

        // Unlock the league-tier reward achievements for every tier the user has reached, based on
        // the user's own league (myLeague in ApplySeasonData). Separate (non-exclusive) checks so
        // reaching a higher league also sets all lower ones.
        private void GrantLeagueTierAchievements(League league)
        {
            var achievements = AchievementManager.Instance;
            if (achievements == null) return;

            if (league >= League.Silver)   achievements.SetReward(AchievementType.SilverAscendant, 1);
            if (league >= League.Gold)     achievements.SetReward(AchievementType.GoldenChampion,  1);
            if (league >= League.Platinum) achievements.SetReward(AchievementType.PlatinumElite,   1);
            if (league >= League.Diamond)  achievements.SetReward(AchievementType.DiamondMaster,   1);
            if (league >= League.Mega)     achievements.SetReward(AchievementType.MegaLegend,      1);
        }
        
        public string GetDesc(League league) =>
            _config.GetDesc(league);
        
        public Sprite GetCrownIcon(League league) =>
            _config.GetCrownIcon(league);

        /// <summary>
        /// Boot-time bootstrap for the shared leaderboard data. The fetched data is shared by BOTH the
        /// Leaderboard screen and the Achievements rank records (SeasonRankRecord / HighestRankRecord
        /// are updated as a side-effect of ApplySeasonData / ApplyLifetimeData). This:
        ///   • subscribes to star-core balance changes for the local (sub) simulation between fetches;
        ///   • starts the always-on periodic refresh loop.
        /// The singleton itself is a plain C# object (see the lazy Instance getter), so there is no
        /// GameObject/lifetime to manage — the loop runs for the whole app session on the UniTask
        /// player loop. Idempotent (guarded by _bootstrapped). It does NOT fetch here — the per-login
        /// fetch is driven by LoadingSceneManager (FetchSharedDataAsync) so it runs after auth on
        /// every login (boot + account switch). Called once at boot.
        /// </summary>
        public void InitializeSharedData()
        {
            if (_bootstrapped) return;
            _bootstrapped = true;

            // Restore the last persisted state so the board can be displayed immediately, before this
            // session fetches anything — this is what makes a throttled/skipped fetch (e.g. a quick
            // app restart within the interval) still show data instead of an empty board.
            LoadPersistedData();

            // Star-core earns/spends drive the local (sub) simulation between server fetches —
            // subscribe here (persistent, app-lifetime), so changes are tracked even while the
            // screen is closed.
            if (BalancesManager.Instance != null)
                BalancesManager.Instance.OnBalanceChanged += HandleBalanceChanged;

            StartAutoRefreshLoop();
        }

        // Restores the last persisted computed state (saved after every fetch/local update) straight
        // into the in-memory caches and re-emits it, so the board (and achievement rank records) show
        // it before the first fetch of this session. No-op until something has been saved. A live
        // fetch this session overwrites it; a throttled/skipped fetch leaves this restored data on
        // screen. lifetimeServerRows is restored too, so the first local patch after a restart
        // simulates on the real baseline instead of wiping the list.
        private void LoadPersistedData()
        {
            var save = SaveManager.Get<LeaderboardSaveData>();

            _myDataSeason      = save.myDataSeason;
            if (save.rankListSeason != null) _rankListSeason = save.rankListSeason;
            _currentSeasonTime = save.currentSeasonTime;

            _myDataLifetime           = save.myDataLifetime;
            if (save.rankListLifetime   != null) _rankListLifetime   = save.rankListLifetime;
            if (save.lifetimeServerRows != null) _lifetimeServerRows = save.lifetimeServerRows;
            _lifetimeServerMyStarCore = save.lifetimeServerMyStarCore;
            _lifetimeServerMyRank     = save.lifetimeServerMyRank;

            if (_currentSeasonTime != null) OnSeasonTimeLoaded?.Invoke(_currentSeasonTime);
            if (_myDataSeason != null)
            {
                EmitCurrentLeagueData();
                AchievementManager.Instance?.UpdateHighestSeasonRank((int)_myDataSeason.league, _myDataSeason.rank);
            }
            if (_myDataLifetime != null)
            {
                OnLifetimeDataRefreshed?.Invoke(_myDataLifetime, _rankListLifetime);
                AchievementManager.Instance?.UpdateHighestOverallRank(_myDataLifetime.rank);
            }

            LogManager.Log(
                "[LeaderboardManager] LoadPersistedData — " +
                $"season myData={(_myDataSeason != null ? $"rank {_myDataSeason.rank}/sc {_myDataSeason.starCore}/{_myDataSeason.league}" : "null")}, " +
                $"seasonBuckets={_rankListSeason?.Count ?? 0}, " +
                $"lifetime myData={(_myDataLifetime != null ? $"rank {_myDataLifetime.rank}/sc {_myDataLifetime.starCore}" : "null")}, " +
                $"lifetimeRows={_rankListLifetime?.Count ?? 0}, serverRows={_lifetimeServerRows?.Count ?? 0}.");
        }

        // Persists the current computed state after an update. stampFetchTime=true only on a server
        // fetch (starts/renews the throttle window); local (balance-change) patches pass false so they
        // never move the throttle window.
        //   • Fetch save: FlushImmediate — write to disk right away so a quick restart (before the
        //     debounce or an OnApplicationPause flush) still finds the data. Infrequent (per login +
        //     every 120s), so a synchronous write is fine.
        //   • Local patch: debounced Flush — frequent, and lifetime is re-derivable from the balance
        //     on the next launch anyway, so a coalesced write is enough.
        private void SaveToDisk(bool stampFetchTime)
        {
            var save = SaveManager.Get<LeaderboardSaveData>();

            // Only overwrite a board's fields when that board actually has data — never clobber a
            // previously-saved board with null. A local patch / screen-open save can run before a
            // board has been populated (or after a transient fetch failure), and without this guard it
            // would erase good saved data (e.g. season getting nulled while lifetime is set, so season
            // is empty on the next restart).
            if (_myDataSeason != null)
            {
                save.myDataSeason      = _myDataSeason;
                save.rankListSeason    = _rankListSeason;
                save.currentSeasonTime = _currentSeasonTime;
            }

            if (_myDataLifetime != null)
            {
                save.myDataLifetime           = _myDataLifetime;
                save.rankListLifetime         = _rankListLifetime;
                save.lifetimeServerRows       = _lifetimeServerRows;
                save.lifetimeServerMyStarCore = _lifetimeServerMyStarCore;
                save.lifetimeServerMyRank     = _lifetimeServerMyRank;
            }

            if (stampFetchTime) save.lastFetchUnixSeconds = LeaderboardSaveData.NowUnix();

            SaveManager.Save(save);
            if (stampFetchTime) SaveManager.FlushImmediate();
            else                SaveManager.Flush();

            LogManager.Log(
                $"[LeaderboardManager] SaveToDisk(stampFetchTime={stampFetchTime}) — " +
                $"season myData={(save.myDataSeason != null ? $"rank {save.myDataSeason.rank}/sc {save.myDataSeason.starCore}/{save.myDataSeason.league}" : "null")}, " +
                $"lifetime myData={(save.myDataLifetime != null ? $"rank {save.myDataLifetime.rank}/sc {save.myDataLifetime.starCore}" : "null")}.");
        }

        /// <summary>
        /// Per-login entry point (called by LoadingSceneManager after auth). Throttled: if the last
        /// SUCCESSFUL fetch was less than RefreshIntervalSeconds ago, the fetch is skipped. The last
        /// fetch time is persisted (LeaderboardSaveData), so this survives an app restart — closing
        /// and reopening the app quickly won't re-fetch (and re-show) the same server snapshot, which
        /// only regenerates ~every interval. On logout the persisted time is reset, so an account
        /// switch always fetches fresh.
        /// <para><paramref name="force"/> bypasses the throttle for a single fetch — used when the user
        /// explicitly logs in by choosing guest or account, so the freshly-signed-in account always
        /// gets one live fetch even if the persisted throttle window hasn't elapsed. The cached-
        /// credentials boot path leaves it false so a quick app reopen stays throttled.</para>
        /// </summary>
        public async Task FetchSharedDataAsync(bool force = false)
        {
            if (!force && LeaderboardSaveData.ShouldSkipFetch(RefreshIntervalSeconds, out var since))
            {
                LogManager.Log($"[LeaderboardManager] Skip fetch — last success was {since}s ago (< {RefreshIntervalSeconds}s).");
                return;
            }

            await DoFetchAsync();
        }

        /// <summary>
        /// Fetch both leaderboards from the server, refresh all cached data, and fire the UI events —
        /// with no throttle. Used by the auto-refresh loop (already interval-paced) and by the
        /// throttled FetchSharedDataAsync above. On a fully successful fetch it persists the computed
        /// state and stamps the fetch time (SaveToDisk) so the throttle window starts and the data can
        /// be re-displayed on a restart. Safe while the screen is closed — its events simply have no
        /// subscribers then.
        /// </summary>
        private async Task DoFetchAsync()
        {
            if (ServerApiCall.Instance == null)
            {
                OnError?.Invoke("Server not available");
                return;
            }

            var seasonOk   = await RefreshSeasonData();
            var lifetimeOk = await RefreshLifetimeData();

            // Always persist whatever succeeded — SaveToDisk only writes a board whose data is
            // present (see the null guards there), so a board that fetched fine is saved even if the
            // other failed. Only stamp/renew the throttle window on a clean fetch of BOTH boards, so a
            // partial failure retries on the next login/tick instead of being locked out.
            var bothOk = seasonOk && lifetimeOk;
            SaveToDisk(stampFetchTime: bothOk);

            if (bothOk)
                LogManager.Log($"[LeaderboardManager] Fetch success — both boards updated & saved; throttle window ({RefreshIntervalSeconds}s) reset.");
            else
                LogManager.Log($"[LeaderboardManager] Fetch partial — season={seasonOk}, lifetime={lifetimeOk}; saved present boards, throttle not stamped (will retry).");
        }

        private async Task<bool> RefreshSeasonData()
        {
            LogManager.Log($"[LeaderboardManager] RefreshSeasonData");

            var resp = await ServerApiCall.Instance.Leaderboard<ServerLeaderboardSeason>("leaderboard");
            if (!resp.Success || resp.Data == null)
            {
                LogManager.Log($"[LeaderboardManager] RefreshSeasonData fetch failed: {resp.Error?.Message}");
                OnError?.Invoke("Failed to load leaderboard");
                OnSeasonDataRefreshed?.Invoke(null, null);

                if (AppConfig.EnableLeaderboardTest)
                {
                    var testData = GetSeasonTestData();
                    ApplySeasonData(testData);
                }

                return false;
            }
            ApplySeasonData(resp.Data);
            return true;
        }

        private async Task<bool> RefreshLifetimeData()
        {
            LogManager.Log("[LeaderboardManager] RefreshLifetimeData");

            var resp = await ServerApiCall.Instance.Leaderboard<ServerLeaderboardLifetime>("leaderboard_lifetime");
            if (!resp.Success || resp.Data == null)
            {
                LogManager.Log($"[LeaderboardManager] RefreshLifetimeData fetch failed: {resp.Error?.Message}");
                OnError?.Invoke("Failed to load lifetime leaderboard");
                OnLifetimeDataRefreshed?.Invoke(null, null);

                if (AppConfig.EnableLeaderboardTest)
                {
                    var testData = GetLifetimeTestData();
                    ApplyLifetimeData(testData);
                }

                return false;
            }

            ApplyLifetimeData(resp.Data);
            return true;
        }
        
        private void ApplySeasonData(ServerLeaderboardSeason data)
        {
            var myName = UserService.Instance?.GetUserName() ?? "";

            // Snapshot whatever is currently cached (server value from the last fetch, plus any local
            // increase applied since) before it gets overwritten below by this fetch's server data —
            // needed so a local bump isn't lost just because the server snapshot is stale or the
            // user's current spendable balance has since dipped from spending.
            var previousSeasonStarCore = _myDataSeason?.starCore ?? 0;

            // Detect a season rollover: the cached value (and the local-ahead floor derived from it)
            // belongs to whatever season was last fetched. If the server now reports a different
            // season, that carried value is from the old season and must NOT floor this fetch —
            // otherwise the new season opens showing the previous season's (higher) score. Compared
            // before _currentSeasonTime is overwritten with the new season below.
            var newSeasonId = data.CurrentSeason?.Season.ToString();
            var seasonChanged = _currentSeasonTime != null
                                && !string.IsNullOrEmpty(newSeasonId)
                                && _currentSeasonTime.seasonId != newSeasonId;

            // Parse season ranking list
            for (var i = 0; i < LeagueCount; i++)
                _rankListSeason[(League)i] = new List<RankingListInfo>();

            var clientLeague  = League.Bronze;
            var clientRankInLeague = -1;
            var foundMeInList = false;
            data.RankingList?.Sort((a, b) => CompareRanking(a.StarCore, a.UserName, b.StarCore, b.UserName));
            if (data.RankingList != null)
            {
                foreach (var item in data.RankingList)
                {
                    var idx  = LeagueForStarCore(item.StarCore);
                    var list = _rankListSeason[idx];
                    var row = new RankingListInfo
                    {
                        userName  = item.UserName,
                        guestName = item.ResolvedGuestName,
                        starCore  = item.StarCore,
                        rank      = list.Count + 1,
                        avatar    = item.Avatar,
                    };
                    // Re-map a row still under a pre-rename name onto the current identity so it
                    // collapses into the user's own row instead of showing as a stale ghost.
                    var effectiveName = NormalizeMyRowIdentity(row, myName);
                    list.Add(row);

                    if (effectiveName == myName)
                    {
                        foundMeInList = true;
                        clientLeague = idx;
                        clientRankInLeague = list.Count <= MaxLeagueSize ? list.Count : -1;
                    }
                }
            }

            var myData = data.MyData;
            var myRank = (clientRankInLeague > 0) ? clientRankInLeague : (myData?.Rank ?? -1);
            var myStarCore = myData?.StarCore ?? 0;
            // When my own row is present in the fetched list, the list-derived tier is authoritative
            // (it matches the row shown). When it isn't — e.g. the server truncates RankingList to a
            // top-N and I sit below it — fall back to the tier my star core falls into per the
            // LeaderboardConfig MinStarCore thresholds, rather than leaving clientLeague at its Bronze
            // default. Otherwise a high-scoring player outside the returned list would show as Bronze
            // and miss the tier achievements (GrantLeagueTierAchievements) their score has earned.
            var myLeague = foundMeInList ? clientLeague : LeagueForStarCore(myStarCore);

            _myDataSeason = new RankingUserInfo
            {
                userId   = "",
                userName = myName,
                rank     = myRank,
                starCore = myStarCore,
                league   = myLeague,
            };

            // DEBUG: dump the last 10 rows of my own league's RankingList + MyData from this fetch.
            var seasonList = _rankListSeason.TryGetValue(myLeague, out var myLeagueList)
                ? myLeagueList : new List<RankingListInfo>();
            var seasonDump = string.Join("\n",
                seasonList.Skip(Math.Max(0, seasonList.Count - 10))
                    .Select(r => $"  #{r.rank} {r.userName} = {r.starCore}"));
            LogManager.Log(
                $"[LeaderboardManager] Season fetch — myName='{myName}', league={myLeague}, " +
                $"MyData(rank={_myDataSeason.rank}, starCore={_myDataSeason.starCore}), " +
                $"RankingList(count={seasonList.Count}, last 10):\n{seasonDump}");

            // Tier rewards for every league the user has actually reached this season.
            GrantLeagueTierAchievements(myLeague);

            // Top-placement rewards for the Mega league this season (not lifetime rank).
            // Separate (non-exclusive) checks so a higher placement also unlocks the lower tiers.
            if (myLeague == League.Mega && myRank > 0)
            {
                var achievements = AchievementManager.Instance;
                if (achievements != null)
                {
                    if (myRank <= 10) achievements.SetReward(AchievementType.OceanElite,      1); // top 10
                    if (myRank <= 3)  achievements.SetReward(AchievementType.AbyssMonarch,    1); // top 3
                    if (myRank <= 2)  achievements.SetReward(AchievementType.OceanSovereign,  1); // top 2
                    if (myRank <= 1)  achievements.SetReward(AchievementType.LeviathanKing,   1); // top 1
                }
            }

            // If what was already cached (server + any local earn since) is ahead of this fetch's
            // value, replace my own row with it before firing the UI event — the server board only
            // refreshes every 2 min, so its MyData.StarCore is often stale, and a local increase must
            // never be rolled back by a stale fetch. Otherwise the freshly-fetched value stands.
            // On a season rollover the carried value is from the old season, so floor with this
            // fetch's own value instead — the fresh (correctly lower) server value stands.
            // Either way RefreshMySeasonDataLocal fires OnSeasonDataRefreshed.
            var seasonFloor = seasonChanged ? myStarCore : previousSeasonStarCore;
            if (seasonChanged) _lastKnownStarCoreBalance = null; // re-seed the local earn baseline for the new season
            RefreshMySeasonDataLocal(seasonFloor, myName);

            // Record the best this-season standing (tier + rank) for the SeasonRankRecord
            // personal best — tier first (Bronze < … < Mega), then smaller rank wins within a tier.
            if (_myDataSeason != null)
            {
                AchievementManager.Instance?.UpdateHighestSeasonRank((int)_myDataSeason.league, _myDataSeason.rank);

                if (_myDataSeason.rank >= 1 && _myDataSeason.rank <= 3)
                {
                    if (seasonChanged)
                    {
                        Spiro.NewsFeed.NewsFeedTriggerHandler.Instance?.OnSeasonEndRanking(
                            _myDataSeason.rank, _myDataSeason.league.ToString(), _currentSeasonTime?.seasonId ?? "season");
                    }
                    else
                    {
                        Spiro.NewsFeed.NewsFeedTriggerHandler.Instance?.OnInSeasonRankReached(
                            _myDataSeason.rank, _myDataSeason.league.ToString(), "Star Core");
                    }
                }
            }

            // Parse current season time
            if (data.CurrentSeason != null)
            {
                var start = TryParseDate(data.CurrentSeason.StartDate, DateTime.UtcNow);
                var end   = TryParseDate(data.CurrentSeason.EndDate,   DateTime.UtcNow.AddDays(7));
                _currentSeasonTime = new CurrentSeason
                {
                    seasonId  = data.CurrentSeason.Season.ToString(),
                    startDate = start,
                    endDate   = end,
                    isStarted = data.CurrentSeason.IsStarted,
                };
                OnSeasonTimeLoaded?.Invoke(_currentSeasonTime);
            }
        }
        
        private void ApplyLifetimeData(ServerLeaderboardLifetime data)
        {
            var myName = UserService.Instance?.GetUserName() ?? "";

            // Stable-sort the server list by star core desc (OrderByDescending preserves the server's
            // order for ties) and assign positional ranks (1..N).
            var serverList = (data.RankingList != null
                    ? data.RankingList.OrderByDescending(x => x.StarCore)
                    : Enumerable.Empty<ServerRankingListItem>())
                .Select((item, i) =>
                {
                    var row = new RankingListInfo
                    {
                        userName  = item.UserName,
                        guestName = item.ResolvedGuestName,
                        starCore  = item.StarCore,
                        rank      = i + 1,
                        avatar    = item.Avatar,
                    };
                    // Re-map a row still under a pre-rename name onto the current identity so it
                    // collapses into the user's own row instead of showing as a stale ghost.
                    NormalizeMyRowIdentity(row, myName);
                    return row;
                })
                .ToList();

            var myGuestName = UserService.Instance?.GetGuestName();
            _lifetimeServerMyStarCore = data.MyData?.StarCore ?? 0;
            _lifetimeServerMyRank     = data.MyData?.Rank     ?? -1;

            // Trust MyData.Rank for the user's own placement. When the server rank is within the
            // displayed top-N (MaxLeagueSize), physically MOVE the user's row to that position (the
            // client star-core sort can land them elsewhere, or the server may rank differently — e.g.
            // sorted position 50 but MyData.Rank 2 → move them to the 2nd slot), then renumber so the
            // list agrees with MyData.Rank. When the rank is beyond the cap, leave the list as-sorted
            // and just keep MyData for the summary row.
            if (_lifetimeServerMyRank >= 1 && _lifetimeServerMyRank <= MaxLeagueSize)
            {
                var myIdx = serverList.FindIndex(r => r.userName == myName);
                RankingListInfo myRow;
                if (myIdx >= 0)
                {
                    myRow = serverList[myIdx];
                    serverList.RemoveAt(myIdx);
                }
                else
                {
                    // Ranked within the cap but not present in the returned list — synthesize the row.
                    myRow = new RankingListInfo { userName = myName, guestName = myGuestName, starCore = _lifetimeServerMyStarCore, avatar = "" };
                }

                var targetIdx = Math.Min(_lifetimeServerMyRank - 1, serverList.Count);
                serverList.Insert(targetIdx, myRow);

                // A synthesized insert can push the list past the cap — trim the overflow tail.
                if (serverList.Count > MaxLeagueSize)
                    serverList.RemoveRange(MaxLeagueSize, serverList.Count - MaxLeagueSize);

                for (var i = 0; i < serverList.Count; i++)
                    serverList[i].rank = i + 1;
            }

            _lifetimeServerRows = serverList;

            // On a fetch, fully trust the server for both the list and the user's own standing.
            _rankListLifetime = CloneRows(serverList);
            _myDataLifetime = new RankingListInfo
            {
                userName  = myName,
                guestName = myGuestName,
                starCore  = _lifetimeServerMyStarCore,
                rank      = _lifetimeServerMyRank,
            };

            if (_lifetimeServerMyRank >= 1 && _lifetimeServerMyRank <= 3)
            {
                Spiro.NewsFeed.NewsFeedTriggerHandler.Instance?.OnInSeasonRankReached(
                    _lifetimeServerMyRank, _currentLeague.ToString(), "Lifetime");
            }

            OnLifetimeDataRefreshed?.Invoke(_myDataLifetime, _rankListLifetime);

            // Record the best lifetime/overall rank for the HighestRankRecord personal best —
            // a smaller rank number is a higher rank, so only a better (smaller) one is ever kept.
            if (_myDataLifetime != null)
                AchievementManager.Instance?.UpdateHighestOverallRank(_myDataLifetime.rank);
        }

        /// <summary>
        /// Clears all cached ranking/session state (own season+lifetime rows, per-league lists,
        /// season time, star-core delta baseline) on sign-out. LeaderboardManager is a session-long
        /// C# singleton (the static instance is never rebuilt across a sign-out), so without this,
        /// signing out and logging into a different (e.g. guest) account would keep showing the
        /// previous account's cached star core and ranking rows until overwritten piecemeal by the
        /// next fetch. Called by LoadingSceneManager.RestartLoginFlow() alongside the other managers' resets.
        /// </summary>
        public void ResetState()
        {
            _currentLeague = League.Bronze;
            _currentSeasonTime = null;
            _myDataSeason = null;
            _myDataLifetime = null;
            _rankListSeason = new Dictionary<League, List<RankingListInfo>>();
            _rankListLifetime = new List<RankingListInfo>();
            _lifetimeServerRows = new List<RankingListInfo>();
            _lifetimeServerMyStarCore = 0;
            _lifetimeServerMyRank = -1;
            _lastKnownStarCoreBalance = null;
            _oldUserNames.Clear();
            _resolvedGuestNameCache.Clear();
        }

        public void SetUserName(string oldName, string newName)
        {
            if (string.IsNullOrEmpty(oldName)) return;

            // Remember the name we're leaving so a stale fetch (server snapshot lags the rename by up
            // to RefreshIntervalSeconds) that still lists the user under it can be re-mapped onto the
            // current identity in NormalizeMyRowIdentity. Skip no-op renames and dupes; if the user
            // renamed back to a name that was previously "old", it's the live name again so drop it.
            if (oldName != newName && !_oldUserNames.Contains(oldName))
                _oldUserNames.Add(oldName);
            _oldUserNames.Remove(newName);

            if (_myDataSeason  != null) _myDataSeason.userName  = newName;
            if (_myDataLifetime != null) _myDataLifetime.userName = newName;

            foreach (var list in _rankListSeason.Values)
            {
                foreach (var item in list)
                {
                    if (item.userName == oldName) { item.userName = newName; break; }
                }
            }

            foreach (var item in _rankListLifetime)
            {
                if (item.userName == oldName) { item.userName = newName; break; }
            }

            // Keep the cached lifetime server snapshot in sync too — a later local-change simulation
            // rebuilds from it and finds the user's own row by the current name.
            foreach (var item in _lifetimeServerRows)
            {
                if (item.userName == oldName) { item.userName = newName; break; }
            }
        }

        // True when a fetched row's name belongs to the current user — either their live name or any
        // pre-rename name the server snapshot hasn't caught up on yet (see _oldUserNames).
        private bool IsMyRowName(string rowName, string myName)
            => !string.IsNullOrEmpty(rowName)
               && (rowName == myName || _oldUserNames.Contains(rowName));

        // Re-maps a fetched row that belongs to this user (current or a pre-rename name) onto the
        // current identity: current name + current avatar. Star core is intentionally left untouched
        // here — the user's own score on each board is owned by RefreshMySeasonDataLocal /
        // SimulateLifetimeLocalChange (season only ever moves up; lifetime mirrors the live balance),
        // so overriding it during parse would fight those. Returns the effective name to use for the
        // row (current name when re-mapped, otherwise the original) so league/rank detection matches.
        private string NormalizeMyRowIdentity(RankingListInfo row, string myName)
        {
            var myGuestName = UserService.Instance?.GetGuestName();
            var isMineByGuest = !string.IsNullOrEmpty(myGuestName) && row.guestName == myGuestName;
            if (!isMineByGuest && !IsMyRowName(row.userName, myName)) return row.userName;

            row.userName = myName;
            if (!string.IsNullOrEmpty(myGuestName)) row.guestName = myGuestName;
            var avatar = AvatarManager.Instance?.GetData().ToServerString();
            if (!string.IsNullOrEmpty(avatar)) row.avatar = avatar;
            return myName;
        }

        // ── Profile navigation helpers ────────────────────────────────────────

        /// <summary>
        /// True when <paramref name="row"/> belongs to the currently signed-in player
        /// (matched by guestName when present, or by current/pre-rename userName).
        /// </summary>
        public bool IsMyRow(RankingListInfo row)
        {
            if (row == null) return false;
            var ownGuestName = UserService.Instance?.GetGuestName();
            if (!string.IsNullOrEmpty(ownGuestName) && row.guestName == ownGuestName)
                return true;

            var ownUserName = UserService.Instance?.GetUserName() ?? "";
            if (IsMyRowName(row.userName, ownUserName))
                return true;

            return !string.IsNullOrEmpty(ownGuestName) && row.userName == ownGuestName;
        }

        public bool TryGetCachedGuestName(string userName, string avatar, out string guestName)
        {
            guestName = null;
            if (string.IsNullOrWhiteSpace(userName)) return false;
            return _resolvedGuestNameCache.TryGetValue(BuildGuestNameCacheKey(userName, avatar), out guestName)
                   && !string.IsNullOrWhiteSpace(guestName);
        }

        public void CacheResolvedGuestName(string userName, string avatar, string guestName)
        {
            if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(guestName)) return;
            _resolvedGuestNameCache[BuildGuestNameCacheKey(userName, avatar)] = guestName.Trim();
        }

        private static string BuildGuestNameCacheKey(string userName, string avatar)
            => $"{(userName ?? "").Trim()}|{(avatar ?? "").Trim()}";

        /// <summary>
        /// Pick the matching user's <c>guest_name</c> from <c>/api/community/search</c> results when
        /// the leaderboard payload does not include <c>guestName</c>. Only exact name matches (with
        /// optional avatar tie-breaker) are accepted — loose substring matches are ignored.
        /// </summary>
        public static string FindMatchingGuestName(
            IReadOnlyList<FindFriendUser> users,
            string targetUserName,
            string targetAvatar)
        {
            if (users == null || users.Count == 0 || string.IsNullOrWhiteSpace(targetUserName))
                return null;

            var trimmedTargetName = targetUserName.Trim();
            var trimmedTargetAvatar = (targetAvatar ?? "").Trim();
            var hasTargetAvatar = !string.IsNullOrEmpty(trimmedTargetAvatar);

            string exactNameOnly = null;
            string caseInsensitiveWithAvatar = null;
            string caseInsensitiveOnly = null;
            string exactGuestName = null;

            for (var i = 0; i < users.Count; i++)
            {
                var u = users[i];
                if (u == null || string.IsNullOrWhiteSpace(u.GuestName)) continue;

                var candidateGuest = u.GuestName.Trim();
                var candidateName = (u.UserName ?? "").Trim();
                var candidateAvatar = (u.Avatar ?? "").Trim();
                var avatarMatches = hasTargetAvatar && string.Equals(candidateAvatar, trimmedTargetAvatar, StringComparison.Ordinal);

                if (string.Equals(candidateName, trimmedTargetName, StringComparison.Ordinal))
                {
                    if (avatarMatches) return candidateGuest;
                    if (exactNameOnly == null) exactNameOnly = candidateGuest;
                    continue;
                }

                if (string.Equals(candidateName, trimmedTargetName, StringComparison.OrdinalIgnoreCase))
                {
                    if (avatarMatches && caseInsensitiveWithAvatar == null)
                        caseInsensitiveWithAvatar = candidateGuest;
                    else if (caseInsensitiveOnly == null)
                        caseInsensitiveOnly = candidateGuest;
                    continue;
                }

                if (exactGuestName == null && string.Equals(candidateGuest, trimmedTargetName, StringComparison.Ordinal))
                    exactGuestName = candidateGuest;
            }

            return exactNameOnly
                   ?? caseInsensitiveWithAvatar
                   ?? caseInsensitiveOnly
                   ?? exactGuestName;
        }
        
        public void PrevLeague()
        {
            if (!HasPrevLeague) return;
            _currentLeague--;
            LogManager.Log($"[LeaderboardManager] PrevLeague → {_currentLeague}");
            UpdateCurrentLeague();
        }
        
        public void NextLeague()
        {
            if (!HasNextLeague) return;
            _currentLeague++;
            LogManager.Log($"[LeaderboardManager] NextLeague → {_currentLeague}");
            UpdateCurrentLeague();
        }

        public void UpdateCurrentLeague()
        {
            OnLeagueChanged?.Invoke(_currentLeague);
            EmitCurrentLeagueData();
        }

        private void EmitCurrentLeagueData()
        {
            if (_myDataSeason != null)
            {
                var list = _rankListSeason.TryGetValue(_currentLeague, out var l)
                    ? l : new List<RankingListInfo>();
                OnSeasonDataRefreshed?.Invoke(_myDataSeason, list);
            }
        }

        // Re-emit the cached LIFETIME board (my summary row + full list) straight from cached state,
        // without touching the star-core balance or the local delta baseline. The Leaderboard screen
        // calls this when the Lifetime tab is (re)shown so the visible panel always paints its OWN
        // board's data — the season and lifetime panels are only toggled active/inactive (never
        // destroyed) while the app runs, so without an explicit lifetime emit the lifetime panel could
        // keep showing whatever the season emit path last pushed. No-op until a fetch has populated
        // lifetime data.
        public void EmitCachedLifetimeData()
        {
            if (_myDataLifetime != null)
                OnLifetimeDataRefreshed?.Invoke(_myDataLifetime, _rankListLifetime);
        }

        // ── Local (pre-fetch) my-data patch ───────────────────────────────────

        /// <summary>
        /// Patch the current user's own standing from local state and re-fire the UI refresh events,
        /// without waiting for the next 2-minute server fetch. Updates the user's own entry inside
        /// each ranking list (re-sorted + re-ranked so the row's number and position stay
        /// consistent); only the user's own star core is changed, every other row keeps its server
        /// value. No-op until the first server fetch has populated the cached data. Called by
        /// LeaderboardSceneManager whenever the screen is (re)opened (catching up on any change
        /// missed while this manager was disabled), and after each server fetch applies.
        /// Season: only a genuine increase since the balance was last observed is added on top of
        /// the currently-known value — never shows a number lower than what's already cached.
        /// Lifetime: always mirrors the current raw star-core balance directly, no delta tracking;
        /// a zero balance stays unranked (rank "-") like season instead of being force-ranked last.
        /// </summary>
        public void RefreshMyDataFromLocal()
        {
            var myName = UserService.Instance?.GetUserName() ?? "";
            if (string.IsNullOrEmpty(myName)) return;

            var increase = ConsumePositiveStarCoreDelta(BalancesManager.Instance?.StarCore ?? 0);
            ApplyLocalSeasonStarCoreIncrease(increase); // increase is 0 when there's nothing new —
                                                         // still re-emits the cached data so the UI
                                                         // isn't stale.
            RefreshMyLifetimeFromLocalBalance();

            // Persist the recomputed state (local patch — no fetch-time stamp).
            SaveToDisk(stampFetchTime: false);
        }

        // candidateStarCore is the value to potentially adopt for the user's own row — either the
        // previously-cached value re-offered across a fetch, or (cached + a confirmed local earn)
        // from ApplyLocalSeasonStarCoreIncrease. Never a raw, possibly-spent-down balance.
        private void RefreshMySeasonDataLocal(long candidateStarCore, string myName)
        {
            if (_myDataSeason == null) return; // no server data cached yet — wait for the fetch

            // Outside the live season window (upcoming or ended), this season's standing is frozen at
            // the server's value. Star core earned before the season opens or after it closes counts
            // only toward lifetime, never this season — so skip the override here and just re-emit the
            // fetched season data. (The lifetime board is refreshed independently via
            // RefreshMyLifetimeFromLocalBalance and is unaffected by the season window.)
            if (IsOutsideSeason())
            {
                EmitCurrentLeagueData();
                return;
            }

            // Only replace when the candidate is strictly ahead of the currently-known value — the
            // server board refreshes only every 2 min, so its MyData.StarCore is often behind what the
            // user just earned. When it isn't ahead, keep the current data as-is and just re-emit it.
            if (candidateStarCore <= _myDataSeason.starCore)
            {
                EmitCurrentLeagueData();
                return;
            }

            // Flatten the per-league buckets, update (or add) the user's own row, then re-partition
            // and re-rank exactly like ApplySeasonData so star core / league / rank / position stay
            // mutually consistent.
            var all = new List<RankingListInfo>();
            foreach (var bucket in _rankListSeason.Values)
                all.AddRange(bucket);

            var mine = all.Find(r => r.userName == myName);
            if (mine != null) mine.starCore = candidateStarCore;
            else all.Add(new RankingListInfo { userName = myName, guestName = UserService.Instance?.GetGuestName(), starCore = candidateStarCore, avatar = "" });

            for (var i = 0; i < LeagueCount; i++)
                _rankListSeason[(League)i] = new List<RankingListInfo>();

            all.Sort((a, b) => CompareRanking(a.starCore, a.userName, b.starCore, b.userName));

            var clientLeague = League.Bronze;
            var clientRankInLeague = -1;

            foreach (var item in all)
            {
                var idx  = LeagueForStarCore(item.starCore);
                var list = _rankListSeason[idx];
                item.rank = list.Count + 1;
                list.Add(item);
                if (item.userName == myName)
                {
                    clientLeague = idx;
                    clientRankInLeague = list.Count <= MaxLeagueSize ? list.Count : -1;
                }
            }

            _myDataSeason.starCore = candidateStarCore;
            _myDataSeason.league   = clientLeague;
            _myDataSeason.rank     = clientRankInLeague > 0 ? clientRankInLeague : _myDataSeason.rank;

            // Re-fire with the (possibly re-partitioned) list for the league currently being browsed.
            EmitCurrentLeagueData();
        }

        // Simulates a local star-core change on the lifetime board between server fetches, so a change
        // shows immediately instead of waiting up to RefreshIntervalSeconds. Always rebuilds from the
        // last server snapshot (_lifetimeServerRows) rather than the previously-simulated list, so
        // repeated simulations never accumulate drift; the next fetch (ApplyLifetimeData) fully trusts
        // the server again.
        //
        // 1. MyData's star core is ALWAYS updated with the new value (for the user's summary row).
        // 2. The new rank is recalculated with that star core, placing the user at the BOTTOM of any
        //    tie group: rank = (rows strictly above) + (rows with equal star core) + 1.
        //    • rank within the top MaxLeagueSize (200): update MyData.rank AND place the user in the
        //      list at that rank (push everyone below down one, drop anyone past the cap).
        //    • rank beyond the cap: leave MyData.rank unchanged and the RankingList as the server
        //      snapshot — only the star core moved (the top-200 list can't place the user accurately).
        private void SimulateLifetimeLocalChange(long newStarCore, string myName)
        {
            if (_myDataLifetime == null) return; // no server data cached yet — wait for the fetch

            // 1. Always update MyData's star core for the user's own summary row.
            _myDataLifetime.starCore = newStarCore;

            // Rank against the server snapshot's OTHER rows (fresh clones, user removed); keep the
            // user's avatar in case we re-add their row below.
            var others = CloneRows(_lifetimeServerRows);
            var myOldRow = others.Find(r => r.userName == myName);
            var myAvatar = myOldRow?.avatar ?? "";
            others.RemoveAll(r => r.userName == myName);

            // A zero balance stays unranked (rank "-"), matching the season board; not force-placed.
            if (newStarCore <= 0)
            {
                _myDataLifetime.rank = -1;
                for (var i = 0; i < others.Count; i++) others[i].rank = i + 1;
                _rankListLifetime = others;
                OnLifetimeDataRefreshed?.Invoke(_myDataLifetime, _rankListLifetime);
                return;
            }

            // 2. Recalculate the rank at the bottom of any tie group.
            int above = 0, equal = 0;
            foreach (var r in others)
            {
                if (r.starCore > newStarCore)       above++;
                else if (r.starCore == newStarCore) equal++;
            }
            int newRank = above + equal + 1;

            if (newRank <= MaxLeagueSize)
            {
                // Within the top-N: update MyData.rank AND place the user in the list at that rank.
                _myDataLifetime.rank = newRank;
                var myRow = new RankingListInfo { userName = myName, guestName = UserService.Instance?.GetGuestName(), starCore = newStarCore, avatar = myAvatar };
                int insertIndex = Math.Min(newRank - 1, others.Count);
                others.Insert(insertIndex, myRow);
                if (others.Count > MaxLeagueSize)
                    others.RemoveRange(MaxLeagueSize, others.Count - MaxLeagueSize);
                for (var i = 0; i < others.Count; i++)
                    others[i].rank = i + 1;
                _rankListLifetime = others;
            }
            else
            {
                // Beyond the cap: MyData.rank is left unchanged (the top-200 list can't place the user
                // accurately) and the RankingList stays as the last server snapshot.
                _rankListLifetime = CloneRows(_lifetimeServerRows);
            }

            OnLifetimeDataRefreshed?.Invoke(_myDataLifetime, _rankListLifetime);
        }

        // Deep-copies a row list so the simulated display list can be renumbered without mutating the
        // cached server snapshot (_lifetimeServerRows), which every simulation re-reads from.
        private static List<RankingListInfo> CloneRows(List<RankingListInfo> src)
        {
            var dst = new List<RankingListInfo>(src.Count);
            foreach (var r in src)
                dst.Add(new RankingListInfo { userId = r.userId, userName = r.userName, guestName = r.guestName, starCore = r.starCore, rank = r.rank, avatar = r.avatar });
            return dst;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        // Deterministic ordering for every ranking sort: star core descending, then user name
        // ascending (ordinal) as a stable tie-breaker. List.Sort is an unstable sort, so users tied
        // on the same star core would otherwise land in an arbitrary order that differs between each
        // re-sort (server parse, local season re-rank, local lifetime re-rank). That made a tied
        // user's positional rank jitter, so the value fed to the SeasonRankRecord / HighestRankRecord
        // achievements could end up one off from the rank shown in the list (e.g. 13 or 15 recorded
        // for a user actually sitting at 14). A fixed tie-break keeps every sort placing the same
        // user at the same position, so the achievement rank always matches the row the user sees.
        private static int CompareRanking(long starCoreA, string nameA, long starCoreB, string nameB)
        {
            var byStarCore = starCoreB.CompareTo(starCoreA); // higher star core ranks first
            return byStarCore != 0
                ? byStarCore
                : string.CompareOrdinal(nameA ?? "", nameB ?? "");
        }

        // Maps a season star core to its league using the LeaderboardConfig ranges. A league spans
        // [GetMinStarScore, GetMaxStarScore], where the upper bound is the next league's minimum, and
        // a value exactly on a boundary belongs to the LOWER league — e.g. with Silver's min at 1000,
        // star core 1000 is still Bronze and Silver starts at 1001 (matching the displayed
        // "From 0 to 1000" / "From > 1000 to 5000" ranges). Walks lowest → highest and returns the
        // first league whose max the score doesn't exceed; the top league's max is long.MaxValue, so
        // it catches everything above. This is the single source of truth for row bucketing (both
        // parse loops) and for placing the user's own tier when their row isn't in the fetched list.
        private League LeagueForStarCore(long starCore)
        {
            for (var tier = (int)League.Bronze; tier < (int)League.Mega; tier++)
            {
                var league = (League)tier;
                if (starCore <= _config.GetMaxStarScore(league))
                    return league;
            }
            return League.Mega;
        }

        // True when the current season time is known AND now falls outside the live window — either the
        // season hasn't started yet (isStarted == false, upcoming) or it has already passed its end date
        // (ended). Used to freeze the season board / SeasonRankRecord against local star-core patches
        // outside the season: an ended season is final, and an upcoming one hasn't opened for scoring.
        // An unknown season (no cached time yet) is NOT treated as outside, so the board still patches
        // — the lifetime board is season-independent and is unaffected either way.
        private bool IsOutsideSeason()
        {
            return _currentSeasonTime != null
                   && (!_currentSeasonTime.isStarted || DateTime.UtcNow >= _currentSeasonTime.endDate);
        }

        // Always parse with InvariantCulture, never the device's CurrentCulture: the server sends an
        // ISO-8601 date, but some device locales/calendars (e.g. Hijri, Thai Buddhist, Persian, or
        // locales with different separators/digits) fail to parse it under CurrentCulture. On failure
        // the caller's fallback (UtcNow.AddDays(7)) kicks in, which surfaced as a bogus "6D 23H 59M"
        // season countdown on those devices. Invariant parses the ISO string on every locale.
        private static DateTime TryParseDate(string s, DateTime fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
                ? dt
                : fallback;
        }

        private ServerLeaderboardSeason GetSeasonTestData()
        {
            return new ServerLeaderboardSeason
            {
                RankingList = new List<ServerRankingListItem>
                {
                    // Bronze 0
                    new() { UserName = "TestUser", StarCore = 0,   Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 100, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 200, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 300, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 400, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 500, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 600, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 700, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 800, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 900, Avatar = "" },
                    // Silver 1000
                    new() { UserName = "TestUser", StarCore = 1000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 1400, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 1800, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 2200, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 2600, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 3000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 3400, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 3600, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 3800, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 4600, Avatar = "" },
                    // Gold 5000
                    new() { UserName = "TestUser", StarCore = 5000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 5400, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 5800, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 6200, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 6600, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 7000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 7400, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 7800, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 8200, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 9600, Avatar = "" },
                    // Platinum 10000
                    new() { UserName = "TestUser", StarCore = 10000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 14000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 18000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 22000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 26000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 30000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 34000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 38000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 42000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 46000, Avatar = "" },
                    // Diamond 50000
                    new() { UserName = "TestUser", StarCore = 50000,  Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 58000,  Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 66000,  Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 74000,  Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 100000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 110000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 120000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 130000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 135000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 140000, Avatar = "" },
                    // Mega 150000
                    new() { UserName = UserService.Instance?.GetUserName() ?? "You", StarCore = 650000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 150000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 200000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 250000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 300000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 350000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 400000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 450000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 500000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 550000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 600000, Avatar = "" },
                },
                MyData = new ServerUserRankingInfo
                {
                    Rank = 9,
                    StarCore = 60000,
                },
                CurrentSeason = new ServerCurrentSeason
                {
                    Season = 1,
                    // Dynamic so the test season is always live: started now, ends one month from now.
                    StartDate = DateTime.UtcNow.ToString("o"),
                    EndDate = DateTime.UtcNow.AddMonths(1).ToString("o"),
                    IsStarted = true,
                }
            };
        }
        
        private ServerLeaderboardLifetime GetLifetimeTestData()
        {
            return new ServerLeaderboardLifetime
            {
                RankingList = new List<ServerRankingListItem>
                {
                    // Bronze 0
                    new() { UserName = "TestUser", StarCore = 0,   Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 100, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 200, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 300, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 400, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 500, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 600, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 700, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 800, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 900, Avatar = "" },
                    // Silver 1000
                    new() { UserName = "TestUser", StarCore = 1000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 1400, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 1800, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 2200, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 2600, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 3000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 3400, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 3600, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 3800, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 4600, Avatar = "" },
                    // Gold 5000
                    new() { UserName = "TestUser", StarCore = 5000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 5400, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 5800, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 6200, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 6600, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 7000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 7400, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 7800, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 8200, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 9600, Avatar = "" },
                    // Platinum 10000
                    new() { UserName = "TestUser", StarCore = 10000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 14000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 18000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 22000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 26000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 30000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 34000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 38000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 42000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 46000, Avatar = "" },
                    // Diamond 50000
                    new() { UserName = "TestUser", StarCore = 50000,  Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 58000,  Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 66000,  Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 74000,  Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 100000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 110000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 120000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 130000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 135000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 140000, Avatar = "" },
                    // Mega 150000
                    new() { UserName = UserService.Instance?.GetUserName() ?? "You", StarCore = 650000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 150000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 200000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 250000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 300000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 350000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 400000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 450000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 500000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 550000, Avatar = "" },
                    new() { UserName = "TestUser", StarCore = 600000, Avatar = "" },
                },
                MyData = new ServerUserRankingInfo
                {
                    Rank = 1,
                    StarCore = 650000,
                }
            };
        }
    }
}

