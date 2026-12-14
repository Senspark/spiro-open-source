using UnityEngine;
using System;
using Spiro.Shared;

namespace Spiro.Tutorial.NewFlow.Actions
{
    [CreateAssetMenu(fileName = "Action_ShowOffer", menuName = "Tutorial/New Flow/Actions/Show Offer")]
    public class Action_ShowOffer : TutorialModuleActionSO
    {
        public override void Execute(Action onComplete)
        {
            if (PopupManager.Instance != null)
            {
                NewTutorialManager.IsOfferShown = true; // Keep old flag behavior if needed
                PopupManager.Instance.Show(PopupManager.OfferPremium, "ftue_offer");
                FtueV4StepAnalytics.TrackModuleStart(FtueV4SubState.Offer); // ftue_v4 step 9
            }
            else
            {
                onComplete?.Invoke();
            }
        }
    }
}
