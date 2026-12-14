using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;
using System;
using Spiro.Config;
using TMPro;
using Spiro.Shop;
using System.Collections.Generic;

public class OfferPremiumPopup : MonoBehaviour
{
    [SerializeField] private Button btnClose;
    [SerializeField] private Button btnBuy;
    [SerializeField] private Button btnMoreBenefits;
    [SerializeField] private TMP_Text priceText;

    [Header("Benefit Localization")]
    [SerializeField] private TMP_Text fullPlayModeText;
    [SerializeField] private TMP_Text adFreeText;
    [SerializeField] private TMP_Text unlimitedSoundscapesText;
    [SerializeField] private TMP_Text longerSessionsText;
    [SerializeField] private TMP_Text plus9MoreText;

    private void Awake()
    {
        AttachLocalization(fullPlayModeText, "full_play_mode");
        AttachLocalization(adFreeText, "ad_free_experience");
        AttachLocalization(unlimitedSoundscapesText, "unlimited_soundscapes");
        AttachLocalization(longerSessionsText, "longer_sessions");
        AttachLocalization(plus9MoreText, "plus_9_more_premium_benefits");
    }

    private void AttachLocalization(TMP_Text textComp, string key)
    {
        if (textComp == null) return;
        var loc = textComp.GetComponent<Spiro.Localization.LocalizedText>();
        if (loc == null)
        {
            loc = textComp.gameObject.AddComponent<Spiro.Localization.LocalizedText>();
        }
        loc.SetText(key);
    }

    private void Start()
    {
        if (btnClose != null)
            btnClose.onClick.AddListener(OnCloseClicked);
            
        if (btnBuy != null)
            btnBuy.onClick.AddListener(OnBuyClicked);

        if (btnMoreBenefits != null)
            btnMoreBenefits.onClick.AddListener(OnMoreBenefitsClicked);
    }

    private void OnEnable()
    {
        UpdatePrice();
        PurchaseManager.OnInitialized += UpdatePrice;
    }

    private void OnDisable()
    {
        PurchaseManager.OnInitialized -= UpdatePrice;
    }

    private void UpdatePrice()
    {
        if (priceText != null) 
        {
            priceText.text = PurchaseManager.GetPrice(ShopIAPManager.YearlySubsPack);
        }
    }

    private async void OnBuyClicked()
    {
        Utilities.VibrationHelper.Vibrate();
        FtueV3StepAnalytics.TrackInteraction(FtueV3SubState.Offer, FtueV3Interaction.BuyOffer);

        if (ShopManager.Instance == null) return;
        
        // Prevent double clicking
        if (btnBuy != null) btnBuy.interactable = false;
        
        bool success = await ShopManager.Instance.BuySubscriptionAsync(ShopIAPManager.YearlySubsPack);

        // ftue_v4-only: the store result of the BuyOffer tap (v3 had no result step).
        if (FtueV4StepAnalytics.IsCurrentModule<Spiro.Tutorial.NewFlow.Actions.Action_ShowOffer>())
            FtueV4StepAnalytics.TrackInteraction(FtueV4SubState.Offer,
                success ? FtueV4Interaction.PurchaseSuccess : FtueV4Interaction.PurchaseFailed);
        
        if (btnBuy != null) btnBuy.interactable = true;

        if (!success)
        {
            LogManager.Log("[OfferPremiumPopup] Purchase Failed or Declined");
            PopupManager.Instance?.ShowNotification("error", "purchase_failed_please_try_again", "offer_premium");
            return;
        }

        LogManager.Log("[OfferPremiumPopup] Purchase Success");
        
        // Show success notification, then when they click OK, show the items they got!
        PopupManager.Instance?.ShowNotification("notification", "purchase_successfully", "offer_premium", onClose: () => {
            GrantPremiumItemsAndContinue();
        });
    }

    public void GrantPremiumItemsAndContinue()
    {
        // Move to the next FTUE step
        if (!Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
        {
            NewTutorialManager.CurrentModule = NewTutorialModule.NotificationPermission;
        }
        
        Spiro.Inventory.FishTankData tankData = null;

        Spiro.Config.TutorialV2PremiumSetup? setupData = null;
        if (GameNavigationService.Instance != null && GameNavigationService.Instance.TutorialV2Setup.HasValue)
        {
            setupData = GameNavigationService.Instance.TutorialV2Setup.Value;
        }
        else
        {
            var config = UnityEngine.Resources.Load<Spiro.Config.TutorialV2Config>("TutorialV2Config");
            if (config != null && config.options != null && config.options.Count > 0)
            {
                int tankIndex = NewTutorialManager.PremiumTankIndex;
                if (tankIndex >= 0 && tankIndex < config.options.Count)
                {
                    setupData = config.options[tankIndex];
                }
                else
                {
                    setupData = config.options[0];
                }
            }
        }

        // Grant the items independently without placing them in the active tank
        if (setupData.HasValue)
        {
            var setup = setupData.Value;
            
            string rarityStr = RarityHelper.ToSnakeCase(setup.rarity);
            string bgPath = setup.backgroundPath;
            if (bgPath.Contains("/")) bgPath = bgPath.Split('/')[1]; // e.g. "rare/r1" -> "r1"

            var tankManager = Spiro.Inventory.FishTankManager.Instance;

            // Grant Tank (Background + Pedestal)
            if (tankManager != null)
            {
                var createdTanks = tankManager.CreateFishTankWithRarity(1, rarityStr, false);
                if (createdTanks != null && createdTanks.Count > 0)
                {
                    tankData = createdTanks[0];
                    tankData.pedestalId = setup.pedestalId;
                    tankData.backgroundPath = bgPath;
                    tankData.active = false;
                    tankData.isBackground = false;

                    // Also grant every fish and landscape the tutorial showed inside this tank so the
                    // premium tank the user bought arrives fully furnished exactly as previewed.
                    GrantTankContents(setup, tankData.id);

                    tankManager.Save();
                    // Equip the newly bought tank immediately so its background naturally persists in HomeScene
                    tankManager.ActiveFishTank(tankData.id);
                    tankManager.SetActiveBackground(tankData.id);

                    // User bought premium and received the premium fish tank: the inventory
                    // TutorialPopup is now redundant, so flag the FTUE flow to skip it and jump
                    // straight to the login step after the notification-permission popup.
                    NewTutorialManager.BoughtPremiumInOffer = true;

                    // Mark the inventory TutorialPopup as completed — exactly what it sets for a
                    // new-FTUE user who skips it (see Fusion/TutorialPopup.cs). This makes every
                    // gate keyed off TutorialMainState behave as "done", so opening the Inventory
                    // tab from the TabBar no longer shows the contextual tutorial. Keeping the state
                    // in sync here is preferred over special-casing BoughtPremiumInOffer in the
                    // TabButton / InventorySceneManager trigger. The setter persists + pushes to the
                    // server; IsFlowActive() (keyed on CurrentModule) keeps the FTUE banner gated
                    // until the flow's real end, so the remaining notification/login steps are fine.
                    if (UserService.Instance != null)
                    {
                        UserService.Instance.TutorialMainState = TutorialMainState.Done;
                        UserService.Instance.TutorialSubState = TutorialSubState.Done;
                    }
                }
            }
        }
        
        PopupManager.Instance?.Hide("OfferPremiumPopup");
        
        if (GameNavigationService.Instance != null)
        {
            GameNavigationService.Instance.GamePlayIsTutorialV2 = false;
            GameNavigationService.Instance.TutorialV2Setup = null;
            GameNavigationService.Instance.TutorialV2LandscapeSlots = null;
        }
        ContinueFlow();
        Destroy(gameObject);
    }

    /// <summary>
    /// Create the fish and landscapes defined on the tutorial setup and place them inside the
    /// newly granted tank. Items are created with save:false and each manager is saved once at the
    /// end to avoid a per-item server push inside the loop.
    /// </summary>
    private void GrantTankContents(Spiro.Config.TutorialV2PremiumSetup setup, int fishTankId)
    {
        bool fishDirty = false;
        bool landscapeDirty = false;

        var fishManager = Spiro.Inventory.FishManager.Instance;
        if (fishManager != null && setup.fishNames != null)
        {
            foreach (var fishName in setup.fishNames)
            {
                var data = new FishCreationData
                {
                    fishTankId = fishTankId,
                    rarity     = GetFishRarity(fishName),
                    name       = FishNameHelper.GetFishNameString(fishName),
                };
                if (fishManager.CreateFishFromTestData(data, save: false)) fishDirty = true;
            }
        }

        var landscapeManager = Spiro.Inventory.LandscapeManager.Instance;
        if (landscapeManager != null && setup.landscapes != null)
        {
            // The tutorial preview placed config landscape[i] on a reading-order-sorted pedestal slot,
            // captured in TutorialV2LandscapeSlots. Reuse those exact slots so the granted tank mirrors
            // what the user saw; fall back to the list index when the capture is missing/mismatched.
            var slots = GameNavigationService.Instance?.TutorialV2LandscapeSlots;
            for (int i = 0; i < setup.landscapes.Count; i++)
            {
                var mockCfg = setup.landscapes[i];
                bool wantCreature = !string.IsNullOrEmpty(mockCfg.creatureName) && mockCfg.creatureName != "none";
                int pedestalPos = (slots != null && i < slots.Count) ? slots[i] : i;
                var data = new LandscapeCreationData
                {
                    fishTankId  = fishTankId,
                    rarity      = mockCfg.rarity,
                    name        = mockCfg.name,
                    pedestalPos = pedestalPos,
                    creature    = wantCreature ? new Creature { name = mockCfg.creatureName } : null,
                };
                if (landscapeManager.CreateLandscapeFromTestData(data, save: false)) landscapeDirty = true;
            }
        }

        if (fishDirty) fishManager.Save();
        if (landscapeDirty) landscapeManager.Save();

        // Mirror the normal item-creation flow: a crowded collection (>= 16 of any single type)
        // earns the fusion tutorial. CreateXWithRarity does this automatically, but the FromTestData
        // create paths used above don't, so re-check each type once with its final count here. The
        // helper is a no-op once the tutorial is already earned/done and only fires at most once, so
        // the granted tank (checked inside CreateFishTankWithRarity) plus these calls together honor
        // "at least one of Fish / Landscape / Fish Tank reached the threshold".
        UserService.MaybeReadyFusionTutorial(fishManager != null ? fishManager.Count : 0);
        UserService.MaybeReadyFusionTutorial(landscapeManager != null ? landscapeManager.Count : 0);
        UserService.MaybeReadyFusionTutorial(Spiro.Inventory.FishTankManager.Instance != null ? Spiro.Inventory.FishTankManager.Instance.Count : 0);
    }

    /// <summary>
    /// Derive a granted fish's rarity from its name. Epic/Legend/Super-Legend fish carry their
    /// tier in the enum prefix; the generic Fish1–6 sprites have no intrinsic tier and are granted
    /// as Super Rare (they belong to the common/rare/super_rare name pool, not the tank's tier).
    /// </summary>
    private static Rarity GetFishRarity(FishName fish)
    {
        string s = fish.ToString();
        if (s.StartsWith("SL_")) return Rarity.SuperLegend;
        if (s.StartsWith("L_"))  return Rarity.Legend;
        if (s.StartsWith("E_"))  return Rarity.Epic;
        return Rarity.SuperRare;
    }

    private void OnCloseClicked()
    {
        Utilities.VibrationHelper.Vibrate();
        FtueV3StepAnalytics.TrackInteraction(FtueV3SubState.Offer, FtueV3Interaction.CloseOffer);
        LogManager.Log("[OfferPremiumPopup] Purchase Declined");
        
        // Move to the next FTUE step
        if (!Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
        {
            NewTutorialManager.CurrentModule = NewTutorialModule.NotificationPermission;
        }
        
        // Clean up the tutorial state so it doesn't leak into HomeScene/TutorialV1
        if (GameNavigationService.Instance != null)
        {
            GameNavigationService.Instance.GamePlayIsTutorialV2 = false;
            GameNavigationService.Instance.TutorialV2Setup = null;
            GameNavigationService.Instance.TutorialV2LandscapeSlots = null;
        }
        
        // Refresh background to revert to the common tank
        BackgroundAnimation.Instance?.PlayBackground();
        
        PopupManager.Instance?.Hide("OfferPremiumPopup");
        ContinueFlow();
        Destroy(gameObject);
    }

    // Offer-popup taps: ftue_v4 step_index 9 while the v4 ShowOffer module runs, else ftue_v3 index 10.
    private static void TrackFtueOffer(string stepName)
    {
        if (FtueV4StepAnalytics.IsCurrentModule<Spiro.Tutorial.NewFlow.Actions.Action_ShowOffer>())
            FtueV4StepAnalytics.TrackInteraction(FtueV4SubState.Offer, stepName);
        else
            FtueV3StepAnalytics.TrackInteraction(FtueV3SubState.Offer, stepName);
    }

    private void ContinueFlow()
    {
        if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
        {
            Spiro.Tutorial.NewFlow.TutorialSystem.Instance.CompleteCurrentModule();
        }
        else
        {
            NewTutorialManager.ContinueFTUEFlow();
        }
    }

    private void OnMoreBenefitsClicked()
    {
        Utilities.VibrationHelper.Vibrate();
        FtueV3StepAnalytics.TrackInteraction(FtueV3SubState.Offer, FtueV3Interaction.MoreBenefits);
        PopupManager.Instance?.ShowSubscription("offer_premium_more_benefits");
    }
}
