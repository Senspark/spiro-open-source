using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Inventory;
using Spiro.Localization;
using Spiro.Shared;
using Utilities;

namespace Spiro.Fusion
{
    // ── Live-manager bridge ───────────────────────────────────────────────────────
    // Reads items from the singleton inventory managers (FishTankManager, FishManager,
    // LandscapeManager) and converts them to FusionInventoryItem.  This replaces the
    // PlayerPrefs-based FusionInventoryStore which was never populated.

    public static class InventoryBridge
    {
        // ── Rarity order ─────────────────────────────────────────────────────────
        // Mirrors React's rarityOrder in src/Types/Rarity.ts:
        //   common=1, rare=2, super_rare=3, epic=4, legend=5, super_legend=6
        // "common" MUST be included so GetUnderRarity("rare") can return common items
        // (needed by the sub popup when fusing to SuperRare using rare materials).
        private static readonly Dictionary<string, int> RarityOrder = new Dictionary<string, int>
        {
            { "common",       0 },
            { "rare",         1 },
            { "super_rare",   2 },
            { "epic",         3 },
            { "legend",       4 },
            { "super_legend", 5 },
        };

        public static int GetRarityIndex(string rarityKey)
            => RarityOrder.TryGetValue(rarityKey, out int idx) ? idx : -1;

        // ── Get all items for a type, converted to FusionInventoryItem ───────────
        public static List<FusionInventoryItem> GetAll(FusionItemType itemType)
        {
            var result = new List<FusionInventoryItem>();
            switch (itemType)
            {
                case FusionItemType.FishTank:
                    var tanks = FishTankManager.Instance?.GetFishTanks();
                    if (tanks != null)
                        foreach (var t in tanks)
                        {
                            if (t.active == true) continue;
                            
                            result.Add(new FusionInventoryItem
                            {
                                id               = t.id,
                                rarity           = t.rarity,
                                name             = t.name,
                                // Use IsNullOrEmpty so that an empty serialized displayName
                                // falls back to name (Unity's JsonUtility stores "" not null).
                                displayName      = !string.IsNullOrEmpty(t.displayName) ? t.displayName
                                    : !string.IsNullOrEmpty(t.name)        ? t.name
                                    : t.id.ToString(),
                                curDecorSlot     = t.curDecorSlot,
                                starCoreCapacity = t.starCoreCapacity,
                                curStarCore      = t.curStarCore,
                                active           = t.active,
                                fishTankId       = t.fishTankId,
                                isNew            = t.isNew,
                                hasCooldownRedDot = t.hasCooldownRedDot,
                                itemType         = itemType,
                            });
                        }
                    break;
                case FusionItemType.Fish:
                    var fishes = FishManager.Instance?.GetFishes();
                    if (fishes != null)
                        foreach (var f in fishes)
                        {
                            // Fish are eligible as fusion material whether equipped or not — the
                            // equipped (active) ones are unequipped automatically at fusion time.
                            // (FishTank tanks above still exclude the active tank.)
                            result.Add(new FusionInventoryItem
                            {
                                id          = f.id,
                                rarity      = f.rarity,
                                name        = f.name,
                                displayName = !string.IsNullOrEmpty(f.displayName) ? f.displayName
                                    : !string.IsNullOrEmpty(f.name)        ? f.name
                                    : f.id.ToString(),
                                bonusRate   = f.bonusRate,
                                fishTankId  = f.fishTankId,
                                isNew       = f.isNew,
                                itemType    = itemType,
                            });
                        }
                    break;
                case FusionItemType.Landscape:
                    var landscapes = LandscapeManager.Instance?.GetLandscapes();
                    if (landscapes != null)
                        foreach (var l in landscapes)
                        {
                            // Landscapes are eligible as fusion material whether equipped or not —
                            // the equipped (active) ones are unequipped automatically at fusion time.
                            result.Add(new FusionInventoryItem
                            {
                                id          = l.id,
                                rarity      = l.rarity,
                                name        = l.name,
                                displayName = !string.IsNullOrEmpty(l.displayName) ? l.displayName
                                    : !string.IsNullOrEmpty(l.name)        ? l.name
                                    : l.id.ToString(),
                                bonusRate   = l.bonusRate,
                                fishTankId  = l.fishTankId,
                                isNew       = l.isNew,
                                itemType    = itemType,
                            });
                        }
                    break;
                default:
                    LogManager.LogWarning($"[InventoryBridge] Item type {itemType} not yet bridged.");
                    break;
            }
            return result;
        }

        /// <summary>Returns items whose rarity exactly matches <paramref name="rarityKey"/> and are not active.</summary>
        public static List<FusionInventoryItem> GetByRarity(FusionItemType itemType, string rarityKey)
        {
            var all = GetAll(itemType);
            var result = new List<FusionInventoryItem>();
            foreach (var item in all)
                if (item.rarity == rarityKey && !item.active) result.Add(item);
            return result;
        }

        /// <summary>Returns items whose rarity is strictly BELOW <paramref name="rarityKey"/>.</summary>
        public static List<FusionInventoryItem> GetUnderRarity(FusionItemType itemType, string rarityKey)
        {
            if (!RarityOrder.TryGetValue(rarityKey, out int targetIdx))
                return new List<FusionInventoryItem>();
            var all = GetAll(itemType);
            var result = new List<FusionInventoryItem>();
            foreach (var item in all)
            {
                if (RarityOrder.TryGetValue(item.rarity, out int itemIdx) && itemIdx < targetIdx)
                    result.Add(item);
            }
            return result;
        }
    }


    // ── Shared data types ─────────────────────────────────────────────────────────

    /// <summary>
    /// A single inventory item used by both fusion inventory popups.
    /// Built live by <see cref="InventoryBridge"/> from the singleton inventory managers —
    /// not persisted itself.
    /// </summary>
    [Serializable]
    public class FusionInventoryItem
    {
        public int    id;
        public string rarity;       // "rare" | "super_rare" | "epic" | "legend" | "super_legend"
        public string name;
        public string displayName;

        // ── Extra per-type stats (populated by InventoryBridge.GetAll) ──────────
        /// <summary>FishTank: current number of decor-slot points used (shows DecorDot when &gt; 0).</summary>
        public int   curDecorSlot;
        /// <summary>FishTank: maximum star-core capacity.</summary>
        public int   starCoreCapacity;
        /// <summary>FishTank: current star-core count (used for progress bar).</summary>
        public int   curStarCore;
        /// <summary>Fish / Landscape: bonus-rate stat shown in the card footer.</summary>
        public float bonusRate;
        /// <summary>FishTank: whether this tank is the currently-active tank.</summary>
        public bool  active;
        /// <summary>Fish / Landscape: id of the fish-tank this item is equipped in (-1 = unequipped).</summary>
        public int   fishTankId;
        
        public bool  isNew;
        public bool  hasCooldownRedDot;
        public FusionItemType itemType;
    }

    // ── Popup component ───────────────────────────────────────────────────────────

    /// <summary>
    /// Main fusion material inventory picker popup.
    ///
    /// Mirrors: PopupFusionInventoryMain in app/Popups/PopupFusionInventory.tsx
    ///
    /// Prefab path: Resources/Prefabs/Popups/FusionInventoryMainPopup
    ///
    /// ── Behaviour ──
    /// • Shows all items of the selected tab/rarity from PlayerPrefs inventory.
    /// • Tab switching: FishTank ↔ Fish ↔ Landscape (icons in top bar).
    /// • Multi-select with tick checkboxes; ALL button toggles all on/off.
    /// • SELECT button → FusionSceneManager.OnMainInventorySelected(ids, itemType).
    /// • Paginated: 16 items per page, 4-column grid.
    ///
    /// ── Wire-up ──
    /// All button listeners are wired from Awake(). The builder only attaches
    /// this component and sets the serialized refs — it never touches onClick.
    /// </summary>
    public class PopupFusionInventoryMain : MonoBehaviour, IPageNavigable
    {
        // ── Inspector / builder-set refs ──────────────────────────────────────────
        [Header("Card Content")]
        [SerializeField] public Button   closeButton;

        [Header("Tab Bar")]
        [SerializeField] public Button[] tabButtons;  // [0]=FishTank [1]=Fish [2]=Landscape
        [SerializeField] public Image[]  tabIcons;    // same order — opacity driven
        [SerializeField] private GameObject _fishTankTabRedDot;
        [SerializeField] private GameObject _fishTabRedDot;
        [SerializeField] private GameObject _landscapeTabRedDot;

        [Header("Item Grid")]
        [SerializeField] public Transform itemGridContent;  // GridLayoutGroup parent
        [SerializeField] private ScrollRect itemGridScrollRect;
        /// <summary>
        /// Legacy field kept for builder-script compatibility (PopupFusionBuilder still assigns this).
        /// The popup no longer clones this template at runtime — it loads FusionCell from Resources instead.
        /// </summary>
        [HideInInspector] [SerializeField] public GameObject cellTemplate;

        [Header("Bottom Buttons")]
        [SerializeField] public Button   selectButton;
        [SerializeField] public Button   allButton;
        [SerializeField] public Image    allTickIcon;   // icon_tick inside ALL button

        [Header("Refactor")]
        [SerializeField] private Pagination pagination;
        [SerializeField] private GameObject cellPrefab;
        [SerializeField] private SpineConfig config;
        [SerializeField] private FishTankIconConfig fishTankIconConfig;

        // ── Runtime state ─────────────────────────────────────────────────────────
        private static readonly FusionItemType[] SupportedTabs =
            { FusionItemType.FishTank, FusionItemType.Fish, FusionItemType.Landscape };

        private FusionItemType          _currentTab;
        private int                     _rarityIndex;
        private HashSet<int>            _selectedIds = new HashSet<int>();
        private List<FusionInventoryItem> _currentItems = new List<FusionInventoryItem>();
        private int                     _currentPage  = 1;
        private const int               PAGE_SIZE     = 16;
        
        private HashSet<FusionInventoryItem> _viewedNewItems = new HashSet<FusionInventoryItem>();

        // Callback wired by whoever calls Open()
        private Action<List<int>, FusionItemType> _onSelect;

        // ── Unity lifecycle ───────────────────────────────────────────────────────

        private void Awake()
        {
            closeButton.onClick.AddListener(HandleClose);
            selectButton.onClick.AddListener(HandleSelect);
            allButton.onClick.AddListener(HandleToggleAll);
            pagination.Init(HandlePrev, HandleNext);

            for (int i = 0; i < tabButtons?.Length; i++)
            {
                int idx = i;
                tabButtons[i]?.onClick.AddListener(() => SetTab(SupportedTabs[idx]));
            }
            
            // Try fallback to find red dots if not assigned in Inspector
            if (_fishTankTabRedDot == null && tabButtons != null && tabButtons.Length > 0 && tabButtons[0] != null)
            {
                var dot = tabButtons[0].transform.Find("RedDotFishTank");
                if (dot != null) _fishTankTabRedDot = dot.gameObject;
            }
            if (_fishTabRedDot == null && tabButtons != null && tabButtons.Length > 1 && tabButtons[1] != null)
            {
                var dot = tabButtons[1].transform.Find("RedDotFish");
                if (dot != null) _fishTabRedDot = dot.gameObject;
            }
            if (_landscapeTabRedDot == null && tabButtons != null && tabButtons.Length > 2 && tabButtons[2] != null)
            {
                var dot = tabButtons[2].transform.Find("RedDotLanscape");
                if (dot != null) _landscapeTabRedDot = dot.gameObject;
            }
        }

        // ── Public API ────────────────────────────────────────────────────────────

        /// <summary>
        /// Open the popup.
        /// Mirrors: setInventoryMain(true) with current tab, rarityIndex, and selectedIds.
        /// </summary>
        public void Open(FusionItemType tab, int rarityIndex, List<int> currentSelectedIds,
                         Action<List<int>, FusionItemType> onSelect = null)
        {
            _currentTab  = tab;
            _rarityIndex = rarityIndex;
            _selectedIds = new HashSet<int>(currentSelectedIds ?? new List<int>());
            _onSelect    = onSelect;
            _currentPage = 1;

            LoadItems();
            RefreshTabBar();
            RebuildGrid();
            gameObject.SetActive(true);
        }

        // ── Private helpers ───────────────────────────────────────────────────────

        private void SetTab(FusionItemType newTab)
        {
            if (newTab == _currentTab) return;
            
            VibrationHelper.Vibrate();
            FlushViewedNewItems();
            _currentTab  = newTab;
            _currentPage = 1;
            _selectedIds = new HashSet<int>();
            LoadItems();
            RefreshTabBar();
            RebuildGrid();
        }

        private void LoadItems()
        {
            // Main materials are ONE rarity BELOW the fusion target.
            // e.g. fusing → Rare:         show Common   items
            //      fusing → Super Rare:   show Rare     items
            //      fusing → Epic:         show Super Rare items
            //      fusing → Legend:       show Epic     items
            //      fusing → Super Legend: show Legend   items
            string rarityKey;
            if (_rarityIndex <= 0)
            {
                // Rare is the lowest selectable fusion target; materials are "common"
                rarityKey = "common";
            }
            else
            {
                rarityKey = FusionData.RarityList[_rarityIndex - 1].rarityKey;
            }

            // Read directly from live inventory managers so items show immediately
            // without needing FusionInventoryStore to be pre-populated.
            _currentItems = InventoryBridge.GetByRarity(_currentTab, rarityKey);
        }

        /// <summary>Returns the display name for the material rarity (one below target).</summary>
        private string GetMaterialRarityName()
        {
            if (_rarityIndex <= 0) return "Common";
            var info = FusionData.RarityList[_rarityIndex - 1];
            return info.name ?? info.rarityKey;
        }

        private void RefreshTabBar()
        {
            for (int i = 0; i < SupportedTabs.Length && i < tabIcons?.Length; i++)
            {
                if (tabIcons[i] != null)
                    tabIcons[i].color = new Color(1f, 1f, 1f,
                        SupportedTabs[i] == _currentTab ? 1f : 0.4f);
            }
            UpdateSubTabRedDots();
        }
        
        private void UpdateSubTabRedDots()
        {
            string rarityKey;
            if (_rarityIndex <= 0) rarityKey = "common";
            else rarityKey = FusionData.RarityList[_rarityIndex - 1].rarityKey;

            var fishTanks = InventoryBridge.GetByRarity(FusionItemType.FishTank, rarityKey);
            var fishes = InventoryBridge.GetByRarity(FusionItemType.Fish, rarityKey);
            var landscapes = InventoryBridge.GetByRarity(FusionItemType.Landscape, rarityKey);

            if (_fishTankTabRedDot != null)
                _fishTankTabRedDot.SetActive(_currentTab != FusionItemType.FishTank && fishTanks.Exists(ft => ft.isNew || ft.hasCooldownRedDot));

            if (_fishTabRedDot != null)
                _fishTabRedDot.SetActive(_currentTab != FusionItemType.Fish && fishes.Exists(f => f.isNew));

            if (_landscapeTabRedDot != null)
                _landscapeTabRedDot.SetActive(_currentTab != FusionItemType.Landscape && landscapes.Exists(l => l.isNew));
        }

        private void RebuildGrid()
        {
            if (itemGridContent == null) return;

            // Clear all spawned cells (iterate backwards to avoid index issues).
            // cellTemplate (if still present as an inactive child) is also removed here
            // since it is no longer needed — new cells are loaded from the FusionCell prefab.
            for (int i = itemGridContent.childCount - 1; i >= 0; i--)
            {
                var child = itemGridContent.GetChild(i);
                // Skip the legacy inactive cellTemplate if the builder still placed it here
                if (cellTemplate != null && child.gameObject == cellTemplate) continue;
                Destroy(child.gameObject);
            }

            int total      = _currentItems.Count;
            int totalPages = Mathf.Max(1, Mathf.CeilToInt(total / (float)PAGE_SIZE));
            _currentPage   = Mathf.Clamp(_currentPage, 1, totalPages);

            int startIdx = (_currentPage - 1) * PAGE_SIZE;
            int endIdx   = Mathf.Min(startIdx + PAGE_SIZE, total);

            for (int i = startIdx; i < endIdx; i++)
            {
                var item = _currentItems[i];
                SpawnCell(item);
            }
            
            bool hasNextRedDot = false;
            if (_currentPage < totalPages)
            {
                int nextStartIdx = _currentPage * PAGE_SIZE;
                for (int i = nextStartIdx; i < _currentItems.Count; i++)
                {
                    var it = _currentItems[i];
                    if (it.isNew || it.hasCooldownRedDot)
                    {
                        hasNextRedDot = true;
                        break;
                    }
                }
            }
            
            itemGridScrollRect.verticalNormalizedPosition = 1f;
            pagination.SetPage(_currentPage, totalPages);
            pagination.SetNextRedDot(hasNextRedDot);
            RefreshAllTick();
        }

        private void SpawnCell(FusionInventoryItem item)
        {
            if (itemGridContent == null) return;

            var cellGO = Instantiate(cellPrefab, itemGridContent);
            cellGO.SetActive(true);
            cellGO.name = $"Cell_{item.id}";

            // ── Rarity background colour (Background child Image) ─────────────────
            var bg = cellGO.transform.Find("Background")?.GetComponent<Image>();
            var header = cellGO.transform.Find("Header")?.GetComponent<Image>();
            var rarity = RarityHelper.Parse(item.rarity);
            if (!RarityHelper.RarityColors.TryGetValue(rarity, out var colors)) return;
            if (bg != null) bg.color = colors.bodyColor;
            if (header != null) header.color = colors.topColor;

            // ── Display name label — "Header/NameText" ────────────────────────────
            // Use IsNullOrEmpty so that an empty serialised string falls back correctly.
            var idLabelGO = cellGO.transform.Find("Header/NameText");
            if (idLabelGO != null)
            {
                var tmp = idLabelGO.GetComponent<TMP_Text>();
                if (tmp != null)
                {
                    string label = !string.IsNullOrEmpty(item.displayName) ? item.displayName
                                 : !string.IsNullOrEmpty(item.name)        ? item.name
                                 : item.id.ToString();
                    var tmpLocalized = tmp.GetComponent<LocalizedText>();
                    if (tmpLocalized != null) tmpLocalized.SetText(label);
                    else tmp.text = label;
                }
            }

            // ── Item image — "ItemImage" ──────────────────────────────────────────
            var iconGO = cellGO.transform.Find("ItemImage");
            if (iconGO != null)
            {
                var iconImg = iconGO.GetComponent<Image>();
                if (iconImg != null)
                {
                    if (_currentTab == FusionItemType.FishTank)
                    {
                        var fishTankRarity = RarityHelper.Parse(item.rarity);
                        iconImg.sprite = fishTankIconConfig.GetSprite(fishTankRarity);
                    }
                    else
                    {
                        iconImg.sprite = config.GetSprite(item.name);
                    }
                }
            }

            // ── ActiveDot — sprite depends on equipped status ─────────────────────
            // Mirrors React: icon_status_active / icon_status_inactive.
            var activeDotGO = cellGO.transform.Find("ActiveDot");
            if (activeDotGO != null)
            {
                var adi = activeDotGO.GetComponent<Image>();
                if (adi != null)
                {
                    bool isActive = _currentTab == FusionItemType.FishTank
                        ? item.active
                        : item.fishTankId > 0; // Fish/Landscape: equipped when fishTankId > 0
                    string dotPath = isActive
                        ? ResourcesPath.Icon.StatusActive
                        : ResourcesPath.Icon.StatusInactive;
                    var dotSprite = ResourcesLoader.LoadSprite(dotPath);
                    if (dotSprite != null) adi.sprite = dotSprite;
                }
            }

            // ── DecorDot — "DecorDot" (FishTank only; shown when curDecorSlot > 0) ─
            // Mirrors React: {item.curDecorSlot > 0 && (<Image source='icon_decor_fishTank'/>)}
            var decorDotGO = cellGO.transform.Find("DecorDot");
            if (decorDotGO != null)
                decorDotGO.gameObject.SetActive(
                    _currentTab == FusionItemType.FishTank && item.curDecorSlot > 0);

            // ── ProgressBar — "ProgressBar" (FishTank only) ───────────────────────
            // Mirrors React: star-core progress bar with curStarCore / starCoreCapacity.
            var progressBarGO = cellGO.transform.Find("ProgressBar");
            if (progressBarGO != null)
            {
                bool showBar = _currentTab == FusionItemType.FishTank;
                progressBarGO.gameObject.SetActive(showBar);
                if (showBar)
                {
                    // Fill image — "ProgressBar/Background/Fill" (Image.Filled, horizontal)
                    var fillT = progressBarGO.Find("Background/Fill");
                    if (fillT != null)
                    {
                        var fillImg = fillT.GetComponent<Image>();
                        if (fillImg != null)
                            fillImg.fillAmount = item.starCoreCapacity > 0
                                ? Mathf.Clamp01((float)item.curStarCore / item.starCoreCapacity)
                                : 0f;
                    }
                    // Progress text — "ProgressBar/Text"
                    var pbTxtT = progressBarGO.Find("Text");
                    if (pbTxtT != null)
                    {
                        var pbTmp = pbTxtT.GetComponent<TMP_Text>();
                        if (pbTmp != null)
                            pbTmp.text = $"{item.curStarCore}/{item.starCoreCapacity}";
                    }
                }
            }

            // ── BonusRate — "BonusRate" (Fish / Landscape only) ──────────────────
            // Mirrors React: {bonusRate in item && <View>+{item.bonusRate}%</View>}
            var bonusRateGO = cellGO.transform.Find("BonusRate");
            if (bonusRateGO != null)
            {
                bool showBonus = _currentTab == FusionItemType.Fish
                              || _currentTab == FusionItemType.Landscape;
                bonusRateGO.gameObject.SetActive(showBonus);
                if (showBonus)
                {
                    var bonusTxtT = bonusRateGO.Find("Text");
                    if (bonusTxtT != null)
                    {
                        var bonusTmp = bonusTxtT.GetComponent<TMP_Text>();
                        if (bonusTmp != null)
                            bonusTmp.text = $"+{item.bonusRate}%";
                    }
                }
            }

            // ── RedDot — "Header/RedDot" ───────────────────────────────────────────
            var redDotGO = cellGO.transform.Find("Header/RedDot") ?? cellGO.transform.Find("RedDot");
            if (redDotGO != null)
            {
                bool showRedDot = false;
                if (_currentTab == FusionItemType.FishTank)
                {
                    showRedDot = item.isNew || item.hasCooldownRedDot;
                }
                else
                {
                    showRedDot = item.isNew;
                }
                redDotGO.gameObject.SetActive(showRedDot);
                
                if (showRedDot)
                {
                    _viewedNewItems.Add(item);
                }
            }

            // ── Tick / CheckIcon — "CheckBox/CheckIcon" ───────────────────────────
            bool sel = _selectedIds.Contains(item.id);
            var tickGO = cellGO.transform.Find("CheckBox/CheckIcon");
            if (tickGO != null) tickGO.gameObject.SetActive(sel);


            // ── Button click → toggle selection ───────────────────────────────────
            var btn = cellGO.GetComponent<Button>();
            if (btn == null) btn = cellGO.AddComponent<Button>();
            int capturedId = item.id;
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(() => ToggleSelection(capturedId));
        }

        private void ToggleSelection(int id)
        {
            VibrationHelper.Vibrate();
            if (_selectedIds.Contains(id)) _selectedIds.Remove(id);
            else                           _selectedIds.Add(id);
            RefreshCellSelection(id);
            RefreshAllTick();
        }

        private void RefreshCellSelection(int id)
        {
            if (itemGridContent == null) return;
            string cellName = $"Cell_{id}";
            var cell = itemGridContent.Find(cellName);
            if (cell == null) return;
            bool sel = _selectedIds.Contains(id);
            var tickGO = cell.Find("CheckBox/CheckIcon");
            if (tickGO) tickGO.gameObject.SetActive(sel);
        }

        private void RefreshAllTick()
        {
            bool allSel = _currentItems.Count > 0 &&
                          _currentItems.TrueForAll(it => _selectedIds.Contains(it.id));
            if (allTickIcon) allTickIcon.gameObject.SetActive(allSel);
        }

        // ── Button handlers ───────────────────────────────────────────────────────
        
        private void FlushViewedNewItems()
        {
            if (_viewedNewItems.Count == 0) return;
            bool fishTankChanged = false;
            bool fishChanged = false;
            bool landscapeChanged = false;
            
            foreach (var item in _viewedNewItems)
            {
                if (item.itemType == FusionItemType.FishTank)
                {
                    var ft = FishTankManager.Instance?.GetFishTanks().Find(x => x.id == item.id);
                    if (ft != null && (ft.isNew || ft.hasCooldownRedDot))
                    {
                        ft.isNew = false;
                        ft.hasCooldownRedDot = false;
                        fishTankChanged = true;
                    }
                }
                else if (item.itemType == FusionItemType.Fish)
                {
                    var f = FishManager.Instance?.GetFishes().Find(x => x.id == item.id);
                    if (f != null && f.isNew)
                    {
                        f.isNew = false;
                        fishChanged = true;
                    }
                }
                else if (item.itemType == FusionItemType.Landscape)
                {
                    var l = LandscapeManager.Instance?.GetLandscapes().Find(x => x.id == item.id);
                    if (l != null && l.isNew)
                    {
                        l.isNew = false;
                        landscapeChanged = true;
                    }
                }
            }
            _viewedNewItems.Clear();
            if (fishTankChanged) FishTankManager.Instance?.Save(false);
            if (fishChanged) FishManager.Instance?.Save();
            if (landscapeChanged) LandscapeManager.Instance?.Save();
            if (fishTankChanged || fishChanged || landscapeChanged)
            {
                EventManager.Instance.Emit(EventKey.RefreshInventoryRedDot);
            }
        }

        private void HandleClose()
        {
            // On close: commit current selection (same as React handleClose)
            VibrationHelper.Vibrate();
            FlushViewedNewItems();
            CommitSelection();
            PopupManager.Instance?.Hide(PopupManager.FusionInventoryMain);
        }

        private void HandleSelect()
        {
            VibrationHelper.Vibrate();
            FlushViewedNewItems();
            CommitSelection();
            PopupManager.Instance?.Hide(PopupManager.FusionInventoryMain);
        }

        private void CommitSelection()
        {
            var ids = new List<int>(_selectedIds);

            // Persist to SaveManager for later sessions
            var fusionData = SaveManager.Get<FusionSaveData>();
            fusionData.mainSelectedIds = ids;
            SaveManager.Save(fusionData);
            SaveManager.Flush();

            // Notify FusionSceneManager
            FusionSceneManager.Instance?.OnMainInventorySelected(ids, _currentTab);

            // Also invoke any direct callback
            _onSelect?.Invoke(ids, _currentTab);
        }

        private void HandleToggleAll()
        {
            VibrationHelper.Vibrate();
            bool allSel = _currentItems.Count > 0 &&
                          _currentItems.TrueForAll(it => _selectedIds.Contains(it.id));
            if (allSel)
            {
                _selectedIds.Clear();
            }
            else
            {
                foreach (var it in _currentItems) _selectedIds.Add(it.id);
            }
            RebuildGrid();
        }

        private void HandlePrev()
        {
            if (_currentPage > 1)
            {
                VibrationHelper.Vibrate();
                _currentPage--; RebuildGrid(); 
            }
        }

        private void HandleNext()
        {
            int total = Mathf.Max(1, Mathf.CeilToInt(_currentItems.Count / (float)PAGE_SIZE));
            if (_currentPage < total)
            {
                VibrationHelper.Vibrate();
                _currentPage++; RebuildGrid(); 
            }
        }

        // ── IPageNavigable ────────────────────────────────────────────────────
        // Allows SwipePageDetector to drive pagination on this popup.
        public void NextPage()     => HandleNext();
        public void PreviousPage() => HandlePrev();
    }
}

