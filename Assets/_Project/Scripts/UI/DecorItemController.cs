using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;
using Utilities;

public class DecorItemController : MonoBehaviour
{
    [SerializeField] private Toggle toggle1;
    [SerializeField] private Toggle toggle2;
    [SerializeField] private GameObject listFishPage;
    [SerializeField] private GameObject listLandscapePage;
    [SerializeField] private GameObject fishTabRedDot;
    [SerializeField] private GameObject landscapeTabRedDot;
    [SerializeField] private GameObject fishItemPrefab;
    [SerializeField] private GameObject landscapeItemPrefab;
    [SerializeField] private Transform listFishItems;
    [SerializeField] private Transform listLandscapeItems;
    [SerializeField] private SwipeDetector fishSwipeDetector;
    [SerializeField] private SwipeDetector landscapeSwipeDetector;
    [SerializeField] private GameObject dropInButton;
    [SerializeField] private GameObject unequipButton;
    [SerializeField] private GameObject multipleButton;
    [SerializeField] private GameObject tickIcon;
    [SerializeField] private RectTransform uiObjectBackground;
    [SerializeField] private Pagination pagination;

    private DropType dropType = DropType.Landscape;
    private int currentPage;
    private const int ITEMS_PER_PAGE = 16;
    private int firstItemId = -1;
    private bool isMultiple;
    private bool isSortByMultiple;
    private List<int> multipleIds = new();
    private int multipleFishTankId = -1;

    private int fishesTotal;
    private int landscapesTotal;
    private int maxPage;

    private void Awake()
    {
        if (toggle1) toggle1.onValueChanged.AddListener(val => { if (val) OnToggleChanged(toggle1); });
        if (toggle2) toggle2.onValueChanged.AddListener(val => { if (val) OnToggleChanged(toggle2); });

        EventManager.Instance.On(EventKey.SelectedFish, CheckDrop);
        EventManager.Instance.On(EventKey.SelectedLandscape, CheckDrop);

        if (fishSwipeDetector)
        {
            fishSwipeDetector.onSwipeLeftCallback = NextPage;
            fishSwipeDetector.onSwipeRightCallback = PrevPage;
        }
        if (landscapeSwipeDetector)
        {
            landscapeSwipeDetector.onSwipeLeftCallback = NextPage;
            landscapeSwipeDetector.onSwipeRightCallback = PrevPage;
        }

        pagination.Init(PrevPage, NextPage);
    }

    private void OnDestroy()
    {
        EventManager.Instance.Off(EventKey.SelectedFish, CheckDrop);
        EventManager.Instance.Off(EventKey.SelectedLandscape, CheckDrop);
    }

    private HashSet<int> _viewedNewFishes = new();
    private HashSet<int> _viewedNewLandscapes = new();

    private void FlushViewedNewItems()
    {
        bool changed = false;
        if (_viewedNewFishes.Count > 0)
        {
            var fishes = Spiro.Inventory.FishManager.Instance?.GetFishes();
            if (fishes != null) {
                foreach (int id in _viewedNewFishes) {
                    var f = fishes.Find(x => x.id == id);
                    if (f != null) f.isNew = false;
                }
                Spiro.Inventory.FishManager.Instance?.Save();
                changed = true;
            }
            _viewedNewFishes.Clear();
        }

        if (_viewedNewLandscapes.Count > 0)
        {
            var landscapes = Spiro.Inventory.LandscapeManager.Instance?.GetLandscapes();
            if (landscapes != null) {
                foreach (int id in _viewedNewLandscapes) {
                    var l = landscapes.Find(x => x.id == id);
                    if (l != null) l.isNew = false;
                }
                Spiro.Inventory.LandscapeManager.Instance?.Save();
                changed = true;
            }
            _viewedNewLandscapes.Clear();
        }

        if (changed)
        {
            EventManager.Instance.Emit(EventKey.RefreshInventoryRedDot);
            UpdateTabRedDots();
        }
    }

    private void OnDisable()
    {
        FlushViewedNewItems();
    }

    private void OnEnable()
    {
        FunnelTrackingService.Instance.SetFeatureName("decorate_tank");
        SetBannerStatus();
        currentPage = 0;
        FishItem.selectedItem = null;
        LandscapeItem.selectedItem = null;

        var savedToggle = MeditationManager.Instance.lastSelectedDecorToggle;

        if (savedToggle == "Fish")
        {
            if (toggle1) toggle1.isOn = true;
            if (toggle2) toggle2.isOn = false;
            toggle1.interactable = false;
            toggle2.interactable = true;
            if (listFishPage) listFishPage.SetActive(true);
            if (listLandscapePage) listLandscapePage.SetActive(false);
            dropType = DropType.Fish;
        }
        else
        {
            if (toggle1) toggle1.isOn = false;
            if (toggle2) toggle2.isOn = true;
            toggle1.interactable = true;
            toggle2.interactable = false;
            if (listFishPage) listFishPage.SetActive(false);
            if (listLandscapePage) listLandscapePage.SetActive(true);
            dropType = DropType.Landscape;
        }

        SetMultipleChoice();
        if (dropType == DropType.Fish) SpawnFishItem();
        else SpawnLandscapeItem();
        UpdatePageLabel();
        UpdateTabRedDots();
    }

    private void UpdateTabRedDots()
    {
        if (fishTabRedDot != null)
        {
            bool hasNewFishes = Spiro.Inventory.FishManager.Instance?.GetFishes().Exists(f => f.isNew) ?? false;
            fishTabRedDot.SetActive(dropType != DropType.Fish && hasNewFishes);
        }

        if (landscapeTabRedDot != null)
        {
            bool hasNewLandscapes = Spiro.Inventory.LandscapeManager.Instance?.GetLandscapes().Exists(l => l.isNew) ?? false;
            landscapeTabRedDot.SetActive(dropType != DropType.Landscape && hasNewLandscapes);
        }
    }

    private void SetBannerStatus()
    {
        if (!uiObjectBackground) return;
        bool bannerStatus = MeditationManager.Instance.bannerStatus;
        float bannerSize = MeditationManager.Instance.bannerSize;
        // TODO: adjust uiObjectBackground bottom offset
    }

    private void SetMultipleChoice()
    {
        // The multiple-select button starts hidden; it's only revealed once a fish is selected
        // (see CheckDrop). Landscapes never show it.
        if (multipleButton) multipleButton.SetActive(false);
        if (tickIcon) tickIcon.SetActive(false);
        isMultiple = false;
        multipleIds.Clear();
        isSortByMultiple = false;
    }

    public void UpdateTickIcon()
    {
        if (multipleIds.Count > 1) return;

        // The already-selected fish is the anchor for multiple mode: entering multiple mode filters
        // the list to only the fishes sharing its active/inactive status. Capture it before clearing.
        var anchorFish = FishItem.selectedItem;

        VibrationHelper.Vibrate();
        isMultiple = !isMultiple;

        // Can't enter multiple mode without a selected fish to anchor on — revert and bail.
        if (isMultiple && anchorFish == null)
        {
            isMultiple = false;
            return;
        }

        if (tickIcon) tickIcon.SetActive(isMultiple);
        multipleIds.Clear();
        isSortByMultiple = false;
        if (dropInButton) dropInButton.SetActive(false);
        if (unequipButton) unequipButton.SetActive(false);

        if (isMultiple)
        {
            // Filter the refreshed list to the anchor fish's group (same fishTankId = same
            // active/inactive state) and keep it selected as the first chosen item.
            multipleFishTankId = anchorFish.fishTankId;
            int anchorId = anchorFish.id;
            multipleIds.Add(anchorId);

            currentPage = 0;
            SpawnFishItem();
            UpdatePageLabel();

            // Re-apply the border to the anchor (its FishItem instance is recreated by SpawnFishItem)
            // and show the matching action button: unequip for active fish, drop-in for inactive.
            DelayedSelectAsync(anchorId).Forget();
            bool isActive = multipleFishTankId != -1;
            if (dropInButton) dropInButton.SetActive(!isActive);
            if (unequipButton) unequipButton.SetActive(isActive);
        }
        else
        {
            // Leaving multiple mode: clear the selection, show the full mixed list again, and hide the
            // button until a fish is selected once more.
            FishItem.selectedItem = null;
            if (multipleButton) multipleButton.SetActive(false);
            currentPage = 0;
            SpawnFishItem();
            UpdatePageLabel();
        }
    }

    public void SetFirstItemId(int id) => firstItemId = id;

    private void OnToggleChanged(Toggle toggle)
    {
        VibrationHelper.Vibrate();
        FlushViewedNewItems();
        currentPage = 0;
        FishItem.selectedItem = null;
        LandscapeItem.selectedItem = null;

        if (toggle == toggle1)
        {
            toggle1.isOn = true;
            toggle2.isOn = false;
            toggle1.interactable = false;
            toggle2.interactable = true;
            if (listFishPage) listFishPage.SetActive(true);
            if (listLandscapePage) listLandscapePage.SetActive(false);
            dropType = DropType.Fish;
            MeditationManager.Instance.lastSelectedDecorToggle = "Fish";
        }
        else if (toggle == toggle2)
        {
            toggle1.isOn = false;
            toggle2.isOn = true;
            toggle1.interactable = true;
            toggle2.interactable = false;
            if (listFishPage) listFishPage.SetActive(false);
            if (listLandscapePage) listLandscapePage.SetActive(true);
            dropType = DropType.Landscape;
            MeditationManager.Instance.lastSelectedDecorToggle = "Landscape";
        }
        SetMultipleChoice();
        if (dropType == DropType.Fish) SpawnFishItem();
        else SpawnLandscapeItem();
        UpdatePageLabel();
        UpdateTabRedDots();
    }

    public void OnDropInBtn()
    {
        EmitDropIn();
    }

    public void EmitDropIn()
    {
        var mgr = MeditationManager.Instance;
        var decorFishTank = mgr.allFishTanks.Find(t => t.id == mgr.decorFishTankId);

        if (isMultiple && multipleIds.Count > 0 && dropType == DropType.Fish)
        {
            int totalWeight = GetTotalWeight(multipleIds);
            if (decorFishTank.curDecorSlot + totalWeight > decorFishTank.decorSlot)
            {
                EventManager.Instance.Emit(EventKey.ShowPopupFull, "your_fish_tank_is_full");
                return;
            }

            var dataDropInMultiple = new List<DropInMultipleData>();
            foreach (int id in multipleIds)
            {
                var fishItem = GetFishItemById(id);
                if (fishItem) fishItem.ChangeStatus(decorFishTank.id);
                dataDropInMultiple.Add(new DropInMultipleData { drop = DropType.Fish, id = id, fishTankId = decorFishTank.id });
            }

            EventManager.Instance.Emit(EventKey.DropInMultiple, dataDropInMultiple);
            AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.DropFish, new Dictionary<string, object> { { "count", multipleIds.Count } });
            return;
        }

        var selected = dropType == DropType.Fish ? (MonoBehaviour)FishItem.selectedItem : LandscapeItem.selectedItem;
        if (!selected) return;

        int selectedId = dropType == DropType.Fish ? FishItem.selectedItem.id : LandscapeItem.selectedItem.id;
        int ws = dropType == DropType.Fish ? FishItem.selectedItem.weightSlot : LandscapeItem.selectedItem.weightSlot;

        if (decorFishTank.curDecorSlot + ws > decorFishTank.decorSlot)
        {
            EventManager.Instance.Emit(EventKey.ShowPopupFull, "your_fish_tank_is_full");
            return;
        }
        
        var dataDropIn = new DropInData()
        {
            drop = dropType,
            fishTankId = decorFishTank.id,
            id = selectedId,
            onFail = () =>
            {
                if (dropType == DropType.Fish) SpawnFishItem();
                else SpawnLandscapeItem();
            }
        };
        EventManager.Instance.Emit(EventKey.DropIn, dataDropIn);

        if (dropType == DropType.Landscape)
            AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.DropLandscape, new Dictionary<string, object> { { "count", 1 } });
        else
            AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.DropFish, new Dictionary<string, object> { { "count", 1 } });
    }

    public void OnUnequipBtn()
    {
        VibrationHelper.Vibrate();
        EmitUnequip();
    }

    public void EmitUnequip()
    {
        var mgr = MeditationManager.Instance;
        var decorFishTank = mgr.allFishTanks.Find(t => t.id == mgr.decorFishTankId);

        if (isMultiple && multipleIds.Count > 0 && dropType == DropType.Fish)
        {
            foreach (int id in multipleIds)
            {
                var fishItem = GetFishItemById(id);
                if (fishItem) fishItem.ChangeStatus(decorFishTank.id);
                EventManager.Instance.Emit(EventKey.Unequip, new UnequipData { drop = DropType.Fish, id = id, fishTankId = decorFishTank.id });
            }

            AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.UnEquipFish, new Dictionary<string, object> { { "count", multipleIds.Count } });

            currentPage = 0;
            FishItem.selectedItem = null;
            SetMultipleChoice();
            SpawnFishItem();
            UpdatePageLabel();
            return;
        }

        var selected = dropType == DropType.Fish ? (MonoBehaviour)FishItem.selectedItem : LandscapeItem.selectedItem;
        if (!selected) return;
        
        EventManager.Instance.Emit(EventKey.Unequip, new UnequipData { drop = dropType, id = dropType == DropType.Fish ? FishItem.selectedItem.id : LandscapeItem.selectedItem.id, fishTankId = decorFishTank.id });

        if (dropType == DropType.Landscape)
            AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.UnEquipLandscape, new Dictionary<string, object> { { "count", 1 } });
        else
            AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.UnEquipFish, new Dictionary<string, object> { { "count", 1 } });

        // The unequipped fish is no longer selected, so hide the multiple button until another is chosen.
        if (dropType == DropType.Fish)
        {
            FishItem.selectedItem = null;
            if (multipleButton) multipleButton.SetActive(false);
            SpawnFishItem();
        }
        else SpawnLandscapeItem();
    }

    private FishItem GetFishItemById(int id)
    {
        foreach (Transform child in listFishItems)
        {
            var fishItem = child.GetComponent<FishItem>();
            if (fishItem && fishItem.id == id) return fishItem;
        }
        return null;
    }

    private int GetTotalWeight(List<int> ids)
    {
        int totalWeight = 0;
        foreach (int id in ids)
        {
            var fish = MeditationManager.Instance.listFishes.Find(f => f.id == id);
            if (fish != null) totalWeight += (int)fish.weight;
        }
        return totalWeight;
    }

    private void SpawnFishItem()
    {
        foreach (Transform child in listFishItems) Destroy(child.gameObject);

        int tankId = MeditationManager.Instance.decorFishTankId;
        var mgr = MeditationManager.Instance;

        var listFishSpawn = mgr.listFishes
            .Where(f =>
            {
                if (isMultiple) return f.fishTankId == multipleFishTankId;
                return f.fishTankId == tankId || f.fishTankId == -1;
            })
            .OrderBy(f => f.fishTankId == tankId ? 0 : 1)
            .ThenByDescending(f => RarityHelper.GetNumber(f.rarity))
            .ToList();

        fishesTotal = listFishSpawn.Count;
        int start = currentPage * ITEMS_PER_PAGE;
        int end = Mathf.Min(start + ITEMS_PER_PAGE, listFishSpawn.Count);

        for (int i = start; i < end; i++)
        {
            var fish = listFishSpawn[i];
            var item = Instantiate(fishItemPrefab, listFishItems);
            var fishComp = item.GetComponent<FishItem>();
            fishComp.Init(fish.id, fish.fishTankId, fish.rarity, (int)fish.weight, fish.name);
            fishComp.SetAllowMultiple(isMultiple);
            
            bool isNew = Spiro.Inventory.FishManager.Instance?.GetFishes().Exists(f => f.id == fish.id && f.isNew) ?? false;
            fishComp.SetRedDot(isNew);
            if (isNew) _viewedNewFishes.Add(fish.id);
        }

        bool hasNextRedDot = false;
        for (int i = end; i < listFishSpawn.Count; i++)
        {
            if (Spiro.Inventory.FishManager.Instance?.GetFishes().Exists(f => f.id == listFishSpawn[i].id && f.isNew) == true)
            {
                hasNextRedDot = true;
                break;
            }
        }
        pagination.SetNextRedDot(hasNextRedDot);

        // Delay layout refresh
        if (!isMultiple)
        {
            if (dropInButton) dropInButton.SetActive(false);
            if (unequipButton) unequipButton.SetActive(false);
        }
    }

    private void SpawnLandscapeItem()
    {
        foreach (Transform child in listLandscapeItems) Destroy(child.gameObject);

        int tankId = MeditationManager.Instance.decorFishTankId;
        var mgr = MeditationManager.Instance;

        var listLandscapeSpawn = mgr.listLandscapes
            .Where(l => l.fishTankId == tankId || l.fishTankId == -1)
            .OrderBy(l => l.fishTankId == tankId ? 0 : 1)
            .ThenByDescending(l => RarityHelper.GetNumber(l.rarity))
            .ToList();

        landscapesTotal = listLandscapeSpawn.Count;
        int start = currentPage * ITEMS_PER_PAGE;
        int end = Mathf.Min(start + ITEMS_PER_PAGE, listLandscapeSpawn.Count);

        GameObject firstItemLandscape = null;

        for (int i = start; i < end; i++)
        {
            var landscape = listLandscapeSpawn[i];
            var item = Instantiate(landscapeItemPrefab, listLandscapeItems);
            var comp = item.GetComponent<LandscapeItem>();
            string creatureName = landscape.creature != null ? landscape.creature.name : "";
            comp.Init(landscape.id, landscape.fishTankId, landscape.rarity, (int)landscape.weight, landscape.name, creatureName);

            bool isNew = Spiro.Inventory.LandscapeManager.Instance?.GetLandscapes().Exists(l => l.id == landscape.id && l.isNew) ?? false;
            comp.SetRedDot(isNew);
            if (isNew) _viewedNewLandscapes.Add(landscape.id);

            if (firstItemId != -1 && firstItemId == landscape.id)
                firstItemLandscape = item;
        }

        bool hasNextRedDot = false;
        for (int i = end; i < listLandscapeSpawn.Count; i++)
        {
            if (Spiro.Inventory.LandscapeManager.Instance?.GetLandscapes().Exists(l => l.id == listLandscapeSpawn[i].id && l.isNew) == true)
            {
                hasNextRedDot = true;
                break;
            }
        }
        pagination.SetNextRedDot(hasNextRedDot);

        if (dropInButton) dropInButton.SetActive(false);
        if (unequipButton) unequipButton.SetActive(false);

        if (firstItemId != -1 && firstItemLandscape)
        {
            var comp = firstItemLandscape.GetComponent<LandscapeItem>();
            if (comp) comp.OnSelect();
        }
    }

    private void UpdatePageLabel()
    {
        if (dropType == DropType.Fish)
        {
            maxPage = Mathf.CeilToInt((float)fishesTotal / ITEMS_PER_PAGE);
            pagination.SetPage(currentPage + 1, Mathf.Max(1, maxPage));
        }
        else
        {
            maxPage = Mathf.CeilToInt((float)landscapesTotal / ITEMS_PER_PAGE);
            pagination.SetPage(currentPage + 1, Mathf.Max(1, maxPage));
        }
    }

    public void NextPage()
    {
        if (currentPage >= maxPage - 1) return;
        VibrationHelper.Vibrate();
        FlushViewedNewItems();
        currentPage++;
        if (dropType == DropType.Fish) SpawnFishItem();
        else SpawnLandscapeItem();
        UpdatePageLabel();

        if (isMultiple && dropType == DropType.Fish)
        {
            // Auto-select items already in multipleIds
            foreach (Transform child in listFishItems)
            {
                var fishItem = child.GetComponent<FishItem>();
                if (fishItem && multipleIds.Contains(fishItem.id))
                    fishItem.SetBorderActive(true);
            }
        }
    }

    public void PrevPage()
    {
        if (currentPage <= 0) return;
        VibrationHelper.Vibrate();
        FlushViewedNewItems();
        currentPage--;
        if (dropType == DropType.Fish) SpawnFishItem();
        else SpawnLandscapeItem();
        UpdatePageLabel();

        if (isMultiple && dropType == DropType.Fish)
        {
            foreach (Transform child in listFishItems)
            {
                var fishItem = child.GetComponent<FishItem>();
                if (fishItem && multipleIds.Contains(fishItem.id))
                    fishItem.SetBorderActive(true);
            }
        }
    }

    private void CheckDrop()
    {
        int idFishTank = -1;

        if (dropType == DropType.Fish && FishItem.selectedItem)
        {
            idFishTank = FishItem.selectedItem.fishTankId;

            if (isMultiple)
            {
                int selectedId = FishItem.selectedItem.id;
                if (!multipleIds.Contains(selectedId))
                {
                    // Only enforce decor-slot capacity when equipping (dropping in) an
                    // unequipped fish (fishTankId == -1). If the selected fish is already
                    // active/equipped, this multi-selection is for unequip, so there's no
                    // need to check the decor slot.
                    if (idFishTank == -1)
                    {
                        var mgr2 = MeditationManager.Instance;
                        var decorFishTank = mgr2.allFishTanks.Find(t => t.id == mgr2.decorFishTankId);
                        int newWeight = FishItem.selectedItem.weightSlot;
                        if (decorFishTank != null && decorFishTank.curDecorSlot + GetTotalWeight(multipleIds) + newWeight > decorFishTank.decorSlot)
                        {
                            EventManager.Instance.Emit(EventKey.ShowPopupFull, "your_fish_tank_is_full");
                            FishItem.selectedItem.SetBorderActive(false);
                            return;
                        }
                    }
                    multipleIds.Add(selectedId);
                    FishItem.selectedItem.SetBorderActive(true);
                }
                else
                {
                    multipleIds.Remove(selectedId);
                    FishItem.selectedItem.SetBorderActive(false);

                    // Deselecting the last fish empties the selection — exit multiple mode entirely:
                    // reset the multiple state (SetMultipleChoice hides the multiple button + tick and
                    // clears isMultiple/multipleIds), then rebuild the full mixed list with nothing
                    // selected. SpawnFishItem hides the drop-in/unequip buttons since isMultiple is now false.
                    if (multipleIds.Count == 0)
                    {
                        FishItem.selectedItem = null;
                        SetMultipleChoice();
                        currentPage = 0;
                        SpawnFishItem();
                        UpdatePageLabel();
                        return;
                    }
                }

                if (!isSortByMultiple)
                {
                    multipleFishTankId = FishItem.selectedItem.fishTankId;
                    currentPage = 0;
                    SpawnFishItem();
                    UpdatePageLabel();
                    
                    DelayedSelectAsync(selectedId).Forget();
                }
            }
        }
        else if (dropType == DropType.Landscape && LandscapeItem.selectedItem)
        {
            idFishTank = LandscapeItem.selectedItem.fishTankId;
        }

        bool hasSelection = !isMultiple || multipleIds.Count > 0;
        if (dropInButton) dropInButton.SetActive(hasSelection && idFishTank == -1);
        if (unequipButton) unequipButton.SetActive(hasSelection && idFishTank != -1);

        // Reveal the multiple-select button once a fish is selected (fish tab only); it stays visible
        // while multiple mode is active. Hidden for landscapes and when nothing is selected.
        if (multipleButton)
            multipleButton.SetActive(dropType == DropType.Fish && (isMultiple || FishItem.selectedItem != null));
    }
    
    private async UniTaskVoid DelayedSelectAsync(int selectedId)
    {
        await UniTask.NextFrame();

        var fishItem = GetFishItemById(selectedId);
        if (fishItem) fishItem.SetBorderActive(true);
        isSortByMultiple = true;
    }
}
