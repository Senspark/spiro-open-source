using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Localization;

namespace Spiro.Shop
{
    public class SummaryItemCard : MonoBehaviour
    {
        [SerializeField] private SpineConfig config;
        
        [Header("Item Card Panel")]
        [SerializeField] private Image    cardBG;
        [SerializeField] private Image    headerBG;
        [SerializeField] private TMP_Text displayNameText;
        [SerializeField] private Image    itemIcon;
        [SerializeField] private Image    creatureIcon;
        
        [Header("FishTank Stats Panel")]
        [SerializeField] private FishTankIconConfig fishTankIconConfig;
        [SerializeField] private GameObject fishTankStatsPanel;
        [SerializeField] private TMP_Text   ftStat1Value;   // "Capacity"
        [SerializeField] private TMP_Text   ftStat2Value;   // "Decor Slot"
        
        [Header("Fish Stats Panel")]
        [SerializeField] private GameObject fishStatsPanel;
        [SerializeField] private TMP_Text   fStat1Value;   // "Bonus Rate"
        [SerializeField] private TMP_Text   fStat2Value;   // "Decor Weight"
        [SerializeField] private TMP_Text   fStat3Value;   // "Fish Size"
        [SerializeField] private TMP_Text   fStat4Value;   // "Fish Tank"
        
        [Header("Landscape Stats Panel")]
        [SerializeField] private GameObject landscapeStatsPanel;
        [SerializeField] private TMP_Text   lsStat1Value;   // "Bonus Rate"
        [SerializeField] private TMP_Text   lsStat2Value;   // "Decor Weight"
        [SerializeField] private TMP_Text   lsStat3Value;   // "Fish Tank"
        
        [Header("Diamond Stats Panel")]
        [SerializeField] private GameObject diamondStatsPanel;
        [SerializeField] private TMP_Text   dStatValue;   // "Quantity"

        private LocalizedText _displayNameLocalized;
        private LocalizedText _ftStat1ValueLocalized;
        private LocalizedText _ftStat2ValueLocalized;
        private LocalizedText _fStat1ValueLocalized;
        private LocalizedText _fStat2ValueLocalized;
        private LocalizedText _fStat3ValueLocalized;
        private LocalizedText _fStat4ValueLocalized;
        private LocalizedText _lsStat1ValueLocalized;
        private LocalizedText _lsStat2ValueLocalized;
        private LocalizedText _lsStat3ValueLocalized;

        private void Awake()
        {
            _displayNameLocalized = displayNameText != null ? displayNameText.GetComponent<LocalizedText>() : null;
            _ftStat1ValueLocalized = ftStat1Value != null ? ftStat1Value.GetComponent<LocalizedText>() : null;
            _ftStat2ValueLocalized = ftStat2Value != null ? ftStat2Value.GetComponent<LocalizedText>() : null;
            _fStat1ValueLocalized = fStat1Value != null ? fStat1Value.GetComponent<LocalizedText>() : null;
            _fStat2ValueLocalized = fStat2Value != null ? fStat2Value.GetComponent<LocalizedText>() : null;
            _fStat3ValueLocalized = fStat3Value != null ? fStat3Value.GetComponent<LocalizedText>() : null;
            _fStat4ValueLocalized = fStat4Value != null ? fStat4Value.GetComponent<LocalizedText>() : null;
            _lsStat1ValueLocalized = lsStat1Value != null ? lsStat1Value.GetComponent<LocalizedText>() : null;
            _lsStat2ValueLocalized = lsStat2Value != null ? lsStat2Value.GetComponent<LocalizedText>() : null;
            _lsStat3ValueLocalized = lsStat3Value != null ? lsStat3Value.GetComponent<LocalizedText>() : null;
        }

        // Routes through the value's LocalizedText (if present) so a raw English literal (e.g.
        // the "None" fallback) gets resolved for the active language, instead of a direct .text
        // write silently overwriting whatever LocalizedText.OnEnable already resolved.
        private static void SetLocalized(TMP_Text target, LocalizedText localized, string text)
        {
            if (localized != null) localized.SetText(text);
            else target.text = LocalizationService.Resolve(text) ?? text;
        }

        public void SetData(ShopItemResult item)
        {
            // ── Colors ───
            if (!RarityHelper.RarityColors.TryGetValue(item.rarity, out var colors)) return;
            headerBG.color = colors.topColor;
            cardBG.color = colors.bodyColor;

            // ── Display name ───
            if (_displayNameLocalized != null) _displayNameLocalized.SetText(item.displayName);
            else displayNameText.text = item.displayName;

            // ── Item icon ───
            if (item.type == ShopItemType.FishTank)
            {
                itemIcon.sprite = fishTankIconConfig.GetSprite(item.rarity);
            }
            else
            {
                itemIcon.sprite = config.GetSprite(item.name);
            }

            // ── Creature icon (landscape only) ───
            var hasCreature = !string.IsNullOrEmpty(item.creatureName);
            creatureIcon.gameObject.SetActive(hasCreature);
            if (hasCreature)
            {
                creatureIcon.sprite = config.GetSprite(item.creatureName);
            }

            // ── Stats ———
            fishTankStatsPanel.SetActive(item.type == ShopItemType.FishTank);
            fishStatsPanel.SetActive(item.type == ShopItemType.Fish);
            landscapeStatsPanel.SetActive(item.type == ShopItemType.Landscape);
            diamondStatsPanel.SetActive(item.type == ShopItemType.Diamond);
            switch (item.type)
            {
                case ShopItemType.FishTank:
                    SetLocalized(ftStat1Value, _ftStat1ValueLocalized, $"{item.firstStat}");
                    SetLocalized(ftStat2Value, _ftStat2ValueLocalized, $"{item.secondStat}");
                    break;
                case ShopItemType.Fish:
                    SetLocalized(fStat1Value, _fStat1ValueLocalized, $"{item.firstStat}%");
                    SetLocalized(fStat2Value, _fStat2ValueLocalized, $"{item.secondStat}");
                    SetLocalized(fStat3Value, _fStat3ValueLocalized, $"{item.fishSize}");
                    SetLocalized(fStat4Value, _fStat4ValueLocalized, item.containId == -1 ? "none" : $"{item.containId}");
                    break;
                case ShopItemType.Landscape:
                    SetLocalized(lsStat1Value, _lsStat1ValueLocalized, $"{item.firstStat}%");
                    SetLocalized(lsStat2Value, _lsStat2ValueLocalized, $"{item.secondStat}");
                    SetLocalized(lsStat3Value, _lsStat3ValueLocalized, item.containId == -1 ? "none" : $"{item.containId}");
                    break;
                case ShopItemType.Diamond:
                    dStatValue.text = $"{item.firstStat}";
                    break;
            }
        }
    }
}
