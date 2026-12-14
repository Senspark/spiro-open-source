using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class FishItemCheat : MonoBehaviour
{
    [SerializeField] private Image topBG;
    [SerializeField] private Image bodyBG;
    [SerializeField] private TextMeshProUGUI idLabel;
    [SerializeField] private Image fishImg;
    [SerializeField] private GameObject borderBG;

    public static FishItemCheat selectedItem;

    public int id = -1;
    public int fishTankId = -1;
    public Rarity rarity = Rarity.Common;
    public int weightSlot = 1;
    public string fishName = "";
    private bool isAllowMultiple;
    public FishRendererData fishRenderer;

    public void InitForCheat(int id, int fishTankId, Rarity rarity, int weightSlot, string fishName, FishRendererData renderer)
    {
        this.id = id;
        this.fishTankId = fishTankId;
        this.fishName = fishName;
        this.rarity = rarity;
        this.weightSlot = weightSlot;
        this.fishRenderer = renderer;

        if (idLabel) idLabel.text = fishName;
        SetRarity(rarity);
        LoadFishSprite(renderer);
    }

    private void SetRarity(Rarity r)
    {
        if (!RarityHelper.RarityColors.TryGetValue(r, out var colors)) return;
        topBG.color = colors.topColor;
        bodyBG.color = colors.bodyColor;
    }

    private void LoadFishSprite(FishRendererData renderer)
    {
        var inputData = new FishInputData
        {
            type = renderer.type,
            fin = renderer.fin,
            tail = renderer.tail,
            animation = renderer.animation,
            rarity = renderer.rarity
        };

        var sprite = MeditationLoader.Instance.GetFishSprite(inputData);
        if (fishImg && sprite)
        {
            fishImg.sprite = sprite;
            fishImg.gameObject.SetActive(true);
        }
    }

    public void OnSelect()
    {
        if (selectedItem && !isAllowMultiple)
        {
            if (selectedItem.borderBG) selectedItem.borderBG.SetActive(false);
        }

        if (borderBG) borderBG.SetActive(true);
        selectedItem = this;
        EventManager.Instance.Emit(EventKey.SelectedFish);
    }
}
