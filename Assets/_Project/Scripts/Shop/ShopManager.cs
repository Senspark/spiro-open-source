using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Spiro.Shared;
using Spiro.Inventory;
using Spiro.Meditation;

namespace Spiro.Shop
{
    /// <summary>
    /// Core shop logic – mirrors the business logic in Shop.tsx and ShopItem.tsx.
    ///
    /// Responsibilities
    /// ────────────────
    /// • Token balance checks before item purchase
    /// • Create new items (FishTank, Fish, Landscape) via platform service calls
    /// • Handle IAP purchase flow (diamond packs, meditation pack, subscription)
    /// • Handle rewarded-ad flow for free items/diamonds
    /// • Fire analytics events after successful purchase
    /// • Raise events so ShopSceneManager can show the appropriate popup
    ///
    /// This script should be attached to the ShopScene/ScrollView GameObject
    /// (mirroring the Unity hierarchy in shop.md).
    /// </summary>
    public class ShopManager
    {
        public static ShopManager Instance { get; private set; }

        // ── Events fired to ShopSceneManager ──────────────────────────────────
        /// <summary>Fired when items are successfully purchased. arg = result items.</summary>
        public event Action<ShopItemType, List<ShopItemResult>> OnBuySuccess;

        /// <summary>Fired when a bundle (meditation pack) purchase succeeds.</summary>
        public event Action<string, List<ShopItemResult>> OnBuyBundleSuccess;

        /// <summary>Fired when a notification / error must be shown. Third arg runs when the popup is closed.</summary>
        public event Action<string, string, Action> OnNotification;  // title, message, onClose

        /// <summary>Fired to show / hide the loading overlay.</summary>
        public event Action<bool> OnLoadingChanged;

        /// <summary>Fired after a rewarded-ad diamond purchase succeeds so the UI can refresh the remaining count.</summary>
        public event Action OnDiamondAdSuccess;

        /// <summary>Fired after a diamond purchase (ad or IAP) succeeds. arg = diamonds added.</summary>
        public event Action<int> OnDiamondBuySuccess;

        public const int PriceBoxFishTank      = 50;
        public const int PriceBoxFishLandscape = 5;
        public const int PriceStreakFreeze     = 100;

        private const int BundleBoxFishTankCount = 5;
        private const int BundleBoxFishLandscapeCount = 10;

        public bool IsProcessing { get; private set; }

        public ShopManager()
        {
            Instance = this;
        }

        public async UniTask InitAsync()
        {
        }

        // ══════════════════════════════════════════════════════════════════════
        //  PUBLIC API
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Buy a token-priced item (FishTank, Fish, Landscape).
        /// Mirrors handleBuyItem() in Shop.tsx.
        /// </summary>
        public void HandleBuyItem(ShopItemType itemType, int quantity, int price)
        {
            if (IsProcessing) return;
            LogManager.Log($"[ShopManager] HandleBuyItem type={itemType} qty={quantity} price={price}");
            BuyItemCoroutine(itemType, quantity, price);
        }

        /// <summary>
        /// Buy diamonds for free without showing an ad (used when remainAds == max for the day).
        /// Decrements the ad counter, grants diamonds, and fires the same success events as the ad path.
        /// </summary>
        public void HandleBuyDiamondNoAd(int quantity)
        {
            if (IsProcessing) return;
            LogManager.Log($"[ShopManager] HandleBuyDiamondNoAd qty={quantity}");
            ShopAdsManager.Instance?.UpdateShopAdsData("diamond");
            AddTokens(quantity, "diamond_free_no_ad");
            AnalyticsManager.Instance?.LogPurchase("diamond_free", "diamond_free_no_ad", 0f, "FREE", quantity);
            OnDiamondAdSuccess?.Invoke();
            // Play the diamond fly animation only after the success notification is dismissed.
            OnNotification?.Invoke("notification", "purchase_successfully", () => OnDiamondBuySuccess?.Invoke(quantity));
        }

        /// Buy diamonds via rewarded ad (free) or IAP.
        /// Mirrors the diamond onPress handler in Shop.tsx.
        /// </summary>
        public void HandleBuyDiamond(int quantity, string productId)
        {
            if (IsProcessing) return;
            LogManager.Log($"[ShopManager] HandleBuyDiamond qty={quantity} productId={productId ?? "free"}");
            if (string.IsNullOrEmpty(productId))
            {
                // Free ad-reward path
                BuyDiamondFreeCoroutineAsync(quantity).Forget();
            }
            else
            {
                // IAP path
                BuyDiamondIAPCoroutineAsync(quantity, productId).Forget();
            }
        }

        /// <summary>
        /// Buy meditation bundle via IAP.
        /// Mirrors the meditation pack onPurchase handler in Shop.tsx.
        /// </summary>
        public void HandleBuyMeditationPack(string productId)
        {
            if (IsProcessing) return;
            LogManager.Log($"[ShopManager] HandleBuyMeditationPack productId={productId}");
            BuyMeditationPackCoroutineAsync(productId).Forget();
        }

        /// <summary>
        /// Buy subscription via IAP.
        /// Mirrors the subscribe button handler in PopupSubscription.tsx.
        /// </summary>
        public void HandleBuySubscription(string productId)
        {
            if (IsProcessing) return;
            LogManager.Log($"[ShopManager] HandleBuySubscription productId={productId}");
            BuySubscriptionAsync(productId).Forget();
        }

        /// <summary>
        /// Buy subscription via IAP and return true if the purchase succeeded.
        /// </summary>
        public async UniTask<bool> BuySubscriptionAsync(string productId)
        {
            if (IsProcessing) return false;
            LogManager.Log($"[ShopManager] BuySubscriptionAsync productId={productId}");

            IsProcessing = true;
            OnLoadingChanged?.Invoke(true);
            LogIapInitiated(productId, "subscription");

            bool success;
            try
            {
                success = await PurchaseManager.Purchase(productId);
            }
            finally
            {
                OnLoadingChanged?.Invoke(false);
                IsProcessing = false;
            }

            if (success)
            {
                await SubscriptionService.Instance.HandleSubscriptionPurchased(productId);
                var priceValue = PurchaseManager.GetPriceValue(productId);
                AnalyticsManager.Instance?.LogPurchase(productId, "subscription", priceValue.Price,
                    string.IsNullOrEmpty(priceValue.Currency) ? "USD" : priceValue.Currency, 1);
                OnNotification?.Invoke("notification", "purchase_successfully", null);
            }
            else
            {
                LogIapFailed(productId, "subscription");
                OnNotification?.Invoke("error", "purchase_failed_please_try_again", null);
            }

            return success;
        }

        /// <summary>
        /// Increment token balance.
        /// Mirrors handleBuyDiamond() in Shop.tsx.
        /// Also persists directly to PlayerPrefs as a safety net when
        /// BalancesManager.Instance is unavailable (e.g. unusual scene-load order).
        /// </summary>
        /// <param name="source">Faucet name for the <c>earn_currency</c> event
        /// (e.g. "diamond_free_no_ad", "diamond_ads", "diamond_pack_iap").</param>
        public void AddTokens(int quantity, string source = "shop")
        {
            LogManager.Log($"[ShopManager] AddTokens +{quantity}");
            if (BalancesManager.Instance != null)
            {
                // The diamond fly-out is played by whoever listens to OnDiamondBuySuccess, and only
                // after the success notification is dismissed. Park the counter until then — but
                // only when something is actually listening, or it would wait for a burst that
                // never comes (e.g. a purchase made with the shop scene gone).
                BalancesManager.Instance.Earn(TokenType.Token, quantity, source,
                    holdForAnimation: OnDiamondBuySuccess != null);
            }
            else
            {
                // Fallback: mutate SaveManager directly and log a warning.
                var d = SaveManager.Get<BalancesSaveData>();
                d.token += quantity;
                SaveManager.Save(d);
                SaveManager.Flush();
                LogManager.LogWarning("[ShopManager] BalancesManager.Instance is null – " +
                    "token saved directly via SaveManager. Add BalancesManager to Singletons via ShopSceneBuilder.");
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  COROUTINES
        // ══════════════════════════════════════════════════════════════════════

        private void BuyItemCoroutine(ShopItemType itemType, int quantity, int price)
        {
            IsProcessing = true;

            // Check balance
            long balance = BalancesManager.Instance != null ? BalancesManager.Instance.Token : 0;
            if (balance < price)
            {
                PopupManager.Instance?.ShowBuyDiamond("shop_buy_item");
                IsProcessing = false;
                return;
            }

            // Check slot availability
            int available = GetEmptySlotCount(itemType);
            if (available < quantity)
            {
                OnNotification?.Invoke("notification", "not_enough_slot_please_fusion_first", null);
                IsProcessing = false;
                return;
            }

            // Create items (platform-dependent; stubbed here)
            List<ShopItemResult> newItems = CreateItems(itemType, quantity, price == 0);
            if (newItems == null || newItems.Count == 0)
            {
                OnNotification?.Invoke("error", "purchase_failed_please_try_again", null);
                IsProcessing = false;
                return;
            }

            // Deduct tokens
            if (BalancesManager.Instance != null)
                BalancesManager.Instance.Deduct(TokenType.Token, price, $"shop_buy_{itemType.ToString().ToLowerInvariant()}");

            // Notify success. Streak-freeze isn't a collectible, so skip the buy-success popup and
            // just show the "purchase successfully" toast (same as a diamond purchase).
            if (itemType == ShopItemType.StreakFreeze)
                OnNotification?.Invoke("notification", "purchase_successfully", null);
            else
                OnBuySuccess?.Invoke(itemType, newItems);

            AnalyticEvent? analyticsAnalyticEvent = itemType switch
            {
                ShopItemType.BoxFishTank      => AnalyticEvent.BuyBoxFishTank,
                ShopItemType.BoxFishLandscape => AnalyticEvent.BuyBoxFishLandscape,
                _                             => null,
            };
            if (analyticsAnalyticEvent.HasValue)
                AnalyticsManager.Instance?.LogEvent(analyticsAnalyticEvent.Value, new Dictionary<string, object> { { "quantity", newItems.Count } });

            LogManager.Log($"[ShopManager] BuyItem success – type={itemType} qty={newItems.Count} price={price}");

            IsProcessing = false;
        }

        private async UniTaskVoid BuyDiamondFreeCoroutineAsync(int quantity)
        {
            IsProcessing = true;

            bool adSuccess = await AdsManager.Instance.ShowRewarded("shop_diamond");

            if (adSuccess)
            {
                ShopAdsManager.Instance?.UpdateShopAdsData("diamond");
                AddTokens(quantity, "diamond_ads");
                AnalyticsManager.Instance?.LogPurchase("diamond_free", "diamond_ads", 0f, "ADS", quantity);
                OnDiamondAdSuccess?.Invoke();
                // Play the diamond fly animation only after the success notification is dismissed.
                OnNotification?.Invoke("notification", "purchase_successfully", () => OnDiamondBuySuccess?.Invoke(quantity));
            }
            else
            {
                OnNotification?.Invoke("error", "no_ads_available", null);
            }

            IsProcessing = false;
        }

        private async UniTaskVoid BuyDiamondIAPCoroutineAsync(int quantity, string productId)
        {
            IsProcessing = true;
            OnLoadingChanged?.Invoke(true);
            LogIapInitiated(productId, "diamond_pack_iap");

            bool success = await PurchaseManager.Purchase(productId);

            OnLoadingChanged?.Invoke(false);

            if (success)
            {
                AddTokens(quantity, "diamond_pack_iap");
                var priceValue = PurchaseManager.GetPriceValue(productId);
                AnalyticsManager.Instance?.LogPurchase(productId, "diamond_pack_iap", priceValue.Price,
                    string.IsNullOrEmpty(priceValue.Currency) ? "USD" : priceValue.Currency, quantity);
                // Play the diamond fly animation only after the success notification is dismissed.
                OnNotification?.Invoke("notification", "purchase_successfully", () => OnDiamondBuySuccess?.Invoke(quantity));
            }
            else
            {
                LogIapFailed(productId, "diamond_pack_iap");
                OnNotification?.Invoke("error", "purchase_failed_please_try_again", null);
            }

            IsProcessing = false;
        }

        private async UniTaskVoid BuyMeditationPackCoroutineAsync(string productId)
        {
            IsProcessing = true;

            int emptySlots = GetEmptySlotCount(ShopItemType.FishTank);
            if (emptySlots < BundleBoxFishTankCount + BundleBoxFishLandscapeCount)
            {
                OnNotification?.Invoke("notification", "not_enough_slot_please_fusion_first", null);
                IsProcessing = false;
                return;
            }

            OnLoadingChanged?.Invoke(true);
            LogIapInitiated(productId, "meditation_pack");

            bool success = await PurchaseManager.Purchase(productId);

            OnLoadingChanged?.Invoke(false);

            if (success)
            {
                // List<ShopItemResult> fishTanks  = CreateItems(ShopItemType.FishTank,  MeditationBundleItemCount);
                // List<ShopItemResult> fishes     = CreateItems(ShopItemType.Fish,      MeditationBundleItemCount);
                // List<ShopItemResult> landscapes = CreateItems(ShopItemType.Landscape, MeditationBundleItemCount);
                List<ShopItemResult> boxFishTanks      = CreateItems(ShopItemType.BoxFishTank,      BundleBoxFishTankCount);
                List<ShopItemResult> boxFishLandscapes = CreateItems(ShopItemType.BoxFishLandscape, BundleBoxFishLandscapeCount);

                if (boxFishTanks == null || boxFishLandscapes == null)
                {
                    IsProcessing = false;
                    return;
                }

                var allItems = new List<ShopItemResult>();
                allItems.AddRange(boxFishTanks);
                allItems.AddRange(boxFishLandscapes);

                ShopAdsManager.Instance?.DisableMeditation();
                _ = PackPurchaseService.MarkPurchased(PackPurchaseService.KeyMeditation);

                OnBuyBundleSuccess?.Invoke("meditation_pack", allItems);
            }
            else
            {
                LogIapFailed(productId, "meditation_pack");
                OnNotification?.Invoke("error", "purchase_failed_please_try_again", null);
            }

            IsProcessing = false;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  IAP FUNNEL ANALYTICS
        // ══════════════════════════════════════════════════════════════════════

        // `purchase` only fires on success, so an abandoned or store-rejected purchase was
        // previously invisible. iap_initiated / iap_failed bracket every PurchaseManager.Purchase
        // call so the drop-off between intent and completion is measurable.
        // Note: PurchaseManager.Purchase returns a plain bool, so a user cancel and a store error
        // are indistinguishable here — `reason` stays "purchase_returned_false" until it exposes
        // a real failure code.
        private static void LogIapInitiated(string productId, string kind)
        {
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.IapInitiated, new Dictionary<string, object>
            {
                { "product_id", productId },
                { "kind",       kind },
            });
        }

        private static void LogIapFailed(string productId, string kind)
        {
            var reason = PurchaseManager.GetLastFailureReason();
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.IapFailed, new Dictionary<string, object>
            {
                { "product_id", productId },
                { "kind",       kind },
                { "reason",     string.IsNullOrEmpty(reason) ? "purchase_returned_false" : reason },
            });
        }

        // ══════════════════════════════════════════════════════════════════════
        //  PLATFORM STUBS  (replace with real SDK integrations)
        // ══════════════════════════════════════════════════════════════════════

        // ══════════════════════════════════════════════════════════════════════
        //  ITEM CREATION  (mirrors fishTankManager / fishManager / landscapeManager)
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Creates item results for the given type and quantity.
        /// Calls real inventory managers (FishTankManager / FishManager / LandscapeManager)
        /// so items are actually saved to PlayerPrefs and visible in the Inventory.
        /// Mirrors: services.fishTankManager.createFishTank(qty, isFree) etc.
        ///
        /// STUB FALLBACK: when inventory managers are not present (e.g. standalone Shop
        /// test without the full Loading scene), returns synthetic ShopItemResult objects
        /// so the Buy-Success popup flow can still be exercised.
        /// </summary>
        public List<ShopItemResult> CreateItems(ShopItemType itemType, int quantity, bool isFree = false)
        {
            var results = new List<ShopItemResult>();

            switch (itemType)
            {
                case ShopItemType.FishTank:
                {
                    var mgr = FishTankManager.Instance;
                    if (mgr != null)
                    {
                        var tanks = mgr.CreateFishTanks(quantity, isFree);
                        foreach (var t in tanks)
                        {
                            var cfg = FishTankManager.GetConfig(t.rarity);
                            results.Add(new ShopItemResult
                            {
                                id          = t.id.ToString(),
                                type        = ShopItemType.FishTank,
                                rarity      = RarityHelper.Parse(t.rarity),
                                name        = "fish tank",
                                displayName = t.name,
                                firstStat   = t.starCoreCapacity,
                                secondStat  = cfg.decorSlot,
                                containId   = -1,
                            });
                        }
                    }
                    else
                    {
                        // Stub: generate synthetic items for testing when manager is absent
                        for (int i = 0; i < quantity; i++)
                            results.Add(new ShopItemResult
                            {
                                id          = $"stub_tank_{i}",
                                type        = ShopItemType.FishTank,
                                rarity      = Rarity.Common,
                                name        = "fish tank",
                                displayName = $"Fish Tank (Stub #{i + 1})",
                                firstStat   = 100f,
                                secondStat  = 8f,  // decorSlot for common (mirrors rarityConfigs)
                                containId   = -1,
                            });
                        LogManager.Log("[ShopManager] FishTankManager not found – returning stub items for testing.");
                    }
                    break;
                }

                case ShopItemType.Fish:
                {
                    var mgr = FishManager.Instance;
                    if (mgr != null)
                    {
                        var fishes = mgr.CreateFishes(quantity, isFree);
                        foreach (var f in fishes)
                        {
                            var cfg = FishManager.GetConfig(f.rarity);
                            results.Add(new ShopItemResult
                            {
                                id          = f.id.ToString(),
                                type        = ShopItemType.Fish,
                                rarity      = RarityHelper.Parse(f.rarity),
                                name        = f.name,
                                displayName = f.displayName,
                                firstStat   = cfg.bonusRate,
                                secondStat  = f.weight,
                                containId   = f.fishTankId,
                                fishSize    = f.fishSize,
                            });
                        }
                    }
                    else
                    {
                        for (int i = 0; i < quantity; i++)
                            results.Add(new ShopItemResult
                            {
                                id          = $"stub_fish_{i}",
                                type        = ShopItemType.Fish,
                                rarity      = Rarity.Common,
                                name        = "fish1",
                                displayName = $"Blue Fish (Stub #{i + 1})",
                                firstStat   = 20f,
                                secondStat  = 5f,
                                containId   = -1,
                            });
                        LogManager.Log("[ShopManager] FishManager not found – returning stub items for testing.");
                    }
                    break;
                }

                case ShopItemType.Landscape:
                {
                    var mgr = LandscapeManager.Instance;
                    if (mgr != null)
                    {
                        var landscapes = mgr.CreateLandscapes(quantity, isFree);
                        foreach (var l in landscapes)
                        {
                            var cfg = LandscapeManager.GetConfig(l.rarity);
                            results.Add(new ShopItemResult
                            {
                                id           = l.id.ToString(),
                                type         = ShopItemType.Landscape,
                                rarity       = RarityHelper.Parse(l.rarity),
                                name         = l.name,
                                displayName  = l.displayName,
                                firstStat    = cfg.bonusRate,
                                secondStat   = l.weight,
                                containId    = l.fishTankId,
                                creatureName = l.creature?.name,
                            });
                        }
                    }
                    else
                    {
                        for (int i = 0; i < quantity; i++)
                            results.Add(new ShopItemResult
                            {
                                id          = $"stub_land_{i}",
                                type        = ShopItemType.Landscape,
                                rarity      = Rarity.Common,
                                name        = "icon_landscape",
                                displayName = $"Landscape (Stub #{i + 1})",
                                firstStat   = 15f,
                                secondStat  = 3f,
                                containId   = -1,
                            });
                        LogManager.Log("[ShopManager] LandscapeManager not found – returning stub items for testing.");
                    }
                    break;
                }

                case ShopItemType.BoxFishTank:
                {
                    var mgr = FishTankManager.Instance;
                    if (mgr != null)
                    {
                        var tanks = mgr.CreateFishTanks(quantity, isFree);
                        foreach (var t in tanks)
                        {
                            var cfg = FishTankManager.GetConfig(t.rarity);
                            results.Add(new ShopItemResult
                            {
                                id          = t.id.ToString(),
                                type        = ShopItemType.FishTank,
                                rarity      = RarityHelper.Parse(t.rarity),
                                name        = "fish tank",
                                displayName = t.name,
                                firstStat   = t.starCoreCapacity,
                                secondStat  = cfg.decorSlot,
                                containId   = -1,
                            });
                        }
                    }
                    else
                    {
                        for (int i = 0; i < quantity; i++)
                            results.Add(new ShopItemResult
                            {
                                id          = $"stub_box_tank_{i}",
                                type        = ShopItemType.FishTank,
                                rarity      = Rarity.Common,
                                name        = "fish tank",
                                displayName = $"Fish Tank (Stub #{i + 1})",
                                firstStat   = 100f,
                                secondStat  = 8f,
                                containId   = -1,
                            });
                        LogManager.Log("[ShopManager] FishTankManager not found – returning stub items for BoxFishTank.");
                    }
                    break;
                }

                case ShopItemType.BoxFishLandscape:
                {
                    var fishMgr = FishManager.Instance;
                    var lsMgr   = LandscapeManager.Instance;
                    bool fishCreated       = false;
                    bool landscapeCreated  = false;

                    for (int i = 0; i < quantity; i++)
                    {
                        (bool isFish, string rarity) = RollBoxFishLandscape();

                        if (isFish && fishMgr != null)
                        {
                            var fishes = fishMgr.CreateFishWithRarity(1, rarity, -1f, save: false);
                            if (fishes != null && fishes.Count > 0)
                            {
                                var f   = fishes[0];
                                var cfg = FishManager.GetConfig(f.rarity);
                                results.Add(new ShopItemResult
                                {
                                    id          = f.id.ToString(),
                                    type        = ShopItemType.Fish,
                                    rarity      = RarityHelper.Parse(f.rarity),
                                    name        = f.name,
                                    displayName = f.displayName,
                                    firstStat   = cfg.bonusRate,
                                    secondStat  = f.weight,
                                    containId   = f.fishTankId,
                                    fishSize    = f.fishSize,
                                });
                                fishCreated = true;
                            }
                        }
                        else if (!isFish && lsMgr != null)
                        {
                            var landscapes = lsMgr.CreateLandscapeWithRarity(1, rarity, save: false);
                            if (landscapes != null && landscapes.Count > 0)
                            {
                                var l   = landscapes[0];
                                var cfg = LandscapeManager.GetConfig(l.rarity);
                                results.Add(new ShopItemResult
                                {
                                    id           = l.id.ToString(),
                                    type         = ShopItemType.Landscape,
                                    rarity       = RarityHelper.Parse(l.rarity),
                                    name         = l.name,
                                    displayName  = l.displayName,
                                    firstStat    = cfg.bonusRate,
                                    secondStat   = l.weight,
                                    containId    = l.fishTankId,
                                    creatureName = l.creature?.name,
                                });
                                landscapeCreated = true;
                            }
                        }
                        else
                        {
                            // Stub fallback
                            results.Add(new ShopItemResult
                            {
                                id          = $"stub_box_fl_{i}",
                                type        = isFish ? ShopItemType.Fish : ShopItemType.Landscape,
                                rarity      = Rarity.Common,
                                name        = isFish ? "fish1" : "icon_landscape",
                                displayName = isFish ? $"Blue Fish (Stub #{i + 1})" : $"Landscape (Stub #{i + 1})",
                                firstStat   = 10f,
                                secondStat  = 1f,
                                containId   = -1,
                            });
                            LogManager.Log("[ShopManager] Manager not found – returning stub item for BoxFishLandscape.");
                        }
                    }

                    // Save + push once per manager after all items in the box have been rolled,
                    // instead of once per item.
                    if (fishCreated) fishMgr.Save();
                    if (landscapeCreated) lsMgr.Save();
                    break;
                }

                case ShopItemType.StreakFreeze:
                {
                    // Not an inventory item — bump the freeze counter in StreakManager (saved + pushed there).
                    StreakManager.Instance?.AddFreeze(quantity);
                    for (int i = 0; i < quantity; i++)
                    {
                        results.Add(new ShopItemResult
                        {
                            id          = $"streak_freeze_{i}",
                            type        = ShopItemType.StreakFreeze,
                            rarity      = Rarity.Common,
                            name        = "streak freeze",
                            displayName = "Streak Freeze",
                            containId   = -1,
                        });
                    }
                    break;
                }
            }

            return results;
        }

        // ── BoxFishLandscape rarity roll ──────────────────────────────────────────
        // Rates: Fish common=42.01%, rare=5.25%, super_rare=1.56%, epic=0.66%, legend=0.34%, super_legend=0.19%
        //        Landscape: same rates (total ~100.02%)
        private static (bool isFish, string rarity) RollBoxFishLandscape()
        {
            float roll = UnityEngine.Random.value * 100.02f;

            if (roll < 42.01f) return (true,  "common");       roll -= 42.01f;
            if (roll <  5.25f) return (true,  "rare");         roll -=  5.25f;
            if (roll <  1.56f) return (true,  "super_rare");   roll -=  1.56f;
            if (roll <  0.66f) return (true,  "epic");         roll -=  0.66f;
            if (roll <  0.34f) return (true,  "legend");       roll -=  0.34f;
            if (roll <  0.19f) return (true,  "super_legend"); roll -=  0.19f;
            if (roll < 42.01f) return (false, "common");       roll -= 42.01f;
            if (roll <  5.25f) return (false, "rare");         roll -=  5.25f;
            if (roll <  1.56f) return (false, "super_rare");   roll -=  1.56f;
            if (roll <  0.66f) return (false, "epic");         roll -=  0.66f;
            if (roll <  0.34f) return (false, "legend");
            return (false, "super_legend");
        }

        // ══════════════════════════════════════════════════════════════════════
        //  SLOT / BALANCE HELPERS
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Returns the number of empty inventory slots for the given item type.
        /// Uses real inventory manager counts (max 50 per type, matching MaxSlot in AquariumInventoryPanel).
        /// Mirrors: services.slotManager.getEmptySlotCount(itemType)
        /// </summary>
        public int GetEmptySlotCount(ShopItemType itemType)
        {
            // Streak-freeze isn't an inventory item — it's a counter in StreakManager, so it has no slot limit.
            if (itemType == ShopItemType.StreakFreeze) return int.MaxValue;
            return Mathf.Max(0, FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
        }

    }
}

