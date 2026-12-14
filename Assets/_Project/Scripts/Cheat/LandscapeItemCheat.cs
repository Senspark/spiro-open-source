using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class LandscapeItemCheat : MonoBehaviour
{
    [SerializeField] private Image topBG;
    [SerializeField] private Image bodyBG;
    [SerializeField] private TextMeshProUGUI idLabel;
    [SerializeField] private Image landscapeImg;
    [SerializeField] private Image creatureImg;
    [SerializeField] private GameObject borderBG;

    public static LandscapeItemCheat selectedItem;

    public int id = -1;
    public int fishTankId = -1;
    public Rarity rarity = Rarity.Common;
    public int weightSlot = 1;
    public string landscapeName = "";
    public string creatureName = "";

    private void Awake()
    {
        // Initialize creature image as inactive
        if (creatureImg) creatureImg.gameObject.SetActive(false);
    }

    public void InitForCheat(int id, int fishTankId, Rarity rarity, int weightSlot, string landscapeName, string creatureName = "")
    {
        this.id = id;
        this.fishTankId = fishTankId;
        this.rarity = rarity;
        this.weightSlot = weightSlot;
        this.landscapeName = landscapeName;
        this.creatureName = creatureName;

        if (idLabel) idLabel.text = landscapeName;
        SetRarity(rarity);
        LoadLandscapeSprite(landscapeName);

        if (!string.IsNullOrEmpty(creatureName))
            LoadCreatureSprite(creatureName);
    }

    private void SetRarity(Rarity r)
    {
        if (!RarityHelper.RarityColors.TryGetValue(r, out var colors)) return;
        topBG.color = colors.topColor;
        bodyBG.color = colors.bodyColor;
    }

    private void LoadLandscapeSprite(string name)
    {
        int rarityNumber = RarityHelper.GetNumber(rarity);
        var sprite = MeditationLoader.Instance.GetLandscapeSprite(name, rarityNumber);
        if (landscapeImg && sprite)
        {
            landscapeImg.sprite = sprite;
            landscapeImg.gameObject.SetActive(true);
        }
    }

    private void LoadCreatureSprite(string name)
    {
        var sprite = MeditationLoader.Instance.GetCreatureSprite(name);
        if (creatureImg && sprite)
        {
            creatureImg.sprite = sprite;
            creatureImg.gameObject.SetActive(true);
        }
        else if (creatureImg)
        {
            creatureImg.gameObject.SetActive(false);
        }
    }

    public void OnSelect()
    {
        if (selectedItem)
        {
            if (selectedItem.borderBG) selectedItem.borderBG.SetActive(false);
        }

        if (borderBG) borderBG.SetActive(true);
        selectedItem = this;
        EventManager.Instance.Emit(EventKey.SelectedLandscape);
    }

    public static void ClearSelection()
    {
        if (selectedItem)
        {
            if (selectedItem.borderBG) selectedItem.borderBG.SetActive(false);
            selectedItem = null;
        }
    }
}
