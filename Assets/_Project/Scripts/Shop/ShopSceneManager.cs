using System;
using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Shared;
using Spiro.Shared.UI;
using Spiro.Localization;
using Spiro.Meditation;
using Spiro.Quest;
using Utilities;

namespace Spiro.Shop
{
	public class ShopSceneManager : MonoBehaviour
	{
		[SerializeReference] private IconConfig iconConfig;
		[SerializeField] private RectTransform diamondPos;
		
		[Header("Shop Item Rows")]
		[SerializeField] private GameObject subscriptionItem;
		[SerializeField] private Button subscriptionButton;
		[SerializeField] private GameObject meditationPackRow;
		[SerializeField] private Button meditationPackButton;
		[SerializeField] private ScrollRect shopScrollRect;
		[SerializeField] private TMP_Text meditationPackPriceText;
		[SerializeField] private TMP_Text meditationPackNameText;

		[Header("Unit Item Grid")]
		[SerializeField] private Transform unitItemGrid;
		
		[Header("Prefabs")]
		[SerializeField] private GameObject diamondPackItem;
		[SerializeField] private GameObject unitShopItem;
		[SerializeField] private GameObject streakFreezeItem;

		// ── Dynamically instantiated grid cells ───────────────────────────────
		private List<DiamondPackCell> _diamondCells;
		private List<ShopUnitCell>    _fishTankCells;
		private List<ShopUnitCell>    _fishCells;
		private List<ShopUnitCell>    _landscapeCells;
		private List<ShopUnitCell>    _boxFishTankCells;
		private List<ShopUnitCell>    _boxFishLandscapeCells;
		private List<ShopUnitCell>    _streakFreezeCells;

        // ShopItemType -> localization key, for the purchase-summary title ("ALL X MINTED").
        // Preserves the exact content iconConfig.GetLabel(type) used to fuzzy-match before
        // LocalizationService.Resolve became a pure key lookup — all 6 keys already exist in
        // en.json/vi.json with matching content (see docs/localization.md).
        private static readonly Dictionary<ShopItemType, string> ShopItemTypeKeys = new()
        {
            { ShopItemType.FishTank, "fish_tank" },
            { ShopItemType.Fish, "fish" },
            { ShopItemType.Landscape, "landscape" },
            { ShopItemType.BoxFishTank, "box_fish_tank" },
            { ShopItemType.BoxFishLandscape, "box_fish_landscape" },
            { ShopItemType.Diamond, "diamond" },
        };

        // ── Internal state ────────────────────────────────────────────────────
        private bool _enableMeditation;
        private ShopItemType _lastPurchasedType;
        private List<ShopItemResult> _lastPurchasedItems;
        private int _pendingItemPrice;
        private string _pendingItemCurrency;

		private LocalizedText _meditationPackNameLocalized;
		private LocalizedText _meditationPackPriceLocalized;

		// The currently-active shop screen (there is only ever one), plus a request flag used when the
		// shop isn't active yet (e.g. GoToShop from the BuyDiamondPopup) so the scroll runs on next open.
		private static ShopSceneManager _active;
		private static bool _pendingScrollToDiamond;

		// ── Unity lifecycle ───────────────────────────────────────────────────
		private void Start()
		{
			_meditationPackNameLocalized = meditationPackNameText != null ? meditationPackNameText.GetComponent<LocalizedText>() : null;
			_meditationPackPriceLocalized = meditationPackPriceText != null ? meditationPackPriceText.GetComponent<LocalizedText>() : null;

			if (ShopManager.Instance != null)
			{
				ShopManager.Instance.OnBuySuccess       += HandleBuySuccess;
				ShopManager.Instance.OnBuyBundleSuccess += HandleBuyBundleSuccess;
				ShopManager.Instance.OnNotification     += HandleNotification;
				ShopManager.Instance.OnLoadingChanged   += HandleLoadingChanged;
				ShopManager.Instance.OnDiamondAdSuccess += HandleDiamondAdSuccess;
				ShopManager.Instance.OnDiamondBuySuccess += HandleDiamondBuySuccess;
			}

			if (SubscriptionService.Instance != null)
				SubscriptionService.Instance.OnSubscriptionChanged += HandleSubscriptionChanged;

			meditationPackButton.onClick.AddListener(OnMeditationPackPressed);
			subscriptionButton.onClick.AddListener(OnSubscriptionPressed);

			InitializeMeditationRow();
			InstantiateUnitItemGrid();
			InitializeDiamondPackCells();
			InitializeUnitItemCells();
			RefreshSubscriptionItem();

			// Fit the scroll content to the freshly-built grid on first open — otherwise the nested
			// ContentSizeFitters leave the content height stale until a later cell toggle rebuilds it.
			RebuildShopContentSettled();

			RefreshPricesAsync().Forget();
		}

		// The shop prefab is only Start()-ed once — later opens just SetActive(true) it
		// again (see ScenePrefabNavigator), so OnEnable is what re-runs on every open.
		// Skip the very first activation: Start() (same frame) already kicks off the
		// initial price fetch, and the grid/cell lists it populates aren't built yet.
		private void OnEnable()
		{
			if (ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene != "ShopScene")
				return;

			FunnelTrackingService.Instance.SetSceneName("shop_scene");
			_active = this;

			// A GoToShop from the BuyDiamondPopup queues this before the scene is active.
			bool scrollingToDiamond = _pendingScrollToDiamond;
			if (_pendingScrollToDiamond)
			{
				_pendingScrollToDiamond = false;
				ScrollToDiamondDeferred();
			}

			if (_diamondCells == null) return;
			RefreshStreakFreezeCell();
			// Re-fit the content to the current grid on every reopen so the height is never stale.
			// Skip when we're about to scroll to the diamond grid — that path positions the scroll
			// itself, and RebuildShopContent would snap it back to the top.
			if (!scrollingToDiamond) RebuildShopContentSettled();
			RefreshPricesAsync().Forget();
		}

		private void OnDisable()
		{
			if (_active == this) _active = null;
		}

		// Re-queries store prices for the diamond packs and meditation pack. If the store
		// wasn't reachable when the app booted (e.g. no internet), PurchaseManager stayed
		// un-initialized and every price showed "--" forever — retrying here on each shop
		// open lets prices appear as soon as connectivity comes back, without needing a
		// full app restart. PurchaseManager.Initialize() no-ops once already initialized.
		private async UniTaskVoid RefreshPricesAsync()
		{
			if (!PurchaseManager.IsInitialized)
				await PurchaseManager.Initialize();

			InitializeMeditationRow();
			InitializeDiamondPackCells();
		}

		private void OnDestroy()
		{
			if (ShopManager.Instance != null)
			{
				ShopManager.Instance.OnBuySuccess       -= HandleBuySuccess;
				ShopManager.Instance.OnBuyBundleSuccess -= HandleBuyBundleSuccess;
				ShopManager.Instance.OnNotification     -= HandleNotification;
				ShopManager.Instance.OnLoadingChanged   -= HandleLoadingChanged;
				ShopManager.Instance.OnDiamondAdSuccess -= HandleDiamondAdSuccess;
				ShopManager.Instance.OnDiamondBuySuccess -= HandleDiamondBuySuccess;
			}

			if (SubscriptionService.Instance != null)
				SubscriptionService.Instance.OnSubscriptionChanged -= HandleSubscriptionChanged;
		}

		// ═══════════════════════════════════════════════════════════════════════
		//  GRID INSTANTIATION
		// ═══════════════════════════════════════════════════════════════════════

		private void InstantiateUnitItemGrid()
		{
			// 5 diamond pack cells (matching DiamondList)
			_diamondCells = new List<DiamondPackCell>();
			for (var i = 0; i < ShopIAPManager.DiamondList.Length; i++)
			{
				var go   = Instantiate(diamondPackItem, unitItemGrid);
				var cell = go.GetComponent<DiamondPackCell>();
				if (cell != null) _diamondCells.Add(cell);
			}

			// 2 unit cells (x1 and x10) per item type
			// _fishTankCells         = InstantiateUnitCells(unitShopItem, 2);
			// _fishCells             = InstantiateUnitCells(unitShopItem, 2);
			// _landscapeCells        = InstantiateUnitCells(unitShopItem, 2);
			_boxFishTankCells      = InstantiateUnitCells(unitShopItem, 2);
			_boxFishLandscapeCells = InstantiateUnitCells(unitShopItem, 2);

			// 1 unit cell (x1) — dedicated streak-freeze prefab (own icon baked, no quantity selector)
			_streakFreezeCells     = InstantiateUnitCells(streakFreezeItem, 1);
		}

		private List<ShopUnitCell> InstantiateUnitCells(GameObject prefab, int count)
		{
			var cells = new List<ShopUnitCell>();
			for (int i = 0; i < count; i++)
			{
				var go   = Instantiate(prefab, unitItemGrid);
				var cell = go.GetComponent<ShopUnitCell>();
				if (cell != null) cells.Add(cell);
			}
			return cells;
		}

		// ═══════════════════════════════════════════════════════════════════════
		//  INITIALIZATION
		// ═══════════════════════════════════════════════════════════════════════

		private void InitializeMeditationRow()
		{
			bool alreadyPurchased = PurchaseManager.IsMeditationPurchased();
			_enableMeditation = !alreadyPurchased;

			meditationPackRow.SetActive(_enableMeditation);
			var productId = ShopIAPManager.MeditationPack;
			var meditationPackPrice = PurchaseManager.GetPrice(productId);
			if (_meditationPackPriceLocalized != null) _meditationPackPriceLocalized.SetText(meditationPackPrice);
			else meditationPackPriceText.text = meditationPackPrice;
			var meditationPackName = ShopIAPManager.GetNameFallback(productId);
			if (_meditationPackNameLocalized != null) _meditationPackNameLocalized.SetText(meditationPackName);
			else meditationPackNameText.text = LocalizationService.Resolve(meditationPackName) ?? meditationPackName;
		}
		
		/// <summary>
		/// Scroll the shop to the unit-item / diamond grid. Safe to call from anywhere (e.g. the
		/// BuyDiamondPopup OK / Go-To-Shop buttons). If the shop screen is already active it scrolls
		/// immediately; otherwise the request is queued and runs the next time the shop opens.
		/// </summary>
		public static void RequestScrollToDiamond()
		{
			if (_active != null && _active.isActiveAndEnabled)
				_active.ScrollToDiamondDeferred();
			else
				_pendingScrollToDiamond = true;
		}

		private void ScrollToDiamondDeferred()
		{
			if (!isActiveAndEnabled)
			{
				_pendingScrollToDiamond = true;
				return;
			}
			StartCoroutine(ScrollToDiamondRoutine());
		}

		// Wait for any layout (ContentSizeFitter / LayoutGroup) to settle before measuring,
		// otherwise the content height is stale and the scroll lands off-target.
		private IEnumerator ScrollToDiamondRoutine()
		{
			yield return null;
			yield return new WaitForEndOfFrame();
			ScrollToDiamond();
		}

		private void ScrollToDiamond()
		{
			if (shopScrollRect == null) return;

			RectTransform content  = shopScrollRect.content;
			RectTransform viewport = shopScrollRect.viewport != null
				? shopScrollRect.viewport
				: (RectTransform)shopScrollRect.transform;
			if (content == null) return;

			Canvas.ForceUpdateCanvases();

			// Scroll to the unit-item grid (the diamond packs / box items). Fall back to the top (0)
			// if it isn't wired up.
			float distanceFromTop = 0f;
			if (unitItemGrid != null)
			{
				var target = (RectTransform)unitItemGrid;
				float targetTopInContent = content.InverseTransformPoint(
					target.TransformPoint(new Vector3(0f, target.rect.yMax, 0f))).y;
				distanceFromTop = content.rect.yMax - targetTopInContent;
			}

			// Clamp within the scrollable range so we never overscroll past the edges.
			float maxY = Mathf.Max(0f, content.rect.height - viewport.rect.height);
			float clampedY = Mathf.Clamp(distanceFromTop, 0f, maxY);

			shopScrollRect.StopMovement();
			content.anchoredPosition = new Vector2(content.anchoredPosition.x, clampedY);
		}

		// Subscribers/premium users already have the benefit, so the "buy subscription" item is hidden for them.
		private void RefreshSubscriptionItem()
		{
			if (subscriptionItem == null) return;
			subscriptionItem.SetActive(!SubscriptionService.HasBenefit());
		}

		private void HandleSubscriptionChanged(bool hasBenefit) => RefreshSubscriptionItem();

		// Fired after each successful diamond rewarded-ad watch. Re-runs the diamond cell setup —
		// the index-0 rewarded-ad cell hides itself once the daily quota (AdsCountDiamond, 5) is
		// used up (see InitializeDiamondPackCells) — then re-fits the shop content so the freed row
		// collapses and the layout height updates immediately. Without this the hidden cell leaves a
		// gap until the shop reopens.
		private void HandleDiamondAdSuccess()
		{
			InitializeDiamondPackCells();

			// Only the last watch (quota exhausted → remainAds == 0) hides the rewarded-ad cell and so
			// changes the content height; earlier watches just update the cell's remaining-count text.
			var remainAds = ShopAdsManager.Instance?.GetShopAdsData("diamond") ?? 0;
			if (remainAds > 0) return;

			RebuildShopContentSettled();
		}

		private void InitializeDiamondPackCells()
		{
			var remainAds = ShopAdsManager.Instance?.GetShopAdsData("diamond") ?? 0;

			for (var i = 0; i < _diamondCells.Count && i < ShopIAPManager.DiamondList.Length; i++)
			{
				var localIndex = i;
				var pack       = ShopIAPManager.DiamondList[i];
				var cell       = _diamondCells[i];

				if (cell == null) continue;

				if (i == 0 && remainAds <= 0)
				{
					cell.gameObject.SetActive(false);
					continue;
				}

				cell.gameObject.SetActive(true);
				cell.SetData(pack, i, remainAds, ShopAdsManager.AdsCountDiamond);

				cell.BuyButton.onClick.RemoveAllListeners();
				cell.BuyButton.onClick.AddListener(() => 
					OnDiamondPackPressed(localIndex, pack, remainAds));
				
				cell.gameObject.SetActive(true);
				string priceOverride = i == 0 ? null : PurchaseManager.GetDiamondPrice(pack.productId, i);
				cell.SetData(pack, i, remainAds, ShopAdsManager.AdsCountDiamond, priceOverride);
			}
		}

		private void InitializeUnitItemCells()
		{
			InitializeUnitCells(_boxFishTankCells,      ShopItemType.BoxFishTank,      ShopManager.PriceBoxFishTank,      "boxFishTank");
			InitializeUnitCells(_boxFishLandscapeCells, ShopItemType.BoxFishLandscape, ShopManager.PriceBoxFishLandscape, "boxFishLandscape");
			InitializeStreakFreezeCells();
		}

		// Re-applies the streak-freeze cell's state — the "owned {n}/{max}" count and the buy button,
		// which is disabled once the user holds the max (StreakManager.MaxFreeze) since there's nothing
		// left to buy. The cell now stays visible at max (button greyed out) rather than being hidden,
		// so the content height doesn't change and no layout rebuild is needed. Re-checked on shop open
		// and after each streak-freeze purchase.
		private void RefreshStreakFreezeCell()
		{
			InitializeStreakFreezeCells();
		}

		// Force the shop scroll content to re-fit and snap back to the top. The layout nests two
		// ContentSizeFitters (content → unitItemGrid → cells) and the content's VerticalLayoutGroup
		// has "Control Child Height" OFF, so it measures the grid by the grid's *current* rect height.
		// The grid must therefore be re-fit BEFORE the content is measured — rebuild innermost-first,
		// otherwise the outer content keeps the stale height.
		private void RebuildShopContent()
		{
			if (unitItemGrid is RectTransform gridRect)
				LayoutRebuilder.ForceRebuildLayoutImmediate(gridRect);
			if (shopScrollRect != null && shopScrollRect.content != null)
			{
				LayoutRebuilder.ForceRebuildLayoutImmediate(shopScrollRect.content);
				shopScrollRect.verticalNormalizedPosition = 1f;
			}
		}

		private IEnumerator RebuildShopContentDeferred()
		{
			yield return null;
			yield return new WaitForEndOfFrame();
			RebuildShopContent();
		}

		// Re-fit the content now for an immediate update, and again at end-of-frame so the height
		// settles even if layout dirty flags haven't flushed yet (same pattern ScrollToDiamondRoutine
		// relies on). Used both after a cell is hidden and on shop init/open to size the content.
		private void RebuildShopContentSettled()
		{
			RebuildShopContent();
			if (isActiveAndEnabled) StartCoroutine(RebuildShopContentDeferred());
		}

		private void InitializeUnitCells(List<ShopUnitCell> cells, ShopItemType itemType, int unitPrice, string tab)
		{
			if (cells == null) return;

			var remainAds  = ShopAdsManager.Instance?.GetShopAdsData(tab) ?? 0;
			int[] quantities = { 1, 10 };

			for (var i = 0; i < cells.Count && i < quantities.Length; i++)
			{
				var localIndex = i;
				var qty= quantities[i];
				var price= unitPrice * qty;
				var cell= cells[i];

				if (cell == null) continue;

				cell.SetData(itemType, qty, price, remainAds, ShopAdsManager.AdsCountItem, i,
					() => OnUnitItemPressed(itemType, qty, price, localIndex, tab, remainAds));
			}
		}

		// Streak freeze uses its own prefab (streakFreezeItem) and is always a single x1 cell, so it
		// doesn't go through the generic {1, 10} InitializeUnitCells loop — it uses the ShopUnitCell
		// overload that sets neither icon (baked into the prefab) nor quantity.
		private void InitializeStreakFreezeCells()
		{
			if (_streakFreezeCells == null) return;

			const string tab = "streakFreeze";
			var remainAds = ShopAdsManager.Instance?.GetShopAdsData(tab) ?? 0;
			var price     = ShopManager.PriceStreakFreeze;
			var owned     = StreakManager.Instance?.GetFreezeCount() ?? 0;
			var max       = StreakManager.MaxFreeze;

			for (var i = 0; i < _streakFreezeCells.Count; i++)
			{
				var cell = _streakFreezeCells[i];
				if (cell == null) continue;

				var localIndex = i;
				cell.SetData(ShopItemType.StreakFreeze, price, remainAds, ShopAdsManager.AdsCountItem, i, owned, max,
					() => OnUnitItemPressed(ShopItemType.StreakFreeze, 1, price, localIndex, tab, remainAds));
			}
		}

		// ═══════════════════════════════════════════════════════════════════════
		//  BUTTON HANDLERS
		// ═══════════════════════════════════════════════════════════════════════

		private void OnSubscriptionPressed()
		{
			VibrationHelper.Vibrate();
			PopupManager.Instance?.ShowSubscription("shop_subscribe_button");
		}

		private void OnMeditationPackPressed()
		{
			VibrationHelper.Vibrate();
			ShopManager.Instance?.HandleBuyMeditationPack(ShopIAPManager.MeditationPack);
		}

		private void OnDiamondPackPressed(int index, DiamondPackData pack, int remainAds)
		{
			VibrationHelper.Vibrate();
			if (index == 0 && remainAds > 0)
			{
				if (remainAds == ShopAdsManager.AdsCountDiamond)
					ShopManager.Instance?.HandleBuyDiamondNoAd(ShopIAPManager.FreeNoAdBonusAmount);
				else
					ShopManager.Instance?.HandleBuyDiamond(pack.bonusAmount, "");
			}
			else
			{
				ShopManager.Instance?.HandleBuyDiamond(pack.bonusAmount, pack.productId);
			}
		}

		private void OnUnitItemPressed(ShopItemType itemType, int quantity, int price,
			int index, string tab, int remainAds)
		{
			_pendingItemPrice    = price;
			_pendingItemCurrency = remainAds > 0 && index == 0 ? "ADS" : "DIAMONDS";

			if (remainAds > 0 && index == 0)
			{
				ShopManager.Instance?.HandleBuyItem(itemType, quantity, 0);
				ShopAdsManager.Instance?.UpdateShopAdsData(tab);
			}
			else
			{
				ShopManager.Instance?.HandleBuyItem(itemType, quantity, price);
			}

			// HandleBuyItem is synchronous, so the freeze count is already updated — refresh the
			// streak-freeze cell here so its "owned {n}/{max}" count and buy button (disabled at the
			// cap) reflect the new count (no buy-success popup fires for it, unlike other unit items).
			if (itemType == ShopItemType.StreakFreeze) RefreshStreakFreezeCell();
		}

        // ═══════════════════════════════════════════════════════════════════════
        //  EVENT HANDLERS  (fired by ShopManager)
        // ═══════════════════════════════════════════════════════════════════════

        private void HandleBuySuccess(ShopItemType itemType, List<ShopItemResult> items)
        {
            _lastPurchasedType  = itemType;
            _lastPurchasedItems = items;

            AnalyticsManager.Instance?.LogPurchase(
                itemId:   itemType.ToString().ToLower(),
                itemName: $"{itemType} x{items.Count}",
                price:    _pendingItemPrice,
                currency: _pendingItemCurrency,
                quantity: items.Count
            );

            void ShowSuccessPopups()
            {
                var go = PopupManager.Instance?.GetOrLoad(PopupManager.BuySuccess);
                if (go == null)
                {
                    LogManager.LogWarning("[ShopSceneManager] BuySuccessPopup prefab not found — run PopupPrefabsBuilder.");
                    return;
                }
                go.SetActive(true);
                PopupManager.Instance?.LogPopupOpen(PopupManager.BuySuccess, "shop_purchase");
                go.GetComponent<PopupBuySuccess>()?.Show(
                    // itemType,
                    items,
                    OnBuySuccessClosed,
                    OnBuySuccessSummary
                );
            }

            if (itemType == ShopItemType.BoxFishTank || itemType == ShopItemType.BoxFishLandscape)
            {
                string skinName = itemType == ShopItemType.BoxFishTank
                    ? ChestOpenAnimationPopup.SkinFishTank
                    : ChestOpenAnimationPopup.SkinFishAndLandscape;

                PlayChestOpenAnimation(skinName, items, ShowSuccessPopups);
            }
            else
            {
                ShowSuccessPopups();
            }
        }

        private void PlayChestOpenAnimation(string skinName, List<ShopItemResult> items, Action onCompleted)
        {
            var popupGo = PopupManager.Instance?.GetOrLoad(PopupManager.ChestOpenAnimation);
            if (popupGo != null)
            {
                var popup = popupGo.GetComponent<ChestOpenAnimationPopup>();
                if (popup != null)
                {
                    popup.PlayWithRewards(skinName, items, "shop_chest", diamondPos, onCompleted);
                    return;
                }
            }

            onCompleted?.Invoke();
        }

        private void PlayChestSequence(List<(string skin, List<ShopItemResult> items)> chests, Action onCompleted)
        {
            if (chests == null || chests.Count == 0)
            {
                onCompleted?.Invoke();
                return;
            }

            PlayChestSequenceAsync(chests, onCompleted).Forget();
        }

        private async UniTaskVoid PlayChestSequenceAsync(List<(string skin, List<ShopItemResult> items)> chests, Action onCompleted)
        {
            for (int i = 0; i < chests.Count; i++)
            {
                if (!gameObject.activeInHierarchy) break;

                var (skin, chestItems) = chests[i];
                var tcs = new UniTaskCompletionSource();
                PlayChestOpenAnimation(skin, chestItems, () => tcs.TrySetResult());
                await tcs.Task;

                if (i + 1 < chests.Count)
                {
                    await UniTask.Delay(150, cancellationToken: this.GetCancellationTokenOnDestroy());
                }
            }

            if (gameObject.activeInHierarchy)
            {
                onCompleted?.Invoke();
            }
        }

        private void HandleDiamondBuySuccess(int amount)
        {
            // The user left the shop while the purchase was still going (ad playing, IAP pending,
            // success popup open). Flying the icons at a hidden counter would only make whichever
            // counter is on screen now pop a "+N" nothing landed on — drop the burst and let it
            // update quietly instead.
            if (!gameObject.activeInHierarchy)
            {
                RewardFlowSequencer.Release(IconTab.Diamond);
                return;
            }

            // Pass the real amount; ItemAnimationPopup.CalculateQuantity maps it to the icon burst count.
            // diamondPos may be unassigned; ItemAnimationPopup falls back to its own Diamond target when null.
            PopupManager.Instance?.ShowItemAnimation(IconTab.Diamond, amount, "shop_diamond_purchase", diamondPos);
        }

        private void HandleBuyBundleSuccess(string title, List<ShopItemResult> items)
        {
            if (meditationPackRow != null)
                meditationPackRow.SetActive(false);
            _enableMeditation = false;

            var priceValue = PurchaseManager.GetPriceValue(ShopIAPManager.MeditationPack);
            AnalyticsManager.Instance?.LogPurchase(
                itemId:   ShopIAPManager.MeditationPack,
                itemName: title,
                price:    priceValue.Price,
                currency: string.IsNullOrEmpty(priceValue.Currency) ? "USD" : priceValue.Currency,
                quantity: items.Count
            );

            void ShowSuccessPopups()
            {
                var go = PopupManager.Instance?.GetOrLoad(PopupManager.BuySuccess);
                if (go == null)
                {
                    LogManager.LogWarning("[ShopSceneManager] BuySuccessPopup prefab not found — run PopupPrefabsBuilder.");
                    return;
                }
                go.SetActive(true);
                PopupManager.Instance?.LogPopupOpen(PopupManager.BuySuccess, "shop_bundle_purchase");
                go.GetComponent<PopupBuySuccess>()?.Show(
                    items,
                    onClose:   () => PopupManager.Instance?.Hide(PopupManager.BuySuccess),
                    onSummary: () =>
                    {
                        PopupManager.Instance?.Hide(PopupManager.BuySuccess);
                        var summaryGo = PopupManager.Instance?.GetOrLoad(PopupManager.BuySummary);
                        if (summaryGo == null)
                        {
                            LogManager.LogWarning("[ShopSceneManager] BuySummaryPopup prefab not found — run PopupPrefabsBuilder.");
                            return;
                        }
                        summaryGo.SetActive(true);
                        PopupManager.Instance?.LogPopupOpen(PopupManager.BuySummary, "shop_bundle_summary");
                        summaryGo.GetComponent<PopupBuySummary>()?.Show(title, items, OnBuyBundleSummaryClosed);
                    }
                );
            }

            // Gói MeditationPack gồm 2 loại rương: BoxFishTank (chứa FishTank) và BoxFishLandscape (chứa Fish & Landscape)
            var tankItems = new List<ShopItemResult>();
            var otherItems = new List<ShopItemResult>();
            foreach (var item in items)
            {
                if (item.type == ShopItemType.FishTank)
                    tankItems.Add(item);
                else
                    otherItems.Add(item);
            }

            var chestSequence = new List<(string skin, List<ShopItemResult> chestItems)>();
            if (tankItems.Count > 0)
                chestSequence.Add((ChestOpenAnimationPopup.SkinFishTank, tankItems));
            if (otherItems.Count > 0)
                chestSequence.Add((ChestOpenAnimationPopup.SkinFishAndLandscape, otherItems));

            if (chestSequence.Count > 0)
            {
                PlayChestSequence(chestSequence, ShowSuccessPopups);
            }
            else
            {
                ShowSuccessPopups();
            }
        }

        private void HandleNotification(string title, string message, System.Action onClose = null)
        {
            if (PopupManager.Instance == null) return;

            // Not enough diamonds → show the dedicated buy-diamond popup (with a Go To Shop path)
            // instead of the generic error notification.
            if (message == "not_enough_diamond")
            {
                PopupManager.Instance.ShowBuyDiamond("shop_purchase");
                return;
            }

            var go = PopupManager.Instance.GetOrLoad(PopupManager.Notification);
            if (go == null)
            {
                LogManager.LogWarning("[ShopSceneManager] NotificationPopup prefab not found — run PopupPrefabsBuilder.");
                return;
            }
            PopupManager.Instance.ShowNotification(title, message, "shop_purchase", onClose);
        }

        private void HandleLoadingChanged(bool show)
        {
            PopupManager.Instance?.ShowLoading(show);
        }

        // Closing the buy-success popup directly (single-item purchases).
        private void OnBuySuccessClosed() { }

        private void OnBuySuccessSummary()
        {
            if (_lastPurchasedItems == null) return;
            PopupManager.Instance?.Hide(PopupManager.BuySuccess);
            var go = PopupManager.Instance?.GetOrLoad(PopupManager.BuySummary);
            if (go == null)
            {
                LogManager.LogWarning("[ShopSceneManager] BuySummaryPopup prefab not found — run PopupPrefabsBuilder.");
                return;
            }
            go.SetActive(true);
            PopupManager.Instance?.LogPopupOpen(PopupManager.BuySummary, "shop_purchase_summary");
            var typeKey = ShopItemTypeKeys.TryGetValue(_lastPurchasedType, out var k) ? k : null;
            go.GetComponent<PopupBuySummary>()?.Show(
	            LocalizationService.Format("all_minted_x", (LocalizationService.Resolve(typeKey) ?? typeKey ?? string.Empty)),
	            _lastPurchasedItems,
	            OnBuySummaryClosed
	        );
        }

        private void OnBuySummaryClosed()
        {
	        PopupManager.Instance?.Hide(PopupManager.BuySummary);
        }

        private void OnBuyBundleSummaryClosed() { }
    }
}
