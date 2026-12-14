using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;
using Spiro.Shop;
using Spiro.Shared;
using Spiro.Inventory;
using Spiro.Localization;
using Spiro.Quest;

public class StarCoreSceneManager : MonoBehaviour
{
	[SerializeField] private Slider progressSlider;
	[SerializeField] private TextMeshProUGUI progressText;
	[SerializeField] private DailyItemCell[] dailyItems;
	[SerializeField] private Button infoBtn;

	private int _currentStarCore;
	private int _maxStarCore;
	private LocalizedText _progressTextLocalized;

	private void OnEnable()
	{
		FunnelTrackingService.Instance.SetSceneName("star_core_collecting_scene");
		_progressTextLocalized = progressText != null ? progressText.GetComponent<LocalizedText>() : null;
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
		go.GetComponent<InformationPopup>()?.Show(InformationType.StarCore);
		PopupManager.Instance?.LogPopupOpen(PopupManager.Information, "starcore_info_button");
	}

	// Claims a single star-core checkpoint (invoked by that checkpoint's own DailyItemCell claim
	// button, which already vibrated and guarded against already-claimed / not-yet-reached cells).
	// Grants only this checkpoint's reward, shows its result, and flips just that one cell to claimed.
	private void OnClaimStarCoreCheckpoint(int index)
	{
		var daily = DailyManager.Instance;
		var checkpoints = daily?.StarCoreCheckpoints;
		if (checkpoints == null || index < 0 || index >= checkpoints.Length) return;

		var cp = checkpoints[index];
		if (cp.isClaimed || _currentStarCore < cp.threshold) return; // defensive: re-check eligibility

		int emptySlots = Mathf.Max(0, FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
		if (emptySlots == 0)
		{
			HandleNotification("notification", "not_enough_slot_please_fusion_first");
			return;
		}

		daily.ClaimStarCoreCheckpoint(index);

		// A claim doesn't change the star-core count, so only this one cell's state moves — no full Init().
		if (index < dailyItems.Length) dailyItems[index].MarkClaimed();

		var rewardType = DailyManager.GetStarCoreRewardType(index);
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
				popup.PlayWithRewards(skinName, items, "starcore_daily_chest", null, onCompleted);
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
			PopupManager.Instance?.LogPopupOpen(PopupManager.BuySummary, "starcore_daily_reward");
			go.GetComponent<PopupBuySummary>()?.Show(
				"star_core_collecting_reward",
				results,
				() => PopupManager.Instance?.Hide(PopupManager.BuySummary));
		}
	}

	private void Init()
	{
		var daily = DailyManager.Instance;
		_currentStarCore = daily != null ? daily.StarCore : 0;

		var checkpoints = daily?.StarCoreCheckpoints;
		_maxStarCore = checkpoints != null && checkpoints.Length > 0
			? checkpoints[checkpoints.Length - 1].threshold
			: 0;

		if (progressSlider != null)
		{
			progressSlider.maxValue = _maxStarCore;
			float rawProgress = _maxStarCore > 0 ? (float)_currentStarCore / _maxStarCore : 0f;
			progressSlider.value    = SliderHelper.GetDisplayProgress(rawProgress) * _maxStarCore;
		}

		if (progressText != null)
		{
			if (_progressTextLocalized != null) _progressTextLocalized.SetText("star_core_progress", _currentStarCore, _maxStarCore);
			else progressText.text = LocalizationService.Format("star_core_progress", _currentStarCore, _maxStarCore);
		}

		for (var i = 0; i < dailyItems.Length; i++)
		{
			int threshold = checkpoints != null && i < checkpoints.Length
				? checkpoints[i].threshold
				: 0;
			bool isClaimed = checkpoints != null && i < checkpoints.Length && checkpoints[i].isClaimed;
			dailyItems[i].SetCheckpoint(threshold, "Star_Core_Label");
			dailyItems[i].SetClaimHandler(i, OnClaimStarCoreCheckpoint);
			dailyItems[i].SetComplete(_currentStarCore, isClaimed);
		}
	}
	
	private void HandleNotification(string title, string message)
	{
		if (PopupManager.Instance == null) return;

		var go = PopupManager.Instance.GetOrLoad(PopupManager.Notification);
		if (go == null)
		{
			LogManager.LogWarning("[StarCoreSceneManager] NotificationPopup prefab not found — run PopupPrefabsBuilder.");
			return;
		}
		PopupManager.Instance.ShowNotification(title, message, "starcore_daily_notification");
	}
}