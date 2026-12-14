using System;
using Spiro.Localization;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

namespace Spiro.Quest
{
    /// <summary>
    /// Represents a single Daily Quest row in QuestScene (Slot 1, Slot 2, or Slot 3).
    /// Handles progress bar fill, formatted progress text (RawCount or MinutesFromSeconds),
    /// and 3 chest visual states: Locked, Claimable, Claimed.
    /// </summary>
    public class QuestItemCell : MonoBehaviour
    {
        [SerializeField] private Image questIcon;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private LocalizedText titleLocalized;
        [SerializeField] private Slider progressSlider;
        [SerializeField] private Image progressFillImage;
        [SerializeField] private TMP_Text progressText;
        [SerializeField] private Button chestButton;
        [SerializeField] private GameObject chestClosedIcon;
        [SerializeField] private GameObject chestClaimableGlow;
        [SerializeField] private GameObject chestOpenedIcon;
        [SerializeField] private GameObject chestLockedOverlay;

        private int _slotIndex;
        private bool _isCompleted;
        private bool _isClaimed;
        private Action<int> _onClaimChest;

        private void Awake()
        {
            if (chestButton != null)
                chestButton.onClick.AddListener(OnChestClicked);
        }

        private void OnDestroy()
        {
            if (chestButton != null)
                chestButton.onClick.RemoveListener(OnChestClicked);
        }

        public void Bind(
            int slotIndex,
            DailyQuestSlotProgress slotProgress,
            QuestDefinition def,
            Action<int> onClaimChest,
            Sprite overrideIcon = null)
        {
            _slotIndex = slotIndex;
            _onClaimChest = onClaimChest;

            if (slotProgress == null || def == null)
            {
                gameObject.SetActive(false);
                return;
            }

            gameObject.SetActive(true);
            _isCompleted = slotProgress.isCompleted;
            _isClaimed = slotProgress.isChestClaimed;

            // 1. Icon (Giữ nguyên icon đã thiết kế trên prefab; chỉ gán nếu slot trống)
            if (questIcon != null && questIcon.sprite == null)
            {
                var resolved = def.ResolveIcon();
                if (resolved != null)
                    questIcon.sprite = resolved;
                else if (overrideIcon != null)
                    questIcon.sprite = overrideIcon;
            }

            // 2. Title (Localized)
            if (titleLocalized != null && !string.IsNullOrEmpty(def.localizationKey))
            {
                if (def.metric != QuestMetricType.EARN_STAR_CORES)
                {
                    string modeKey = def.requireSpecificMode ? def.targetMode.ToString().ToLower() : "any_mode";
                    string modeName = LocalizationService.Resolve(modeKey, TextCaseOption.UpperFirst) ?? (modeKey == "any_mode" ? "Any" : modeKey);
                    titleLocalized.SetText(def.localizationKey, TextCaseOption.UpperFirst, modeName);
                }
                else
                {
                    titleLocalized.SetText(def.localizationKey, TextCaseOption.UpperFirst);
                }
            }
            else if (titleText != null)
            {
                if (def.metric != QuestMetricType.EARN_STAR_CORES)
                {
                    string modeKey = def.requireSpecificMode ? def.targetMode.ToString().ToLower() : "any_mode";
                    string modeName = LocalizationService.Resolve(modeKey, TextCaseOption.UpperFirst) ?? (modeKey == "any_mode" ? "Any" : modeKey);
                    titleText.text = LocalizationService.Format(def.localizationKey, TextCaseOption.UpperFirst, modeName);
                }
                else
                {
                    titleText.text = LocalizationService.Resolve(def.localizationKey, TextCaseOption.UpperFirst) ?? def.questId;
                }
            }

            // 3. Progress Bar & Text
            int target = Mathf.Max(1, def.targetValue);
            int current = Mathf.Clamp(slotProgress.currentProgress, 0, target);
            float normalized = Mathf.Clamp01((float)current / target);

            if (progressSlider != null)
            {
                progressSlider.minValue = 0f;
                progressSlider.maxValue = 1f;
                progressSlider.value = normalized;
            }
            if (progressFillImage != null)
            {
                progressFillImage.fillAmount = normalized;
            }

            if (progressText != null)
            {
                progressText.text = FormatProgressText(current, target, def.displayUnit);
            }

            // 4. Chest 3 states:
            // - State 1 (Locked): !isCompleted && !isClaimed
            // - State 2 (Claimable): isCompleted && !isClaimed
            // - State 3 (Claimed / Opened): isClaimed
            UpdateChestVisuals();
        }

        public static string FormatProgressText(int current, int target, QuestDisplayUnit format)
        {
            if (format == QuestDisplayUnit.MinutesFromSeconds)
            {
                int curMin = Mathf.FloorToInt(current / 60f);
                int targetMin = Mathf.Max(1, Mathf.FloorToInt(target / 60f));
                return $"{curMin} / {targetMin}";
            }
            return $"{current} / {target}";
        }

        public void MarkClaimed()
        {
            _isClaimed = true;
            UpdateChestVisuals();
        }

        private void UpdateChestVisuals()
        {
            bool isClaimable = _isCompleted && !_isClaimed;

            if (chestOpenedIcon != null) chestOpenedIcon.SetActive(_isClaimed);
            if (chestClosedIcon != null) chestClosedIcon.SetActive(!_isClaimed);
            if (chestClaimableGlow != null) chestClaimableGlow.SetActive(isClaimable);
            if (chestLockedOverlay != null) chestLockedOverlay.SetActive(!_isCompleted && !_isClaimed);
            if (chestButton != null) chestButton.interactable = isClaimable;
        }

        private void OnChestClicked()
        {
            if (!_isCompleted || _isClaimed) return;
            VibrationHelper.Vibrate();
            _onClaimChest?.Invoke(_slotIndex);
        }
    }
}
