using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Utilities;
using Spiro.Localization;
using Spiro.Shared;

namespace Spiro.Fusion
{
    /// <summary>
    /// Attached to each FusionRow prefab. Binds a FusionInfo + RarityInfo to all
    /// child UI elements.
    ///
    /// Mirrors: the renderItem lambda inside the FlatList in Fusion.tsx.
    ///
    /// Attach to: each FusionRow prefab root GameObject.
    /// Prefab path: Resources/Prefabs/Fusion/FusionRow
    /// </summary>
    public class FusionRowRenderer : MonoBehaviour
    {
        // ── Inspector refs – Rarity Target Block ──────────────────────────────
        // These are public so FusionSceneBuilder can wire them at build time.
        [Header("Rarity Target Block")]
        [SerializeField] public Image            rarityFrameBG;
        [SerializeField] public TMP_Text         rarityLabel;
        [SerializeField] public Image            itemIcon;
        [SerializeField] public TMP_Text         quantityLabel;
        [SerializeField] public TMP_Text         successRateLabel;   // "SUCCESS RATE"
        [SerializeField] public TMP_Text         successRateValue;   // "{rate}%"

        // ── Inspector refs – Fusion Button ────────────────────────────────────
        [Header("Fusion Button")]
        [SerializeField] public Button           fusionButton;
        [SerializeField] public CanvasGroup      fusionButtonGroup;  // for opacity 0.5 disabled state
        [SerializeField] public TMP_Text         fusionCostText;
        [SerializeField] public Image            fusionButtonBG;

        // ── Inspector refs – Tier Connector (index > 0 only) ─────────────────
        [Header("Tier Connector")]
        [SerializeField] public GameObject       tierConnectorRoot;
        [SerializeField] public Image            tierConnectorIcon;

        // ── Inspector refs – Material Area index == 0 ─────────────────────────
        [Header("Material Area (index 0)")]
        [SerializeField] public GameObject       materialAreaIndexZero;
        [SerializeField] public Image[]          materialSlotIcons;   // 4 slots
        [SerializeField] public TMP_Text[]       materialSlotCounts;  // 4 slots
        [SerializeField] public Button[]         materialSlotButtons; // 4 slots (all open same popup)

        [Header("Remainder Box (index 0)")]
        [SerializeField] public GameObject       remainderBox;
        [SerializeField] public TMP_Text         remainderCountText;
        [SerializeField] public Image            remainderItemIcon;
        [SerializeField] public Image            remainderRarityIcon;

        [Header("Sub Rate Box (index 0)")]
        [SerializeField] public GameObject       subRateBox;
        [SerializeField] public Button           subRateButton;
        [SerializeField] public Image            subRateIcon;
        [SerializeField] public TMP_Text         subRateCountText;

        // ── Inspector refs – Material Area index > 0 ──────────────────────────
        [Header("Material Area (index > 0)")]
        [SerializeField] public GameObject       materialAreaIndexAboveZero;
        [SerializeField] public Image            extendedItemBG;
        [SerializeField] public Image            extendedItemIcon;
        [SerializeField] public Image            extendedRarityIcon;
        [SerializeField] public TMP_Text         extendedMaterialCount;

        [Header("Extended Remainder Box")]
        [SerializeField] public GameObject       extendedRemainderBox;
        [SerializeField] public TMP_Text         extendedRemainderCountText;
        [SerializeField] public Image            extendedRemainderItemIcon;
        [SerializeField] public Image            extendedRemainderRarityIcon;
        
        [Header("Refactor")]
        [SerializeField] private FishTankIconConfig fishTankIconConfig;

        // ── Runtime state ──────────────────────────────────────────────────────
        private FusionInfo          _fusionInfo;
        private RarityInfo          _rarityInfo;
        private int                 _rowIndex;
        private FusionSceneManager  _manager;

        private LocalizedText _rarityLabelLocalized;
        private bool _rarityLabelLocalizedResolved;

        // ── Public API ─────────────────────────────────────────────────────────

        /// <summary>
        /// Called by FusionSceneBuilder at build time to wire all UI references into this renderer.
        /// Allows procedural scene construction without requiring [SerializeField] assignments
        /// in the Inspector.
        /// </summary>
        public void Configure(
            Image rarityFrameBG,
            TMP_Text rarityLabel,
            Image itemIcon,
            TMP_Text quantityLabel,
            TMP_Text successRateLabel,
            TMP_Text successRateValue,
            Button fusionButton,
            CanvasGroup fusionButtonGroup,
            TMP_Text fusionCostText,
            Image fusionButtonBG,
            GameObject tierConnectorRoot,
            Image tierConnectorIcon,
            GameObject materialAreaIndexZero,
            Image[] materialSlotIcons,
            TMP_Text[] materialSlotCounts,
            Button[] materialSlotButtons,
            GameObject remainderBox,
            TMP_Text remainderCountText,
            Image remainderItemIcon,
            Image remainderRarityIcon,
            GameObject subRateBox,
            Button subRateButton,
            Image subRateIcon,
            TMP_Text subRateCountText,
            GameObject materialAreaIndexAboveZero,
            Image extendedItemBG,
            Image extendedItemIcon,
            Image extendedRarityIcon,
            TMP_Text extendedMaterialCount,
            GameObject extendedRemainderBox,
            TMP_Text extendedRemainderCountText,
            Image extendedRemainderItemIcon,
            Image extendedRemainderRarityIcon)
        {
            this.rarityFrameBG               = rarityFrameBG;
            this.rarityLabel                 = rarityLabel;
            this.itemIcon                    = itemIcon;
            this.quantityLabel               = quantityLabel;
            this.successRateLabel            = successRateLabel;
            this.successRateValue            = successRateValue;
            this.fusionButton                = fusionButton;
            this.fusionButtonGroup           = fusionButtonGroup;
            this.fusionCostText              = fusionCostText;
            this.fusionButtonBG              = fusionButtonBG;
            this.tierConnectorRoot           = tierConnectorRoot;
            this.tierConnectorIcon           = tierConnectorIcon;
            this.materialAreaIndexZero       = materialAreaIndexZero;
            this.materialSlotIcons           = materialSlotIcons;
            this.materialSlotCounts          = materialSlotCounts;
            this.materialSlotButtons         = materialSlotButtons;
            this.remainderBox                = remainderBox;
            this.remainderCountText          = remainderCountText;
            this.remainderItemIcon           = remainderItemIcon;
            this.remainderRarityIcon         = remainderRarityIcon;
            this.subRateBox                  = subRateBox;
            this.subRateButton               = subRateButton;
            this.subRateIcon                 = subRateIcon;
            this.subRateCountText            = subRateCountText;
            this.materialAreaIndexAboveZero  = materialAreaIndexAboveZero;
            this.extendedItemBG              = extendedItemBG;
            this.extendedItemIcon            = extendedItemIcon;
            this.extendedRarityIcon          = extendedRarityIcon;
            this.extendedMaterialCount       = extendedMaterialCount;
            this.extendedRemainderBox        = extendedRemainderBox;
            this.extendedRemainderCountText  = extendedRemainderCountText;
            this.extendedRemainderItemIcon   = extendedRemainderItemIcon;
            this.extendedRemainderRarityIcon = extendedRemainderRarityIcon;
        }

        /// <summary>
        /// Called by FusionSceneManager.RebuildRows() to populate this row.
        /// </summary>
        public void Bind(RarityInfo rarityInfo, FusionInfo fusionInfo, int rowIndex, FusionSceneManager manager)
        {
            _rarityInfo = rarityInfo;
            _fusionInfo = fusionInfo;
            _rowIndex   = rowIndex;
            _manager    = manager;

            RefreshAll();
        }

        private void RefreshAll()
        {
            RefreshRarityTarget();
            RefreshFusionButton();
            RefreshTierConnector();
            RefreshMaterialArea();
        }

        // ── Rarity Target Block ────────────────────────────────────────────────

        private void RefreshRarityTarget()
        {
            // Frame background
            var frameSprite = ResourcesLoader.LoadSprite(_rarityInfo.framePath);
            if (rarityFrameBG != null && frameSprite != null) rarityFrameBG.sprite = frameSprite;

            // Rarity label
            if (rarityLabel != null)
            {
                if (!_rarityLabelLocalizedResolved)
                {
                    _rarityLabelLocalized = rarityLabel.GetComponent<LocalizedText>();
                    _rarityLabelLocalizedResolved = true;
                }
                if (_rarityLabelLocalized != null) _rarityLabelLocalized.SetText(_rarityInfo.rarityKey);
                else rarityLabel.text = _rarityInfo.name;
                // rarityLabel.color = _rarityInfo.labelColor;
            }

            // Item icon (icon_fishTank, icon_fish, …)
            if (itemIcon != null)
            {
                if (_manager.SelectedTab == FusionItemType.FishTank)
                {
                    var fishTankRarity = RarityHelper.FromFusionRarity(_rarityInfo.rarity);
                    itemIcon.sprite = fishTankIconConfig.GetSprite(fishTankRarity);
                }
                else
                {
                    var iconSprite = ResourcesLoader.LoadSprite(FusionData.GetItemIconPath(_manager.SelectedTab));
                    itemIcon.sprite = iconSprite;
                }
            }

            // Quantity label: x{fusionCount}
            if (quantityLabel != null) quantityLabel.text = $"x{_fusionInfo.fusionCount}";

            // Success rate
            if (successRateValue != null)
            {
                int displayRate = _rowIndex == 0
                    ? Mathf.Min(_fusionInfo.fusionRate + _manager.RateSubItems, 100)
                    : _fusionInfo.fusionRate;
                successRateValue.text = $"{displayRate}%";
            }
        }

        // ── Fusion Button ──────────────────────────────────────────────────────

        private void RefreshFusionButton()
        {
            bool can = _fusionInfo.canFusion;

            if (fusionButtonGroup != null)
            {
                fusionButtonGroup.alpha        = can ? 1f : 0.5f;
                fusionButtonGroup.interactable = can;
                fusionButtonGroup.blocksRaycasts = can;
            }

            if (fusionButton != null)
            {
                fusionButton.interactable = can;
                fusionButton.onClick.RemoveAllListeners();
                if (can) fusionButton.onClick.AddListener(OnFusionButtonPressed);
            }

            // Cost text
            if (fusionCostText != null)
            {
                if (!can) fusionCostText.text = "--";
                else if (_rowIndex == 0 && _manager.RateSubItems != 0)
                    fusionCostText.text = _manager.MainFusionCost.ToString("F0");
                else
                    fusionCostText.text = _fusionInfo.cost.ToString("F0");
            }
        }

        private void OnFusionButtonPressed()
        {
            if (_manager == null || _manager.IsProcessing) return;

            VibrationHelper.Vibrate();
            if (_rowIndex == 0)
                _manager.HandleFusion(_rarityInfo.rarityKey);
            else
                _manager.HandleFusionExtend(_rowIndex);
        }

        // ── Tier Connector ─────────────────────────────────────────────────────

        private void RefreshTierConnector()
        {
            bool showConnector = _rowIndex > 0;
            if (tierConnectorRoot != null)
            {
                tierConnectorRoot.SetActive(showConnector);
                // Keep connector behind Frame and FusionButton in the same row.
                // The row below is always a later sibling in Content (RebuildRows adds rows
                // in reverse order), so it renders on top and hides the bottom overlap.
                if (showConnector)
                    tierConnectorRoot.transform.SetAsFirstSibling();
            }
            if (showConnector && tierConnectorIcon != null)
            {
                string path = _fusionInfo.canFusion ? ResourcesPath.Fusion.TierOn : ResourcesPath.Fusion.TierOff;
                var sprite  = ResourcesLoader.LoadSprite(path);
                if (sprite != null) tierConnectorIcon.sprite = sprite;
            }
        }

        // ── Material Areas ─────────────────────────────────────────────────────

        private void RefreshMaterialArea()
        {
            bool isBaseRow = _rowIndex == 0;
            if (materialAreaIndexZero      != null) materialAreaIndexZero.SetActive(isBaseRow);
            if (materialAreaIndexAboveZero != null) materialAreaIndexAboveZero.SetActive(!isBaseRow);

            if (isBaseRow)
                RefreshBaseRowMaterials();
            else
                RefreshExtendedRowMaterials();
        }

        // ── Base Row (index == 0) ──────────────────────────────────────────────

        private void RefreshBaseRowMaterials()
        {
            int itemCount = _manager.SelectedMainItemIds.Count;
            Sprite tabIconSprite;
            if (_manager.SelectedTab == FusionItemType.FishTank)
            {
                var fishTankRarity = RarityHelper.FromFusionRarity(_rarityInfo.rarity);
                tabIconSprite = fishTankIconConfig.GetSprite(fishTankRarity - 1);
            }
            else
            {
                var iconSprite = ResourcesLoader.LoadSprite(FusionData.GetItemIconPath(_manager.SelectedTab));
                tabIconSprite = iconSprite;
            }
            var plusSprite    = ResourcesLoader.LoadSprite(ResourcesPath.Fusion.IconPlus);

            // 4 material slots
            for (int i = 0; i < 4; i++)
            {
                if (materialSlotIcons == null || i >= materialSlotIcons.Length) break;

                bool showItem  = itemCount > 0 && i < itemCount && itemCount <= 4;
                bool showCount = itemCount > 4 && i == 3;

                if (itemCount > 4 && i < 3) showItem = true;
                if (itemCount > 4 && i == 3) showItem = true;

                var icon = materialSlotIcons[i];
                if (icon != null) icon.sprite = (showItem ? tabIconSprite : plusSprite);

                var countText = materialSlotCounts != null && i < materialSlotCounts.Length ? materialSlotCounts[i] : null;
                if (countText != null)
                {
                    // The text lives inside a white-background parent (CountOverlay).
                    // Toggle the parent so the background is shown/hidden together with the text.
                    var countRoot = (countText.transform.parent != null && countText.transform.parent != countText.transform)
                        ? countText.transform.parent.gameObject
                        : countText.gameObject;
                    countRoot.SetActive(showCount);
                    if (showCount) countText.text = $"{itemCount - 3}";
                }
            }

            // Wire slot buttons → open main inventory popup
            if (materialSlotButtons != null)
            {
                foreach (var btn in materialSlotButtons)
                {
                    if (btn == null) continue;
                    btn.onClick.RemoveAllListeners();
                    btn.onClick.AddListener(OpenMainInventoryPopup);
                }
            }

            // Remainder box: visible only when fusion is 100% rate (4 items per fusion)
            // and there are leftover items that will be given back to the user
            bool showRemainder = _fusionInfo.fusionRate == 100 && _fusionInfo.remainder > 0;
            if (remainderBox != null) remainderBox.SetActive(showRemainder);
            if (showRemainder)
            {
                if (remainderCountText != null) remainderCountText.text = _fusionInfo.remainder.ToString();
                if (remainderItemIcon != null && tabIconSprite != null) remainderItemIcon.sprite = tabIconSprite;
                if (remainderRarityIcon != null) remainderRarityIcon.sprite = GetPreviousRarityIcon();
            }

            // Sub rate box (visible only if isShowSubFrame)
            if (subRateBox != null) subRateBox.SetActive(_fusionInfo.isShowSubFrame);
            if (_fusionInfo.isShowSubFrame)
            {
                int subCount = _manager.SelectedSubItemIds.Count;
                bool hasSub  = subCount > 0;
                if (subRateIcon != null)
                {
                    string path = hasSub ? ResourcesPath.Fusion.IconBuff : ResourcesPath.Fusion.IconPlus;
                    var s = ResourcesLoader.LoadSprite(path);
                    if (s != null) subRateIcon.sprite = s;
                }
                if (subRateCountText != null)
                {
                    subRateCountText.gameObject.SetActive(hasSub);
                    if (hasSub) subRateCountText.text = subCount.ToString();
                }
                if (subRateButton != null)
                {
                    subRateButton.onClick.RemoveAllListeners();
                    subRateButton.onClick.AddListener(OpenSubInventoryPopup);
                }
            }
        }

        // ── Extended Row (index > 0) ───────────────────────────────────────────

        private void RefreshExtendedRowMaterials()
        {
            Sprite tabIconSprite;
            if (_manager.SelectedTab == FusionItemType.FishTank)
            {
                var fishTankRarity = RarityHelper.FromFusionRarity(_rarityInfo.rarity);
                tabIconSprite = fishTankIconConfig.GetSprite(fishTankRarity - 1);
            }
            else
            {
                var iconSprite = ResourcesLoader.LoadSprite(FusionData.GetItemIconPath(_manager.SelectedTab));
                tabIconSprite = iconSprite;
            }

            // Extended item box background
            if (extendedItemBG != null)
            {
                string path  = _fusionInfo.canFusion ? ResourcesPath.Fusion.FrameMaterialOn : ResourcesPath.Fusion.FrameMaterialOff;
                var frameSp  = ResourcesLoader.LoadSprite(path);
                if (frameSp != null) extendedItemBG.sprite = frameSp;
            }

            if (extendedItemIcon != null && tabIconSprite != null)
                extendedItemIcon.sprite = tabIconSprite;

            if (extendedRarityIcon != null)
                extendedRarityIcon.sprite = GetPreviousRarityIcon();

            if (extendedMaterialCount != null)
            {
                extendedMaterialCount.text  = _fusionInfo.material.ToString();
                extendedMaterialCount.color = _fusionInfo.canFusion
                    ? new UnityEngine.Color(0.17f, 0.58f, 0.22f)   // #2b9338
                    : UnityEngine.Color.black;
            }

            // Extended remainder box
            bool showExtRemainder = _fusionInfo.remainder > 0 && _fusionInfo.canFusion;
            if (extendedRemainderBox != null) extendedRemainderBox.SetActive(showExtRemainder);
            if (showExtRemainder)
            {
                if (extendedRemainderCountText != null) extendedRemainderCountText.text = _fusionInfo.remainder.ToString();
                if (extendedRemainderItemIcon  != null && tabIconSprite != null) extendedRemainderItemIcon.sprite = tabIconSprite;
                if (extendedRemainderRarityIcon != null) extendedRemainderRarityIcon.sprite = GetPreviousRarityIcon();
            }
        }

        // ── Helpers ────────────────────────────────────────────────────────────

        /// <summary>
        /// Returns the rarity icon sprite for the rarity BELOW current row's rarity.
        /// If current rarity is Rare, returns fusion_rarity_common.
        /// Mirrors the (() => { const idx = ...; return rarityList[idx-1].icon })() in Fusion.tsx.
        /// </summary>
        private Sprite GetPreviousRarityIcon()
        {
            int rarityListIndex = (int)_rarityInfo.rarity;  // 0=Rare … 4=SuperLegend
            string path;
            if (rarityListIndex == 0)
                path = ResourcesPath.Fusion.RarityCommon;
            else
                path = FusionData.RarityList[rarityListIndex - 1].iconPath;

            return ResourcesLoader.LoadSprite(path);
        }

        private void OpenMainInventoryPopup()
        {
            // Mirrors: setInventoryMain(true) → PopupFusionInventoryMain
            // All popups must go through PopupManager (see fusion.md § Popup System).
            // FusionInventoryPopup.Instance is NOT used because that component is never
            // placed in the scene by the builder; going through PopupManager.GetOrLoad()
            // loads/caches the prefab correctly and guarantees the popup is shown.
            if (_manager == null) return;
            var pm = Spiro.Shared.PopupManager.Instance;
            if (pm == null)
            {
                LogManager.LogWarning("[FusionRowRenderer] PopupManager not found in scene.");
                return;
            }
            var go = pm.GetOrLoad(Spiro.Shared.PopupManager.FusionInventoryMain);
            if (go == null)
            {
                LogManager.LogWarning("[FusionRowRenderer] FusionInventoryMainPopup prefab not found. " +
                                 "Run PopupPrefabsBuilder first.");
                return;
            }
            // Configure popup before showing it
            VibrationHelper.Vibrate();
            var popup = go.GetComponent<PopupFusionInventoryMain>();
            if (popup != null)
                popup.Open(_manager.SelectedTab, _manager.SelectedRarityIndex, _manager.SelectedMainItemIds);
            go.SetActive(true);
            pm.LogPopupOpen(Spiro.Shared.PopupManager.FusionInventoryMain, "fusion_select_main_material");
        }

        private void OpenSubInventoryPopup()
        {
            // Mirrors: setInventorySub(true) → PopupFusionInventorySub
            if (_manager == null) return;
            var pm = Spiro.Shared.PopupManager.Instance;
            if (pm == null)
            {
                LogManager.LogWarning("[FusionRowRenderer] PopupManager not found in scene.");
                return;
            }
            var go = pm.GetOrLoad(Spiro.Shared.PopupManager.FusionInventorySub);
            if (go == null)
            {
                LogManager.LogWarning("[FusionRowRenderer] FusionInventorySubPopup prefab not found. " +
                                 "Run PopupPrefabsBuilder first.");
                return;
            }
            // Configure popup before showing it
            VibrationHelper.Vibrate();
            var popup = go.GetComponent<PopupFusionInventorySub>();
            if (popup != null)
                popup.Open(_manager.SelectedTab, _manager.SelectedRarityIndex,
                           _manager.SelectedSubItemIds,
                           _manager.FusionInfoList?.Count > 0 ? _manager.FusionInfoList[0].fusionRate : 75f);
            go.SetActive(true);
            pm.LogPopupOpen(Spiro.Shared.PopupManager.FusionInventorySub, "fusion_select_sub_material");
        }
    }
}

