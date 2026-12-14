using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System;
using Spiro.Localization;

namespace Spiro.Tutorial.NewFlow.UI
{
    public class QuestionFTUEOption : MonoBehaviour
    {
        public TMP_Text labelText;
        public Image iconImage; // Optional
        public GameObject checkmarkObj;
        public GameObject frameSelector;
        public Button button;

        private Action _onClickAction;
        private bool _isInteractable = true;
        private LocalizedText _localizedText;

        private void Awake()
        {
            if (labelText != null)
            {
                _localizedText = LocalizedText.GetOrAdd(labelText);
            }
        }

        private void Start()
        {
            if (button != null)
            {
                button.onClick.AddListener(OnButtonClicked);
            }
        }

        private void OnDestroy()
        {
            if (button != null)
            {
                button.onClick.RemoveListener(OnButtonClicked);
            }
        }

        public void Setup(Data.QuestionFTUEOptionData optionData, bool isSelected, Action onClick)
        {
            _isInteractable = true;
            if (labelText != null && optionData != null)
            {
                if (_localizedText == null) _localizedText = LocalizedText.GetOrAdd(labelText);
                if (_localizedText != null)
                {
                    if (optionData.durationValue > 0 && !string.IsNullOrEmpty(optionData.optionKey))
                    {
                        string durationStr = optionData.durationValue.ToString();
                        if (optionData.optionText != null && optionData.optionText.Contains("+"))
                        {
                            durationStr += "+";
                        }
                        _localizedText.SetText(optionData.optionKey, TextCaseOption.UpperFirst, durationStr);
                    }
                    else if (!string.IsNullOrEmpty(optionData.optionKey) && LocalizationService.Resolve(optionData.optionKey) != null)
                    {
                        _localizedText.SetText(optionData.optionKey, TextCaseOption.UpperFirst);
                    }
                    else
                    {
                        _localizedText.SetText(optionData.optionText ?? string.Empty);
                    }
                }
                else
                {
                    labelText.text = optionData.optionText;
                }
            }
            if (iconImage != null)
            {
                if (optionData != null && optionData.icon != null)
                {
                    iconImage.sprite = optionData.icon;
                    iconImage.gameObject.SetActive(true);
                }
                else
                {
                    iconImage.gameObject.SetActive(false);
                }
            }
            _onClickAction = onClick;
            SetSelected(isSelected);
        }

        public void Setup(string text, Sprite icon, bool isSelected, Action onClick)
        {
            _isInteractable = true;
            if (labelText != null)
            {
                if (_localizedText == null) _localizedText = LocalizedText.GetOrAdd(labelText);
                if (_localizedText != null)
                {
                    _localizedText.SetText(text);
                }
                else
                {
                    labelText.text = text;
                }
            }
            if (iconImage != null)
            {
                if (icon != null)
                {
                    iconImage.sprite = icon;
                    iconImage.gameObject.SetActive(true);
                }
                else
                {
                    iconImage.gameObject.SetActive(false);
                }
            }
            _onClickAction = onClick;
            SetSelected(isSelected);
        }

        public void SetSelected(bool isSelected)
        {
            if (checkmarkObj != null) checkmarkObj.SetActive(isSelected);
            if (frameSelector != null) frameSelector.SetActive(isSelected);
        }

        public void SetInteractable(bool interactable)
        {
            _isInteractable = interactable;
        }

        private void OnButtonClicked()
        {
            if (!_isInteractable) return;
            Utilities.VibrationHelper.Vibrate();
            _onClickAction?.Invoke();
        }
    }
}
