using UnityEngine;
using Spiro.Config;
using Cysharp.Threading.Tasks;

namespace Spiro.Shared
{
    public enum NewTutorialModule
    {
        None = 0,
        ModuleA_FirstPremium = 1,
        ModuleBCD_PremiumSession = 2,
        NotificationPermission = 3,
        InventoryTutorial = 4,
        LoginOffer = 5,
        ShowOffer = 6,
        Done = 99
    }

    public static class NewTutorialManager
    {
        private const string KEY_MODULE = "NewTutorial_CurrentModule";
        private const string KEY_TANK_INDEX = "NewTutorial_TankIndex";
        private const string KEY_OFFER_SHOWN = "NewTutorial_OfferShown";
        private const string KEY_BOUGHT_PREMIUM = "NewTutorial_BoughtPremiumInOffer";
        private const string KEY_CHEAT_TANK_INDEX = "Cheat_PremiumTankIndex";

        public static NewTutorialModule CurrentModule
        {
            get => (NewTutorialModule)PlayerPrefs.GetInt(KEY_MODULE, 0);
            set
            {
                PlayerPrefs.SetInt(KEY_MODULE, (int)value);
                PlayerPrefs.Save();
            }
        }

        public static int PremiumTankIndex
        {
            get => PlayerPrefs.GetInt(KEY_TANK_INDEX, -1);
            set
            {
                PlayerPrefs.SetInt(KEY_TANK_INDEX, value);
                PlayerPrefs.Save();
            }
        }

        /// <summary>
        /// One-shot cheat override for the Module A premium-tank pick. -1 (default) = no override →
        /// pick randomly as usual. 0..n = force that <see cref="Spiro.Config.TutorialV2Config"/> option
        /// on the next fresh pick, which then resets this back to -1 (so only that one tutorial run is
        /// forced). Lives in its own PlayerPrefs key so it survives a clear-data + guest login
        /// (SaveManager.DeleteAll only wipes SaveManager files, and the tutorial-reset paths only
        /// delete the NewTutorial_* keys) — exactly when the cheat is meant to take effect.
        /// </summary>
        public static int CheatPremiumTankIndex
        {
            get => PlayerPrefs.GetInt(KEY_CHEAT_TANK_INDEX, -1);
            set
            {
                PlayerPrefs.SetInt(KEY_CHEAT_TANK_INDEX, value);
                PlayerPrefs.Save();
            }
        }

        public static bool IsOfferShown
        {
            get => PlayerPrefs.GetInt(KEY_OFFER_SHOWN, 0) == 1;
            set
            {
                PlayerPrefs.SetInt(KEY_OFFER_SHOWN, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        // True once the user successfully bought premium (and received the premium fish tank) in the
        // OfferPremiumPopup. When set, the inventory TutorialPopup step is skipped: after the
        // notification-permission ConfirmationPopup the flow jumps straight to the login ConfirmationPopup.
        public static bool BoughtPremiumInOffer
        {
            get => PlayerPrefs.GetInt(KEY_BOUGHT_PREMIUM, 0) == 1;
            set
            {
                PlayerPrefs.SetInt(KEY_BOUGHT_PREMIUM, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        // Returns true if Module A (First Premium) should run (before login)
        public static bool ShouldRunModuleA()
        {
            if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
            {
                var action = Spiro.Tutorial.NewFlow.TutorialSystem.Instance.GetCurrentAction();
                return action != null && action is Spiro.Tutorial.NewFlow.Actions.Action_FirstSessionPremium;
            }

            if (UserService.Instance != null && UserService.Instance.TutorialMainState == TutorialMainState.Done)
                return false;
            if (CurrentModule >= NewTutorialModule.ModuleA_FirstPremium)
                return false;
            // Fallback to old V2 check
            if (PlayerPrefs.GetInt("TutorialV2_Completed", 0) == 1)
                return false;
                
            return true;
        }

        // Returns true if Module B/C/D (3-min session + Offer) should run (after login)
        public static bool ShouldRunModuleBCD()
        {
            if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
            {
                var action = Spiro.Tutorial.NewFlow.TutorialSystem.Instance.GetCurrentAction();
                return action != null && action is Spiro.Tutorial.NewFlow.Actions.Action_PlaySessionPremium;
            }

            if (UserService.Instance != null && UserService.Instance.TutorialMainState == TutorialMainState.Done)
                return false;
            // Only run if BCD is not done
            if (CurrentModule >= NewTutorialModule.ModuleBCD_PremiumSession)
                return false;
            // Fallback to old V2 check: if they completed V2 before this update, they are done with the premium intro
            if (PlayerPrefs.GetInt("TutorialV2_Completed", 0) == 1)
                return false;
                
            return true;
        }

        public static bool HasUnfinishedFTUE()
        {
            if (UserService.Instance != null && UserService.Instance.TutorialMainState == TutorialMainState.Done)
                return false;

            // Flow finishes when reaching Done (6)
            if (CurrentModule >= NewTutorialModule.Done)
                return false;

            // Same fallback check for old v2 users
            if (CurrentModule < NewTutorialModule.ModuleBCD_PremiumSession && PlayerPrefs.GetInt("TutorialV2_Completed", 0) == 1)
                return false;

            return true;
        }

        // True while the ftue_v3 flow is mid-run: it has started (past None) but not yet reached its
        // own Done (step_index 30). Used to defer the onboarding banner reveal — TutorialMainState
        // flips to Done at the inventory TutorialPopup step (well before the flow ends), but for
        // ftue_v3 users the banner must stay hidden until the flow's real end (MarkFlowCompleted).
        // Deliberately keyed off CurrentModule only (not TutorialMainState) so it still reports "active"
        // after the TutorialPopup has already set TutorialMainState = Done.
        public static bool IsFlowActive()
        {
            return CurrentModule > NewTutorialModule.None && CurrentModule < NewTutorialModule.Done;
        }

        // Decides what runs after the notification-permission ConfirmationPopup. Normally the inventory
        // TutorialPopup (InventoryTutorial), but if the user already bought premium in the offer they
        // skip it and go straight to the login ConfirmationPopup (LoginOffer).
        private static NewTutorialModule ModuleAfterNotificationPermission()
        {
            return BoughtPremiumInOffer
                ? NewTutorialModule.LoginOffer
                : NewTutorialModule.InventoryTutorial;
        }

        public static void ContinueFTUEFlow()
        {
            // Ensure ChooseMode popup is never left lingering when transitioning between FTUE steps
            PopupManager.Instance?.HideChooseMode();

            switch (CurrentModule)
            {
                case NewTutorialModule.None:
                case NewTutorialModule.ModuleA_FirstPremium:
                    // After Module A is done, next up in Home is Module BCD (Premium Session)
                    PopupManager.Instance?.Show(PopupManager.TutorialPlaySession, "ftue_premium_session");
                    break;
                case NewTutorialModule.ModuleBCD_PremiumSession:
                    PopupManager.Instance?.Show(PopupManager.TutorialPlaySession, "ftue_premium_session");
                    break;
                case NewTutorialModule.ShowOffer:
                    if (!IsOfferShown)
                    {
                        // Đánh dấu đã mở offer ngay (nếu kill app lúc này cờ vẫn giữ là true)
                        IsOfferShown = true;

                        // Hiện popup offer bình thường
                        PopupManager.Instance?.Show(PopupManager.OfferPremium, "ftue_offer");
                    }
                    else
                    {
                        // Tắt app vào lại khi cờ đã là true -> skip qua bước tiếp theo
                        CurrentModule = NewTutorialModule.NotificationPermission;
                        ContinueFTUEFlow();
                    }
                    break;
                case NewTutorialModule.NotificationPermission:
                    PopupManager.Instance?.ShowConfirmationPopup(
                        title: "keep_your_streak",
                        message: "allow_notifications_remind_next_session",
                        confirmText: "turn_on",
                        cancelText: "not_now",
                        onConfirm: async () => {
                            FtueV3StepAnalytics.TrackInteraction(FtueV3SubState.NotificationPermission, FtueV3Interaction.TurnOn);
                            PopupManager.Instance?.Hide(PopupManager.ConfirmationPopup);
                            if (Spiro.Notification.NotificationManager.Instance != null)
                            {
                                await Spiro.Notification.NotificationManager.Instance.RequestPermissionAsync();
                            }
                            await Cysharp.Threading.Tasks.UniTask.SwitchToMainThread();
                            Spiro.Shared.NewTutorialManager.CurrentModule = ModuleAfterNotificationPermission();
                            Spiro.Shared.NewTutorialManager.ContinueFTUEFlow();
                        },
                        onCancel: () => {
                            FtueV3StepAnalytics.TrackInteraction(FtueV3SubState.NotificationPermission, FtueV3Interaction.NotNow);
                            Spiro.Shared.NewTutorialManager.CurrentModule = ModuleAfterNotificationPermission();
                            Spiro.Shared.NewTutorialManager.ContinueFTUEFlow();
                        },
                        source: "ftue_notif_permission"
                    );
                    break;
                case NewTutorialModule.InventoryTutorial:
                    PopupManager.Instance?.Show(PopupManager.Tutorial, "ftue_inventory");
                    break;
                case NewTutorialModule.LoginOffer:
                    PopupManager.Instance?.ShowConfirmationPopup(
                        title: "keep_your_progress",
                        message: "login_keep_progress_safe",
                        confirmText: "login",
                        cancelText: "not_now",
                        onConfirm: () => {
                            FtueV3StepAnalytics.TrackInteraction(FtueV3SubState.LoginPrompt, FtueV3Interaction.Login);
                            // MarkFlowCompleted is deferred to CompleteFtueChooseLogin so the tutorial is
                            // only finished once the user actually makes a choice on the ChooseLogin popup.
                            PopupManager.Instance?.ShowChooseLogin(
                                onAccountChosen: () => CompleteFtueChooseLogin(FtueV3Interaction.Account),
                                // The user is already a guest here, so "Play as Guest" and Close just dismiss
                                // the popup (performGuestLogin:false skips the guest re-login that would
                                // SeedDefaultsAndPush and wipe achievement counts like AquariumCurator) and
                                // then finalize the FTUE flow via CompleteFtueChooseLogin.
                                onGuestChosen:   () => CompleteFtueChooseLogin(FtueV3Interaction.Guest),
                                source: "ftue_keep_progress",
                                showCloseButton: false,
                                onClose:         () => CompleteFtueChooseLogin(FtueV3Interaction.CloseLogin),
                                performGuestLogin: false
                            );
                        },
                        onCancel: () => {
                            FtueV3StepAnalytics.TrackInteraction(FtueV3SubState.LoginPrompt, FtueV3Interaction.NotNow);
                            CompleteFtueFlow(); // index 30 Done + MarkFlowCompleted
                        },
                        source: "ftue_login_offer"
                    );
                    break;
                case NewTutorialModule.Done:
                    GameNavigationService.Instance?.GoBack();
                    break;
            }
        }

        // FTUE ftue_v3: the user made a choice on the ChooseLogin popup (step_index 29 — account,
        // guest, or close). Log that interaction, then end the tutorial via CompleteFtueFlow. Only ever
        // called from the FTUE-initiated ShowChooseLogin above, so no extra gating is needed.
        private static void CompleteFtueChooseLogin(string stepName)
        {
            if (UserService.Instance != null)
                UserService.Instance.FtueV3SubState = FtueV3SubState.ChooseLogin;
            FtueV3StepAnalytics.TrackInteraction(FtueV3SubState.ChooseLogin, stepName);

            CompleteFtueFlow();
        }

        // Ends the ftue_v3 flow: advance to Done (step_index 30), log it, and MarkFlowCompleted (which
        // also seeds the starting streak). Shared by the ChooseLogin choices (account/guest/close) and
        // the index-28 NotNow decline — all of them finish the tutorial with a Done event.
        private static void CompleteFtueFlow()
        {
            if (UserService.Instance != null)
                UserService.Instance.FtueV3SubState = FtueV3SubState.Done;
            FtueV3StepAnalytics.TrackInteraction(FtueV3SubState.Done, FtueV3SubState.Done.ToString());

            MarkFlowCompleted();
        }

        public static void MarkModuleACompleted()
        {
            if (CurrentModule < NewTutorialModule.ModuleA_FirstPremium)
                CurrentModule = NewTutorialModule.ModuleA_FirstPremium;
            PlayerPrefs.Save();
        }

        public static void MarkFlowCompleted()
        {
            // True only on the real first-time completion — re-entering an already-Done flow must
            // not reset an earned streak back to 1.
            bool justCompleted = CurrentModule < NewTutorialModule.Done;

            CurrentModule = NewTutorialModule.Done;
            PlayerPrefs.Save();

            // Reveal the onboarding banner now that the ftue_v3 flow has truly ended (step_index 30
            // Done). The TutorialMainState=Done transition at the inventory TutorialPopup step no longer
            // reveals it for ftue_v3 users (see UserService.TutorialMainState setter / LoadingSceneManager),
            // so this is the single reveal point for the whole flow. CurrentModule is already Done above,
            // so IsFlowActive() is false and the banner stays shown on any later TutorialMainState re-save.
            AdsManager.Instance?.SetReadyToShowBanner(true);

            // Start the player off with a streak of 1 once onboarding finishes. SetMeditationStreak
            // writes it to local save and pushes to the server. For a returning account a later
            // server pull (login) still overwrites this with the real value.
            // countAsToday: true records today as the last active day, so a meditation session later
            // the same day reads as already-counted and can't bump the streak to 2 — the onboarding
            // session itself is treated as today's meditation.
            if (justCompleted)
            {
                var streak = Spiro.Meditation.StreakManager.Instance;
                if (streak != null)
                {
                    streak.SetMeditationStreak(1, countAsToday: true);
                    // SetMeditationStreak doesn't touch achievements, so mirror the new streak into
                    // both streak achievements (each persisted + pushed by AchievementManager itself),
                    // same as StreakManager.SetActivityState does on a normal session.
                    var current = streak.GetMeditationStreakCount();
                    AchievementManager.Instance?.SetReward(AchievementType.StreakGuru, current);
                    AchievementManager.Instance?.SetPersonalBest(AchievementType.StreakRecord, current);
                }
            }
        }
    }
}
