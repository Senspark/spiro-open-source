using Spiro.Localization;
using Spiro.Meditation;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Spiro.Quest
{
    /// <summary>
    /// Displays the "Main Your Streak" widget at the top of the Daily Quests section in QuestScene.
    /// Reads live state from <see cref="StreakManager"/> ("meditation") and <see cref="PlaytimeSaveData"/>
    /// without modifying StreakManager or granting Quest Points.
    /// </summary>
    public class QuestStreakWidget : MonoBehaviour
    {
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private LocalizedText titleLocalized;
        [SerializeField] private TMP_Text descText;
        [SerializeField] private LocalizedText descLocalized;
        [SerializeField] private TMP_Text ctaText;
        [SerializeField] private LocalizedText ctaLocalized;
        [SerializeField] private TMP_Text rewardText;
        [SerializeField] private TMP_Text progressText;
        [SerializeField] private Image progressRingFill;

        private void OnEnable()
        {
            LocalizationService.OnLanguageChanged += Refresh;
            Refresh();
        }

        private void OnDisable()
        {
            LocalizationService.OnLanguageChanged -= Refresh;
        }

        public void Refresh()
        {
            var streakData = StreakManager.Instance?.GetStreak("meditation");
            var playtimeData = SaveManager.Get<PlaytimeSaveData>();
            float dailyMinutes = playtimeData != null ? playtimeData.dailyPlaytime : 0f;

            bool isStreakAchieved = (streakData != null && (streakData.alreadyIncreaseToday || streakData.alreadyClaimedToday))
                                 || (MeditationManager.Instance != null && (MeditationManager.Instance.alreadyIncreaseToday || MeditationManager.Instance.alreadyClaimedToday));

            bool completedToday = isStreakAchieved || dailyMinutes >= 5f;
            int currentMinutes = completedToday ? 5 : Mathf.Clamp(Mathf.FloorToInt(dailyMinutes), 0, 5);

            if (titleLocalized != null)
            {
                titleLocalized.SetText("quest_streak_title", TextCaseOption.UpperFirst);
            }
            else if (titleText != null)
            {
                LocalizationService.ApplyFont(titleText);
                titleText.text = LocalizationService.Resolve("quest_streak_title", TextCaseOption.UpperFirst) ?? "Main Your Streak";
            }

            if (descLocalized != null)
            {
                descLocalized.SetText("quest_streak_desc", TextCaseOption.UpperFirst);
            }
            else if (descText != null)
            {
                LocalizationService.ApplyFont(descText);
                descText.text = LocalizationService.Resolve("quest_streak_desc", TextCaseOption.UpperFirst) ?? "Play at least 5 minutes in a day to keep your Streak";
            }

            if (ctaLocalized != null)
            {
                ctaLocalized.SetText("quest_streak_cta", TextCaseOption.UpperFirst);
            }
            else if (ctaText != null)
            {
                LocalizationService.ApplyFont(ctaText);
                ctaText.text = LocalizationService.Resolve("quest_streak_cta", TextCaseOption.UpperFirst) ?? "Complete to get +1 Streak";
            }

            if (rewardText != null)
            {
                LocalizationService.ApplyFont(rewardText);
                string streakLabel = LocalizationService.Resolve("streak", TextCaseOption.UpperFirst) ?? "Streak";
                rewardText.text = $"+1\n{streakLabel}";
            }

            if (progressRingFill != null)
            {
                progressRingFill.fillAmount = completedToday ? 1f : Mathf.Clamp01(dailyMinutes / 5f);
            }

            if (progressText != null)
            {
                LocalizationService.ApplyFont(progressText);
                string minLabel = LocalizationService.Resolve("min", TextCaseOption.UpperFirst) ?? "min";
                progressText.text = $"<size=28><color=#F8D86C><b>{currentMinutes} / 5</b></color></size>\n<size=20><color=#FFFFFF>{minLabel}</color></size>";
            }
        }
    }
}
