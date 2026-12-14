using Spine.Unity;
using UnityEngine;
using TMPro;
using Spiro.Localization;
using Spiro.Shared;
using Spiro.Meditation;
using Utilities;
using UnityEngine.UI;
using DG.Tweening;

public class StreakRecoveryController : MonoBehaviour
{
    [SerializeField] private StreakPopupController streakPopupController;
    [SerializeField] private RewardPopupController rewardPopup;
    [SerializeField] private SkeletonGraphic skeleton;
    [SerializeField] private Button continueBtn;
    [SerializeField] private TextMeshProUGUI streakCountText;
    [SerializeField] private TextMeshProUGUI timeRemainingText;
    [SerializeField] private TextMeshProUGUI progressText;
    [SerializeField] private TextMeshProUGUI recoverYourText;
    [SerializeField] private TextMeshProUGUI maxTimeText;
    [SerializeField] private TextMeshProUGUI quoteText;
    [SerializeField] private Slider progressSlider;

    private bool _isSuccess;
    private float _previousAccumulated;
    private float _currentAccumulated;
    private int _displayStreak;

    private void Awake()
    {
        if (continueBtn != null)
        {
            continueBtn.onClick.RemoveAllListeners();
            continueBtn.onClick.AddListener(OnContinueBtnClicked);
        }
    }

    private void OnEnable()
    {
        // Reset interactable so the user can dismiss again next time the popup opens.
        if (continueBtn != null) continueBtn.interactable = true;

        // Static texts
        if (recoverYourText != null)
        {
            var loc = recoverYourText.GetComponent<LocalizedText>();
            if (loc != null) loc.SetText("streak_recovery_recover_your", TextCaseOption.UpperFirst);
            else recoverYourText.text = LocalizationService.Resolve("streak_recovery_recover_your", TextCaseOption.UpperFirst) ?? "Recover your";
        }

        if (maxTimeText != null)
        {
            var loc = maxTimeText.GetComponent<LocalizedText>();
            if (loc != null) loc.SetText("streak_recovery_max_time");
            else maxTimeText.text = LocalizationService.Resolve("streak_recovery_max_time") ?? "/ 30 mins";
        }

        // Quote text (switches based on state)
        if (quoteText != null)
        {
            var loc = quoteText.GetComponent<LocalizedText>();
            if (loc != null) loc.SetText("streak_recovery_quote_progress", TextCaseOption.UpperFirst);
            else quoteText.text = LocalizationService.Resolve("streak_recovery_quote_progress", TextCaseOption.UpperFirst);
        }

        // Update streak count text using the frozen display value
        if (streakCountText != null)
        {
            var loc = streakCountText.GetComponent<LocalizedText>();
            if (loc != null) loc.SetText("streak_recovery_streak_count", _displayStreak);
            else streakCountText.text = LocalizationService.Format("streak_recovery_streak_count", _displayStreak);
        }

        if (timeRemainingText != null)
        {
            timeRemainingText.gameObject.SetActive(true);
            var timeLeft = StreakManager.Instance != null 
                ? StreakManager.Instance.GetRecoveryTimeLeft() 
                : System.TimeSpan.FromDays(7);
            
            var loc = timeRemainingText.GetComponent<LocalizedText>();
            if (loc != null) loc.SetText("streak_recovery_time_remaining_days", TextCaseOption.UpperFirst, timeLeft.Days, timeLeft.Hours);
            else timeRemainingText.text = LocalizationService.Format("streak_recovery_time_remaining_days", TextCaseOption.UpperFirst, new object[] { timeLeft.Days, timeLeft.Hours });
        }

        if (progressText != null || progressSlider != null)
        {
            float targetSecs = Spiro.Meditation.StreakManager.RecoveryTargetSeconds;
            int startMins = UnityEngine.Mathf.FloorToInt(_previousAccumulated / 60f);
            int targetMins = UnityEngine.Mathf.FloorToInt(_currentAccumulated / 60f);
            
            if (progressText != null)
            {
                progressText.text = startMins.ToString();
                DG.Tweening.DOTween.To(() => startMins, x => 
                {
                    if (progressText != null) progressText.text = x.ToString();
                }, targetMins, 1.0f).SetEase(DG.Tweening.Ease.OutQuad);
            }

            if (progressSlider != null)
            {
                // Run the slider in whole minutes (0..30) using the same values as progressText, so
                // the fill and the number stay in lock-step. Max is the target in minutes (1800s → 30).
                progressSlider.maxValue = targetSecs / 60f;

                // A value of exactly 1 minute fills to 2 so the first minute is clearly visible on the
                // bar; 0 and any value above 1 map straight through. Applied to both ends so the
                // animation starts from the same mapped position it previously settled on.
                int sliderStart  = startMins  == 1 ? 2 : startMins;
                int sliderTarget = targetMins == 1 ? 2 : targetMins;

                // Set initial state to previous value
                progressSlider.value = sliderStart;

                // Animate slider from previous to current
                progressSlider.DOValue(sliderTarget, 1.0f).SetEase(Ease.OutQuad);
            }
        }

        // Set default animation to Recovery
        if (skeleton != null)
            skeleton.AnimationState.SetAnimation(0, "04-Recovery", true);

        // If this is a success state, clear the recovery window from the backend now that the UI has grabbed all the data it needs.
        if (_isSuccess)
        {
            if (continueBtn != null) continueBtn.gameObject.SetActive(false);
            
            // Wait for the progress slider animation (1.0f) to finish, then automatically trigger the continue flow
            DOVirtual.DelayedCall(1.0f, () => 
            {
                if (this != null && gameObject.activeInHierarchy)
                {
                    OnContinueBtnClicked();
                }
            });

            Spiro.Meditation.StreakManager.Instance?.ClearRecoveryWindow();
        }
        else
        {
            if (continueBtn != null) continueBtn.gameObject.SetActive(true);
        }
    }
    
    public void ShowRecoveryPopup(bool isSuccess, float previousAccumulated, float currentAccumulated, int displayStreak = 0)
    {
        _isSuccess = isSuccess;
        _previousAccumulated = previousAccumulated;
        _currentAccumulated = currentAccumulated;
        _displayStreak = displayStreak;
        // Hide any meditation-flow popups that may still be open behind the daily reward popup.
        if (PopupManager.Instance != null)
        {
            PopupManager.Instance.HideSportPopup();
            PopupManager.Instance.HideManualPopup();
            PopupManager.Instance.HideMusicPopup();
            PopupManager.Instance.HideEffect();
        }

        // Dismiss any DropPopup toast still on screen.
        EventManager.Instance.Emit(EventKey.HidePopupFull);

        gameObject.SetActive(true);
    }



    public void OnContinueBtnClicked()
    {
        VibrationHelper.Vibrate();

        // Prevent spam-clicking while the dismiss animation plays.
        if (continueBtn != null) continueBtn.interactable = false;

        if (!_isSuccess)
        {
            // If just progressing (not yet full), clicking Continue goes straight to Home.
            // Hide this popup and the reward popup completely.
            if (rewardPopup != null) rewardPopup.HideAll();
            else gameObject.SetActive(false);
            
            // Return to Home screen
            Spiro.Home.HomeSceneManager.RequestReopenChooseModeOnReturn();
            EventManager.Instance.Emit(EventKey.ExitGame);
            return;
        }

        // Animation sequence requested for SUCCESS: 05-Ignited -> 03-Burn (loop)
        if (skeleton != null)
        {
            // Wait 1 second while keeping the Recovery animation playing
            DOVirtual.DelayedCall(1.0f, () =>
            {
                if (this == null || skeleton == null) return;

                var ignitedTrack = skeleton.AnimationState.SetAnimation(0, "05-Ignited", false);
                ignitedTrack.MixDuration = 1.0f; // Ép thẳng thời gian blend là 1 giây!
                var burn = skeleton.AnimationState.AddAnimation(0, "03-Burn", true, 0f);

                // Wait 0.5s after the burn loop starts, then hand off
                burn.Start += _ =>
                {
                    DOVirtual.DelayedCall(0.5f, () =>
                    {
                        if (streakPopupController) streakPopupController.ShowStreakPopup(playIgnite: false);
                        gameObject.SetActive(false);
                    });
                };
            });
        }
        else
        {
            if (streakPopupController) streakPopupController.ShowStreakPopup(playIgnite: false);
            gameObject.SetActive(false);
        }
    }
}
