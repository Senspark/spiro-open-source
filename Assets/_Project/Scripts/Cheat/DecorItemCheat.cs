using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public class DecorItemCheat : MonoBehaviour
{
    [SerializeField] private Toggle toggle1;
    [SerializeField] private Toggle toggle2;
    [SerializeField] private GameObject listFishPage;
    [SerializeField] private GameObject listLandscapePage;
    [SerializeField] private GameObject fishItemPrefab;
    [SerializeField] private GameObject landscapeItemPrefab;
    [SerializeField] private Transform listFishItems;
    [SerializeField] private Transform listLandscapeItems;
    [SerializeField] private GameObject dropInButton;
    [SerializeField] private GameObject dropInButtonAndHide;
    [SerializeField] private RectTransform uiObjectBackground;

    private DropType dropType = DropType.Fish;
    private int currentPage;
    private const int ITEMS_PER_PAGE = 16;
    private int firstItemId = -1;
    private bool isMultiple;
    private bool isSortByMultiple;
    private List<int> multipleIds = new();
    private int multipleFishTankId = -1;

    private bool isSpawnFish;
    private bool isSpawnLandscape;

    private void Awake()
    {
        if (toggle1) toggle1.onValueChanged.AddListener(val => { if (val) OnToggleChanged(toggle1); });
        if (toggle2) toggle2.onValueChanged.AddListener(val => { if (val) OnToggleChanged(toggle2); });

        EventManager.Instance.On(EventKey.SelectedFish, CheckDrop);
        EventManager.Instance.On(EventKey.SelectedLandscape, CheckDrop);
    }

    private void OnDestroy()
    {
        EventManager.Instance.Off(EventKey.SelectedFish, CheckDrop);
        EventManager.Instance.Off(EventKey.SelectedLandscape, CheckDrop);
    }

    private void OnEnable()
    {
        SetBannerStatus();

        currentPage = 0;
        FishItem.ClearSelection();
        LandscapeItem.ClearSelection();

        var savedToggle = MeditationManager.Instance.lastSelectedDecorToggle;

        if (savedToggle == "Fish")
        {
            if (toggle1) toggle1.isOn = true;
            if (toggle2) toggle2.isOn = false;
            if (listFishPage) listFishPage.SetActive(true);
            if (listLandscapePage) listLandscapePage.SetActive(false);
            dropType = DropType.Fish;
        }
        else
        {
            if (toggle1) toggle1.isOn = false;
            if (toggle2) toggle2.isOn = true;
            if (listFishPage) listFishPage.SetActive(false);
            if (listLandscapePage) listLandscapePage.SetActive(true);
            dropType = DropType.Landscape;
        }

        SetMultipleChoice();
        if (dropType == DropType.Fish)
            SpawnFishItem();
        else
            SpawnLandscapeItem();
    }

    private void SetBannerStatus()
    {
        if (!uiObjectBackground) return;
        bool bannerStatus = MeditationManager.Instance.bannerStatus;
        float bannerSize = MeditationManager.Instance.bannerSize;
        // TODO: adjust uiObjectBackground bottom offset based on banner
    }

    private void SetMultipleChoice()
    {
        isMultiple = false;
        multipleIds.Clear();
        isSortByMultiple = false;
    }

    public void SetFirstItemId(int id)
    {
        firstItemId = id;
    }

    private void OnToggleChanged(Toggle toggle)
    {
        currentPage = 0;
        FishItem.ClearSelection();
        LandscapeItem.ClearSelection();

        if (toggle == toggle1)
        {
            if (toggle1) toggle1.isOn = true;
            if (toggle2) toggle2.isOn = false;
            if (listFishPage) listFishPage.SetActive(true);
            if (listLandscapePage) listLandscapePage.SetActive(false);
            dropType = DropType.Fish;
            MeditationManager.Instance.lastSelectedDecorToggle = "Fish";
        }
        else if (toggle == toggle2)
        {
            if (toggle1) toggle1.isOn = false;
            if (toggle2) toggle2.isOn = true;
            if (listFishPage) listFishPage.SetActive(false);
            if (listLandscapePage) listLandscapePage.SetActive(true);
            dropType = DropType.Landscape;
            MeditationManager.Instance.lastSelectedDecorToggle = "Landscape";
        }

        SetMultipleChoice();
        if (dropType == DropType.Fish)
            SpawnFishItem();
        else
            SpawnLandscapeItem();
    }

    public void EmitDropIn(bool hide = false)
    {
        var mgr = MeditationManager.Instance;
        var decorFishTank = mgr.allFishTanks.Find(t => t.id == mgr.decorFishTankId);

        var selected = dropType == DropType.Fish
            ? (MonoBehaviour)FishItemCheat.selectedItem
            : LandscapeItemCheat.selectedItem;
        if (!selected) return;

        var selectFishItem = dropType == DropType.Fish ? FishItemCheat.selectedItem : null;
        var selectLandscapeItem = dropType == DropType.Landscape ? LandscapeItemCheat.selectedItem : null;
        var dataDropIn = new DropInCheatData()
        {
            fishCheat = selectFishItem,
            landscapeCheat = selectLandscapeItem,
            hide = hide,
            fishTankId = decorFishTank != null ? decorFishTank.id : -1
        };
        EventManager.Instance.Emit(EventKey.DropInCheat, dataDropIn);
    }

    public void EmitDropInAndHide()
    {
        EmitDropIn(true);
    }

    private FishItemCheat GetFishItem(int id)
    {
        foreach (Transform child in listFishItems)
        {
            var fishItem = child.GetComponent<FishItemCheat>();
            if (fishItem && fishItem.id == id)
                return fishItem;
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
        // If items already spawned, just set parent node active
        if (isSpawnFish)
        {
            listFishItems.gameObject.SetActive(true);
            return;
        }
        isSpawnFish = true;

        // Clear any existing items
        foreach (Transform child in listFishItems)
            Destroy(child.gameObject);

        // Get all cheat fishes sorted by rarity (descending)
        var listFishSpawn = MeditationManager.Instance.cheatFishes
            .OrderByDescending(f => RarityHelper.GetNumber(f.rarity))
            .ToList();

        // Spawn ALL items (no pagination)
        foreach (var fish in listFishSpawn)
        {
            var item = Instantiate(fishItemPrefab, listFishItems);
            fish.renderer.rarity = RarityHelper.GetNumber(fish.rarity);

            var fishComp = item.GetComponent<FishItemCheat>();
            if (fishComp)
            {
                fishComp.InitForCheat(
                    fish.id,
                    fish.fishTankId,
                    fish.rarity,
                    (int)fish.weight,
                    fish.name,
                    fish.renderer
                );
            }
        }

        // Force layout rebuild next frame
        Canvas.ForceUpdateCanvases();
    }

    private void SpawnLandscapeItem()
    {
        // If items already spawned, just set parent node active
        if (isSpawnLandscape)
        {
            listLandscapeItems.gameObject.SetActive(true);
            return;
        }
        isSpawnLandscape = true;

        // Clear any existing items
        foreach (Transform child in listLandscapeItems)
            Destroy(child.gameObject);

        // Get all cheat landscapes sorted by rarity (descending)
        var listLandscapeSpawn = MeditationManager.Instance.cheatLandscapes
            .OrderByDescending(l => RarityHelper.GetNumber(l.rarity))
            .ToList();

        // Spawn ALL items (no pagination)
        foreach (var landscape in listLandscapeSpawn)
        {
            var item = Instantiate(landscapeItemPrefab, listLandscapeItems);

            var comp = item.GetComponent<LandscapeItemCheat>();
            if (comp)
            {
                string creatureName = landscape.creature != null ? landscape.creature.name : "";
                comp.InitForCheat(
                    landscape.id,
                    landscape.fishTankId,
                    landscape.rarity,
                    (int)landscape.weight,
                    landscape.name,
                    creatureName
                );
            }
        }

        // Force layout rebuild next frame
        Canvas.ForceUpdateCanvases();
    }

    private void CheckDrop()
    {
        int idFishTank = -1;

        if (dropType == DropType.Fish && FishItemCheat.selectedItem)
            idFishTank = FishItemCheat.selectedItem.fishTankId;
        else if (dropType == DropType.Landscape && LandscapeItemCheat.selectedItem)
            idFishTank = LandscapeItemCheat.selectedItem.fishTankId;

        if (dropInButton) dropInButton.SetActive(idFishTank == -1);
        if (dropInButtonAndHide) dropInButtonAndHide.SetActive(idFishTank == -1);
    }
}
