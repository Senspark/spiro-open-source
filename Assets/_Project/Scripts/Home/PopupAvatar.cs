using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Shared;
using Spiro.Shop;
using Spiro.Localization;
using Utilities;

public enum Part
{
    Body, 
    Emotion, 
    HairStyle, 
    Glasses, 
    Beard, 
    Hat,
    Background,
    Eye,
}

namespace Spiro.Home
{
    public class PopupAvatar : MonoBehaviour
    {
        // ── Inspector fields ───────────────────────────────────────────────────
        
        [SerializeField] private Button closeButton;
        [SerializeField] private Button editNameButton;
        [Tooltip("Optional: a Button on the name TMP itself so tapping the name also opens the change-name popup.")]
        [SerializeField] private Button nameButton;
        [SerializeField] private AvatarConfig config;
        [SerializeField] private RectTransform frame;
        [SerializeField] private RectTransform buttonEdit;
        [Tooltip("Horizontal gap (in name-text local units) between the end of the name and the near edge of the edit button.")]
        [SerializeField] private float editButtonGap = 24f;
        
        [Header("Live-preview renderer inside the popup")]
        [SerializeField] private AvatarRenderer avatarRenderer;

        [Header("Part tabs — 7 in order: Body, Emotion, HairStyle, Glasses, Beard, Hat, Background")]
        [SerializeField] private Transform tabContainer;
        [SerializeField] private PartTabItem partTabItemPrefab;

        [Header("Color section")]
        [SerializeField] private TMP_Text colorLabel;
        [SerializeField] private Transform colorContainer;
        [SerializeField] private GameObject colorSection2;
        [SerializeField] private TMP_Text colorLabel2;
        [SerializeField] private Transform colorContainer2;
        [SerializeField] private PartColorItem partColorItemPrefab;

        [Header("Option section")]
        [SerializeField] private ScrollRect optionScrollRect;
        [SerializeField] private TMP_Text optionLabel;
        [SerializeField] private TMP_Text nameText;
        [SerializeField] private Transform optionContainer;
        [SerializeField] private PartOptionItem partOptionItemPrefab;

        private static readonly Part[] AllParts =
        {
            Part.Body, Part.Emotion, Part.HairStyle, Part.Glasses, Part.Beard, Part.Hat, Part.Background
        };

        // Option-grid dimensions. Most parts use square cells in a 3-column grid; Background options are
        // wide landscape thumbnails, so they use a larger cell in a 2-column grid. Applied at runtime in
        // PopulateOptions since the prefab's GridLayoutGroup only carries the "normal" values.
        private static readonly Vector2 NormalOptionCell     = new Vector2(280f, 280f);
        private const int              NormalOptionColumns   = 3;
        private static readonly Vector2 BackgroundOptionCell = new Vector2(461, 280f);
        private const int              BackgroundOptionColumns = 2;

        private List<PartTabItem> _tabItems = new List<PartTabItem>();
        private Part _curPart = Part.Body;
        
        private List<PartColorItem> _colorItems = new List<PartColorItem>();
        private string _curColor;
        private int _colorCount = -1;

        // Second color section — only the Emotion part shows it, sourced from Part.Eye's config and
        // bound to _current.eyeColor.
        private List<PartColorItem> _colorItems2 = new List<PartColorItem>();
        private string _curColor2;
        private int _colorCount2 = -1;
        
        private List<PartOptionItem> _optionItems = new List<PartOptionItem>();
        private int _curOption;
        
        private UserAvatarData _current;
        private UserAvatarData _original;

        private LocalizedText _colorLabelLocalized;
        private LocalizedText _colorLabel2Localized;
        private LocalizedText _optionLabelLocalized;

        private void Awake()
        {
            closeButton.onClick.AddListener(HandleClose);
            editNameButton.onClick.AddListener(ChangeName);
            // Optional: tapping the name text itself also opens the change-name popup.
            if (nameButton != null) nameButton.onClick.AddListener(ChangeName);
            avatarRenderer.AutoRefreshOnAvatarChanged = false;

            _colorLabelLocalized  = colorLabel  != null ? colorLabel.GetComponent<LocalizedText>()  : null;
            _colorLabel2Localized = colorLabel2 != null ? colorLabel2.GetComponent<LocalizedText>() : null;
            _optionLabelLocalized = optionLabel != null ? optionLabel.GetComponent<LocalizedText>() : null;

            InitPartTab();
        }

        // Section labels double as localization keys: normalize to snake_case (lowercased, spaces →
        // underscores) and route through the LocalizedText component so they get translated.
        private static void SetLocalizedLabel(TMP_Text txt, LocalizedText localized, string text)
        {
            if (txt == null) return;
            var key = (text ?? "").ToLowerInvariant().Replace(" ", "_");
            if (localized != null) localized.SetText(key);
            else txt.text = key;
        }

        private void OnEnable()
        {
            FunnelTrackingService.Instance.SetSceneName("edit_profile_scene");
            _current = AvatarManager.Instance != null
                ? AvatarManager.Instance.GetData()
                : UserAvatarData.Default();
            _original = _current;

            SelectPartTab(Part.Body, false);
            RefreshName();
        }

        private void RefreshName()
        {
            var username = UserService.Instance.GetUserName();
            nameText.text = Helpers.TruncateName(username);
            PositionEditButton();
        }

        // Keep the edit button beside the name: place it just past the name text's rendered right
        // edge, so it follows however long/short the (truncated) name is. Works for any text
        // alignment because it reads the actual rendered bounds rather than assuming a layout.
        private void PositionEditButton()
        {
            if (buttonEdit == null || nameText == null) return;

            nameText.ForceMeshUpdate();
            var bounds = nameText.textBounds;
            var rightEdgeLocalX = bounds.center.x + bounds.extents.x;

            // Offset by the gap plus half the button width so the gap is measured to the button's
            // near edge (assumes the button pivot is centered).
            var localTarget = new Vector3(rightEdgeLocalX + editButtonGap + buttonEdit.rect.width * 0.5f, 0f, 0f);
            var worldTarget = nameText.rectTransform.TransformPoint(localTarget);

            // Only move horizontally — keep the button's designed vertical position.
            var pos = buttonEdit.position;
            pos.x = worldTarget.x;
            buttonEdit.position = pos;
        }

        // ── Button handlers ──

        private void HandleClose()
        {
            VibrationHelper.Vibrate();
            LogAvatarChangeIfAny();
            AvatarManager.Instance?.SetData(_current);
            if (GameNavigationService.Instance != null)
                GameNavigationService.Instance.GoBackInStack("ProfileScene");
            else
                LogManager.LogWarning("[PopupAvatar] GameNavigationService.Instance is null – cannot GoBackInStack.");
        }

        // Fires change_avatar only when the user actually edited something this session — compares
        // the live-edited copy against the snapshot taken at OnEnable (before any edits).
        private void LogAvatarChangeIfAny()
        {
            var changed = new List<string>();
            if (_current.body != _original.body) changed.Add("body");
            if (_current.emotion != _original.emotion) changed.Add("emotion");
            if (_current.hair != _original.hair) changed.Add("hair");
            if (_current.glasses != _original.glasses) changed.Add("glasses");
            if (_current.beard != _original.beard) changed.Add("beard");
            if (_current.hat != _original.hat) changed.Add("hat");
            if (_current.background != _original.background) changed.Add("background");
            if (_current.clothesColor != _original.clothesColor) changed.Add("body_color");
            if (_current.skinColor != _original.skinColor) changed.Add("emotion_color");
            if (_current.hairColor != _original.hairColor) changed.Add("hair_color");
            if (_current.glassesColor != _original.glassesColor) changed.Add("glasses_color");
            if (_current.beardColor != _original.beardColor) changed.Add("beard_color");
            if (_current.hatColor != _original.hatColor) changed.Add("hat_color");
            if (_current.backgroundColor != _original.backgroundColor) changed.Add("background_color");

            if (changed.Count == 0) return;

            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ChangeAvatar, new Dictionary<string, object>
            {
                { "changed_parts", string.Join(",", changed) }
            });
        }

        private void ChangeName()
        {
            FunnelTrackingService.Instance.SetFeatureName("edit_name");
            VibrationHelper.Vibrate();
            PopupManager.Instance?.ShowChangeUsername(RefreshName, this);
        }
        
        // ── Part Tab selection ──

        private void InitPartTab()
        {
            _tabItems.Clear();
            foreach (Transform child in tabContainer)
                Destroy(child.gameObject);

            foreach (var part in AllParts)
            {
                var obj = Instantiate(partTabItemPrefab, tabContainer);
                var partTabItem = obj.GetComponent<PartTabItem>();
                partTabItem.Init(part);
                partTabItem.OnSelectPart = (selectedPart) =>
                {
                    SelectPartTab(selectedPart);
                };
                _tabItems.Add(partTabItem);
            }
        }
        
        private string GetPartName()
        {
            switch (_curPart)
            {
                case Part.Background:
                    return "background";
                case Part.Body:
                    return "clothing";
                case Part.Emotion:
                    return "skin";
                case Part.HairStyle:
                    return "hair";
                case Part.Glasses:
                    return "glasses";
                case Part.Beard:
                    return  "beard";
                case Part.Hat:
                    return "hat";
                default:
                    return "";
            }
        }

        public void SetFeatureName()
        {
            FunnelTrackingService.Instance.SetFeatureName("edit_profile");
        }
        
        private void SelectPartTab(Part part, bool vibrate = true)
        {
            SetFeatureName();
            if (vibrate) VibrationHelper.Vibrate();
            // Part
            _curPart = part;
            for (var i = 0; i < AllParts.Length && i < _tabItems.Count; i++)
                _tabItems[i].SetSelected(part);
                
            // Color
            var colorName = config.GetColorSection(part);
            SetLocalizedLabel(colorLabel, _colorLabelLocalized, colorName);
            PopulateColors(part);

            // Second color section — only Emotion has one (the Eye color), sourced from Part.Eye.
            var hasSecondColor = part == Part.Emotion;
            if (colorSection2 != null) colorSection2.SetActive(hasSecondColor);
            if (hasSecondColor)
            {
                var colorName2 = config.GetColorSection(Part.Eye);
                SetLocalizedLabel(colorLabel2, _colorLabel2Localized, colorName2);
                PopulateColors2();
            }

            // Option — Background has no options (color only), so hide the option scroll rect.
            var options = config.GetOptions(part);
            var hasOptions = options != null && options.Length > 0;
            optionContainer.gameObject.SetActive(hasOptions);
            optionLabel.gameObject.SetActive(hasOptions);
            if (hasOptions)
            {
                var optionName = config.GetOptionSection(part);
                SetLocalizedLabel(optionLabel, _optionLabelLocalized, optionName);
                PopulateOptions(part);
            }

            RefreshAvatarPreview();
        }

        private void RefreshAvatarPreview()
        {
            avatarRenderer?.SetAvatarData(_current);
        }

        private void PopulateColors(Part part)
        {
            _colorItems.Clear();
            foreach (Transform child in colorContainer)
                Destroy(child.gameObject);

            var colors = config.GetColors(part);
            if (colors == null || colors.Length == 0) return;

            _curColor = GetSelectedColor(part);
            foreach (var hex in colors)
            {
                var obj = Instantiate(partColorItemPrefab, colorContainer);
                var colorItem = obj.GetComponent<PartColorItem>();
                colorItem.Init(hex);
                colorItem.OnSelectColor = (selectedHex) =>
                {
                    SetSelectedColor(selectedHex);
                    // Picking a solid background color means "no background image" — snap the equipped
                    // background back to the default (index 0) so the color shows through cleanly.
                    if (part == Part.Background)
                        SetSelectedOption(0);
                    RefreshAvatarPreview();
                };
                _colorItems.Add(colorItem);
            }

            if (_colorCount < 0) _colorCount = _colorItems.Count;

            if (_colorItems.Count != _colorCount)
            {
                StartCoroutine(WaitForRebuildLayout());
                _colorCount = _colorItems.Count;
            }
            SetSelectedColor(_curColor);
        }
        
        private IEnumerator WaitForRebuildLayout()
        {
            yield return null; // Wait for one frame to ensure layout is rebuilt
            LayoutRebuilder.ForceRebuildLayoutImmediate(frame);
        }

        // Same flow as PopulateColors, but hard-wired to Part.Eye's colors and bound to eyeColor.
        // Only invoked for the Emotion part (see SelectPartTab).
        private void PopulateColors2()
        {
            _colorItems2.Clear();
            foreach (Transform child in colorContainer2)
                Destroy(child.gameObject);

            var colors = config.GetColors(Part.Eye);
            if (colors == null || colors.Length == 0) return;

            _curColor2 = _current.eyeColor;
            foreach (var hex in colors)
            {
                var obj = Instantiate(partColorItemPrefab, colorContainer2);
                var colorItem = obj.GetComponent<PartColorItem>();
                colorItem.Init(hex);
                colorItem.OnSelectColor = (selectedHex) =>
                {
                    SetSelectedColor2(selectedHex);
                    RefreshAvatarPreview();
                };
                _colorItems2.Add(colorItem);
            }

            if (_colorCount2 < 0) _colorCount2 = _colorItems2.Count;

            if (_colorItems2.Count != _colorCount2)
            {
                StartCoroutine(WaitForRebuildLayout());
                _colorCount2 = _colorItems2.Count;
            }
            SetSelectedColor2(_curColor2);
        }

        private void SetSelectedColor2(string hex)
        {
            _curColor2 = hex;
            _current.eyeColor = hex;
            foreach (var item in _colorItems2)
            {
                item.EnableBorder(_curColor2);
            }
        }

        private void PopulateOptions(Part part)
        {
            _optionItems.Clear();
            foreach (Transform child in optionContainer)
                Destroy(child.gameObject);

            var options = config.GetOptions(part);
            if (options == null || options.Length == 0) return;

            ApplyOptionGridLayout(part);

            // Emotion options are shown with the matching Eye sprite overlaid on top (image2) so the
            // preview cell reads as a full face. Other parts have no extras.
            var extras = part == Part.Emotion ? config.GetOptions(Part.Eye) : null;

            _curOption = GetSelectedOption(part);
            for (var i = 0; i < options.Length; i++)
            {
                var obj = Instantiate(partOptionItemPrefab, optionContainer);
                var optionItem = obj.GetComponent<PartOptionItem>();
                // A premium (HasBenefit) user has every option unlocked, so lock nothing regardless of
                // the config's free list. Otherwise, options not listed in the part's freeIds are
                // premium-locked: show the locked icon and route taps to the Subscription popup instead
                // of selecting the option.
                var locked = !SubscriptionService.HasBenefit() && !config.IsFreeOption(part, i);
                var extra = extras != null && i < extras.Length ? extras[i] : null;
                optionItem.Init(i, options[i], GetOptionColor(i), locked, extra);
                optionItem.OnSelectOption = (selectedOption) =>
                {
                    SetSelectedOption(selectedOption);
                    RefreshAvatarPreview();
                };
                optionItem.OnLockedSelect = () =>
                {
                    PopupManager.Instance?.ShowSubscription("avatar_premium_feature");
                };
                _optionItems.Add(optionItem);
            }
            optionScrollRect.verticalNormalizedPosition = 1f;
            SetSelectedOption(_curOption);
        }

        // Switch the option grid between the normal square 3-column layout and the wide 2-column layout
        // used for Background thumbnails. Values are reapplied every time so leaving the Background tab
        // restores the normal grid (the prefab only stores one set of values).
        private void ApplyOptionGridLayout(Part part)
        {
            var grid = optionContainer.GetComponent<GridLayoutGroup>();
            if (grid == null) return;

            var isBackground = part == Part.Background;
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = isBackground ? BackgroundOptionColumns : NormalOptionColumns;
            grid.cellSize = isBackground ? BackgroundOptionCell : NormalOptionCell;
        }

        private string GetSelectedColor(Part part)
        {
            switch (part)
            {
                case Part.Body:      return _current.clothesColor;
                case Part.Emotion:   return _current.skinColor;
                case Part.HairStyle: return _current.hairColor;
                case Part.Glasses:   return _current.glassesColor;
                case Part.Beard:     return _current.beardColor;
                case Part.Hat:       return _current.hatColor;
                case Part.Background: return _current.backgroundColor;
                default:             return "";
            }
        }

        private void SetSelectedColor(string hex)
        {
            _curColor = hex;
            switch (_curPart)
            {
                case Part.Body:      _current.clothesColor = hex; break;
                case Part.Emotion:   _current.skinColor    = hex; break;
                case Part.HairStyle: _current.hairColor    = hex; break;
                case Part.Glasses:   _current.glassesColor = hex; break;
                case Part.Beard:     _current.beardColor   = hex; break;
                case Part.Hat:       _current.hatColor     = hex; break;
                case Part.Background: _current.backgroundColor = hex; break;
            }
            foreach (var item in _colorItems)
            {
                item.EnableBorder(_curColor);
            }
            // _optionItems are added in option-index order, so the list index is the option index.
            for (var i = 0; i < _optionItems.Count; i++)
            {
                _optionItems[i].SetColor(GetOptionColor(i));
            }
        }

        // Body, HairStyle, Glasses, Beard and Hat tint every option by the selected color. Background
        // tints only its default option (index 0 — the plain color-fill background), leaving the real
        // background-image thumbnails at their natural color. Emotion is never tinted.
        private string GetOptionColor(int optionIndex)
        {
            switch (_curPart)
            {
                case Part.Body:
                case Part.HairStyle:
                case Part.Glasses:
                case Part.Beard:
                case Part.Hat:
                    return _curColor;
                case Part.Background:
                    return optionIndex == 0 ? _curColor : null;
                default:
                    return null;
            }
        }

        private int GetSelectedOption(Part part)
        {
            switch (part)
            {
                case Part.Body:       return _current.body;
                case Part.Emotion:    return _current.emotion;
                case Part.HairStyle:  return _current.hair;
                case Part.Glasses:    return _current.glasses;
                case Part.Beard:      return _current.beard;
                case Part.Hat:        return _current.hat;
                case Part.Background: return _current.background;
                default:              return 0;
            }
        }

        private void SetSelectedOption(int option)
        {
            _curOption = option;
            switch (_curPart)
            {
                case Part.Body:       _current.body       = option; break;
                case Part.Emotion:    _current.emotion    = option; break;
                case Part.HairStyle:  _current.hair       = option; break;
                case Part.Glasses:    _current.glasses    = option; break;
                case Part.Beard:      _current.beard      = option; break;
                case Part.Hat:        _current.hat        = option; break;
                case Part.Background: _current.background = option; break;
            }
            foreach (var item in _optionItems)
            {
                item.EnableBorder(_curOption);
            }
        }
    }
}
