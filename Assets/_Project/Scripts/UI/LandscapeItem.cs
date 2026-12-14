using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Utilities;
using Spiro.Localization;

public class LandscapeItem : MonoBehaviour
{
    [SerializeField] private Image topBG;
    [SerializeField] private Image bodyBG;
    [SerializeField] private TextMeshProUGUI idLabel;
    [SerializeField] private Image landscapeImg;
    [SerializeField] private Image creatureImg;
    [SerializeField] private Image statusImg;
    [SerializeField] private GameObject borderBG;
    [SerializeField] private GameObject redDot;
    [SerializeField] private Sprite greenStatus;
    [SerializeField] private Sprite orangeStatus;

    public static LandscapeItem selectedItem;

    public int id = -1;
    public int fishTankId = -1;
    public Rarity rarity = Rarity.Common;
    public int weightSlot = 1;
    public string landscapeName = "";
    public string creatureName = "";

    private LocalizedText _idLabelLocalized;

    public void Init(int id, int fishTankId, Rarity rarity, int weightSlot, string landscapeName, string creatureName = "")
    {
        this.id = id;
        this.fishTankId = fishTankId;
        this.rarity = rarity;
        this.weightSlot = weightSlot;
        this.landscapeName = landscapeName;
        this.creatureName = creatureName;

        if (idLabel)
        {
            if (_idLabelLocalized == null) _idLabelLocalized = idLabel.GetComponent<LocalizedText>();
            if (_idLabelLocalized != null) _idLabelLocalized.SetText("landscape_debug_label", RarityHelper.ToDisplayCase(rarity), id);
            else idLabel.text = LocalizationService.Format("landscape_debug_label", RarityHelper.ToDisplayCase(rarity), id);
        }
        ChangeStatus(fishTankId);
        SetRarity(rarity);
        LoadLandscapeImage();
    }

    public void OnSelect()
    {
        VibrationHelper.Vibrate();
        if (selectedItem) selectedItem.Deselect();
        selectedItem = this;
        if (borderBG) borderBG.SetActive(true);
        EventManager.Instance.Emit(EventKey.SelectedLandscape);
    }

    public void Deselect()
    {
        selectedItem = null;
        if (borderBG) borderBG.SetActive(false);
    }

    public void SetRedDot(bool active)
    {
        if (redDot) redDot.SetActive(active);
    }

    public static void ClearSelection()
    {
        if (selectedItem) selectedItem.Deselect();
        selectedItem = null;
    }

    private void ChangeStatus(int tankId)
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

    private void LoadLandscapeImage()
    {
        int rarityNum = RarityHelper.GetNumber(rarity);
        var sprite = MeditationLoader.Instance.GetLandscapeSprite(landscapeName, rarityNum);
        if (landscapeImg && sprite) landscapeImg.sprite = sprite;

        if (!string.IsNullOrEmpty(creatureName) && creatureImg)
        {
            var creatureSprite = MeditationLoader.Instance.GetCreatureSprite(creatureName);
            if (creatureSprite)
            {
                creatureImg.sprite = creatureSprite;
                creatureImg.gameObject.SetActive(true);
            }
        }
        else
        {
            creatureImg.gameObject.SetActive(false);
        }
    }
}
