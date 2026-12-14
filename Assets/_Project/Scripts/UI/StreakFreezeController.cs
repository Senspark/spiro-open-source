using DG.Tweening;
using Spine.Unity;
using Spiro.Shared;
using UnityEngine;
using Utilities;
using UnityEngine.UI;

public class StreakFreezeController : MonoBehaviour
{
    [SerializeField] private StreakPopupController streakPopupController;
    [SerializeField] private SkeletonGraphic skeleton;
    [SerializeField] private RectTransform flame;
    [SerializeField] private RectTransform startPos;
    [SerializeField] private RectTransform endPos;
    [SerializeField] private Button continueBtn;

    [SerializeField] private float moveDuration = 0.5f;

    private void OnEnable()
    {
        // Reset interactable so the user can dismiss again next time the popup opens.
        continueBtn.interactable = true;

        // Place the flame at its start position.
        flame.localPosition = startPos.localPosition;

        // Idle loop until the user continues.
        skeleton.AnimationState.SetAnimation(0, "01-Idle", true);
    }
    
    public void ShowFreezePopup()
    {
        // Hide any meditation-flow popups that may still be open behind the daily reward popup.
        if (PopupManager.Instance != null)
        {
            PopupManager.Instance.HideSportPopup();
            PopupManager.Instance.HideManualPopup();
            PopupManager.Instance.HideMusicPopup();
            PopupManager.Instance.HideEffect();
        }

        // Dismiss any DropPopup toast still on screen. The session-end path already emits this once
        // (MeditateController.IncrementMeditateDoneCount), but a toast can still be triggered after
        // that — the reward flow awaits the calorie query before getting here — so it would otherwise
        // linger on top of this popup.
        EventManager.Instance.Emit(EventKey.HidePopupFull);

        gameObject.SetActive(true);
    }

    public void OnContinueBtnClicked()
    {
        VibrationHelper.Vibrate();

        // Prevent spam-clicking while the dismiss animation plays.
        continueBtn.interactable = false;

        // Play the freeze & burn once, then loop the burn. Buzz for the freeze & burn beat.
        skeleton.AnimationState.SetAnimation(0, "02-Freeze_&_Burn", false);
        VibrationHelper.VibrateForSeconds(2f);
        var burn = skeleton.AnimationState.AddAnimation(0, "03-Burn", true, 0f);

        // When the burn loop starts, fly the flame up to the end position, then hand off to the
        // streak popup and hide this one.
        burn.Start += _ =>
        {
            flame.DOLocalMove(endPos.localPosition, moveDuration)
                .OnComplete(() =>
                {
                    // Flame is already lit from this popup's animation — skip Ignited, Idle loop only.
                    if (streakPopupController) streakPopupController.ShowStreakPopup(playIgnite: false);
                    gameObject.SetActive(false);
                });
        };
    }
}