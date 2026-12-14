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
    /// <summary>
    /// Sub fusion material inventory picker popup.
    ///
    /// Mirrors: PopupFusionInventorySub in app/Popups/PopupFusionInventory.tsx
    ///
    /// Prefab path: Resources/Prefabs/Popups/FusionInventorySubPopup
    ///
    /// ── Behaviour ──
    /// • Shows items of the current itemType whose rarity is BELOW the MATERIAL rarity
    ///   (material = one step below the fusion target).
    ///   Mirrors: rarity={rarityFromNumber[selectedRarityIndex + 1]} passed to PopupFusionInventorySub
    ///   in Fusion.tsx, then currentList = getItemsByUnderRarity(itemType, rarity).
    ///   e.g.  fusing → Super Rare: shows Common items only
    ///         fusing → Epic:       shows Common + Rare items
    ///         fusing → Legend:     shows Common + Rare + Super Rare items
    /// • No tab switching — single tab icon shown, matching the current selectedTab.
    /// • Selection is capped: totalRate + buffRate(item) ≤ 100.
    /// • Buff rate formula (reference = material rarity, one below fusion target):
    ///     diff = materialRarityIndex - itemRarityIndex + 1
    ///     buffRate = (diff &gt; 0) ? 25 / 4^(diff-1) : 0
    ///   (same rarity as material = 25%, one below = 6.25%, etc.)
    /// • SELECT button → FusionSceneManager.OnSubInventorySelected(ids, rateFromItems).
    /// • Paginated: 16 items per page, 4-column grid.
    ///
    /// ── Wire-up ──
    /// All button listeners are wired from Awake(). The builder only attaches
    /// this component and sets the serialized refs — it never touches onClick.
    /// </summary>
    public class PopupFusionInventorySub : MonoBehaviour, IPageNavigable
    {
        // ── Inspector / builder-set refs ──────────────────────────────────────────
        [Header("Card Content")]
        [SerializeField] public Button   closeButton;

        [Header("Tab Bar (single icon, no switching)")]
        [SerializeField] public Image    tabIcon;       // shows icon for current item type

        [Header("Item Grid")]
        [SerializeField] public Transform itemGridContent;
        [SerializeField] private ScrollRect itemGridScrollRect;
        /// <summary>
        /// Legacy field kept for builder-script compatibility (PopupFusionBuilder still assigns this).
        /// The popup no longer clones this template at runtime — it loads FusionCell from Resources instead.
        /// </summary>
        [HideInInspector] [SerializeField] public GameObject cellTemplate;

        [Header("Bottom Buttons")]
        [SerializeField] public Button   selectButton;
        [SerializeField] public Button   allButton;
        [SerializeField] public Image    allTickIcon;

        [Header("Refactor")]
        [SerializeField] private Pagination pagination;
        [SerializeField] private GameObject cellPrefab;
        [SerializeField] private SpineConfig config;
        [SerializeField] private FishTankIconConfig fishTankIconConfig;

        // ── Runtime state ─────────────────────────────────────────────────────────
        private FusionItemType          _itemType;
        private int                     _targetRarityIndex;
        private float                   _totalRate;     // mirrors totalRate state (starts at base 75 from React)
        private HashSet<int>            _selectedIds = new HashSet<int>();
        private List<FusionInventoryItem> _currentItems = new List<FusionInventoryItem>();
        private int                     _currentPage  = 1;
        private const int               PAGE_SIZE     = 16;
        
        private HashSet<FusionInventoryItem> _viewedNewItems = new HashSet<FusionInventoryItem>();

        // Per-item buff rates cached during LoadItems()
        private Dictionary<int, float>  _itemBuffRates = new Dictionary<int, float>();

        // Callback
        private Action<List<int>, float> _onSelect;

        // ── Unity lifecycle ───────────────────────────────────────────────────────

        private void Awake()
        {
            closeButton.onClick.AddListener(HandleClose);
            selectButton.onClick.AddListener(HandleSelect);
            allButton.onClick.AddListener(HandleToggleAll);
            pagination.Init(HandlePrev, HandleNext);
        }

        // ── Public API ────────────────────────────────────────────────────────────

        /// <summary>
        /// Open the sub inventory picker popup.
        /// Mirrors: setInventorySub(true) in Fusion.tsx
        ///
        /// <para><paramref name="baseRate"/> is the starting rate before sub-items
        /// (75 in React when material == 3; from FusionSceneManager.FusionInfoList[0].fusionRate).</para>
        /// </summary>
        public void Open(FusionItemType itemType, int targetRarityIndex,
                         List<int> currentSubIds, float baseRate,
                         Action<List<int>, float> onSelect = null)
        {
            _itemType          = itemType;
            _targetRarityIndex = targetRarityIndex;
            _selectedIds       = new HashSet<int>(currentSubIds ?? new List<int>());
            _onSelect          = onSelect;
            _currentPage       = 1;

            LoadItems();

            // Re-compute totalRate from persisted selection
            _totalRate = baseRate;
            foreach (var id in _selectedIds)
                if (_itemBuffRates.TryGetValue(id, out float br)) _totalRate += br;

            // Update tab icon
            if (_itemType == FusionItemType.FishTank)
            {
                tabIcon.sprite = fishTankIconConfig.GetSprite(Rarity.Common);
            }
            else
            {
                
                tabIcon.sprite = ResourcesLoader.LoadSprite(FusionData.GetItemIconPath(_itemType));
            }

            RebuildGrid();
            gameObject.SetActive(true);
        }

        // ── Private helpers ───────────────────────────────────────────────────────

        private void LoadItems()
        {
            // Mirrors: rarity={rarityFromNumber[selectedRarityIndex + 1]} in Fusion.tsx
            // The sub popup reference rarity is the MATERIAL rarity (one step below the fusion
            // target), not the target itself.  Items shown are those strictly UNDER that material
            // rarity (i.e. 2+ levels below the fusion target), matching React behaviour.
            //
            // React rarityOrder: common=0, rare=1, super_rare=2, epic=3, legend=4, super_legend=5
            //
            //  Target      → materialIdx → referenceKey  → items shown
            //  rare(0)     → none        → "common"      → nothing (sub frame hidden for rare anyway)
            //  s.rare(1)   → 0          → "rare"         → common
            //  epic(2)     → 1          → "super_rare"   → common, rare
            //  legend(3)   → 2          → "epic"         → common, rare, super_rare
            //  s.legend(4) → 3          → "legend"       → common, rare, super_rare, epic

            int materialRarityIndex = _targetRarityIndex - 1;
            string referenceRarityKey = materialRarityIndex >= 0
                ? FusionData.RarityList[materialRarityIndex].rarityKey
                : "common"; // below the lowest fusion tier — bridge returns empty list

            // Read directly from live inventory managers (same bridge used by main popup).
            _currentItems = InventoryBridge.GetUnderRarity(_itemType, referenceRarityKey);

            // Cache buff rate per item using the reference (material) rarity as the target
            // so the formula mirrors React: diff = targetIdx - itemIdx + 1.
            _itemBuffRates.Clear();
            foreach (var item in _currentItems)
            {
                float br = CalcBuffRate(item.rarity, referenceRarityKey);
                _itemBuffRates[item.id] = br;
            }
        }

        private float CalcBuffRate(string itemRarityKey, string targetRarityKey)
        {
            int itemIdx   = InventoryBridge.GetRarityIndex(itemRarityKey);
            int targetIdx = InventoryBridge.GetRarityIndex(targetRarityKey);
            if (itemIdx < 0 || targetIdx < 0) return 0f;
            int diff = targetIdx - itemIdx + 1;
            if (diff <= 0) return 0f;
            return 25f / Mathf.Pow(4f, diff - 1f);
        }

        private void RebuildGrid()
        {
            if (itemGridContent == null) return;

            // Clear all spawned cells (iterate backwards to avoid index issues).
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
                SpawnCell(_currentItems[i]);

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
                    if (_itemType == FusionItemType.FishTank)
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
                    bool isActive = _itemType == FusionItemType.FishTank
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
                    _itemType == FusionItemType.FishTank && item.curDecorSlot > 0);

            // ── ProgressBar — "ProgressBar" (FishTank only) ───────────────────────
            // Mirrors React: star-core progress bar with curStarCore / starCoreCapacity.
            var progressBarGO = cellGO.transform.Find("ProgressBar");
            if (progressBarGO != null)
            {
                bool showBar = _itemType == FusionItemType.FishTank;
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
                bool showBonus = _itemType == FusionItemType.Fish
                              || _itemType == FusionItemType.Landscape;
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
                if (_itemType == FusionItemType.FishTank)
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
            _itemBuffRates.TryGetValue(id, out float br);
            if (br <= 0f) return; // item has no buff value; skip

            if (_selectedIds.Contains(id))
            {
                _selectedIds.Remove(id);
                _totalRate -= br;
            }
            else
            {
                if (_totalRate + br > 100f) return; // rate budget exceeded
                _selectedIds.Add(id);
                _totalRate += br;
            }

            // Clamp
            _totalRate = Mathf.Clamp(_totalRate, 0f, 100f);
            RebuildGrid();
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
            VibrationHelper.Vibrate();
            FlushViewedNewItems();
            CommitSelection();
            PopupManager.Instance?.Hide(PopupManager.FusionInventorySub);
        }

        private void HandleSelect()
        {
            VibrationHelper.Vibrate();
            FlushViewedNewItems();
            CommitSelection();
            PopupManager.Instance?.Hide(PopupManager.FusionInventorySub);
        }

        private void CommitSelection()
        {
            var ids = new List<int>(_selectedIds);

            // Persist selection to SaveManager
            var fusionData = SaveManager.Get<FusionSaveData>();
            fusionData.subSelectedIds = ids;
            fusionData.subRate = _totalRate;
            SaveManager.Save(fusionData);
            SaveManager.Flush();

            // Notify FusionSceneManager with sub-items and the DELTA rate
            // React: onPress(ids, itemType, totalRate) where totalRate is the accumulated rate
            // FusionSceneManager.OnSubInventorySelected receives (ids, rateDelta)
            FusionSceneManager.Instance?.OnSubInventorySelected(ids, (int)_totalRate);

            _onSelect?.Invoke(ids, _totalRate);
        }

        private void HandleToggleAll()
        {
            VibrationHelper.Vibrate();
            bool allSel = _currentItems.Count > 0 &&
                          _currentItems.TrueForAll(it => _selectedIds.Contains(it.id));

            if (allSel)
            {
                // Deselect all
                _selectedIds.Clear();
                _totalRate = FusionSceneManager.Instance?.FusionInfoList?.Count > 0
                    ? FusionSceneManager.Instance.FusionInfoList[0].fusionRate
                    : 75f;
            }
            else
            {
                // Select all that fit within 100% rate budget (mirrors React's handleToggleAll)
                _selectedIds.Clear();
                float rate = FusionSceneManager.Instance?.FusionInfoList?.Count > 0
                    ? FusionSceneManager.Instance.FusionInfoList[0].fusionRate
                    : 75f;

                foreach (var item in _currentItems)
                {
                    _itemBuffRates.TryGetValue(item.id, out float br);
                    if (br <= 0f) continue;
                    if (rate + br <= 100f)
                    {
                        _selectedIds.Add(item.id);
                        rate += br;
                    }
                }
                _totalRate = rate;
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

