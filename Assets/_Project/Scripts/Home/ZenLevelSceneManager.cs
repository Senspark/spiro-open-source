using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Shared;
using Spiro.Localization;
using Utilities;

namespace Spiro.Home
{
    /// <summary>
    /// Controller for ZenLevelScene (Zen Level Detail Screen).
    /// Displays current Zen Level, tier progress, maintenance RP, next level requirements,
    /// benefits, and the "How it works" guide.
    /// Can be opened from Profile (Progress Bar) or Home (Zen Level menu icon).
    /// </summary>
    public class ZenLevelSceneManager : MonoBehaviour
    {
        [Header("Header")]
        [SerializeField] private ButtonHandler backButton;
        [SerializeField] private TMP_Text titleText;

        [Header("Current Zen Level Card")]
        [SerializeField] private Image mascotImage;
        [SerializeField] private TMP_Text currentSubLevelText;
        [SerializeField] private Image currentProgressBarFill;
        [SerializeField] private Slider currentProgressSlider;
        [SerializeField] private TMP_Text currentProgressText;
        [SerializeField] private TMP_Text rpToMaintainText;
        [SerializeField] private Button infoButton;

        [Header("Next Zen Level Card")]
        [SerializeField] private TMP_Text nextLevelHeaderRequirementText;
        [SerializeField] private TMP_Text currentLevelFlowText;
        [SerializeField] private TMP_Text nextLevelFlowText;

        [Header("Recent Practice Card")]
        [SerializeField] private TMP_Text totalRecentPracticeText;
        [SerializeField] private TMP_Text currentRecentPracticeText;
        [SerializeField] private TMP_Text maintainedStatusText;

        [Header("Benefits Card")]
        [SerializeField] private TMP_Text starCoreBonusText;
        [SerializeField] private TMP_Text zenPointBonusText;

        [Header("Container & Scrolling")]
        [SerializeField] private ScrollRect scrollRect;
        [SerializeField] private Transform contentContainer;

        private Coroutine _scrollLockCoroutine;

        private void OnEnable()
        {
            LocalizationService.OnLanguageChanged += RefreshZenLevel;
            if (SpiritLevelManager.Instance != null)
            {
                SpiritLevelManager.Instance.OnSubLevelChanged += OnSubLevelChanged;
            }
            FunnelTrackingService.Instance?.SetSceneName("zen_level_scene");
            if (backButton != null)
                backButton.SetActionId(ButtonActionId.NavigateBackInStack);

            if (infoButton == null)
            {
                var currentCard = transform.Find("Content/CurrentLevelCard") ?? transform.Find("CurrentLevelCard");
                if (currentCard != null)
                {
                    var btn = currentCard.Find("InformationButton")?.GetComponent<Button>();
                    if (btn != null) infoButton = btn;
                }
            }

            if (infoButton != null)
            {
                infoButton.onClick.RemoveListener(OnInfoButtonClicked);
                infoButton.onClick.AddListener(OnInfoButtonClicked);
            }

            if (scrollRect != null)
            {
                scrollRect.StopMovement();
                scrollRect.verticalNormalizedPosition = 1f;
            }

            RefreshZenLevel();

            UpdateScrollLock();
            if (_scrollLockCoroutine != null) StopCoroutine(_scrollLockCoroutine);
            _scrollLockCoroutine = StartCoroutine(CoUpdateScrollLockNextFrame());
        }

        private void OnDisable()
        {
            if (_scrollLockCoroutine != null)
            {
                StopCoroutine(_scrollLockCoroutine);
                _scrollLockCoroutine = null;
            }

            LocalizationService.OnLanguageChanged -= RefreshZenLevel;
            if (SpiritLevelManager.Instance != null)
            {
                SpiritLevelManager.Instance.OnSubLevelChanged -= OnSubLevelChanged;
            }
            if (infoButton != null)
            {
                infoButton.onClick.RemoveListener(OnInfoButtonClicked);
            }
        }

        private void OnSubLevelChanged(int subLevel, int mainLevel)
        {
            RefreshZenLevel();
        }

        private void OnInfoButtonClicked()
        {
            VibrationHelper.Vibrate();
            LogManager.Log("[ZenLevelSceneManager] InformationButton clicked → Vibrate");
            if (scrollRect != null && scrollRect.vertical)
            {
                scrollRect.StopMovement();
                scrollRect.verticalNormalizedPosition = 0f;
            }
        }

        public void RefreshZenLevel()
        {
            var mgr = SpiritLevelManager.Instance;
            int subLevel = mgr != null ? mgr.SubLevel : 1;
            long cumulativeZP = mgr != null ? mgr.CumulativeZenPoint : 0;
            float currentRP = mgr != null ? mgr.CurrentRP : 0f;

            var entry = ZenLevelConfig.GetEntry(subLevel);
            float progress = ZenLevelConfig.GetTierProgress(cumulativeZP, subLevel, out long currentInTier, out long tierTotal);

            if (titleText != null)
            {
                LocalizationService.ApplyFont(titleText);
                string title = LocalizationService.Resolve("zen_level_title", TextCaseOption.UpperFirst);
                if (!string.IsNullOrEmpty(title)) titleText.text = title;
            }

            string localizedSubName = ZenLevelConfig.GetLocalizedSubName(subLevel);

            if (currentSubLevelText != null)
            {
                LocalizationService.ApplyFont(currentSubLevelText);
                currentSubLevelText.text = localizedSubName;
            }

            if (currentProgressText != null)
            {
                LocalizationService.ApplyFont(currentProgressText);
                currentProgressText.text = $"{currentInTier} / {tierTotal}";
            }

            float displayProgress = SliderHelper.GetDisplayProgress(progress);

            if (currentProgressSlider != null)
            {
                currentProgressSlider.minValue = 0f;
                currentProgressSlider.maxValue = tierTotal;
                currentProgressSlider.value = displayProgress * tierTotal;

                if (currentProgressSlider.fillRect != null)
                    currentProgressSlider.fillRect.gameObject.SetActive(currentInTier > 0);
            }

            if (currentProgressBarFill != null)
            {
                currentProgressBarFill.fillAmount = Mathf.Clamp01(displayProgress);
                currentProgressBarFill.gameObject.SetActive(currentInTier > 0);
            }

            if (rpToMaintainText != null)
            {
                LocalizationService.ApplyFont(rpToMaintainText);
                string template = LocalizationService.Resolve("zen_level_rp_to_maintain", TextCaseOption.UpperFirst) ?? "Recent Practice to Maintain Level : <color=#4D92FF><b>{0}</b></color>";
                rpToMaintainText.text = string.Format(template, entry.rpRequirement);
            }

            if (currentLevelFlowText != null)
            {
                LocalizationService.ApplyFont(currentLevelFlowText);
                currentLevelFlowText.text = localizedSubName;
            }

            bool isMaxLevel = subLevel >= ZenLevelConfig.MaxSubLevel;
            if (isMaxLevel)
            {
                if (nextLevelHeaderRequirementText != null)
                {
                    LocalizationService.ApplyFont(nextLevelHeaderRequirementText);
                    nextLevelHeaderRequirementText.text = LocalizationService.Resolve("zen_level_max_reached", TextCaseOption.UpperFirst) ?? "Maximum Zen Level reached";
                }

                if (nextLevelFlowText != null)
                {
                    LocalizationService.ApplyFont(nextLevelFlowText);
                    string maxTag = LocalizationService.Resolve("zen_level_max_level_tag", TextCaseOption.UpperFirst) ?? "(Max Level)";
                    nextLevelFlowText.text = currentLevelFlowText != null ? maxTag : $"{localizedSubName} {maxTag}";
                }
            }
            else
            {
                var nextEntry = ZenLevelConfig.GetEntry(subLevel + 1);
                string nextLocalizedSubName = ZenLevelConfig.GetLocalizedSubName(subLevel + 1);
                long remaining = Math.Max(0, tierTotal - currentInTier);

                if (nextLevelHeaderRequirementText != null)
                {
                    LocalizationService.ApplyFont(nextLevelHeaderRequirementText);
                    string template = LocalizationService.Resolve("zen_level_remaining_to_next", TextCaseOption.UpperFirst) ?? "{0} zen points to <color=#5BEB7B>next level</color>";
                    nextLevelHeaderRequirementText.text = string.Format(template, remaining);
                }

                if (nextLevelFlowText != null)
                {
                    LocalizationService.ApplyFont(nextLevelFlowText);
                    nextLevelFlowText.text = currentLevelFlowText != null ? nextLocalizedSubName : $"{localizedSubName}   →   {nextLocalizedSubName}";
                }
            }

            if (totalRecentPracticeText != null)
            {
                LocalizationService.ApplyFont(totalRecentPracticeText);
                totalRecentPracticeText.text = $"{(int)Math.Round(currentRP)}";
            }

            if (currentRecentPracticeText != null)
            {
                LocalizationService.ApplyFont(currentRecentPracticeText);
                currentRecentPracticeText.text = $"{(int)Math.Round(currentRP)}";
            }

            if (maintainedStatusText == null && currentRecentPracticeText != null && currentRecentPracticeText.transform.parent != null)
            {
                var parent = currentRecentPracticeText.transform.parent;
                var t = parent.Find("Text (TMP)") ?? parent.Find("MaintainedText") ?? parent.Find("StatusText");
                if (t != null) maintainedStatusText = t.GetComponent<TMP_Text>();
            }

            if (maintainedStatusText != null)
            {
                LocalizationService.ApplyFont(maintainedStatusText);
                maintainedStatusText.text = LocalizationService.Resolve("zen_level_maintained", TextCaseOption.UpperFirst) ?? "Maintained";
            }

            if (starCoreBonusText != null)
            {
                LocalizationService.ApplyFont(starCoreBonusText);
                starCoreBonusText.text = $"+{(entry.starCoreBonus * 100f):0.##}%";
            }

            if (zenPointBonusText != null)
            {
                LocalizationService.ApplyFont(zenPointBonusText);
                zenPointBonusText.text = $"+{(entry.zenPointBonus * 100f):0.##}%";
            }

            UpdateScrollLock();
        }

        private void OnRectTransformDimensionsChange()
        {
            UpdateScrollLock();
        }

        /// <summary>
        /// Automatically checks if the visual content height exceeds the viewport height.
        /// - On shorter screens (e.g. iPhone 8, iPhone SE, iPad): enables vertical scrolling so nothing overlaps.
        /// - On taller screens (e.g. iPhone 13 Pro, modern aspect ratios): locks vertical scrolling so the screen doesn't drag/bounce.
        /// </summary>
        public void UpdateScrollLock()
        {
            if (scrollRect == null)
            {
                scrollRect = GetComponentInChildren<ScrollRect>(true);
            }

            if (scrollRect == null || scrollRect.content == null) return;

            Canvas.ForceUpdateCanvases();

            RectTransform content = scrollRect.content;
            RectTransform viewport = scrollRect.viewport != null
                ? scrollRect.viewport
                : (RectTransform)scrollRect.transform;

            if (viewport == null) return;

            // Find the bottom-most active card/content to measure actual visual height
            Transform bottomTarget = null;
            var howItWorks = content.Find("HowItWorksSection");
            if (howItWorks != null && howItWorks.gameObject.activeInHierarchy)
            {
                // Measure the actual StepContainer inside HowItWorksSection so we measure
                // where the visual text/steps actually end (excluding empty bottom padding)
                var stepContainer = howItWorks.Find("StepContainer");
                bottomTarget = (stepContainer != null && stepContainer.gameObject.activeInHierarchy)
                    ? stepContainer
                    : howItWorks;
            }
            else
            {
                var benefits = content.Find("BenefitsSection");
                if (benefits != null && benefits.gameObject.activeInHierarchy)
                {
                    bottomTarget = benefits;
                }
            }

            float visualHeight;
            if (bottomTarget != null)
            {
                Vector3[] corners = new Vector3[4];
                var rt = bottomTarget as RectTransform ?? bottomTarget.GetComponent<RectTransform>();
                rt.GetWorldCorners(corners);
                // corners[0] is bottom-left. Calculate distance from top of content to bottom of lowest card.
                float contentBottom = content.InverseTransformPoint(corners[0]).y;
                visualHeight = content.rect.yMax - contentBottom;
            }
            else
            {
                visualHeight = content.rect.height;
            }

            float viewportHeight = viewport.rect.height;

            // If actual visual content height exceeds viewport height -> allow scrolling.
            // If all cards already fit on the screen -> lock scrolling completely.
            bool needsScroll = visualHeight > (viewportHeight + 10f);
            scrollRect.vertical = needsScroll;

            if (!needsScroll)
            {
                scrollRect.StopMovement();
                scrollRect.verticalNormalizedPosition = 1f;
            }
        }

        private IEnumerator CoUpdateScrollLockNextFrame()
        {
            yield return null;
            UpdateScrollLock();
        }
    }
}
