using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Shared;
// TEMP: kept for the disabled animation call sites below.
using Spiro.Shared.UI;
using Spiro.Home;
using Spiro.Localization;
using Utilities;

public enum LeaderboardTab
{
    Season,
    Lifetime
}

namespace Spiro.Leaderboard
{
    public class LeaderboardSceneManager : MonoBehaviour
    {
        [Header("General")]
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private Button seasonTabButton;
        [SerializeField] private Button lifetimeTabButton;
        [SerializeField] private GameObject seasonTabOn;
        [SerializeField] private GameObject lifetimeTabOn;

        // LeaderboardManager is now a plain C# singleton (not a MonoBehaviour on this prefab), so it's
        // accessed via its Instance instead of a serialized reference. All the manager.X call sites
        // below keep working unchanged through this property.
        private LeaderboardManager manager => LeaderboardManager.Instance;
        
        [Header("Season Panel")]
        [SerializeField] private GameObject seasonPanel;
        [SerializeField] private TMP_Text seasonCountdownText;
        [SerializeField] private Image leagueCrownImage;
        [SerializeField] private Button leftArrowBtn;
        [SerializeField] private Button rightArrowBtn;
        [SerializeField] private TMP_Text leagueDescriptionText;
        [SerializeField] private TMP_Text seasonMyRankText;
        [SerializeField] private TMP_Text seasonMyNameText;
        [SerializeField] private TMP_Text seasonMyStarCoreText;
        [SerializeField] private Image seasonMyLeagueIcon;
        [SerializeField] private AvatarRenderer seasonMyAvatarRenderer;
        [SerializeField] private Button seasonMyRowButton;
        [SerializeField] private GameObject seasonListItemPrefab;
        [SerializeField] private ScrollRect seasonScrollRect;
        
        [Header("Lifetime Panel")]
        [SerializeField] private GameObject lifetimePanel;
        [SerializeField] private TMP_Text lifetimeMyRankText;
        [SerializeField] private TMP_Text lifetimeMyNameText;
        [SerializeField] private TMP_Text lifetimeMyStarCoreText;
        [SerializeField] private AvatarRenderer lifetimeMyAvatarRenderer;
        [SerializeField] private Button lifetimeMyRowButton;
        [SerializeField] private GameObject lifetimeListItemPrefab;
        [SerializeField] private ScrollRect lifetimeScrollRect;
        
        private static readonly Dictionary<League, string> LeagueTitleKeys = new Dictionary<League, string>
        {
            { League.Bronze,   "bronze_leaderboard_title" },
            { League.Silver,   "silver_leaderboard_title" },
            { League.Gold,     "gold_leaderboard_title" },
            { League.Platinum, "platinum_leaderboard_title" },
            { League.Diamond,  "diamond_leaderboard_title" },
            { League.Mega,     "mega_leaderboard_title" },
        };

        // Per-league star-core range description keys. Each value in en.json/vi.json already includes
        // the leading "<sprite …>" tag, so the key must be passed to LocalizedText.SetText directly
        // (the exact-key path) — building "<sprite …> {desc}" and routing that through SetText edge-
        // strips the leading '<' and re-prepends it onto the resolved value, producing a stray "<<".
        private static readonly Dictionary<League, string> LeagueDescKeys = new Dictionary<League, string>
        {
            { League.Bronze,   "star_core_range_1" },
            { League.Silver,   "star_core_range_2" },
            { League.Gold,     "star_core_range_3" },
            { League.Platinum, "star_core_range_4" },
            { League.Diamond,  "star_core_range_5" },
            { League.Mega,     "star_core_range_6" },
        };

        [Header("List Virtualization")]
        // Row metrics for the recycling lists — must match the LeaderboardItem prefab height and the
        // old VerticalLayoutGroup spacing (144 + 20). Exposed so they can be tuned without a rebuild.
        [SerializeField] private float rowHeight = 144f;
        [SerializeField] private float rowSpacing = 20f;
        [SerializeField] private int rowBuffer = 2;

        // Cap how many rows a list can virtualize (each league's season list and the lifetime list)
        // so a large server payload never drives an unbounded content height.
        private const int MaxDisplayItems = 200;
        private const string NoConnectionTitleKey   = "no_connection_title";
        private const string NoConnectionMessageKey = "no_connection_message";

        private LeaderboardTab _activeTab = LeaderboardTab.Season;
        private Coroutine _countdownCo;
        private int _profileRequestVersion;
        private string _inFlightProfileKey;

        // Virtualized lists (one per scroll view). Only the rows that fit the viewport are ever
        // instantiated; they recycle as the user scrolls, so a 200-row list has the cost of a
        // ~12-row one for both instantiation and layout. Created lazily on first data bind.
        private RecyclingRankingList _seasonList;
        private RecyclingRankingList _lifetimeList;

        // True right after the Season tab is opened while the user's own league isn't known yet
        // (no season data fetched this session yet) — makes the next season data refresh jump the
        // browsed league to the user's own once, instead of leaving it on the Bronze default.
        private bool _pendingLeagueSync;

        private LocalizedText _titleLocalized;
        private LocalizedText _leagueDescriptionLocalized;
        private LocalizedText _seasonCountdownLocalized;
        private bool _isActiveScene;

        private void Awake()
        {
            seasonTabButton.onClick.AddListener(()=>
            {
                FunnelTrackingService.Instance.SetFeatureName("this_season");
                OnSeasonTabPressed();
            });
            lifetimeTabButton.onClick.AddListener(() =>
            {
                FunnelTrackingService.Instance.SetFeatureName("overall");
                OnLifetimeTabPressed();
            });
            leftArrowBtn.onClick.AddListener(OnPrevLeaguePressed);
            rightArrowBtn.onClick.AddListener(OnNextLeaguePressed);

            seasonMyRowButton = LeaderboardItem.EnsureRowButton(
                ResolveMyDataRowObject(seasonMyAvatarRenderer, seasonPanel), seasonMyRowButton);
            if (seasonMyRowButton != null) seasonMyRowButton.onClick.AddListener(OnMyRowClicked);

            lifetimeMyRowButton = LeaderboardItem.EnsureRowButton(
                ResolveMyDataRowObject(lifetimeMyAvatarRenderer, lifetimePanel), lifetimeMyRowButton);
            if (lifetimeMyRowButton != null) lifetimeMyRowButton.onClick.AddListener(OnMyRowClicked);

            _titleLocalized = titleText != null ? titleText.GetComponent<LocalizedText>() : null;
            _leagueDescriptionLocalized = leagueDescriptionText != null ? leagueDescriptionText.GetComponent<LocalizedText>() : null;
            _seasonCountdownLocalized = seasonCountdownText != null ? seasonCountdownText.GetComponent<LocalizedText>() : null;
        }

        private void OnEnable()
        {
            if (ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene != "LeaderboardScene")
                return;

            _isActiveScene = true;
            FunnelTrackingService.Instance.SetSceneName("leaderboard_scene");
            if (_activeTab == LeaderboardTab.Season)
            {
                FunnelTrackingService.Instance.SetFeatureName("season");
            }
            else
            {
                FunnelTrackingService.Instance.SetFeatureName("lifetime");
            }
                
            SubscribeEvents();

            SelectTab(_activeTab, false);
            RefreshMyAvatar();

            // Reflect the current local star-core balance immediately, so the "my" rows and the
            // user's own list entry aren't stale while waiting for the next 2-minute server fetch.
            manager.RefreshMyDataFromLocal();
        }

        private void OnDisable()
        {
            if (!_isActiveScene) return;
            _isActiveScene = false;
            ++_profileRequestVersion;
            _inFlightProfileKey = null;

            UnsubscribeEvents();
            
            if (_countdownCo != null)
            {
                StopCoroutine(_countdownCo);
                _countdownCo = null;
            }
        }
        
        private void SubscribeEvents()
        {
            manager.OnLeagueChanged           += HandleLeagueChanged;
            manager.OnSeasonTimeLoaded        += HandleSeasonTimeLoaded;
            manager.OnSeasonDataRefreshed     += HandleSeasonDataRefreshed;
            manager.OnLifetimeDataRefreshed   += HandleLifetimeDataRefreshed;
            manager.OnError                   += HandleError;
            
            if (AvatarManager.Instance != null)
                AvatarManager.Instance.OnAvatarChanged += HandleMyAvatarChanged;
        }

        private void UnsubscribeEvents()
        {
            manager.OnLeagueChanged           -= HandleLeagueChanged;
            manager.OnSeasonTimeLoaded        -= HandleSeasonTimeLoaded;
            manager.OnSeasonDataRefreshed     -= HandleSeasonDataRefreshed;
            manager.OnLifetimeDataRefreshed   -= HandleLifetimeDataRefreshed;
            manager.OnError                   -= HandleError;
            
            if (AvatarManager.Instance != null)
                AvatarManager.Instance.OnAvatarChanged -= HandleMyAvatarChanged;
        }
        
        private void SelectTab(LeaderboardTab tab, bool vibrate = true)
        {
            if (vibrate) VibrationHelper.Vibrate();
            _activeTab = tab;

            var isSeason = tab == LeaderboardTab.Season;

            if (isSeason)
            {
                // Default the browsed league to the user's own, so the scroll list matches the
                // "MyDataRow" summary right away instead of always starting at Bronze. If the
                // user's league isn't known yet (season data hasn't been fetched this session),
                // fall back to Bronze and catch up once the data arrives (see HandleSeasonDataRefreshed).
                if (manager.HasMySeasonData)
                {
                    _pendingLeagueSync = false;
                    manager.SetCurrentLeague(manager.MyLeague);
                }
                else
                {
                    _pendingLeagueSync = true;
                    manager.SetCurrentLeague(League.Bronze);
                }

                // Emit the SEASON board (my summary row + the browsed league's list) into the
                // season panel. UpdateCurrentLeague also fires OnLeagueChanged for the title/crown/arrows.
                manager.UpdateCurrentLeague();
            }
            else
            {
                // Lifetime tab: emit the LIFETIME board's OWN cached data (my summary row + the
                // lifetime list) — never the season list. The panels are only toggled active/inactive
                // (never destroyed) while the app runs, so on every (re)open the visible lifetime
                // panel must be repainted from its own board instead of inheriting whatever the
                // season emit last pushed.
                manager.EmitCachedLifetimeData();
            }

            seasonPanel .SetActive(isSeason);
            lifetimePanel.SetActive(!isSeason);

            seasonTabOn.SetActive(isSeason);
            lifetimeTabOn.SetActive(!isSeason);
            
            seasonScrollRect.verticalNormalizedPosition = 1f;
            lifetimeScrollRect.verticalNormalizedPosition = 1f;

            // Re-layout the now-visible list: its data may have been bound while the panel (and thus
            // its viewport) was inactive, so the visible rows were never placed. Refresh is a no-op
            // when no data has been bound yet.
            if (isSeason) SeasonList?.Refresh();
            else LifetimeList?.Refresh();

            UpdateLeagueDisplay();

            // Re-apply the countdown from the cached season time whenever the Season tab is shown.
            // The season panel's LocalizedText re-renders "countdown_dhm" without its one-off args on
            // re-enable (reverting to the "Loading" placeholder), so the text must be re-set here.
            if (isSeason && manager.CurrentSeasonTime != null)
                HandleSeasonTimeLoaded(manager.CurrentSeasonTime);
        }
        
        private void UpdateLeagueDisplay()
        {
            string titleKeyOrLiteral;
            switch (_activeTab)
            {
                case LeaderboardTab.Season:
                    titleKeyOrLiteral = LeagueTitleKeys[manager.CurrentLeague];
                    break;
                case LeaderboardTab.Lifetime:
                    titleKeyOrLiteral = "lifetime_leaderboard_title";
                    break;
                default:
                    titleKeyOrLiteral = "LEADERBOARD";
                    break;
            }
            if (_titleLocalized != null) _titleLocalized.SetText(titleKeyOrLiteral);
            else titleText.text = LocalizationService.Resolve(titleKeyOrLiteral) ?? titleText.text;

            var sprite = manager.GetCrownIcon(manager.CurrentLeague);
            leagueCrownImage.sprite = sprite;   // big crown in CrownWrapper
            var leagueDescriptionKey = LeagueDescKeys[manager.CurrentLeague];
            if (_leagueDescriptionLocalized != null) _leagueDescriptionLocalized.SetText(leagueDescriptionKey);
            else leagueDescriptionText.text = LocalizationService.Resolve(leagueDescriptionKey) ?? leagueDescriptionText.text;

            leftArrowBtn.gameObject.SetActive(manager.HasPrevLeague);
            rightArrowBtn.gameObject.SetActive(manager.HasNextLeague);
        }
        
        private void RefreshMyAvatar()
        {
            if (AvatarManager.Instance == null) return;
            ApplyMyAvatar(AvatarManager.Instance.GetData());
        }
        
        private void ApplyMyAvatar(UserAvatarData data)
        {
            seasonMyAvatarRenderer.SetAvatarData(data);
            lifetimeMyAvatarRenderer.SetAvatarData(data);
        }

        private void HandleMyAvatarChanged(UserAvatarData data) => ApplyMyAvatar(data);

        // ── Buttons ──
        
        public void OnSeasonTabPressed()  => SelectTab(LeaderboardTab.Season);
        
        public void OnLifetimeTabPressed() => SelectTab(LeaderboardTab.Lifetime);

        public void OnPrevLeaguePressed() {
            VibrationHelper.Vibrate();
            manager.PrevLeague();
        }
        public void OnNextLeaguePressed() {
            VibrationHelper.Vibrate();
            manager.NextLeague();
        }

        private static GameObject ResolveMyDataRowObject(AvatarRenderer renderer, GameObject panelRoot)
        {
            if (renderer == null) return null;

            var stopAt = panelRoot != null ? panelRoot.transform : null;
            for (var t = renderer.transform.parent; t != null && t != stopAt; t = t.parent)
            {
                if (t.name == "MyDataRow")
                    return t.gameObject;
            }

            return renderer.transform.parent != null
                ? renderer.transform.parent.gameObject
                : renderer.gameObject;
        }

        private void OnMyRowClicked()
        {
            VibrationHelper.Vibrate();
            if (GameNavigationService.Instance == null)
            {
                LogManager.LogWarning("[LeaderboardSceneManager] OnMyRowClicked – GameNavigationService.Instance is null.");
                return;
            }

            // Route via GoToUserProfile(ownGuestName) instead of GoToOwnProfile() so LeaderboardScene
            // stays on the community back stack (Back returns to Leaderboard, not Home).
            var ownGuestName = UserService.Instance?.GetGuestName();
            if (!string.IsNullOrWhiteSpace(ownGuestName))
                GameNavigationService.Instance.GoToUserProfile(ownGuestName);
            else
                GameNavigationService.Instance.GoToOwnProfile();
        }

        private void OnRowClicked(RankingListInfo data)
        {
            if (data == null) return;

            // Handle the current player's own row locally (offline-safe, and /api/community/search
            // deliberately excludes the caller).
            if (manager.IsMyRow(data))
            {
                OnMyRowClicked();
                return;
            }

            if (BlockedByNoConnection()) return;
            VibrationHelper.Vibrate();

            if (!string.IsNullOrWhiteSpace(data.guestName))
            {
                OpenUserProfile(data.guestName);
                return;
            }

            if (manager.TryGetCachedGuestName(data.userName, data.avatar, out var cachedGuestName))
            {
                data.guestName = cachedGuestName;
                OpenUserProfile(cachedGuestName);
                return;
            }

            var key = $"{(data.userName ?? "").Trim()}|{(data.avatar ?? "").Trim()}";
            if (_inFlightProfileKey == key) return;
            _inFlightProfileKey = key;
            _ = ResolveAndOpenProfileAsync(data, ++_profileRequestVersion);
        }

        private async Task ResolveAndOpenProfileAsync(RankingListInfo data, int version)
        {
            try
            {
                var keyword = (data.userName ?? "").Trim();
                if (keyword.Length < 3)
                {
                    LogManager.LogWarning($"[LeaderboardSceneManager] Cannot resolve profile for '{data.userName}': guestName is missing and keyword length < 3.");
                    return;
                }

                if (ServerApiCall.Instance == null)
                {
                    LogManager.LogWarning("[LeaderboardSceneManager] ResolveAndOpenProfileAsync – ServerApiCall.Instance is null.");
                    return;
                }

                var resp = await ServerApiCall.Instance.SearchCommunity(keyword.ToLowerInvariant());
                if (!isActiveAndEnabled || !_isActiveScene || version != _profileRequestVersion) return;

                if (!resp.Success || resp.Data?.Users == null)
                {
                    LogManager.LogWarning($"[LeaderboardSceneManager] SearchCommunity failed for '{data.userName}': {resp.Error?.Code} – {resp.Error?.Message}");
                    return;
                }

                var guestName = LeaderboardManager.FindMatchingGuestName(resp.Data.Users, data.userName, data.avatar);
                if (string.IsNullOrWhiteSpace(guestName))
                {
                    LogManager.LogWarning($"[LeaderboardSceneManager] No exact user match found for '{data.userName}' in SearchCommunity.");
                    return;
                }

                manager.CacheResolvedGuestName(data.userName, data.avatar, guestName);
                data.guestName = guestName;
                OpenUserProfile(guestName);
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[LeaderboardSceneManager] ResolveAndOpenProfileAsync exception for '{data.userName}': {ex.Message}");
            }
            finally
            {
                if (version == _profileRequestVersion)
                    _inFlightProfileKey = null;
            }
        }

        private static bool HasInternetConnection()
            => !CheatManager.IsForceNoConnection()
               && Application.internetReachability != NetworkReachability.NotReachable;

        private static bool BlockedByNoConnection()
        {
            if (HasInternetConnection()) return false;
            PopupManager.Instance?.ShowNotification(NoConnectionTitleKey, NoConnectionMessageKey, "leaderboard_scene");
            return true;
        }

        private static void OpenUserProfile(string guestName)
        {
            if (GameNavigationService.Instance != null)
                GameNavigationService.Instance.GoToUserProfile(guestName);
            else
                LogManager.LogWarning("[LeaderboardSceneManager] OpenUserProfile – GameNavigationService.Instance is null.");
        }

        // ── Event handlers ──

        private void HandleLeagueChanged(League index)
        {
            UpdateLeagueDisplay();
        }
        
        private void HandleSeasonTimeLoaded(CurrentSeason season)
        {
            if (_countdownCo != null)
            {
                StopCoroutine(_countdownCo);
                _countdownCo = null;
            }

            if (season == null)
            {
                if (_seasonCountdownLocalized != null) _seasonCountdownLocalized.SetText("season_info_not_available");
                else seasonCountdownText.text = "Season info not available";
                return;
            }

            // Determine countdown target and label
            var label  = LocalizationService.Resolve(season.isStarted ? "season_end_in" : "season_start_in");
            var target = season.isStarted ? season.endDate : season.startDate;
            _countdownCo = StartCoroutine(CountdownCoroutine(label, target));
        }
        
        private void HandleSeasonDataRefreshed(RankingUserInfo myData, List<RankingListInfo> list)
        {
            // Season data has just arrived for the first time since the tab was opened while the
            // user's own league was still unknown (see SelectTab) — jump the browsed league to it
            // now instead of rendering the stale Bronze-default list below. UpdateCurrentLeague
            // synchronously re-fires this same event with the correct league's list, so bail out
            // of this (stale) invocation rather than rendering it.
            if (_pendingLeagueSync && myData != null)
            {
                _pendingLeagueSync = false;
                manager.SetCurrentLeague(myData.league);
                manager.UpdateCurrentLeague();
                return;
            }

            // My data row
            if (myData == null)
            {
                var myName = UserService.Instance?.GetUserName();
                seasonMyRankText.text = "-";
                seasonMyNameText.text = Helpers.TruncateName(myName);
                seasonMyStarCoreText.text = "0";
                // TEMP (animation): seasonMyStarCoreText.SetNumberInstant(0, NumberTextAnimator.FormatPlain);
                seasonMyLeagueIcon.sprite = manager.GetCrownIcon(League.Bronze);
            }
            else
            {
                seasonMyRankText.text = myData.rank <= 0 ? "-" : myData.rank.ToString();
                seasonMyNameText.text = Helpers.TruncateName(myData.userName);
                seasonMyStarCoreText.text = myData.starCore.ToString();
                // TEMP (animation): seasonMyStarCoreText.SetNumber(myData.starCore, NumberTextAnimator.FormatPlain);
                seasonMyLeagueIcon.sprite = manager.GetCrownIcon(myData.league);
            }
            
            SeasonList?.SetData(list, MaxDisplayItems);
        }
        
        private void HandleLifetimeDataRefreshed(RankingListInfo myData, List<RankingListInfo> list)
        {
            // My data row
            if (myData == null)
            {
                var myName = UserService.Instance?.GetUserName();
                lifetimeMyRankText.text = "-";
                lifetimeMyNameText.text = Helpers.TruncateName(myName);
                lifetimeMyStarCoreText.text = "0";
                // TEMP (animation): lifetimeMyStarCoreText.SetNumberInstant(0, NumberTextAnimator.FormatPlain);
            }
            else
            {
                lifetimeMyRankText.text = myData.rank <= 0 ? "-" : myData.rank.ToString();
                lifetimeMyNameText.text = Helpers.TruncateName(myData.userName);
                lifetimeMyStarCoreText.text = myData.starCore.ToString();
                // TEMP (animation): lifetimeMyStarCoreText.SetNumber(myData.starCore, NumberTextAnimator.FormatPlain);
            }

            LifetimeList?.SetData(list, MaxDisplayItems);
        }
        
        private void HandleError(string message)
        {
            // Not show notification error for this case, just try and after 10 retry show ui text error
            LogManager.LogWarning("Leaderboard error: " + message);
            //PopupManager.Instance?.ShowNotification("Leaderboard", message);
        }
        
        private IEnumerator CountdownCoroutine(string label, DateTime target)
        {
            while (true)
            {
                TimeSpan remaining = target - DateTime.UtcNow;
                if (remaining.TotalSeconds <= 0)
                {
                    if (_seasonCountdownLocalized != null) _seasonCountdownLocalized.SetText("season_ended");
                    else seasonCountdownText.text = "Season ended";
                    yield break;
                }

                var days    = (int)remaining.TotalDays;
                var hours   = remaining.Hours;
                var minutes = remaining.Minutes;

                if (_seasonCountdownLocalized != null) _seasonCountdownLocalized.SetText("countdown_dhm", label, days, hours, minutes);
                else seasonCountdownText.text = LocalizationService.Format("countdown_dhm", label, days, hours, minutes);

                yield return new WaitForSeconds(60f);  // update every minute
            }
        }

        // Lazily create each virtualized list from the already-wired ScrollRect + row prefab.
        private RecyclingRankingList SeasonList =>
            _seasonList ??= CreateRankingList(seasonScrollRect, seasonListItemPrefab);

        private RecyclingRankingList LifetimeList =>
            _lifetimeList ??= CreateRankingList(lifetimeScrollRect, lifetimeListItemPrefab);

        private RecyclingRankingList CreateRankingList(ScrollRect scrollRect, GameObject prefab)
        {
            if (scrollRect == null || scrollRect.content == null || prefab == null) return null;

            var itemPrefab = prefab.GetComponent<LeaderboardItem>();
            if (itemPrefab == null)
            {
                LogManager.LogWarning("Leaderboard: row prefab is missing a LeaderboardItem component.");
                return null;
            }

            return new RecyclingRankingList(scrollRect, itemPrefab, rowHeight, rowSpacing, rowBuffer, OnRowClicked);
        }

        private void OnDestroy()
        {
            if (seasonMyRowButton != null) seasonMyRowButton.onClick.RemoveListener(OnMyRowClicked);
            if (lifetimeMyRowButton != null) lifetimeMyRowButton.onClick.RemoveListener(OnMyRowClicked);
            _seasonList?.Dispose();
            _lifetimeList?.Dispose();
        }
    }
}

