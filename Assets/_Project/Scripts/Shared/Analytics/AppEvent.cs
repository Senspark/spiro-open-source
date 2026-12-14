namespace Spiro.Shared
{
    public enum AnalyticEvent
    {
        // Game events
        AppOpen,
        ReceiveReward,
        ViewStreak,
        StreakMilestone,
        FusionSuccess,
        FusionFail,
        ActiveFishTank,
        DropFish,
        UnEquipFish,
        DropLandscape,
        UnEquipLandscape,
        BuyBoxFishTank,
        BuyBoxFishLandscape,
        RewardAds,
        InterstitialAds,
        StartRewardAds,
        StartInterstitialAds,
        BannerClicked,
        NotificationOpened,
        StartMeditate,
        CompleteMeditate,
        UserEndMeditate,
        PauseMeditate,
        ResumeMeditate,
        ChooseTrack,

        // Decor / Inventory events
        SetBackgroundFishTank,
        ChangeInventorySort,

        // Fusion events
        SelectFusionMaterial,

        // Home events
        HomeActionBlocked,

        // Avatar events
        ChangeAvatar,

        // Music events
        DownloadMusic,
        NavigateTrack,
        ChangePlayMode,

        // Meditation session events
        ChooseSport,
        ChangeFilter,
        ToggleZenView,
        ChangeMeditateFishTank,
        ChangeMeditateSettings,

        // Feeding events
        FeedFish,

        // Fish gesture events
        TapFishHello,
        SwipeBoostFish,
        TapMoveTarget,
        MoveFishHome,

        // Popup events
        PopupOpen,
        ViewDeleteAccountWarning,

        // Session / funnel events
        AppClosed,


        // Economy events
        EarnCurrency,
        SpendCurrency,

        // Monetization funnel
        IapInitiated,
        IapFailed,

        // Error events
        LoginFailed,
        ServerError,
        
        // Auth events
        LoginGuest,
        LoginGoogle,
        Register,
        LinkGoogle,
        LoginApple,
        LinkApple,
        SignOut,
        DeleteAccount,
        
        // Tutorial events
        TutorialFirstPremiumStart,
        TutorialFirstPremiumComplete,
        TutorialFirstPremiumStep,
        TutorialFirstPremiumMeditate,
        TutorialLegacyStep, // old flow + ftue_v3 (see TutorialStepAnalytics / FtueV3StepAnalytics)
        TutorialQuestionStep, // ftue_v4 question flow (see FtueV4StepAnalytics)

        // Quest events
        QuestSceneOpened,
        DailyQuestCompleted,
        DailyQuestChestClaimed,
        MonthlyQuestCompleted,
        MonthlyQuestRewardClaimed,
    }

    public static class AnalyticsEventExtensions
    {
        public static string ToEventName(this AnalyticEvent analyticsAnalyticEvent)
        {
            return "t_" + GetBaseEventName(analyticsAnalyticEvent);
        }

        private static string GetBaseEventName(AnalyticEvent analyticsAnalyticEvent)
        {
            return analyticsAnalyticEvent switch
            {
                AnalyticEvent.AppOpen            => "app_open",
                AnalyticEvent.ReceiveReward      => "receive_reward",
                AnalyticEvent.ViewStreak         => "view_streak",
                AnalyticEvent.StreakMilestone     => "streak_milestone",
                AnalyticEvent.FusionSuccess      => "fusion_success",
                AnalyticEvent.FusionFail         => "fusion_fail",
                AnalyticEvent.ActiveFishTank     => "active_fish_tank",
                AnalyticEvent.DropFish          => "equip_fish",
                AnalyticEvent.DropLandscape     => "equip_landscape",
                AnalyticEvent.UnEquipFish        => "un_equip_fish",
                AnalyticEvent.UnEquipLandscape   => "un_equip_landscape",
                AnalyticEvent.BuyBoxFishTank     => "buy_box_fish_tank",
                AnalyticEvent.BuyBoxFishLandscape => "buy_box_fish_landscape",
                AnalyticEvent.RewardAds          => "reward_ads",
                AnalyticEvent.InterstitialAds    => "interstitial_ads",
                AnalyticEvent.StartRewardAds     => "start_reward_ads",
                AnalyticEvent.StartInterstitialAds => "start_interstitial_ads",
                AnalyticEvent.BannerClicked      => "banner_click",
                AnalyticEvent.NotificationOpened => "notification_opened",
                AnalyticEvent.LoginGuest        => "login_guest",
                AnalyticEvent.LoginGoogle       => "login_google",
                AnalyticEvent.Register          => "register",
                AnalyticEvent.LinkGoogle        => "link_google",
                AnalyticEvent.LoginApple        => "login_apple",
                AnalyticEvent.LinkApple         => "link_apple",
                AnalyticEvent.SignOut           => "sign_out",
                AnalyticEvent.DeleteAccount     => "delete_account",
                AnalyticEvent.SetBackgroundFishTank => "set_background_fish_tank",
                AnalyticEvent.ChangeInventorySort => "change_inventory_sort",
                AnalyticEvent.SelectFusionMaterial => "select_fusion_material",
                AnalyticEvent.HomeActionBlocked  => "home_action_blocked",
                AnalyticEvent.ChangeAvatar       => "change_avatar",
                AnalyticEvent.DownloadMusic      => "download_music",
                AnalyticEvent.NavigateTrack      => "navigate_track",
                AnalyticEvent.ChangePlayMode     => "change_play_mode",
                AnalyticEvent.ChooseSport        => "choose_sport",
                AnalyticEvent.ChangeFilter       => "change_filter",
                AnalyticEvent.ToggleZenView      => "toggle_zen_view",
                AnalyticEvent.ChangeMeditateFishTank => "change_meditate_fish_tank",
                AnalyticEvent.ChangeMeditateSettings => "change_meditate_settings",
                AnalyticEvent.FeedFish           => "feed_fish",
                AnalyticEvent.TapFishHello       => "tap_fish_hello",
                AnalyticEvent.SwipeBoostFish     => "swipe_boost_fish",
                AnalyticEvent.TapMoveTarget      => "tap_move_target",
                AnalyticEvent.MoveFishHome       => "move_fish_home",
                AnalyticEvent.PopupOpen          => "popup_open",
                AnalyticEvent.ViewDeleteAccountWarning => "view_delete_account_warning",
                AnalyticEvent.AppClosed          => "app_closed",
                AnalyticEvent.EarnCurrency       => "earn_currency",
                AnalyticEvent.SpendCurrency      => "spend_currency",
                AnalyticEvent.IapInitiated       => "iap_initiated",
                AnalyticEvent.IapFailed          => "iap_failed",
                AnalyticEvent.LoginFailed        => "login_failed",
                AnalyticEvent.ServerError        => "server_error",
                AnalyticEvent.TutorialFirstPremiumStart => "tutorial_first_premium_start",
                AnalyticEvent.TutorialFirstPremiumComplete => "tutorial_first_premium_complete",
                AnalyticEvent.TutorialFirstPremiumStep => "tutorial_first_premium_step",
                AnalyticEvent.TutorialFirstPremiumMeditate => "tutorial_first_premium_meditate",
                AnalyticEvent.StartMeditate      => "start_meditate",
                AnalyticEvent.CompleteMeditate   => "complete_meditate",
                AnalyticEvent.UserEndMeditate    => "user_end_meditate",
                AnalyticEvent.PauseMeditate      => "pause_meditate",
                AnalyticEvent.ResumeMeditate     => "resume_meditate",
                AnalyticEvent.ChooseTrack        => "choose_track",
                AnalyticEvent.TutorialLegacyStep => "tutorial_legacy_step",
                AnalyticEvent.TutorialQuestionStep => "tutorial_question_step",
                AnalyticEvent.QuestSceneOpened   => "quest_scene_opened",
                AnalyticEvent.DailyQuestCompleted => "daily_quest_completed",
                AnalyticEvent.DailyQuestChestClaimed => "daily_quest_chest_claimed",
                AnalyticEvent.MonthlyQuestCompleted => "monthly_quest_completed",
                AnalyticEvent.MonthlyQuestRewardClaimed => "monthly_quest_reward_claimed",
                _                        => analyticsAnalyticEvent.ToString().ToLowerInvariant(),
            };
        }
    }
}
