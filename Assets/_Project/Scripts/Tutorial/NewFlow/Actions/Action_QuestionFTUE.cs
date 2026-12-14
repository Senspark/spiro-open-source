using UnityEngine;
using System;
using Spiro.Shared;
using Spiro.Tutorial.NewFlow.UI;

namespace Spiro.Tutorial.NewFlow.Actions
{
    [CreateAssetMenu(fileName = "Action_QuestionFTUE", menuName = "Tutorial/New Flow/Actions/Question FTUE")]
    public class Action_QuestionFTUE : TutorialModuleActionSO
    {
        public override void Execute(Action onComplete)
        {
            if (PopupManager.Instance != null)
            {
                // We assume you have registered the prefab in PopupManager constants
                // string popupName = "QuestionFTUEPopup";
                // Or you can just load it via Resources if it's not in PopupManager yet
                var popupObj = PopupManager.Instance.GetOrLoad("QuestionFTUEPopup");
                if (popupObj != null)
                {
                    var popup = popupObj.GetComponent<QuestionFTUEPopup>();
                    if (popup != null)
                    {
                        popup.ShowWelcomeScreen();
                    }
                    // ftue_v4 step 0 — logged here (not in ShowWelcomeScreen, which also runs from the
                    // popup's Start) so one module run logs one Welcome.
                    FtueV4StepAnalytics.TrackStep(FtueV4SubState.Welcome);
                    PopupManager.Instance.Show("QuestionFTUEPopup", "ftue_questionnaire");
                }
                else
                {
                    LogManager.LogError("[Action_QuestionFTUE] Could not load QuestionFTUEPopup prefab.");
                    onComplete?.Invoke();
                }
            }
            else
            {
                onComplete?.Invoke();
            }
        }
    }
}
