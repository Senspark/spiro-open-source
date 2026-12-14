using System;
using System.Collections.Generic;
using System.Linq;
using Spiro.Localization;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Spiro.Quest
{
    public class MonthlyBadgeSceneManager : MonoBehaviour
    {
        [Header("Header")]
        [SerializeField] private ButtonHandler backButton;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private LocalizedText titleLocalized;

        [Header("Config & Prefabs")]
        [SerializeField] private MonthlyChallengeBadgeConfig badgeConfig;
        [SerializeField] private MonthlyBadgeItemCell badgeCellPrefab;
        [SerializeField] private YearBadgeSection yearSectionPrefab;
        [SerializeField] private Transform badgeContainer;
        [SerializeField] private ScrollRect scrollRect;

        private void OnEnable()
        {
            LocalizationService.OnLanguageChanged += HandleLanguageChanged;
            FunnelTrackingService.Instance?.SetSceneName("monthly_badge_scene");
            if (backButton != null)
                backButton.SetActionId(ButtonActionId.NavigateBackInStack);

            UpdateHeaderTitle();

            if (badgeConfig == null)
                badgeConfig = Resources.Load<MonthlyChallengeBadgeConfig>("MonthlyChallengeBadgeConfig");

            RefreshBadges();

            if (scrollRect != null)
            {
                scrollRect.StopMovement();
                scrollRect.verticalNormalizedPosition = 1f;
            }
        }

        private void OnDisable()
        {
            LocalizationService.OnLanguageChanged -= HandleLanguageChanged;
        }

        private void HandleLanguageChanged()
        {
            UpdateHeaderTitle();
            RefreshBadges();
        }

        private void UpdateHeaderTitle()
        {
            if (titleLocalized != null)
            {
                titleLocalized.SetText("quest_monthly_challenge_title", TextCaseOption.UpperFirst);
            }
            else if (titleText != null)
            {
                LocalizationService.ApplyFont(titleText);
                string title = LocalizationService.Resolve("quest_monthly_challenge_title", TextCaseOption.UpperFirst)
                            ?? LocalizationService.Resolve("monthly_challenge", TextCaseOption.UpperFirst)
                            ?? "Monthly Challenge";
                titleText.text = title;
            }
        }

        private void EnsureContainerLayout()
        {
            if (badgeContainer == null) return;

            // Đảm bảo badgeContainer có VerticalLayoutGroup (thông số padding/spacing do inspector cấu hình)
            var glg = badgeContainer.GetComponent<GridLayoutGroup>();
            if (glg != null)
                Destroy(glg);

            if (badgeContainer.GetComponent<VerticalLayoutGroup>() == null)
                badgeContainer.gameObject.AddComponent<VerticalLayoutGroup>();

            if (badgeContainer.GetComponent<ContentSizeFitter>() == null)
            {
                var csf = badgeContainer.gameObject.AddComponent<ContentSizeFitter>();
                csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            }

            // Ẩn TitleBage tĩnh cũ ngoài ScrollView (nếu có)
            var oldStaticTitle = transform.Find("ContentArea/TitleBage");
            if (oldStaticTitle != null)
                oldStaticTitle.gameObject.SetActive(false);
        }

        public void RefreshBadges()
        {
            if (badgeContainer == null) return;

            EnsureContainerLayout();

            // Clear existing children
            foreach (Transform child in badgeContainer)
                Destroy(child.gameObject);

            if (badgeConfig == null) return;

            // If badgeCellPrefab is not assigned in inspector, load it from resources
            if (badgeCellPrefab == null)
            {
                var loaded = Resources.Load<GameObject>("assets/export/Refactor/MonthlyChallengeBadge/MonthlyBadItemCell");
                if (loaded != null)
                    badgeCellPrefab = loaded.GetComponent<MonthlyBadgeItemCell>();
            }

            if (badgeCellPrefab == null) return;

            if (yearSectionPrefab == null)
            {
                var loaded = Resources.Load<GameObject>("assets/export/Refactor/MonthlyChallengeBadge/YearBadgeSection");
                if (loaded != null)
                    yearSectionPrefab = loaded.GetComponent<YearBadgeSection>();
            }

            var qm = QuestManager.Instance;
            DateTime now = qm != null ? qm.EffectiveUtcNow : DateTime.UtcNow;
            int curYear = now.Year;
            int curMonth = now.Month;

            // Thu thập các năm cần hiển thị: bắt đầu từ năm hiện tại
            var years = new HashSet<int>();
            years.Add(curYear);

            // Thêm các năm cũ nếu người chơi từng có badge mở khóa trong năm đó
            var unlockedBadges = qm != null ? qm.GetUnlockedMonthBadges() : null;
            if (unlockedBadges != null)
            {
                foreach (var b in unlockedBadges)
                {
                    if (b.year > 2000)
                        years.Add(b.year);
                }
            }

            // Sắp xếp các năm giảm dần: năm mới nhất nằm trên cùng, năm cũ ở dưới
            var sortedYears = years.OrderByDescending(y => y).ToList();

            foreach (int year in sortedYears)
            {
                CreateYearSection(year, curYear, curMonth, qm);
            }
        }

        private void CreateYearSection(int year, int curYear, int curMonth, QuestManager qm)
        {
            Transform gridContainer = null;

            if (yearSectionPrefab != null)
            {
                var section = Instantiate(yearSectionPrefab, badgeContainer);
                section.SetYear(year);
                gridContainer = section.GridContainer != null ? section.GridContainer : section.transform;
            }
            else
            {
                // Fallback tạo YearSection động
                var sectionObj = new GameObject($"YearSection_{year}", typeof(RectTransform));
                sectionObj.transform.SetParent(badgeContainer, false);

                var sectionRt = sectionObj.GetComponent<RectTransform>();
                sectionRt.anchorMin = new Vector2(0, 1);
                sectionRt.anchorMax = new Vector2(1, 1);
                sectionRt.pivot = new Vector2(0.5f, 1);
                sectionRt.sizeDelta = Vector2.zero;

                var vlg = sectionObj.AddComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(0, 0, 10, 20);
                vlg.spacing = 15;
                vlg.childAlignment = TextAnchor.UpperCenter;
                vlg.childControlWidth = true;
                vlg.childControlHeight = false;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;

                var csf = sectionObj.AddComponent<ContentSizeFitter>();
                csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                // 1. TitleBadge (căn giữa)
                var titleObj = new GameObject("TitleBadge", typeof(RectTransform));
                titleObj.transform.SetParent(sectionObj.transform, false);

                var titleLe = titleObj.AddComponent<LayoutElement>();
                titleLe.preferredHeight = 70;
                titleLe.flexibleWidth = 1;

                var tmp = titleObj.AddComponent<TextMeshProUGUI>();
                if (titleText != null)
                    tmp.font = titleText.font;
                else if (LocalizationService.CurrentFont != null)
                    tmp.font = LocalizationService.CurrentFont;

                string badgeWord = LocalizationService.Resolve("badge", TextCaseOption.UpperFirst)
                                ?? LocalizationService.Resolve("quest_badge", TextCaseOption.UpperFirst)
                                ?? "Badge";
                tmp.text = $"{badgeWord} {year}";
                tmp.fontSize = 46;
                tmp.enableAutoSizing = true;
                tmp.fontSizeMin = 20;
                tmp.fontSizeMax = 50;
                tmp.color = new Color(0.97f, 0.85f, 0.42f, 1f); // #F8D86C
                tmp.alignment = TextAlignmentOptions.Center;

                // 2. MonthGrid (GridLayoutGroup 3 cột x 4 hàng)
                var gridObj = new GameObject("MonthGrid", typeof(RectTransform));
                gridObj.transform.SetParent(sectionObj.transform, false);

                var gridGl = gridObj.AddComponent<GridLayoutGroup>();
                gridGl.padding = new RectOffset(30, 30, 0, 10);
                gridGl.cellSize = new Vector2(350, 400);
                gridGl.spacing = new Vector2(0, 40);
                gridGl.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                gridGl.constraintCount = 3;
                gridGl.childAlignment = TextAnchor.UpperCenter;

                var gridCsf = gridObj.AddComponent<ContentSizeFitter>();
                gridCsf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                gridCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                gridContainer = gridObj.transform;
            }

            // Populate 12 tháng cho năm này
            for (int m = 1; m <= 12; m++)
            {
                var cell = Instantiate(badgeCellPrefab, gridContainer);
                cell.Config = badgeConfig;
                cell.ShowTitle = true;

                bool isUnlocked = qm != null && qm.IsMonthBadgeUnlocked(m, year);
                MonthlyBadgeVisualState state;

                if (isUnlocked)
                {
                    state = MonthlyBadgeVisualState.Unlocked;
                }
                else if (year > curYear || (year == curYear && m > curMonth))
                {
                    state = MonthlyBadgeVisualState.Locked;
                }
                else
                {
                    state = MonthlyBadgeVisualState.Inactive;
                }

                cell.SetData(m, state);
            }
        }
    }
}
