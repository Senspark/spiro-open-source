using System.Collections.Generic;

namespace Spiro.Shared
{
    // Fires a `tutorial_legacy_step` analytics event on EVERY tap the user makes during the onboarding
    // tutorial. Each event carries only the step it belongs to (step_index / step_name) — one event
    // per tap. So a 6-line dialogue step (e.g. HomePanel1) produces 6 events, and a single-tap
    // action step produces 1 event.
    //
    // RegisterTap() is called at every point that advances the tutorial:
    //   - TutorialDialogue.OnBtnNextClicked (each dialogue line the user taps through)
    //   - TutorialObject.TryAdvanceTutorial (tapping the highlighted button/toggle)
    //   - PedestalController.EquipButton    (equipping during the pedestal step)
    // At the moment of the tap the tutorial is still on the current step (the advance emit runs
    // after RegisterTap), so the event is correctly attributed to the step being tapped.
    public static class TutorialStepAnalytics
    {
        // <paramref name="content"/> (optional) is the current dialogue/notification text of the step
        // being tapped; when non-null it is added as a `content` field. Only the HomePanel1 dialogue
        // supplies it today (see TutorialDialogue) — other steps pass null and carry no content field.
        public static void RegisterTap(string content = null)
        {
            if (UserService.Instance == null || AppConfig.SkipTutorial) return;
            if (IsFtueV3PlaySession()) return;

            var step = UserService.Instance.TutorialSubState;
            if (step >= TutorialSubState.Done) return;

            var contentExtra = content != null ? new Dictionary<string, object> { { "content", content } } : null;
            // ftue_v4: inventory taps map to 12..26; anything else is swallowed (see FtueV4StepAnalytics).
            if (FtueV4StepAnalytics.TryTrackInventoryStep(step, null, contentExtra)) return;
            if (TryRouteInventoryToFtueV3(step, null, contentExtra)) return;

            var payload = new Dictionary<string, object>
            {
                { "ftue_version", AppConfig.FtueVersion },
                { "step_index",  (int)step },
                { "step_name",   step.ToString() },
            };
            if (content != null)
                payload["content"] = content;

            Dispatch(payload);
        }

        // The terminal Done step, logged once when the free tutorial completes. Unlike RegisterTap it
        // is NOT gated out at Done — Done is exactly what we log here. Mirrors RegisterPremiumStepDone
        // for the V2 flow.
        public static void RegisterStepDone()
        {
            if (UserService.Instance == null || AppConfig.SkipTutorial) return;
            if (IsFtueV3PlaySession()) return;

            var step = UserService.Instance.TutorialSubState;

            // ftue_v3 / ftue_v4 have no inventory-complete step (flow goes ToHome → LoginPrompt), so
            // this is swallowed in the inventory module rather than mapped.
            if (FtueV4StepAnalytics.TryTrackInventoryStep(step, null, null)) return;
            if (TryRouteInventoryToFtueV3(step, null, null)) return;

            Dispatch(new Dictionary<string, object>
            {
                { "ftue_version", AppConfig.FtueVersion },
                { "step_index",  (int)step },
                { "step_name",   step.ToString() },
            });
        }

        // ── Premium tutorial (Tutorial V2 / first-premium) ──────────────────────────────────────

        // Premium (Tutorial V2) analog of RegisterTap: fires a `tutorial_legacy_step` event on every
        // dialogue line the user taps through during the first-premium tutorial. Reads the current
        // substep from UserService.TutorialV2SubState (its own state, independent of the free
        // tutorial's TutorialSubState), exactly like RegisterTap reads TutorialSubState.
        // No-op once past Done or when tutorials are skipped.
        public static void RegisterPremiumTap(Dictionary<string, object> extra = null)
        {
            if (UserService.Instance == null || AppConfig.SkipTutorial) return;

            // ftue_v4 has no first-premium (TutorialV2) tutorial: TutorialV2SubState stays at
            // Introduce for these users, so any premium fire would be a bogus step_index=0.
            if (FtueV4StepAnalytics.IsActive) return;

            var subState = UserService.Instance.TutorialV2SubState;
            if (subState >= TutorialV2SubState.Done) return;

            LogPremiumStep(subState, extra);
        }

        // Variant for a substep entered automatically (no tappable button), e.g. ToWaitFinish when the
        // meditation starts. It is not a user tap. extra carries per-fire fields (e.g. minute).
        public static void RegisterPremiumAutoStep(Dictionary<string, object> extra = null)
        {
            if (UserService.Instance == null || AppConfig.SkipTutorial) return;

            // ftue_v4 has no first-premium (TutorialV2) tutorial: TutorialV2SubState stays at
            // Introduce for these users, so any premium fire would be a bogus step_index=0.
            if (FtueV4StepAnalytics.IsActive) return;

            var subState = UserService.Instance.TutorialV2SubState;
            if (subState >= TutorialV2SubState.Done) return;

            LogPremiumStep(subState, extra);
        }

        // ftue_v3: the premium module (TutorialV2Popup) is only indices 0..2 (Introduce / ToPremiumMediate
        // / EndSession); it has no "Done" step — the flow goes EndSession(2) → login → play session.
        // Logging TutorialV2SubState.Done here emitted a stray step_index=3 "Done" (which also collides
        // with ftue_v3 HomePanel=3), so this is a no-op. V2 completion is still signalled separately by
        // the TutorialFirstPremiumComplete event fired in TutorialV2Popup.
        public static void RegisterPremiumStepDone()
        {
        }

        // Premium (Tutorial V2) analog of TrackInteraction: fires a `tutorial_legacy_step` event with
        // a LITERAL step_name (not a TutorialV2SubState enum name) for a button that isn't a normal
        // step-advance — e.g. the Skip button. step_index is still the live TutorialV2SubState, so it
        // records the substep the user was on. No-op once past Done or when tutorials are skipped.
        // Analysts must filter on step_name to separate these from real step-advance events.
        public static void TrackPremiumInteraction(string stepName, Dictionary<string, object> extra = null)
        {
            if (UserService.Instance == null || AppConfig.SkipTutorial) return;

            // ftue_v4 has no first-premium (TutorialV2) tutorial: TutorialV2SubState stays at
            // Introduce for these users, so any premium fire would be a bogus step_index=0.
            if (FtueV4StepAnalytics.IsActive) return;

            var subState = UserService.Instance.TutorialV2SubState;
            if (subState >= TutorialV2SubState.Done) return;

            var payload = new Dictionary<string, object>
            {
                { "ftue_version", AppConfig.FtueVersion },
                { "step_index",  (int)subState },
                { "step_name",   stepName },
            };
            if (extra != null)
                foreach (var kv in extra) payload[kv.Key] = kv.Value;

            Dispatch(payload);
        }

        private static void LogPremiumStep(TutorialV2SubState subState, Dictionary<string, object> extra)
        {
            var payload = new Dictionary<string, object>
            {
                { "ftue_version", AppConfig.FtueVersion },
                { "step_index",  (int)subState },
                { "step_name",   subState.ToString() },
            };
            if (extra != null)
                foreach (var kv in extra) payload[kv.Key] = kv.Value;

            Dispatch(payload);
        }

        // Fires a tutorial_legacy_step event for a button the user is ALLOWED to tap while the onboarding
        // tutorial is still running (e.g. the meditate-scene sound/track-music buttons and the
        // ChooseMode popup's mode/play/end buttons at step ToWaitFinish). Unlike RegisterTap this is
        // NOT a tutorial-advancing tap. Analysts must filter on step_name (these are literal strings,
        // not TutorialSubState enum names) to separate these from the real step-advance events.
        // No-op once the tutorial is Done.
        public static void TrackInteraction(string stepName, Dictionary<string, object> extra = null)
        {
            if (UserService.Instance == null || AppConfig.SkipTutorial) return;
            if (UserService.Instance.TutorialMainState == TutorialMainState.Done) return;
            if (IsFtueV3PlaySession()) return;

            var step = UserService.Instance.TutorialSubState;
            if (FtueV4StepAnalytics.TryTrackInventoryStep(step, stepName, extra)) return;
            if (TryRouteInventoryToFtueV3(step, stepName, extra)) return;

            var payload = new Dictionary<string, object>
            {
                { "ftue_version", AppConfig.FtueVersion },
                { "step_index",  (int)step },
                { "step_name",   stepName },
            };
            // Optional per-interaction fields (e.g. the picked minutes). Callers own the keys;
            // avoid the reserved step_index/step_name names.
            if (extra != null)
                foreach (var kv in extra) payload[kv.Key] = kv.Value;

            Dispatch(payload);
        }

        // Single dispatch point for every tutorial_legacy_step event. The editor-only trace lets the
        // not-yet-migrated advance events (e.g. TutorialPlaySessionPopup's HomePanel dialogue) be
        // eyeballed in the Console next to the [FtueV3] lines; compiled out of device builds.
        private static void Dispatch(Dictionary<string, object> payload)
        {
#if UNITY_EDITOR
            var trace = new System.Text.StringBuilder();
            foreach (var kv in payload) trace.Append($" {kv.Key}={kv.Value}");
            LogManager.Log($"[LegacyStep] tutorial_legacy_step:{trace}");
#endif
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.TutorialLegacyStep, payload);
        }

        // ftue_v3 bridge: during the inventory module (NewTutorialModule.InventoryTutorial) the legacy
        // free tutorial drives steps HomePanel1..ToHome, which are ftue_v3 indices 13..27
        // (TutorialSubState ordinal + 13). When in that module, fire the ftue_v3 tutorial_step with the
        // mapped index (keeping any literal step_name / content) and return true so the caller skips the
        // legacy event. Steps past ToHome (HomePanel2/Done — auto-skipped for ftue_v3 users) have no
        // ftue_v3 equivalent, so they are swallowed (true, no event).
        // True during the ftue_v3 premium play session (Module BCD / TutorialPlaySessionPopup): the
        // premium intro is Done but GamePlayIsTutorialV2 is still on. Here TutorialSubState is stuck at
        // HomePanel1(0) — so any legacy free-path fire (e.g. TutorialObject's RegisterTap on the
        // Play/Meditate buttons) would log a bogus step_index=0. The real ftue_v3 step events for this
        // phase come from TutorialPlaySessionPopup.TrackFtueStep and TutorialDialogue.ReportLineShown,
        // so the legacy free methods must stay silent.
        private static bool IsFtueV3PlaySession()
        {
            var nav = GameNavigationService.Instance;
            return nav != null && nav.GamePlayIsTutorialV2
                && UserService.Instance != null
                && UserService.Instance.TutorialV2SubState >= TutorialV2SubState.Done;
        }

        private static bool TryRouteInventoryToFtueV3(TutorialSubState step, string literalStepName,
            Dictionary<string, object> extra)
        {
            if (NewTutorialManager.CurrentModule != NewTutorialModule.InventoryTutorial) return false;
            if (step > TutorialSubState.ToHome) return true;

            var v3 = (FtueV3SubState)((int)step + 13);
            FtueV3StepAnalytics.TrackInteraction(v3, literalStepName ?? v3.ToString(), extra);
            return true;
        }
    }
}
