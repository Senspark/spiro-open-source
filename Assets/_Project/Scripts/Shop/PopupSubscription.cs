using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Shared;
using Spiro.Shared;
using Utilities;

namespace Spiro.Shop
{
    public class PopupSubscription : MonoBehaviour
    {
        [Header("Frame")]
        [SerializeField] private GameObject popupRoot;

        [Header("Header")]
        [SerializeField] private Button overlayCloseButton;

        [Header("Subscribe")]
        [SerializeField] private Button subscribeButton;
        [SerializeField] private TMP_Text subscribePriceText;

        [Header("Already Subscribed")]
        [SerializeField] private TMP_Text subscribedLabel;
        [Header("Footer Links")]
        [SerializeField] private Button termsButton;
        [SerializeField] private Button privacyPolicyButton;

        [Header("Loading & Notification")]
        [SerializeField] private GameObject    loadingOverlay;

        // ── State mirrors ─────────────────────────────────────────────────────
        private bool _hasActiveSubs;

        private void Awake()
        {
            overlayCloseButton?.onClick.AddListener(HandleClose);
            subscribeButton?.onClick.AddListener(OnSubscribePressed);
            
            termsButton?.onClick.AddListener(() =>
                HandleOpenLink(AppSecrets.TermsOfUseUrl));
            privacyPolicyButton?.onClick.AddListener(() =>
                HandleOpenLink(AppSecrets.PrivacyPolicyUrl));
        }

        private void Hide()
        {
            popupRoot.SetActive(false);
            gameObject.SetActive(false);
        }

        // ── UI update ─────────────────────────────────────────────────────────

        private void RefreshUI()
        {
            LogManager.Log($"[PopupSubscription] RefreshUI – _hasActiveSubs={_hasActiveSubs} → subscribeButton={!_hasActiveSubs} subscribedLabel={_hasActiveSubs}");
            subscribeButton.gameObject.SetActive(!_hasActiveSubs);
            subscribedLabel.gameObject.SetActive(_hasActiveSubs);
            subscribePriceText.text = PurchaseManager.GetPrice(ShopIAPManager.MonthlySubsPack);
        }

        // ── ShopManager event wiring ──────────────────────────────────────────

        private void OnEnable()
        {
            if (ShopManager.Instance != null)
                ShopManager.Instance.OnLoadingChanged += HandleLoadingChanged;

            if (SubscriptionService.Instance != null)
                SubscriptionService.Instance.OnSubscriptionChanged += HandleSubscriptionSynced;
            PurchaseManager.OnPurchaseUnresponsive += HandlePurchaseUnresponsive;

            popupRoot.SetActive(true);

            _hasActiveSubs = SubscriptionService.HasBenefit();
            LogManager.Log($"[PopupSubscription] OnEnable – initial _hasActiveSubs={_hasActiveSubs}");
            RefreshUI();
        }

        private void OnDisable()
        {
            if (ShopManager.Instance != null)
                ShopManager.Instance.OnLoadingChanged -= HandleLoadingChanged;

            if (SubscriptionService.Instance != null)
                SubscriptionService.Instance.OnSubscriptionChanged -= HandleSubscriptionSynced;
            PurchaseManager.OnPurchaseUnresponsive -= HandlePurchaseUnresponsive;
        }

        private void HandleSubscriptionSynced(bool subscribed)
        {
            LogManager.Log($"[PopupSubscription] HandleSubscriptionSynced – subscribed={subscribed}, previous _hasActiveSubs={_hasActiveSubs}");
            _hasActiveSubs = subscribed;
            RefreshUI();
        }

        private void HandlePurchaseUnresponsive(string productId)
        {
            if (productId != ShopIAPManager.MonthlySubsPack) return;
            LogManager.Log("[PopupSubscription] HandlePurchaseUnresponsive – hiding stuck loading overlay");
            if (loadingOverlay != null) loadingOverlay.SetActive(false);
        }

        private void HandleLoadingChanged(bool isLoading)
        {
            if (loadingOverlay != null) loadingOverlay.SetActive(isLoading);
        }

        // ── Handlers ─────────────────────────────────────────────────────────

        private void HandleClose()
        {
            VibrationHelper.Vibrate();
            Hide();
        }
        
        private void HandleOpenLink(string url)
        {
            VibrationHelper.Vibrate();
            if (string.IsNullOrEmpty(url))
            {
                LogManager.LogWarning("[PopupSubscription] URL is not configured in AppSecrets.json.");
                return;
            }
            Application.OpenURL(url);
        }

        /// <summary>
        /// Mirrors the subscribe button onPress in PopupSubscription.tsx.
        /// Waits for the IAP result and updates the UI only on success.
        /// </summary>
        private async void OnSubscribePressed()
        {
            VibrationHelper.Vibrate();
            if (ShopManager.Instance == null) return;

            bool success = await ShopManager.Instance.BuySubscriptionAsync(ShopIAPManager.MonthlySubsPack);

            if (success)
            {
                _hasActiveSubs = true;
                RefreshUI();
            }
        }

    }
}

