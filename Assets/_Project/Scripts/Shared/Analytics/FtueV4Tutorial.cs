using System.Collections.Generic;
using Spiro.Tutorial.NewFlow;
using Spiro.Tutorial.NewFlow.Actions;

namespace Spiro.Shared
{
    // ──────────────────────────────────────────────────────────────────────────────────────────
    // FTUE v4 tutorial step taxonomy (analytics)
    //
    // ftue_v4 = the TutorialSystem "QuestionFTUE" flow (Resources/TutorialFlows/QuestionFTUE.asset,
    // flowId "question_flow"):
    //   QuestionFTUE → PureMeditation → ShowOffer → Notification → InventoryTutorial → LoginOffer
    // It replaces ftue_v3's first-premium intro session (Introduce / ToPremiumMediate / EndSession)
    // and the guided play session (HomePanel … RewardPanel) with an onboarding questionnaire and a
    // single un-guided ("pure") meditation in the recommended mode.
    //
    // Same design as FtueV3SubState: the ENUM ORDINAL IS the wire `step_index`, and `step_name` is
    // either
    //   • a step-advance → the enum member's name (FtueV4SubState.<X>.ToString()), or
    //   • an interaction  → a literal string (FtueV4Interaction, or a shared FtueV3Interaction
    //                        constant such as CloseOffer / NotNow), logged against the step the user
    //                        is sitting on (it does not move the substate).
    // Both go out on the dedicated `tutorial_question_step` event (legacy / ftue_v3 stay on
    // `tutorial_legacy_step`), with `ftue_version` = "ftue_v4" (AppConfig.FtueVersion) as the first field.
    //
    // ⚠ Declaration order is the analytics contract. NEVER reorder or insert members in the middle —
    //   historical v4 data would misalign. New steps go at the end (or get an explicit `= N`). A
    //   future onboarding change gets its own enum (FtueV5SubState) instead of editing this one.
    // ──────────────────────────────────────────────────────────────────────────────────────────
    public enum FtueV4SubState
    {
        // ── Module 1: Questionnaire (Action_QuestionFTUE / QuestionFTUEPopup) ───────────────────
        Welcome                = 0,  // welcome screen shown. interaction: LetsGetStarted
        Question1              = 1,  // Q01 shown. extra: question_id, data_category. interactions: SelectOption / SkipQuestion / BackQuestion
        Question2              = 2,  // Q02 shown (same extras / interactions as Question1)
        Question3              = 3,  // Q03 shown
        Question4              = 4,  // Q04 shown
        Question5              = 5,  // Q05 shown (session duration). also interaction: GetMyExperience
        RecommendMode          = 6,  // recommend screen shown. extra: recommended_mode, answered_count, skipped_count, answers. interaction: RecommendContinue

        // ── Module 2: Pure meditation (Action_PureMeditation) ───────────────────────────────────
        PureMeditate           = 7,  // session opened. extra: mode, minutes. in-session interactions: MeditateJustWatch / ChooseMode* / EndSession*
        FinishMeditate         = 8,  // session ended. extra: end_reason, elapsed, duration

        // ── Module 3: Offer (Action_ShowOffer) ──────────────────────────────────────────────────
        Offer                  = 9,  // offer popup shown. interactions: CloseOffer / BuyOffer / MoreBenefits / PurchaseSuccess / PurchaseFailed
        Subscription           = 10, // "more benefits" subscription popup shown. interactions: TermOfUse / PrivacyPolicy / BuyOffer / BackPremium / PurchaseSuccess / PurchaseFailed

        // ── Module 4: Notification (Action_Notification) ────────────────────────────────────────
        NotificationPermission = 11, // permission prompt shown. interactions: TurnOn / NotNow / PermissionResult

        // ── Module 5: Decorate (fish tank) tutorial (Action_InventoryTutorial) ──────────────────
        // TutorialSubState ordinal + 12 (see FtueV4StepAnalytics.TrackInventoryStep).
        HomePanel1             = 12, // home intro dialogue. extra: content. interaction: SkipTutorialHomePanel1
        ToInventory            = 13,
        InventoryPanel1        = 14, // inventory intro dialogue. extra: content
        ToFishTankSelect       = 15,
        ToDecorate             = 16,
        ToManage1              = 17,
        ToSelectLandscape      = 18,
        ToDropLandscape        = 19,
        ToChoosePedestal       = 20,
        ToManage2              = 21,
        ToSelectFishTab        = 22,
        ToSelectFish           = 23,
        ToDropFish             = 24,
        ToBack                 = 25,
        ToHome                 = 26,

        // ── Module 6: Account / login (Action_LoginOffer) ───────────────────────────────────────
        LoginPrompt            = 27, // "keep your progress" prompt shown. interactions: Login / NotNow
        ChooseLogin            = 28, // ChooseLogin popup shown. extra: pending_login. interactions: Account / Guest / CloseLogin

        Done                   = 29, // terminal — ftue_v4 complete (logged once)
    }

    // ftue_v4-only literal `step_name`s for interactions that are NOT a step-advance. Interactions
    // shared with ftue_v3 (CloseOffer / BuyOffer / MoreBenefits / TermOfUse / PrivacyPolicy /
    // BackPremium / TurnOn / NotNow / Login / Account / Guest / CloseLogin / MeditateJustWatch /
    // ChooseMode* / EndSession* / SkipTutorialHomePanel1) keep their FtueV3Interaction value so the
    // same button has the same name in both versions.
    public static class FtueV4Interaction
    {
        // Welcome (0)
        public const string LetsGetStarted    = "LetsGetStarted";
        // Question1..5 (1-5)
        public const string SelectOption      = "SelectOption";       // extra: question_id, option_id, selected
        public const string SkipQuestion      = "SkipQuestion";       // extra: question_id
        public const string BackQuestion      = "BackQuestion";       // extra: question_id
        public const string GetMyExperience   = "GetMyExperience";    // last question only
        // RecommendMode (6)
        public const string RecommendContinue = "RecommendContinue";  // extra: recommended_mode, minutes
        // Offer (9) / Subscription (10)
        public const string PurchaseSuccess   = "PurchaseSuccess";
        public const string PurchaseFailed    = "PurchaseFailed";
        // NotificationPermission (11)
        public const string PermissionResult  = "PermissionResult";   // extra: granted
    }

    // Fires ftue_v4 steps on the `tutorial_question_step` event. All methods no-op unless the
    // ftue_v4 flow is the active TutorialSystem flow (IsActive), so call sites can fire
    // unconditionally from code shared with ftue_v3 / normal play once they've checked the module.
    public static class FtueV4StepAnalytics
    {
        // TutorialFlowSO.flowId of Resources/TutorialFlows/QuestionFTUE.asset.
        public const string FlowId = "question_flow";

        // Offset that maps a legacy TutorialSubState (HomePanel1 = 0 … ToHome = 14) onto the
        // ftue_v4 inventory module (HomePanel1 = 12 … ToHome = 26).
        private const int InventoryOffset = (int)FtueV4SubState.HomePanel1;

        // Number of questionnaire steps reserved in the enum (Question1..Question5).
        private const int QuestionCount = FtueV4SubState.Question5 - FtueV4SubState.Question1 + 1;

        public static bool IsActive
        {
            get
            {
                if (AppConfig.SkipTutorial || !TutorialSystem.IsUsingNewFlow) return false;
                var flow = TutorialSystem.Instance.activeFlow;
                return flow != null && flow.flowId == FlowId;
            }
        }

        // True when ftue_v4 is active AND its current module is a T. Used by code shared with other
        // flows (offer popup, meditation session, inventory tutorial) to attribute a tap to v4.
        public static bool IsCurrentModule<T>() where T : TutorialModuleActionSO
        {
            return IsActive && TutorialSystem.Instance.GetCurrentAction() is T;
        }

        // A step-advance: records the substate in UserService and logs step_name = enum name.
        public static void TrackStep(FtueV4SubState step, Dictionary<string, object> extra = null)
        {
            if (!IsActive) return;
            if (UserService.Instance != null)
                UserService.Instance.FtueV4SubState = step;
            Log(step, step.ToString(), extra);
        }

        // Step-advance for a module's first screen, fired from the module's Execute(). TutorialSystem
        // re-runs the current module after an app restart, so `resumed` = true when the persisted
        // substate shows this module was already reached (lets analysts de-dup re-opens). Not used for
        // Welcome: a fresh user's default substate is Welcome (0).
        public static void TrackModuleStart(FtueV4SubState step, Dictionary<string, object> extra = null)
        {
            if (!IsActive) return;
            var current = UserService.Instance != null ? UserService.Instance.FtueV4SubState : FtueV4SubState.Welcome;
            var payload = extra ?? new Dictionary<string, object>();
            payload["resumed"] = current >= step && current != FtueV4SubState.Done;
            TrackStep(step, payload);
        }

        // A non-advance interaction at <paramref name="step"/> (the substate does not move).
        public static void TrackInteraction(FtueV4SubState step, string stepName,
            Dictionary<string, object> extra = null)
        {
            if (!IsActive) return;
            Log(step, stepName, extra);
        }

        // Terminal Done (29). Logged at most once per onboarding run: the persisted substate guards
        // against the second ending path (e.g. the pending-login ChooseLogin after a restart).
        public static void TrackDone(Dictionary<string, object> extra = null)
        {
            if (!IsActive) return;
            if (UserService.Instance != null && UserService.Instance.FtueV4SubState == FtueV4SubState.Done) return;
            TrackStep(FtueV4SubState.Done, extra);
        }

        // ChooseLogin (28) shown. pending_login = true when it is the re-shown popup on the next
        // launch (LoadingSceneManager, user quit the app on ChooseLogin) rather than the one opened
        // straight from the LoginPrompt's Login button.
        public static void TrackChooseLoginShown(bool pendingLogin)
        {
            TrackStep(FtueV4SubState.ChooseLogin, new Dictionary<string, object> { { "pending_login", pendingLogin } });
        }

        // The user's ChooseLogin answer (Account / Guest / CloseLogin), then the terminal Done.
        public static void TrackChooseLoginChoice(string choice)
        {
            TrackInteraction(FtueV4SubState.ChooseLogin, choice);
            TrackDone();
        }

        // Question1..Question5 for a 0-based questionnaire index; null when the questionnaire has
        // more questions than the enum reserves (add new members at the end of the enum first).
        public static FtueV4SubState? QuestionStep(int questionIndex)
        {
            if (questionIndex < 0 || questionIndex >= QuestionCount) return null;
            return FtueV4SubState.Question1 + questionIndex;
        }

        // Meditation-session taps (ChooseMode popup, pause/resume/end, minute picker, just-watch) are
        // shared by every flow. Returns true (and logs at PureMeditate) when they happen inside the
        // ftue_v4 pure-meditation session so the caller skips the v3 / legacy tracking.
        public static bool TryTrackMeditationSessionInteraction(string stepName,
            Dictionary<string, object> extra = null)
        {
            if (!IsCurrentModule<Action_PureMeditation>()) return false;
            TrackInteraction(FtueV4SubState.PureMeditate, stepName, extra);
            return true;
        }

        // Session end of the pure meditation (called right before the module completes).
        // end_reason: "completed" (timer ran out in foreground) / "background_completed" (native
        // background timer ran out) / "ended_by_user" (End → confirm).
        public static void TrackPureMeditationEnd(string endReason, float elapsedSeconds, float durationSeconds)
        {
            if (!IsCurrentModule<Action_PureMeditation>()) return;
            TrackStep(FtueV4SubState.FinishMeditate, new Dictionary<string, object>
            {
                { "end_reason", endReason },
                { "elapsed",    UnityEngine.Mathf.RoundToInt(elapsedSeconds) },
                { "duration",   UnityEngine.Mathf.RoundToInt(durationSeconds) },
            });
        }

        // Bridge for the decorate tutorial (TutorialPopup), which still drives the legacy
        // TutorialSubState. Called from TutorialStepAnalytics' free-tutorial methods. Returns true
        // when ftue_v4 is active so the caller never logs the legacy index:
        //   • in the inventory module, HomePanel1..ToHome log as 12..26 (keeping any literal
        //     step_name / content); later legacy steps (HomePanel2…Done) have no v4 equivalent and
        //     are swallowed;
        //   • outside it (e.g. TutorialObject taps during the pure meditation, where TutorialSubState
        //     is still HomePanel1) nothing is logged — those would be bogus step_index=0 events.
        public static bool TryTrackInventoryStep(TutorialSubState step, string literalStepName,
            Dictionary<string, object> extra)
        {
            if (!IsActive) return false;
            if (!IsCurrentModule<Action_InventoryTutorial>()) return true;
            if (step > TutorialSubState.ToHome) return true;

            var v4 = (FtueV4SubState)((int)step + InventoryOffset);
            if (literalStepName == null)
                TrackStep(v4, extra);
            else
                TrackInteraction(v4, literalStepName, extra);
            return true;
        }

        private static void Log(FtueV4SubState step, string stepName, Dictionary<string, object> extra)
        {
            var payload = new Dictionary<string, object>
            {
                { "ftue_version", AppConfig.FtueVersion },
                { "step_index",   (int)step },
                { "step_name",    stepName },
            };
            if (extra != null)
                foreach (var kv in extra) payload[kv.Key] = kv.Value;

#if UNITY_EDITOR
            // Editor-only trace so the ftue_v4 step events can be eyeballed in the Console before
            // trusting the dashboard. Compiled out of device builds.
            var trace = new System.Text.StringBuilder();
            foreach (var kv in payload) trace.Append($" {kv.Key}={kv.Value}");
            LogManager.Log($"[FtueV4] tutorial_question_step ({step}):{trace}");
#endif

            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.TutorialQuestionStep, payload);
        }
    }
}
