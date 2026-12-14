using UnityEngine;
using System;
using Spiro.Shared;

namespace Spiro.Tutorial.NewFlow.Actions
{
    [CreateAssetMenu(fileName = "Action_PlaySessionPremium", menuName = "Tutorial/New Flow/Actions/Play Session Premium")]
    public class Action_PlaySessionPremium : TutorialModuleActionSO
    {
        public override void Execute(Action onComplete)
        {
            // For LegacyFTUE, this module corresponds to Module BCD which requires the tutorial popups.
            // Note: QuestionFTUE does not use this action, so this does not affect QuestionFTUE.
            if (PopupManager.Instance != null)
            {
                TutorialPlaySessionPopup.CurrentStepIndex = 0;
                PopupManager.Instance.Show(PopupManager.TutorialPlaySession, "ftue_premium_session");
            }
            else
            {
                LogManager.LogError("[Action_PlaySessionPremium] PopupManager is null. Auto-completing.");
                onComplete?.Invoke();
            }
        }
    }
}
