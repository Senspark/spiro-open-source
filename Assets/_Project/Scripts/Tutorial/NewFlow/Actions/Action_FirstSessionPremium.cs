using UnityEngine;
using System;
using Spiro.Shared;

namespace Spiro.Tutorial.NewFlow.Actions
{
    [CreateAssetMenu(fileName = "Action_FirstSessionPremium", menuName = "Tutorial/New Flow/Actions/First Session Premium")]
    public class Action_FirstSessionPremium : TutorialModuleActionSO
    {
        public override void Execute(Action onComplete)
        {
            // Triggers the initial premium meditation session 
            // In the legacy system, this was ModuleA_FirstPremium.
            if (GameNavigationService.Instance != null)
            {
                // This will open MeditateScene, which in turn opens TutorialV2Popup
                GameNavigationService.Instance.ShowMeditationScreenForTutorialV2();
            }
            else
            {
                LogManager.Log("[Action_FirstSessionPremium] GameNavigationService is null. Auto-completing.");
                onComplete?.Invoke();
            }
        }
    }
}
