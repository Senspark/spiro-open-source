using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using Spiro.Shared;
using Spiro.Shop;
using Spiro.Localization;
using UnityEngine.UI;
using Utilities;

namespace Spiro.Fusion
{
    /// <summary>
    /// Root controller for the Fusion prefab/scene.
    /// Mirrors ALL state and logic in Fusion.tsx.
    ///
    /// Attach to: FusionScene root GameObject.
    ///
    /// Singleton – one instance persists per scene activation.
    /// </summary>
    public class FusionSceneManager : MonoBehaviour
    {
        public static FusionSceneManager Instance { get; private set; }

        // ── Inspector refs / builder-settable fields ───────────────────────────
        [Header("Row Container")]
        public Transform fusionListContainer;

        private GameObject _fusionRowPrefab;

        [Header("Rarity Bar")]
        public FusionRarityBar rarityBar;

        [Header("Fusion Information Panel")] 
        [SerializeField] private Button btnInfo;

        // ── State (mirrors React useState) ─────────────────────────────────────
        /// <summary>Current diamond/token balance. Mirrors: token state.</summary>
        public float Token { get; private set; }

        /// <summary>Selected rarity index (0=Rare … 4=SuperLegend). Mirrors: selectedRarityIndex.</summary>
        public int SelectedRarityIndex { get; private set; }

        /// <summary>Selected item type. Mirrors: selectedTab.</summary>
        public FusionItemType SelectedTab { get; private set; } = FusionItemType.FishTank;

        /// <summary>Main material item IDs. Mirrors: selectedItems (Set&lt;number&gt;).</summary>
        public List<int> SelectedMainItemIds { get; private set; } = new List<int>();

        /// <summary>Sub-material item IDs. Mirrors: selectedSubItems (Set&lt;number&gt;).</summary>
        public List<int> SelectedSubItemIds { get; private set; } = new List<int>();

        /// <summary>Extra success rate from sub items. Mirrors: rateSubItems.</summary>
        public int RateSubItems { get; private set; }

        /// <summary>Computed fusion info list. Mirrors: fusionInfoList.</summary>
        public List<FusionInfo> FusionInfoList { get; private set; } = new List<FusionInfo>();

        /// <summary>Cost for base-tier fusion (recalculated when rateSubItems changes). Mirrors: mainFusionCost.</summary>
        public float MainFusionCost { get; private set; }

        /// <summary>Raw tier cost for base rarity. Mirrors: mainFusionTierCost.</summary>
        public float MainFusionTierCost { get; private set; }

        /// <summary>Processing guard – prevents double-tap. Mirrors: isProcessing.</summary>
        public bool IsProcessing { get; private set; }

        // ── Derived ────────────────────────────────────────────────────────────
        /// <summary>Sub-list of rarities starting from SelectedRarityIndex. Mirrors: rarityToShow.</summary>
        public List<RarityInfo> RarityToShow
        {
            get
            {
                var list = new List<RarityInfo>();
                for (int i = SelectedRarityIndex; i < FusionData.RarityList.Count; i++)
                    list.Add(FusionData.RarityList[i]);
                return list;
            }
        }

        // ── Events (for UI to subscribe) ────────────────────────────────────────
        public event Action OnStateChanged;

        // ── Unity lifecycle ────────────────────────────────────────────────────
        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        private void OnEnable()
        {
            FunnelTrackingService.Instance.SetSceneName("fusion_scene");
            
            if (BalancesManager.Instance != null)
            {
                BalancesManager.Instance.OnBalanceChanged += HandleBalanceChanged;
                Token = BalancesManager.Instance.Token;
            }

            // Open on whichever aquarium sub-tab the user was last viewing in the inventory
            // (FishTank / Fish / Landscape), instead of always defaulting to FishTank. Read from
            // SaveManager (persisted by AquariumInventoryPanel.SetSubTab) rather than a singleton,
            // since InventoryManager.Instance isn't reliably alive when the Fusion scene opens.
            var invTab = SaveManager.Get<InventorySaveData>().aquariumTab;
            SelectedTab = MapAquariumTab(invTab);

            SelectedRarityIndex = 0;
            SelectedMainItemIds.Clear();
            SelectedSubItemIds.Clear();
            RateSubItems = 0;
            RecalculateFusion();
            rarityBar?.RefreshSelection(SelectedRarityIndex);
            RebuildRows();
            
            // Button events
            if (btnInfo != null) btnInfo.onClick.AddListener(OnInfoBtn);
            
            if (UserService.Instance != null)
            {
                var isShowPanel =
                    UserService.Instance.FusionTutorialMainState == FusionTutorialMainState.ReadyToShow &&
                    UserService.Instance.FusionTutorialSubState == FusionTutorialSubState.ReadyToShowFusion;
                if (isShowPanel)
                    OnInfoBtn();
            }
        }

        private void OnDisable()
        {
            if (BalancesManager.Instance != null)
                BalancesManager.Instance.OnBalanceChanged -= HandleBalanceChanged;

            // Button events
            if (btnInfo != null) btnInfo.onClick.RemoveListener(OnInfoBtn);
        }

        private void HandleBalanceChanged(BalanceData data)
        {
            if (data.Type == TokenType.Token)
                Token = data.Amount;
        }

        private void OnInfoBtn()
        {
            var go = PopupManager.Instance?.GetOrLoad(PopupManager.Information);
            if (go == null) return;
            go.GetComponent<InformationPopup>()?.Show(InformationType.Fusion);
            PopupManager.Instance?.LogPopupOpen(PopupManager.Information, "fusion_info_button");
        }

        private void Start()
        {
            EnsureItemManagers();
            // Mirrors: useEffect(() => { setToken(services.tokenManager.getToken()); }, []);
            // Subscribe in case OnEnable ran before BalancesManager was ready.
            if (BalancesManager.Instance != null)
            {
                BalancesManager.Instance.OnBalanceChanged -= HandleBalanceChanged;
                BalancesManager.Instance.OnBalanceChanged += HandleBalanceChanged;
                Token = BalancesManager.Instance.Token;
            }
            // RebuildRows();
        }

        /// <summary>
        /// Ensures all item-type fusion manager singletons exist in the scene.
        /// Each manager is a MonoBehaviour whose Instance is only set when a GameObject
        /// carrying that component is active — if none was placed in the scene/prefab,
        /// we create a hidden child GameObject here so Instance is never null.
        /// </summary>
        private void EnsureItemManagers()
        {
            EnsureManager<FishTankFusionManager>("FusionMgr_FishTank");
            EnsureManager<FishFusionManager>("FusionMgr_Fish");
            EnsureManager<LandscapeFusionManager>("FusionMgr_Landscape");
            EnsureManager<SneakerFusionManager>("FusionMgr_Sneaker");
            EnsureManager<InsoleFusionManager>("FusionMgr_Insole");
        }

        private void EnsureManager<T>(string goName) where T : MonoBehaviour
        {
            if (FindObjectOfType<T>() != null) return; // already in scene
            var go = new GameObject(goName);
            go.transform.SetParent(transform);
            go.AddComponent<T>();
            LogManager.Log($"[FusionSceneManager] Auto-created {typeof(T).Name} – add it to the scene/prefab to avoid runtime allocation.");
        }

        // ── Public API ─────────────────────────────────────────────────────────

        /// <summary>
        /// Set item type (called when entering fusion from inventory).
        /// Mirrors: useEffect on params.selectedTab.
        /// </summary>
        public void SetItemType(FusionItemType itemType)
        {
            SelectedTab = itemType;
            LogManager.Log($"[FusionSceneManager] SetItemType → {itemType}");
            RebuildRows();
        }

        /// <summary>Mirrors: selectRarity(index)</summary>
        public void SelectRarity(int index)
        {
            if (index < 0 || index >= FusionData.RarityList.Count) return;
            SelectedRarityIndex = index;
            // Mirrors: useEffect on selectedRarityIndex → clear selections
            SelectedMainItemIds.Clear();
            SelectedSubItemIds.Clear();
            RateSubItems = 0;
            RecalculateFusion();
            rarityBar?.RefreshSelection(SelectedRarityIndex);
            // Rebuild the row tree so tiers below the new selected rarity are removed.
            // Mirrors: rarityToShow = rarityList.slice(selectedRarityIndex) re-rendering the FlatList.
            RebuildRows();
            OnStateChanged?.Invoke();
        }

        /// <summary>Mirrors: prevRarity()</summary>
        public void PrevRarity()
        {
            int next = SelectedRarityIndex == 0
                ? FusionData.RarityList.Count - 1
                : SelectedRarityIndex - 1;
            SelectRarity(next);
        }

        /// <summary>Mirrors: nextRarity()</summary>
        public void NextRarity()
        {
            int next = SelectedRarityIndex == FusionData.RarityList.Count - 1
                ? 0
                : SelectedRarityIndex + 1;
            SelectRarity(next);
        }

        /// <summary>
        /// Called when the main inventory popup closes with a new selection.
        /// Mirrors: onPress callback of PopupFusionInventoryMain.
        /// </summary>
        public void OnMainInventorySelected(List<int> ids, FusionItemType itemType)
        {
            SelectedTab = itemType;
            SelectedMainItemIds = new List<int>(ids);
            RecalculateFusion();
            RebuildRows();
            LogFusionAnalytics(Spiro.Shared.AnalyticEvent.SelectFusionMaterial, new Dictionary<string, object>
            {
                { "item_type", itemType.ToString() },
                { "rarity",    FusionData.RarityList[SelectedRarityIndex].rarityKey },
                { "kind",      "main" },
                { "count",     ids.Count }
            });
            OnStateChanged?.Invoke();
        }

        /// <summary>
        /// Called when the sub inventory popup closes with a new selection.
        /// Mirrors: onPress callback of PopupFusionInventorySub.
        /// rate is the NEW absolute rate (e.g. 80 → RateSubItems = 80-75 = 5).
        /// </summary>
        public void OnSubInventorySelected(List<int> ids, int newAbsoluteRate)
        {
            SelectedSubItemIds = new List<int>(ids);
            RateSubItems = newAbsoluteRate - 75;
            CalcMainFusionCost();
            RebuildRows();
            LogFusionAnalytics(Spiro.Shared.AnalyticEvent.SelectFusionMaterial, new Dictionary<string, object>
            {
                { "item_type", SelectedTab.ToString() },
                { "rarity",    FusionData.RarityList[SelectedRarityIndex].rarityKey },
                { "kind",      "sub" },
                { "count",     ids.Count },
                { "rate",      newAbsoluteRate }
            });
            OnStateChanged?.Invoke();
        }

        // ── Calculation ────────────────────────────────────────────────────────

        /// <summary>
        /// Recalculates FusionInfoList from current SelectedMainItemIds.
        /// Mirrors: calculateFusion(selectedItems) in Fusion.tsx.
        /// </summary>
        public void RecalculateFusion()
        {
            FusionInfoList = CalculateFusion(SelectedMainItemIds);
            // calculateFusion also resets rateSubItems/sub in React – mirror that
            RateSubItems = 0;
            SelectedSubItemIds.Clear();
            CalcMainFusionCost();
        }

        /// <summary>
        /// Pure calculation: given a list of main item IDs, return FusionInfo per tier.
        /// Mirrors: calculateFusion() in Fusion.tsx.
        /// </summary>
        public List<FusionInfo> CalculateFusion(List<int> mainItemIds)
        {
            const int fusionUnit = 4;
            var rarityToShow = RarityToShow;
            var result = new List<FusionInfo>();

            int prevFusionCount = 0;
            float accumulatedCost = 0f;

            for (int i = 0; i < rarityToShow.Count; i++)
            {
                var rarityInfo = rarityToShow[i];
                int material = 0, remainder = 0, fusionRate = 0, fusionCount = 0;
                bool canFusion = false, isShowSubFrame = false;

                if (i == 0)
                {
                    material  = mainItemIds.Count;
                    remainder = material % fusionUnit;

                    if (material >= 3)
                    {
                        fusionRate   = material == 3 ? 75 : Mathf.Min(material * 25, 100);
                        fusionCount  = material == 3 ? 1  : material / fusionUnit;
                        canFusion    = fusionCount > 0 || material == 3;
                        isShowSubFrame = material == 3 && rarityInfo.rarityKey != "rare";
                    }
                }
                else
                {
                    // Higher tiers only activate when base is 100%
                    bool baseFull = result.Count > 0 && result[0].fusionRate == 100;
                    material     = baseFull ? prevFusionCount : 0;
                    remainder    = material % fusionUnit;
                    fusionCount  = material / fusionUnit;
                    fusionRate   = fusionCount > 0 ? 100 : 0;
                    canFusion    = fusionCount > 0;
                }

                float tierCost = FusionData.GetTierCost(rarityInfo.rarityKey, SelectedTab);
                float cost     = 0f;
                if (canFusion)
                {
                    cost = (tierCost * fusionCount * (fusionRate / 100f)) + accumulatedCost;
                    cost = RoundHalfUp(cost);
                    accumulatedCost = cost;
                }

                if (i == 0)
                {
                    MainFusionTierCost = tierCost;
                    MainFusionCost     = accumulatedCost;
                }

                prevFusionCount = fusionCount;

                result.Add(new FusionInfo
                {
                    canFusion      = canFusion,
                    material       = material,
                    remainder      = remainder,
                    fusionRate     = fusionRate,
                    fusionCount    = fusionCount,
                    cost           = cost,
                    materialRarity = rarityInfo.rarityKey,
                    isShowSubFrame = isShowSubFrame,
                });
            }

            return result;
        }

        /// <summary>
        /// Recalculate mainFusionCost after rateSubItems changes.
        /// Mirrors: calMainFusionCost() in Fusion.tsx.
        /// </summary>
        public void CalcMainFusionCost()
        {
            int baseRate = FusionInfoList.Count > 0 ? FusionInfoList[0].fusionRate : 0;
            int finalRate = Mathf.Min(baseRate + RateSubItems, 100);
            float finalCost = (finalRate / 100f) * MainFusionTierCost;
            MainFusionCost = RoundHalfUp(finalCost);
        }

        /// <summary>
        /// Round a fusion cost to the nearest integer, rounding halves up
        /// (>= .5 → next int, &lt; .5 → previous int). Unlike Mathf.Round, which
        /// uses banker's rounding, this makes 8.5 → 9 and 8.49 → 8.
        /// </summary>
        private static float RoundHalfUp(float value) => Mathf.Floor(value + 0.5f);

        // ── Fusion execution ───────────────────────────────────────────────────

        /// <summary>
        /// Standard single-tier fusion (index 0).
        /// Mirrors: handleFusion(rarity) in Fusion.tsx.
        /// </summary>
        public async void HandleFusion(string rarity)
        {
            if (FusionInfoList.Count == 0) return;

            var fusionInfo = FusionInfoList[0];
            var rarityInfo = FusionData.RarityList[SelectedRarityIndex];

            // Guard: rarity must match
            if (rarity != rarityInfo.rarityKey) return;

            LogManager.Log($"[FusionSceneManager] HandleFusion – rarity={rarity} tab={SelectedTab} mainItems={SelectedMainItemIds.Count} subItems={SelectedSubItemIds.Count} rate={fusionInfo.fusionRate + RateSubItems}%");

            // Guard: enough token?
            float cost = RateSubItems != 0 ? MainFusionCost : fusionInfo.cost;
            if (Token < cost)
            {
                PopupManager.Instance?.ShowBuyDiamond("fusion_normal");
                return;
            }

            // Deduct cost immediately (optimistic, mirrors React)
            Token -= cost;
            if (BalancesManager.Instance != null)
                BalancesManager.Instance.Deduct(TokenType.Token, (long)cost, "fusion");

            var allMain    = new List<int>(SelectedMainItemIds);
            var allSub     = new List<int>(SelectedSubItemIds);
            int fusionRate = Mathf.Min(fusionInfo.fusionRate + RateSubItems, 100);

            if (allMain.Count < 3)
            {
                LogManager.LogWarning("[FusionSceneManager] Not enough main items (need >= 3).");
                return;
            }

            PopupManager.Instance?.ShowLoading(true);
            // Yield one frame so Unity renders the loading overlay before synchronous work resumes.
            await Task.Yield();

            var fusionResults  = new List<FusionItemResult>();
            int failedFusions  = 0;
            int fusionTimes    = fusionInfo.fusionCount;
            const int BATCH    = 10;
            var manager        = GetItemManager();

            if (manager == null)
            {
                LogManager.LogError($"[FusionSceneManager] No item manager found for tab '{SelectedTab}'. " +
                               "Make sure the corresponding *FusionManager singleton is active in the scene.");
                PopupManager.Instance?.ShowLoading(false);
                PopupManager.Instance?.ShowNotification("error", "fusion_manager_not_ready", "fusion_normal");
                return;
            }

            for (int i = 0; i < fusionTimes; i += BATCH)
            {
                var batchTasks = new List<Task<FusionItemResult>>();
                for (int j = i; j < i + BATCH && j < fusionTimes; j++)
                {
                    var mainSlice  = allMain.GetRange(j * 4, Mathf.Min(4, allMain.Count - j * 4));
                    var itemsToFuse = new List<int>(mainSlice);
                    if (j == 0 && allSub.Count > 0) itemsToFuse.AddRange(allSub);
                    batchTasks.Add(manager.FusionAsync(rarity, itemsToFuse, fusionRate));
                }

                var results = await Task.WhenAll(batchTasks);
                foreach (var r in results)
                {
                    if (r != null) fusionResults.Add(r);
                    else
                    {
                        failedFusions++;
                        PopupManager.Instance?.ShowNotification("error", "fusion_failed", "fusion_normal");
                        LogManager.LogWarning("[FusionSceneManager] Fusion returned null.");
                    }
                }
            }

            // Analytics
            LogFusionAnalytics(
                fusionResults.Count > 0 ? Spiro.Shared.AnalyticEvent.FusionSuccess : Spiro.Shared.AnalyticEvent.FusionFail,
                new Dictionary<string, object>
                {
                    { "item_type",       SelectedTab.ToString() },
                    { "rarity",          rarity                 },
                    { "fusion_rate",     fusionRate             },
                    { "total_attempts",  fusionTimes            },
                    { "success_count",   fusionResults.Count    },
                    { "fail_count",      failedFusions          },
                    { "main_items_used", allMain.Count          },
                    { "sub_items_used",  allSub.Count           },
                    { "total_cost",      cost                   },
                    { "has_sub_items",   allSub.Count > 0       }
                });

            // Clear selections
            SelectedMainItemIds.Clear();
            SelectedSubItemIds.Clear();
            RateSubItems = 0;
            FusionInfoList = CalculateFusion(new List<int>());

            // Show result popup
            if (fusionResults.Count > 0)
                ShowBuySuccessPopup(fusionResults);

            // Save
            await manager.SaveAsync();

            if (fusionResults.Count > 0)
                IncrementFusionMaster(fusionResults);

            PopupManager.Instance?.ShowLoading(false);
            OnStateChanged?.Invoke();
            RebuildRows();
        }

        /// <summary>
        /// Multi-tier extended fusion (index > 0).
        /// Mirrors: handleFusionExtend(index) in Fusion.tsx.
        /// </summary>
        public async void HandleFusionExtend(int index)
        {
            if (FusionInfoList.Count == 0 || index >= FusionInfoList.Count) return;

            float cost = FusionInfoList[index].cost;
            LogManager.Log($"[FusionSceneManager] HandleFusionExtend – index={index} tab={SelectedTab} mainItems={SelectedMainItemIds.Count} cost={cost}");
            if (Token < cost)
            {
                PopupManager.Instance?.ShowBuyDiamond("fusion_extended");
                return;
            }

            PopupManager.Instance?.ShowLoading(true);
            // Yield one frame so Unity renders the loading overlay before synchronous work resumes.
            await Task.Yield();

            var rarityToShow = RarityToShow;
            var allSelected  = new List<int>(SelectedMainItemIds);
            var usedItems    = new List<int>();
            var fusionResults = new List<FusionItemResult>();
            int failedFusions = 0, mainPhaseCount = 0, remainderPhaseCount = 0;
            int offset = 0;
            var manager = GetItemManager();

            if (manager == null)
            {
                LogManager.LogError($"[FusionSceneManager] No item manager found for tab '{SelectedTab}'. " +
                               "Make sure the corresponding *FusionManager singleton is active in the scene.");
                PopupManager.Instance?.ShowLoading(false);
                PopupManager.Instance?.ShowNotification("error", "fusion_manager_not_ready", "fusion_extended");
                return;
            }

            for (int f = index; f >= 0; f--)
            {
                bool isMainIndex  = (f == index);
                int fusionTimes   = isMainIndex ? FusionInfoList[f].fusionCount : 0;
                int remainCount   = FusionInfoList[f].remainder;
                int fusionPower   = (int)Mathf.Pow(4, f + 1);
                int remainPower   = (int)Mathf.Pow(4, f);

                // Phase 1: main fusions at tier f
                for (int i = 0; i < fusionTimes; i++)
                {
                    var mainItems = allSelected.GetRange(offset, Mathf.Min(fusionPower, allSelected.Count - offset));
                    if (mainItems.Count < fusionPower) continue;
                    string rar = rarityToShow[f].rarityKey;

                    var result = await manager.FusionAsync(rar, mainItems, 100);
                    if (result != null) { fusionResults.Add(result); mainPhaseCount++; }
                    else { failedFusions++; LogManager.LogWarning("[FusionSceneManager] Extended fusion null at tier " + f); }
                    usedItems.AddRange(mainItems);
                    offset += fusionPower;
                }

                // Phase 2: remainder fusions (tier f-1), only if f > 0
                if (f > 0)
                {
                    for (int i = 0; i < remainCount; i++)
                    {
                        var mainItems = allSelected.GetRange(offset, Mathf.Min(remainPower, allSelected.Count - offset));
                        if (mainItems.Count < remainPower) continue;
                        string rar = rarityToShow[f - 1].rarityKey;

                        var result = await manager.FusionAsync(rar, mainItems, 100);
                        if (result != null) { fusionResults.Add(result); remainderPhaseCount++; }
                        else failedFusions++;
                        usedItems.AddRange(mainItems);
                        offset += remainPower;
                    }
                }
            }

            // Analytics
            LogFusionAnalytics(
                fusionResults.Count > 0 ? Spiro.Shared.AnalyticEvent.FusionSuccess : Spiro.Shared.AnalyticEvent.FusionFail,
                new Dictionary<string, object>
                {
                    { "item_type",          SelectedTab.ToString()            },
                    { "fusion_type",        "extended"                        },
                    { "target_rarity",      rarityToShow[index].rarityKey     },
                    { "tier_index",         index                             },
                    { "total_attempts",     mainPhaseCount + remainderPhaseCount + failedFusions },
                    { "success_count",      fusionResults.Count               },
                    { "fail_count",         failedFusions                     },
                    { "main_fusions",       mainPhaseCount                    },
                    { "remainder_fusions",  remainderPhaseCount               },
                    { "items_used",         usedItems.Count                   },
                    { "total_cost",         cost                              }
                });

            // Snapshot the freshly-fused rewards before leftover (pre-existing, unused) items are
            // appended below — only newly fused items should credit the rarity achievements.
            var fusedRewards = new List<FusionItemResult>(fusionResults);

            // Remainder items (unused)
            var usedSet    = new HashSet<int>(usedItems);
            var leftoverIds = new List<int>();
            foreach (var id in allSelected)
                if (!usedSet.Contains(id)) leftoverIds.Add(id);

            foreach (var id in leftoverIds)
            {
                var item = await manager.GetByIdAsync(id);
                if (item != null) fusionResults.Add(item);
            }

            // Deduct cost
            Token -= cost;
            if (BalancesManager.Instance != null)
                BalancesManager.Instance.Deduct(TokenType.Token, (long)cost, "fusion");

            // Clear selections
            SelectedMainItemIds.Clear();
            FusionInfoList = CalculateFusion(new List<int>());

            ShowBuySuccessPopup(fusionResults);

            // Save — single push for the whole extended-fusion tap, mirroring HandleFusion.
            await manager.SaveAsync();

            if (fusionResults.Count > 0)
                IncrementFusionMaster(fusedRewards);

            PopupManager.Instance?.ShowLoading(false);
            OnStateChanged?.Invoke();
            RebuildRows();
        }

        // ── UI row management ──────────────────────────────────────────────────

        /// <summary>
        /// Destroy and recreate FusionRow GameObjects for each tier in RarityToShow.
        /// Mirrors the FlatList inverted renderItem loop.
        /// </summary>
        public void RebuildRows()
        {
            if (fusionListContainer == null) return;

            // Load prefab from Resources on first use (cached for subsequent calls)
            if (_fusionRowPrefab == null)
            {
                _fusionRowPrefab = ResourcesLoader.LoadPrefab(ResourcesPath.Prefab.FusionRow);
                if (_fusionRowPrefab == null)
                {
                    LogManager.LogError($"[FusionSceneManager] FusionRow prefab not found at Resources/{ResourcesPath.Prefab.FusionRow}");
                    return;
                }
            }

            // Clear existing rows
            foreach (Transform child in fusionListContainer)
                Destroy(child.gameObject);

            var rarityToShow = RarityToShow;
            // Inverted: first in list = bottom row → instantiate in reverse so index 0 is last child
            for (int i = rarityToShow.Count - 1; i >= 0; i--)
            {
                int rowIndex     = i;
                var go           = Instantiate(_fusionRowPrefab, fusionListContainer);
                go.SetActive(true);
                var renderer     = go.GetComponent<FusionRowRenderer>();
                var fusionInfo   = rowIndex < FusionInfoList.Count
                    ? FusionInfoList[rowIndex]
                    : new FusionInfo { materialRarity = rarityToShow[rowIndex].rarityKey };

                renderer?.Bind(
                    rarityInfo:  rarityToShow[rowIndex],
                    fusionInfo:  fusionInfo,
                    rowIndex:    rowIndex,
                    manager:     this
                );
            }
        }

        // ── Popup helpers ──────────────────────────────────────────────────────

        private void ShowBuySuccessPopup(List<FusionItemResult> items)
        {
            if (PopupManager.Instance == null)
            {
                LogManager.LogWarning("[FusionSceneManager] PopupManager not found – cannot show BuySuccessPopup.");
                return;
            }

            var go = PopupManager.Instance.GetOrLoad(PopupManager.BuySuccess);
            if (go == null)
            {
                LogManager.LogWarning("[FusionSceneManager] BuySuccessPopup prefab not found at " +
                    "Resources/" + PopupManager.PopupsResourcePath + PopupManager.BuySuccess +
                    " – run PopupPrefabsBuilder.");
                return;
            }

            var popup = go.GetComponent<PopupBuySuccess>();
            if (popup == null)
            {
                LogManager.LogWarning("[FusionSceneManager] PopupBuySuccess component missing on prefab.");
                go.SetActive(true);
                return;
            }
            PopupManager.Instance.LogPopupOpen(PopupManager.BuySuccess, "fusion_result");

            // Map FusionItemResult → ShopItemResult for the shared popup
            var shopItems = new List<ShopItemResult>(items.Count);
            foreach (var r in items)
            {
                shopItems.Add(new ShopItemResult
                {
                    id           = r.id.ToString(),
                    type         = MapItemType(r.itemType),
                    rarity       = RarityHelper.FromFusionRarity(r.rarity),
                    name         = r.itemType == FusionItemType.FishTank ? "fishtank" : r.name,
                    displayName  = r.displayName,
                    firstStat    = r.firstStat,
                    secondStat   = r.secondStat,
                    containId    = r.containId,
                    creatureName = r.creatureName,
                    fishSize     = r.fishSize,
                });
            }

            var primaryType = shopItems.Count > 0
                ? shopItems[0].type
                : ShopItemType.FishTank;

            popup.Show(
                // itemType:  primaryType,
                items:     shopItems,
                onClose:   () => PopupManager.Instance.Hide(PopupManager.BuySuccess),
                onSummary: () =>
                {
                    PopupManager.Instance.Hide(PopupManager.BuySuccess);
                    var go = PopupManager.Instance?.GetOrLoad(PopupManager.BuySummary);
                    go.SetActive(true);
                    PopupManager.Instance?.LogPopupOpen(PopupManager.BuySummary, "fusion_result_summary");
                    var typeKey = ShopItemTypeKeys.TryGetValue(primaryType, out var k) ? k : "fishtank";
                    go.GetComponent<PopupBuySummary>()?.Show(
                        LocalizationService.Format("all_x_fusion", (LocalizationService.Resolve(typeKey) ?? typeKey)),
                        shopItems,
                        () => PopupManager.Instance?.Hide(PopupManager.BuySummary));
                }
            );
        }

        // ── Type/rarity mapping helpers ────────────────────────────────────────

        // ShopItemType -> localization key, for the fusion result summary title ("ALL X FUSION").
        // Only FishTank/Fish/Landscape are reachable via MapItemType below. Keys preserve the exact
        // content LocalizationService.Resolve(primaryType.ToString()) used to fuzzy-match before
        // Resolve became a pure key lookup (see docs/localization.md).
        private static readonly Dictionary<Spiro.Shop.ShopItemType, string> ShopItemTypeKeys = new()
        {
            { Spiro.Shop.ShopItemType.FishTank, "fishtank" },
            { Spiro.Shop.ShopItemType.Fish, "fish" },
            { Spiro.Shop.ShopItemType.Landscape, "landscape" },
        };

        private static Spiro.Shop.ShopItemType MapItemType(FusionItemType t) => t switch
        {
            FusionItemType.Fish      => Spiro.Shop.ShopItemType.Fish,
            FusionItemType.Landscape => Spiro.Shop.ShopItemType.Landscape,
            _                        => Spiro.Shop.ShopItemType.FishTank,
        };

        /// <summary>Maps the inventory's aquarium sub-tab to the matching fusion item type.</summary>
        private static FusionItemType MapAquariumTab(Spiro.Inventory.AquariumTab tab) => tab switch
        {
            Spiro.Inventory.AquariumTab.Fish      => FusionItemType.Fish,
            Spiro.Inventory.AquariumTab.Landscape => FusionItemType.Landscape,
            _                                     => FusionItemType.FishTank,
        };

        // ── Item manager resolution ────────────────────────────────────────────

        /// <summary>
        /// Returns the appropriate IFusionItemManager for the current SelectedTab.
        /// Each manager must implement IFusionItemManager.
        /// Mirrors the fusionFn switch in handleFusion.
        /// </summary>
        private IFusionItemManager GetItemManager()
        {
            switch (SelectedTab)
            {
                case FusionItemType.FishTank:
                    return FishTankFusionManager.Instance;
                case FusionItemType.Fish:
                    return FishFusionManager.Instance;
                case FusionItemType.Landscape:
                    return LandscapeFusionManager.Instance;
                case FusionItemType.Sneaker:
                    return SneakerFusionManager.Instance;
                case FusionItemType.Insole:
                    return InsoleFusionManager.Instance;
                default:
                    return FishTankFusionManager.Instance;
            }
        }

        // ── Analytics stub ─────────────────────────────────────────────────────

        private void LogFusionAnalytics(Spiro.Shared.AnalyticEvent analyticEventName, Dictionary<string, object> data)
        {
            AnalyticsManager.Instance?.LogEvent(analyticEventName, data);
        }

        // ── Achievement helpers ────────────────────────────────────────────────

        private void IncrementFusionMaster(List<FusionItemResult> results)
        {
            var mgr  = AchievementManager.Instance;
            if (mgr == null) return;

            // FusionMaster personal best: +1 per fusion action.
            mgr.UpdatePersonalBest(AchievementType.FusionRecord);

            // Fusion reward: +1 per fusion action.
            mgr.UpdateReward(AchievementType.Fusion);

            // Rarity-specific collection reward: +1 for each produced reward, credited to the
            // achievement matching that reward's rarity (rare → RareSeeker, super_rare →
            // TreasureHunter, epic → EpicCollector, legend → LegendChaser, super_legend →
            // MythicAscendant).
            if (results == null) return;
            var countByType = new Dictionary<AchievementType, int>();
            foreach (var r in results)
            {
                if (r == null) continue;
                var type = RarityToAchievement(r.rarity);
                countByType[type] = countByType.TryGetValue(type, out var c) ? c + 1 : 1;
            }
            foreach (var kv in countByType)
            {
                mgr.UpdateReward(kv.Key, kv.Value);
            }
        }

        // Maps a fused reward's rarity to its collection achievement.
        private static AchievementType RarityToAchievement(FusionRarity rarity) => rarity switch
        {
            FusionRarity.Rare        => AchievementType.RareSeeker,
            FusionRarity.SuperRare   => AchievementType.TreasureHunter,
            FusionRarity.Epic        => AchievementType.EpicCollector,
            FusionRarity.Legend      => AchievementType.LegendChaser,
            FusionRarity.SuperLegend => AchievementType.MythicAscendant,
            _                        => AchievementType.RareSeeker,
        };
    }
}

