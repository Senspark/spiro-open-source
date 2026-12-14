using UnityEngine;
using System;
using Spiro.Shared;
using Cysharp.Threading.Tasks;

namespace Spiro.Tutorial.NewFlow.Actions
{
    [CreateAssetMenu(fileName = "Action_Notification", menuName = "Tutorial/New Flow/Actions/Notification")]
    public class Action_Notification : TutorialModuleActionSO
    {
        public override void Execute(Action onComplete)
        {
            if (PopupManager.Instance != null)
            {
                FtueV4StepAnalytics.TrackModuleStart(FtueV4SubState.NotificationPermission); // ftue_v4 step 11
                PopupManager.Instance.ShowConfirmationPopup(
                    title: "keep_your_streak",
                    message: "allow_notifications_remind_next_session",
                    confirmText: "turn_on",
                    cancelText: "not_now",
                    onConfirm: async () => {
                        FtueV4StepAnalytics.TrackInteraction(FtueV4SubState.NotificationPermission, FtueV3Interaction.TurnOn);
                        PopupManager.Instance?.Hide(PopupManager.ConfirmationPopup);
                        bool granted = false;
                        if (Spiro.Notification.NotificationManager.Instance != null)
                        {
                            granted = await Spiro.Notification.NotificationManager.Instance.RequestPermissionAsync();
                        }
                        await UniTask.SwitchToMainThread();
                        // ftue_v4-only: the OS answer to the permission dialog that TurnOn opened.
                        FtueV4StepAnalytics.TrackInteraction(FtueV4SubState.NotificationPermission, FtueV4Interaction.PermissionResult,
                            new System.Collections.Generic.Dictionary<string, object> { { "granted", granted } });
                        
                        // We use TutorialSystem to complete, but since we have onComplete directly here, we could use it too.
                        // However, to keep it consistent, we'll tell the system we are done.
                        TutorialSystem.Instance.CompleteCurrentModule();
                    },
                    onCancel: () => {
                        FtueV4StepAnalytics.TrackInteraction(FtueV4SubState.NotificationPermission, FtueV3Interaction.NotNow);
                        TutorialSystem.Instance.CompleteCurrentModule();
                    },
                    source: "ftue_notif_permission"
                );
            }
            else
            {
                onComplete?.Invoke();
            }
        }
    }
}
