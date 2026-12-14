using UnityEngine;
using System;
using Spiro.Shared;

namespace Spiro.Tutorial.NewFlow.Actions
{
    [CreateAssetMenu(fileName = "Action_InventoryTutorial", menuName = "Tutorial/New Flow/Actions/Inventory Tutorial")]
    public class Action_InventoryTutorial : TutorialModuleActionSO
    {
        [Tooltip("Nếu true: Dừng ở bước ToHome (dùng cho LegacyFTUE). Nếu false: Chạy hết toàn bộ tutorial V1 (dùng cho QuestionFTUE).")]
        public bool stopAtToHome = true;

        public override void Execute(Action onComplete)
        {
            // If the user already bought premium in the OfferPremiumPopup, the inventory TutorialPopup
            // is redundant (the premium tank was granted directly) and TutorialMainState/SubState were
            // already marked Done there. Showing the popup now would hit its "missing panel for Done"
            // auto-complete branch, which hides the popup WITHOUT advancing the new flow — stalling the
            // tutorial so the login ConfirmationPopup (LoginOffer) never runs. Skip it and complete the
            // module directly so the flow always reaches the login step at the end.
            if (NewTutorialManager.BoughtPremiumInOffer
                || (UserService.Instance != null && UserService.Instance.TutorialSubState == TutorialSubState.Done))
            {
                TutorialSystem.Instance.CompleteCurrentModule();
                return;
            }

            if (PopupManager.Instance != null)
            {
                PopupManager.Instance.Show(PopupManager.Tutorial, "ftue_inventory");
            }
            else
            {
                onComplete?.Invoke();
            }
        }
    }
}
