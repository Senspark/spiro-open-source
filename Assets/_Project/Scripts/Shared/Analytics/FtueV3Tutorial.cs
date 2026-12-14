using System.Collections.Generic;

namespace Spiro.Shared
{
    // ──────────────────────────────────────────────────────────────────────────────────────────
    // FTUE v3 tutorial step taxonomy (analytics)
    //
    // Same design as the premium TutorialV2SubState + TutorialStepAnalytics flow: the ENUM ORDINAL
    // IS the wire `step_index`, and `step_name` is either
    //   • a step-advance  → the enum member's name (FtueV3SubState.<X>.ToString()), or
    //   • an interaction   → a literal string from FtueV3Interaction, logged while the user is still
    //                         sitting on the current substate (so it borrows that substate's index).
    // That is why several `step_name`s share one `step_index`: the advance moves the substate, the
    // interactions fire against whatever substate is live without moving it.
    //
    // ⚠ Declaration order is the analytics contract. `step_index` is read as `(int)substate`, so
    //   NEVER reorder or insert members in the middle — historical v3 data would misalign. New steps
    //   go at the end (or get an explicit `= N`).
    //
    // ⚠ Versioning: when onboarding changes to ftue_v4, add a NEW enum (FtueV4SubState) in its own
    //   file instead of editing this one, so the ftue_v3 index meanings stay frozen. `ftue_version`
    //   (= AppConfig.FtueVersion, "ftue_v3") is stamped on every event to separate the funnels.
    // ──────────────────────────────────────────────────────────────────────────────────────────
    public enum FtueV3SubState
    {
        // ── Premium (first-premium) meditation ──────────────────────────────────────────────────
        Introduce              = 0,  // intro dialogue. extra: content. interaction: SkipTutorial
        ToPremiumMediate       = 1,  // premium session running. extra: minutes. interaction: MeditateJustWatch
        EndSession             = 2,  // end-of-session dialogue. extra: content

        // ── Home → first guided meditation ──────────────────────────────────────────────────────
        HomePanel              = 3,  // home intro dialogue. extra: content. interaction: SkipTutorial
        ToPlay                 = 4,
        MeditatePanel          = 5,  // meditation screen intro. extra: content
        ToMeditate             = 6,
        ToWaitFinish           = 7,  // session starting (auto-entered)
        ToFinishMeditate       = 8,  // (inferred) in-session stage; all ChooseMode*/JustWatch/EndSession* interactions
        RewardPanel            = 9,  // reward dialogue. extra: content

        // ── Offer / subscription / notification prompts ─────────────────────────────────────────
        Offer                  = 10, // (inferred) premium offer popup. interactions: CloseOffer/BuyOffer/MoreBenefits
        Subscription           = 11, // (inferred) subscription popup. interactions: TermOfUse/PrivacyPolicy/BuyOffer/BackPremium
        NotificationPermission = 12, // (inferred) notification permission prompt. interactions: NotNow/TurnOn

        // ── Decorate (fish tank) tutorial ───────────────────────────────────────────────────────
        HomePanel1             = 13, // home intro dialogue (2nd). extra: content. interaction: SkipTutorialHomePanel1
        ToInventory            = 14,
        InventoryPanel1        = 15, // inventory intro dialogue. extra: content
        ToFishTankSelect       = 16,
        ToDecorate             = 17,
        ToManage1              = 18,
        ToSelectLandscape      = 19,
        ToDropLandscape        = 20,
        ToChoosePedestal       = 21,
        ToManage2              = 22,
        ToSelectFishTab        = 23,
        ToSelectFish           = 24,
        ToDropFish             = 25,
        ToBack                 = 26,
        ToHome                 = 27,

        // ── Account / login ─────────────────────────────────────────────────────────────────────
        LoginPrompt            = 28, // (inferred) login prompt. interactions: NotNow/Login
        ChooseLogin            = 29, // (inferred) login choice popup. interactions: CloseLogin/Account/Guest

        Done                   = 30, // terminal — ftue_v3 complete
    }

    // Literal `step_name` values for interactions that are NOT a step-advance. They are logged with
    // the live FtueV3SubState as `step_index` (the substate does not move), so analysts must filter
    // on `step_name` to tell them apart from the enum-name advance events. Names repeat across stages
    // (e.g. SkipTutorial at index 0 and 3, MeditateJustWatch at 1 and 8, NotNow at 12 and 28) — the
    // step_index is what distinguishes where it happened.
    public static class FtueV3Interaction
    {
        // Introduce (0) / HomePanel (3)
        public const string SkipTutorial           = "SkipTutorial";
        // ToPremiumMediate (1) / ToFinishMeditate (8)
        public const string MeditateJustWatch      = "MeditateJustWatch";

        // ToFinishMeditate (8) — ChooseMode popup + end-session controls
        public const string ChooseModePause        = "ChooseModePause";
        public const string ChooseModeResume       = "ChooseModeResume";
        public const string ChooseModeCalm         = "ChooseModeCalm";
        public const string ChooseModeFocus        = "ChooseModeFocus";
        public const string ChooseModeSleep        = "ChooseModeSleep";
        public const string ChooseModeEnd          = "ChooseModeEnd";
        public const string EndSessionCancel       = "EndSessionCancel";
        public const string EndSessionEnd          = "EndSessionEnd";
        public const string ChooseModeMinutePicker = "ChooseModeMinutePicker"; // extra: minutes

        // Offer (10)
        public const string CloseOffer             = "CloseOffer";
        public const string BuyOffer               = "BuyOffer";                // also Subscription (11)
        public const string MoreBenefits           = "MoreBenefits";

        // Subscription (11)
        public const string TermOfUse              = "TermOfUse";
        public const string PrivacyPolicy          = "PrivacyPolicy";
        public const string BackPremium            = "BackPremium";

        // NotificationPermission (12) / LoginPrompt (28)
        public const string NotNow                 = "NotNow";
        public const string TurnOn                 = "TurnOn";

        // HomePanel1 (13)
        public const string SkipTutorialHomePanel1 = "SkipTutorialHomePanel1";

        // LoginPrompt (28)
        public const string Login                  = "Login";

        // ChooseLogin (29)
        public const string CloseLogin             = "CloseLogin";
        public const string Account                = "Account";
        public const string Guest                  = "Guest";
    }

    // Fires an ftue_v3 step on the shared `tutorial_legacy_step` event. Mirrors TutorialStepAnalytics for the legacy
    // flow: `step_index` is `(int)step`, `step_name` is a literal (an FtueV3Interaction constant for a
    // non-advance interaction, or the FtueV3SubState name for a step-advance). No-op when tutorials are
    // skipped. `extra` carries optional per-fire fields (e.g. minutes / content); avoid the reserved
    // step_index / step_name keys.
    public static class FtueV3StepAnalytics
    {
        public static void TrackInteraction(FtueV3SubState step, string stepName,
            Dictionary<string, object> extra = null)
        {
            if (AppConfig.SkipTutorial) return;

            var payload = new Dictionary<string, object>
            {
                { "ftue_version", AppConfig.FtueVersion },
                { "step_index",  (int)step },
                { "step_name",   stepName },
            };
            if (extra != null)
                foreach (var kv in extra) payload[kv.Key] = kv.Value;

#if UNITY_EDITOR
            // Editor-only trace so the ftue_v3 step events can be eyeballed in the Console before
            // trusting the dashboard. Compiled out of device builds.
            var trace = new System.Text.StringBuilder();
            foreach (var kv in payload) trace.Append($" {kv.Key}={kv.Value}");
            LogManager.Log($"[FtueV3] tutorial_legacy_step ({step}):{trace}");
#endif

            // ftue_v3 shares the single tutorial_legacy_step event with the old flow (step_name /
            // step_index distinguish them). See AppEvent.ToEventName.
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.TutorialLegacyStep, payload);
        }

        // Meditation-session taps (ChooseMode popup, pause/resume/end, minute picker) are shared by the
        // legacy tutorial and normal play. During the ftue_v3 premium session (GamePlayIsTutorialV2)
        // they belong to the Module BCD session = step_index 8 (ToFinishMeditate), so log that ftue_v3
        // index and SKIP the legacy substate read (Branch); otherwise fall through to the legacy
        // TutorialStepAnalytics.TrackInteraction (which itself no-ops outside the old tutorial).
        // `legacyStepName` covers the one case whose legacy name differs from its ftue_v3 name — the
        // pause button, "MeditatePlaySound" (legacy) vs "ChooseModePause" (ftue_v3).
        public static void TrackMeditationSessionInteraction(string stepName,
            Dictionary<string, object> extra = null, string legacyStepName = null)
        {
            // ftue_v4 pure-meditation session → FtueV4SubState.PureMeditate (7), same step_name.
            if (FtueV4StepAnalytics.TryTrackMeditationSessionInteraction(stepName, extra)) return;

            var nav = GameNavigationService.Instance;
            if (nav != null && nav.GamePlayIsTutorialV2)
                TrackInteraction(FtueV3SubState.ToFinishMeditate, stepName, extra);
            else
                TutorialStepAnalytics.TrackInteraction(legacyStepName ?? stepName, extra);
        }
    }
}