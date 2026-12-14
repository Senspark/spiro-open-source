using UnityEngine;
using System;
using Spiro.Shared;

namespace Spiro.Tutorial.NewFlow.Actions
{
    [CreateAssetMenu(fileName = "Action_PureMeditation", menuName = "Tutorial/New Flow/Actions/Pure Meditation")]
    public class Action_PureMeditation : TutorialModuleActionSO
    {
        // Static variable to allow other popups (like QuestionFTUEPopup) to pass dynamic durations.
        // Set to -1f for default behavior.
        public static float OverrideDurationMinutes = -1f;

        public override void Execute(Action onComplete)
        {
            // The user wants pure meditation here, NO tutorial popups.
            // If the app was restarted, we are in HomeScene, so we must auto-resume to MeditateScene.
            bool inMeditateScene = ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene == "MeditateScene";
            
            if (!inMeditateScene)
            {
                GameNavigationService.Instance?.ShowMeditationScreenForTutorialV2(overrideTime: OverrideDurationMinutes);
            }
            
            // Set step index to 4 to signal MeditateController that the "intro" is finished 
            // so it can auto-start the timer if configured to do so.
            TutorialPlaySessionPopup.CurrentStepIndex = 4;
            
            // ftue_v4 step 7. `minutes` = the session length just applied (override or the resumed one).
            FtueV4StepAnalytics.TrackModuleStart(FtueV4SubState.PureMeditate, new System.Collections.Generic.Dictionary<string, object>
            {
                { "mode",    GameModeManager.Instance?.UserIntent.ToString() ?? "unknown" },
                { "minutes", MeditationManager.Instance != null ? MeditationManager.Instance.meditateTime : OverrideDurationMinutes },
            });

            // Reset the static duration so it doesn't leak to future sessions
            OverrideDurationMinutes = -1f;
        }
    }
}
