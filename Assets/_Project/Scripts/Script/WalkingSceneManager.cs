using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;
using Spiro.Shop;
using Spiro.Shared;
using Spiro.Inventory;
using Spiro.Quest;

public class WalkingSceneManager : MonoBehaviour
{
    [SerializeField] private Slider progressSlider;
    [SerializeField] private TextMeshProUGUI progressText;
    [SerializeField] private DailyItemCell[] dailyItems;
    [SerializeField] private Button infoBtn;

    private int _currentStep;
    private int _maxStep;

    private void OnEnable()
    {
        FunnelTrackingService.Instance.SetSceneName("walking_scene");
        if (infoBtn != null) infoBtn.onClick.AddListener(OnInfoBtn);
        // Rebuild the screen if the day rolls over (countdown hits 0) while it's open, so it doesn't
        // keep showing the previous day's progress/claimed state.
        if (DailyManager.Instance != null) DailyManager.Instance.OnDailyReset += Init;
        Init();
    }

    private void OnDisable()
    {
        if (infoBtn != null) infoBtn.onClick.RemoveListener(OnInfoBtn);
        if (DailyManager.Instance != null) DailyManager.Instance.OnDailyReset -= Init;
    }

    private void OnInfoBtn()
    {
        var go = PopupManager.Instance?.GetOrLoad(PopupManager.Information);
        if (go == null) return;
        go.GetComponent<InformationPopup>()?.Show(InformationType.Walking);
        PopupManager.Instance?.LogPopupOpen(PopupManager.Information, "walking_info_button");
    }

    // Claims a single step checkpoint (invoked by that checkpoint's own DailyItemCell claim button,
    // which already vibrated and guarded against already-claimed / not-yet-reached cells). Grants
    // only this checkpoint's reward, shows its result, and flips just that one cell to claimed.
    private void OnClaimStepCheckpoint(int index)
    {
        var daily = DailyManager.Instance;
        var checkpoints = daily?.StepCheckpoints;
        if (checkpoints == null || index < 0 || index >= checkpoints.Length) return;

        var cp = checkpoints[index];
        if (cp.isClaimed || _currentStep < cp.threshold) return; // defensive: re-check eligibility

        int emptySlots = Mathf.Max(0, FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
        if (emptySlots == 0)
        {
            HandleNotification("notification", "not_enough_slot_please_fusion_first");
            return;
        }

        daily.ClaimStepCheckpoint(index);

        // A claim doesn't change the step count, so only this one cell's state moves — no full Init().
        if (index < dailyItems.Length) dailyItems[index].MarkClaimed();

        var rewardType = DailyManager.GetStepRewardType(index);
        var results = ShopManager.Instance?.CreateItems(rewardType, 1)
                      ?? new List<ShopItemResult>();

        string skinName = rewardType == ShopItemType.BoxFishTank
            ? ChestOpenAnimationPopup.SkinFishTank
            : ChestOpenAnimationPopup.SkinFishAndLandscape;

        PlayChestOpenAnimation(skinName, results, () => ShowRewardSummary(results));
    }

    private void PlayChestOpenAnimation(string skinName, List<ShopItemResult> items, Action onCompleted)
    {
        var popupGo = PopupManager.Instance?.GetOrLoad(PopupManager.ChestOpenAnimation);
        if (popupGo != null)
        {
            var popup = popupGo.GetComponent<ChestOpenAnimationPopup>();
            if (popup != null)
            {
                popup.PlayWithRewards(skinName, items, "walking_daily_chest", null, onCompleted);
                return;
            }
        }

        onCompleted?.Invoke();
    }

    private void ShowRewardSummary(List<ShopItemResult> results)
    {
        var go = PopupManager.Instance?.GetOrLoad(PopupManager.BuySummary);
        if (go != null)
        {
            go.SetActive(true);
            PopupManager.Instance?.LogPopupOpen(PopupManager.BuySummary, "walking_daily_reward");
            go.GetComponent<PopupBuySummary>()?.Show(
                "daily_walking_reward",
                results,
                () => PopupManager.Instance?.Hide(PopupManager.BuySummary));
        }
    }

    private void Init()
    {
        var daily = DailyManager.Instance;
        _currentStep = daily != null ? daily.Step : 0;

        var checkpoints = daily?.StepCheckpoints;
        _maxStep = checkpoints != null && checkpoints.Length > 0
            ? checkpoints[checkpoints.Length - 1].threshold
            : 0;

        if (progressSlider != null)
        {
            progressSlider.maxValue = _maxStep;
            float rawProgress = _maxStep > 0 ? (float)_currentStep / _maxStep : 0f;
            progressSlider.value    = SliderHelper.GetDisplayProgress(rawProgress) * _maxStep;
        }

        if (progressText != null)
        {
            progressText.text = $"{_currentStep}/{_maxStep}";
        }

        for (var i = 0; i < dailyItems.Length; i++)
        {
            int threshold = checkpoints != null && i < checkpoints.Length
                ? checkpoints[i].threshold
                : 0;
            bool isClaimed = checkpoints != null && i < checkpoints.Length && checkpoints[i].isClaimed;
            dailyItems[i].SetCheckpoint(threshold, "Steps_Label");
            dailyItems[i].SetClaimHandler(i, OnClaimStepCheckpoint);
            dailyItems[i].SetComplete(_currentStep, isClaimed);
        }
    }
    
    private void HandleNotification(string title, string message)
    {
        if (PopupManager.Instance == null) return;

        var go = PopupManager.Instance.GetOrLoad(PopupManager.Notification);
        if (go == null)
        {
            LogManager.LogWarning("[WalkingSceneManager] NotificationPopup prefab not found — run PopupPrefabsBuilder.");
            return;
        }
        PopupManager.Instance.ShowNotification(title, message, "walking_daily_notification");
    }
}
