using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Inventory;
using Spiro.Shared;
using Spiro.Localization;

namespace Spiro.Fusion
{
    /// <summary>
    /// Wrapper for both fusion inventory popups.
    ///
    /// PopupFusionInventoryMain – lets the player pick main material items (same rarity as target).
    ///   Mirrors: PopupFusionInventoryMain in Fusion.tsx.
    ///
    /// PopupFusionInventorySub – lets the player pick sub items to boost success rate
    ///   (items one rarity below the target).
    ///   Mirrors: PopupFusionInventorySub in Fusion.tsx.
    ///
    /// Attach to: FusionInventoryMainPopup / FusionInventorySubPopup prefabs (loaded by PopupManager).
    /// </summary>
    public class FusionInventoryPopup : MonoBehaviour
    {
        public static FusionInventoryPopup Instance { get; private set; }

        // ── Inspector refs – Main Inventory Popup ─────────────────────────────
        [Header("Main Inventory Popup")]
        [SerializeField] private GameObject mainPopupRoot;
        [SerializeField] private Button     mainConfirmButton;
        [SerializeField] private Button     mainCloseButton;
        [SerializeField] private TMP_Text   mainTitleText;
        [SerializeField] private Transform  mainItemGrid;         // ScrollRect/Viewport/Content
        [SerializeField] private TMP_Text   mainSelectedCountText; // "Selected: X"

        [Header("Sub Inventory Popup")]
        [SerializeField] private GameObject subPopupRoot;
        [SerializeField] private Button     subConfirmButton;
        [SerializeField] private Button     subCloseButton;
        [SerializeField] private TMP_Text   subTitleText;
        [SerializeField] private Transform  subItemGrid;          // ScrollRect/Viewport/Content
        [SerializeField] private TMP_Text   subSelectedCountText;  // "Selected: X"

        [Header("Shared")]
        [SerializeField] private GameObject itemCellPrefab;  // Resources/Prefabs/Inventory/InventoryItemCell

        // ── Runtime state ──────────────────────────────────────────────────────
        private FusionItemType _currentItemType;
        private int            _currentRarityIndex;
        private List<int>      _pendingMainIds = new List<int>();
        private List<int>      _pendingSubIds  = new List<int>();
        private int            _pendingSubRate;

        // Track selection-overlay GameObjects per item ID so we can toggle them
        private readonly Dictionary<int, GameObject> _mainCellOverlays = new Dictionary<int, GameObject>();
        private readonly Dictionary<int, GameObject> _subCellOverlays  = new Dictionary<int, GameObject>();

        private LocalizedText _mainTitleLocalized;
        private LocalizedText _subTitleLocalized;
        private LocalizedText _mainSelectedCountLocalized;
        private LocalizedText _subSelectedCountLocalized;

        // ── Unity lifecycle ────────────────────────────────────────────────────
        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;

            mainPopupRoot?.SetActive(false);
            subPopupRoot?.SetActive(false);

            mainConfirmButton?.onClick.AddListener(ConfirmMain);
            mainCloseButton?.onClick.AddListener(CloseMain);
            subConfirmButton?.onClick.AddListener(ConfirmSub);
            subCloseButton?.onClick.AddListener(CloseSub);

            // Lazy-load cell prefab from Resources if not set in Inspector
            if (itemCellPrefab == null)
                itemCellPrefab = ResourcesLoader.LoadPrefab(ResourcesPath.Prefab.InventoryItemCell);

            _mainTitleLocalized = mainTitleText != null ? mainTitleText.GetComponent<LocalizedText>() : null;
            _subTitleLocalized = subTitleText != null ? subTitleText.GetComponent<LocalizedText>() : null;
            _mainSelectedCountLocalized = mainSelectedCountText != null ? mainSelectedCountText.GetComponent<LocalizedText>() : null;
            _subSelectedCountLocalized = subSelectedCountText != null ? subSelectedCountText.GetComponent<LocalizedText>() : null;
        }

        // ── Public API ─────────────────────────────────────────────────────────

        /// <summary>
        /// Open the main material picker.
        /// Loads items of the given type at the selected rarity and populates the scroll grid.
        /// Mirrors: setInventoryMain(true) / PopupFusionInventoryMain visible=true in Fusion.tsx.
        /// </summary>
        public void OpenMain(FusionItemType itemType, int rarityIndex, List<int> currentIds)
        {
            _currentItemType    = itemType;
            _currentRarityIndex = rarityIndex;
            _pendingMainIds     = new List<int>(currentIds);

            // Main materials are ONE rarity BELOW the fusion target.
            // e.g. fusing → Rare:         show Common     items
            //      fusing → Super Rare:   show Rare       items
            //      fusing → Epic:         show Super Rare items
            //      fusing → Legend:       show Epic       items
            //      fusing → Super Legend: show Legend     items
            string materialRarityKey;
            string materialRarityName;
            if (rarityIndex <= 0)
            {
                materialRarityKey  = "common";
                materialRarityName = "Common";
            }
            else
            {
                var matInfo        = FusionData.RarityList[rarityIndex - 1];
                materialRarityKey  = matInfo.rarityKey;
                materialRarityName = matInfo.name ?? matInfo.rarityKey;
            }

            if (mainTitleText != null)
            {
                if (_mainTitleLocalized != null) _mainTitleLocalized.SetText("select_x_materials", itemType, materialRarityName);
                else mainTitleText.text = LocalizationService.Format("select_x_materials", itemType, materialRarityName);
            }

            // Populate grid: items of same type at the MATERIAL rarity (target - 1)
            PopulateGrid(mainItemGrid, itemType, materialRarityKey,
                         _pendingMainIds, _mainCellOverlays, isMain: true);

            UpdateSelectedCountText(mainSelectedCountText, _mainSelectedCountLocalized, _pendingMainIds.Count);
            mainPopupRoot?.SetActive(true);
        }

        /// <summary>
        /// Open the sub material picker (boost items = one rarity BELOW the target).
        /// Mirrors: setInventorySub(true) / PopupFusionInventorySub visible=true in Fusion.tsx.
        /// </summary>
        public void OpenSub(FusionItemType itemType, int rarityIndex, List<int> currentSubIds, int currentRate)
        {
            _currentItemType    = itemType;
            _currentRarityIndex = rarityIndex;
            _pendingSubIds      = new List<int>(currentSubIds);
            _pendingSubRate     = currentRate;

            // Sub-boost items are ONE rarity below the fusion target.
            // rarityIndex 0 = Rare, so sub items are "common" (index -1 → clamp to 0 as fallback).
            int subRarityIndex = Mathf.Max(0, rarityIndex - 1);
            var subRarityInfo  = FusionData.RarityList[subRarityIndex];

            if (subTitleText != null)
            {
                if (_subTitleLocalized != null) _subTitleLocalized.SetText("boost_rate_select_x", subRarityInfo.name, itemType);
                else subTitleText.text = LocalizationService.Format("boost_rate_select_x", subRarityInfo.name, itemType);
            }

            PopulateGrid(subItemGrid, itemType, subRarityInfo.rarityKey,
                         _pendingSubIds, _subCellOverlays, isMain: false);

            UpdateSelectedCountText(subSelectedCountText, _subSelectedCountLocalized, _pendingSubIds.Count);
            subPopupRoot?.SetActive(true);
        }

        // ── Grid population ────────────────────────────────────────────────────

        /// <summary>
        /// Clears <paramref name="grid"/> and fills it with item cells for items of
        /// the given <paramref name="itemType"/> and <paramref name="rarityKey"/>.
        /// Each cell shows a green selection overlay when its ID is in <paramref name="selectedIds"/>.
        /// </summary>
        private void PopulateGrid(Transform grid, FusionItemType itemType, string rarityKey,
                                  List<int> selectedIds, Dictionary<int, GameObject> overlayMap, bool isMain)
        {
            if (grid == null)
            {
                LogManager.LogWarning("[FusionInventoryPopup] Item grid Transform is null – " +
                                 "assign mainItemGrid / subItemGrid in the Inspector (or via the popup builder).");
                return;
            }

            // Remove old cells
            foreach (Transform child in grid) Destroy(child.gameObject);
            overlayMap.Clear();

            var items = LoadItemsForFusion(itemType, rarityKey);

            if (items.Count == 0)
            {
                LogManager.Log($"[FusionInventoryPopup] No items found for type={itemType} rarity={rarityKey}. " +
                           "Grid will be empty.");
            }

            foreach (var itemData in items)
            {
                int id = GetItemId(itemData);
                if (id < 0) continue;

                // Instantiate cell (reuse InventoryItemCell prefab)
                GameObject cellGO;
                if (itemCellPrefab != null)
                {
                    cellGO = Instantiate(itemCellPrefab, grid);
                    var cell = cellGO.GetComponent<InventoryItemCell>();
                    if (cell != null)
                    {
                        // Capture isMain + local id for the closure
                        bool capturedIsMain   = isMain;
                        int  capturedId       = id;
                        var  capturedOverlays = overlayMap;
                        cell.SetData(itemData, pressedId =>
                            OnCellPressed(pressedId, capturedIsMain, capturedOverlays));
                    }
                }
                else
                {
                    cellGO = CreateFallbackCell(grid, itemData);
                }

                // Green selection overlay (non-blocking so the Button beneath still receives clicks)
                var overlay = CreateSelectionOverlay(cellGO);
                overlay.SetActive(selectedIds.Contains(id));
                overlayMap[id] = overlay;
            }
        }

        // ── Cell click handler ─────────────────────────────────────────────────

        private void OnCellPressed(int id, bool isMain, Dictionary<int, GameObject> overlayMap)
        {
            if (isMain)
            {
                ToggleMainItem(id);
                if (overlayMap.TryGetValue(id, out var ov)) ov.SetActive(_pendingMainIds.Contains(id));
                UpdateSelectedCountText(mainSelectedCountText, _mainSelectedCountLocalized, _pendingMainIds.Count);
            }
            else
            {
                ToggleSubItem(id);
                if (overlayMap.TryGetValue(id, out var ov)) ov.SetActive(_pendingSubIds.Contains(id));
                UpdateSelectedCountText(subSelectedCountText, _subSelectedCountLocalized, _pendingSubIds.Count);
            }
        }

        // ── Button handlers ────────────────────────────────────────────────────

        private void ConfirmMain()
        {
            // Mirrors: onPress(ids, itemType, rate) callback of PopupFusionInventoryMain
            FusionSceneManager.Instance?.OnMainInventorySelected(_pendingMainIds, _currentItemType);
            mainPopupRoot?.SetActive(false);
        }

        private void CloseMain()
        {
            mainPopupRoot?.SetActive(false);
        }

        private void ConfirmSub()
        {
            // Mirrors: onPress(ids, itemType, rate) callback of PopupFusionInventorySub
            FusionSceneManager.Instance?.OnSubInventorySelected(_pendingSubIds, _pendingSubRate);
            subPopupRoot?.SetActive(false);
        }

        private void CloseSub()
        {
            subPopupRoot?.SetActive(false);
        }

        // ── Exposed for item cells (called externally if needed) ───────────────

        /// <summary>Toggle selection of a main item ID.</summary>
        public void ToggleMainItem(int id)
        {
            if (_pendingMainIds.Contains(id)) _pendingMainIds.Remove(id);
            else _pendingMainIds.Add(id);
        }

        /// <summary>Toggle selection of a sub item ID.</summary>
        public void ToggleSubItem(int id)
        {
            if (_pendingSubIds.Contains(id)) _pendingSubIds.Remove(id);
            else _pendingSubIds.Add(id);
        }

        /// <summary>Called by sub item cell when its rate delta changes.</summary>
        public void SetSubRate(int absoluteRate) => _pendingSubRate = absoluteRate;

        // ── Data loading ───────────────────────────────────────────────────────

        /// <summary>
        /// Returns all inventory items of <paramref name="itemType"/> matching <paramref name="rarityKey"/>.
        /// Uses the same inventory managers as AquariumInventoryPanel.
        /// </summary>
        private static List<object> LoadItemsForFusion(FusionItemType itemType, string rarityKey)
        {
            var result = new List<object>();

            switch (itemType)
            {
                case FusionItemType.FishTank:
                {
                    var mgr = FishTankManager.Instance;
                    if (mgr == null) { LogManager.LogWarning("[FusionInventoryPopup] FishTankManager not found."); break; }
                    foreach (var t in mgr.GetFishTanks())
                        if (t.rarity == rarityKey) result.Add(t);
                    break;
                }
                case FusionItemType.Fish:
                {
                    var mgr = FishManager.Instance;
                    if (mgr == null) { LogManager.LogWarning("[FusionInventoryPopup] FishManager not found."); break; }
                    foreach (var f in mgr.GetFishes())
                        if (f.rarity == rarityKey) result.Add(f);
                    break;
                }
                case FusionItemType.Landscape:
                {
                    var mgr = LandscapeManager.Instance;
                    if (mgr == null) { LogManager.LogWarning("[FusionInventoryPopup] LandscapeManager not found."); break; }
                    foreach (var l in mgr.GetLandscapes())
                        if (l.rarity == rarityKey) result.Add(l);
                    break;
                }
                case FusionItemType.Sneaker:
                case FusionItemType.Insole:
                    // TODO: wire SneakerManager / InsoleManager when available
                    LogManager.Log($"[FusionInventoryPopup] LoadItemsForFusion: {itemType} manager not yet implemented.");
                    break;
            }

            return result;
        }

        private static int GetItemId(object item)
        {
            if (item is FishTankData  t) return t.id;
            if (item is FishData      f) return f.id;
            if (item is LandscapeData l) return l.id;
            return -1;
        }

        // ── UI helpers ─────────────────────────────────────────────────────────

        private static void UpdateSelectedCountText(TMP_Text label, LocalizedText labelLocalized, int count)
        {
            if (label == null) return;
            if (labelLocalized != null) labelLocalized.SetText("selected_count", count);
            else label.text = LocalizationService.Format("selected_count", count);
        }

        /// <summary>
        /// Creates a semi-transparent green overlay Image inside <paramref name="parent"/>.
        /// The overlay is non-raycasting so clicks pass through to the Button below.
        /// </summary>
        private static GameObject CreateSelectionOverlay(GameObject parent)
        {
            var overlay = new GameObject("SelectionOverlay", typeof(RectTransform), typeof(Image));
            overlay.transform.SetParent(parent.transform, false);
            var rt = overlay.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            overlay.GetComponent<Image>().color = new Color(0.3f, 1f, 0.3f, 0.4f); // green tint
            var cg = overlay.AddComponent<CanvasGroup>();
            cg.blocksRaycasts = false; // allow click-through
            overlay.SetActive(false);
            return overlay;
        }

        /// <summary>
        /// Minimal fallback cell used when the InventoryItemCell prefab is not found.
        /// Shows rarity colour box + name text.
        /// </summary>
        private static GameObject CreateFallbackCell(Transform parent, object itemData)
        {
            var go = new GameObject("FusionItemCell_Fallback",
                typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            go.AddComponent<LayoutElement>().preferredWidth = 144f;
            go.GetComponent<LayoutElement>().preferredHeight = 144f;
            go.GetComponent<Image>().color = new Color(0.2f, 0.3f, 0.5f);

            // Name label
            var lbl = new GameObject("NameLabel", typeof(RectTransform));
            lbl.transform.SetParent(go.transform, false);
            var rt = lbl.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(4, 4);
            rt.offsetMax = new Vector2(-4, -4);
            var tmp = lbl.AddComponent<TMPro.TextMeshProUGUI>();
            tmp.fontSize  = 18f;
            tmp.color     = Color.white;
            tmp.alignment = TMPro.TextAlignmentOptions.Center;

            string label;
            if      (itemData is FishTankData  t) label = t.name;
            else if (itemData is FishData      f) label = !string.IsNullOrEmpty(f.displayName) ? f.displayName : f.name;
            else if (itemData is LandscapeData l) label = !string.IsNullOrEmpty(l.displayName) ? l.displayName : l.name;
            else                                  label = "?";

            var localized = lbl.AddComponent<LocalizedText>();
            localized.SetText(label);

            return go;
        }
    }
}
