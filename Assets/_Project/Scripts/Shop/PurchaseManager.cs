using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Spiro.Shared;
using UnityEngine;
using UnityEngine.Purchasing;

namespace Spiro.Shop
{
    public readonly struct PriceValue
    {
        public float Price { get; }
        public string Currency { get; }

        public static readonly PriceValue Empty = new PriceValue(0f, string.Empty);

        public PriceValue(float price, string currency)
        {
            Price = price;
            Currency = currency ?? string.Empty;
        }
    }

    public static class PurchaseManager
    {
        private readonly struct ProductEntry
        {
            public readonly Func<string> GetId;
            public readonly ProductType Type;
            public readonly float FallbackPrice;

            public ProductEntry(Func<string> getId, ProductType type, float fallbackPrice)
            {
                GetId = getId;
                Type = type;
                FallbackPrice = fallbackPrice;
            }
        }

        private static readonly ProductEntry[] Catalog =
        {
            new ProductEntry(() => ShopIAPManager.DiamondPack1,    ProductType.Consumable,    1.99f),
            new ProductEntry(() => ShopIAPManager.DiamondPack2,    ProductType.Consumable,    4.99f),
            new ProductEntry(() => ShopIAPManager.DiamondPack3,    ProductType.Consumable,    9.99f),
            new ProductEntry(() => ShopIAPManager.DiamondPack4,    ProductType.Consumable,   19.99f),
            new ProductEntry(() => ShopIAPManager.MeditationPack,  ProductType.Consumable,    2.99f),
            new ProductEntry(() => ShopIAPManager.MonthlySubsPack, ProductType.Subscription,  1.99f),
            new ProductEntry(() => ShopIAPManager.YearlySubsPack,  ProductType.Subscription, 19.99f),
        };

        private static StoreController _controller;
        private static bool _eventsSubscribed;
        private static bool _isInitialized;
        private static bool _initializing;

        private static string _lastFailureReason;
        private static string _lastFailureDetails;

        private static UniTaskCompletionSource<bool> _productsFetchedTcs;
        private static UniTaskCompletionSource<bool> _purchasesFetchedTcs;
        private static UniTaskCompletionSource<bool> _purchaseTcs;
        private static string _activePurchaseProductId;

        public static event Action OnInitialized;
        public static event Action<string> OnPurchaseUnresponsive;

        public static bool IsInitialized => _isInitialized;

        public static async UniTask Initialize(float timeout = 10f)
        {
            if (_isInitialized)
            {
                LogManager.Log("[PurchaseManager] Initialize skipped – already initialized.");
                return;
            }

            if (_initializing)
            {
                LogManager.Log("[PurchaseManager] Initialize skipped – already in progress.");
                return;
            }

            _initializing = true;
            try
            {
                _controller ??= UnityIAPServices.StoreController();
                SubscribeEventsOnce(_controller);

                LogManager.Log($"[PurchaseManager] Connecting StoreController (catalog={Catalog.Length}, timeout={timeout}s)...");
                var connectTask = _controller.Connect().AsUniTask();
                var connectWinner = await UniTask.WhenAny(connectTask, UniTask.Delay(TimeSpan.FromSeconds(timeout)));
                if (connectWinner != 0)
                {
                    LogManager.LogWarning($"[PurchaseManager] StoreController.Connect timed out after {timeout}s.");
                    return;
                }

                var definitions = new List<ProductDefinition>(Catalog.Length);
                foreach (var entry in Catalog)
                    definitions.Add(new ProductDefinition(entry.GetId(), entry.Type));

                _productsFetchedTcs = new UniTaskCompletionSource<bool>();
                _controller.FetchProducts(definitions);

                var (hasResult, fetched) = await UniTask.WhenAny(_productsFetchedTcs.Task, UniTask.Delay(TimeSpan.FromSeconds(timeout)));
                if (!hasResult || !fetched)
                {
                    LogManager.LogWarning("[PurchaseManager] FetchProducts failed or timed out.");
                    return;
                }

                _purchasesFetchedTcs = new UniTaskCompletionSource<bool>();
                _controller.FetchPurchases();
                await UniTask.WhenAny(_purchasesFetchedTcs.Task, UniTask.Delay(TimeSpan.FromSeconds(Mathf.Min(timeout, 5f))));

                _isInitialized = true;
                LogManager.Log("[PurchaseManager] Initialize SUCCESS");
                OnInitialized?.Invoke();
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[PurchaseManager] Initialize threw: {ex}");
            }
            finally
            {
                _initializing = false;
            }
        }

        private static void SubscribeEventsOnce(StoreController controller)
        {
            if (_eventsSubscribed || controller == null) return;
            _eventsSubscribed = true;

            controller.OnProductsFetched += _ => _productsFetchedTcs?.TrySetResult(true);
            controller.OnProductsFetchFailed += err =>
            {
                LogManager.LogWarning($"[PurchaseManager] OnProductsFetchFailed: {err?.FailureReason}");
                _productsFetchedTcs?.TrySetResult(false);
            };

            controller.OnPurchasesFetched += _ => _purchasesFetchedTcs?.TrySetResult(true);
            controller.OnPurchasesFetchFailed += err =>
            {
                LogManager.LogWarning($"[PurchaseManager] OnPurchasesFetchFailed: {err?.FailureReason} {err?.Message}");
                _purchasesFetchedTcs?.TrySetResult(false);
            };

            controller.OnPurchasePending += OnPurchasePending;
            controller.OnPurchaseConfirmed += OnPurchaseConfirmed;
            controller.OnPurchaseFailed += OnStorePurchaseFailed;
        }

        private static void OnPurchasePending(PendingOrder pendingOrder)
        {
            if (pendingOrder == null)
            {
                _purchaseTcs?.TrySetResult(false);
                return;
            }
            LogManager.Log("[PurchaseManager] OnPurchasePending — confirming purchase...");
            _controller?.ConfirmPurchase(pendingOrder);
        }

        private static void OnPurchaseConfirmed(Order order)
        {
            if (order is FailedOrder failed)
            {
                _lastFailureReason = failed.FailureReason.ToString();
                _lastFailureDetails = failed.Details;
                LogManager.LogWarning($"[PurchaseManager] ConfirmPurchase failed: {_lastFailureReason} {_lastFailureDetails}");
                _purchaseTcs?.TrySetResult(false);
                return;
            }

            if (order is ConfirmedOrder)
            {
                LogManager.Log("[PurchaseManager] OnPurchaseConfirmed — success.");
                _purchaseTcs?.TrySetResult(true);
            }
        }

        private static void OnStorePurchaseFailed(FailedOrder order)
        {
            string productId = ExtractFirstProductId(order);
            _lastFailureReason = order?.FailureReason.ToString() ?? "Unknown";
            _lastFailureDetails = order?.Details;
            LogManager.LogWarning($"[PurchaseManager] Store OnPurchaseFailed – productId={productId ?? "unknown"} reason={_lastFailureReason} details={_lastFailureDetails}");
            _purchaseTcs?.TrySetResult(false);
        }

        public static bool IsStoreSubscribed(string productId)
        {
            if (!_isInitialized || _controller == null || string.IsNullOrEmpty(productId))
                return false;

            try
            {
                foreach (var order in _controller.GetPurchases())
                {
                    if (OrderContainsProduct(order, productId))
                        return true;
                }

                var product = _controller.GetProductById(productId);
                return product != null && product.hasReceipt;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[PurchaseManager] IsStoreSubscribed({productId}) error: {ex.Message}");
                return false;
            }
        }

        public static bool IsStoreSubscribed()
        {
            return IsStoreSubscribed(ShopIAPManager.MonthlySubsPack) ||
                   IsStoreSubscribed(ShopIAPManager.YearlySubsPack);
        }

        public static string GetPrice(string productId)
        {
            if (IsInitialized && _controller != null)
            {
                var price = _controller.GetProductById(productId)?.metadata?.localizedPriceString;
                if (!string.IsNullOrEmpty(price) && price != "--")
                {
                    LogManager.Log($"[PurchaseManager] GetPrice({productId}) = {price}");
                    return price;
                }
            }
            LogManager.LogWarning($"[PurchaseManager] GetPrice FAILED for productId={productId}");
            return "--";
        }

        public static string GetDiamondPrice(string productId, int index)
        {
            if (IsInitialized && _controller != null)
            {
                var price = _controller.GetProductById(productId)?.metadata?.localizedPriceString;
                if (!string.IsNullOrEmpty(price) && price != "--")
                    return price;
            }
            return "--";
        }

        public static PriceValue GetPriceValue(string productId)
        {
            if (IsInitialized && _controller != null)
            {
                var meta = _controller.GetProductById(productId)?.metadata;
                if (meta != null && meta.localizedPrice > 0m && !string.IsNullOrEmpty(meta.isoCurrencyCode))
                    return new PriceValue((float)meta.localizedPrice, meta.isoCurrencyCode);
            }

            foreach (var entry in Catalog)
            {
                if (entry.GetId() == productId)
                {
                    LogManager.LogWarning($"[PurchaseManager] GetPriceValue({productId}) — using catalog fallback price (store not ready).");
                    return new PriceValue(entry.FallbackPrice, "USD");
                }
            }

            LogManager.LogWarning($"[PurchaseManager] GetPriceValue FAILED for productId={productId}");
            return PriceValue.Empty;
        }

        public static async UniTask<bool> Purchase(string productId)
        {
            LogManager.Log($"[PurchaseManager] Purchase requested – productId={productId}");

            _lastFailureReason = null;
            _lastFailureDetails = null;

#if UNITY_EDITOR
            LogManager.Log($"[PurchaseManager] Editor build – auto-succeeding purchase for productId={productId}");
            return true;
#else
            if (!_isInitialized || _controller == null)
            {
                LogManager.LogError("[PurchaseManager] Purchase FAILED – not initialized. Call Initialize() first and wait for it to complete.");
                _lastFailureReason = "not_initialized";
                return false;
            }

            if (ServerApiCall.Instance != null)
            {
                var sessionOk = await ServerApiCall.Instance.CheckSession();
                if (!sessionOk)
                {
                    LogManager.LogWarning($"[PurchaseManager] Purchase BLOCKED – session invalid (401), productId={productId}.");
                    _lastFailureReason = "session_invalid";
                    return false;
                }
            }

            if ((productId == ShopIAPManager.MonthlySubsPack || productId == ShopIAPManager.YearlySubsPack)
                && IsStoreSubscribed(productId))
            {
                LogManager.Log($"[PurchaseManager] Subscription {productId} already owned on device.");
                return true;
            }

            if (_purchaseTcs != null)
            {
                LogManager.LogWarning("[PurchaseManager] Another purchase is already in flight.");
                _lastFailureReason = "purchase_in_flight";
                return false;
            }

            _activePurchaseProductId = productId;
            _purchaseTcs = new UniTaskCompletionSource<bool>();
            try
            {
                _controller.PurchaseProduct(productId);
                var (hasResult, result) = await UniTask.WhenAny(_purchaseTcs.Task, UniTask.Delay(TimeSpan.FromSeconds(60)));
                await UniTask.SwitchToMainThread();

                if (!hasResult)
                {
                    if (IsStoreSubscribed(productId))
                    {
                        LogManager.Log($"[PurchaseManager] Purchase timed out but {productId} is owned on store.");
                        return true;
                    }
                    _lastFailureReason = "purchase_timeout";
                    OnPurchaseUnresponsive?.Invoke(productId);
                    return false;
                }

                if (result)
                    LogManager.Log($"[PurchaseManager] Purchase SUCCESS – productId={productId}");
                else
                    LogManager.LogWarning($"[PurchaseManager] Purchase FAILED – productId={productId}, reason={_lastFailureReason ?? "purchase_returned_false"}");
                return result;
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[PurchaseManager] Purchase({productId}) threw: {ex}");
                _lastFailureReason = $"exception:{ex.GetType().Name}";
                return false;
            }
            finally
            {
                _purchaseTcs = null;
                _activePurchaseProductId = null;
            }
#endif
        }

        public static string GetLastFailureReason() => _lastFailureReason;
        public static string GetLastFailureDetails() => _lastFailureDetails;

        public static async UniTask<bool> Restore()
        {
            if (!IsInitialized || _controller == null)
            {
                LogManager.LogWarning("[PurchaseManager] Restore called but not initialized.");
                return false;
            }

            var tcs = new UniTaskCompletionSource<bool>();
            _controller.RestoreTransactions((success, error) =>
            {
                if (!success)
                    LogManager.LogWarning($"[PurchaseManager] RestoreTransactions failed: {error}");
                tcs.TrySetResult(success);
            });

            bool result = await tcs.Task;
            if (result)
            {
                _purchasesFetchedTcs = new UniTaskCompletionSource<bool>();
                _controller.FetchPurchases();
                await UniTask.WhenAny(_purchasesFetchedTcs.Task, UniTask.Delay(TimeSpan.FromSeconds(5)));
            }

            await UniTask.SwitchToMainThread();
            LogManager.Log($"[PurchaseManager] Restore result={result}");
            return result;
        }

        public static bool IsMeditationPurchased()
        {
            return PackPurchaseService.IsPurchased(PackPurchaseService.KeyMeditation);
        }

        public static string GetPurchaseToken(string productId)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return TryGetGooglePurchaseToken(productId);
#elif UNITY_IOS && !UNITY_EDITOR
            return TryGetIosOriginalTransactionId(productId);
#else
            return null;
#endif
        }

        private static bool OrderContainsProduct(Order order, string productId)
        {
            var items = order?.CartOrdered?.Items();
            if (items == null) return false;
            foreach (var item in items)
            {
                if (item?.Product?.definition?.id == productId)
                    return true;
            }
            return false;
        }

        private static string ExtractFirstProductId(Order order)
        {
            var items = order?.CartOrdered?.Items();
            if (items == null) return null;
            foreach (var item in items)
            {
                var id = item?.Product?.definition?.id;
                if (!string.IsNullOrEmpty(id)) return id;
            }
            return null;
        }

        private static string TryGetGooglePurchaseToken(string productId)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                var controller = _controller ?? UnityIAPServices.StoreController();
                if (controller == null) return null;

                foreach (var order in controller.GetPurchases())
                {
                    var receipt = order.Info?.Receipt;
                    if (string.IsNullOrEmpty(receipt)) continue;
                    var token = ParseGooglePurchaseToken(receipt);
                    if (string.IsNullOrEmpty(token)) continue;
                    if (ReceiptMatchesProduct(receipt, productId)) return token;
                }

                var product = controller.GetProductById(productId);
                return ParseGooglePurchaseToken(product?.receipt);
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[PurchaseManager] TryGetGooglePurchaseToken: {ex.Message}");
            }
#endif
            return null;
        }

        private static string TryGetIosOriginalTransactionId(string productId)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                var controller = _controller ?? UnityIAPServices.StoreController();
                if (controller == null) return null;

                foreach (var order in controller.GetPurchases())
                {
                    if (!OrderContainsProduct(order, productId)) continue;
                    var originalTransactionId = order.Info?.Apple?.OriginalTransactionID;
                    if (!string.IsNullOrEmpty(originalTransactionId)) return originalTransactionId;
                }
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[PurchaseManager] TryGetIosOriginalTransactionId: {ex.Message}");
            }
#endif
            return null;
        }

        private static bool ReceiptMatchesProduct(string receipt, string productId)
        {
            try
            {
                var outer   = JObject.Parse(receipt);
                var payload = outer["Payload"]?.Value<string>();
                var mid     = JObject.Parse(payload ?? "{}");
                var inner   = mid["json"]?.Value<string>();
                var data    = JObject.Parse(inner ?? "{}");
                return data["productId"]?.Value<string>() == productId;
            }
            catch { return false; }
        }

        private static string ParseGooglePurchaseToken(string receipt)
        {
            if (string.IsNullOrEmpty(receipt)) return null;
            try
            {
                var outer   = JObject.Parse(receipt);
                var payload = outer["Payload"]?.Value<string>();
                var mid     = JObject.Parse(payload ?? "{}");
                var inner   = mid["json"]?.Value<string>();
                var data    = JObject.Parse(inner ?? "{}");
                return data["purchaseToken"]?.Value<string>();
            }
            catch
            {
                return null;
            }
        }
    }
}
