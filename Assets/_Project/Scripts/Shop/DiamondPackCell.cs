using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Shared;
using Spiro.Localization;

namespace Spiro.Shop
{
    /// <summary>
    /// A single cell in the diamond pack grid.
    /// Mirrors one entry of GetDiamondItem() in ShopItem.tsx.
    /// </summary>
    public class DiamondPackCell : MonoBehaviour
    {
        [Header("UI References")]
        public TMP_Text titleText;
        public Image[]  iconImages;
        public TMP_Text bonusAmountText;
        public TMP_Text noBonusAmountText;
        public TMP_Text priceButtonText;
        public Button   BuyButton;
        public Image    adsIconImage;
        [SerializeField] private GameObject freeDot;

        private Vector2 _priceTextOriginalOffsetMin;
        private Vector2 _priceTextOriginalOffsetMax;

        private LocalizedText _titleLocalized;
        private LocalizedText _priceButtonLocalized;

        /// <summary>
        /// Cache the original offsetMin/offsetMax (left/right edges) of priceButtonText on first use.
        /// </summary>
        private void Awake()
        {
            _titleLocalized = titleText != null ? titleText.GetComponent<LocalizedText>() : null;
            _priceButtonLocalized = priceButtonText != null ? priceButtonText.GetComponent<LocalizedText>() : null;

            if (priceButtonText != null)
            {
                var priceRt = priceButtonText.GetComponent<RectTransform>();
                _priceTextOriginalOffsetMin = priceRt.offsetMin;
                _priceTextOriginalOffsetMax = priceRt.offsetMax;
            }
        }

        /// <summary>
        /// Populate cell UI from data.
        /// Mirrors the JSX inside diamondList.map in GetDiamondItem().
        /// </summary>
        public void SetData(DiamondPackData pack, int index, int remainAds, int maxAds, string priceOverride = null)
        {
            if (_titleLocalized != null) _titleLocalized.SetText("diamond");
            else if (titleText != null) titleText.text = "Diamond";

            // icon: icon_token
            foreach (var image in iconImages)
            {
                image.gameObject.SetActive(false);
            }
            iconImages[index].gameObject.SetActive(true);

            // remainAds == maxAds → fully free (first claim of the day, no ad required)
            // 0 < remainAds < maxAds → free but must watch an ad
            bool isFreeNoAd   = index == 0 && remainAds == maxAds;
            bool isFreeWithAd = index == 0 && remainAds > 0 && remainAds < maxAds;

            if (bonusAmountText != null)
            {
                // Free pack's first (no-ad) claim grants a reduced amount; ad claims grant the full bonus.
                int bonus = isFreeNoAd ? ShopIAPManager.FreeNoAdBonusAmount : pack.bonusAmount;
                bonusAmountText.text = bonus.ToString();
            }

            if (noBonusAmountText != null)
            {
                noBonusAmountText.gameObject.SetActive(index != 0);
                noBonusAmountText.text = pack.noBonusAmount.ToString();
            }

            if (adsIconImage != null)
                adsIconImage.gameObject.SetActive(isFreeWithAd);

            // The free dot marks the free pack only (index 0 — the 20-diamond pack); hidden on paid packs.
            freeDot.SetActive(isFreeNoAd || isFreeWithAd);

            if (priceButtonText != null)
            {
                // All three branches route through the same LocalizedText instance (even the
                // non-localizable price-string branch) so its stored resolve state always
                // reflects whatever is actually on screen — otherwise a later language switch
                // would re-apply a stale "Free"/"free_ads_remaining" resolution over a price
                // string that was written directly to `.text`.
                if (isFreeNoAd)
                {
                    if (_priceButtonLocalized != null) _priceButtonLocalized.SetText("free");
                    else priceButtonText.text = "Free";
                }
                else if (isFreeWithAd)
                {
                    if (_priceButtonLocalized != null) _priceButtonLocalized.SetText("free_ads_remaining", remainAds, maxAds);
                    else priceButtonText.text = LocalizationService.Format("free_ads_remaining", remainAds, maxAds);
                }
                else
                {
                    var price = priceOverride ?? ShopIAPManager.GetDiamondPriceFallback(index);
                    if (_priceButtonLocalized != null) _priceButtonLocalized.SetText(price);
                    else priceButtonText.text = price;
                }

                // When the ads icon is visible beside the label, set it to Left 40 / Right 0
                // (offsetMin.x = 40, offsetMax.x = 0); otherwise restore its original left/right offsets.
                var rt = priceButtonText.GetComponent<RectTransform>();
                float leftX  = isFreeWithAd ? 40f : _priceTextOriginalOffsetMin.x;
                float rightX = isFreeWithAd ? 0f  : _priceTextOriginalOffsetMax.x;
                rt.offsetMin = new Vector2(leftX,  rt.offsetMin.y);
                rt.offsetMax = new Vector2(rightX, rt.offsetMax.y);
            }
        }
    }
}

