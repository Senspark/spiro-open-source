using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Localization;
using Spiro.Shared;
using Utilities;

/// <summary>
/// Language selection popup.
///
/// Every language option row is instantiated at runtime from <see cref="optionRowTemplate"/>
/// (one per code returned by LocalizationService.GetAvailableLanguages) and its button calls
/// the single <see cref="SetLanguage"/> function — it only stores the pending choice and
/// refreshes the highlight, it does NOT switch the active language. <see cref="Apply"/> commits
/// the pending choice via LocalizationService.SetLanguage and closes the popup; <see cref="Close"/>
/// closes the popup without committing. Both are wired manually to their buttons in the Editor
/// (no inspector fields for the buttons themselves).
///
/// Each row's label always renders that language's own name in its own script (see
/// LanguageDisplayNames), independent of whichever language is currently active — so its font is
/// resolved per-row via LocalizationService.LoadFontForLanguage(code), not the shared "current
/// language" font a LocalizedText would apply.
///
/// The <c>Check</c> child marks whichever row's language currently equals
/// LocalizationService.CurrentLanguage — the actually-applied language, not whatever the user is
/// tapping around. It only ever moves once <see cref="Apply"/> actually changes CurrentLanguage.
///
/// The row's own background <see cref="Image"/> (the row root's Image component, cached as
/// OptionRow.RowImage) is what shows the pending selection instead: the row the user tapped this
/// session (tracked by <see cref="_hasUserSelected"/>, separate from <see cref="_pendingLanguage"/>
/// itself so Apply-with-no-tap can still re-commit the language the popup opened with as a no-op),
/// if different from the currently-applied language, shows <see cref="selectedRowSprite"/>. Every
/// other row — including the applied one, whose state is carried by <c>Check</c> instead — shows
/// <see cref="pendingRowSprite"/> as its resting background (falling back to its original
/// design-time sprite, OptionRow.DefaultRowSprite, if unassigned).
/// </summary>
public class LanguagePopupController : MonoBehaviour
{
    [Header("Options list")]
    public Transform optionsContainer;   // parent (ScrollRect content) that receives instantiated rows
    public GameObject optionRowTemplate; // inactive template row: Image bg + Button + Label (TMP) + Check (Image)

    [Header("Row background sprites")]
    public Sprite pendingRowSprite;  // resting row background — every row that isn't the one just tapped
    public Sprite selectedRowSprite; // row background for the row the user just tapped, before Apply

    private static readonly Dictionary<string, string> LanguageDisplayNames = new()
    {
        { "en", "English" },
        { "vi", "Tiếng Việt" },
        { "zh", "中文" },
        { "ja", "日本語" },
        { "ko", "한국어" },
        { "de", "Deutsch" },
        { "fr", "Français" },
        { "es", "Español" },
        { "pt", "Português" },
        { "ru", "Русский" },
        { "tr", "Türkçe" },
        { "hi", "हिन्दी" },
    };

    private readonly List<OptionRow> _rows = new();
    private string _pendingLanguage;
    private bool _hasUserSelected; // becomes true once the user taps a row this session — gates the pending row background
    private bool _built;
    public bool IsBuilt => _built;

    private void Awake()
    {
        if (optionRowTemplate != null) optionRowTemplate.SetActive(false);
        gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        if (!_built) return;
        _pendingLanguage = LocalizationService.CurrentLanguage;
        _hasUserSelected = false; // no pending row background until the user taps one
        RefreshHighlight();
    }

    public async UniTask EnsureBuiltAsync()
    {
        if (_built || optionRowTemplate == null || optionsContainer == null) return;
        _built = true;

        var loadedFonts = new HashSet<TMP_FontAsset>();
        foreach (var code in LocalizationService.GetAvailableLanguages())
        {
            var rowGO = Instantiate(optionRowTemplate, optionsContainer);
            rowGO.SetActive(true);
            rowGO.name = $"Option_{code}";

            var row = new OptionRow
            {
                Code  = code,
                Label = rowGO.GetComponentInChildren<TMP_Text>(true),
                Check = rowGO.transform.Find("Check")?.gameObject,
                RowImage = rowGO.GetComponent<Image>(),
            };
            if (row.RowImage != null) row.DefaultRowSprite = row.RowImage.sprite;

            if (row.Label != null)
            {
                row.Label.text = LanguageDisplayNames.TryGetValue(code, out var name) ? name : code.ToUpperInvariant();

                // Each row shows this language's own name in its own script regardless of which
                // language is currently active, so its font is resolved per-row rather than left to
                // whatever font the currently-active language would apply (e.g. an English-active UI
                // must still render "中文"/"日本語" correctly in this list).
                var font = LocalizationService.LoadFontForLanguage(code);
                if (font != null)
                {
                    row.Label.font = font;
                    if (loadedFonts.Add(font))
                        await UniTask.Yield();
                }
            }

            var button = rowGO.GetComponent<Button>();
            if (button != null)
            {
                var capturedCode = code;
                button.onClick.AddListener(() => SetLanguage(capturedCode));
            }

            _rows.Add(row);
        }
    }

    /// <summary>
    /// Called by every language option button. Only stores the pending selection and
    /// refreshes the highlight (Check + row background) — the active language is not changed
    /// until <see cref="Apply"/> is pressed.
    /// </summary>
    public void SetLanguage(string languageCode)
    {
        if (string.IsNullOrEmpty(languageCode)) return;
        VibrationHelper.Vibrate();
        _pendingLanguage = languageCode;
        _hasUserSelected = true;
        RefreshHighlight();
    }

    /// <summary>
    /// Apply button handler — wired manually in the Editor (no inspector field). Commits the
    /// pending language and closes the popup.
    /// </summary>
    public void Apply()
    {
        VibrationHelper.Vibrate();
        if (!string.IsNullOrEmpty(_pendingLanguage))
            LocalizationService.SetLanguage(_pendingLanguage);
        _hasUserSelected = false; // committed — the applied row is now tracked via CurrentLanguage, not a tap
        RefreshHighlight();
        PopupManager.Instance?.HideLanguagePopup();
    }

    /// <summary>
    /// Close button handler — wired manually in the Editor. Closes the popup without committing
    /// the pending language selection.
    /// </summary>
    public void Close()
    {
        VibrationHelper.Vibrate();
        PopupManager.Instance?.HideLanguagePopup();
    }

    private void RefreshHighlight()
    {
        foreach (var row in _rows)
        {
            var isCurrent = row.Code == LocalizationService.CurrentLanguage;
            var isSelectedByUser = _hasUserSelected && row.Code == _pendingLanguage;

            // Check marks the actually-applied language, not whatever is being tapped around.
            if (row.Check != null) row.Check.SetActive(isCurrent);

            if (row.RowImage == null) continue;

            // The tapped-but-not-applied row gets selectedRowSprite; every other row (including the
            // applied one, whose state is carried by Check) rests on pendingRowSprite. A tap on the
            // already-current row is not a pending change, so it stays on the resting background too.
            if (isSelectedByUser && selectedRowSprite != null)
                row.RowImage.sprite = selectedRowSprite;
            else if (pendingRowSprite != null)
                row.RowImage.sprite = pendingRowSprite;
            else
                row.RowImage.sprite = row.DefaultRowSprite;
        }
    }

    private class OptionRow
    {
        public string Code;
        public TMP_Text Label;
        public GameObject Check;
        public Image RowImage;
        public Sprite DefaultRowSprite;
    }
}
