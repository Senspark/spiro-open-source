using System.Collections;
using System.Collections.Generic;
using Spiro.Loading;
using Spiro.Localization;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;
using Spiro.Shop;
using TMPro;
using Utilities;

namespace Spiro.Home
{
    /// <summary>
    /// Manages overall Home scene behaviour: responds to scene focus,
    /// wires up buttons to their actions, and refreshes data on return.
    /// Attach to the root HomeScene GameObject (created by HomeSceneCreator).
    /// </summary>
    public class HomeSceneManager : MonoBehaviour
    {
        // Assigned by HomeSceneCreator after building the hierarchy
        public AvatarRenderer     AvatarRenderer;

        [SerializeField] private GameObject btnShuffle;
        [SerializeField] private GameObject[] lockIcons;

        [SerializeField] private RectTransform diamondPos;
        [SerializeField] private RectTransform starCorePos;
        [SerializeField] private RectTransform zenPointPos;

        [SerializeField] private GameObject redDotAvatar;
        [SerializeField] private GameObject redDotStarCore;
        [SerializeField] private GameObject redDotKcal;
        [SerializeField] private GameObject redDotWalking;
        [SerializeField] private GameObject redDotQuest;

        [SerializeField] private TextMeshProUGUI progressStarCore;
        [SerializeField] private TextMeshProUGUI progressKcal;
        [SerializeField] private TextMeshProUGUI progressFeeding;
        [SerializeField] private TextMeshProUGUI progressWalking;

        [Header("Zen Level")]
        [SerializeField] private GameObject btnZenLevel;
        [SerializeField] private TMP_Text avatarSubLevelText;
        [SerializeField] private GameObject avatarSubLevelBadge;

        [Header("Daily Countdown")]
        [SerializeField] private TextMeshProUGUI[] dailyCountdownTexts;

        // private void Start()
        // {
        //     RefreshScene();
        // }

        private bool _isActiveScene = false;
        private static bool _pendingReopenChooseMode = false;
        private Coroutine _dailyCountdownRoutine;

        /// <summary>
        /// Marks that the next return to HomeScene (after finishing a meditation session and
        /// dismissing the end-of-session reward popup) should automatically re-open
        /// <see cref="PopupChooseMode"/> once the reward fly-out animation finishes.
        /// </summary>
        public static void RequestReopenChooseModeOnReturn()
        {
            _pendingReopenChooseMode = true;
        }

        public static void ClearPendingReopenChooseMode()
        {
            _pendingReopenChooseMode = false;
        }

        private void OnEnable()
        {
            // If HomeScene is being preloaded in the background (hidden) by ScenePrefabNavigator,
            // CurrentScene is not "HomeScene". Skip all activation logic during preload.
            if (ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene != "HomeScene")
                return;

            _isActiveScene = true;

            FunnelTrackingService.Instance.SetSceneName("home_scene");
            FunnelTrackingService.Instance.SetFeatureName("");

            // Defensively destroy any orphaned fish left on the shared WorldLayer. Fish are
            // parented to the persistent gamePlayCanvas (not a scene prefab), so they survive a
            // scene switch and are only removed by FishBoidManager.RemoveOldFishes() (via a
            // gameplay scene's Enter/LeaveScene). Home never owns the fish sim, so if a gameplay
            // scene's deferred spawn + WarmUpSimulation() lands around the login→Home navigation
            // (e.g. RandomFishTank's 2-frame-delayed spawn), the fish get positioned but left with
            // FishBoidManager._active == false — visible but frozen behind Home. Clearing here
            // guarantees Home never inherits a static school regardless of that race.
            FishBoidManager.Instance?.RemoveOldFishes();

            // Re-refresh whenever this scene becomes active
            RefreshScene();

            if (DailyManager.Instance != null)
                DailyManager.Instance.OnDailyReset += OnDailyReset;
            StartDailyCountdown();

            // Keep the lock icons in sync while the scene is open — e.g. the user subscribes
            // (or a purchase/premium reconciliation completes) without leaving Home.
            if (SubscriptionService.Instance != null)
                SubscriptionService.Instance.OnSubscriptionChanged += OnSubscriptionChanged;

            // Refresh the unclaimed-reward red dot live: the profile/achievement UI is a popup over
            // Home (so Home's OnEnable doesn't re-fire when it closes), and it emits RefreshAchievement
            // when a reward detail view is closed after (un)claiming.
            EventManager.Instance.On(EventKey.RefreshAchievement, RefreshRedDot);
            if (Spiro.Quest.QuestManager.Instance != null)
                Spiro.Quest.QuestManager.Instance.OnQuestStateChanged += RefreshRedDot;

            LocalizationService.OnLanguageChanged += RefreshZenLevelHomeUI;
            if (SpiritLevelManager.Instance != null)
                SpiritLevelManager.Instance.OnSubLevelChanged += OnSubLevelChangedInHome;

            // Play any reward fly-out animations earned during the meditation reward flow
            // (StreakRewardController collectibles + RewardPopupController star core / spirit point),
            // deferred to here so they all animate together on the Home scene.
            PlayPendingRewardAnimations();
        }

        private void OnDisable()
        {
            if (!_isActiveScene) return;
            _isActiveScene = false;

            if (DailyManager.Instance != null)
                DailyManager.Instance.OnDailyReset -= OnDailyReset;
            StopDailyCountdown();

            if (SubscriptionService.Instance != null)
                SubscriptionService.Instance.OnSubscriptionChanged -= OnSubscriptionChanged;

            EventManager.Instance.Off(EventKey.RefreshAchievement, RefreshRedDot);
            if (Spiro.Quest.QuestManager.Instance != null)
                Spiro.Quest.QuestManager.Instance.OnQuestStateChanged -= RefreshRedDot;

            LocalizationService.OnLanguageChanged -= RefreshZenLevelHomeUI;
            if (SpiritLevelManager.Instance != null)
                SpiritLevelManager.Instance.OnSubLevelChanged -= OnSubLevelChangedInHome;

            if (avatarSubLevelBadge != null)
            {
                var badgeBtn = avatarSubLevelBadge.GetComponent<Button>();
                if (badgeBtn != null) badgeBtn.onClick.RemoveListener(OnZenLevelClicked);
            }

            // Dismiss any DropPopup toast still on screen when Home is left, so a message triggered
            // here (e.g. "your fish tank is full") doesn't linger over the next scene — mirrors
            // TabBarController / MeditateController on their own scene exits.
            EventManager.Instance.Emit(EventKey.HidePopupFull);
        }

        private void OnSubscriptionChanged(bool hasBenefit)
        {
            RefreshLockIcons();
            RefreshRedDot();
        }

        // Drains RewardAnimationQueue and plays a fly-out burst per queued reward type, then
        // re-opens PopupChooseMode if the user just returned from completing a meditation session.
        private void PlayPendingRewardAnimations()
        {
            bool reopenChooseMode = _pendingReopenChooseMode;
            _pendingReopenChooseMode = false;

            var rewards = RewardAnimationQueue.HasPending ? RewardAnimationQueue.Consume() : null;
            if ((rewards == null || rewards.Count == 0) && !reopenChooseMode)
                return;

            StartCoroutine(PlayPendingRewardAnimationsRoutine(rewards, reopenChooseMode));
        }

        private IEnumerator PlayPendingRewardAnimationsRoutine(List<KeyValuePair<IconTab, int>> rewards, bool reopenChooseMode)
        {
            // Wait a frame so the Home layout — and the ItemAnimationPopup fly-to targets — are ready.
            yield return null;

            // Leaving the meditation scene triggers an interstitial (GameNavigationService); wait for it
            // to close so the fly-out isn't hidden behind the full-screen ad. The flag is set synchronously
            // before the scene swap, so it's already true here when an ad is in flight.
            while (GameNavigationService.Instance != null && GameNavigationService.Instance.IsExitInterstitialInFlight)
                yield return null;

            if (rewards != null && rewards.Count > 0)
            {
                foreach (var reward in rewards)
                    PopupManager.Instance?.ShowItemAnimation(reward.Key, reward.Value, "meditation_reward_flyout", EndPosFor(reward.Key));

                if (reopenChooseMode)
                {
                    // Wait until ItemAnimationPopup finishes flying all reward icons and auto-closes.
                    yield return null;
                    while (PopupManager.Instance != null && PopupManager.Instance.IsPopupOpen(PopupManager.ItemAnimation))
                        yield return null;

                    // Brief pause so the user sees the HUD counter finish ticking up before ChooseMode opens.
                    yield return new WaitForSeconds(0.35f);
                }
            }

            if (reopenChooseMode && ShouldAutoReopenChooseMode())
            {
                PopupManager.Instance?.ShowChooseMode(ChooseModeState.Start, 0f, "post_session_home");
            }
        }

        private bool ShouldAutoReopenChooseMode()
        {
            if (!_isActiveScene) return false;
            if (ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene != "HomeScene")
                return false;

            // Skip during onboarding / FTUE tutorials.
            if (UserService.Instance != null && UserService.Instance.TutorialMainState != TutorialMainState.Done)
                return false;
            if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow
                && Spiro.Tutorial.NewFlow.TutorialSystem.Instance.HasUnfinishedFlow())
                return false;
            if (!Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow
                && NewTutorialManager.HasUnfinishedFTUE())
                return false;
            if (NewTutorialManager.IsFlowActive())
                return false;

            // Skip if any other modal popup (DailyTutorialPopup, FusionTutorialPopup, OfferPremiumPopup,
            // SubscriptionPopup, etc.) is already open on Home.
            if (PopupManager.Instance != null && PopupManager.Instance.IsAnyModalPopupOpen())
                return false;

            return true;
        }

        // Fly-to target for a reward burst: currencies go to their Home HUD counter, collectibles to the
        // Inventory tab in the TabBar; anything else returns null so ItemAnimationPopup uses its holder.
        private RectTransform EndPosFor(IconTab tab) => tab switch
        {
            IconTab.Diamond   => diamondPos,
            IconTab.StarCore  => starCorePos,
            IconTab.ZenPoint  => zenPointPos,
            IconTab.Fish or IconTab.FishTank or IconTab.Landscape
                              => TabBarController.Instance?.GetTabRect("InventoryScene"),
            _                 => null,
        };

        private void RefreshScene()
        {
            SpiritLevelManager.Instance?.RefreshOnFocus();
            RefreshZenLevelHomeUI();

            // Refresh avatar from saved data
            if (AvatarRenderer != null && AvatarManager.Instance != null)
                AvatarRenderer.SetAvatarData(AvatarManager.Instance.GetData());
            
            // Follow-up tutorials (fusion, star core, walking, kcal) are mutually exclusive — at most one
            // shows per Home visit, in priority order: fusion → star core → walking → kcal. Without this
            // single-choice gate they were independent checks that could all activate at once and
            // stack overlapping popups. Fusion has its own dedicated FusionTutorialPopup; star core,
            // walking and kcal share the same DailyTutorialPopup (keyed by InformationType) and are
            // only relevant once the main tutorial is fully completed.
            if (UserService.Instance != null)
            {
                bool mainDone      = UserService.Instance.TutorialMainState == TutorialMainState.Done;
                bool fusionReady   = UserService.Instance.FusionTutorialMainState == FusionTutorialMainState.ReadyToShow
                                     && UserService.Instance.FusionTutorialSubState == FusionTutorialSubState.ReadyToShowHome;
                bool starCoreReady = mainDone && UserService.Instance.StarCoreTutorialState == StarCoreTutorialState.ReadyToShow;
                bool walkingReady  = mainDone && UserService.Instance.WalkingTutorialState  == WalkingTutorialState.ReadyToShow;
                bool kcalReady     = mainDone && UserService.Instance.KcalTutorialState  == KcalTutorialState.ReadyToShow;

                bool loadingActive = LoadingSceneManager.Instance != null
                                     && LoadingSceneManager.Instance.gameObject.activeSelf;

                if (fusionReady)
                {
                    // Fusion uses its own popup, not the shared DailyTutorialPopup.
                    if (loadingActive)
                        StartCoroutine(ShowPopupAfterLoading(PopupManager.FusionTutorial, "home_ready"));
                    else
                        PopupManager.Instance?.Show(PopupManager.FusionTutorial, "home_ready");
                }
                else
                {
                    InformationType? infoToShow = starCoreReady ? InformationType.StarCore
                                                : walkingReady  ? InformationType.Walking
                                                : kcalReady     ? InformationType.Kcal
                                                : null;

                    if (infoToShow != null)
                    {
                        if (loadingActive)
                            StartCoroutine(ShowDailyTutorialAfterLoading(infoToShow.Value));
                        else
                            ShowDailyTutorial(infoToShow.Value);
                    }
                }
            }
            
            // Check Tutorial
            if (UserService.Instance != null)
            {
                if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
                {
                    if (Spiro.Tutorial.NewFlow.TutorialSystem.Instance.HasUnfinishedFlow())
                    {
                        // Module A (FirstSessionPremium) is launched by LoadingSceneManager's boot intercept
                        // directly to MeditateScene, so it should not be triggered from HomeScene.
                        if (!NewTutorialManager.ShouldRunModuleA())
                            Spiro.Tutorial.NewFlow.TutorialSystem.Instance.ContinueFlow();
                    }
                }
                else if (NewTutorialManager.HasUnfinishedFTUE())
                {
                    if (NewTutorialManager.CurrentModule <= NewTutorialModule.ModuleBCD_PremiumSession)
                        TutorialPlaySessionPopup.CurrentStepIndex = 0; // Reset index for new flow
                    
                    bool loadingActive = LoadingSceneManager.Instance != null
                                         && LoadingSceneManager.Instance.gameObject.activeSelf;
                    if (loadingActive)
                        StartCoroutine(ContinueFTUEAfterLoading());
                    else
                        NewTutorialManager.ContinueFTUEFlow();
                }
            }
            
            // Check Cheat Shuffle
            btnShuffle.SetActive(CheatManager.IsCheatShuffle());

            // Check Subscriptions
            RefreshLockIcons();

            // Show the red dot when there's at least one reward ready to claim.
            RefreshRedDot();

            // Cheat-only: overlay the FTUE unlock progress counters on the Home HUD.
            RefreshFtueProgress();
        }

        // Cheat "Show FTUE progress" (Daily group): when enabled, reveals the per-mode FTUE progress
        // labels and fills them in with each feature's real unlock progress. Star Core and Feeding
        // are single-requirement (one "current/threshold" line); Kcal and Walking have two
        // requirements each, shown as two lines ("count/threshold" newline "minutes/threshold").
        private void RefreshFtueProgress()
        {
            bool show = SaveManager.Get<CheatSaveData>().cheatShowFtueProgress;

            if (progressStarCore != null)
            {
                progressStarCore.gameObject.SetActive(show);
                if (show)
                {
                    float unlock = DailyManager.Instance?.StarCoreUnlock ?? 0f;
                    progressStarCore.text = $"{unlock:0}/{DailyManager.StarCoreUnlockThresholdMinutes:0}";
                }
            }

            if (progressKcal != null)
            {
                progressKcal.gameObject.SetActive(show);
                if (show)
                {
                    int kcal = DailyManager.Instance?.KcalUnlock ?? 0;
                    float kcalTime = DailyManager.Instance?.KcalTimeUnlock ?? 0f;
                    progressKcal.text =
                        $"{kcal}/{DailyManager.KcalUnlockThresholdCount}\n" +
                        $"{kcalTime:0}/{DailyManager.KcalTimeUnlockThresholdMinutes:0}";
                }
            }

            if (progressFeeding != null)
            {
                progressFeeding.gameObject.SetActive(show);
                if (show)
                {
                    int feeding = DailyManager.Instance?.FeedingUnlock ?? 0;
                    progressFeeding.text = $"{feeding}/{DailyManager.FeedingUnlockThresholdCount}";
                }
            }

            if (progressWalking != null)
            {
                progressWalking.gameObject.SetActive(show);
                if (show)
                {
                    int walking = DailyManager.Instance?.WalkingUnlock ?? 0;
                    float walkingTime = DailyManager.Instance?.WalkingTimeUnlock ?? 0f;
                    progressWalking.text =
                        $"{walking}/{DailyManager.WalkingUnlockThresholdCount}\n" +
                        $"{walkingTime:0}/{DailyManager.WalkingTimeUnlockThresholdMinutes:0}";
                }
            }
        }

        // Shows the red dot notification while at least one achievement reward is claimable
        // (count reached the active tier's condition and not yet claimed). The star core,
        // walking and kcal dots mirror each daily scene's own claimable-reward check.
        private void RefreshRedDot()
        {
            redDotAvatar.SetActive(AchievementManager.Instance != null
                             && AchievementManager.Instance.HasClaimableReward());

            var showRedDotStarCore = (DailyManager.Instance?.GetEligibleStarCoreRewardCount() ?? 0) > 0
                                     && (DailyManager.Instance?.IsStarCoreUnlocked ?? false);
            redDotStarCore.SetActive(showRedDotStarCore);
            
            var showRedDotWalking = (DailyManager.Instance?.GetEligibleStepRewardCount() ?? 0) > 0
                                    && (DailyManager.Instance?.IsWalkingUnlocked ?? false);
            redDotWalking.SetActive(showRedDotWalking && SubscriptionService.HasBenefit());

            var showRedDotKcal = (DailyManager.Instance?.GetEligibleKcalRewardCount() ?? 0) > 0
                                 && (DailyManager.Instance?.IsKcalUnlocked ?? false);
            redDotKcal.SetActive(showRedDotKcal && SubscriptionService.HasBenefit());

            if (redDotQuest != null)
            {
                bool showQuestDot = AppConfig.EnableQuestSystem
                                    && Spiro.Quest.QuestManager.Instance != null
                                    && Spiro.Quest.QuestManager.Instance.HasClaimableReward();
                redDotQuest.SetActive(showQuestDot);
            }
        }

        private IEnumerator ShowPopupAfterLoading(string popupName, string source)
        {
            yield return new WaitUntil(() =>
                LoadingSceneManager.Instance == null ||
                !LoadingSceneManager.Instance.gameObject.activeSelf);
            PopupManager.Instance?.Show(popupName, source);
        }

        private IEnumerator ContinueFTUEAfterLoading()
        {
            yield return new WaitUntil(() =>
                LoadingSceneManager.Instance == null ||
                !LoadingSceneManager.Instance.gameObject.activeSelf);
            NewTutorialManager.ContinueFTUEFlow();
        }



        // Loads the shared DailyTutorialPopup and drives its InformationPopup to the requested
        // panel (fusion / star core / walking / kcal all live inside this one popup).
        private void ShowDailyTutorial(InformationType type)
        {
            // Walking and kcal tutorials are premium-only — skip them entirely without a benefit.
            if ((type == InformationType.Walking || type == InformationType.Kcal)
                && !SubscriptionService.HasBenefit())
                return;

            var go = PopupManager.Instance?.GetOrLoad(PopupManager.DailyTutorial);
            if (go == null) return;
            go.GetComponent<DailyTutorialPopup>()?.Show(type);
            PopupManager.Instance?.LogPopupOpen(PopupManager.DailyTutorial, $"home_{type.ToString().ToLowerInvariant()}_ready");
        }

        private IEnumerator ShowDailyTutorialAfterLoading(InformationType info)
        {
            yield return new WaitUntil(() => LoadingSceneManager.Instance == null || !LoadingSceneManager.Instance.gameObject.activeSelf);
            ShowDailyTutorial(info);
        }


        
        private void RefreshLockIcons()
        {
            if (lockIcons == null) return;
            bool unlocked = SubscriptionService.HasBenefit();
            foreach (var icon in lockIcons)
            {
                if (icon != null) icon.SetActive(!unlocked);
            }
        }

        // ── Zen Level Home UI ───────────────────────────────────────────────────

        private void RefreshZenLevelHomeUI()
        {
            if (avatarSubLevelText != null)
            {
                LocalizationService.ApplyFont(avatarSubLevelText);
                int subLevel = SpiritLevelManager.Instance != null ? SpiritLevelManager.Instance.SubLevel : 1;
                avatarSubLevelText.text = ZenLevelConfig.GetLocalizedSubName(subLevel);
            }

            if (avatarSubLevelBadge != null)
            {
                var badgeBtn = avatarSubLevelBadge.GetComponent<Button>();
                if (badgeBtn != null)
                {
                    badgeBtn.enabled = true;
                    badgeBtn.onClick.RemoveListener(OnZenLevelClicked);
                    badgeBtn.onClick.AddListener(OnZenLevelClicked);
                }
            }

            if (btnZenLevel != null)
            {
                var btnHandler = btnZenLevel.GetComponent<ButtonHandler>();
                if (btnHandler != null)
                {
                    btnHandler.SetActionId(ButtonActionId.NavigateToZenLevelScene);
                }
            }
        }

        private void OnZenLevelClicked()
        {
            VibrationHelper.Vibrate();
            GameNavigationService.Instance?.GoToZenLevelScene();
        }

        private void OnSubLevelChangedInHome(int subLevel, int mainLevel)
        {
            RefreshZenLevelHomeUI();
        }

        // ── Daily Tab Countdown ─────────────────────────────────────────────────

        private void StartDailyCountdown()
        {
            StopDailyCountdown();
            if (dailyCountdownTexts == null || dailyCountdownTexts.Length == 0) return;

            UpdateDailyCountdowns();
            _dailyCountdownRoutine = StartCoroutine(DailyCountdownLoop());
        }

        private void StopDailyCountdown()
        {
            if (_dailyCountdownRoutine != null)
            {
                StopCoroutine(_dailyCountdownRoutine);
                _dailyCountdownRoutine = null;
            }
        }

        private IEnumerator DailyCountdownLoop()
        {
            var wait = new WaitForSecondsRealtime(1f);
            while (true)
            {
                yield return wait;
                UpdateDailyCountdowns();
            }
        }

        private void UpdateDailyCountdowns()
        {
            if (dailyCountdownTexts == null) return;
            if (!ClockCountdown.TryGetRemainingTimeText(out var formatted)) return;

            foreach (var label in dailyCountdownTexts)
            {
                if (label != null) label.text = formatted;
            }
        }

        private void OnDailyReset()
        {
            UpdateDailyCountdowns();
            RefreshRedDot();
        }
    }
}

