using System;
using Cysharp.Threading.Tasks;
using Spiro.Localization;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

namespace Spiro.Shop
{
    /// <summary>
    /// Attached to the SubscriptionScene child inside Resources/Prefabs/Popups/SubscriptionPopup.prefab.
    /// Shown/hidden via PopupManager.ShowSubscription()/HideSubscription().
    /// </summary>
    public class SubscriptionSceneManager : MonoBehaviour
    {
        [Header("Subscription Plans")]
        // Single shared panel holding both plan buttons (e.g. "BuyUI", parent of the BuyMonth/
        // BuyYear buttons). Wire each plan's Buy button OnClick() to the matching
        // BuySubscription* method below, with buyPanel bound (as a static argument in the
        // Inspector) to this same panel GameObject — it is set inactive as soon as either plan
        // is purchased successfully.
        [SerializeField] private GameObject buyPanel;

        // Shown instead of buyPanel whenever the user already has an active benefit (either
        // plan, or premium) — checked on enable and on every subscription change.
        [SerializeField] private GameObject subscribedText;

        [Header("Plan Prices")]
        // Text elements updated with PurchaseManager.GetPrice() on enable, for
        // ShopIAPManager.MonthlySubsPack / YearlySubsPack respectively. The bare price is
        // substituted into the localized price_per_month/price_per_year templates via the
        // sibling LocalizedText (see _monthlyPriceLocalized/_yearlyPriceLocalized) so the
        // "/ month" / "/ year" period text stays translatable.
        [SerializeField] private TMP_Text monthlyPriceText;
        [SerializeField] private TMP_Text yearlyPriceText;

        [Header("Layout")]
        // RectTransform whose height (sizeDelta.y) is swapped between
        // LayoutHeightNoSubscription and LayoutHeightSubscribed based on benefit state.
        [SerializeField] private RectTransform layoutRect;
        private const float LayoutHeightNoSubscription = 4900f;
        private const float LayoutHeightSubscribed = 4780f;
        private const float LayoutResetPosYThreshold = 1200f;

        private LocalizedText _monthlyPriceLocalized;
        private LocalizedText _yearlyPriceLocalized;

        private GameObject _monthlyPlanButton;
        private GameObject _orText;
        private string _source;

        public void SetSource(string source)
        {
            _source = source;
            RefreshModeUI();

            // ftue_v4: the "more benefits" screen is its own step (step_index 10) — log it when shown.
            if (IsFtueSource && FtueV4StepAnalytics.IsCurrentModule<Spiro.Tutorial.NewFlow.Actions.Action_ShowOffer>())
                FtueV4StepAnalytics.TrackStep(FtueV4SubState.Subscription);
        }

        private bool IsFtueSource => _source == "offer_premium_more_benefits";

        // FTUE ftue_v3: this popup doubles as the onboarding "more benefits" screen (step_index 11,
        // FtueV3SubState.Subscription). It is shared by many non-tutorial entry points, so only log the
        // tutorial_legacy_step event when opened from the FTUE offer flow — the source OfferPremiumPopup sets
        // in OnMoreBenefitsClicked.
        // ftue_v4: same buttons, logged at FtueV4SubState.Subscription (10) while the v4 offer module runs.
        private void TrackFtueSubscription(string stepName)
        {
            if (!IsFtueSource) return;
            if (FtueV4StepAnalytics.IsCurrentModule<Spiro.Tutorial.NewFlow.Actions.Action_ShowOffer>())
                FtueV4StepAnalytics.TrackInteraction(FtueV4SubState.Subscription, stepName);
            else
                FtueV3StepAnalytics.TrackInteraction(FtueV3SubState.Subscription, stepName);
        }

        // ftue_v4-only: the store result of a BuyOffer tap on this screen (v3 had no result step).
        private void TrackFtueV4SubscriptionResult(bool success)
        {
            if (!IsFtueSource) return;
            if (!FtueV4StepAnalytics.IsCurrentModule<Spiro.Tutorial.NewFlow.Actions.Action_ShowOffer>()) return;
            FtueV4StepAnalytics.TrackInteraction(FtueV4SubState.Subscription,
                success ? FtueV4Interaction.PurchaseSuccess : FtueV4Interaction.PurchaseFailed);
        }

        private void Awake()
        {
            _monthlyPriceLocalized = monthlyPriceText != null ? monthlyPriceText.GetComponent<LocalizedText>() : null;
            _yearlyPriceLocalized = yearlyPriceText != null ? yearlyPriceText.GetComponent<LocalizedText>() : null;
        }

        private void OnEnable()
        {
            if (SubscriptionService.Instance != null)
                SubscriptionService.Instance.OnSubscriptionChanged += HandleSubscriptionChanged;
            PurchaseManager.OnInitialized += RefreshPriceUI;

            ResetLayoutPosition();
            RefreshPriceUI();
            RefreshBenefitUI();
            RefreshModeUI();
        }

        private void OnDisable()
        {
            if (SubscriptionService.Instance != null)
                SubscriptionService.Instance.OnSubscriptionChanged -= HandleSubscriptionChanged;
            PurchaseManager.OnInitialized -= RefreshPriceUI;
        }

        public void OnBackButtonClicked()
        {
            TrackFtueSubscription(FtueV3Interaction.BackPremium);
            FunnelTrackingService.Instance.SetFeatureName("");
            VibrationHelper.Vibrate();
            if (PopupManager.Instance != null) PopupManager.Instance.HideSubscription();
            else LogManager.LogWarning("[SubscriptionSceneManager] OnBackButtonClicked: PopupManager.Instance is null.");
        }

        public void OpenTermsOfUse()
        {
            TrackFtueSubscription(FtueV3Interaction.TermOfUse);
            VibrationHelper.Vibrate();
            var url = AppSecrets.TermsOfUseUrl;
            if (!string.IsNullOrEmpty(url)) Application.OpenURL(url);
            else LogManager.LogWarning("[SubscriptionSceneManager] Terms of Use URL is not configured in AppSecrets.json.");
        }

        public void OpenPolicy()
        {
            TrackFtueSubscription(FtueV3Interaction.PrivacyPolicy);
            VibrationHelper.Vibrate();
            var url = AppSecrets.PrivacyPolicyUrl;
            if (!string.IsNullOrEmpty(url)) Application.OpenURL(url);
            else LogManager.LogWarning("[SubscriptionSceneManager] Privacy Policy URL is not configured in AppSecrets.json.");
        }

        // ── Purchase entry points ────────────────────────────────────────────
        // The two plans are interchangeable — buying either one grants the same benefit.

        /// <summary>Buy the monthly subscription (ShopIAPManager.MonthlySubsPack). buyPanel is set inactive on success.</summary>
        public void BuySubscriptionMonthly()
        {
            BuySubscription(ShopIAPManager.MonthlySubsPack).Forget();
        }

        /// <summary>Buy the yearly subscription (ShopIAPManager.YearlySubsPack). buyPanel is set inactive on success.</summary>
        public void BuySubscriptionYearly()
        {
            BuySubscription(ShopIAPManager.YearlySubsPack).Forget();
        }

        /// <summary>
        /// Mirrors the subscribe button flow in PopupSubscription.OnSubscribePressed, plus
        /// explicit PopupManager loading/notification popups since this scene isn't guaranteed
        /// to have ShopSceneManager subscribed to ShopManager.OnLoadingChanged/OnNotification.
        /// </summary>
        private async UniTask BuySubscription(string productId)
        {
            TrackFtueSubscription(FtueV3Interaction.BuyOffer);
            VibrationHelper.Vibrate();
            if (ShopManager.Instance == null) return;

            LogManager.Log($"[SubscriptionSceneManager] BuySubscription – productId={productId}");

            PopupManager.Instance?.ShowLoading(true);
            bool resultTracked = false;
            try
            {
                bool success = await ShopManager.Instance.BuySubscriptionAsync(productId);
                TrackFtueV4SubscriptionResult(success);
                resultTracked = true;
                if (!success)
                {
                    PopupManager.Instance?.ShowNotification("error", "purchase_failed_please_try_again", "subscription_purchase");
                    return;
                }

                if (buyPanel != null) buyPanel.SetActive(false);
                RefreshBenefitUI();
                
                if (_source == "offer_premium_more_benefits")
                {
                    PopupManager.Instance?.ShowNotification("notification", "purchase_successfully", "offer_premium", onClose: () => {
                        var offerPopup = FindObjectOfType<OfferPremiumPopup>();
                        if (offerPopup != null)
                        {
                            offerPopup.GrantPremiumItemsAndContinue();
                        }
                        PopupManager.Instance?.HideSubscription();
                    });
                }
                else
                {
                    PopupManager.Instance?.ShowNotification("notification", "purchase_successfully", "subscription_purchase");
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[SubscriptionSceneManager] BuySubscription failed – {ex}");
                if (!resultTracked) TrackFtueV4SubscriptionResult(false);
                PopupManager.Instance?.ShowNotification("error", "purchase_failed_please_try_again", "subscription_purchase");
            }
            finally
            {
                PopupManager.Instance?.ShowLoading(false);
            }
        }

        // ── Layout ───────────────────────────────────────────────────────────

        /// <summary>
        /// Every time the scene opens, resets layoutRect's anchored Y position back to 0 if it's
        /// scrolled past LayoutResetPosYThreshold; otherwise leaves it as-is.
        /// </summary>
        private void ResetLayoutPosition()
        {
            if (layoutRect == null) return;
            if (layoutRect.anchoredPosition.y <= LayoutResetPosYThreshold) return;

            var pos = layoutRect.anchoredPosition;
            pos.y = 0f;
            layoutRect.anchoredPosition = pos;
        }

        // ── Benefit UI ───────────────────────────────────────────────────────

        private void HandleSubscriptionChanged(bool _) => RefreshBenefitUI();

        /// <summary>
        /// Updates monthlyPriceText/yearlyPriceText with the current store prices for
        /// ShopIAPManager.MonthlySubsPack / YearlySubsPack. Always runs regardless of
        /// purchase/benefit state — called on enable and again once PurchaseManager
        /// finishes initializing, so the fallback price shown before the store connects
        /// gets corrected to the real store price as soon as it's available.
        /// </summary>
        private void RefreshPriceUI()
        {
            string monthlyPrice = PurchaseManager.GetPrice(ShopIAPManager.MonthlySubsPack);
            if (_monthlyPriceLocalized != null) _monthlyPriceLocalized.SetText("price_per_month", monthlyPrice);
            else if (monthlyPriceText != null) monthlyPriceText.text = monthlyPrice;

            string yearlyPrice = PurchaseManager.GetPrice(ShopIAPManager.YearlySubsPack);
            if (_yearlyPriceLocalized != null) _yearlyPriceLocalized.SetText("price_per_year", yearlyPrice);
            else if (yearlyPriceText != null) yearlyPriceText.text = yearlyPrice;
        }

        /// <summary>
        /// Shows exactly one of "buyPanel" or "subscribedText", based on whether the user
        /// currently has an active benefit (either subscription plan, or premium). Also resizes
        /// layoutRect to LayoutHeightSubscribed/LayoutHeightNoSubscription to match.
        /// </summary>
        private void RefreshBenefitUI()
        {
            bool hasBenefit = SubscriptionService.HasBenefit();
            LogManager.Log($"[SubscriptionSceneManager] RefreshBenefitUI – hasBenefit={hasBenefit}");

            if (buyPanel != null) buyPanel.SetActive(!hasBenefit);
            if (subscribedText != null) subscribedText.SetActive(hasBenefit);

            if (layoutRect != null)
            {
                var size = layoutRect.sizeDelta;
                size.y = hasBenefit ? LayoutHeightSubscribed : LayoutHeightNoSubscription;
                layoutRect.sizeDelta = size;
            }
        }

        private GameObject _buyYearButton;

        private void RefreshModeUI()
        {
            bool isPremiumOffer = _source == "offer_premium_more_benefits";

            if (_monthlyPlanButton == null && buyPanel != null)
            {
                var t = buyPanel.transform.Find("BuyMonth");
                if (t != null) _monthlyPlanButton = t.gameObject;
            }

            if (_orText == null && buyPanel != null)
            {
                var t = buyPanel.transform.Find("OrText");
                if (t != null) _orText = t.gameObject;
            }
            
            if (_buyYearButton == null && buyPanel != null)
            {
                var t = buyPanel.transform.Find("BuyYear");
                if (t != null) _buyYearButton = t.gameObject;
            }

            if (_monthlyPlanButton != null) _monthlyPlanButton.SetActive(!isPremiumOffer);
            if (_orText != null) _orText.SetActive(!isPremiumOffer);
            
            if (_buyYearButton != null) 
            {
                _buyYearButton.SetActive(true);
                
                var rect = _buyYearButton.GetComponent<RectTransform>();
                if (rect != null)
                {
                    var pos = rect.anchoredPosition;
                    pos.y = isPremiumOffer ? -91.1414f : -331.8886f;
                    rect.anchoredPosition = pos;
                }
            }
            
            if (buyPanel != null)
            {
                var rect = buyPanel.GetComponent<RectTransform>();
                if (rect != null)
                {
                    var size = rect.sizeDelta;
                    size.y = isPremiumOffer ? 182.28f : 423.03f;
                    rect.sizeDelta = size;
                }
            }
        }
    }
}
