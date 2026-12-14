using System;
using System.Collections.Generic;
using Spine.Unity;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Localization;
using Spiro.Shared;
using Utilities;

namespace Spiro.Shop
{
    public class PopupBuySuccess : MonoBehaviour
    {
        [SerializeField] private SpineConfig config;
        [SerializeField] private IconConfig iconConfig;
        
        [Header("Frame")]
        [SerializeField] private GameObject popupRoot;
        [SerializeField] private RectTransform frame;
        [SerializeField] private GameObject fishTankCard;
        [SerializeField] private GameObject fishCard;
        [SerializeField] private GameObject landscapeCard;

        [Header("Header")]
        [SerializeField] private Button    closeButton;
        [SerializeField] private TMP_Text  titleText;

        [Header("Item Card")]
        [SerializeField] private Image    itemCardBG;
        [SerializeField] private Image    itemHeaderBG;
        [SerializeField] private TMP_Text itemDisplayName;
        
        [Header("Fish Tank")]
        [SerializeField] private FishTankIconConfig fishTankIconConfig;
        [SerializeField] private Image fishTankIcon;
        
        [Header("Fish")]
        [SerializeField] private SkeletonGraphic fishSpine;

        [Header("Landscape")]
        [SerializeField] private SkeletonGraphic landscapeSpine;
        [SerializeField] private SkeletonGraphic creatureSpine;

        [Header("Stats")]
        [SerializeField] private StatSingle statSinglePrefab;
        [SerializeField] private StatDouble statDoublePrefab;
        [SerializeField] private Transform  statsArea;

        [Header("Buttons")]
        [SerializeField] private GameObject okButtonGroup;
        [SerializeField] private Button     okButton;
        [SerializeField] private GameObject skipContinueGroup;
        [SerializeField] private Button     skipButton;
        [SerializeField] private Button     continueButton;
        [SerializeField] private TMP_Text   continueBadgeText;
        
        private Action _onClose;
        private Action _onSummary;
        private List<ShopItemResult> _items;
        private int                 _currentIndex;

        private LocalizedText _titleLocalized;
        private LocalizedText _itemDisplayNameLocalized;

        private void Awake()
        {
            _titleLocalized = titleText != null ? titleText.GetComponent<LocalizedText>() : null;
            _itemDisplayNameLocalized = itemDisplayName != null ? itemDisplayName.GetComponent<LocalizedText>() : null;

            closeButton?.onClick.AddListener(HandleClose);
            okButton?.onClick.AddListener(HandleClose);
            skipButton?.onClick.AddListener(HandleSkip);
            continueButton?.onClick.AddListener(HandleContinue);
        }
        
        public void Show(List<ShopItemResult> items, Action onClose, Action onSummary)
        {
            _items        = items;
            _currentIndex = 0;
            _onClose      = onClose;
            _onSummary    = onSummary;
            
            gameObject.SetActive(true);
            if (popupRoot != null && popupRoot != gameObject) popupRoot.SetActive(true);
            
            RefreshCard();
        }

        private void Hide()
        {
            if (popupRoot != null && popupRoot != gameObject) popupRoot.SetActive(false);
            gameObject.SetActive(false);
        }

        // ── Handlers ─────────────────────────────────────────────────────────

        /// <summary>Mirrors handleContinue()</summary>
        private void HandleContinue()
        {
            if (_currentIndex < _items.Count - 1)
            {
                VibrationHelper.Vibrate();
                _currentIndex++;
                RefreshCard();
            }
        }

        /// <summary>Mirrors handleSkip() → onSummary</summary>
        private void HandleSkip()
        {
            VibrationHelper.Vibrate();
            _onSummary?.Invoke();
        }

        /// <summary>
        /// Mirrors handleClose():
        ///   if quantity > 1 → onSummary, else onClose
        /// </summary>
        private void HandleClose()
        {
            VibrationHelper.Vibrate();
            if (_items != null && _items.Count > 1)
                _onSummary?.Invoke();
            else
                _onClose?.Invoke();

            Hide();
        }

        // ── UI update ─────────────────────────────────────────────────────────

        private void RefreshCard()
        {
            if (_items == null || _currentIndex >= _items.Count) return;

            var item = _items[_currentIndex];
            var quantity = _items.Count;

            // Title — if the name maps to a real localization key (e.g. "Fish Tank" → "fish_tank"),
            // resolve the localized label on the fast exact-key path; otherwise keep the normal flow
            // (show the raw title-cased name).
            var titleName = Helpers.ToTitleCase(Helpers.GetItemName(item.name));
            var titleKey  = titleName.Replace(" ", "_").ToLowerInvariant();
            var localizedTitle = LocalizationService.Resolve(titleKey);
            if (_titleLocalized != null)
            {
                if (localizedTitle != null) _titleLocalized.SetText(titleKey);
                else                        _titleLocalized.SetText(titleName);
            }
            else titleText.text = localizedTitle ?? titleName;

            // Colors
            if (!RarityHelper.RarityColors.TryGetValue(item.rarity, out var colors)) return;
            itemHeaderBG.color = colors.topColor;
            itemCardBG.color = colors.bodyColor;

            // Display name
            if (_itemDisplayNameLocalized != null) _itemDisplayNameLocalized.SetText(item.displayName);
            else itemDisplayName.text = item.displayName;
            
            // Card
            fishTankCard.SetActive(item.type == ShopItemType.FishTank);
            fishCard.SetActive(item.type == ShopItemType.Fish);
            landscapeCard.SetActive(item.type == ShopItemType.Landscape);

            // Icon
            RefreshIcon(item);
            
            // Stats
            switch (item.type)
            {
                case ShopItemType.FishTank:
                    var ftFirstStat = $"{item.firstStat}";
                    var ftSecondStat = $"{item.secondStat}";
                    RefreshStats(ShopItemType.FishTank, ftFirstStat, ftSecondStat);
                    break;
                case ShopItemType.Fish:
                    var fFirstStat = $"{item.firstStat}%";
                    var fSecondStat = $"{item.secondStat}";
                    var fThirdStat = $"{item.fishSize}";
                    var fForthStat = item.containId == -1 ? "none" : $"{item.containId}";
                    RefreshStats(ShopItemType.Fish, fFirstStat, fSecondStat, fThirdStat, fForthStat);
                    break;
                case ShopItemType.Landscape:
                    var lsFirstStat = $"{item.firstStat}%";
                    var lsSecondStat = $"{item.secondStat}";
                    var lsThirdStat = item.containId == -1 ? "none" : $"{item.containId}";
                    RefreshStats(ShopItemType.Landscape, lsFirstStat, lsSecondStat, lsThirdStat);
                    break;
            }

            // Buttons: show OK when on last item, else show Skip/Continue
            var isLast = (_currentIndex == quantity - 1);
            okButtonGroup.SetActive(isLast);
            skipContinueGroup.SetActive(!isLast);
            continueBadgeText.text = (quantity - _currentIndex - 1).ToString();
        }

        private void RefreshIcon(ShopItemResult item)
        {
            switch (item.type)
            {
                case ShopItemType.FishTank:
                    fishTankIcon.sprite = fishTankIconConfig.GetSprite(item.rarity);
                    break;
                case ShopItemType.Fish:
                    // Every fish renders through the Spine graphic. Basic fish (fish1–fish6) share one
                    // skeleton (CRT_-_Basic_Fish) and differ only by skin: fishType N selects skin index
                    // N-1, i.e. fishType 1 → SKIN_01.
                    if (fishSpine)
                    {
                        fishSpine.gameObject.SetActive(true);
                        fishSpine.skeletonDataAsset = config.GetSpine(item.name);
                        fishSpine.Initialize(true);

                        if (TryGetBasicFishType(item.name, out int fishType))
                            ApplyBasicFishSkin(fishType);
                    }
                    break;
                case ShopItemType.Landscape:
                    var scale = RarityHelper.ToSpineScale(item.rarity);
                    landscapeSpine.skeletonDataAsset = config.GetSpine(item.name);
                    landscapeSpine.Initialize(true);
                    landscapeSpine.transform.localScale = new Vector3(scale, scale, 1);

                    // Creature overlay
                    var hasCreature = !string.IsNullOrEmpty(item.creatureName);
                    creatureSpine.gameObject.SetActive(hasCreature);
                    if (hasCreature)
                    {
                        creatureSpine.skeletonDataAsset = config.GetSpine(item.creatureName);
                        creatureSpine.Initialize(true);
                    }
                    break;
            }
        }

        // Basic fish are named "fish1"…"fish6". Returns true + the 1-based type for those; false otherwise.
        private static bool TryGetBasicFishType(string name, out int fishType)
        {
            fishType = 0;
            if (string.IsNullOrEmpty(name) || !name.StartsWith("fish")) return false;
            if (!int.TryParse(name.Substring(4), out fishType)) return false;
            return fishType >= 1 && fishType <= 6;
        }

        // Basic fish all share the CRT_-_Basic_Fish skeleton and differ only by skin. Its skins list is
        // ordered SKIN_01…SKIN_06, so fishType N maps to skin index N-1 (fishType 1 → SKIN_01, index 0).
        // Select the skin, reset slots to the setup pose so the new attachments take, then play the idle loop.
        private void ApplyBasicFishSkin(int fishType)
        {
            if (fishSpine == null || fishSpine.Skeleton == null) return;

            var skeletonData = fishSpine.Skeleton.Data;
            var skins = skeletonData.Skins;
            if (skins != null && skins.Count > 0)
            {
                int index = Mathf.Clamp(fishType - 1, 0, skins.Count - 1);
                fishSpine.Skeleton.SetSkin(skins.Items[index]);
                fishSpine.Skeleton.SetSlotsToSetupPose();
            }

            if (skeletonData.FindAnimation("Idle") != null)
                fishSpine.AnimationState.SetAnimation(0, "Idle", true);

            fishSpine.LateUpdate();
        }

        private void RefreshStats(
            ShopItemType type, 
            string firstStat, string secondStat, 
            string thirdStat = null, string forthStat = null
            )
        {
            var label1 = Helpers.GetStat1Label(type);
            var label2 = Helpers.GetStat2Label(type);
            var label3 = Helpers.GetStat3Label(type);
            var label4 = Helpers.GetStat4Label(type);

            var label1Key = Helpers.GetStat1LabelKey(type);
            var label2Key = Helpers.GetStat2LabelKey(type);
            var label3Key = Helpers.GetStat3LabelKey(type);
            var label4Key = Helpers.GetStat4LabelKey(type);

            var icon1 = GetStatIcon(label1);
            var icon2 = GetStatIcon(label2);
            var icon3 = GetStatIcon(label3);
            var icon4 = GetStatIcon(label4);

            // Clear item in stat area
            foreach (Transform child in statsArea)
            {
                Destroy(child.gameObject);
            }

            // Create stats prefab
            switch (type)
            {
                case ShopItemType.FishTank:
                    // Capacity
                    var ftStat1 = Instantiate(statSinglePrefab, statsArea).GetComponent<StatSingle>();
                    ftStat1.SetStat(label1Key, icon1, firstStat);
                    // Decor Slot
                    var ftStat2 = Instantiate(statSinglePrefab, statsArea).GetComponent<StatSingle>();
                    ftStat2.SetStat(label2Key, null, secondStat);
                    break;
                case ShopItemType.Fish:
                    // Bonus Rate - Decor Weight
                    var fStat1 = Instantiate(statDoublePrefab, statsArea).GetComponent<StatDouble>();
                    fStat1.SetStat(label1Key, icon1, firstStat, label2Key, icon2, secondStat);
                    // Fish Size - Fish Tank
                    var fStat2 = Instantiate(statDoublePrefab, statsArea).GetComponent<StatDouble>();
                    fStat2.SetStat(label3Key, icon3, thirdStat, label4Key, icon4, forthStat);
                    break;
                case ShopItemType.Landscape:
                    // Bonus Rate - Decor Weight
                    var lsStat1 = Instantiate(statDoublePrefab, statsArea).GetComponent<StatDouble>();
                    lsStat1.SetStat(label1Key, icon1, firstStat, label2Key, icon2, secondStat);
                    // Fish Tank
                    var lsStat2 = Instantiate(statDoublePrefab, statsArea).GetComponent<StatDouble>();
                    lsStat2.SetStat(label3Key, icon3, thirdStat);
                    break;
            }
        }

        // Resolve a stat's icon, hiding the "Fish Tank" stat's icon (return null) so it isn't shown.
        private Sprite GetStatIcon(string label)
        {
            if (string.IsNullOrEmpty(label) || label == Helpers.GetStat3Label(ShopItemType.Landscape)) return null;
            return iconConfig.GetIcon(label);
        }
    }
}

