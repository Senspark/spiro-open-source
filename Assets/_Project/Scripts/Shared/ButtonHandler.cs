using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using Spiro.Shop;
using Utilities;

namespace Spiro.Shared
{
    /// <summary>
    /// Identifies the action a ButtonHandler should perform.
    /// This is serialized on the prefab so no builder script is needed at runtime.
    /// </summary>
    public enum ButtonActionId
    {
        None,
        NavigateToProfileScene,
        NavigateToSettingScene,
        NavigateToSubscriptionScene,
        PlayActivity,
        ShuffleActivity,
        NavigateToInventoryScene,
        NavigateToShopScene,
        NavigateToHomeScene,
        NavigateToFusionScene,
        NavigateToAvatarScene,
        NavigateToWalkingScene,
        NavigateToStarCoreScene,
        NavigateToAchievementScene,
        NavigateToFeedingScene,
        NavigateToKcalScene,
        // ── Community back actions ──
        // All four pop GameNavigationService's back stack (GoBackInStack). NavigateBackInStack is
        // the one to use on new back buttons; the three scene-named ones are kept for prefabs that
        // already serialise them and only add a "expected this scene" warning when the stack
        // disagrees. Enum positions are serialised in prefabs — never reorder.
        NavigateBackToFindFriendScene,
        NavigateBackToFindFriendSeeAllScene,
        NavigateBackToProfileScene,
        NavigateBackInStack,
        NavigateToQuestScene,
        NavigateToMonthlyBadgeScene,
        NavigateToZenLevelScene,
    }

    /// <summary>
    /// Generic button handler. Set <see cref="actionId"/> in the Inspector (or via the builder)
    /// and the correct action is resolved automatically on Start().
    /// The <see cref="OnClick"/> UnityEvent can be used for additional inspector-wired callbacks.
    /// </summary>
    [RequireComponent(typeof(UnityEngine.UI.Image))]
    public class ButtonHandler : MonoBehaviour, IPointerClickHandler
    {
        [Tooltip("Called when this button is clicked (inspector-wired, fully serialized).")]
        public UnityEvent OnClick = new UnityEvent();

        [Tooltip("Identifies the runtime action to execute. Resolved automatically in Start().")]
        public ButtonActionId actionId = ButtonActionId.None;

        private System.Action _action;
        private static float _lastPlayClickTime = 0f;

        private void Start()
        {
            ResolveAction();
        }

        /// <summary>
        /// Change the action at runtime (e.g. a back button whose target depends on where the
        /// screen was opened from). Re-resolves immediately, so it also works when called from an
        /// owner's OnEnable before this component's Start() has run.
        /// </summary>
        public void SetActionId(ButtonActionId id)
        {
            actionId = id;
            ResolveAction();
        }

        /// <summary>Back button inside the community flow: pop GameNavigationService's back stack (Home when empty).</summary>
        private Action MakeBackInStackAction(string label, string expectedScene) => () =>
        {
            LogManager.Log($"[ButtonHandler] '{name}' → {label}");
            VibrationHelper.Vibrate();

            if (GameNavigationService.Instance != null) GameNavigationService.Instance.GoBackInStack(expectedScene);
            else LogManager.LogWarning($"[ButtonHandler] {label}: GameNavigationService.Instance is null.");
        };

        // Resolve the serialized actionId so the prefab works without the builder.
        private void ResolveAction()
        {
            _action = null;
            switch (actionId)
            {
                case ButtonActionId.NavigateToProfileScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToProfileScene");
                        VibrationHelper.Vibrate();
                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.GoToOwnProfile();
                        else LogManager.LogWarning("[ButtonHandler] NavigateToProfileScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToSettingScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → GoToSettings");
                        VibrationHelper.Vibrate();
                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.LoadScene("SettingScene");
                        else LogManager.LogWarning("[ButtonHandler] GoToSettings: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToSubscriptionScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToSubscriptionScene");
                        VibrationHelper.Vibrate();
                        if (PopupManager.Instance != null) PopupManager.Instance.ShowSubscription("nav_subscription_button");
                        else LogManager.LogWarning("[ButtonHandler] NavigateToSubscriptionScene: PopupManager.Instance is null.");
                        FunnelTrackingService.Instance.SetFeatureName("subscription");
                    };
                    break;
                case ButtonActionId.PlayActivity:
                    _action = () =>
                    {
                        if (Time.time - _lastPlayClickTime < 0.25f) return;
                        _lastPlayClickTime = Time.time;
                        
                        LogManager.Log($"[ButtonHandler] '{name}' → PlayActivity (ExecuteSelected)");
                        VibrationHelper.Vibrate();
                        if (ActivityManager.Instance != null) ActivityManager.Instance.ExecuteSelected();
                        else LogManager.LogWarning("[ButtonHandler] PlayActivity: ActivityManager.Instance is null.");
                        FunnelTrackingService.Instance.SetFeatureName("play_mode");
                    };
                    break;
                case ButtonActionId.ShuffleActivity:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → ShuffleActivity (ShowMeditationScreen random)");
                        VibrationHelper.Vibrate();
                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.ShowMeditationScreen(true);
                        else LogManager.LogWarning("[ButtonHandler] ShuffleActivity: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToInventoryScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToInventoryScene");
                        VibrationHelper.Vibrate();
                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.LoadScene("InventoryScene");
                        else LogManager.LogWarning("[ButtonHandler] NavigateToInventoryScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToShopScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToShopScene");
                        VibrationHelper.Vibrate();
                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.LoadScene("ShopScene");
                        else LogManager.LogWarning("[ButtonHandler] NavigateToShopScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToHomeScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToHomeScene");
                        VibrationHelper.Vibrate();
                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.GoHome();
                        else LogManager.LogWarning("[ButtonHandler] NavigateToHomeScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateBackToFindFriendScene:
                    _action = MakeBackInStackAction("NavigateBackToFindFriendScene", "FindFriendScene");
                    break;
                case ButtonActionId.NavigateBackToFindFriendSeeAllScene:
                    _action = MakeBackInStackAction("NavigateBackToFindFriendSeeAllScene", "FindFriendSeeAllScene");
                    break;
                case ButtonActionId.NavigateBackToProfileScene:
                    _action = MakeBackInStackAction("NavigateBackToProfileScene", "ProfileScene");
                    break;
                case ButtonActionId.NavigateBackInStack:
                    _action = MakeBackInStackAction("NavigateBackInStack", null);
                    break;
                case ButtonActionId.NavigateToFusionScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToFusionScene");
                        VibrationHelper.Vibrate();
                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.LoadScene("FusionScene");
                        else LogManager.LogWarning("[ButtonHandler] NavigateToFusionScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToAvatarScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToAvatarScene");
                        VibrationHelper.Vibrate();
                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.GoToAvatarScene();
                        else LogManager.LogWarning("[ButtonHandler] NavigateToAvatarScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToWalkingScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToWalkingScene");
                        VibrationHelper.Vibrate();

                        // Walking is a premium feature — send users without an active subscription
                        // benefit to the Subscription popup instead of into Walking.
                        if (!SubscriptionService.HasBenefit())
                        {
                            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.HomeActionBlocked, new Dictionary<string, object> { { "feature", "walking" }, { "reason", "subscription_locked" } });
                            if (PopupManager.Instance != null) PopupManager.Instance.ShowSubscription("walking_locked");
                            else LogManager.LogWarning("[ButtonHandler] NavigateToWalkingScene (locked): PopupManager.Instance is null.");
                            return;
                        }

                        // Walking is also gated behind a first-time unlock: 1,000 steps AND 30 minutes
                        // of playtime, accumulated across Walk and Sport modes. Until both are met, show
                        // a toast.
                        if (DailyManager.Instance == null || !DailyManager.Instance.IsWalkingUnlocked)
                        {
                            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.HomeActionBlocked, new Dictionary<string, object> { { "feature", "walking" }, { "reason", "ftue_locked" } });
                            EventManager.Instance.Emit(EventKey.ShowPopupFull, "walking_ftue_condition");
                            return;
                        }

                        // Show Daily Walking
                        if (UserService.Instance.WalkingTutorialState == WalkingTutorialState.NotShow)
                        {
                            UserService.Instance.WalkingTutorialState = WalkingTutorialState.ReadyToShow;
                            var go = PopupManager.Instance?.GetOrLoad(PopupManager.DailyTutorial);
                            if (go == null) return;
                            go.GetComponent<DailyTutorialPopup>()?.Show(InformationType.Walking);
                            PopupManager.Instance?.LogPopupOpen(PopupManager.DailyTutorial, "button_walking_first_unlock");
                            return;
                        }
                        
                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.LoadScene("WalkingScene");
                        else LogManager.LogWarning("[ButtonHandler] NavigateToWalkingScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToStarCoreScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToStarCoreScene");
                        VibrationHelper.Vibrate();

                        // Star Core is gated behind a first-time unlock: the user must accumulate
                        // StarCoreUnlockThresholdMinutes (50) of playtime across Zen Fish modes before
                        // the daily Star Core screen becomes available. Until then, show a toast.
                        if (DailyManager.Instance == null || !DailyManager.Instance.IsStarCoreUnlocked)
                        {
                            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.HomeActionBlocked, new Dictionary<string, object> { { "feature", "star_core" }, { "reason", "ftue_locked" } });
                            EventManager.Instance.Emit(EventKey.ShowPopupFull, "star_core_ftue_condition");
                            return;
                        }

                        // Show Daily StarCore
                        if (UserService.Instance.StarCoreTutorialState == StarCoreTutorialState.NotShow)
                        {
                            UserService.Instance.StarCoreTutorialState = StarCoreTutorialState.ReadyToShow;
                            var go = PopupManager.Instance?.GetOrLoad(PopupManager.DailyTutorial);
                            if (go == null) return;
                            go.GetComponent<DailyTutorialPopup>()?.Show(InformationType.StarCore);
                            PopupManager.Instance?.LogPopupOpen(PopupManager.DailyTutorial, "button_starcore_first_unlock");
                            return;
                        }
                        
                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.LoadScene("StarCoreScene");
                        else LogManager.LogWarning("[ButtonHandler] NavigateToStarCoreScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToKcalScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToKcalScene");
                        VibrationHelper.Vibrate();

                        // Show Daily Kcal
                        
                        // Kcal is a premium feature — send users without an active subscription
                        // benefit to the Subscription popup instead of into Kcal.
                        if (!SubscriptionService.HasBenefit())
                        {
                            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.HomeActionBlocked, new Dictionary<string, object> { { "feature", "kcal" }, { "reason", "subscription_locked" } });
                            if (PopupManager.Instance != null) PopupManager.Instance.ShowSubscription("kcal_locked");
                            else LogManager.LogWarning("[ButtonHandler] NavigateToKcalScene (locked): PopupManager.Instance is null.");
                            return;
                        }

                        // Kcal is also gated behind a first-time unlock: 100 kcal in Sport AND 30
                        // minutes in Sport. Until both are met, show a toast.
                        if (DailyManager.Instance == null || !DailyManager.Instance.IsKcalUnlocked)
                        {
                            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.HomeActionBlocked, new Dictionary<string, object> { { "feature", "kcal" }, { "reason", "ftue_locked" } });
                            EventManager.Instance.Emit(EventKey.ShowPopupFull, "kcal_ftue_condition");
                            return;
                        }

                        if (UserService.Instance.KcalTutorialState == KcalTutorialState.NotShow)
                        {
                            UserService.Instance.KcalTutorialState = KcalTutorialState.ReadyToShow;
                            var go = PopupManager.Instance?.GetOrLoad(PopupManager.DailyTutorial);
                            if (go == null) return;
                            go.GetComponent<DailyTutorialPopup>()?.Show(InformationType.Kcal);
                            PopupManager.Instance?.LogPopupOpen(PopupManager.DailyTutorial, "button_kcal_first_unlock");
                            return;
                        }
                        
                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.LoadScene("KcalScene");
                        else LogManager.LogWarning("[ButtonHandler] NavigateToKcalScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToAchievementScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToAchievementScene");
                        VibrationHelper.Vibrate();
                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.GoToAchievementScene();
                        else LogManager.LogWarning("[ButtonHandler] NavigateToAchievementScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToFeedingScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToFeedingScene");
                        VibrationHelper.Vibrate();

                        // Feeding is gated behind a first-time unlock: the user must equip
                        // FeedingUnlockThresholdCount (10) fish in a single Fish Tank first. Recompute
                        // from the current fish distribution, then gate. Until then, show a toast.
                        DailyManager.Instance?.RefreshFeedingUnlock();
                        if (DailyManager.Instance == null || !DailyManager.Instance.IsFeedingUnlocked)
                        {
                            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.HomeActionBlocked, new Dictionary<string, object> { { "feature", "feeding" }, { "reason", "ftue_locked" } });
                            EventManager.Instance.Emit(EventKey.ShowPopupFull, "feeding_ftue_condition");
                            return;
                        }

                        if (GameNavigationService.Instance != null) GameNavigationService.Instance.LoadScene("FeedingScene");
                        else LogManager.LogWarning("[ButtonHandler] NavigateToFeedingScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToQuestScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToQuestScene");
                        VibrationHelper.Vibrate();
                        if (!AppConfig.EnableQuestSystem) return;
                        if (GameNavigationService.Instance != null)
                            GameNavigationService.Instance.GoToQuestScene();
                        else
                            LogManager.LogWarning("[ButtonHandler] NavigateToQuestScene: GameNavigationService is null.");
                    };
                    break;
                case ButtonActionId.NavigateToMonthlyBadgeScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToMonthlyBadgeScene");
                        VibrationHelper.Vibrate();
                        if (GameNavigationService.Instance != null)
                            GameNavigationService.Instance.GoToMonthlyBadgeScene();
                        else
                            LogManager.LogWarning("[ButtonHandler] NavigateToMonthlyBadgeScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.NavigateToZenLevelScene:
                    _action = () =>
                    {
                        LogManager.Log($"[ButtonHandler] '{name}' → NavigateToZenLevelScene");
                        VibrationHelper.Vibrate();
                        if (GameNavigationService.Instance != null)
                            GameNavigationService.Instance.GoToZenLevelScene();
                        else
                            LogManager.LogWarning("[ButtonHandler] NavigateToZenLevelScene: GameNavigationService.Instance is null.");
                    };
                    break;
                case ButtonActionId.None:
                default:
                    // No resolved action; OnClick UnityEvent is still invoked normally.
                    break;
            }

            if (actionId != ButtonActionId.None)
                LogManager.Log($"[ButtonHandler] '{name}' ready — action: {actionId}");
        }

        /// <summary>
        /// Assign a runtime callback in code (e.g. for one-off dynamic buttons).
        /// Prefer setting <see cref="actionId"/> when the action is known at build time.
        /// </summary>
        public void SetAction(System.Action action)
        {
            _action = action;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            LogManager.Log($"[ButtonHandler] '{name}' clicked (actionId={actionId})");
            OnClick?.Invoke();
            _action?.Invoke();
        }
    }
}
