using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Utilities;
using Spiro.Localization;

public class FishItem : MonoBehaviour
{
    [SerializeField] private Image topBG;
    [SerializeField] private Image bodyBG;
    [SerializeField] private TextMeshProUGUI idLabel;
    [SerializeField] private Image fishImg;
    [SerializeField] private Image statusImg;
    [SerializeField] private GameObject borderBG;
    [SerializeField] private GameObject redDot;
    [SerializeField] private Sprite greenStatus;
    [SerializeField] private Sprite orangeStatus;

    public static FishItem selectedItem;

    public int id = -1;
    public int fishTankId = -1;
    public Rarity rarity = Rarity.Common;
    public int weightSlot = 1;
    public string fishName = "";
    private bool isAllowMultiple = false;

    private LocalizedText _idLabelLocalized;

    public void Init(int id, int fishTankId, Rarity rarity, int weightSlot, string fishName)
    {
        this.id = id;
        this.fishTankId = fishTankId;
        this.rarity = rarity;
        this.weightSlot = weightSlot;
        this.fishName = fishName;

        if (idLabel)
        {
            if (_idLabelLocalized == null) _idLabelLocalized = idLabel.GetComponent<LocalizedText>();
            if (_idLabelLocalized != null) _idLabelLocalized.SetText("fish_debug_label", RarityHelper.ToDisplayCase(rarity), id);
            else idLabel.text = LocalizationService.Format("fish_debug_label", RarityHelper.ToDisplayCase(rarity), id);
        }
        ChangeStatus(fishTankId);
        SetRarity(rarity);
        LoadFishImage();
    }

    public void OnSelect()
    {
        VibrationHelper.Vibrate();
        if (selectedItem != null && !isAllowMultiple)
        {
            selectedItem.SetBorderActive(false);
        }
        selectedItem = this;
        if (borderBG) SetBorderActive(true);
        
        EventManager.Instance.Emit(EventKey.SelectedFish);
    }

    public static void ClearSelection()
    {
        if (selectedItem)
        {
            selectedItem.SetBorderActive(false);
            selectedItem = null;
        };
    }

    public void SetAllowMultiple(bool allow)
    {
        isAllowMultiple = allow;
    }

    public void SetBorderActive(bool active)
    {
        if (borderBG) borderBG.SetActive(active);
    }

    public void SetRedDot(bool active)
    {
        if (redDot) redDot.SetActive(active);
    }

    public void ChangeStatus(int tankId)
    {
        if (!statusImg) return;
        // var activeTank = MeditationManager.Instance.activeFishTanks.Find(t => t.id == tankId);
        statusImg.sprite = tankId != -1 ? greenStatus : orangeStatus;
    }

    private void SetRarity(Rarity r)
    {
        if (!RarityHelper.RarityColors.TryGetValue(r, out var colors)) return;
        topBG.color = colors.topColor;
        bodyBG.color = colors.bodyColor;
    }

    private void LoadFishImage()
    {
        var renderer = MeditationManager.Instance.GetFishRendererById(id);
        var inputData = new FishInputData
        {
            type = renderer.type,
            fin = renderer.fin,
            tail = renderer.tail,
            animation = renderer.animation,
            rarity = renderer.rarity,
        };

        var sprite = MeditationLoader.Instance.GetFishSprite(inputData);
        if (fishImg && sprite) fishImg.sprite = sprite;
    }
}
