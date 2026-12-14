using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Utilities;
using Spiro.Shared;

namespace Spiro.Inventory
{
    /// <summary>
    /// Paginated grid of all FishTanks so the player can select one and drop a
    /// Fish or Landscape into it.
    /// Mirrors: PopupDropIn export in app/Popups/PopupEquipment.tsx
    /// Path: Assets/Scripts/Inventory/Popups/PopupDropIn.cs
    /// </summary>
    public class PopupDropIn : MonoBehaviour, Spiro.Shared.IPageNavigable
    {
        private const int PAGE_ITEMS_COUNT = 16;
        private const int PAGE_COLUMN      = 4;

        // ── Inspector fields (wired by PopupInventoryBuilder) ─────────────────
        [SerializeField] public GameObject  popupRoot;
        [SerializeField] public Button      closeButton;
        [SerializeField] public TMP_Text    emptyDecorText;
        [SerializeField] public Transform   decorScrollContent;
        [SerializeField] public ScrollRect  decorScrollView;
        [SerializeField] public Transform   itemGridContent;
        [SerializeField] public GameObject  inventoryItemPrefab;
        [SerializeField] public Button      dropButton;
        [SerializeField] private Pagination pagination;
        [SerializeField] private SpineConfig spineConfig;
        [SerializeField] private DecorItemCell decorItemPrefab;

        // ── Runtime state ──────────────────────────────────────────────────────
        private List<FishTankData>  _fishTanks;
        private int                 _currentPage = 1;
        private int                 _selectedId  = -1;
        private Action<int>         _onDrop;
        private Action              _onClose;

        void Awake()
        {
            closeButton?.onClick.AddListener(HandleClose);
            dropButton?.onClick.AddListener(HandleDrop);
            pagination.Init(HandlePrev, HandleNext);
        }

        public void Show(List<FishTankData> fishTanks, Action<int> onDrop, Action onClose)
        {
            _fishTanks   = fishTanks;
            _onDrop      = onDrop;
            _onClose     = onClose;
            _currentPage = 1;
            BuildGrid();
            if (popupRoot) popupRoot.SetActive(true);
        }

        public void Hide() { if (popupRoot) popupRoot.SetActive(false); }

        private void BuildGrid()
        {
            if (itemGridContent == null) return;
            foreach (Transform child in itemGridContent) Destroy(child.gameObject);

            int totalPages = Mathf.Max(1, Mathf.CeilToInt(_fishTanks.Count / (float)PAGE_ITEMS_COUNT));
            var pageItems  = _fishTanks
                .Skip((_currentPage - 1) * PAGE_ITEMS_COUNT)
                .Take(PAGE_ITEMS_COUNT).ToList();

            _selectedId = pageItems.Count > 0 ? pageItems[0].id : -1;

            if (inventoryItemPrefab == null)
            {
                inventoryItemPrefab = ResourcesLoader.LoadPrefab(ResourcesPath.Prefab.InventoryItemCell);
            }

            if (inventoryItemPrefab != null)
            {
                foreach (var tank in pageItems)
                {
                    var cell = Instantiate(inventoryItemPrefab, itemGridContent);
                    cell.GetComponent<InventoryItemCell>()?.SetData(tank, OnCellPressed);
                    AddSelectionBorder(cell, tank.id == _selectedId);
                }
            }

            bool hasNextRedDot = false;
            if (_currentPage < totalPages)
            {
                int startIdx = _currentPage * PAGE_ITEMS_COUNT;
                for (int i = startIdx; i < _fishTanks.Count; i++)
                {
                    var ft = _fishTanks[i];
                    if (ft.isNew || ft.hasCooldownRedDot)
                    {
                        hasNextRedDot = true;
                        break;
                    }
                }
            }

            pagination.SetPage(_currentPage, totalPages);
            pagination.SetNextRedDot(hasNextRedDot);
            RefreshTopBar();
        }

        private void OnCellPressed(int id)
        {
            VibrationHelper.Vibrate();
            _selectedId = id;
            foreach (Transform child in itemGridContent)
            {
                var cell = child.GetComponent<InventoryItemCell>();
                if (cell != null) cell.SetSelected(cell.ItemId == id);
            }
            RefreshTopBar();
        }

        private struct DecorEntry
        {
            public string name;
            public int    count;
            public bool   isFish;
            public string rarity;
            public string creatureName;
        }

        private void RefreshTopBar()
        {
            var tank  = FishTankManager.Instance?.GetById(_selectedId);
            int count = tank?.curDecorSlot ?? 0;

            if (emptyDecorText)  emptyDecorText.gameObject.SetActive(count <= 0);
            if (decorScrollView) decorScrollView.gameObject.SetActive(count > 0);

            if (count > 0 && tank != null && decorScrollContent != null)
            {
                foreach (Transform child in decorScrollContent) Destroy(child.gameObject);
                foreach (var entry in GetDecorEntries(tank))
                    BuildDecorItem(entry);
            }
        }

        // Query FishManager and LandscapeManager by fishTankId — the source of truth.
        // tank.listFish / tank.listLandscape are never populated on the Unity side;
        // the equipped state lives on FishData.fishTankId / LandscapeData.fishTankId.
        private List<DecorEntry> GetDecorEntries(FishTankData tank)
        {
            var fishCounts = new Dictionary<string, (int count, string rarity)>();
            var lsCounts   = new Dictionary<string, (int count, string rarity, string creatureName)>();

            var allFish = FishManager.Instance?.GetFishes() ?? new List<FishData>();
            foreach (var fish in allFish)
            {
                if (fish.fishTankId != tank.id) continue;
                if (fishCounts.TryGetValue(fish.name, out var fe))
                    fishCounts[fish.name] = (fe.count + 1, fish.rarity);
                else
                    fishCounts[fish.name] = (1, fish.rarity);
            }

            var allLs = LandscapeManager.Instance?.GetLandscapes() ?? new List<LandscapeData>();
            foreach (var ls in allLs)
            {
                if (ls.fishTankId != tank.id) continue;
                string creatureName = ls.creature?.name;
                if (lsCounts.TryGetValue(ls.name, out var le))
                    lsCounts[ls.name] = (le.count + 1, ls.rarity, le.creatureName);
                else
                    lsCounts[ls.name] = (1, ls.rarity, creatureName);
            }

            var result = new List<DecorEntry>();
            foreach (var kv in fishCounts)
                result.Add(new DecorEntry { name = kv.Key, count = kv.Value.count, isFish = true,  rarity = kv.Value.rarity, creatureName = null });
            foreach (var kv in lsCounts)
                result.Add(new DecorEntry { name = kv.Key, count = kv.Value.count, isFish = false, rarity = kv.Value.rarity, creatureName = kv.Value.creatureName });
            return result;
        }

        private void BuildDecorItem(DecorEntry entry)
        {
            if (decorScrollContent == null) return;

            var item = Instantiate(decorItemPrefab, decorScrollContent);
            var decorItem = item.GetComponent<DecorItemCell>();
            if (decorItem == null) return;

            decorItem.SetData(spineConfig.GetSprite(entry.name), entry.count);
        }


        private void AddSelectionBorder(GameObject cell, bool active)
        {
            cell.GetComponent<InventoryItemCell>()?.SetSelected(active);
        }

        private void HandleClose()
        {
            VibrationHelper.Vibrate();
            _onClose?.Invoke(); 
        }
        
        private void HandleDrop()
        {
            if (_selectedId != -1)
            {
                VibrationHelper.Vibrate();
                LogManager.Log($"[PopupDropIn] Drop into tankId={_selectedId}");
                _onDrop?.Invoke(_selectedId);
            }
        }
        private void HandlePrev()
        {
            if (_currentPage > 1)
            {
                VibrationHelper.Vibrate();
                _currentPage--; BuildGrid();
            }
        }
        private void HandleNext()
        {
            int total = Mathf.Max(1, Mathf.CeilToInt(_fishTanks.Count / (float)PAGE_ITEMS_COUNT));
            if (_currentPage < total)
            {
                VibrationHelper.Vibrate();
                _currentPage++; BuildGrid();
            }
        }
        
        // ── IPageNavigable ────────────────────────────────────────────────────
        // Allows SwipePageDetector to drive pagination on this popup.
        public void NextPage()     => HandleNext();
        public void PreviousPage() => HandlePrev();
    }
}
