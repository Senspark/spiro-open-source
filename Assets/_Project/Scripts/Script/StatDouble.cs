using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Localization;

public class StatDouble : MonoBehaviour
{
    [SerializeField] private TMP_Text   stat1Label;
    [SerializeField] private Image      stat1Icon;
    [SerializeField] private TMP_Text   stat1Value;
    [SerializeField] private TMP_Text   stat2Label;
    [SerializeField] private Image      stat2Icon;
    [SerializeField] private TMP_Text   stat2Value;
    [SerializeField] private GameObject stat2Obj;

    private LocalizedText _stat1LabelLocalized;
    private LocalizedText _stat1ValueLocalized;
    private LocalizedText _stat2LabelLocalized;
    private LocalizedText _stat2ValueLocalized;

    private void Awake()
    {
        _stat1LabelLocalized = stat1Label != null ? stat1Label.GetComponent<LocalizedText>() : null;
        _stat1ValueLocalized = stat1Value != null ? stat1Value.GetComponent<LocalizedText>() : null;
        _stat2LabelLocalized = stat2Label != null ? stat2Label.GetComponent<LocalizedText>() : null;
        _stat2ValueLocalized = stat2Value != null ? stat2Value.GetComponent<LocalizedText>() : null;
    }

    public void SetStat(
        string _stat1Label, Sprite _stat1Icon, string _stat1Value
        )
    {
        SetLocalized(stat1Label, _stat1LabelLocalized, _stat1Label);
        stat1Icon.gameObject.SetActive(_stat1Icon != null && _stat1Label != "Fish Tank");
        if (_stat1Icon != null) stat1Icon.sprite = _stat1Icon;
        SetLocalized(stat1Value, _stat1ValueLocalized, _stat1Value);

        stat2Obj.SetActive(false);
    }

    public void SetStat(
        string _stat1Label, Sprite _stat1Icon, string _stat1Value,
        string _stat2Label, Sprite _stat2Icon, string _stat2Value
        )
    {
        SetLocalized(stat1Label, _stat1LabelLocalized, _stat1Label);
        stat1Icon.gameObject.SetActive(_stat1Icon != null && _stat1Label != "Fish Tank");
        if (_stat1Icon != null) stat1Icon.sprite = _stat1Icon;
        SetLocalized(stat1Value, _stat1ValueLocalized, _stat1Value);

        stat2Obj.SetActive(true);

        SetLocalized(stat2Label, _stat2LabelLocalized, _stat2Label);
        stat2Icon.gameObject.SetActive(_stat2Icon != null && _stat2Label != "Fish Tank");
        if (_stat2Icon != null) stat2Icon.sprite = _stat2Icon;
        SetLocalized(stat2Value, _stat2ValueLocalized, _stat2Value);
    }

    // Routes through the target's LocalizedText (if present) so a raw English literal (a
    // Helpers.GetStatXLabel label, or a value like "None") gets resolved for the active language,
    // instead of a direct .text write silently overwriting whatever LocalizedText.OnEnable
    // already resolved.
    private static void SetLocalized(TMP_Text target, LocalizedText localized, string text)
    {
        if (localized != null) localized.SetText(text);
        else target.text = LocalizationService.Resolve(text) ?? text;
    }
}
