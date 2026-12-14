using System;
using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Shared;
using Spiro.Localization;
using Utilities;

namespace Spiro.Inventory
{
    // ── Data models (mirrors the data shapes from fishTankManager / fishManager / landscapeManager) ──

    [Serializable]
    public class FishTankData
    {
        public int    id;
        public string name;
        public string displayName;
        public string rarity;
        public bool   active;
        public bool   isBackground;
        public int    decorSlot;      // max weight capacity
        public int    curDecorSlot;   // current used weight
        public long   cooldownEnd;    // unix ms timestamp
        public int    fishTankId;     // self-reference convenience
        public int    curStarCore;    // current star-core count
        public int    starCoreCapacity; // max star-core capacity
        public List<int> listFish;      // ids of fish currently in this tank
        public List<int> listLandscape; // ids of landscapes currently in this tank (size = pedestalCount for this rarity)
        public int       pedestalId;    // which pedestal variant to use (mirrors pedestalId in FishTank.ts)
        public string    backgroundPath; // randomly assigned at creation, persists forever
        public bool      hasCooldownRedDot; // true if cooldown just finished and user hasn't seen it
        public bool      isNew;             // true if newly acquired and unseen

        // cooldownEnd == 0 means no cooldown; otherwise check if cooldown has expired
        public bool canActive =>
            cooldownEnd == 0 ||
            cooldownEnd <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        /// <summary>
        /// Whether this tank is the "main background" shown behind meditation, and the state the
        /// mainBg toggle/switch in <see cref="Spiro.Inventory.PopupInventory"/> reflects.
        /// Free users can only have one active tank, so it simply follows <see cref="active"/>.
        /// Subscribers can have several active tanks and pick one as the background, so it follows
        /// <see cref="isBackground"/>. Computed (not serialized), so it always tracks the live state.
        /// </summary>
        public bool mainBackground =>
            Spiro.Shop.SubscriptionService.HasBenefit() ? isBackground : active;
    }

    [Serializable]
    public class CreatureData
    {
        public string name;
    }

    [Serializable]
    public class FishData
    {
        public int    id;
        /// <summary>Snake_case asset key used for sprite loading (e.g. "golden_arowana").</summary>
        public string name;
        /// <summary>Human-readable label shown in the UI (e.g. "Golden Arowana").
        /// If empty, InventoryItemCell auto-formats <see cref="name"/> to Title Case.</summary>
        public string displayName;
        public string rarity;
        public int    weight;
        public float  bonusRate;     // bonus multiplier (%)
        public int    fishTankId;    // -1 if not equipped
        public float  fishSize = 1.0f;
        public bool   isNew;         // true if newly acquired and unseen
    }

    [Serializable]
    public class LandscapeData
    {
        public int    id;
        /// <summary>Snake_case asset key used for sprite loading (e.g. "boulder_coral").</summary>
        public string name;
        /// <summary>Human-readable label shown in the UI (e.g. "Boulder Coral").
        /// If empty, InventoryItemCell auto-formats <see cref="name"/> to Title Case.</summary>
        public string displayName;
        public string rarity;
        public int    weight;
        public float  bonusRate;     // bonus multiplier (%)
        public int    fishTankId;    // -1 if not equipped
        /// <summary>Pedestal slot index inside the fish tank. -1 = unassigned.
        /// Mirrors pedestalPos in LandscapeManager.ts.</summary>
        public int    pedestalPos;
        public CreatureData creature; // optional creature overlay; null if none
        public bool   isNew;         // true if newly acquired and unseen
    }

    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Logic controller for the Aquarium inventory panel.
    /// Mirrors all business logic in InventoryAquarium.tsx.
    ///
    /// Attach to: InventoryScene/TabContent/AquariumPanel
    ///
    /// This class fires events that the UI layer (AquariumInventoryPanelUI)
    /// listens to for rendering updates.
    /// </summary>
    public class AquariumInventoryPanel : MonoBehaviour, IPageNavigable
    {
        // ── UI Refs (wired by InventorySceneBuilder) ──────────────────────────
        [Header("Item Prefab")]
        public GameObject inventoryItemPrefab;   // Resources/Prefabs/Inventory/InventoryItemCell

        [Header("Grid")]
        public Transform  itemGridContent;        // ItemScrollView/Viewport/ItemGrid

        [Header("Sub-Tabs")]
        public Button fishTankTabBtn;
        public Button fishTabBtn;
        public Button landscapeTabBtn;
        [SerializeField] private Sprite tabBtnOn;
        [SerializeField] private Sprite tabBtnOff;
        [SerializeField] private GameObject _fishTankTabRedDot;
        [SerializeField] private GameObject _fishTabRedDot;
        [SerializeField] private GameObject _landscapeTabRedDot;
        
        [Header("Controls")]
        public TMP_Text   capacityLabel;          // "count/MAX_SLOT"
        [SerializeField] private Pagination pagination;

        [Header("Fusion Tutorial Panel")]
        [SerializeField] private GameObject fusionButton;

        [Header("Action Buttons (serialized so prefab re-wires on Start)")]
        public Button   informationButton;      // InformationButton → HandleShowInformation
        public Button   sortingButton;          // SortingBar/SortingButton → CycleSortOrder (main filter)
        public TMP_Text sortingButtonLabel;     // label for main sort button (wired separately from Controls)
        public Button   subSortingButton;       // SortingBar/SubSortingButton → CycleSubSortOrder
        public TMP_Text subSortingButtonLabel;  // label for sub sort button

        // ── Events for the UI to subscribe ────────────────────────────────────
        public event Action<AquariumTab>          OnSubTabChanged;
        public event Action<MainSortingType>      OnMainSortingChanged;   // main filter button
        public event Action<SubSortingType>       OnSubSortingChanged;    // sub-sort button
        public event Action<int, int>             OnPageChanged;          // current, total
        public event Action<int>                  OnCooldownTick;         // remaining seconds
        public event Action<string>               OnToastMessage;         // quick popup message

        // ── Popup open/close events ───────────────────────────────────────────
        public event Action<FishTankData>         OnOpenFishTankPopup;
        public event Action<FishData>             OnOpenFishPopup;
        public event Action<LandscapeData>        OnOpenLandscapePopup;
        public event Action                       OnOpenDropInPopup;
        public event Action<AquariumTab>          OnOpenInformationPopup;
        public event Action<string, string>       OnOpenNotificationPopup; // title, message

        // ── Constants (mirrors PAGE_ITEMS_COUNT / PAGE_COLUMN in React) ───────
        private const int   PAGE_ITEM_COUNT  = 16;
        private const float BASE_CELL_SIZE   = 230f;
        private const float BASE_SPACING     = 14f;
        private const int   GRID_COLUMNS     = 4;

        // ── State ─────────────────────────────────────────────────────────────
        private AquariumTab     _selectedSubTab   = AquariumTab.FishTank;
        private AquariumTab     _selectedDecorTab = AquariumTab.FishTank;
        // Main/sub sort are no longer stored on the panel — each sub-tab keeps its own selection on
        // its manager (FishTankManager / FishManager / LandscapeManager), read/written per tab via
        // GetTabMainSort / SetTabMainSort etc. below.
        private int             _currentPage      = 1;
        private bool            _backButton;

        private int          _selectedFishTankId  = -1;
        private int          _selectedFishId      = -1;
        private int          _selectedLandscapeId = -1;

        private List<FishTankData>  _fishTanks  = new();
        private List<FishData>      _fishes     = new();
        private List<LandscapeData> _landscapes = new();

        private Coroutine _cooldownCoroutine;
        private int       _cooldownSeconds;

        // Previous modal state for notification stacking
        // (mirrors previousModalState in React)
        private bool _wasFishTankOpen;
        private bool _wasFishOpen;
        private bool _wasLandscapeOpen;
        private bool _wasDropInOpen;
        private bool _wasInfoOpen;
        private bool _hadPreviousModal;

        // ── Lifecycle ─────────────────────────────────────────────────────────

        private bool _isActiveScene = false;
        private bool _isInitializing = false;
        private Coroutine _setDefaultTabCoroutine;

        private void ClearGrid()
        {
            if (itemGridContent == null) return;
            for (int i = itemGridContent.childCount - 1; i >= 0; i--)
            {
                var child = itemGridContent.GetChild(i);
                if (child != null)
                {
                    DestroyImmediate(child.gameObject);
                }
            }
        }

        private void OnEnable()
        {
            if (ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene != "InventoryScene")
                return;

            _isActiveScene = true;
            _isInitializing = true;
            ClearGrid();
            // Events
            FishTankEventBus.OnFishTankChanged += HandleFishTankChanged;
            
            LoadData();
            ShowTutorialPanel();

            if (_setDefaultTabCoroutine != null) StopCoroutine(_setDefaultTabCoroutine);
            _setDefaultTabCoroutine = StartCoroutine(SetDefaultTab());
        }
        
        private IEnumerator SetDefaultTab()
        {
            yield return null; // wait a frame for layout to be calculated
            RecalculateGridLayout();
            _isInitializing = false;
            SetSubTab(AquariumTab.FishTank, false);
            _setDefaultTabCoroutine = null;
        }

        // Adjusts cell height and y-spacing so the grid fills the viewport vertically.
        // Only scales up — never shrinks below the base values.
        // X dimensions are left unchanged since horizontal space is fixed.
        private void RecalculateGridLayout()
        {
            if (itemGridContent == null) return;
            var grid = itemGridContent.GetComponent<GridLayoutGroup>();
            if (grid == null) return;

            var viewport = itemGridContent.parent?.GetComponent<RectTransform>();
            if (viewport == null) return;

            Canvas.ForceUpdateCanvases();
            float availableHeight = viewport.rect.height;
            if (availableHeight <= 0) return;

            int columns = grid.constraint == GridLayoutGroup.Constraint.FixedColumnCount && grid.constraintCount > 0
                ? grid.constraintCount
                : GRID_COLUMNS;
            int rows = Mathf.CeilToInt(PAGE_ITEM_COUNT / (float)columns);

            // Solve: availableHeight = rows * cellH + (rows - 1) * spacingY
            // while keeping spacingY / cellH == BASE_SPACING / BASE_CELL_SIZE
            float ratio   = BASE_SPACING / BASE_CELL_SIZE;
            float newCellH = availableHeight / (rows + (rows - 1) * ratio);

            if (newCellH <= BASE_CELL_SIZE) return; // screen is not large; keep defaults

            float newSpacingY = newCellH * ratio;
            grid.cellSize = new Vector2(grid.cellSize.x, Mathf.Floor(newCellH));
            grid.spacing  = new Vector2(grid.spacing.x,  Mathf.Floor(newSpacingY));
        }

        private HashSet<FishTankData> _viewedNewFishTanks = new();
        private HashSet<FishData> _viewedNewFishes = new();
        private HashSet<LandscapeData> _viewedNewLandscapes = new();

        private void FlushViewedNewItems()
        {
            bool changed = false;
            if (_viewedNewFishTanks.Count > 0)
            {
                foreach (var ft in _viewedNewFishTanks) 
                {
                    ft.isNew = false;
                    ft.hasCooldownRedDot = false;
                }
                _viewedNewFishTanks.Clear();
                FishTankManager.Instance?.Save(false);
                changed = true;
            }
            if (_viewedNewFishes.Count > 0)
            {
                foreach (var f in _viewedNewFishes) f.isNew = false;
                _viewedNewFishes.Clear();
                FishManager.Instance?.Save();
                changed = true;
            }
            if (_viewedNewLandscapes.Count > 0)
            {
                foreach (var l in _viewedNewLandscapes) l.isNew = false;
                _viewedNewLandscapes.Clear();
                LandscapeManager.Instance?.Save();
                changed = true;
            }
            if (changed)
            {
                EventManager.Instance.Emit(EventKey.RefreshInventoryRedDot);
            }
        }

        private void OnDisable()
        {
            if (!_isActiveScene) return;
            _isActiveScene = false;

            if (_setDefaultTabCoroutine != null)
            {
                StopCoroutine(_setDefaultTabCoroutine);
                _setDefaultTabCoroutine = null;
            }

            ClearGrid();

            FlushViewedNewItems();

            // Events
            FishTankEventBus.OnFishTankChanged -= HandleFishTankChanged;
            
            StopCooldown();
        }

        private LocalizedText _sortingButtonLabelLocalized;
        private LocalizedText _subSortingButtonLabelLocalized;

        private void Start()
        {
            _sortingButtonLabelLocalized = sortingButtonLabel != null ? sortingButtonLabel.GetComponent<LocalizedText>() : null;
            _subSortingButtonLabelLocalized = subSortingButtonLabel != null ? subSortingButtonLabel.GetComponent<LocalizedText>() : null;

            // ── Pagination buttons ─────────────────────────────────────────────
            pagination.Init(PreviousPage, NextPage);

            // ── Action buttons (serialized refs → wired here so prefab works standalone) ──
            informationButton?.onClick.AddListener(HandleShowInformation);
            sortingButton?.onClick.AddListener(CycleSortOrder);          // main filter
            subSortingButton?.onClick.AddListener(CycleSubSortOrder);    // sub order

            // ── Sub-tab buttons (SelectedTabButton refs are serialized) ─────────
            fishTankTabBtn.onClick.AddListener(() =>
            {
                FunnelTrackingService.Instance.SetFeatureName("fish_tank");
                SetSubTab(AquariumTab.FishTank);
            });
            fishTabBtn.onClick.AddListener(() =>
            {
                FunnelTrackingService.Instance.SetFeatureName("fish");
                SetSubTab(AquariumTab.Fish);
            });
            landscapeTabBtn.onClick.AddListener(() =>
            {
                FunnelTrackingService.Instance.SetFeatureName("decor");
                SetSubTab(AquariumTab.Landscape);
            });

            // ── Subscribe to own events to update UI refs directly ──────────────
            OnPageChanged        += HandlePageChangedUI;
            OnSubTabChanged      += HandleSubTabChangedUI;
            OnMainSortingChanged += HandleMainSortChangedUI;
            OnSubSortingChanged  += HandleSubSortChangedUI;
            OnToastMessage       += HandleToastMessageUI;

            // Route popup open events through PopupManager
            WirePopupEvents();
            
            // Init default tab
            // SetSubTab(AquariumTab.FishTank);
        }

        // ── Popup event wiring ────────────────────────────────────────────────

        /// <summary>
        /// Subscribe all OnOpen* events to PopupManager.
        /// Called once from Start() — subscriptions persist for the lifetime of this component.
        /// </summary>
        private void WirePopupEvents()
        {
            OnOpenFishTankPopup    += ShowFishTankPopup;
            OnOpenFishPopup        += ShowFishPopup;
            OnOpenLandscapePopup   += ShowLandscapePopup;
            OnOpenDropInPopup      += ShowDropInPopup;
            OnOpenInformationPopup += ShowInformationPopup;
            OnOpenNotificationPopup += (title, msg) =>
                PopupManager.Instance?.ShowNotification(title, msg, "inventory_notification");
        }

        /// <summary>
        /// Helper: get or warn for the unified InventoryPopup.
        /// Returns null if the prefab has not been built yet.
        /// </summary>
        private PopupInventory GetInventoryPopup()
        {
            if (PopupManager.Instance == null) return null;
            var go = PopupManager.Instance.GetOrLoad(PopupManager.InventoryPopup);
            if (go == null)
            {
                LogManager.LogWarning("[AquariumInventoryPanel] InventoryPopup prefab not found – " +
                                 "run PopupInventoryBuilder.");
                return null;
            }
            return go.GetComponent<PopupInventory>();
        }

        private void ShowFishTankPopup(FishTankData data)
        {
            var popup = GetInventoryPopup();
            if (popup == null) return;
            PopupManager.Instance?.LogPopupOpen(PopupManager.InventoryPopup, "inventory_fishtank_tap");

            if (data.hasCooldownRedDot || data.isNew)
            {
                data.hasCooldownRedDot = false;
                data.isNew = false;
                FishTankManager.Instance?.Save(false);
                RefreshFishTanks(); // Refresh the grid to remove the red dot
            }

            // Re-wire cooldown tick (guard against duplicate subscriptions)
            OnCooldownTick -= popup.UpdateCooldown;
            OnCooldownTick += popup.UpdateCooldown;

            // Push the current remaining time immediately so the popup shows
            // the countdown on open instead of waiting for the next 1-second tick.
            popup.UpdateCooldown(_cooldownSeconds);

#if UNITY_EDITOR
            popup.SetDebugShortenCallback(DebugShortenCooldown);
#endif

            popup.ShowFishTank(data,
                onClose:         () =>
                {
                    OnCooldownTick -= popup.UpdateCooldown;
                    PopupManager.Instance?.Hide(PopupManager.InventoryPopup);
                },
                onActivate:      HandleActivate,
                onDeactivate:    HandleDeactivate,
                onSetBackground: HandleSetBackground,
                onSkipAds:       HandleSkipAds,
                onPassCooldown:  HandlePassCooldown,
                onDecorate:      () =>
                {
                    VibrationHelper.Vibrate();
                    OnCooldownTick -= popup.UpdateCooldown;
                    PopupManager.Instance?.Hide(PopupManager.InventoryPopup);

                    var tankData = FishTankManager.Instance?.GetById(_selectedFishTankId);
                    if (tankData != null)
                    {
                        MeditationManager.Instance.isDecor = true;
                        MeditationManager.Instance.decorFishTank = MiddleBridge.ToFishTank(tankData);
                    }

                    GameNavigationService.Instance?.ShowMeditationScreenWithDecor(true, -1, _selectedFishTankId);
                    BackgroundAnimation.Instance?.PlayBackground();
                },
                onNext:          GetCurrentList().Count > 1 ? NavigateNextItem : null,
                onPrevious:      GetCurrentList().Count > 1 ? NavigatePreviousItem : null
            );
        }

        private void ShowFishPopup(FishData data)
        {
            var popup = GetInventoryPopup();
            if (popup == null) return;
            PopupManager.Instance?.LogPopupOpen(PopupManager.InventoryPopup, "inventory_fish_tap");

            if (data.isNew)
            {
                data.isNew = false;
                FishManager.Instance?.Save();
                RefreshFishes();
            }

            popup.ShowFish(data,
                onClose:   () => PopupManager.Instance?.Hide(PopupManager.InventoryPopup),
                onDropIn:  HandleDropIn,
                onUnequip: HandleUnequip,
                onNext:    GetCurrentList().Count > 1 ? NavigateNextItem : null,
                onPrevious:GetCurrentList().Count > 1 ? NavigatePreviousItem : null
            );
        }

        private void ShowLandscapePopup(LandscapeData data)
        {
            var popup = GetInventoryPopup();
            if (popup == null) return;
            PopupManager.Instance?.LogPopupOpen(PopupManager.InventoryPopup, "inventory_landscape_tap");

            if (data.isNew)
            {
                data.isNew = false;
                LandscapeManager.Instance?.Save();
                RefreshLandscapes();
            }

            popup.ShowLandscape(data,
                onClose:   () => PopupManager.Instance?.Hide(PopupManager.InventoryPopup),
                onDropIn:  HandleDropIn,
                onUnequip: HandleUnequip,
                onNext:    GetCurrentList().Count > 1 ? NavigateNextItem : null,
                onPrevious:GetCurrentList().Count > 1 ? NavigatePreviousItem : null
            );
        }

        private void NavigateNextItem()
        {
            var list = GetCurrentList();
            if (list.Count <= 1) return;
            
            int currentIndex = -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (_selectedSubTab == AquariumTab.FishTank && list[i] is FishTankData ft && ft.id == _selectedFishTankId) { currentIndex = i; break; }
                if (_selectedSubTab == AquariumTab.Fish && list[i] is FishData f && f.id == _selectedFishId) { currentIndex = i; break; }
                if (_selectedSubTab == AquariumTab.Landscape && list[i] is LandscapeData l && l.id == _selectedLandscapeId) { currentIndex = i; break; }
            }
            if (currentIndex == -1) return;
            
            int newIndex = (currentIndex + 1) % list.Count;
            NavigateToItemAtIndex(list, newIndex);
        }

        private void NavigatePreviousItem()
        {
            var list = GetCurrentList();
            if (list.Count <= 1) return;

            int currentIndex = -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (_selectedSubTab == AquariumTab.FishTank && list[i] is FishTankData ft && ft.id == _selectedFishTankId) { currentIndex = i; break; }
                if (_selectedSubTab == AquariumTab.Fish && list[i] is FishData f && f.id == _selectedFishId) { currentIndex = i; break; }
                if (_selectedSubTab == AquariumTab.Landscape && list[i] is LandscapeData l && l.id == _selectedLandscapeId) { currentIndex = i; break; }
            }
            if (currentIndex == -1) return;

            int newIndex = (currentIndex - 1 + list.Count) % list.Count;
            NavigateToItemAtIndex(list, newIndex);
        }

        private void NavigateToItemAtIndex(List<object> list, int newIndex)
        {
            int newId = -1;
            if (list[newIndex] is FishTankData ft) newId = ft.id;
            else if (list[newIndex] is FishData f) newId = f.id;
            else if (list[newIndex] is LandscapeData l) newId = l.id;

            if (newId != -1)
            {
                int targetPage = (newIndex / PAGE_ITEM_COUNT) + 1;
                if (targetPage != _currentPage)
                {
                    _currentPage = targetPage;
                    BroadcastPageChange();
                }
                
                OnCardPressed(newId);
            }
        }

        private void ShowDropInPopup()
        {
            if (PopupManager.Instance == null) return;
            var go = PopupManager.Instance.GetOrLoad(PopupManager.InventoryDropIn);
            if (go == null)
            {
                LogManager.LogWarning("[AquariumInventoryPanel] InventoryDropInPopup prefab not found – " +
                                 "run PopupPrefabsBuilder.");
                return;
            }
            var popup = go.GetComponent<PopupDropIn>();
            if (popup == null) { go.SetActive(true); return; }
            PopupManager.Instance.LogPopupOpen(PopupManager.InventoryDropIn, "inventory_drop_in_button");

            popup.Show(_fishTanks,
                onDrop: id =>
                {
                    PopupManager.Instance?.Hide(PopupManager.InventoryDropIn);
                    HandleDropInFishTank(id);
                },
                onClose: () => PopupManager.Instance?.Hide(PopupManager.InventoryDropIn)
            );
        }

        private void ShowInformationPopup(AquariumTab tab)
        {
            if (PopupManager.Instance == null) return;
            var go = PopupManager.Instance.GetOrLoad(PopupManager.InventoryInformation);
            if (go == null)
            {
                LogManager.LogWarning("[AquariumInventoryPanel] InventoryInformationPopup prefab not found – " +
                                 "run PopupPrefabsBuilder.");
                return;
            }
            var popup = go.GetComponent<PopupInventoryInformation>();
            if (popup == null) { go.SetActive(true); return; }
            PopupManager.Instance.LogPopupOpen(PopupManager.InventoryInformation, "inventory_info_button");

            popup.Show(tab,
                onClose: () => PopupManager.Instance?.Hide(PopupManager.InventoryInformation)
            );
        }

        // ── Internal UI updaters (applied to wired refs) ──────────────────────

        private void HandlePageChangedUI(int current, int total)
        {
            pagination.SetPage(current, total);

            bool hasNextRedDot = false;
            if (current < total)
            {
                var list = GetCurrentList();
                int start = current * PAGE_ITEM_COUNT;
                for (int i = start; i < list.Count; i++)
                {
                    var item = list[i];
                    if (item is FishTankData ft && (ft.isNew || ft.hasCooldownRedDot)) { hasNextRedDot = true; break; }
                    if (item is FishData f && f.isNew) { hasNextRedDot = true; break; }
                    if (item is LandscapeData l && l.isNew) { hasNextRedDot = true; break; }
                }
            }
            pagination.SetNextRedDot(hasNextRedDot);

            // Refresh grid
            RefreshGrid();
        }

        private void HandleSubTabChangedUI(AquariumTab tab)
        {
            fishTankTabBtn.GetComponent<Image>().sprite = tab == AquariumTab.FishTank ? tabBtnOn : tabBtnOff;
            fishTabBtn.GetComponent<Image>().sprite = tab == AquariumTab.Fish ? tabBtnOn : tabBtnOff;
            landscapeTabBtn.GetComponent<Image>().sprite = tab == AquariumTab.Landscape ? tabBtnOn : tabBtnOff;
        }

        private void HandleMainSortChangedUI(MainSortingType sort)
        {
            if (sortingButtonLabel != null)
            {
                var mainSortText = FormatMainSortLabel(sort);
                if (_sortingButtonLabelLocalized != null) _sortingButtonLabelLocalized.SetText(mainSortText);
                else sortingButtonLabel.text = LocalizationService.Resolve(mainSortText) ?? mainSortText;
            }
        }

        private void HandleSubSortChangedUI(SubSortingType sort)
        {
            if (subSortingButtonLabel != null)
            {
                var subSortText = FormatSubSortLabel(sort);
                if (_subSortingButtonLabelLocalized != null) _subSortingButtonLabelLocalized.SetText(subSortText);
                else subSortingButtonLabel.text = LocalizationService.Resolve(subSortText) ?? subSortText;
            }
        }

        private void HandleToastMessageUI(string message)
        {
            EventManager.Instance.Emit(EventKey.ShowPopupFull, message);
        }

        private static string FormatMainSortLabel(MainSortingType sort)
        {
            switch (sort)
            {
                case MainSortingType.Equipped:    return "equipped";
                case MainSortingType.NotEquipped: return "not_equipped";
                default:                          return "all";
            }
        }

        private static string FormatSubSortLabel(SubSortingType sort)
        {
            switch (sort)
            {
                case SubSortingType.Oldest:     return "oldest";
                case SubSortingType.HighRarity: return "high_rarity";
                case SubSortingType.LowRarity:  return "low_rarity";
                default:                        return "newest";
            }
        }

        /// <summary>
        /// Populate the ItemGrid with instantiated InventoryItemCell prefabs for the current page.
        /// Called whenever page/tab/sort changes.
        /// </summary>
        private void RefreshGrid()
        {
            if (itemGridContent == null) return;

            if (inventoryItemPrefab == null)
            {
                inventoryItemPrefab = ResourcesLoader.LoadPrefab(ResourcesPath.Prefab.InventoryItemCell);
            }

            if (inventoryItemPrefab == null)
            {
                LogManager.LogWarning("[AquariumInventoryPanel] inventoryItemPrefab is null – cannot render items.");
                return;
            }

            var items = GetPaginatedItems();
            int requiredCount = items.Count;
            int childCount = itemGridContent.childCount;

            // Instantiate missing cells
            for (int i = childCount; i < requiredCount; i++)
            {
                Instantiate(inventoryItemPrefab, itemGridContent);
            }

            // Destroy extra cells
            for (int i = itemGridContent.childCount - 1; i >= requiredCount; i--)
            {
                DestroyImmediate(itemGridContent.GetChild(i).gameObject);
            }

            // Update all active cells
            for (int i = 0; i < requiredCount; i++)
            {
                var cell = itemGridContent.GetChild(i);
                cell.GetComponent<InventoryItemCell>()?.SetData(items[i], OnCardPressed);
            }

            // Update capacity label
            int total = _fishTanks.Count + _fishes.Count + _landscapes.Count;
            if (capacityLabel != null)
            {
                capacityLabel.text = $"{total}/{FishTankManager.MAX_SLOT}";
            }
        }

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>
        /// Switch aquarium sub-tab (FishTank / Fish / Landscape).
        /// Mirrors: setSelectedTab() + setSelectedDecorTab() in InventoryAquarium.tsx.
        /// </summary>
        private void SetSubTab(AquariumTab tab, bool vibrate = true)
        {
            if (_selectedSubTab != tab)
            {
                FlushViewedNewItems();
            }

            if (vibrate) VibrationHelper.Vibrate();
            _selectedSubTab   = tab;
            _selectedDecorTab = tab;
            // Persist the live selection so FusionScene opens on the same tab (not always FishTank).
            // Written straight to SaveManager rather than via InventoryManager.Instance, which is not
            // reliably alive here (it lives on an inactive object, so its Awake/Instance may be null).
            var d = SaveManager.Get<InventorySaveData>();
            d.aquariumTab = tab;
            SaveManager.Save(d);
            _currentPage      = 1;

            // Load the sort this tab was last left on (persisted on its manager) and reflect it in
            // the UI, instead of resetting every tab back to All/Newest.
            OnSubTabChanged?.Invoke(tab);
            OnMainSortingChanged?.Invoke(GetTabMainSort(tab));
            OnSubSortingChanged?.Invoke(GetTabSubSort(tab));
            BroadcastCurrentList();
        }

        // ── Per-tab sort accessors (state lives on each sub-tab's manager) ────

        private MainSortingType GetTabMainSort(AquariumTab tab)
        {
            switch (tab)
            {
                case AquariumTab.Fish:      return FishManager.Instance?.MainSort ?? MainSortingType.All;
                case AquariumTab.Landscape: return LandscapeManager.Instance?.MainSort ?? MainSortingType.All;
                default:                    return FishTankManager.Instance?.MainSort ?? MainSortingType.All;
            }
        }

        private SubSortingType GetTabSubSort(AquariumTab tab)
        {
            switch (tab)
            {
                case AquariumTab.Fish:      return FishManager.Instance?.SubSort ?? SubSortingType.Newest;
                case AquariumTab.Landscape: return LandscapeManager.Instance?.SubSort ?? SubSortingType.Newest;
                default:                    return FishTankManager.Instance?.SubSort ?? SubSortingType.Newest;
            }
        }

        private void SetTabMainSort(AquariumTab tab, MainSortingType value)
        {
            switch (tab)
            {
                case AquariumTab.Fish:      if (FishManager.Instance != null)      FishManager.Instance.MainSort = value;      break;
                case AquariumTab.Landscape: if (LandscapeManager.Instance != null) LandscapeManager.Instance.MainSort = value; break;
                default:                    if (FishTankManager.Instance != null)  FishTankManager.Instance.MainSort = value;  break;
            }
        }

        private void SetTabSubSort(AquariumTab tab, SubSortingType value)
        {
            switch (tab)
            {
                case AquariumTab.Fish:      if (FishManager.Instance != null)      FishManager.Instance.SubSort = value;      break;
                case AquariumTab.Landscape: if (LandscapeManager.Instance != null) LandscapeManager.Instance.SubSort = value; break;
                default:                    if (FishTankManager.Instance != null)  FishTankManager.Instance.SubSort = value;  break;
            }
        }

        /// <summary>
        /// Cycle the main filter (All → Equipped → Not Equipped → All …).
        /// Mirrors: setSortMain(prev => cycleMainSorting(prev)) in InventoryAquarium.tsx.
        /// </summary>
        public void CycleSortOrder()
        {
            FlushViewedNewItems();
            VibrationHelper.Vibrate();
            var current = GetTabMainSort(_selectedSubTab);
            var next = current == MainSortingType.All       ? MainSortingType.Equipped
                     : current == MainSortingType.Equipped  ? MainSortingType.NotEquipped
                     : MainSortingType.All;
            SetTabMainSort(_selectedSubTab, next);
            _currentPage = 1;
            OnMainSortingChanged?.Invoke(next);
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ChangeInventorySort, new Dictionary<string, object>
            {
                { "tab",   _selectedSubTab.ToString() },
                { "type",  "filter" },
                { "value", FormatMainSortLabel(next) }
            });
            BroadcastCurrentList();
        }

        /// <summary>
        /// Cycle the sub-sort order (Newest → Oldest → High Rarity → Low Rarity → Newest …).
        /// Mirrors: setSortSub(prev => cycleSubSorting(prev)) in InventoryAquarium.tsx.
        /// </summary>
        public void CycleSubSortOrder()
        {
            FlushViewedNewItems();
            VibrationHelper.Vibrate();
            var current = GetTabSubSort(_selectedSubTab);
            var next = current == SubSortingType.Newest     ? SubSortingType.Oldest
                     : current == SubSortingType.Oldest     ? SubSortingType.HighRarity
                     : current == SubSortingType.HighRarity ? SubSortingType.LowRarity
                     : SubSortingType.Newest;
            SetTabSubSort(_selectedSubTab, next);
            _currentPage = 1;
            OnSubSortingChanged?.Invoke(next);
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ChangeInventorySort, new Dictionary<string, object>
            {
                { "tab",   _selectedSubTab.ToString() },
                { "type",  "sort" },
                { "value", FormatSubSortLabel(next) }
            });
            BroadcastCurrentList();
        }

        /// <summary>Go to the previous page. Mirrors: handlePreviousPage().</summary>
        public void PreviousPage()
        {
            FlushViewedNewItems();
            VibrationHelper.Vibrate();
            if (_currentPage > 1) _currentPage--;
            BroadcastPageChange();
        }

        /// <summary>Go to the next page. Mirrors: handleNextPage().</summary>
        public void NextPage()
        {
            FlushViewedNewItems();
            VibrationHelper.Vibrate();
            var total = GetTotalPages(GetCurrentList().Count);
            if (_currentPage < total) _currentPage++;
            BroadcastPageChange();
        }

        /// <summary>
        /// Handle an item card press.
        /// Mirrors: handleCardPress() in InventoryAquarium.tsx.
        /// </summary>
        public void OnCardPressed(int id)
        {
            VibrationHelper.Vibrate();
            switch (_selectedSubTab)
            {
                case AquariumTab.FishTank:
                    _selectedFishTankId = id;
                    var tank = GetFishTankById(id);
                    if (tank != null)
                    {
                        UpdateCooldown(id);
                        OnOpenFishTankPopup?.Invoke(tank);
                    }
                    break;

                case AquariumTab.Fish:
                    _selectedFishId = id;
                    var fish = GetFishById(id);
                    if (fish != null) OnOpenFishPopup?.Invoke(fish);
                    break;

                case AquariumTab.Landscape:
                    _selectedLandscapeId = id;
                    var landscape = GetLandscapeById(id);
                    if (landscape != null) OnOpenLandscapePopup?.Invoke(landscape);
                    break;
            }
        }

        /// <summary>
        /// Set selected fish tank as the active background.
        /// Mirrors: handleSetBackground() in InventoryAquarium.tsx.
        /// </summary>
        public void HandleSetBackground()
        {
            VibrationHelper.Vibrate();
            var tank = GetFishTankById(_selectedFishTankId);
            if (tank == null) return;

            // Already the background — nothing to do (no toast).
            if (tank.isBackground) return;

            FishTankManager.Instance?.SetActiveBackground(_selectedFishTankId);
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.SetBackgroundFishTank, new Dictionary<string, object>
            {
                { "tank_id", _selectedFishTankId },
                { "rarity",  tank.rarity.ToString() }
            });
            LogManager.Log($"[AquariumInventoryPanel] SetActiveBackground – id={_selectedFishTankId}");
            RefreshFishTanks();
        }

        /// <summary>
        /// Activate (equip) the selected fish tank.
        /// Mirrors: handleActive() in InventoryAquarium.tsx.
        /// </summary>
        public void HandleActivate()
        {
            VibrationHelper.Vibrate();
            var tank = GetFishTankById(_selectedFishTankId);
            if (tank == null) return;

            // Deactivation goes through HandleDeactivate (popup fires onDeactivate); this path only
            // activates, so an already-active tank is a no-op.
            if (tank.active) return;

            // Free users can have 1 active tank, subscribers up to 10 (SubscriptionBenefits.MaxActiveFishTanks).
            // ActiveFishTank returns false when the active cap is already reached.
            bool activated = FishTankManager.Instance?.ActiveFishTank(_selectedFishTankId) ?? false;
            if (!activated)
            {
                // The popup optimistically flipped its active toggle on before calling this; since the
                // activation was rejected, re-sync the popup so the toggle snaps back to the real state.
                RefreshFishTankPopupIfOpen();
                return;
            }

            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ActiveFishTank, new Dictionary<string, object>
            {
                { "tank_id", _selectedFishTankId },
                { "rarity",  tank.rarity.ToString() }
            });
            LogManager.Log($"[AquariumInventoryPanel] ActivateFishTank – id={_selectedFishTankId}");
            RefreshFishTanks();
            RefreshFishTankPopupIfOpen();
        }

        /// <summary>
        /// Deactivate the selected fish tank. Only subscribers can deactivate, and only a tank that
        /// is active and is not the background (mainBackground) — see
        /// <see cref="FishTankManager.DeactivateFishTank"/>. If the deactivation is rejected the
        /// popup is re-synced so its optimistically-flipped active toggle snaps back on.
        /// </summary>
        public void HandleDeactivate()
        {
            VibrationHelper.Vibrate();
            var tank = GetFishTankById(_selectedFishTankId);
            if (tank == null) return;

            bool deactivated = FishTankManager.Instance?.DeactivateFishTank(_selectedFishTankId) ?? false;
            if (!deactivated)
            {
                RefreshFishTankPopupIfOpen();
                return;
            }

            LogManager.Log($"[AquariumInventoryPanel] DeactivateFishTank – id={_selectedFishTankId}");
            RefreshFishTanks();
            RefreshFishTankPopupIfOpen();
        }

        /// <summary>
        /// Skip cooldown via rewarded ad.
        /// Mirrors: handleSkipAds() in InventoryAquarium.tsx.
        /// </summary>
        public void HandleSkipAds()
        {
            VibrationHelper.Vibrate();
            if (_selectedFishTankId < 0) return;
            StartCoroutine(SkipAdsCoroutine());
        }

        private IEnumerator SkipAdsCoroutine()
        {
            bool adSuccess = false;
            yield return UniTask.ToCoroutine(async () =>
            {
                adSuccess = await AdsManager.Instance.ShowRewarded("fishtank_skip_cooldown");
            });

            if (adSuccess)
            {
                LogManager.Log("[AquariumInventoryPanel] HandleSkipAds – ad stub");
                HandlePassCooldown();
            }
            else
            {
                // Overlay the error notification (mirrors ShopManager's no-ads handling). The
                // NotificationPopup is shown on top via OnOpenNotificationPopup → PopupManager;
                // the FishTank popup stays open underneath, so no modal save/restore is needed.
                ShowNotification("error", "no_ads_available");
            }
        }

        /// <summary>
        /// Cheat/force-skip cooldown (debug/dev).
        /// Mirrors: handlePassCooldown() in InventoryAquarium.tsx.
        /// </summary>
        private void HandlePassCooldown()
        {
            VibrationHelper.Vibrate();
            if (_selectedFishTankId < 0) return;
            FishTankManager.Instance?.PassCooldown(_selectedFishTankId);
            LogManager.Log($"[AquariumInventoryPanel] PassCooldown – id={_selectedFishTankId}");
            StopCooldown();
            _cooldownSeconds = 0;
            OnCooldownTick?.Invoke(0);
            RefreshFishTanks();
        }

        /// <summary>
        /// Open the DropIn popup so the player can choose a fish tank to drop into.
        /// Mirrors: handleDropIn() in InventoryAquarium.tsx.
        /// </summary>
        public void HandleDropIn()
        {
            VibrationHelper.Vibrate();
            OnOpenDropInPopup?.Invoke();
        }

        /// <summary>
        /// Drop a fish or landscape into a specific fish tank.
        /// Mirrors: handleDropInFishTank(decorFishTankId) in InventoryAquarium.tsx.
        /// </summary>
        public void HandleDropInFishTank(int decorFishTankId)
        {
            FishTankData fishTank = GetFishTankById(decorFishTankId);
            if (fishTank == null) return;

            VibrationHelper.Vibrate();
            switch (_selectedDecorTab)
            {
                case AquariumTab.Fish:
                    var fish = GetFishById(_selectedFishId);
                    if (fish == null) return;

                    if (fishTank.curDecorSlot + fish.weight > fishTank.decorSlot)
                    {
                        OnToastMessage?.Invoke("your_fish_tank_is_full");
                        return;
                    }

                    FishTankManager.Instance?.AddFish(fish.id, decorFishTankId, fish.weight);
                    FishManager.Instance?.AddFishTank(fish.id, decorFishTankId);

                    AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.DropFish, new Dictionary<string, object> { { "count", 1 } });

                    OnToastMessage?.Invoke("drop_in_successfully");
                    RefreshFishes();
                    RefreshFishPopupIfOpen();
                    break;

                case AquariumTab.Landscape:
                    var landscape = GetLandscapeById(_selectedLandscapeId);
                    if (landscape == null) return;

                    // Close both popups and open the full-screen DecorScene
                    PopupManager.Instance?.Hide(PopupManager.InventoryDropIn);
                    PopupManager.Instance?.Hide(PopupManager.InventoryPopup);
                    GameNavigationService.Instance?.GoToDecorLandscape(landscape.id, decorFishTankId);
                    break;
            }
        }

        /// <summary>
        /// Unequip a fish or landscape from its fish tank.
        /// Mirrors: handleUnequip() in InventoryAquarium.tsx.
        /// </summary>
        public void HandleUnequip()
        {
            VibrationHelper.Vibrate();
            switch (_selectedDecorTab)
            {
                case AquariumTab.Fish:
                    var fish = GetFishById(_selectedFishId);
                    if (fish == null || fish.fishTankId < 0) return;

                    FishTankManager.Instance?.RemoveFish(fish.id, fish.fishTankId, fish.weight);
                    FishManager.Instance?.RemoveFishTank(fish.id);

                    AnalyticsManager.Instance?.LogEvent(AnalyticEvent.UnEquipFish, new Dictionary<string, object> { { "count", 1 } });
                    RefreshFishes();
                    RefreshFishPopupIfOpen();
                    break;

                case AquariumTab.Landscape:
                    var landscape = GetLandscapeById(_selectedLandscapeId);
                    if (landscape == null || landscape.fishTankId < 0) return;

                    FishTankManager.Instance?.RemoveLandscape(landscape.id, landscape.fishTankId, landscape.weight);
                    LandscapeManager.Instance?.RemoveFishTank(landscape.id);

                    AnalyticsManager.Instance?.LogEvent(AnalyticEvent.UnEquipLandscape, new Dictionary<string, object> { { "count", 1 } });
                    RefreshLandscapes();
                    RefreshLandscapePopupIfOpen();
                    break;
            }
        }

        /// <summary>
        /// Show information popup for the current sub-tab.
        /// Mirrors: setShowInformation(true) in InventoryAquarium.tsx.
        /// </summary>
        public void HandleShowInformation()
        {
            VibrationHelper.Vibrate();
            OnOpenInformationPopup?.Invoke(_selectedDecorTab);
        }

        // ── Notification / toast handling ─────────────────────────────────────

        /// <summary>
        /// Show a notification popup, saving and hiding any open modals first.
        /// Mirrors: popupNotification() in InventoryAquarium.tsx.
        /// </summary>
        public void ShowNotification(string title, string message,
            bool fishTankOpen = false, bool fishOpen = false,
            bool landscapeOpen = false, bool dropInOpen = false, bool infoOpen = false)
        {
            bool hasModal = fishTankOpen || fishOpen || landscapeOpen || dropInOpen || infoOpen;
            if (hasModal)
            {
                _wasFishTankOpen  = fishTankOpen;
                _wasFishOpen      = fishOpen;
                _wasLandscapeOpen = landscapeOpen;
                _wasDropInOpen    = dropInOpen;
                _wasInfoOpen      = infoOpen;
                _hadPreviousModal = true;
            }

            OnOpenNotificationPopup?.Invoke(title, message);
        }

        /// <summary>
        /// Called when the notification popup is closed.
        /// Mirrors: closeNotification() in InventoryAquarium.tsx.
        /// Fires events to re-open previously visible modals.
        /// </summary>
        public void OnNotificationClosed()
        {
            if (!_hadPreviousModal) return;
            _hadPreviousModal = false;

            // Re-open previously active modals with a small delay
            StartCoroutine(RestoreModalsAfterDelay());
        }

        // ── Data loading ──────────────────────────────────────────────────────

        /// <summary>
        /// Reload all inventory data from managers.
        /// Mirrors: loadData() in InventoryAquarium.tsx.
        /// </summary>
        public void LoadData()
        {
            _fishTanks = FishTankManager.Instance != null ? FishTankManager.Instance.GetFishTanks() : new List<FishTankData>();
            _fishes = FishManager.Instance != null ? FishManager.Instance.GetFishes() : new List<FishData>();
            _landscapes = LandscapeManager.Instance != null ? LandscapeManager.Instance.GetLandscapes() : new List<LandscapeData>();
            if (!_isInitializing) BroadcastCurrentList();
        }

        private void ShowTutorialPanel()
        {
            if (UserService.Instance != null)
            {
                var isShowButton =
                    UserService.Instance.FusionTutorialMainState >= FusionTutorialMainState.ReadyToShow &&
                    UserService.Instance.FusionTutorialSubState > FusionTutorialSubState.ReadyToShowInventory;
                fusionButton.SetActive(isShowButton);
                
                var isShowPanel =
                    UserService.Instance.FusionTutorialMainState == FusionTutorialMainState.ReadyToShow &&
                    UserService.Instance.FusionTutorialSubState == FusionTutorialSubState.ReadyToShowInventory;
                if (isShowPanel)
                {
                    PopupManager.Instance.Show(PopupManager.FusionTutorial, "inventory_ready");
                }
            }
        }

        // ── Paging helpers ────────────────────────────────────────────────────

        public List<object> GetPaginatedItems()
        {
            var list = GetCurrentList();
            int start = (_currentPage - 1) * PAGE_ITEM_COUNT;
            int end   = Mathf.Min(start + PAGE_ITEM_COUNT, list.Count);
            var page  = new List<object>();
            for (int i = start; i < end; i++)
            {
                var item = list[i];
                page.Add(item);
                if (item is FishTankData ft && (ft.isNew || ft.hasCooldownRedDot)) _viewedNewFishTanks.Add(ft);
                else if (item is FishData f && f.isNew) _viewedNewFishes.Add(f);
                else if (item is LandscapeData l && l.isNew) _viewedNewLandscapes.Add(l);
            }
            return page;
        }

        public int GetTotalPages() => GetTotalPages(GetCurrentList().Count);
        public int CurrentPage    => _currentPage;

        // ── Private helpers ───────────────────────────────────────────────────

        private List<object> GetCurrentList()
        {
            var list = new List<object>();
            switch (_selectedSubTab)
            {
                case AquariumTab.FishTank:
                    foreach (var t in SortFishTanks()) list.Add(t);
                    break;
                case AquariumTab.Fish:
                    foreach (var f in SortFishes()) list.Add(f);
                    break;
                case AquariumTab.Landscape:
                    foreach (var l in SortLandscapes()) list.Add(l);
                    break;
            }
            return list;
        }

        /// <summary>
        /// Sort fish tanks by main grouping then sub order.
        /// Mirrors: getFishTanksSort(sortMain, sortSub) in FishTankManager.ts.
        /// Priority 1 – MainSortingType: when ≠ All and items differ in active status,
        ///   Equipped → active first; NotEquipped → inactive first. No items are hidden.
        /// Priority 2 – SubSortingType: Newest/Oldest by id; High/Low Rarity with starCoreCapacity tiebreaker.
        /// </summary>
        private List<FishTankData> SortFishTanks()
        {
            // Capture once (property reads hit SaveManager) — the comparator runs O(n log n) times.
            var sortMain = GetTabMainSort(AquariumTab.FishTank);
            var sortSub  = GetTabSubSort(AquariumTab.FishTank);
            var list = new List<FishTankData>(_fishTanks);
            list.Sort((a, b) =>
            {
                // Priority 1: group by equipped status (sort, not filter)
                if (sortMain != MainSortingType.All && a.active != b.active)
                    return sortMain == MainSortingType.Equipped
                        ? (a.active ? -1 : 1)   // active first
                        : (a.active ? 1  : -1); // inactive first

                // Priority 2: sub-sort order
                switch (sortSub)
                {
                    case SubSortingType.Oldest:     return a.id.CompareTo(b.id);
                    case SubSortingType.HighRarity: {
                        int d = GetRarityOrder(b.rarity).CompareTo(GetRarityOrder(a.rarity));
                        if (d != 0) return d;
                        int d2 = b.starCoreCapacity.CompareTo(a.starCoreCapacity);
                        return d2 != 0 ? d2 : b.id.CompareTo(a.id);
                    }
                    case SubSortingType.LowRarity: {
                        int d = GetRarityOrder(a.rarity).CompareTo(GetRarityOrder(b.rarity));
                        if (d != 0) return d;
                        int d2 = a.starCoreCapacity.CompareTo(b.starCoreCapacity);
                        return d2 != 0 ? d2 : b.id.CompareTo(a.id);
                    }
                    default: return b.id.CompareTo(a.id); // Newest
                }
            });
            return list;
        }

        /// <summary>
        /// Sort fish by main grouping then sub order.
        /// Mirrors: getFishesSort(sortMain, sortSub) in FishManager.ts.
        /// Equipped = fishTankId >= 0. Tiebreaker for rarity: weight.
        /// </summary>
        private List<FishData> SortFishes()
        {
            var sortMain = GetTabMainSort(AquariumTab.Fish);
            var sortSub  = GetTabSubSort(AquariumTab.Fish);
            var list = new List<FishData>(_fishes);
            list.Sort((a, b) =>
            {
                if (sortMain != MainSortingType.All)
                {
                    bool eqA = a.fishTankId >= 0;
                    bool eqB = b.fishTankId >= 0;
                    if (eqA != eqB)
                        return sortMain == MainSortingType.Equipped
                            ? (eqA ? -1 : 1)
                            : (eqA ? 1  : -1);
                }

                switch (sortSub)
                {
                    case SubSortingType.Oldest:     return a.id.CompareTo(b.id);
                    case SubSortingType.HighRarity: {
                        int d = GetRarityOrder(b.rarity).CompareTo(GetRarityOrder(a.rarity));
                        if (d != 0) return d;
                        int d2 = b.weight.CompareTo(a.weight);
                        return d2 != 0 ? d2 : b.id.CompareTo(a.id);
                    }
                    case SubSortingType.LowRarity: {
                        int d = GetRarityOrder(a.rarity).CompareTo(GetRarityOrder(b.rarity));
                        if (d != 0) return d;
                        int d2 = a.weight.CompareTo(b.weight);
                        return d2 != 0 ? d2 : b.id.CompareTo(a.id);
                    }
                    default: return b.id.CompareTo(a.id); // Newest
                }
            });
            return list;
        }

        /// <summary>
        /// Sort landscapes by main grouping then sub order.
        /// Mirrors: getLandscapesSort(sortMain, sortSub) in LandscapeManager.ts.
        /// Equipped = fishTankId >= 0. Tiebreaker for rarity: weight.
        /// </summary>
        private List<LandscapeData> SortLandscapes()
        {
            var sortMain = GetTabMainSort(AquariumTab.Landscape);
            var sortSub  = GetTabSubSort(AquariumTab.Landscape);
            var list = new List<LandscapeData>(_landscapes);
            list.Sort((a, b) =>
            {
                if (sortMain != MainSortingType.All)
                {
                    bool eqA = a.fishTankId >= 0;
                    bool eqB = b.fishTankId >= 0;
                    if (eqA != eqB)
                        return sortMain == MainSortingType.Equipped
                            ? (eqA ? -1 : 1)
                            : (eqA ? 1  : -1);
                }

                switch (sortSub)
                {
                    case SubSortingType.Oldest:     return a.id.CompareTo(b.id);
                    case SubSortingType.HighRarity: {
                        int d = GetRarityOrder(b.rarity).CompareTo(GetRarityOrder(a.rarity));
                        if (d != 0) return d;
                        int d2 = b.weight.CompareTo(a.weight);
                        return d2 != 0 ? d2 : b.id.CompareTo(a.id);
                    }
                    case SubSortingType.LowRarity: {
                        int d = GetRarityOrder(a.rarity).CompareTo(GetRarityOrder(b.rarity));
                        if (d != 0) return d;
                        int d2 = a.weight.CompareTo(b.weight);
                        return d2 != 0 ? d2 : b.id.CompareTo(a.id);
                    }
                    default: return b.id.CompareTo(a.id); // Newest
                }
            });
            return list;
        }

        /// <summary>Numeric rarity rank. Higher = rarer. Mirrors RarityHelper.GetNumber / the managers'
        /// RarityToInt (6 tiers, snake_case keys). Unknown/null → 0.</summary>
        private static int GetRarityOrder(string rarity)
        {
            if (rarity == null) return 0;
            switch (rarity.ToLower())
            {
                case "super_legend": return 6;
                case "legend":       return 5;
                case "epic":         return 4;
                case "super_rare":   return 3;
                case "rare":         return 2;
                case "common":       return 1;
                default:             return 0;
            }
        }

        private static int GetTotalPages(int itemCount)
        {
            return Mathf.Max(1, Mathf.CeilToInt((float)itemCount / PAGE_ITEM_COUNT));
        }

        private void BroadcastCurrentList()
        {
            UpdateSubTabRedDots();
            int total = GetTotalPages(GetCurrentList().Count);
            BroadcastPageChange();
        }

        private void UpdateSubTabRedDots()
        {
            if (_fishTankTabRedDot != null)
                _fishTankTabRedDot.SetActive(_selectedSubTab != AquariumTab.FishTank && _fishTanks.Exists(ft => ft.isNew || ft.hasCooldownRedDot));

            if (_fishTabRedDot != null)
                _fishTabRedDot.SetActive(_selectedSubTab != AquariumTab.Fish && _fishes.Exists(f => f.isNew));

            if (_landscapeTabRedDot != null)
                _landscapeTabRedDot.SetActive(_selectedSubTab != AquariumTab.Landscape && _landscapes.Exists(l => l.isNew));
        }

        private void BroadcastPageChange()
        {
            int total = GetTotalPages(GetCurrentList().Count);
            OnPageChanged?.Invoke(_currentPage, total);
        }

        private void RefreshFishTanks()
        {
            _fishTanks = FishTankManager.Instance != null
                ? FishTankManager.Instance.GetFishTanks()
                : new List<FishTankData>();
            if (_selectedSubTab == AquariumTab.FishTank && !_isInitializing) BroadcastCurrentList();
        }

        private void RefreshFishes()
        {
            _fishes = FishManager.Instance != null
                ? FishManager.Instance.GetFishes()
                : new List<FishData>();
            if (_selectedSubTab == AquariumTab.Fish && !_isInitializing) BroadcastCurrentList();
        }

        private void RefreshLandscapes()
        {
            _landscapes = LandscapeManager.Instance != null
                ? LandscapeManager.Instance.GetLandscapes()
                : new List<LandscapeData>();
            if (_selectedSubTab == AquariumTab.Landscape && !_isInitializing) BroadcastCurrentList();
        }

        private FishTankData  GetFishTankById(int id)  => _fishTanks.Find(t => t.id == id);
        private FishData      GetFishById(int id)       => _fishes.Find(f => f.id == id);
        private LandscapeData GetLandscapeById(int id)  => _landscapes.Find(l => l.id == id);

        private void RefreshFishTankPopupIfOpen()
        {
            var go = PopupManager.Instance?.GetOrLoad(PopupManager.InventoryPopup);
            if (go == null || !go.activeSelf) return;
            var popup = go.GetComponent<PopupInventory>();
            if (popup == null) return;
            var updatedTank = GetFishTankById(_selectedFishTankId);
            if (updatedTank != null) popup.RefreshFishTank(updatedTank);
        }

        private void RefreshFishPopupIfOpen()
        {
            var go = PopupManager.Instance?.GetOrLoad(PopupManager.InventoryPopup);
            if (go == null || !go.activeSelf) return;
            var popup = go.GetComponent<PopupInventory>();
            if (popup == null) return;
            var updatedFish = GetFishById(_selectedFishId);
            if (updatedFish != null) popup.RefreshFish(updatedFish);
        }

        private void RefreshLandscapePopupIfOpen()
        {
            var go = PopupManager.Instance?.GetOrLoad(PopupManager.InventoryPopup);
            if (go == null || !go.activeSelf) return;
            var popup = go.GetComponent<PopupInventory>();
            if (popup == null) return;
            var updatedLandscape = GetLandscapeById(_selectedLandscapeId);
            if (updatedLandscape != null) popup.RefreshLandscape(updatedLandscape);
        }

        // ── Cooldown timer ────────────────────────────────────────────────────

        private void UpdateCooldown(int fishTankId)
        {
            int seconds = FishTankManager.Instance != null
                ? FishTankManager.Instance.GetCooldownRemaining(fishTankId)
                : 0;
            _cooldownSeconds = seconds;

            StopCooldown();
            if (seconds > 0)
                _cooldownCoroutine = StartCoroutine(CooldownCoroutine());

            OnCooldownTick?.Invoke(seconds);
        }

        private IEnumerator CooldownCoroutine()
        {
            while (_cooldownSeconds > 0)
            {
                yield return new WaitForSeconds(1f);
                _cooldownSeconds = Mathf.Max(0, _cooldownSeconds - 1);
                OnCooldownTick?.Invoke(_cooldownSeconds);
            }
            HandlePassCooldown();
        }

        private void StopCooldown()
        {
            if (_cooldownCoroutine != null)
            {
                StopCoroutine(_cooldownCoroutine);
                _cooldownCoroutine = null;
            }
        }

        // ── Event bus handler ─────────────────────────────────────────────────

        private void HandleFishTankChanged() => LoadData();

#if UNITY_EDITOR
        private void DebugShortenCooldown()
        {
            if (_selectedFishTankId < 0) return;
            var tank = FishTankManager.Instance?.GetById(_selectedFishTankId);
            if (tank == null) return;
            tank.cooldownEnd = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 10_000;
            UpdateCooldown(_selectedFishTankId);
            LogManager.Log($"[DEV] Cooldown shortened to 10s for tank id={_selectedFishTankId}");
        }
#endif

        // ── Modal restore coroutine ───────────────────────────────────────────

        private IEnumerator RestoreModalsAfterDelay()
        {
            yield return new WaitForSeconds(0.1f);
            // Fire events for the UI to re-show previously open popups
            if (_wasFishTankOpen)
            {
                var tank = GetFishTankById(_selectedFishTankId);
                if (tank != null) OnOpenFishTankPopup?.Invoke(tank);
            }
            if (_wasFishOpen)
            {
                var fish = GetFishById(_selectedFishId);
                if (fish != null) OnOpenFishPopup?.Invoke(fish);
            }
            if (_wasLandscapeOpen)
            {
                var ls = GetLandscapeById(_selectedLandscapeId);
                if (ls != null) OnOpenLandscapePopup?.Invoke(ls);
            }
            if (_wasDropInOpen) OnOpenDropInPopup?.Invoke();
            if (_wasInfoOpen)   OnOpenInformationPopup?.Invoke(_selectedDecorTab);

            // Reset saved state
            _wasFishTankOpen = _wasFishOpen = _wasLandscapeOpen = _wasDropInOpen = _wasInfoOpen = false;
        }
    }

    // ── Lightweight event bus (mirrors DeviceEventEmitter 'OnFishTankChanged') ──

    public static class FishTankEventBus
    {
        public static event Action OnFishTankChanged;
        public static void Emit() => OnFishTankChanged?.Invoke();

    }
}

