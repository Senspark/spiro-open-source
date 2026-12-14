using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Spiro.Localization;
using Spiro.Meditation;
using Spiro.Shared;
using Spiro.Shop;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

namespace Spiro.Quest
{
    /// <summary>
    /// Controller for QuestScene (`Assets/_Project/Resources/Prefabs/Scene/QuestScene.prefab`).
    /// All UI references are wired via [SerializeField] in QuestScene.prefab (no runtime Find/GetComponentInChildren).
    /// Drives:
    /// 1. Header ("Quest" + Back button)
    /// 2. Monthly Quest card (Month name, days remaining countdown, monthly Quest Points progress bar, character illustration, claim button)
    /// 3. Daily Quests section (hours/mins countdown, QuestStreakWidget, 3 QuestItemCell slots)
    /// 4. Friend Suggestions section at the bottom (horizontal scroll reusing FriendItem + FindFriendCache, auto-hidden when offline or empty)
    /// </summary>
    public class QuestSceneManager : MonoBehaviour
    {
        private const string NoConnectionTitleKey = "no_connection_title";
        private const string NoConnectionMessageKey = "no_connection_message";

        [Header("Header")]
        [SerializeField] private ButtonHandler backButton;
        [SerializeField] private TMP_Text headerTitleText;
        [SerializeField] private LocalizedText headerTitleLocalized;
        [SerializeField] private RectTransform diamondPos;

        [Header("Monthly Quest Section")]
        [SerializeField] private TMP_Text monthlyTitleText;
        [SerializeField] private LocalizedText monthlyTitleLocalized;
        [SerializeField] private TMP_Text monthlyCountdownText;
        [SerializeField] private LocalizedText monthlyCountdownLocalized;
        [SerializeField] private TMP_Text monthlyGoalDescText;
        [SerializeField] private LocalizedText monthlyGoalDescLocalized;
        [SerializeField] private Slider monthlyProgressSlider;
        [SerializeField] private Image monthlyProgressFillImage;
        [SerializeField] private TMP_Text monthlyProgressText;
        [SerializeField] private Image monthlyMascotImage;
        [SerializeField] private Button monthlyMascotButton;
        [Tooltip("Ảnh Mascot cho từng tháng (Phần tử 0 = Tháng 1, Phần tử 1 = Tháng 2, ..., Phần tử 11 = Tháng 12)")]
        [SerializeField] private Sprite[] monthlyMascotSprites = new Sprite[12];

        [Header("Daily Quests Section")]
        [SerializeField] private TMP_Text dailySectionTitleText;
        [SerializeField] private LocalizedText dailySectionTitleLocalized;
        [SerializeField] private TMP_Text dailyCountdownText;
        [SerializeField] private LocalizedText dailyCountdownLocalized;
        [SerializeField] private QuestStreakWidget streakWidget;
        [SerializeField] private QuestItemCell[] dailyQuestCells;

        [Header("Main Scroll View")]
        [SerializeField] private ScrollRect mainScrollRect;

        [Header("Chest Animation")]
        [SerializeField] private ChestOpenAnimationPopup chestOpenPopup;

        [Header("Friend Suggestions Section")]
        [SerializeField] private GameObject friendSuggestionsRoot;
        [SerializeField] private TMP_Text friendSuggestionsTitleText;
        [SerializeField] private LocalizedText friendSuggestionsTitleLocalized;
        [SerializeField] private Button seeAllFriendsButton;
        [SerializeField] private TMP_Text seeAllFriendsText;
        [SerializeField] private LocalizedText seeAllFriendsLocalized;
        [SerializeField] private ScrollRect friendScrollRect;
        [SerializeField] private List<FriendItem> friendItems = new List<FriendItem>();

        [Header("Quest Icons (Serialized Sprites)")]
        [SerializeField] private Sprite starCoreQuestIcon;
        [SerializeField] private Sprite focusQuestIcon;
        [SerializeField] private Sprite calmQuestIcon;
        [SerializeField] private Sprite sleepQuestIcon;
        [SerializeField] private Sprite anyModeQuestIcon;

        private readonly HashSet<string> _dismissedGuestNames = new HashSet<string>();
        private float _nextCountdownTickTime;
        private Coroutine _scrollLockCoroutine;

        private struct DailySectionSiblingLayout
        {
            public RectTransform rect;
            public float origAnchorMinY;
            public float origAnchorMaxY;
            public bool isBelowStreak;
        }

        private bool _dailyLayoutCached;
        private bool _isStreakWidgetCollapsed;
        private RectTransform _dailyQuestsSectionRt;
        private RectTransform _contentAreaRt;
        private float _origDailySectionHeight;
        private float _origContentHeight;
        private float _streakRemovedHeight;
        private readonly List<DailySectionSiblingLayout> _dailySectionSiblings = new List<DailySectionSiblingLayout>();

        private void Start()
        {
            if (backButton != null)
                backButton.SetActionId(ButtonActionId.NavigateBackInStack);
            if (seeAllFriendsButton != null)
                seeAllFriendsButton.onClick.AddListener(OnSeeAllFriendsClicked);
            if (monthlyMascotButton == null && monthlyMascotImage != null)
            {
                monthlyMascotButton = monthlyMascotImage.GetComponent<Button>();
                if (monthlyMascotButton == null)
                    monthlyMascotButton = monthlyMascotImage.gameObject.AddComponent<Button>();
            }
            if (monthlyMascotButton != null)
                monthlyMascotButton.onClick.AddListener(OnMonthlyMascotClicked);
            if (monthlyMascotImage != null)
                monthlyMascotImage.raycastTarget = true;

            UpdateScrollLock();
        }

        private void OnDestroy()
        {
            if (seeAllFriendsButton != null)
                seeAllFriendsButton.onClick.RemoveListener(OnSeeAllFriendsClicked);
            if (monthlyMascotButton != null)
                monthlyMascotButton.onClick.RemoveListener(OnMonthlyMascotClicked);
        }

        private void OnEnable()
        {
            FunnelTrackingService.Instance?.SetSceneName("quest_scene");
            if (backButton != null)
                backButton.SetActionId(ButtonActionId.NavigateBackInStack);

            var qm = QuestManager.EnsureInstance();
            if (qm != null)
            {
                qm.OnQuestStateChanged += RefreshAll;
                qm.CheckAndResetUtcPeriods(syncStarCoreFromDaily: true);
            }
            LocalizationService.OnLanguageChanged += RefreshAll;

            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.QuestSceneOpened, new Dictionary<string, object>
            {
                { "monthly_points", qm != null ? qm.MonthlyQuestPoints : 0 },
                { "utc_day", qm != null ? qm.CurrentDayUtcString : "" }
            });

            RefreshAll();
            RefreshFriendSuggestionsOnEnable();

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

            if (QuestManager.Instance != null)
            {
                QuestManager.Instance.OnQuestStateChanged -= RefreshAll;
            }
            LocalizationService.OnLanguageChanged -= RefreshAll;
        }

        private void Update()
        {
            if (Time.unscaledTime >= _nextCountdownTickTime)
            {
                _nextCountdownTickTime = Time.unscaledTime + 1f;
                QuestManager.EnsureInstance()?.CheckAndResetUtcPeriods(syncStarCoreFromDaily: false);
                RefreshCountdowns();
                SyncStreakWidgetVisibilityIfChanged();
            }
        }

        public void RefreshAll()
        {
            var qm = QuestManager.EnsureInstance();
            if (qm == null) return;

            var db = qm.Database;
            if (db == null) return;

            // Header
            if (headerTitleLocalized != null)
            {
                headerTitleLocalized.SetText("quest_header_title", TextCaseOption.UpperFirst);
            }
            else if (headerTitleText != null)
            {
                headerTitleText.text = LocalizationService.Resolve("quest_header_title", TextCaseOption.UpperFirst) ?? "Quest";
            }

            // Monthly Quest Section
            int currentMonth = qm.EffectiveUtcNow.Month;
            string monthKey = $"quest_month_{currentMonth}";
            if (monthlyTitleLocalized != null)
            {
                monthlyTitleLocalized.SetText(monthKey, TextCaseOption.UpperFirst);
            }
            else if (monthlyTitleText != null)
            {
                monthlyTitleText.text = LocalizationService.Resolve(monthKey, TextCaseOption.UpperFirst) ?? $"{qm.EffectiveUtcNow:MMMM} Quest";
            }

            int targetMonthly = Mathf.Max(1, qm.MonthlyTargetQuestPoints);
            int currentMonthly = Mathf.Clamp(qm.MonthlyQuestPoints, 0, targetMonthly);

            if (monthlyGoalDescLocalized != null)
            {
                monthlyGoalDescLocalized.SetText("quest_monthly_goal_desc", TextCaseOption.UpperFirst, targetMonthly);
            }
            else if (monthlyGoalDescText != null)
            {
                monthlyGoalDescText.text = LocalizationService.Format("quest_monthly_goal_desc", TextCaseOption.UpperFirst, targetMonthly);
            }

            float monthlyNorm = Mathf.Clamp01((float)currentMonthly / targetMonthly);
            if (monthlyProgressSlider != null)
            {
                monthlyProgressSlider.minValue = 0f;
                monthlyProgressSlider.maxValue = 1f;
                monthlyProgressSlider.value = monthlyNorm;
            }
            if (monthlyProgressFillImage != null)
            {
                monthlyProgressFillImage.fillAmount = monthlyNorm;
            }
            if (monthlyProgressText != null)
            {
                monthlyProgressText.text = $"{currentMonthly} / {targetMonthly}";
            }

            // Monthly Mascot Image
            int monthIdx = currentMonth - 1;
            if (monthlyMascotImage != null && monthlyMascotSprites != null && monthIdx >= 0 && monthIdx < monthlyMascotSprites.Length)
            {
                var sprite = monthlyMascotSprites[monthIdx];
                if (sprite != null)
                    monthlyMascotImage.sprite = sprite;
            }

            // Daily Quests Section
            if (dailySectionTitleLocalized != null)
            {
                dailySectionTitleLocalized.SetText("quest_daily_section_title", TextCaseOption.UpperFirst);
            }
            else if (dailySectionTitleText != null)
            {
                dailySectionTitleText.text = LocalizationService.Resolve("quest_daily_section_title", TextCaseOption.UpperFirst) ?? "Daily Quests";
            }

            ApplyStreakWidgetVisibilityAndLayout();
            if (streakWidget != null && streakWidget.gameObject.activeSelf)
                streakWidget.Refresh();

            var slots = qm.DailySlots;
            if (dailyQuestCells != null)
            {
                for (int i = 0; i < dailyQuestCells.Length; i++)
                {
                    var cell = dailyQuestCells[i];
                    if (cell == null) continue;

                    if (slots != null && i < slots.Count)
                    {
                        var slot = slots[i];
                        var def = db.GetQuest(slot.questId);
                        Sprite iconOverride = GetIconForQuest(def);
                        cell.Bind(i, slot, def, OnClaimDailyChest, iconOverride);
                    }
                    else
                    {
                        cell.gameObject.SetActive(false);
                    }
                }
            }

            RefreshCountdowns();
            UpdateScrollLock();
        }

        private static bool ShouldHideStreakWidget()
        {
            return StreakManager.Instance != null && StreakManager.Instance.HasReceivedTutorialStreakToday();
        }

        private void CacheDailySectionLayoutIfNeeded()
        {
            if (_dailyLayoutCached || streakWidget == null) return;

            var streakRt = streakWidget.transform as RectTransform;
            _dailyQuestsSectionRt = streakRt != null ? streakRt.parent as RectTransform : null;
            if (_dailyQuestsSectionRt == null) return;

            _contentAreaRt = _dailyQuestsSectionRt.parent as RectTransform;
            _origDailySectionHeight = _dailyQuestsSectionRt.sizeDelta.y;
            _origContentHeight = _contentAreaRt != null ? _contentAreaRt.sizeDelta.y : 0f;
            if (_origDailySectionHeight <= 0f) return;

            _dailySectionSiblings.Clear();
            float highestBelowMaxY = float.MinValue;

            for (int i = 0; i < _dailyQuestsSectionRt.childCount; i++)
            {
                var childRt = _dailyQuestsSectionRt.GetChild(i) as RectTransform;
                if (childRt == null || childRt == streakRt) continue;

                bool isBelow = childRt.anchorMax.y < streakRt.anchorMax.y;
                if (isBelow && childRt.anchorMax.y > highestBelowMaxY)
                    highestBelowMaxY = childRt.anchorMax.y;

                _dailySectionSiblings.Add(new DailySectionSiblingLayout
                {
                    rect = childRt,
                    origAnchorMinY = childRt.anchorMin.y,
                    origAnchorMaxY = childRt.anchorMax.y,
                    isBelowStreak = isBelow,
                });
            }

            // Distance from StreakWidgetCard's top to the top of the sibling directly below it
            // collapses both the card and its bottom gap so DailyQuestItems moves straight into place.
            float removedAnchorSpan = highestBelowMaxY > float.MinValue
                ? streakRt.anchorMax.y - highestBelowMaxY
                : streakRt.anchorMax.y - streakRt.anchorMin.y;

            _streakRemovedHeight = Mathf.Max(0f, removedAnchorSpan * _origDailySectionHeight);
            _isStreakWidgetCollapsed = false;
            _dailyLayoutCached = true;
        }

        private void ApplyStreakWidgetVisibilityAndLayout()
        {
            if (streakWidget == null) return;

            CacheDailySectionLayoutIfNeeded();

            bool shouldHide = ShouldHideStreakWidget();
            if (streakWidget.gameObject.activeSelf == shouldHide)
                streakWidget.gameObject.SetActive(!shouldHide);

            if (!_dailyLayoutCached || _dailyQuestsSectionRt == null || _streakRemovedHeight <= 0f)
                return;

            if (shouldHide == _isStreakWidgetCollapsed)
                return;

            _isStreakWidgetCollapsed = shouldHide;

            if (shouldHide)
            {
                float newHeight = Mathf.Max(1f, _origDailySectionHeight - _streakRemovedHeight);
                _dailyQuestsSectionRt.sizeDelta = new Vector2(_dailyQuestsSectionRt.sizeDelta.x, newHeight);
                if (_contentAreaRt != null)
                    _contentAreaRt.sizeDelta = new Vector2(_contentAreaRt.sizeDelta.x, Mathf.Max(1f, _origContentHeight - _streakRemovedHeight));

                foreach (var s in _dailySectionSiblings)
                {
                    if (s.rect == null) continue;
                    // Recompute proportional anchors against the collapsed parent height so every
                    // sibling retains its exact original pixel height while those below shift up.
                    float topPx = (1f - s.origAnchorMaxY) * _origDailySectionHeight;
                    float botPx = (1f - s.origAnchorMinY) * _origDailySectionHeight;
                    if (s.isBelowStreak)
                    {
                        topPx -= _streakRemovedHeight;
                        botPx -= _streakRemovedHeight;
                    }

                    var min = s.rect.anchorMin;
                    var max = s.rect.anchorMax;
                    min.y = 1f - (botPx / newHeight);
                    max.y = 1f - (topPx / newHeight);
                    s.rect.anchorMin = min;
                    s.rect.anchorMax = max;
                }
            }
            else
            {
                _dailyQuestsSectionRt.sizeDelta = new Vector2(_dailyQuestsSectionRt.sizeDelta.x, _origDailySectionHeight);
                if (_contentAreaRt != null)
                    _contentAreaRt.sizeDelta = new Vector2(_contentAreaRt.sizeDelta.x, _origContentHeight);

                foreach (var s in _dailySectionSiblings)
                {
                    if (s.rect == null) continue;
                    var min = s.rect.anchorMin;
                    var max = s.rect.anchorMax;
                    min.y = s.origAnchorMinY;
                    max.y = s.origAnchorMaxY;
                    s.rect.anchorMin = min;
                    s.rect.anchorMax = max;
                }
            }

            if (_contentAreaRt != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(_contentAreaRt);
        }

        private void SyncStreakWidgetVisibilityIfChanged()
        {
            if (streakWidget == null) return;

            bool shouldHide = ShouldHideStreakWidget();
            if (shouldHide == _isStreakWidgetCollapsed && streakWidget.gameObject.activeSelf != shouldHide)
                return;

            ApplyStreakWidgetVisibilityAndLayout();
            if (!shouldHide)
                streakWidget.Refresh();
            UpdateScrollLock();
        }

        private Sprite GetIconForQuest(QuestDefinition def)
        {
            if (def == null) return null;
            var resolved = def.ResolveIcon();
            if (resolved != null) return resolved;
            if (def.metric == QuestMetricType.EARN_STAR_CORES && starCoreQuestIcon != null)
                return starCoreQuestIcon;
            if ((def.metric == QuestMetricType.SUM_COMPLETED_DURATION_SECONDS
                 || def.metric == QuestMetricType.SINGLE_MODE_SESSION_DURATION_SECONDS)
                && focusQuestIcon != null)
                return focusQuestIcon;
            if (def.requireSpecificMode)
            {
                if (def.targetMode == GameModeManager.GameMode.Focus && focusQuestIcon != null)
                    return focusQuestIcon;
                if (def.targetMode == GameModeManager.GameMode.Calm && calmQuestIcon != null)
                    return calmQuestIcon;
                if (def.targetMode == GameModeManager.GameMode.Sleep && sleepQuestIcon != null)
                    return sleepQuestIcon;
            }
            return anyModeQuestIcon;
        }

        private void RefreshCountdowns()
        {
            var qm = QuestManager.EnsureInstance();
            if (qm == null) return;

            // Monthly countdown (days left if >= 1 day, otherwise hours left)
            TimeSpan monthRem = qm.TimeUntilNextUtcMonth;
            if (monthlyCountdownLocalized != null || monthlyCountdownText != null)
            {
                if (monthRem.TotalDays >= 1.0)
                {
                    int daysLeft = Mathf.Max(1, Mathf.CeilToInt((float)monthRem.TotalDays));
                    if (monthlyCountdownLocalized != null)
                        monthlyCountdownLocalized.SetText("newsfeed_time_days", TextCaseOption.UpperFirst, daysLeft);
                    else if (monthlyCountdownText != null)
                        monthlyCountdownText.text = LocalizationService.Format("newsfeed_time_days", TextCaseOption.UpperFirst, daysLeft);
                }
                else
                {
                    int hoursLeft = Mathf.Max(1, Mathf.CeilToInt((float)monthRem.TotalHours));
                    string unit = LocalizationService.Resolve("hours", TextCaseOption.UpperFirst) ?? "hours";
                    string formatted = $"{hoursLeft} {unit}";
                    if (monthlyCountdownText != null)
                        monthlyCountdownText.text = formatted;
                    else if (monthlyCountdownLocalized != null && monthlyCountdownLocalized.TryGetComponent<TMP_Text>(out var tmp))
                        tmp.text = formatted;
                }
            }

            // Daily countdown (hours left if >= 1 hour, otherwise minutes left)
            TimeSpan dayRem = qm.TimeUntilNextUtcDay;
            if (dailyCountdownLocalized != null || dailyCountdownText != null)
            {
                if (dayRem.TotalHours >= 1.0)
                {
                    int hoursLeft = Mathf.Max(1, Mathf.CeilToInt((float)dayRem.TotalHours));
                    string unit = LocalizationService.Resolve("hours", TextCaseOption.UpperFirst) ?? "hours";
                    string formatted = $"{hoursLeft} {unit}";
                    if (dailyCountdownText != null)
                        dailyCountdownText.text = formatted;
                    else if (dailyCountdownLocalized != null && dailyCountdownLocalized.TryGetComponent<TMP_Text>(out var tmp))
                        tmp.text = formatted;
                }
                else
                {
                    int minsLeft = Mathf.Max(1, Mathf.CeilToInt((float)dayRem.TotalMinutes));
                    string unit = LocalizationService.Resolve("mins", TextCaseOption.UpperFirst) ?? "mins";
                    string formatted = $"{minsLeft} {unit}";
                    if (dailyCountdownText != null)
                        dailyCountdownText.text = formatted;
                    else if (dailyCountdownLocalized != null && dailyCountdownLocalized.TryGetComponent<TMP_Text>(out var tmp))
                        tmp.text = formatted;
                }
            }
        }

        private void OnClaimDailyChest(int slotIndex)
        {
            var qm = QuestManager.EnsureInstance();
            if (qm == null) return;

            if (qm.ClaimDailyChest(slotIndex, out var results, out var errorKey))
            {
                if (dailyQuestCells != null && slotIndex >= 0 && slotIndex < dailyQuestCells.Length)
                    dailyQuestCells[slotIndex]?.MarkClaimed();

                string rewardStr = qm.DailySlots != null && slotIndex < qm.DailySlots.Count
                    ? qm.DailySlots[slotIndex].rewardStr
                    : "";
                string skinName = ChestOpenAnimationPopup.ResolveSkin(rewardStr, results);

                PlayChestOpenWithRewards(skinName, results, "quest_daily_chest_reward");
            }
            else if (!string.IsNullOrEmpty(errorKey))
            {
                PopupManager.Instance?.ShowNotification("notification", errorKey, "quest_daily_chest_notification");
            }
        }

        private RectTransform ResolveDiamondPos()
        {
            if (diamondPos != null) return diamondPos;
            var tokenDisplay = GetComponentInChildren<TokenDisplay>(true);
            if (tokenDisplay != null) return tokenDisplay.GetComponent<RectTransform>();
            var tokenTrans = transform.Find("Header/BGLine/Token") ?? transform.Find("BGLine/Token");
            return tokenTrans as RectTransform;
        }

        private void PlayChestOpenWithRewards(string skinName, List<ShopItemResult> results, string source, Action onCompleted = null)
        {
            var dPos = ResolveDiamondPos();

            if (chestOpenPopup != null)
            {
                chestOpenPopup.PlayWithRewards(skinName, results, source, dPos, onCompleted);
                return;
            }

            var popupGo = PopupManager.Instance?.GetOrLoad(PopupManager.ChestOpenAnimation);
            if (popupGo != null)
            {
                var popup = popupGo.GetComponent<ChestOpenAnimationPopup>();
                if (popup != null)
                {
                    popup.PlayWithRewards(skinName, results, source, dPos, onCompleted);
                    return;
                }
            }

            // Fallback nếu không có popup rương: hiện thẳng ItemAnimationPopup
            PopupManager.Instance?.ShowChestItemAnimation(results, source, diamondTarget: dPos, onComplete: onCompleted);
        }

        private void PlayChestOpenAnimation(string skinName, Action onCompleted)
        {
            PlayChestOpenWithRewards(skinName, null, "quest_chest", onCompleted);
        }

        public void PreviewChestAnimation(string skinName = null)
        {
            if (string.IsNullOrEmpty(skinName))
                skinName = ChestOpenAnimationPopup.SkinDiamond;

            PlayChestOpenAnimation(skinName, () =>
            {
                LogManager.Log($"[QuestSceneManager] Chest open preview finished for skin: {skinName}");
            });
        }

        private void ShowRewardSummaryPopup(List<ShopItemResult> results, string source)
        {
            if (results == null || results.Count == 0) return;

            var go = PopupManager.Instance?.GetOrLoad(PopupManager.BuySummary);
            if (go != null)
            {
                go.SetActive(true);
                PopupManager.Instance?.LogPopupOpen(PopupManager.BuySummary, source);
                go.GetComponent<PopupBuySummary>()?.Show(
                    "congratulations",
                    results,
                    () => PopupManager.Instance?.Hide(PopupManager.BuySummary));
            }
        }

        private void OnBackClicked()
        {
            VibrationHelper.Vibrate();
            if (GameNavigationService.Instance != null)
                GameNavigationService.Instance.GoBackInStack();
            else if (PopupManager.Instance != null)
                PopupManager.Instance.Hide(PopupManager.QuestScene);
            else
                gameObject.SetActive(false);
        }

        public void Close()
        {
            OnBackClicked();
        }

        // ── Friend Suggestions (Horizontal Scroll at bottom) ──────────────────

        private static bool HasInternetConnection()
            => !CheatManager.IsForceNoConnection()
               && Application.internetReachability != NetworkReachability.NotReachable;

        private void RefreshFriendSuggestionsOnEnable()
        {
            _dismissedGuestNames.Clear();

            if (friendSuggestionsTitleLocalized != null)
            {
                friendSuggestionsTitleLocalized.SetText("friend_suggestions", TextCaseOption.UpperFirst);
            }
            else if (friendSuggestionsTitleText != null)
            {
                friendSuggestionsTitleText.text = LocalizationService.Resolve("friend_suggestions", TextCaseOption.UpperFirst) ?? "Friend Suggestions";
            }

            if (seeAllFriendsLocalized != null)
            {
                seeAllFriendsLocalized.SetText("see_all", TextCaseOption.UpperFirst);
            }
            else if (seeAllFriendsText != null)
            {
                seeAllFriendsText.text = LocalizationService.Resolve("see_all", TextCaseOption.UpperFirst) ?? "See All";
            }

            if (!HasInternetConnection())
            {
                if (friendSuggestionsRoot != null)
                    friendSuggestionsRoot.SetActive(false);
                return;
            }

            if (FindFriendCache.HasResult)
            {
                RenderFriendSuggestions(FindFriendCache.Users);
            }
            else
            {
                _ = FetchAndRenderFriendsAsync();
            }
        }

        private async Task FetchAndRenderFriendsAsync()
        {
            if (ServerApiCall.Instance == null)
            {
                if (friendSuggestionsRoot != null) friendSuggestionsRoot.SetActive(false);
                return;
            }

            var resp = await ServerApiCall.Instance.FindFriend();
            if (!isActiveAndEnabled) return;

            if (resp.Success && resp.Data != null)
            {
                FindFriendCache.Set(resp.Data);
                RenderFriendSuggestions(FindFriendCache.Users);
            }
            else if (FindFriendCache.HasResult)
            {
                RenderFriendSuggestions(FindFriendCache.Users);
            }
            else
            {
                if (friendSuggestionsRoot != null) friendSuggestionsRoot.SetActive(false);
            }
        }

        private void RenderFriendSuggestions(IReadOnlyList<FindFriendUser> users)
        {
            // Remove any null items that were unassigned in Inspector
            friendItems.RemoveAll(x => x == null);

            // Fallback: if list is empty, find items in content hierarchy
            if (friendItems.Count == 0 && friendScrollRect != null && friendScrollRect.content != null)
            {
                var found = friendScrollRect.content.GetComponentsInChildren<FriendItem>(true);
                if (found != null && found.Length > 0)
                {
                    friendItems.AddRange(found);
                }
            }

            foreach (var item in friendItems)
            {
                if (item != null) item.gameObject.SetActive(false);
            }

            if (users == null || friendItems.Count == 0)
            {
                if (friendSuggestionsRoot != null) friendSuggestionsRoot.SetActive(false);
                return;
            }

            int filled = 0;
            foreach (var user in users)
            {
                if (user == null || user.IsFollowing) continue;
                if (!string.IsNullOrEmpty(user.GuestName) && _dismissedGuestNames.Contains(user.GuestName)) continue;

                FriendItem slotItem = null;
                if (filled < friendItems.Count)
                {
                    slotItem = friendItems[filled];
                }
                else if (friendItems.Count > 0 && friendItems[0] != null)
                {
                    slotItem = Instantiate(friendItems[0], friendItems[0].transform.parent);
                    friendItems.Add(slotItem);
                }

                if (slotItem != null)
                {
                    slotItem.Bind(user, OnFriendItemDismissed);
                    filled++;
                }
            }

            if (friendSuggestionsRoot != null)
                friendSuggestionsRoot.SetActive(filled > 0);

            if (friendScrollRect != null)
            {
                friendScrollRect.StopMovement();
                friendScrollRect.normalizedPosition = new Vector2(0f, 1f);
            }

            UpdateScrollLock();
        }

        private void OnFriendItemDismissed(FriendItem item)
        {
            if (item == null) return;
            var guestName = item.GuestName;
            if (!string.IsNullOrEmpty(guestName))
            {
                FindFriendCache.Remove(guestName);
                _dismissedGuestNames.Add(guestName);
            }

            item.gameObject.SetActive(false);
            item.transform.SetAsLastSibling();

            var excluded = new HashSet<string>(_dismissedGuestNames);
            foreach (var slot in friendItems)
            {
                if (slot != null && slot.gameObject.activeSelf && !string.IsNullOrEmpty(slot.GuestName))
                    excluded.Add(slot.GuestName);
            }

            var next = PopupFindFriend.PickNextSuggestion(FindFriendCache.Users, excluded);
            if (next != null)
            {
                item.Bind(next, OnFriendItemDismissed);
            }
            else
            {
                bool anyActive = false;
                foreach (var slot in friendItems)
                {
                    if (slot != null && slot.gameObject.activeSelf)
                    {
                        anyActive = true;
                        break;
                    }
                }
                if (!anyActive && friendSuggestionsRoot != null)
                    friendSuggestionsRoot.SetActive(false);
            }
        }

        private void OnSeeAllFriendsClicked()
        {
            VibrationHelper.Vibrate();
            if (!HasInternetConnection())
            {
                PopupManager.Instance?.ShowNotification(NoConnectionTitleKey, NoConnectionMessageKey, "quest_find_friend");
                return;
            }
            if (!FindFriendCache.HasResult) return;
            GameNavigationService.Instance?.GoToFindFriendSeeAll();
        }

        private void OnMonthlyMascotClicked()
        {
            VibrationHelper.Vibrate();
            GameNavigationService.Instance?.GoToMonthlyBadgeScene();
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
            if (mainScrollRect == null)
            {
                var allScrolls = GetComponentsInChildren<ScrollRect>(true);
                foreach (var sr in allScrolls)
                {
                    if (sr != friendScrollRect && sr.vertical)
                    {
                        mainScrollRect = sr;
                        break;
                    }
                }
            }

            if (mainScrollRect == null || mainScrollRect.content == null) return;

            Canvas.ForceUpdateCanvases();

            RectTransform content = mainScrollRect.content;
            RectTransform viewport = mainScrollRect.viewport != null
                ? mainScrollRect.viewport
                : (RectTransform)mainScrollRect.transform;

            if (viewport == null) return;

            // Find the bottom-most active card to measure actual visual height
            Transform bottomTarget = null;
            if (friendSuggestionsRoot != null && friendSuggestionsRoot.activeInHierarchy)
            {
                bottomTarget = friendSuggestionsRoot.transform;
            }
            else
            {
                var dqs = content.Find("DailyQuestsSection");
                if (dqs != null)
                {
                    bottomTarget = dqs;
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
            mainScrollRect.vertical = needsScroll;

            if (!needsScroll)
            {
                mainScrollRect.StopMovement();
                mainScrollRect.verticalNormalizedPosition = 1f;
            }
        }

        private IEnumerator CoUpdateScrollLockNextFrame()
        {
            yield return null;
            UpdateScrollLock();
        }
    }
}
