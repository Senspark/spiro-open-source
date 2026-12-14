using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Localization;
using Utilities;

namespace Spiro.Shop
{
    /// <summary>
    /// A single unit-price cell (FishTank x1, FishTank x10, Fish x1 …).
    /// Mirrors GetUnitPriceItem() component in ShopItem.tsx.
    /// </summary>
    public class ShopUnitCell : MonoBehaviour
    {
        [Header("UI References")]
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private Image    iconImage;
        [SerializeField] private TMP_Text quantityText;
        [SerializeField] private TMP_Text priceButtonText;
        [SerializeField] private Button   buyButton;
        [SerializeField] private Image    adsIconImage;
        [SerializeField] private Image    tokenIconImage;
        [SerializeField] private IconConfig iconConfig;

        private Action _onBuyAction;

        private LocalizedText _titleLocalized;
        private LocalizedText _priceButtonLocalized;

        private void Awake()
        {
            _titleLocalized = titleText != null ? titleText.GetComponent<LocalizedText>() : null;
            _priceButtonLocalized = priceButtonText != null ? priceButtonText.GetComponent<LocalizedText>() : null;
        }

        private void OnEnable()
        {
            buyButton.onClick.AddListener(OnBuyButtonClicked);
        }

        private void OnDisable()
        {
            buyButton.onClick.RemoveListener(OnBuyButtonClicked);
        }

        // Full unit cell (FishTank x1/x10, box packs …): shows the tab icon and the quantity.
        public void SetData(ShopItemType itemType, int quantity, int price,
            int remainAds, int maxAds, int cellIndex, Action buyAction)
        {
            // Show icon
            if (iconImage != null) iconImage.sprite = GetTabIcon(itemType);

            // Show quantity
            if (quantityText != null) quantityText.text = quantity.ToString();

            ApplyCommon(itemType, price, remainAds, maxAds, cellIndex, buyAction);
        }

        // Streak-freeze cell (streakFreezeItem prefab): the prefab bakes its own icon, so no icon is
        // set here. Instead of a quantity selector it shows how many freezes the user owns out of the
        // max — the localized "owned {0}/{1}" string, {0} = current, {1} = max. Once the user is at
        // the cap there's nothing left to buy, so the buy button is disabled (the cell stays visible).
        // Title, ads/token icon, price and buy action are otherwise identical to the full unit cell.
        public void SetData(ShopItemType itemType, int price,
            int remainAds, int maxAds, int cellIndex, int ownedCount, int maxCount, Action buyAction)
        {
	        if (quantityText != null) quantityText.text= $"{ownedCount}/{maxCount}";

            if (buyButton != null) buyButton.interactable = ownedCount < maxCount;

            ApplyCommon(itemType, price, remainAds, maxAds, cellIndex, buyAction);
        }

        private void ApplyCommon(ShopItemType itemType, int price,
            int remainAds, int maxAds, int cellIndex, Action buyAction)
        {
            // Show title
            var tabTitle = GetTabTitle(itemType);
            if (_titleLocalized != null) _titleLocalized.SetText(tabTitle);
            else if (titleText != null) titleText.text = LocalizationService.Resolve(tabTitle) ?? tabTitle;

            // Show ads icon
            bool isFreeAdCell = remainAds > 0 && cellIndex == 0;
            if (adsIconImage != null)
                adsIconImage.gameObject.SetActive(isFreeAdCell);

            // Show token icon only on paid cells (not on the free/ads cell)
            if (tokenIconImage != null)
                tokenIconImage.gameObject.SetActive(!isFreeAdCell);

            // Show price. Both branches route through the same LocalizedText instance
            // (see DiamondPackCell for the same pattern) so a language switch re-resolves
            // whichever of these is actually on screen, not a stale prior value.
            if (priceButtonText != null)
            {
                if (isFreeAdCell)
                {
                    if (_priceButtonLocalized != null) _priceButtonLocalized.SetText("free_ads_remaining", remainAds, maxAds);
                    else priceButtonText.text = LocalizationService.Format("free_ads_remaining", remainAds, maxAds);
                }
                else
                {
                    var priceStr = price.ToString();
                    if (_priceButtonLocalized != null) _priceButtonLocalized.SetText(priceStr);
                    else priceButtonText.text = priceStr;
                }
            }

            // Assign buy action
            _onBuyAction = buyAction;
        }

        private void OnBuyButtonClicked()
        {
            VibrationHelper.Vibrate();
            _onBuyAction?.Invoke();
        }

        private static string GetTabTitle(ShopItemType itemType)
        {
            switch (itemType)
            {
                case ShopItemType.FishTank:         return "fish_tank";
                case ShopItemType.Fish:             return "fish";
                case ShopItemType.Landscape:        return "landscape";
                case ShopItemType.BoxFishTank:      return "fish_tank";
                case ShopItemType.BoxFishLandscape: return "fish&landscape";
                case ShopItemType.StreakFreeze:     return "streak_freeze";
                default: return itemType.ToString();
            }
        }
        
        private Sprite GetTabIcon(ShopItemType itemType)
        {
            return iconConfig.GetIcon(itemType);
        }
    }
}

