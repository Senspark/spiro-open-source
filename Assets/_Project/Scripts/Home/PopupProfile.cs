using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using TMPro;
using Spiro.Shared;
using Spiro.Localization;
using Spiro.Shop;
using Spiro.Quest;
using UnityEngine.UI;
using Utilities;

namespace Spiro.Home
{
    /// <summary>
    /// ProfileScene controller. Two modes, chosen on every OnEnable from
    /// GameNavigationService.ProfileSceneTargetGuestName:
    ///   • own profile   (target == null) — reads the live singletons (AvatarManager, UserService,
    ///                    MeditationManager, AchievementManager) for avatar/name/stats/achievements,
    ///                    then fetches friend_profile with the own guest_name for follower/following.
    ///   • other user    (target != null) — shows a loading placeholder, fetches the profile via
    ///                    ServerApiCall.GetUserProfile, then renders purely from the response;
    ///                    never touches the current user's managers.
    /// Open via GameNavigationService.GoToOwnProfile() / GoToUserProfile(guestName).
    /// </summary>
    public class PopupProfile : MonoBehaviour
    {
        /// <summary>Shown in stat slots the friend_profile response doesn't provide yet.</summary>
        private const string MissingStatPlaceholder = "-";
        // TODO(profile-ui): placeholder while another user's profile is loading — swap for a
        // proper loading indicator / localized string later.
        private const string LoadingNamePlaceholder = "...";
        /// <summary>Follower-preview template for a single name: "{0} is following".</summary>
        private const string FollowerPreviewSingleKey = "names_is_following";
        /// <summary>Follower-preview template for more than one name: "{0} are following".</summary>
        private const string FollowerPreviewMultipleKey = "names_are_following";
        /// <summary>Follower-count title key ("Follower(s)") — the "(…)" marker is resolved per count by SetFollowerCount.</summary>
        private const string FollowerTitleKey = "follower";
        // nameOfFollowList sits this far right of the last visible follower avatar (anchoredPosition.x).
        private const float FollowNameOffsetX = 50f;
        // Offline notice shown when a follow-side action is tapped without a connection.
        private const string NoConnectionTitleKey   = "no_connection_title";
        private const string NoConnectionMessageKey = "no_connection_message";

        [SerializeField] private AvatarRenderer avatarRenderer;
        [SerializeField] private TMP_Text       nameText;
        [SerializeField] private TMP_Text       streakValueText;
        [SerializeField] private TMP_Text       zenValueText;
        [SerializeField] private TMP_Text       playtimeValueText;
        [SerializeField] private TMP_Text       starCoreValueText;

        [Header("Zen Level Progress Bar")]
        [SerializeField] private GameObject     zenLevelBarObject;
        [SerializeField] private Image          zenLevelFillImage;
        [SerializeField] private Slider         zenLevelSlider;
        [SerializeField] private TMP_Text       zenLevelProgressText;
        [SerializeField] private TMP_Text       zenLevelRequirementText;
        [SerializeField] private Button         zenLevelButton;

        [SerializeField] private AchievementItemCell[] rewardItems;
        [SerializeField] private AchievementConfig config;
        [SerializeField] private AchievementInfo info;

        [Header("Monthly Challenge")]
        [SerializeField] private MonthlyBadgeItemCell[] monthlyBadgeItems;
        [SerializeField] private MonthlyChallengeBadgeConfig monthlyBadgeConfig;

        [Header("Follow side")]
        [SerializeField] private Button btnAddFriend;
        [SerializeField] private Button btnFollow;
        [SerializeField] private Button btnUnFollow;
        [SerializeField] private Button btnFollowing;
        [SerializeField] private Button btnFollower;


        [Header("Follower preview")]
        [SerializeField] private GameObject followerObject;
        [SerializeField] private List<ItemFollowPreview> followerList;
        [SerializeField] private TMP_Text nameOfFollowList;
        
        [SerializeField] private TMP_Text followingCountText;
        [SerializeField] private TMP_Text followerCountText;
        [SerializeField] private TMP_Text followerTitle;
        
        [SerializeField] private GameObject achievementWrapperObject;
        [SerializeField] private GameObject vipObj;

        [Header("Own-profile only")]
        [SerializeField] private ButtonHandler  avatarEditButton;
        [SerializeField] private GameObject     editIcon;
        [SerializeField] private GameObject[] ownOnlyObjects;

        [Header("Loading")]
        [SerializeField] private GameObject loadingOverlay;

        [Header("Scroll")]
        [SerializeField] private ScrollRect scrollRect;

        [Header("Back button")]
        // Forced to NavigateBackInStack in ApplyBackButton on every Refresh, so the prefab value does
        // not matter: GameNavigationService's back stack knows where this profile was opened from
        // (a FindFriend list, a FollowScene, or Home when the stack is empty).
        [SerializeField] private ButtonHandler backButton;

        private LocalizedText _streakValueLocalized;
        private LocalizedText _playtimeValueLocalized;
        private LocalizedText _followerTitleLocalized;

        private string _viewedGuestName;
        private UserProfileResult _viewedProfile;
        private UserProfileResult _confirmedProfile;
		private UserProfileResult _ownProfile;

        private bool IsOwnProfile => string.IsNullOrEmpty(_viewedGuestName);

        private void Awake()
        {
            _streakValueLocalized = streakValueText != null ? streakValueText.GetComponent<LocalizedText>() : null;
            _playtimeValueLocalized = playtimeValueText != null ? playtimeValueText.GetComponent<LocalizedText>() : null;
            _followerTitleLocalized = followerTitle != null ? LocalizedText.GetOrAdd(followerTitle) : null;
            DisableFollowerPreviewAutoRefresh();

            EventManager.Instance.On(EventKey.RefreshAchievement, OnRefreshAchievementEvent);

            if (btnAddFriend != null) btnAddFriend.onClick.AddListener(OnAddFriendClicked);
            if (btnFollow    != null) btnFollow.onClick.AddListener(OnFollowClicked);
            if (btnUnFollow  != null) btnUnFollow.onClick.AddListener(OnUnfollowClicked);
            
            if (btnFollowing != null) btnFollowing.onClick.AddListener(() => OnFollowListClicked(FollowListTab.Following));
            if (btnFollower  != null) btnFollower.onClick.AddListener(() => OnFollowListClicked(FollowListTab.Follower));
            if (zenLevelButton == null && zenLevelBarObject != null) zenLevelButton = zenLevelBarObject.GetComponentInChildren<Button>(true);
            if (zenLevelButton != null) zenLevelButton.onClick.AddListener(OnZenLevelBarClicked);
        }

        private void OnDestroy()
        {
            EventManager.Instance.Off(EventKey.RefreshAchievement, OnRefreshAchievementEvent);

            if (btnAddFriend != null) btnAddFriend.onClick.RemoveAllListeners();
            if (btnFollow    != null) btnFollow.onClick.RemoveAllListeners();
            if (btnUnFollow  != null) btnUnFollow.onClick.RemoveAllListeners();
            
            if (btnFollowing != null) btnFollowing.onClick.RemoveAllListeners();
            if (btnFollower  != null) btnFollower.onClick.RemoveAllListeners();
            if (zenLevelButton != null) zenLevelButton.onClick.RemoveListener(OnZenLevelBarClicked);
        }

        private void OnEnable()
        {
            // Same funnel scene name for both modes for now — split into a separate name once
            // analytics_events.md defines one for viewing another user's profile.
            FunnelTrackingService.Instance.SetSceneName("profile_scene");
            info.gameObject.SetActive(false);

            _viewedGuestName = GameNavigationService.Instance?.ProfileSceneTargetGuestName;
            _viewedProfile   = null;
            _confirmedProfile = null;
            _ownProfile      = null;
            Refresh();

            if (SubscriptionService.Instance != null)
                SubscriptionService.Instance.OnSubscriptionChanged += OnSubscriptionChanged;

            if (SpiritLevelManager.Instance != null)
                SpiritLevelManager.Instance.OnSubLevelChanged += OnSubLevelChangedInProfile;

            LocalizationService.OnLanguageChanged += OnLanguageChangedInProfile;
        }

        private void OnDisable()
        {
            LocalizationService.OnLanguageChanged -= OnLanguageChangedInProfile;

            if (SpiritLevelManager.Instance != null)
                SpiritLevelManager.Instance.OnSubLevelChanged -= OnSubLevelChangedInProfile;

            if (SubscriptionService.Instance != null)
                SubscriptionService.Instance.OnSubscriptionChanged -= OnSubscriptionChanged;

            // A fetch still in flight drops its response once we're disabled, so it would never
            // hide the overlay / avatar spinner itself.
            SetLoadingOverlay(false);
            SetAvatarLoading(false);
        }

        /// <summary>
        /// Re-render the whole scene for the current target. Both modes fetch friend_profile from
        /// the server: the own profile renders local data first (avatar, name, stats, achievements)
        /// and then overlays the server-only fields (follower / following); another user's profile
        /// shows placeholders until the response arrives.
        /// </summary>
        public void Refresh()
        {
            // Own profile follows AvatarManager live (restore / reset); another user's avatar
            // comes from friend_profile and must never be overwritten by the player's own.
            if (avatarRenderer != null) avatarRenderer.AutoRefreshOnAvatarChanged = IsOwnProfile;
            SetEditProfileEnabled(IsOwnProfile);
            SetOwnOnlyObjectsVisible(IsOwnProfile);
            SetAchievementSectionVisible(IsOwnProfile);
            SetVipVisible(IsOwnProfile && SubscriptionService.HasBenefit());
            ApplyBackButton();
            HideFollowerPreview();
            ScrollToTop();

            if (IsOwnProfile) RefreshOwnProfile();
            else              ShowUserProfileLoading();

            _ = FetchAndShowUserProfileAsync(_viewedGuestName);
        }

        /// <summary>
        /// Reset the list to the top. Mirrors FindFriendSeeAll.ScrollToTop / FollowerScene.ScrollToTop —
        /// called on every (re)open (OnEnable → Refresh) so the previous visit's scroll offset never
        /// lingers. verticalNormalizedPosition = 1 is the top.
        /// </summary>
        private void ScrollToTop()
        {
            if (scrollRect == null) return;
            scrollRect.velocity = Vector2.zero;
            scrollRect.verticalNormalizedPosition = 1f;
        }

        // ── Own profile ─────────────────────────────────────────────────────────

        private void RefreshOwnProfile()
        {
            avatarRenderer.SetAvatarData(AvatarManager.Instance.GetData());
            nameText.text = Helpers.TruncateName(UserService.Instance.GetUserName());
            RefreshZenLevelBar();
            RefreshOwnStats();
            RefreshOwnAchievements();
            // Follower / following come from friend_profile (fetched right after this in Refresh);
            // keep "-" until the response lands.
            SetFollowCountsPlaceholder();
            SetFollowButtons(showAddFriend: true, showFollow: false, showUnfollow: false);
        }

        /// <summary>
        /// Overlay the server-only part of the own profile on top of the local render. Only the
        /// follow counts and session count are taken from the response — name/avatar/stats stay
        /// local, and the follow buttons are untouched (you can't follow yourself).
        /// </summary>
        private void RefreshOwnServerStats(UserProfileResult profile)
        {
            SetFollowCounts(profile.Following, profile.Follower, profile.Session);
        }

        private void RefreshOwnStats()
        {
            MeditationManager.Instance.SyncUserStats();
            var mgr = MeditationManager.Instance;
            zenValueText.text      = mgr.zenPoint.ToString();
            starCoreValueText.text = mgr.starCore.ToString();
            // TEMP (animation):
            // zenValueText.SetNumber(mgr.zenPoint, NumberTextAnimator.FormatPlain);
            // starCoreValueText.SetNumber(mgr.starCore, NumberTextAnimator.FormatPlain);
            SetStreakText(mgr.streak);
            SetPlaytimeText(Mathf.FloorToInt(mgr.totalPlaytime));
        }

        private void RefreshOwnAchievements()
        {
            // AchievementScene opened from here shows the live own data.
            GameNavigationService.Instance?.SetAchievementSceneViewed(null);
            if (AchievementManager.Instance == null) return;
            FillRewardCells(AchievementManager.Instance.GetRewardData(), isReadOnly: false);
            FillMonthlyBadgeCells(isReadOnly: false);
        }

        // ── Zen Level Bar ───────────────────────────────────────────────────────

        private void OnZenLevelBarClicked()
        {
            VibrationHelper.Vibrate();
            LogManager.Log("[PopupProfile] Zen Level progress bar tapped → GoToZenLevelScene");
            GameNavigationService.Instance?.GoToZenLevelScene();
        }

        public void RefreshZenLevelBar()
        {
            if (zenLevelBarObject != null)
                zenLevelBarObject.SetActive(true);

            if (zenLevelButton == null && zenLevelBarObject != null)
                zenLevelButton = zenLevelBarObject.GetComponentInChildren<Button>(true);

            if (zenLevelButton != null)
            {
                zenLevelButton.onClick.RemoveListener(OnZenLevelBarClicked);
                zenLevelButton.onClick.AddListener(OnZenLevelBarClicked);
            }

            var mgr = SpiritLevelManager.Instance;
            int subLevel = mgr != null ? mgr.SubLevel : 1;
            long cumulativeZP = mgr != null ? mgr.CumulativeZenPoint : 0;

            float progress = ZenLevelConfig.GetTierProgress(cumulativeZP, subLevel, out long currentInTier, out long tierTotal);
            float displayProgress = SliderHelper.GetDisplayProgress(progress);

            if (zenLevelSlider != null)
            {
                zenLevelSlider.minValue = 0f;
                zenLevelSlider.maxValue = tierTotal;
                zenLevelSlider.value = displayProgress * tierTotal;

                if (zenLevelSlider.fillRect != null)
                    zenLevelSlider.fillRect.gameObject.SetActive(currentInTier > 0);
            }

            if (zenLevelFillImage != null)
            {
                zenLevelFillImage.fillAmount = Mathf.Clamp01(displayProgress);
                zenLevelFillImage.gameObject.SetActive(currentInTier > 0);
            }

            if (zenLevelProgressText != null)
            {
                LocalizationService.ApplyFont(zenLevelProgressText);
                zenLevelProgressText.text = $"{currentInTier} / {tierTotal}";
            }

            if (zenLevelRequirementText != null)
            {
                LocalizationService.ApplyFont(zenLevelRequirementText);
                if (subLevel >= ZenLevelConfig.MaxSubLevel)
                {
                    zenLevelRequirementText.text = LocalizationService.Resolve("zen_level_max_level", TextCaseOption.UpperFirst) ?? "Maximum Zen Level";
                }
                else
                {
                    long remaining = Math.Max(0, tierTotal - currentInTier);
                    string template = LocalizationService.Resolve("zen_level_zp_to_next", TextCaseOption.UpperFirst) ?? "{0} ZP to <color=#5BEB7B>next level</color>";
                    zenLevelRequirementText.text = string.Format(template, remaining);
                }
            }
        }

        private void OnLanguageChangedInProfile()
        {
            if (IsOwnProfile)
            {
                RefreshZenLevelBar();
            }
        }

        private void OnSubLevelChangedInProfile(int subLevel, int mainLevel)
        {
            if (IsOwnProfile)
            {
                RefreshZenLevelBar();
            }
        }

        /// <summary>
        /// Pull the current user's friend count into the CommunityBuilder reward, then re-render the
        /// reward cells if it changed — but only while still on the own profile (the fetch may answer
        /// after the player has navigated away or opened someone else's profile).
        /// </summary>
        private async Task RefreshOwnCommunityBuilderAsync()
        {
            if (AchievementManager.Instance == null) return;
            bool changed = await AchievementManager.Instance.UpdateCommunityBuilderFromServerAsync();
            if (changed && isActiveAndEnabled && IsOwnProfile) RefreshOwnAchievements();
        }

        /// <summary>
        /// Pull the current user's like count into the OceanResonance reward, then re-render the
        /// reward cells if it changed — but only while still on the own profile (the fetch may answer
        /// after the player has navigated away or opened someone else's profile).
        /// </summary>
        private async Task RefreshOwnOceanResonanceAsync()
        {
            if (AchievementManager.Instance == null) return;
            bool changed = await AchievementManager.Instance.UpdateOceanResonanceFromServerAsync();
            if (changed && isActiveAndEnabled && IsOwnProfile) RefreshOwnAchievements();
        }

        /// <summary>
        /// Fill the fixed reward cells in order; types missing from the config are skipped and the
        /// surplus cells hidden. Read-only cells show no "new" badge and open the info popup without
        /// its claim button (see OpenRewardInfo).
        /// </summary>
        private void FillRewardCells(IReadOnlyList<RewardData> rewards, bool isReadOnly)
        {
            if (config == null || rewardItems == null) return;

            int next = 0;
            foreach (var cell in rewardItems)
            {
                if (cell == null) continue;

                RewardDataEntry dataEntry = null;
                RewardData      data      = null;
                while (dataEntry == null && next < rewards.Count)
                {
                    data      = rewards[next++];
                    dataEntry = config.GetReward(data.type)?.dataEntry;
                }

                cell.gameObject.SetActive(dataEntry != null);
                if (dataEntry != null) cell.SetData(data, dataEntry, OpenRewardInfo, isReadOnly);
            }
        }

        // ── Other user's profile ────────────────────────────────────────────────

        /// <summary>
        /// Blank every slot before the fetch so the previous profile (own or someone else's) is
        /// never visible while another user's data is loading.
        /// </summary>
        private void ShowUserProfileLoading()
        {
            if (zenLevelBarObject != null) zenLevelBarObject.SetActive(false);
            nameText.text = LoadingNamePlaceholder;
            avatarRenderer.SetAvatarData(UserAvatarData.Default());
            zenValueText.text      = MissingStatPlaceholder;
            starCoreValueText.text = MissingStatPlaceholder;
            streakValueText.text   = MissingStatPlaceholder;
            playtimeValueText.text = MissingStatPlaceholder;
            SetFollowCountsPlaceholder();
            SetFollowButtons(showAddFriend: false, showFollow: false, showUnfollow: false);
            HideAllRewardItems();
        }

        /// <summary>
        /// Fetch the friend_profile for the current target and render it. <paramref name="viewedGuestName"/>
        /// is null for the own profile, in which case the current user's own guest_name is sent.
        /// Fetched on every OnEnable (not passed in from the tap site) so follow counts are fresh
        /// after NavigateBack and so every entry point stays a one-liner.
        /// </summary>
        private async Task FetchAndShowUserProfileAsync(string viewedGuestName)
        {
            if (ServerApiCall.Instance == null)
            {
                LogManager.LogWarning("[PopupProfile] ServerApiCall.Instance is null – cannot fetch profile.");
                return;
            }

            var isOwn           = string.IsNullOrEmpty(viewedGuestName);
            var targetGuestName = isOwn ? UserService.Instance?.GetGuestName() : viewedGuestName;
            if (string.IsNullOrEmpty(targetGuestName))
            {
                LogManager.LogWarning("[PopupProfile] No guest_name available – cannot fetch own profile.");
                return;
            }

            SetLoadingOverlay(true);
            SetAvatarLoading(true);
            var resp = await ServerApiCall.Instance.GetUserProfile(targetGuestName);

            // The user may have navigated away (or to a different profile) while awaiting. The
            // overlay is left alone then: OnDisable already hid it, or a newer fetch owns it.
            if (!isActiveAndEnabled || _viewedGuestName != viewedGuestName) return;

            // Server answered — hide the overlay (and avatar spinner) whether the call
            // succeeded or failed.
            SetLoadingOverlay(false);
            SetAvatarLoading(false);

            if (!resp.Success || resp.Data == null)
            {
                // TODO(profile-error): error handling is pending a decision with the team. Options:
                //   • show an inline error state on the scene (needs a prefab element), or
                //   • toast resp.Error?.Message and ScenePrefabNavigator.NavigateBack().
                // Until then the placeholders stay on screen and the error is only logged.
                LogManager.LogWarning($"[PopupProfile] GetUserProfile({targetGuestName}) failed: " +
                                      $"{resp.Error?.Code} – {resp.Error?.Message}");
                return;
            }

            if (isOwn)
            {
                _ownProfile = resp.Data;
                RefreshOwnServerStats(resp.Data);
                // Refresh the friend-count-driven CommunityBuilder reward from the server, then
                // re-render the reward cells if it changed (same logic the achievement pull runs).
                _ = RefreshOwnCommunityBuilderAsync();
                // Likewise refresh the like-count-driven OceanResonance reward.
                _ = RefreshOwnOceanResonanceAsync();
            }
            else
            {
                _viewedProfile    = resp.Data;
                _confirmedProfile = resp.Data;
                RefreshUserProfile(_viewedProfile);
            }

            _ = FetchAndShowFollowerPreviewAsync(viewedGuestName, targetGuestName);
        }

        private void SetLoadingOverlay(bool isActive)
        {
            if (loadingOverlay != null) loadingOverlay.SetActive(isActive);
            // Hide the avatar edit button while the overlay is up, show it again once loading is done.
            if (avatarEditButton != null) avatarEditButton.gameObject.SetActive(!isActive);
        }

        /// <summary>
        /// Hide the edit affordance while the profile is loading and restore it once it lands —
        /// but only on the own profile, since another user's avatar is never editable.
        /// </summary>
        private void SetAvatarLoading(bool isLoading)
        {
            SetEditProfileEnabled(!isLoading && IsOwnProfile);
        }

        // ── Follower preview ────────────────────────────────────────────────────

        /// <summary>
        /// Second request of every profile open: the first follow_data page, of which only the
        /// first followerList.Count followers are shown. Fetched fresh each time (no cache — see
        /// FollowDataLoader); a late response for a profile the player already left is dropped.
        /// </summary>
        private async Task FetchAndShowFollowerPreviewAsync(string viewedGuestName, string targetGuestName)
        {
            var resp = await FollowDataLoader.LoadAsync(targetGuestName);

            if (!isActiveAndEnabled || _viewedGuestName != viewedGuestName) return;

            if (!resp.Success || resp.Data == null)
            {
                // TODO(follow-error): same pending decision as TODO(profile-error); preview just stays hidden.
                LogManager.LogWarning($"[PopupProfile] follow_data({targetGuestName}) failed: {resp.Error?.Code} – {resp.Error?.Message}");
                return;
            }

            ShowFollowerPreview(resp.Data.Follower);
        }

        /// <summary>Fill the avatar slots + name text from the first followers; hide the whole block when there are none.</summary>
        private void ShowFollowerPreview(IReadOnlyList<UserProfileResult> followers)
        {
            if (followerList == null || followers == null || followers.Count == 0 || followerList.Count == 0)
            {
                HideFollowerPreview();
                return;
            }

            if (followerObject != null) followerObject.SetActive(true);

            var slotCount = followerList.Count;
            var shown = Mathf.Min(slotCount, followers.Count);

            var names = new List<string>(shown);
            RectTransform lastShownSlot = null;
            for (var i = 0; i < slotCount; i++)
            {
                var slot = followerList[i];
                if (slot == null) continue;

                var isFilled = i < shown;
                SetSlotVisible(slot, isFilled);
                if (!isFilled) continue;

                var follower = followers[i];
                slot.AvatarRenderer.SetAvatarData(string.IsNullOrEmpty(follower.Avatar)
                    ? UserAvatarData.Default()
                    : UserAvatarData.ParseFromServer(follower.Avatar));
                names.Add(Helpers.TruncateName(follower.UserName ?? follower.GuestName ?? ""));
                lastShownSlot = slot.transform as RectTransform;
            }

            if (nameOfFollowList == null) return;
            // "A is following" / "A, B, C are following" — the names are data, the tail is copy, so it
            // goes through a template key, picking the singular/plural verb form by how many names show.
            // Through LocalizedText (not .text) so the label gets the active language's font.
            var previewKey = names.Count > 1 ? FollowerPreviewMultipleKey : FollowerPreviewSingleKey;
            var followListLocalized = LocalizedText.GetOrAdd(nameOfFollowList);
            if (followListLocalized != null) followListLocalized.SetText(previewKey, string.Join(", ", names));
            nameOfFollowList.gameObject.SetActive(true);
            AlignFollowNameToSlot(lastShownSlot);
        }

        /// <summary>
        /// Place nameOfFollowList just right of the last visible avatar: its x = slot wrapper x +
        /// FollowNameOffsetX. Both are siblings under the same parent, so anchoredPosition.x compares directly.
        /// </summary>
        private void AlignFollowNameToSlot(RectTransform lastShownSlot)
        {
            if (lastShownSlot == null) return;
            var nameRect = nameOfFollowList.rectTransform;
            nameRect.anchoredPosition = new Vector2(lastShownSlot.anchoredPosition.x + FollowNameOffsetX, nameRect.anchoredPosition.y);
        }

        /// <summary>Hide the wrapper (and, for prefabs without one, its parts) — used while loading and when there are no followers.</summary>
        private void HideFollowerPreview()
        {
            if (followerObject != null) followerObject.SetActive(false);

            if (followerList != null)
                foreach (var slot in followerList)
                    SetSlotVisible(slot, false);

            if (nameOfFollowList != null) nameOfFollowList.gameObject.SetActive(false);
        }

        /// <summary>
        /// Each AvatarRenderer in followerList sits inside a wrapper (frame / mask) object, so the
        /// wrapper is what gets toggled — hiding only the renderer would leave an empty frame.
        /// </summary>
        /// <summary>Follower preview slots always show other users (from follow_data), never the player.</summary>
        private void DisableFollowerPreviewAutoRefresh()
        {
            if (followerList == null) return;
            foreach (var slot in followerList)
                if (slot != null) slot.AvatarRenderer.AutoRefreshOnAvatarChanged = false;
        }

        private static void SetSlotVisible(ItemFollowPreview slot, bool isVisible)
        {
            if (slot == null) return;
            slot.gameObject.SetActive(isVisible);
        }



        /// <summary>
        /// Render another user's profile from a friend_profile response. Only the fields the
        /// response carries are shown; everything else is blanked and marked TODO below so the
        /// current user's own data never leaks into someone else's profile.
        /// </summary>
        private void RefreshUserProfile(UserProfileResult profile)
        {
            if (zenLevelBarObject != null) zenLevelBarObject.SetActive(false);
            nameText.text = Helpers.TruncateName(profile.UserName ?? "");
            SetAvatarFromServer(profile.Avatar);
            SetVipVisible(profile.HaveBenefit);

            RefreshUserStats(profile.Overview);

            RefreshUserAchievements(profile.Achievement);

            RefreshFollowInfo(profile);
        }

        /// <summary>
        /// Read-only achievements from friend_profile — never AchievementManager, so the current user's
        /// rewards (and the claim flow) can't show up here. Also hands them to AchievementScene for the
        /// achievements button. An empty / missing block renders as a fresh account (all locked).
        /// </summary>
        private void RefreshUserAchievements(ServerAchievementData achievement)
        {
            var viewed = ViewedAchievements.FromServer(achievement, config);
            GameNavigationService.Instance?.SetAchievementSceneViewed(viewed);

            var ordered = ViewedAchievements.OrderRewardsForDisplay(
                viewed.Rewards, r => ViewedAchievements.IsRewardUnlocked(r, config));
            FillRewardCells(ordered, isReadOnly: true);
            FillMonthlyBadgeCells(isReadOnly: true);
            SetAchievementSectionVisible(true);
        }

        /// <summary>
        /// Stat slots from friend_profile's "overview" block. When the server omits it, the "-"
        /// placeholders from ShowUserProfileLoading stay. total_playtime is in minutes, same unit
        /// as MeditationManager.totalPlaytime on the own profile.
        /// </summary>
        private void RefreshUserStats(UserProfileOverview overview)
        {
            if (overview == null) return;

            zenValueText.text      = overview.ZenPoint.ToString();
            starCoreValueText.text = overview.StarCore.ToString();
            SetStreakText(overview.Streak);
            SetPlaytimeText(overview.TotalPlaytime);
        }

        /// <summary>
        /// Follow relationship section. The response already carries everything needed; the
        /// prefab just doesn't have dedicated UI for most of it yet.
        /// </summary>
        private void RefreshFollowInfo(UserProfileResult profile)
        {
            SetFollowCounts(profile.Following, profile.Follower, profile.Session);
            SetFollowButtons(showAddFriend: false, showFollow: !profile.IsFollowing, showUnfollow: profile.IsFollowing);
            // TODO(profile-ui): profile.MutualFriends — no text slot in the prefab yet.
            // TODO(profile-ui): profile.IsFollowMe — show a "follows you" badge.
            // followerList / nameOfFollowList are filled by FetchAndShowFollowerPreviewAsync.
            LogManager.Log($"[PopupProfile] Viewing {profile.GuestName}: following={profile.Following} " +
                           $"follower={profile.Follower} mutual={profile.MutualFriends} " +
                           $"isFollowing={profile.IsFollowing} isFollowMe={profile.IsFollowMe}");
        }

        // ── Shared helpers ──────────────────────────────────────────────────────

        private void SetStreakText(int streak)
        {
            if (_streakValueLocalized != null) _streakValueLocalized.SetTextPlural("streak_overview", streak);
            else streakValueText.text = LocalizationService.FormatPlural("streak_overview", streak);
        }

        private void SetPlaytimeText(int playtimeMinutes)
        {
            if (_playtimeValueLocalized != null) _playtimeValueLocalized.SetTextPlural("playtime_overview", playtimeMinutes);
            else playtimeValueText.text = LocalizationService.FormatPlural("playtime_overview", playtimeMinutes);
        }

        /// <summary>
        /// Exactly one of the three follow-side buttons is visible at a time: Add Friend on the
        /// own profile, Follow/Unfollow on someone else's depending on IsFollowing, none while loading.
        /// </summary>
        private void SetFollowButtons(bool showAddFriend, bool showFollow, bool showUnfollow)
        {
            if (btnAddFriend != null) btnAddFriend.gameObject.SetActive(showAddFriend);
            if (btnFollow    != null) btnFollow.gameObject.SetActive(showFollow);
            if (btnUnFollow  != null) btnUnFollow.gameObject.SetActive(showUnfollow);
        }

        private void SetFollowCounts(int following, int follower, int session)
        {
            SetFollowingCount(following);
            SetFollowerCount(follower);
        }

        /// <summary>Set the following count, shortened to the compact "K"/"M"/"B" form (see Helpers.ShortenCount).</summary>
        public void SetFollowingCount(int followingCount)
        {
            if (followingCountText != null) followingCountText.text = Helpers.ShortenCount(followingCount);
        }

        /// <summary>
        /// Set the follower count value and its title together, keeping the title's singular/plural
        /// form in sync with the count: singular when <paramref name="followerCount"/> &lt;= 1,
        /// plural when &gt; 1. The title key ("follower" = "Follower(s)") carries a parenthesized
        /// plural marker, so the plural suffix is whatever the active language's JSON spells inside
        /// the "(…)" — en "(s)", de "(e)", etc. — never a hardcoded "s". Any language without a
        /// marker (zh/ja/ko/vi/…) just passes through unchanged. See Helpers.Pluralize.
        /// </summary>
        public void SetFollowerCount(int followerCount)
        {
            if (followerCountText != null) followerCountText.text = Helpers.ShortenCount(followerCount);
            if (_followerTitleLocalized != null) _followerTitleLocalized.SetTextPlural(FollowerTitleKey, followerCount);
        }

        /// <summary>
        /// Render the avatar from the friend_profile "avatar" string (same format as leaderboard /
        /// backup / PullAvatar). The server returns null for users who never set an avatar —
        /// ParseFromServer maps that to the default avatar.
        /// </summary>
        private void SetAvatarFromServer(string serverAvatar)
        {
            if (avatarRenderer == null) return;
            avatarRenderer.SetAvatarData(UserAvatarData.ParseFromServer(serverAvatar));
        }

        private void SetFollowCountsPlaceholder()
        {
            if (followingCountText != null) followingCountText.text = MissingStatPlaceholder;
            if (followerCountText  != null) followerCountText.text  = MissingStatPlaceholder;
        }

        private void HideAllRewardItems()
        {
            if (rewardItems != null)
            {
                foreach (var cell in rewardItems)
                    if (cell != null) cell.gameObject.SetActive(false);
            }
            if (monthlyBadgeItems != null)
            {
                foreach (var cell in monthlyBadgeItems)
                    if (cell != null) cell.gameObject.SetActive(false);
            }
        }

        private void FillMonthlyBadgeCells(bool isReadOnly)
        {
            if (monthlyBadgeItems == null || monthlyBadgeItems.Length == 0)
                monthlyBadgeItems = GetComponentsInChildren<MonthlyBadgeItemCell>(true);

            if (monthlyBadgeItems == null || monthlyBadgeItems.Length == 0) return;

            if (monthlyBadgeConfig == null)
                monthlyBadgeConfig = Resources.Load<MonthlyChallengeBadgeConfig>("MonthlyChallengeBadgeConfig");

            var qm = QuestManager.Instance;
            DateTime now = qm != null ? qm.EffectiveUtcNow : DateTime.UtcNow;
            int curYear = now.Year;
            int curMonth = now.Month;

            var unlockedBadges = (!isReadOnly && qm != null)
                ? qm.GetUnlockedMonthBadges()
                : new List<MonthBadgePeriod>();

            // 1. Tháng tiếp theo (bắt buộc)
            int nextM = curMonth < 12 ? curMonth + 1 : 1;
            int nextY = curMonth < 12 ? curYear : curYear + 1;
            var nextBadge = new MonthBadgePeriod(nextM, nextY);

            // 2. Tháng hiện tại (bắt buộc)
            var currentBadge = new MonthBadgePeriod(curMonth, curYear);

            // 3. Hai tháng trước đó (ưu tiên 2 tháng active mới nhất, nếu không đủ thì lấy 2 tháng gần đó nhất)
            var pastBadges = new List<MonthBadgePeriod>();

            // 3a. Ưu tiên các tháng active trước tháng hiện tại (GetUnlockedMonthBadges đã sort descending)
            if (unlockedBadges != null)
            {
                foreach (var b in unlockedBadges)
                {
                    if (pastBadges.Count >= 2) break;
                    if (b.year < curYear || (b.year == curYear && b.month < curMonth))
                    {
                        pastBadges.Add(b);
                    }
                }
            }

            // 3b. Nếu không đủ 2 tháng active, lấy 2 tháng gần đó nhất tính lùi từ curMonth - 1
            int candM = curMonth - 1;
            int candY = curYear;
            while (pastBadges.Count < 2)
            {
                if (candM < 1)
                {
                    candM = 12;
                    candY--;
                }

                int m = candM;
                int y = candY;
                if (!pastBadges.Any(b => b.year == y && b.month == m))
                {
                    pastBadges.Add(new MonthBadgePeriod(m, y));
                }
                candM--;
            }

            // Gom 4 tháng lại: 2 tháng trước + 1 tháng hiện tại + 1 tháng tiếp theo
            var displayBadges = new List<MonthBadgePeriod>(pastBadges);
            displayBadges.Add(currentBadge);
            displayBadges.Add(nextBadge);

            // Sắp xếp theo thứ tự thời gian tăng dần (cũ -> mới) từ trái qua phải
            displayBadges.Sort((a, b) => a.year != b.year ? a.year.CompareTo(b.year) : a.month.CompareTo(b.month));

            int count = monthlyBadgeItems.Length;
            for (int i = 0; i < count; i++)
            {
                var cell = monthlyBadgeItems[i];
                if (cell == null) continue;

                if (monthlyBadgeConfig != null)
                    cell.Config = monthlyBadgeConfig;

                cell.gameObject.SetActive(true);
                cell.ShowTitle = false;

                if (i < displayBadges.Count)
                {
                    var badge = displayBadges[i];
                    bool isUnlocked = !isReadOnly && qm != null && qm.IsMonthBadgeUnlocked(badge.month, badge.year);
                    MonthlyBadgeVisualState state;

                    if (isUnlocked)
                    {
                        state = MonthlyBadgeVisualState.Unlocked;
                    }
                    else if (badge.year > curYear || (badge.year == curYear && badge.month > curMonth))
                    {
                        state = MonthlyBadgeVisualState.Locked;
                    }
                    else
                    {
                        state = MonthlyBadgeVisualState.Inactive;
                    }

                    cell.SetData(badge.month, state);
                }
            }
        }

        /// <summary>
        /// Enable/disable the edit-profile entry point. A disabled ButtonHandler no longer receives
        /// OnPointerClick, so tapping the avatar does nothing on someone else's profile.
        /// </summary>
        private void SetEditProfileEnabled(bool isEnabled)
        {
            if (avatarEditButton != null) avatarEditButton.enabled = isEnabled;
            if (editIcon != null)         editIcon.SetActive(isEnabled);
        }

        private void SetAchievementSectionVisible(bool visible)
        {
            if (achievementWrapperObject != null) achievementWrapperObject.SetActive(visible);
        }

        private void SetVipVisible(bool visible)
        {
            if (vipObj != null) vipObj.SetActive(visible);
        }

        // Own subscription changed while the scene is open (purchase / expiry / reconciliation).
        // Another user's badge comes from friend_profile only, so it is left alone.
        private void OnSubscriptionChanged(bool hasBenefit)
        {
            if (IsOwnProfile) SetVipVisible(hasBenefit);
        }

        private void SetOwnOnlyObjectsVisible(bool visible)
        {
            if (ownOnlyObjects == null) return;
            foreach (var go in ownOnlyObjects)
                if (go != null) go.SetActive(visible);
        }

        /// <summary>Route the back button through the community back stack (see the field comment).</summary>
        private void ApplyBackButton()
        {
            if (backButton == null) return;
            backButton.SetActionId(ButtonActionId.NavigateBackInStack);
        }

        // ── Events / buttons ────────────────────────────────────────────────────

        /// <summary>Only the current user's achievements can change while this scene is open.</summary>
        private void OnRefreshAchievementEvent()
        {
            if (IsOwnProfile) RefreshOwnAchievements();
        }

        /// <summary>
        /// Following / follower count tapped: open FollowScene on the profile being shown, on that
        /// tab. Always opens — FollowScene itself decides whether to load the lists or show its
        /// offline notice based on the connection. We pass the loaded friend_profile when we have it
        /// (correct name / counts); if it hasn't landed yet (still loading, or offline so it never
        /// will) we pass a minimal profile carrying just the guest_name FollowScene needs to fetch.
        /// </summary>
        private void OnFollowListClicked(FollowListTab tab)
        {
            var profile = ResolveFollowListProfile();
            if (profile == null)
            {
                LogManager.LogWarning($"[PopupProfile] {tab} tapped but no guest_name is known – ignoring.");
                return;
            }
            VibrationHelper.Vibrate();
            GameNavigationService.Instance?.GoToFollowList(profile, tab);
        }

        /// <summary>
        /// The best profile we can hand FollowScene: the loaded friend_profile when present,
        /// otherwise a minimal stand-in built from the guest_name (and, for the own profile, the
        /// local user_name) we already know — enough for FollowScene to fetch and title the lists.
        /// Null only when even the guest_name is unknown.
        /// </summary>
        private UserProfileResult ResolveFollowListProfile()
        {
            if (IsOwnProfile)
                return _ownProfile ?? BuildMinimalProfile(UserService.Instance?.GetGuestName(), UserService.Instance?.GetUserName());
            return _viewedProfile ?? BuildMinimalProfile(_viewedGuestName, null);
        }

        private static UserProfileResult BuildMinimalProfile(string guestName, string userName)
        {
            if (string.IsNullOrEmpty(guestName)) return null;
            return new UserProfileResult { GuestName = guestName, UserName = userName };
        }

        private void OnAddFriendClicked()
        {
            if (BlockedByNoConnection()) return;
            VibrationHelper.Vibrate();
            GameNavigationService.Instance?.GoToFindFriend();
        }

        private void OnFollowClicked()
        {
            VibrationHelper.Vibrate();
            _ = ToggleFollowAsync(FollowAction.Follow);
        }

        private void OnUnfollowClicked()
        {
            if (BlockedByNoConnection()) return;
            VibrationHelper.Vibrate();
            _ = ToggleFollowAsync(FollowAction.Unfollow);
        }

        private static bool HasInternetConnection()
            => !CheatManager.IsForceNoConnection()
               && Application.internetReachability != NetworkReachability.NotReachable;

        /// <summary>
        /// When offline, show the no-connection notice and report that the action is blocked, so a
        /// follow-side tap doesn't fire a doomed server call or navigate to a screen that can't load.
        /// </summary>
        private static bool BlockedByNoConnection()
        {
            if (HasInternetConnection()) return false;
            PopupManager.Instance?.ShowNotification(NoConnectionTitleKey, NoConnectionMessageKey, "profile_scene");
            return true;
        }

        /// <summary>
        /// Optimistic follow/unfollow: flip the button (and follower count) immediately, then let
        /// ServerApiCall.FollowUser settle it. Rapid taps are collapsed per target by
        /// FollowRequestCoordinator, so every in-flight call here resolves with the same final
        /// result — on failure all of them roll back to _confirmedProfile, on success they confirm
        /// whatever the UI currently shows (which is the last desired state).
        /// </summary>
        private async Task ToggleFollowAsync(FollowAction action)
        {
            if (_viewedProfile == null || ServerApiCall.Instance == null) return;

            var guestName = _viewedGuestName;
            // Taken before the await: _confirmedProfile may belong to another profile by then.
            var confirmedIsFollowing = _confirmedProfile?.IsFollowing;
            var optimistic = CloneWithFollowing(_viewedProfile, action == FollowAction.Follow);
            _viewedProfile = optimistic;
            RefreshFollowInfo(optimistic);

            // Mirror into the find_friend suggestions right away, so going back before the server
            // answers already drops (or restores) this user there. No-op when not cached.
            FindFriendCache.SetFollowing(guestName, optimistic.IsFollowing);

            var resp = await ServerApiCall.Instance.FollowUser(guestName, action);

            // Roll the suggestions back even if the player already left this profile.
            if (!resp.Success && confirmedIsFollowing.HasValue)
                FindFriendCache.SetFollowing(guestName, confirmedIsFollowing.Value);

            // The player may have left this profile while awaiting — nothing to update then.
            if (!isActiveAndEnabled || _viewedGuestName != guestName || _viewedProfile == null) return;

            if (resp.Success)
            {
                _confirmedProfile = _viewedProfile;
                return;
            }

            if (resp.Error?.Code == ErrorCodes.InvalidRequestData)
            {
                // Target doesn't exist / is ourselves — not a transient error, don't treat it like
                // a network failure. TODO(profile-ui): surface to the user once the error style for
                // this screen is decided (see TODO(profile-error) in FetchAndShowUserProfileAsync).
                LogManager.LogWarning($"[PopupProfile] {action} {guestName} rejected: {resp.Error.Message}");
            }
            else
            {
                LogManager.LogWarning($"[PopupProfile] {action} {guestName} failed: {resp.Error?.Code} – {resp.Error?.Message}");
            }

            // Roll back to the last server-confirmed state.
            _viewedProfile = _confirmedProfile;
            if (_viewedProfile != null) RefreshFollowInfo(_viewedProfile);
        }

        /// <summary>New profile object with the follow relationship flipped; the source is left untouched.</summary>
        private static UserProfileResult CloneWithFollowing(UserProfileResult src, bool isFollowing)
        {
            var delta = isFollowing == src.IsFollowing ? 0 : (isFollowing ? 1 : -1);
            return new UserProfileResult
            {
                UserName      = src.UserName,
                GuestName     = src.GuestName,
                Avatar        = src.Avatar,
                Following     = src.Following,
                Follower      = Mathf.Max(0, src.Follower + delta),
                Session       = src.Session,
                MutualFriends = src.MutualFriends,
                IsFollowing   = isFollowing,
                IsFollowMe    = src.IsFollowMe,
                HaveBenefit   = src.HaveBenefit,
                Overview      = src.Overview,
                Achievement   = src.Achievement,
            };
        }

        /// <summary>Someone else's reward opens read-only: no claim button, no cheat panel.</summary>
        private void OpenRewardInfo(RewardData data, RewardDataEntry dataEntry)
        {
            info.SetData(data, dataEntry, isReadOnly: !IsOwnProfile);
            info.gameObject.SetActive(true);
        }
    }
}
