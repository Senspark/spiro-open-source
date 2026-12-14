using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System;
using System.Collections.Generic;
using Spiro.Shared;
using Spiro.Localization;
using Spiro.Shop;
using Spiro.Tutorial.NewFlow;
using DG.Tweening;

namespace Spiro.Tutorial.NewFlow.UI
{
    public class QuestionFTUEPopup : MonoBehaviour
    {
        [Header("Screens")]
        public GameObject welcomeScreen;
        public GameObject questionScreen;
        
        [Header("Recommend Mode Screen")]
        public GameObject recommendModeScreen;
        public Image recommendModeIcon;
        public TMP_Text recommendModeTitle;
        public TMP_Text recommendModeDescription;
        public Button recommendContinueButton;

        [Serializable]
        public struct ModeIconMapping
        {
            public string modeName;
            public Sprite icon;
        }
        public List<ModeIconMapping> modeIcons;

        [Header("Question UI")]
        public TMP_Text titleText;
        public TMP_Text progressText;
        public Slider progressBarFill;
        public Transform optionsContainer;
        public GameObject optionPrefab; // Prefab with QuestionFTUEOption component
        
        [Header("Buttons")]
        public Button letsGetStartedButton;
        public Button backButton;
        public Button skipButton;
        public Button getMyExperienceButton;
        public GameObject getMyExperienceContainer; // To hide/show the bottom button area

        [Header("Data")]
        public Spiro.Tutorial.NewFlow.Data.QuestionFTUEListSO questionDataSO;

        [Header("Slide Transition")]
        public float questionSlideDuration = 0.28f;
        public Ease questionSlideEase = Ease.OutCubic;

        private int _currentQuestionIndex = -1; // -1 means welcome screen
        private Dictionary<int, HashSet<int>> _allSelectedOptions = new Dictionary<int, HashSet<int>>();
        private List<QuestionFTUEOption> _spawnedOptions = new List<QuestionFTUEOption>();
        private bool _isTransitioning = false;
        private float _nextAllowedSelectTime = 0f;
        private LocalizedText _titleLocalized;
        private LocalizedText _recommendModeTitleLocalized;
        private LocalizedText _recommendModeDescLocalized;

        private bool _slideRigInitialized;
        private RectTransform _slideViewportRt;
        private RectTransform _activePageRt;
        private CanvasGroup _activePageCanvasGroup;
        private RectTransform _outgoingPageRt;
        private CanvasGroup _outgoingPageCanvasGroup;
        private TMP_Text _outgoingTitleText;
        private RectTransform _outgoingOptionsContainer;
        private readonly List<QuestionFTUEOption> _outgoingOptions = new List<QuestionFTUEOption>();
        private Sequence _questionSlideSequence;

        private HashSet<int> _selectedOptionIndices
        {
            get
            {
                if (!_allSelectedOptions.ContainsKey(_currentQuestionIndex))
                {
                    _allSelectedOptions[_currentQuestionIndex] = new HashSet<int>();
                }
                return _allSelectedOptions[_currentQuestionIndex];
            }
        }

        private void Start()
        {
            if (titleText != null) _titleLocalized = LocalizedText.GetOrAdd(titleText);
            if (recommendModeTitle != null) _recommendModeTitleLocalized = LocalizedText.GetOrAdd(recommendModeTitle);
            if (recommendModeDescription != null) _recommendModeDescLocalized = LocalizedText.GetOrAdd(recommendModeDescription);

            if (letsGetStartedButton != null) letsGetStartedButton.onClick.AddListener(OnLetsGetStartedClicked);
            if (backButton != null) backButton.onClick.AddListener(OnBackClicked);
            if (skipButton != null) skipButton.onClick.AddListener(OnSkipClicked);
            if (getMyExperienceButton != null) getMyExperienceButton.onClick.AddListener(OnGetMyExperienceClicked);
            if (recommendContinueButton != null) recommendContinueButton.onClick.AddListener(OnRecommendContinueClicked);

            EnsureQuestionSlideRig();
            ShowWelcomeScreen();
        }

        private void OnDestroy()
        {
            CompleteAndCleanupSlide();
            if (progressBarFill != null) progressBarFill.DOKill();

            if (letsGetStartedButton != null) letsGetStartedButton.onClick.RemoveListener(OnLetsGetStartedClicked);
            if (backButton != null) backButton.onClick.RemoveListener(OnBackClicked);
            if (skipButton != null) skipButton.onClick.RemoveListener(OnSkipClicked);
            if (getMyExperienceButton != null) getMyExperienceButton.onClick.RemoveListener(OnGetMyExperienceClicked);
            if (recommendContinueButton != null) recommendContinueButton.onClick.RemoveListener(OnRecommendContinueClicked);
        }

        private void OnDisable()
        {
            CancelInvoke(nameof(GoToNextQuestion));
            CompleteAndCleanupSlide();
            _isTransitioning = false;
        }

        public void ShowWelcomeScreen()
        {
            CancelInvoke(nameof(GoToNextQuestion));
            CompleteAndCleanupSlide();
            _isTransitioning = false;
            _currentQuestionIndex = -1;
            _allSelectedOptions.Clear(); // Ensure answers are wiped on a fresh start
            if (welcomeScreen != null) welcomeScreen.SetActive(true);
            if (questionScreen != null) questionScreen.SetActive(false);
            if (recommendModeScreen != null) recommendModeScreen.SetActive(false);
            
            if (progressBarFill != null)
            {
                progressBarFill.DOKill();
                progressBarFill.value = 0f;
            }
        }

        /// <summary>
        /// Resolves a localization key to display text. Falls back to rawText if the key is empty
        /// or the resolved string equals the key itself (i.e. no translation found).
        /// </summary>
        private static string ResolveText(string locKey, string rawText, TextCaseOption textCase = TextCaseOption.Normal)
        {
            if (string.IsNullOrEmpty(locKey)) return rawText;
            string resolved = LocalizationService.Resolve(locKey, textCase);
            // If Resolve returns null or the key unchanged, the key doesn't exist — use the raw fallback
            return (string.IsNullOrEmpty(resolved) || resolved == locKey) ? rawText : resolved;
        }

        /// <summary>
        /// Resolves a duration option: uses LocalizationService.Format to substitute durationValue
        /// into the localized template (e.g. key="ftue_q05_d01" → "{0} minutes" → "5 minutes").
        /// Falls back to rawText when the key is empty.
        /// </summary>
        private static string ResolveOptionText(Data.QuestionFTUEOptionData optionData)
        {
            if (string.IsNullOrEmpty(optionData.optionKey)) return optionData.optionText;
            
            if (optionData.durationValue > 0)
            {
                string durationStr = optionData.durationValue.ToString();
                if (optionData.optionText.Contains("+"))
                {
                    durationStr += "+";
                }
                return LocalizationService.Format(optionData.optionKey, TextCaseOption.UpperFirst, durationStr);
            }
            
            return ResolveText(optionData.optionKey, optionData.optionText, TextCaseOption.UpperFirst);
        }

        public void ShowQuestion(int index) => ShowQuestion(index, 0);

        private void ShowQuestion(int index, int slideDirection)
        {
            if (questionDataSO == null || questionDataSO.questions == null) return;
            if (index < 0 || index >= questionDataSO.questions.Count) return;

            EnsureQuestionSlideRig();
            CancelInvoke(nameof(GoToNextQuestion));
            CompleteAndCleanupSlide();

            bool shouldSlide = slideDirection != 0
                               && questionSlideDuration > 0f
                               && _slideRigInitialized
                               && questionScreen != null
                               && questionScreen.activeInHierarchy
                               && _currentQuestionIndex >= 0
                               && _currentQuestionIndex != index;

            if (shouldSlide)
            {
                if (_outgoingTitleText != null && titleText != null)
                {
                    _outgoingTitleText.font = titleText.font;
                    _outgoingTitleText.fontSharedMaterial = titleText.fontSharedMaterial;
                    _outgoingTitleText.text = titleText.text;
                }

                foreach (var opt in _spawnedOptions)
                {
                    if (opt == null) continue;
                    opt.SetInteractable(false);
                    if (_outgoingOptionsContainer != null)
                    {
                        opt.transform.SetParent(_outgoingOptionsContainer, false);
                        _outgoingOptions.Add(opt);
                    }
                    else
                    {
                        Destroy(opt.gameObject);
                    }
                }
                _spawnedOptions.Clear();
            }
            else
            {
                foreach (var opt in _spawnedOptions)
                {
                    if (opt != null) Destroy(opt.gameObject);
                }
                _spawnedOptions.Clear();
            }

            _currentQuestionIndex = index;

            if (welcomeScreen != null) welcomeScreen.SetActive(false);
            if (questionScreen != null) questionScreen.SetActive(true);
            if (recommendModeScreen != null) recommendModeScreen.SetActive(false);

            var question = questionDataSO.questions[index];
            TrackQuestionStep(index);
            if (_titleLocalized == null && titleText != null) _titleLocalized = LocalizedText.GetOrAdd(titleText);
            if (_titleLocalized != null)
            {
                if (!string.IsNullOrEmpty(question.questionKey) && LocalizationService.Resolve(question.questionKey) != null)
                {
                    _titleLocalized.SetText(question.questionKey, TextCaseOption.UpperFirst);
                }
                else
                {
                    _titleLocalized.SetText(question.questionText ?? string.Empty);
                }
            }
            else if (titleText != null)
            {
                titleText.text = ResolveText(question.questionKey, question.questionText, TextCaseOption.UpperFirst);
            }
            progressText.text = $"<color=green>{index + 1}</color>/{questionDataSO.questions.Count}";
            if (progressBarFill != null)
            {
                int total = questionDataSO.questions.Count;
                float targetProgress = total <= 1 ? 1f : (float)index / (total - 1);
                
                // Kill any existing tween on the slider to prevent conflicts
                progressBarFill.DOKill();
                // Animate smoothly over 0.5 seconds
                progressBarFill.DOValue(targetProgress, 0.5f).SetEase(Ease.OutCubic);
            }

            // Spawn new options
            for (int i = 0; i < question.options.Count; i++)
            {
                var obj = Instantiate(optionPrefab, optionsContainer);
                var optComponent = obj.GetComponent<QuestionFTUEOption>();
                if (optComponent != null)
                {
                    int capturedIndex = i;
                    var optionData = question.options[i];
                    bool isSelected = _selectedOptionIndices.Contains(i);
                    optComponent.Setup(optionData, isSelected, () => OnOptionSelected(capturedIndex));
                    _spawnedOptions.Add(optComponent);
                }
            }

            UpdateNavigationUI();

            if (shouldSlide)
            {
                PlayQuestionSlide(slideDirection);
            }
            else
            {
                _isTransitioning = false;
                _nextAllowedSelectTime = Time.unscaledTime + 0.15f;
            }
        }

        private void EnsureQuestionSlideRig()
        {
            if (_slideRigInitialized || questionScreen == null || titleText == null || optionsContainer == null)
                return;

            var questionScreenTransform = questionScreen.transform;
            int insertIndex = (titleText.transform.parent == questionScreenTransform && optionsContainer.parent == questionScreenTransform)
                ? Mathf.Min(titleText.transform.GetSiblingIndex(), optionsContainer.GetSiblingIndex())
                : questionScreenTransform.childCount;

            var viewportGo = new GameObject("QuestionSlideViewport", typeof(RectTransform), typeof(RectMask2D));
            _slideViewportRt = viewportGo.GetComponent<RectTransform>();
            _slideViewportRt.SetParent(questionScreenTransform, false);
            StretchFull(_slideViewportRt);
            _slideViewportRt.SetSiblingIndex(insertIndex);

            var outgoingGo = new GameObject("QuestionSlideOutgoing", typeof(RectTransform), typeof(CanvasGroup));
            _outgoingPageRt = outgoingGo.GetComponent<RectTransform>();
            _outgoingPageRt.SetParent(_slideViewportRt, false);
            StretchFull(_outgoingPageRt);
            _outgoingPageCanvasGroup = outgoingGo.GetComponent<CanvasGroup>();
            _outgoingPageCanvasGroup.interactable = false;
            _outgoingPageCanvasGroup.blocksRaycasts = false;
            // Deactivate before cloning children so LocalizedText.OnEnable() never triggers on the outgoing clone.
            outgoingGo.SetActive(false);

            var titleClone = Instantiate(titleText.gameObject, _outgoingPageRt, false);
            titleClone.name = "OutgoingQuestionTitle";
            var clonedLocalized = titleClone.GetComponent<LocalizedText>();
            if (clonedLocalized != null) DestroyImmediate(clonedLocalized);
            _outgoingTitleText = titleClone.GetComponent<TMP_Text>();
            if (_outgoingTitleText != null) _outgoingTitleText.raycastTarget = false;

            var optionsClone = Instantiate(optionsContainer.gameObject, _outgoingPageRt, false);
            optionsClone.name = "OutgoingOptionsContainer";
            _outgoingOptionsContainer = optionsClone.GetComponent<RectTransform>();
            for (int i = _outgoingOptionsContainer.childCount - 1; i >= 0; i--)
                Destroy(_outgoingOptionsContainer.GetChild(i).gameObject);

            var activeGo = new GameObject("QuestionSlideContent", typeof(RectTransform), typeof(CanvasGroup));
            _activePageRt = activeGo.GetComponent<RectTransform>();
            _activePageRt.SetParent(_slideViewportRt, false);
            StretchFull(_activePageRt);
            _activePageCanvasGroup = activeGo.GetComponent<CanvasGroup>();

            titleText.transform.SetParent(_activePageRt, false);
            optionsContainer.SetParent(_activePageRt, false);

            _slideRigInitialized = true;
        }

        private static void StretchFull(RectTransform rt)
        {
            if (rt == null) return;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
        }

        private void CompleteAndCleanupSlide()
        {
            if (_questionSlideSequence != null)
            {
                _questionSlideSequence.Kill();
                _questionSlideSequence = null;
            }

            for (int i = 0; i < _outgoingOptions.Count; i++)
            {
                if (_outgoingOptions[i] != null)
                    Destroy(_outgoingOptions[i].gameObject);
            }
            _outgoingOptions.Clear();

            if (_outgoingPageRt != null)
            {
                _outgoingPageRt.anchoredPosition = Vector2.zero;
                _outgoingPageRt.gameObject.SetActive(false);
            }
            if (_outgoingPageCanvasGroup != null)
                _outgoingPageCanvasGroup.alpha = 1f;

            if (_activePageRt != null)
                _activePageRt.anchoredPosition = Vector2.zero;
            if (_activePageCanvasGroup != null)
            {
                _activePageCanvasGroup.alpha = 1f;
                _activePageCanvasGroup.blocksRaycasts = true;
            }
        }

        private void PlayQuestionSlide(int slideDirection)
        {
            if (_outgoingPageRt == null || _activePageRt == null) return;

            _outgoingPageRt.gameObject.SetActive(true);
            if (_outgoingOptionsContainer != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(_outgoingOptionsContainer);
            if (optionsContainer is RectTransform activeOptionsRt)
                LayoutRebuilder.ForceRebuildLayoutImmediate(activeOptionsRt);
            Canvas.ForceUpdateCanvases();

            float slideWidth = _slideViewportRt != null ? _slideViewportRt.rect.width : 0f;
            if (slideWidth <= 1f && questionScreen != null)
                slideWidth = ((RectTransform)questionScreen.transform).rect.width;
            if (slideWidth <= 1f)
                slideWidth = 1080f;

            _outgoingPageRt.anchoredPosition = Vector2.zero;
            if (_outgoingPageCanvasGroup != null)
                _outgoingPageCanvasGroup.alpha = 1f;

            _activePageRt.anchoredPosition = new Vector2(slideDirection * slideWidth, 0f);
            if (_activePageCanvasGroup != null)
            {
                _activePageCanvasGroup.alpha = 0.25f;
                _activePageCanvasGroup.blocksRaycasts = false;
            }

            _isTransitioning = true;
            _questionSlideSequence = DOTween.Sequence().SetUpdate(true);
            _questionSlideSequence.Join(_outgoingPageRt.DOAnchorPosX(-slideDirection * slideWidth, questionSlideDuration).SetEase(questionSlideEase));
            if (_outgoingPageCanvasGroup != null)
                _questionSlideSequence.Join(_outgoingPageCanvasGroup.DOFade(0f, questionSlideDuration * 0.85f).SetEase(Ease.OutQuad));
            _questionSlideSequence.Join(_activePageRt.DOAnchorPosX(0f, questionSlideDuration).SetEase(questionSlideEase));
            if (_activePageCanvasGroup != null)
                _questionSlideSequence.Join(_activePageCanvasGroup.DOFade(1f, questionSlideDuration * 0.85f).SetEase(Ease.OutQuad));

            _questionSlideSequence.OnComplete(() =>
            {
                _questionSlideSequence = null;
                CompleteAndCleanupSlide();
                _isTransitioning = false;
                _nextAllowedSelectTime = Time.unscaledTime + 0.05f;
            });
        }

        private void OnOptionSelected(int index)
        {
            if (_isTransitioning || Time.unscaledTime < _nextAllowedSelectTime) return;
            if (questionDataSO == null || _currentQuestionIndex < 0) return;
            var question = questionDataSO.questions[_currentQuestionIndex];

            if (question.isMultiSelect)
            {
                if (_selectedOptionIndices.Contains(index))
                    _selectedOptionIndices.Remove(index);
                else
                    _selectedOptionIndices.Add(index);
            }
            else
            {
                _selectedOptionIndices.Clear();
                _selectedOptionIndices.Add(index);
            }
            
            TrackQuestionInteraction(FtueV4Interaction.SelectOption, new Dictionary<string, object>
            {
                { "option_id", question.options[index].optionID },
                { "selected",  _selectedOptionIndices.Contains(index) }, // false = multi-select un-tick
            });

            // Update visual state
            for (int i = 0; i < _spawnedOptions.Count; i++)
            {
                _spawnedOptions[i].SetSelected(_selectedOptionIndices.Contains(i));
            }

            UpdateNavigationUI();

            // Auto-advance if not multi-select and not the last question
            if (!question.isMultiSelect && _currentQuestionIndex < questionDataSO.questions.Count - 1)
            {
                _isTransitioning = true;
                for (int i = 0; i < _spawnedOptions.Count; i++)
                {
                    _spawnedOptions[i].SetInteractable(false);
                }

                CancelInvoke(nameof(GoToNextQuestion));
                // Optional delay for better UX
                Invoke(nameof(GoToNextQuestion), 0.3f);
            }
        }

        private void UpdateNavigationUI()
        {
            if (questionDataSO == null || _currentQuestionIndex < 0) return;

            bool isLastQuestion = _currentQuestionIndex == questionDataSO.questions.Count - 1;
            var question = questionDataSO.questions[_currentQuestionIndex];
            bool hasSelection = _selectedOptionIndices.Count > 0;

            if (getMyExperienceContainer != null)
            {
                // Always show "Get My Experience" on last question, 
                // Or if it's multi-select (maybe we need a 'Next' button for multi-select, but for now we just show GetMyExperience on the last screen)
                getMyExperienceContainer.SetActive(isLastQuestion && hasSelection);
            }

            if (backButton != null)
            {
                backButton.gameObject.SetActive(_currentQuestionIndex > 0);
            }
        }

        private void GoToNextQuestion()
        {
            _isTransitioning = false;
            if (questionDataSO != null && _currentQuestionIndex < questionDataSO.questions.Count - 1)
            {
                ShowQuestion(_currentQuestionIndex + 1, 1);
            }
        }

        private void OnLetsGetStartedClicked()
        {
            if (_isTransitioning) return;
            _isTransitioning = true;
            Utilities.VibrationHelper.Vibrate();
            FtueV4StepAnalytics.TrackInteraction(FtueV4SubState.Welcome, FtueV4Interaction.LetsGetStarted);
            ShowQuestion(0, 0);
        }

        private void OnBackClicked()
        {
            CancelInvoke(nameof(GoToNextQuestion));
            _isTransitioning = false;

            Utilities.VibrationHelper.Vibrate();
            TrackQuestionInteraction(FtueV4Interaction.BackQuestion);
            
            if (_currentQuestionIndex > 0)
            {
                int targetIndex = _currentQuestionIndex - 1;
                if (_allSelectedOptions.ContainsKey(targetIndex))
                {
                    _allSelectedOptions[targetIndex].Clear();
                }
                if (_allSelectedOptions.ContainsKey(_currentQuestionIndex))
                {
                    _allSelectedOptions[_currentQuestionIndex].Clear();
                }
                ShowQuestion(targetIndex, -1);
            }
            else if (_currentQuestionIndex == 0)
            {
                if (_allSelectedOptions.ContainsKey(0))
                {
                    _allSelectedOptions[0].Clear();
                }
                ShowWelcomeScreen();
                FtueV4StepAnalytics.TrackStep(FtueV4SubState.Welcome); // back to step 0
            }
        }

        private void OnSkipClicked()
        {
            if (_isTransitioning) return;
            _isTransitioning = true;
            CancelInvoke(nameof(GoToNextQuestion));

            Utilities.VibrationHelper.Vibrate();
            TrackQuestionInteraction(FtueV4Interaction.SkipQuestion);
            if (_currentQuestionIndex >= 0)
            {
                _selectedOptionIndices.Clear();
            }

            if (questionDataSO != null && _currentQuestionIndex < questionDataSO.questions.Count - 1)
            {
                ShowQuestion(_currentQuestionIndex + 1, 1);
            }
            else
            {
                ShowRecommendScreen();
            }
        }

        private void OnGetMyExperienceClicked()
        {
            if (_isTransitioning) return;
            _isTransitioning = true;
            CancelInvoke(nameof(GoToNextQuestion));

            Utilities.VibrationHelper.Vibrate();
            TrackQuestionInteraction(FtueV4Interaction.GetMyExperience);
            ShowRecommendScreen();
        }

        private string _recommendedModeString;

        private void ShowRecommendScreen()
        {
            CancelInvoke(nameof(GoToNextQuestion));
            CompleteAndCleanupSlide();
            _isTransitioning = false;

            if (welcomeScreen != null) welcomeScreen.SetActive(false);
            if (questionScreen != null) questionScreen.SetActive(false);
            if (recommendModeScreen != null) recommendModeScreen.SetActive(true);

            _recommendedModeString = "Relax"; // Default fallback

            if (questionDataSO != null && questionDataSO.questions != null && questionDataSO.questions.Count > 0)
            {
                int calm = 0, relax = 0, focus = 0, sleep = 0;
                bool hasAnySelection = false;

                foreach (var kvp in _allSelectedOptions)
                {
                    int qIndex = kvp.Key;
                    if (qIndex < 0 || qIndex >= questionDataSO.questions.Count) continue;

                    var qData = questionDataSO.questions[qIndex];

                    // For all questions, calculate points
                    if (kvp.Value.Count > 0)
                    {
                        hasAnySelection = true;
                        foreach (int optIndex in kvp.Value)
                        {
                            var opt = qData.options[optIndex];
                            calm += opt.calmPoints;
                            relax += opt.relaxPoints;
                            focus += opt.focusPoints;
                            sleep += opt.sleepPoints;
                        }
                    }
                }

                if (hasAnySelection)
                {
                    int maxScore = relax;
                    _recommendedModeString = "Relax";

                    if (calm > maxScore) { maxScore = calm; _recommendedModeString = "Calm"; }
                    if (focus > maxScore) { maxScore = focus; _recommendedModeString = "Focus"; }
                    if (sleep > maxScore) { maxScore = sleep; _recommendedModeString = "Sleep"; }
                    if (relax > maxScore) { maxScore = relax; _recommendedModeString = "Relax"; }
                }
            }

            TrackRecommendStep();

            if (recommendModeTitle != null)
            {
                // key: "ftue_recommend_title" → "Meet {0} Mode"
                if (_recommendModeTitleLocalized == null) _recommendModeTitleLocalized = LocalizedText.GetOrAdd(recommendModeTitle);
                if (_recommendModeTitleLocalized != null)
                {
                    _recommendModeTitleLocalized.SetText("ftue_recommend_title", TextCaseOption.UpperFirst, _recommendedModeString);
                }
                else
                {
                    recommendModeTitle.text = LocalizationService.Format("ftue_recommend_title", TextCaseOption.UpperFirst, _recommendedModeString);
                }
            }
            
            if (recommendModeIcon != null && modeIcons != null)
            {
                var mapping = modeIcons.Find(m => string.Equals(m.modeName, _recommendedModeString, StringComparison.OrdinalIgnoreCase));
                if (mapping.icon != null)
                {
                    recommendModeIcon.sprite = mapping.icon;
                }
            }

            if (recommendModeDescription != null)
            {
                // key: "ftue_recommend_desc_calm", "ftue_recommend_desc_focus", etc.
                string descKey = $"ftue_recommend_desc_{_recommendedModeString.ToLower()}";
                
                float duration = 1f;
                // float duration = Spiro.Shared.RemoteConfigService.Instance.GetTutoHomeTime();
                
                string displayTime = duration.ToString();

                if (_recommendModeDescLocalized == null) _recommendModeDescLocalized = LocalizedText.GetOrAdd(recommendModeDescription);
                if (_recommendModeDescLocalized != null)
                {
                    _recommendModeDescLocalized.SetText(descKey, TextCaseOption.UpperFirst, displayTime);
                }
                else
                {
                    recommendModeDescription.text = LocalizationService.Format(descKey, TextCaseOption.UpperFirst, displayTime);
                }
            }
        }

        private void OnRecommendContinueClicked()
        {
            Utilities.VibrationHelper.Vibrate();
            GameModeManager.GameMode recommendedGm = GameModeManager.GameMode.None;
            if (Enum.TryParse(_recommendedModeString, out GameModeManager.GameMode gm))
            {
                recommendedGm = gm;
            }

            if (recommendedGm != GameModeManager.GameMode.None)
            {
                GameModeManager.Instance?.SetMode(recommendedGm);

                // If the recommended mode requires a subscription and the user doesn't have one,
                // temporarily unlock it for this upcoming meditation session.
                if (!SubscriptionService.Current.IsModeAllowed(recommendedGm))
                {
                    SubscriptionService.SetTemporaryUnlockedMode(recommendedGm);
                }
            }

            float duration = 1f;
            // float duration = Spiro.Shared.RemoteConfigService.Instance.GetTutoHomeTime();
            
            Spiro.Tutorial.NewFlow.Actions.Action_PureMeditation.OverrideDurationMinutes = duration;

            FtueV4StepAnalytics.TrackInteraction(FtueV4SubState.RecommendMode, FtueV4Interaction.RecommendContinue,
                new Dictionary<string, object>
                {
                    { "recommended_mode", _recommendedModeString },
                    { "minutes",          duration },
                });
            
            // Finish the current module (Action_QuestionFTUE) so the flow can advance to Action_PureMeditation
            FinishPopup();
        }

        // ── ftue_v4 analytics (tutorial_question_step, step_index 0-6 — see FtueV4SubState) ───────

        // question_id / data_category of the question on screen, plus any per-tap fields.
        private Dictionary<string, object> QuestionExtra(int index, Dictionary<string, object> extra = null)
        {
            var payload = extra ?? new Dictionary<string, object>();
            var question = questionDataSO.questions[index];
            payload["question_id"]   = question.questionID;
            payload["data_category"] = question.dataCategory;
            return payload;
        }

        private void TrackQuestionStep(int index)
        {
            var step = FtueV4StepAnalytics.QuestionStep(index);
            if (step == null) return;
            FtueV4StepAnalytics.TrackStep(step.Value, QuestionExtra(index));
        }

        private void TrackQuestionInteraction(string stepName, Dictionary<string, object> extra = null)
        {
            if (questionDataSO == null || _currentQuestionIndex < 0) return;
            var step = FtueV4StepAnalytics.QuestionStep(_currentQuestionIndex);
            if (step == null) return;
            FtueV4StepAnalytics.TrackInteraction(step.Value, stepName, QuestionExtra(_currentQuestionIndex, extra));
        }

        // RecommendMode (6): the computed mode plus the final answer of every question, one param per
        // question keyed by its lowercased questionID (e.g. q01 = "P02", multi-select joined with "+",
        // "skipped" when unanswered) so each answer can be a dashboard dimension.
        private void TrackRecommendStep()
        {
            var extra = new Dictionary<string, object> { { "recommended_mode", _recommendedModeString } };
            int answered = 0, total = 0;
            if (questionDataSO != null && questionDataSO.questions != null)
            {
                total = questionDataSO.questions.Count;
                for (int q = 0; q < total; q++)
                {
                    var question = questionDataSO.questions[q];
                    var ids = new List<string>();
                    if (_allSelectedOptions.TryGetValue(q, out var picked))
                    {
                        var sorted = new List<int>(picked);
                        sorted.Sort();
                        foreach (int opt in sorted)
                            if (opt >= 0 && opt < question.options.Count) ids.Add(question.options[opt].optionID);
                    }
                    if (ids.Count > 0) answered++;
                    string key = string.IsNullOrEmpty(question.questionID) ? $"q{q + 1:00}" : question.questionID.ToLowerInvariant();
                    extra[key] = ids.Count > 0 ? string.Join("+", ids) : "skipped";
                }
            }
            extra["answered_count"] = answered;
            extra["skipped_count"]  = total - answered;
            FtueV4StepAnalytics.TrackStep(FtueV4SubState.RecommendMode, extra);
        }

        private void FinishPopup()
        {
            // You can save the answers here before closing
            LogManager.Log("[QuestionFTUEPopup] Questionnaire finished.");
            
            gameObject.SetActive(false); // Hide popup
            
            if (TutorialSystem.IsUsingNewFlow)
            {
                // autoContinue must be true so the flow automatically executes the next action (Action_PureMeditation)
                TutorialSystem.Instance.CompleteCurrentModule(autoContinue: true);
            }
        }
    }
}
