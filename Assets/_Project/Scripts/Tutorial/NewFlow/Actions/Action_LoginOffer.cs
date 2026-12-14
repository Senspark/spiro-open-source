using UnityEngine;
using System;
using Spiro.Shared;

namespace Spiro.Tutorial.NewFlow.Actions
{
    [CreateAssetMenu(fileName = "Action_LoginOffer", menuName = "Tutorial/New Flow/Actions/Login Offer")]
    public class Action_LoginOffer : TutorialModuleActionSO
    {
        public override void Execute(Action onComplete)
        {
            if (PopupManager.Instance != null)
            {
                FtueV4StepAnalytics.TrackModuleStart(FtueV4SubState.LoginPrompt); // ftue_v4 step 27
                PopupManager.Instance.ShowConfirmationPopup(
                    title: "keep_your_progress",
                    message: "login_keep_progress_safe",
                    confirmText: "login",
                    cancelText: "not_now",
                    onConfirm: () => {
                        FtueV4StepAnalytics.TrackInteraction(FtueV4SubState.LoginPrompt, FtueV3Interaction.Login);
                        TutorialSystem.IsPendingLogin = true;
                        TutorialSystem.Instance.CompleteCurrentModule();
                        PopupManager.Instance?.ShowChooseLogin(
                            onAccountChosen: () => {
                                TutorialSystem.IsPendingLogin = false;
                                FtueV4StepAnalytics.TrackChooseLoginChoice(FtueV3Interaction.Account);
                            },
                            onGuestChosen: () => {
                                TutorialSystem.IsPendingLogin = false;
                                FtueV4StepAnalytics.TrackChooseLoginChoice(FtueV3Interaction.Guest);
                            },
                            source: "ftue_keep_progress",
                            showCloseButton: false,
                            onClose: () => {
                                TutorialSystem.IsPendingLogin = false;
                                FtueV4StepAnalytics.TrackChooseLoginChoice(FtueV3Interaction.CloseLogin);
                            },
                            // The user is already a guest here (auto-guest at boot), so "Play as Guest"
                            // must just dismiss the popup. Re-running guest login would ClearData and
                            // SeedDefaultsAndPush, wiping the streak = 1 set by MarkFlowCompleted.
                            performGuestLogin: false
                        );
                        FtueV4StepAnalytics.TrackChooseLoginShown(pendingLogin: false); // ftue_v4 step 28
                    },
                    onCancel: () => {
                        FtueV4StepAnalytics.TrackInteraction(FtueV4SubState.LoginPrompt, FtueV3Interaction.NotNow);
                        FtueV4StepAnalytics.TrackDone(); // NotNow ends ftue_v4 without a ChooseLogin step
                        TutorialSystem.IsPendingLogin = false;
                        TutorialSystem.Instance.CompleteCurrentModule();
                    },
                    source: "ftue_login_offer"
                );
            }
            else
            {
                TutorialSystem.IsPendingLogin = false;
                onComplete?.Invoke();
            }
        }
    }
}
