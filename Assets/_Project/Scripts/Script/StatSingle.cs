using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Localization;

public class StatSingle : MonoBehaviour
{
    [SerializeField] private TMP_Text   stat1Label;
    [SerializeField] private Image      stat1Icon;
    [SerializeField] private TMP_Text   stat1Value;

    private LocalizedText _stat1LabelLocalized;
    private LocalizedText _stat1ValueLocalized;

    private void Awake()
    {
        _stat1LabelLocalized = stat1Label != null ? stat1Label.GetComponent<LocalizedText>() : null;
        _stat1ValueLocalized = stat1Value != null ? stat1Value.GetComponent<LocalizedText>() : null;
    }

    public void SetStat(string statLabel, Sprite statIcon, string statValue)
    {
        if (_stat1LabelLocalized != null) _stat1LabelLocalized.SetText(statLabel);
        else stat1Label.text = LocalizationService.Resolve(statLabel) ?? statLabel;
        stat1Icon.gameObject.SetActive(statIcon != null);
        if (statIcon != null) stat1Icon.sprite = statIcon;
        if (_stat1ValueLocalized != null) _stat1ValueLocalized.SetText(statValue);
        else stat1Value.text = LocalizationService.Resolve(statValue) ?? statValue;
    }
}
