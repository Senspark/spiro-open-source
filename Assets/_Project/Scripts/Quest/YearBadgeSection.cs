using Spiro.Localization;
using TMPro;
using UnityEngine;

namespace Spiro.Quest
{
    /// <summary>
    /// Component quản lý một section năm trong MonthlyBadgeScene (chứa tiêu đề năm và lưới 12 tháng).
    /// </summary>
    public class YearBadgeSection : MonoBehaviour
    {
        [SerializeField] private TMP_Text yearTitleText;
        [SerializeField] private Transform gridContainer;

        private int _year;

        public TMP_Text YearTitleText
        {
            get => yearTitleText;
            set => yearTitleText = value;
        }

        public Transform GridContainer
        {
            get => gridContainer;
            set => gridContainer = value;
        }

        public void SetYear(int year)
        {
            _year = year;
            UpdateTitleText();
        }

        public void UpdateTitleText()
        {
            if (yearTitleText == null) return;
            LocalizationService.ApplyFont(yearTitleText);
            string badgeWord = LocalizationService.Resolve("badge", TextCaseOption.UpperFirst)
                            ?? LocalizationService.Resolve("quest_badge", TextCaseOption.UpperFirst)
                            ?? "Badge";
            yearTitleText.text = $"{badgeWord} {_year}";
        }
    }
}
