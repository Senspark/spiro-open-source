using System;
using Cysharp.Threading.Tasks;
using Spiro.Inventory;

namespace Spiro.Shared
{
    // ── Decoration params (mirrors showMeditationScreen({ isDecorLandscape, decorLandscapeId, decorFishTankId })) ──
    public struct MeditationParams
    {
        public bool isDecorLandscape;
        public int  decorLandscapeId;  // -1 = none
        public int  decorFishTankId;   // -1 = none
    }

    /// <summary>
    /// Central navigation service for launching game screens and switching scenes.
    /// </summary>
    public class GameNavigationService
    {
        public static GameNavigationService Instance { get; private set; }

        public GameNavigationService()
        {
            Instance = this;
        }

        public async UniTask InitAsync()
        {
            EventManager.Instance.On(EventKey.ExitGame, HandleExitGame);
            ScenePrefabNavigator.OnSceneChanged += HandleSceneChangedForBackStack;
            
            GamePlayIsTutorialV2 = NewTutorialManager.ShouldRunModuleBCD();
            if (GamePlayIsTutorialV2)
            {
                var config = UnityEngine.Resources.Load<Spiro.Config.TutorialV2Config>("TutorialV2Config");
                if (config != null && config.options != null && config.options.Count > 0)
                {
                    int tankIndex = NewTutorialManager.PremiumTankIndex;
                    if (tankIndex < 0 || tankIndex >= config.options.Count) tankIndex = 0;
                    TutorialV2Setup = config.options[tankIndex];
                }
            }
        }

        // Handles the ExitGame event emitted by every gameplay-mode "back/home" button
        // (MeditateController.BackToMenu, Decor.BackToAquarium, RandomFishTank.OnBackButton,
        // PopupChooseMode.OnHomeButtonClicked). Previously handled by SceneController.ExitGame.
        private void HandleExitGame()
        {
            GoBack();
        }

        // ── GamePlay params — read by Decor/PedestalController/FishBoidManager on activate ────────

        /// <summary>Whether the current game launch is a decor session (isDecorLandscape).</summary>
        public bool GamePlayIsDecor        { get; private set; } = false;
        /// <summary>Whether the current game launch should pick a random fish tank.</summary>
        public bool GamePlayIsRandom       { get; private set; } = false;
        /// <summary>Whether the current game launch is a meditation session.</summary>
        public bool GamePlayIsMeditate     { get; private set; } = false;
        /// <summary>Whether the current game launch is for the new V2 tutorial flow.</summary>
        public bool GamePlayIsTutorialV2   { get; set; } = false;
        public Spiro.Config.TutorialV2PremiumSetup? TutorialV2Setup { get; set; } = null;
        /// <summary>
        /// Physical pedestal slot index chosen for each <see cref="TutorialV2Setup"/> landscape when
        /// the tutorial preview spawned them (MeditateController.SpawnLandscape reading-order sort).
        /// Index i corresponds to TutorialV2Setup.landscapes[i]. Captured during the preview so the
        /// premium tank granted by OfferPremiumPopup lands each landscape on the exact same pedestal
        /// the user saw — the live pedestal group is already cleared by the time the offer is bought.
        /// </summary>
        public System.Collections.Generic.List<int> TutorialV2LandscapeSlots { get; set; } = null;
        /// <summary>Landscape id for the decor session (-1 = none).</summary>
        public int  GamePlayDecorLandscapeId { get; private set; } = -1;
        /// <summary>Fish tank id for the decor session (-1 = none).</summary>
        public int  GamePlayDecorFishTankId  { get; private set; } = -1;

        // ── Meditation ─────────────────────────────────────────────────────────

        /// <summary>
        /// Show the meditation game screen (no decoration override).
        /// Mirrors: services.gameNavigationService.showMeditationScreen() (no args).
        /// </summary>
        public void ShowMeditationScreen()
        {
            LogManager.Log("[GameNavigationService] ShowMeditationScreen");
            
            FishTankManager.Instance?.CheckCooldown();
            GamePlayIsDecor          = false;
            GamePlayIsRandom         = false;
            GamePlayIsMeditate       = true;
            GamePlayIsTutorialV2     = NewTutorialManager.ShouldRunModuleBCD();
            
            TutorialV2Setup          = null;
            if (GamePlayIsTutorialV2)
            {
                MeditationManager.Instance.meditateTime = 1.0f;
                // Load premium tank config for Module BCD
                var config = UnityEngine.Resources.Load<Spiro.Config.TutorialV2Config>("TutorialV2Config");
                if (config != null && config.options != null && config.options.Count > 0)
                {
                    int tankIndex = NewTutorialManager.PremiumTankIndex;
                    if (tankIndex < 0 || tankIndex >= config.options.Count) tankIndex = 0;
                    TutorialV2Setup = config.options[tankIndex];
                }
            }
            
            GamePlayDecorLandscapeId = -1;
            GamePlayDecorFishTankId  = -1;
            if (ScenePrefabNavigator.Instance != null)
                ScenePrefabNavigator.Instance.NavigateTo("MeditateScene");
        }

        public void ShowMeditationScreenForTutorialV2(float overrideTime = -1f)
        {
            LogManager.Log("[GameNavigationService] ShowMeditationScreenForTutorialV2");
            FishTankManager.Instance?.CheckCooldown();
            
            // Set tutorial meditate time based on flow stage (Module A = 30s, Module BCD = 1m)
            if (overrideTime > 0)
            {
                MeditationManager.Instance.meditateTime = overrideTime;
            }
            else if (NewTutorialManager.ShouldRunModuleA())
            {
                MeditationManager.Instance.meditateTime = 0.5f;
                // // MeditationManager.Instance.meditateTime = Spiro.Shared.RemoteConfigService.Instance.GetTutoV2Time();
            }
            else
            {
                MeditationManager.Instance.meditateTime = 1.0f;
            }
            
            GamePlayIsDecor          = false;
            GamePlayIsRandom         = false;
            GamePlayIsMeditate       = true;
            GamePlayIsTutorialV2     = true;
            GamePlayDecorLandscapeId = -1;
            GamePlayDecorFishTankId  = -1;
            TutorialV2Setup          = null;

            // Load config and pick random setup
            var config = UnityEngine.Resources.Load<Spiro.Config.TutorialV2Config>("TutorialV2Config");
            if (config != null && config.options != null && config.options.Count > 0)
            {
                int tankIndex = NewTutorialManager.PremiumTankIndex;
                if (tankIndex < 0 || tankIndex >= config.options.Count)
                {
                    // Cheat override wins over the random pick: "Change Fish Tank by Index" stores an
                    // index (0..options-1) that survives clear-data + guest login, so QA can force a
                    // specific premium tank for this fresh tutorial run instead of getting a random one.
                    // One-shot: consume it here so later tutorials fall back to random again.
                    int cheatIndex = NewTutorialManager.CheatPremiumTankIndex;
                    if (cheatIndex >= 0 && cheatIndex < config.options.Count)
                    {
                        tankIndex = cheatIndex;
                        NewTutorialManager.CheatPremiumTankIndex = -1;
                    }
                    else
                    {
                        tankIndex = UnityEngine.Random.Range(0, config.options.Count);
                        if (config.forceIndex)
                        {
                            tankIndex = config.forcedIndex;
                            if (tankIndex >= config.options.Count || tankIndex < 0) tankIndex = 0;
                        }
                    }
                    NewTutorialManager.PremiumTankIndex = tankIndex;
                }

                TutorialV2Setup = config.options[tankIndex];
            }
            else
            {
                LogManager.LogWarning("[GameNavigationService] TutorialV2Config not found or empty in Resources!");
            }

            if (ScenePrefabNavigator.Instance != null)
                ScenePrefabNavigator.Instance.NavigateTo("MeditateScene");
        }

        /// <summary>
        /// Show the meditation game screen.
        /// </summary>
        /// <param name="isRandom">If true, pick a random fish tank.</param>
        public void ShowMeditationScreen(bool isRandom)
        {
            LogManager.Log($"[GameNavigationService] ShowMeditationScreen – isRandom={isRandom}");
            
            FishTankManager.Instance?.CheckCooldown();
            GamePlayIsDecor          = false;
            GamePlayIsRandom         = isRandom;
            GamePlayIsMeditate       = true;
            GamePlayIsTutorialV2     = NewTutorialManager.ShouldRunModuleBCD();
            
            TutorialV2Setup          = null;
            if (GamePlayIsTutorialV2)
            {
                MeditationManager.Instance.meditateTime = 1.0f;
                // Load premium tank config for Module BCD
                var config = UnityEngine.Resources.Load<Spiro.Config.TutorialV2Config>("TutorialV2Config");
                if (config != null && config.options != null && config.options.Count > 0)
                {
                    int tankIndex = NewTutorialManager.PremiumTankIndex;
                    if (tankIndex < 0 || tankIndex >= config.options.Count) tankIndex = 0;
                    TutorialV2Setup = config.options[tankIndex];
                }
            }
            
            GamePlayDecorLandscapeId = -1;
            GamePlayDecorFishTankId  = -1;
            if (ScenePrefabNavigator.Instance != null)
                ScenePrefabNavigator.Instance.NavigateTo(isRandom ? "RandomFishTankScene" : "MeditateScene");
        }

        /// <summary>
        /// Show the meditation screen with decoration context.
        /// Mirrors: services.gameNavigationService.showMeditationScreen({ isDecorLandscape, decorLandscapeId, decorFishTankId }).
        /// </summary>
        public void ShowMeditationScreenWithDecor(bool isDecorLandscape, int decorLandscapeId, int decorFishTankId)
        {
            FishTankManager.Instance?.CheckCooldown();
            var p = new MeditationParams
            {
                isDecorLandscape = isDecorLandscape,
                decorLandscapeId = decorLandscapeId,
                decorFishTankId  = decorFishTankId,
            };
            GamePlayIsDecor          = isDecorLandscape;
            GamePlayIsRandom         = false;
            GamePlayIsMeditate       = true;
            GamePlayIsTutorialV2     = false;
            GamePlayDecorLandscapeId = decorLandscapeId;
            GamePlayDecorFishTankId  = decorFishTankId;
            TutorialV2Setup          = null;
            LogManager.Log($"[GameNavigationService] ShowMeditationScreenWithDecor – landscape={decorLandscapeId} tank={decorFishTankId}");
            if (ScenePrefabNavigator.Instance != null)
                ScenePrefabNavigator.Instance.NavigateTo(isDecorLandscape ? "DecorScene" : "MeditateScene");
        }

        // ── Scene navigation ───────────────────────────────────────────────────

        /// <summary>Navigate back to the previous scene, or Home if no history exists.</summary>
        public void GoBack()
        {
            LogManager.Log("[GameNavigationService] GoBack");
            
            if (ScenePrefabNavigator.Instance != null)
            {
                const string fallbackScene = "HomeScene";
                var target = !string.IsNullOrEmpty(ScenePrefabNavigator.Instance.PreviousScene)
                    ? ScenePrefabNavigator.Instance.PreviousScene
                    : fallbackScene;
                ShowInterstitialIfLeavingMeditateToHome(target);
                ScenePrefabNavigator.Instance.NavigateBack(fallbackScene);
            }
            else
                LogManager.LogWarning("[GameNavigationService] ScenePrefabNavigator not found – cannot GoBack.");
        }

        /// <summary>Navigate back to the Home scene / prefab.</summary>
        public void GoHome()
        {
            LogManager.Log("[GameNavigationService] GoHome");
            if (ScenePrefabNavigator.Instance != null)
            {
                ShowInterstitialIfLeavingMeditateToHome("HomeScene");
                ScenePrefabNavigator.Instance.NavigateTo("HomeScene");
            }
            else
                LogManager.LogWarning("[GameNavigationService] ScenePrefabNavigator not found – cannot GoHome.");
        }

        /// <summary>
        /// True from the moment a leaving-gameplay interstitial is triggered until that
        /// ad flow finishes (whether an ad was actually shown or skipped). Set synchronously
        /// in <see cref="ShowInterstitialIfLeavingMeditateToHome"/> — before the scene swap — so a
        /// scene activating on exit (e.g. Home) can wait for the ad to close before acting.
        /// </summary>
        public bool IsExitInterstitialInFlight { get; private set; }

        private void ShowInterstitialIfLeavingMeditateToHome(string targetScene)
        {
            if (ScenePrefabNavigator.Instance?.CurrentScene == "MeditateScene" && targetScene == "HomeScene")
                ShowExitInterstitialAsync("meditate_exit_nav").Forget();
        }

        /// <summary>
        /// Show the interstitial directly when the user manually ends a meditation session
        /// (<see cref="MeditateController.OnMeditationEndedByUser"/>), ahead of any scene
        /// navigation. Reuses the same cooldown-guarded <see cref="AdsManager.ShowInterstitial"/>
        /// call and <see cref="IsExitInterstitialInFlight"/> flag as the Meditate→Home exit
        /// interstitial, so a scene activating later (e.g. Home) still waits for it to close.
        /// </summary>
        public void ShowInterstitialForMeditationEndedByUser()
        {
            LogManager.Log("[GameNavigationService] ShowInterstitialForMeditationEndedByUser");
            ShowExitInterstitialAsync("meditate_ended_by_user").Forget();
        }

        // Awaits the interstitial (ShowInterstitial completes when the ad is dismissed, or
        // immediately when skipped) while holding IsExitInterstitialInFlight so waiters can
        // defer until the ad closes.
        private async UniTaskVoid ShowExitInterstitialAsync(string placement)
        {
            IsExitInterstitialInFlight = true;
            try
            {
                if (AdsManager.Instance != null)
                    await AdsManager.Instance.ShowInterstitial(placement);
            }
            finally
            {
                IsExitInterstitialInFlight = false;
            }
        }

        /// <summary>Navigate to the Settings scene / prefab.</summary>
        public void GoToSettings()
        {
            LogManager.Log("[GameNavigationService] GoToSettings");
            if (ScenePrefabNavigator.Instance != null)
                ScenePrefabNavigator.Instance.NavigateTo("SettingScene");
            else
                LogManager.LogWarning("[GameNavigationService] ScenePrefabNavigator not found – cannot GoToSettings.");
        }

        /// <summary>
        /// Navigate to the Shop scene with the aquarium sub-tab pre-selected.
        /// Mirrors: router.push({ pathname: '/Tabs/Shop', params: { shopTab } }).
        /// </summary>
        public void GoToShop(Inventory.AquariumTab fromTab)
        {
            LogManager.Log($"[GameNavigationService] GoToShop – from AquariumTab={fromTab}");
            // TODO: pass shopTab param to ShopSceneManager after navigation
            if (ScenePrefabNavigator.Instance != null)
                ScenePrefabNavigator.Instance.NavigateTo("ShopScene");
            else
                LogManager.LogWarning("[GameNavigationService] ScenePrefabNavigator not found – cannot GoToShop.");
        }

        /// <summary>
        /// Navigate to the Fusion scene.
        /// Equivalent to any main-tab scene switch (Home/Inventory/Shop/…) except
        /// FusionScene is registered with hideTabBar=true, so ScenePrefabNavigator
        /// automatically hides the bottom TabBar on entry and restores it on return.
        /// </summary>
        public void GoToFusion()
        {
            LogManager.Log("[GameNavigationService] GoToFusion");
            if (ScenePrefabNavigator.Instance != null)
                ScenePrefabNavigator.Instance.NavigateTo("FusionScene");
            else
                LogManager.LogWarning("[GameNavigationService] ScenePrefabNavigator not found – cannot GoToFusion.");
        }

        /// <summary>
        /// Open DecorScene with a landscape pre-selected for drop-in.
        /// Sets GamePlayIsDecor=true (read by PedestalController) and primes MeditationManager
        /// so Decor.SpawnLandscape enters pedestal-selection mode.
        /// </summary>
        public void GoToDecorLandscape(int landscapeId, int fishTankId)
        {
            FishTankManager.Instance?.CheckCooldown();
            GamePlayIsDecor          = true;
            GamePlayIsRandom         = false;
            GamePlayIsMeditate       = false;
            GamePlayDecorLandscapeId = landscapeId;
            GamePlayDecorFishTankId  = fishTankId;

            var tankData = FishTankManager.Instance?.GetById(fishTankId);
            if (tankData != null)
            {
                MeditationManager.Instance.isDecor       = true;
                MeditationManager.Instance.decorFishTank = MiddleBridge.ToFishTank(tankData);
            }
            MeditationManager.Instance.decorLandscapeId = landscapeId;

            LogManager.Log($"[GameNavigationService] GoToDecorLandscape – landscapeId={landscapeId} tankId={fishTankId}");
            BackgroundAnimation.Instance?.PlayBackground();
            if (ScenePrefabNavigator.Instance != null)
                ScenePrefabNavigator.Instance.NavigateTo("DecorScene");
            else
                LogManager.LogWarning("[GameNavigationService] ScenePrefabNavigator not found – cannot GoToDecorLandscape.");
        }

        // ── Profile ─────────────────────────────────────────────────────────────

        /// <summary>
        /// guest_name of the user ProfileScene shows the next time it is enabled; null = the
        /// current user's own profile (the default). Set via GoToOwnProfile / GoToUserProfile
        /// before navigating — same "set state, then NavigateTo" pattern as GoToDecorLandscape.
        /// Restored from the back stack on GoBackInStack. PopupProfile fetches the profile itself
        /// on every OnEnable.
        /// </summary>
        public string ProfileSceneTargetGuestName { get; private set; }

        /// <summary>
        /// Open ProfileScene showing the current user's own profile. This is the root of the
        /// community flow, so the back stack is cleared: back from here goes Home.
        /// </summary>
        public void GoToOwnProfile()
        {
            _backStack.Clear();
            ProfileSceneTargetGuestName = null;
            LoadScene(ProfileSceneName);
        }

        /// <summary>
        /// Open ProfileScene showing another user's profile (e.g. after tapping their avatar).
        /// Only the guest_name is needed — PopupProfile calls ServerApiCall.GetUserProfile.
        /// Tapping your own row (e.g. in someone's follower list) opens the own-profile mode, but
        /// unlike GoToOwnProfile keeps the back stack so Back returns to that list.
        /// </summary>
        public void GoToUserProfile(string guestName)
        {
            if (string.IsNullOrWhiteSpace(guestName))
            {
                LogManager.LogWarning("[GameNavigationService] GoToUserProfile – guestName is empty, ignoring.");
                return;
            }
            PushCurrentScreen(ProfileSceneName);
            ProfileSceneTargetGuestName = ResolveProfileTarget(guestName, UserService.Instance?.GetGuestName());
            LoadScene(ProfileSceneName);
        }

        /// <summary>
        /// ProfileSceneTargetGuestName for a tapped user: null (own profile) when it is the current
        /// user, otherwise the guest_name unchanged.
        /// </summary>
        public static string ResolveProfileTarget(string guestName, string ownGuestName)
        {
            var isSelf = !string.IsNullOrEmpty(ownGuestName) && guestName == ownGuestName;
            return isSelf ? null : guestName;
        }

        // ── Find friend ─────────────────────────────────────────────────────────

        /// <summary>Open FindFriendScene (Profile "Add Friends"). FindFriendScene carries no nav state.</summary>
        public void GoToFindFriend()
        {
            PushCurrentScreen(FindFriendSceneName);
            LoadScene(FindFriendSceneName);
        }

        /// <summary>
        /// Open FindFriendSeeAllScene on the cached suggestion list (FindFriendCache — shared with
        /// PopupFindFriend, which must have fetched it already). No nav state of its own.
        /// </summary>
        public void GoToFindFriendSeeAll()
        {
            PushCurrentScreen(FindFriendSeeAllSceneName);
            LoadScene(FindFriendSeeAllSceneName);
        }

        /// <summary>
        /// Open FindFriendSearchScene (PopupFindFriend "Search by name"). The screen fetches
        /// find_friend itself on enable (like FindFriendSeeAll) and renders FindFriendCache, so it
        /// carries no nav state of its own.
        /// </summary>
        public void GoToFindFriendSearch()
        {
            PushCurrentScreen(FindFriendSearchSceneName);
            LoadScene(FindFriendSearchSceneName);
        }

        // ── Follow lists ────────────────────────────────────────────────────────

        /// <summary>
        /// Profile whose following / follower lists FollowScene shows the next time it is enabled,
        /// and which tab it opens on. Set by GoToFollowList before navigating (same "set state,
        /// then NavigateTo" pattern as ProfileSceneTargetGuestName); restored from the back stack
        /// on GoBackInStack. FollowScene fetches the lists itself.
        /// </summary>
        public UserProfileResult FollowSceneProfile { get; private set; }
        public FollowListTab     FollowSceneTab     { get; private set; }

        /// <summary>
        /// FollowScene reports every tab switch here so the back stack snapshots the tab the player
        /// was actually looking at when they left, not the one the screen was opened on.
        /// </summary>
        public void SetFollowSceneTab(FollowListTab tab) => FollowSceneTab = tab;

        /// <summary>Open FollowScene on <paramref name="profile"/>'s lists, starting on <paramref name="tab"/>.</summary>
        public void GoToFollowList(UserProfileResult profile, FollowListTab tab)
        {
            if (profile == null)
            {
                LogManager.LogWarning("[GameNavigationService] GoToFollowList – profile is null, ignoring.");
                return;
            }
            PushCurrentScreen(FollowSceneName);
            FollowSceneProfile = profile;
            FollowSceneTab     = tab;
            LoadScene(FollowSceneName);
        }

        // ── Achievements ────────────────────────────────────────────────────────

        /// <summary>
        /// Achievements AchievementScene shows the next time it is enabled; null = the current user's
        /// own (live AchievementManager, fully interactive). Non-null = another user's, read-only.
        /// PopupProfile keeps it in step with the profile on screen — its achievements button
        /// (ButtonActionId.NavigateToAchievementScene) is the scene's only entry point, so the button
        /// itself carries no data. Restored from the back stack on GoBackInStack.
        /// </summary>
        public ViewedAchievements AchievementSceneViewed { get; private set; }

        public void SetAchievementSceneViewed(ViewedAchievements viewed) => AchievementSceneViewed = viewed;

        /// <summary>
        /// Open AchievementScene on <see cref="AchievementSceneViewed"/>. Pushes the profile being
        /// left so Back returns to that same profile (own or someone else's).
        /// </summary>
        public void GoToAchievementScene()
        {
            PushCurrentScreen(AchievementSceneName);
            LoadScene(AchievementSceneName);
        }

        // ── Monthly Challenge Badges ──────────────────────────────────────────

        /// <summary>
        /// Open MonthlyBadgeScene. Pushes the current screen (ProfileScene) so Back returns to it.
        /// </summary>
        public void GoToMonthlyBadgeScene()
        {
            PushCurrentScreen(MonthlyBadgeSceneName);
            LoadScene(MonthlyBadgeSceneName);
        }

        // ── Zen Level ──────────────────────────────────────────────────────────

        /// <summary>
        /// Open ZenLevelScene. Pushes the current screen (e.g. ProfileScene) onto the stack so Back
        /// returns to it, or goes Home when opened directly from HomeScene.
        /// </summary>
        public void GoToZenLevelScene()
        {
            PushCurrentScreen(ZenLevelSceneName);
            LoadScene(ZenLevelSceneName);
        }

        // ── Avatar ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Open AvatarScene (edit profile avatar). Pushes the current screen (ProfileScene) so Back
        /// returns to that screen without clearing the community back stack.
        /// </summary>
        public void GoToAvatarScene()
        {
            PushCurrentScreen(AvatarSceneName);
            LoadScene(AvatarSceneName);
        }

        // ── Quest ──────────────────────────────────────────────────────────────

        /// <summary>
        /// Open QuestScene from Home. Pushes the current screen onto the stack so Back from
        /// QuestScene returns to it (or Home when opened directly), while navigating from QuestScene
        /// to FindFriendSeeAll or UserProfile pushes QuestScene onto the stack so Back from those
        /// screens returns to QuestScene.
        /// </summary>
        public void GoToQuestScene()
        {
            if (PopupManager.Instance != null)
                PopupManager.Instance.Hide(QuestSceneName);
            PushCurrentScreen(QuestSceneName);
            LoadScene(QuestSceneName);
        }

        // ── Community back stack ────────────────────────────────────────────────

        private const string ProfileSceneName          = "ProfileScene";
        private const string FindFriendSceneName       = "FindFriendScene";
        private const string FindFriendSeeAllSceneName = "FindFriendSeeAllScene";
        private const string FindFriendSearchSceneName = "FindFriendSearchScene";
        private const string FollowSceneName           = "FollowScene";
        private const string AchievementSceneName      = "AchievementScene";
        private const string CommunitySceneName        = "CommunityScene";
        private const string LeaderboardSceneName      = "LeaderboardScene";
        private const string AvatarSceneName           = "AvatarScene";
        private const string QuestSceneName            = "QuestScene";
        public  const string MonthlyBadgeSceneName      = "MonthlyBadgeScene";
        public  const string ZenLevelSceneName          = "ZenLevelScene";

        /// <summary>
        /// Screens the player left inside the community flow, newest last. Every Go* above pushes
        /// the screen it is leaving (with a closure restoring that screen's nav state) before
        /// navigating; GoBackInStack pops one. Leaving the flow for any other scene (Home, a tab,
        /// gameplay…) clears it, so a later re-entry never pops stale screens.
        /// </summary>
        private readonly NavigationStack _backStack = new NavigationStack();

        private static bool IsStackedScene(string sceneName) =>
            sceneName == ProfileSceneName || sceneName == FindFriendSceneName ||
            sceneName == FindFriendSeeAllSceneName || sceneName == FindFriendSearchSceneName ||
            sceneName == FollowSceneName || sceneName == AchievementSceneName ||
            sceneName == CommunitySceneName || sceneName == LeaderboardSceneName ||
            sceneName == AvatarSceneName ||
            sceneName == QuestSceneName || sceneName == MonthlyBadgeSceneName ||
            sceneName == ZenLevelSceneName;

        /// <summary>
        /// Return to the screen the player came from, restoring its nav state, or Home when the
        /// stack is empty (own profile opened from Home, or the flow was entered some other way).
        /// <paramref name="expectedScene"/> is only a debugging aid for the legacy per-scene back
        /// actions: a mismatch is logged, the pop still wins.
        /// </summary>
        public void GoBackInStack(string expectedScene = null)
        {
            if (!_backStack.TryPop(out var entry))
            {
                if (!string.IsNullOrEmpty(expectedScene) && expectedScene == ProfileSceneName)
                {
                    LogManager.Log("[GameNavigationService] GoBackInStack – stack empty, falling back to Profile.");
                    GoToOwnProfile();
                    return;
                }
                LogManager.Log("[GameNavigationService] GoBackInStack – stack empty, going Home.");
                GoHome();
                return;
            }

            if (expectedScene != null && entry.SceneName != expectedScene)
                LogManager.LogWarning($"[GameNavigationService] GoBackInStack – expected {expectedScene} but stack top is {entry.SceneName}; following the stack.");

            LogManager.Log($"[GameNavigationService] GoBackInStack → {entry.SceneName} (depth now {_backStack.Count})");
            entry.RestoreState?.Invoke();
            LoadScene(entry.SceneName);
        }

        /// <summary>
        /// Push the screen currently on screen, if it belongs to the community flow. Anything else
        /// (Home, a tab…) is the flow's root and is not pushed — back from the first community
        /// screen goes Home via GoBackInStack's empty case.
        /// </summary>
        private void PushCurrentScreen(string targetScene)
        {
            var current = ScenePrefabNavigator.Instance?.CurrentScene;
            if (string.IsNullOrEmpty(current) || current == targetScene) return;

            var restore = CaptureRestoreState(current);
            if (restore == null) return;

            _backStack.Push(current, restore);
        }

        /// <summary>Snapshot the nav state <paramref name="sceneName"/> needs and return a closure that puts it back; null for non-community scenes.</summary>
        private Action CaptureRestoreState(string sceneName)
        {
            switch (sceneName)
            {
                case ProfileSceneName:
                {
                    var guestName = ProfileSceneTargetGuestName;
                    return () => ProfileSceneTargetGuestName = guestName;
                }
                case FollowSceneName:
                {
                    var profile = FollowSceneProfile;
                    var tab     = FollowSceneTab;
                    return () => { FollowSceneProfile = profile; FollowSceneTab = tab; };
                }
                case AchievementSceneName:
                {
                    var viewed = AchievementSceneViewed;
                    return () => AchievementSceneViewed = viewed;
                }
                case FindFriendSeeAllSceneName:
                    // Renders FindFriendCache, a single global the screens edit in place — nothing
                    // per-visit to restore (a snapshot would undo follows / removals made while away).
                    return () => { };
                case FindFriendSearchSceneName:
                    // Same as FindFriendSeeAll — renders the shared FindFriendCache, no per-visit state.
                    return () => { };
                case FindFriendSceneName:
                    return () => { };
                case CommunitySceneName:
                    return () => { };
                case LeaderboardSceneName:
                    return () => { };
                case AvatarSceneName:
                    return () => { };
                case QuestSceneName:
                    return () => { };
                case MonthlyBadgeSceneName:
                    return () => { };
                case ZenLevelSceneName:
                    return () => { };
                default:
                    return null;
            }
        }

        private void HandleSceneChangedForBackStack(string sceneName)
        {
            if (IsStackedScene(sceneName) || _backStack.Count == 0) return;
            LogManager.Log($"[GameNavigationService] Left the community flow for {sceneName} – clearing back stack ({_backStack.Count}).");
            _backStack.Clear();
        }

        /// <summary>Navigate to any scene by name using ScenePrefabNavigator.</summary>
        public void LoadScene(string sceneName)
        {
            LogManager.Log($"[GameNavigationService] LoadScene – {sceneName}");
            if (ScenePrefabNavigator.Instance != null)
                ScenePrefabNavigator.Instance.NavigateTo(sceneName);
            else
                LogManager.LogWarning($"[GameNavigationService] ScenePrefabNavigator not found – cannot LoadScene({sceneName}).");
        }
    }
}

