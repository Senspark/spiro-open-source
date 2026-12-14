using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Localization;
using Spiro.Shared;

namespace Spiro.Cheat
{
    /// <summary>
    /// Controls the Cheat Panel UI.
    ///
    /// Hierarchy (built by CheatPanelBuilder):
    ///
    ///   CheatPanel  [Canvas sortingOrder=200]
    ///   ├─ CheatManager           (component)
    ///   ├─ CheatPanelUI           (component - this)
    ///   ├─ FAB                    [RectTransform / Button]
    ///   └─ PanelOverlay           [RectTransform] (hidden by default)
    ///       ├─ Backdrop           [Image - semi-transparent black]
    ///       └─ Panel              [RectTransform - white card]
    ///           ├─ PanelHeader    [RectTransform]
    ///           │   ├─ TitleText  [TMP_Text]
    ///           │   └─ CloseBtn  [Button]
    ///           ├─ ScrollView     [ScrollRect]
    ///           │   └─ Viewport
    ///           │       └─ Content [VerticalLayoutGroup] ← rows added here
    ///           └─ ToastText      [TMP_Text] (fades out after exec)
    ///
    /// This component wires all buttons, then at Start populates the Content
    /// transform with group headers and command rows sourced from CheatManager.
    /// </summary>
    public class CheatPanelUI : MonoBehaviour
    {
        // ── Inspector refs (assigned by builder) ──────────────────────────────
        public DraggableFAB FABDraggable;   // draggable + tap handler (replaces plain Button)
        public GameObject   PanelOverlay;
        public Button       CloseButton;
        public Transform    ContentParent;   // the ScrollRect Content transform
        public TMP_Text     ToastText;

        // ── Rarity values (mirrors RARITY_OPTIONS in setup.ts) ────────────────
        private static readonly string[] RarityValues =
            { "common", "rare", "super_rare", "epic", "legend", "super_legend" };
        private static readonly string[] RarityLabels =
            { "Common", "Rare", "Sp Rare", "Epic", "Legend", "Sp Legend" };

        // ── Colours ───────────────────────────────────────────────────────────
        private static readonly Color ColHeader    = new Color(0.20f, 0.55f, 0.90f, 1f);
        private static readonly Color ColRow       = new Color(0.17f, 0.18f, 0.23f, 1f);
        private static readonly Color ColInput     = new Color(0.08f, 0.09f, 0.12f, 1f);
        private static readonly Color ColExec      = new Color(0.25f, 0.75f, 0.35f, 1f);
        private static readonly Color ColToggleOn  = new Color(0.20f, 0.70f, 0.30f, 1f);
        private static readonly Color ColToggleOff = new Color(0.70f, 0.25f, 0.25f, 1f);
        private static readonly Color ColText      = Color.white;

        // ── Toast coroutine handle ────────────────────────────────────────────
        private Coroutine _toastCoroutine;

        // ── Toggle rows that can be redrawn from outside a user tap ───────────
        // Populated by CreateCommandRow for each Toggle-type command; keyed by CheatCommand.Id.
        // Repopulated on every BuildCommandRows() call, since the rows themselves are destroyed and
        // recreated then.
        private readonly Dictionary<string, Action<bool>> _toggleVisualSetters = new(StringComparer.Ordinal);

        // ── Display rows that need to be re-sampled each time the panel opens ─
        // Display-type rows (e.g. "Current Server") render cmd.GetValue() once, when the row is
        // built. That build happens exactly once per app session (BuildCommandRows only ever runs
        // from Start()), so without this the label would keep showing whatever it was at boot even
        // after a cheat changes the underlying state (e.g. "Change server"). Populated by
        // CreateCommandRow for each Display-type command; keyed by CheatCommand.Id. Repopulated on
        // every BuildCommandRows() call, since the rows themselves are destroyed and recreated then.
        private readonly Dictionary<string, Action> _displayRefreshers = new(StringComparer.Ordinal);

        // ── Error dialog (built lazily, first time a command reports an error) ─
        private GameObject _dialogOverlay;
        private TMP_Text   _dialogTitle;
        private TMP_Text   _dialogMessage;

        // ── Lifecycle ─────────────────────────────────────────────────────────

        private void Awake()
        {
            if (PanelOverlay != null)
                PanelOverlay.SetActive(false);
        }

        private void Start()
        {
            // Wire FAB tap (DraggableFAB fires OnTap only when the pointer barely moved)
            if (FABDraggable != null)
                FABDraggable.OnTap += OnFABClicked;

            // Wire close button
            if (CloseButton != null)
                CloseButton.onClick.AddListener(HidePanel);

            // Sync FAB visibility
            if (CheatManagerApp.Instance != null)
            {
                UpdateFabVisibility(CheatManagerApp.Instance.FabVisible);
                CheatManagerApp.Instance.OnFabVisibilityChanged += UpdateFabVisibility;
                CheatManagerApp.Instance.OnCommandSuccess       += ShowToast;
                CheatManagerApp.Instance.OnCommandError         += ShowDialog;
                CheatManagerApp.Instance.OnToggleStateChanged   += ApplyToggleState;
            }

            // Build command rows
            if (ContentParent != null && CheatManagerApp.Instance != null)
                BuildCommandRows();
        }

        private void OnDestroy()
        {
            if (FABDraggable != null)
                FABDraggable.OnTap -= OnFABClicked;

            if (CheatManagerApp.Instance != null)
            {
                CheatManagerApp.Instance.OnFabVisibilityChanged -= UpdateFabVisibility;
                CheatManagerApp.Instance.OnCommandSuccess       -= ShowToast;
                CheatManagerApp.Instance.OnCommandError         -= ShowDialog;
                CheatManagerApp.Instance.OnToggleStateChanged   -= ApplyToggleState;
            }
        }

        // Redraws a Toggle-type row's switch to match a state change that didn't come from the
        // user tapping it (see CheatManagerApp.OnToggleStateChanged). No-op if that command isn't a
        // currently-built Toggle row (e.g. cheats disabled, or it hasn't been built yet).
        private void ApplyToggleState(string commandId, bool state)
        {
            if (_toggleVisualSetters.TryGetValue(commandId, out var setter))
                setter(state);
        }

        // ── FAB / panel Toggle ────────────────────────────────────────────────

        private void OnFABClicked()
        {
            if (PanelOverlay == null) return;
            bool open = !PanelOverlay.activeSelf;
            PanelOverlay.SetActive(open);
            if (open) RefreshDisplayRows();
        }

        // Re-samples every Display-type row's GetValue() so state that changed behind the scenes
        // since the panel was built (e.g. "Current Server" after a "Change server" cheat) shows up
        // as soon as the panel is reopened, without needing a full BuildCommandRows() rebuild (which
        // would also collapse accordion groups and wipe in-progress text field input).
        private void RefreshDisplayRows()
        {
            foreach (var refresh in _displayRefreshers.Values)
                refresh();
        }

        public void HidePanel()
        {
            if (PanelOverlay != null)
                PanelOverlay.SetActive(false);
        }

        private void UpdateFabVisibility(bool visible)
        {
            if (FABDraggable != null)
                FABDraggable.gameObject.SetActive(visible);
        }

        // ── Toast notification ────────────────────────────────────────────────

        private void ShowToast(string message)
        {
            if (ToastText == null) return;
            if (_toastCoroutine != null) StopCoroutine(_toastCoroutine);
            _toastCoroutine = StartCoroutine(ToastRoutine(message));
        }

        private IEnumerator ToastRoutine(string message)
        {
            ToastText.text = message;
            ToastText.gameObject.SetActive(true);
            ToastText.alpha = 1f;
            yield return new WaitForSeconds(2.5f);
            float t = 0f;
            while (t < 0.5f)
            {
                t += Time.deltaTime;
                ToastText.alpha = 1f - (t / 0.5f);
                yield return null;
            }
            ToastText.gameObject.SetActive(false);
            _toastCoroutine = null;
        }

        // ── Error dialog ──────────────────────────────────────────────────────

        /// <summary>
        /// Blocking OK-dialog for command failures that must not be missed (a toast can scroll by
        /// unnoticed). Built here rather than reusing NotificationPopup because that popup runs its
        /// message through LocalizedText with an authored key, which silently drops raw runtime
        /// strings like a hand-typed server URL.
        /// </summary>
        public void ShowDialog(string title, string message)
        {
            if (_dialogOverlay == null) BuildDialog();

            _dialogTitle.text   = title;
            _dialogMessage.text = message;
            _dialogOverlay.SetActive(true);
            _dialogOverlay.transform.SetAsLastSibling();
        }

        private void BuildDialog()
        {
            // Sibling of PanelOverlay under the cheat Canvas, so it shows whether or not the
            // command panel itself is open.
            _dialogOverlay = new GameObject("CheatDialogOverlay", typeof(RectTransform));
            _dialogOverlay.transform.SetParent(transform, false);
            Stretch(_dialogOverlay.GetComponent<RectTransform>());

            // Backdrop — also swallows taps so nothing behind the dialog reacts.
            var backdropGO = new GameObject("Backdrop",
                typeof(RectTransform), typeof(Image), typeof(Button));
            backdropGO.transform.SetParent(_dialogOverlay.transform, false);
            Stretch(backdropGO.GetComponent<RectTransform>());
            backdropGO.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.75f);

            // Card
            var cardGO = new GameObject("Card",
                typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            cardGO.transform.SetParent(_dialogOverlay.transform, false);
            var cardRT = cardGO.GetComponent<RectTransform>();
            cardRT.anchorMin        = new Vector2(0.5f, 0.5f);
            cardRT.anchorMax        = new Vector2(0.5f, 0.5f);
            cardRT.pivot            = new Vector2(0.5f, 0.5f);
            cardRT.anchoredPosition = Vector2.zero;
            cardRT.sizeDelta        = new Vector2(760f, 0f);
            cardGO.GetComponent<Image>().color = new Color(0.13f, 0.14f, 0.18f, 1f);

            var cardVLG = cardGO.GetComponent<VerticalLayoutGroup>();
            cardVLG.padding                = new RectOffset(28, 28, 24, 24);
            cardVLG.spacing                = 18f;
            cardVLG.childAlignment         = TextAnchor.UpperCenter;
            cardVLG.childControlWidth      = true;
            cardVLG.childForceExpandWidth  = true;
            cardVLG.childControlHeight     = true;
            cardVLG.childForceExpandHeight = false;

            var cardCSF = cardGO.GetComponent<ContentSizeFitter>();
            cardCSF.verticalFit   = ContentSizeFitter.FitMode.PreferredSize;
            cardCSF.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

            // Title
            var titleGO = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI));
            titleGO.transform.SetParent(cardGO.transform, false);
            _dialogTitle = titleGO.GetComponent<TextMeshProUGUI>();
            _dialogTitle.fontSize           = 34f;
            _dialogTitle.fontStyle          = FontStyles.Bold;
            _dialogTitle.color              = new Color(1f, 0.45f, 0.40f, 1f);
            _dialogTitle.alignment          = TextAlignmentOptions.Center;
            _dialogTitle.enableWordWrapping = true;

            // Message
            var msgGO = new GameObject("Message", typeof(RectTransform), typeof(TextMeshProUGUI));
            msgGO.transform.SetParent(cardGO.transform, false);
            _dialogMessage = msgGO.GetComponent<TextMeshProUGUI>();
            _dialogMessage.fontSize           = 26f;
            _dialogMessage.color              = ColText;
            _dialogMessage.alignment          = TextAlignmentOptions.TopLeft;
            _dialogMessage.enableWordWrapping = true;

            // OK
            var okRowGO = new GameObject("OkRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            okRowGO.transform.SetParent(cardGO.transform, false);
            var okHLG = okRowGO.GetComponent<HorizontalLayoutGroup>();
            okHLG.childAlignment        = TextAnchor.MiddleCenter;
            okHLG.childForceExpandWidth = false;
            okRowGO.AddComponent<LayoutElement>().minHeight = 64f;

            CreateColorButton(okRowGO.transform, "OK", ColExec, 220f, HideDialog);

            _dialogOverlay.SetActive(false);
        }

        private void HideDialog()
        {
            if (_dialogOverlay != null) _dialogOverlay.SetActive(false);
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        // ── Accordion builder ─────────────────────────────────────────────────

        private void BuildCommandRows()
        {
            // Clear stale content (prevents duplication from old saved prefabs)
            for (int i = ContentParent.childCount - 1; i >= 0; i--)
                Destroy(ContentParent.GetChild(i).gameObject);
            _toggleVisualSetters.Clear(); // rows above are gone, so are the setters closed over them
            _displayRefreshers.Clear();   // same — closed over labels that no longer exist

            var grouped  = new Dictionary<string, List<CheatCommand>>(StringComparer.Ordinal);
            var ordering = new List<string>();

            var commands = new List<CheatCommand>(CheatManagerApp.Instance.Commands);
            commands.Sort((a, b) =>
            {
                int g = string.Compare(a.Group, b.Group, StringComparison.Ordinal);
                return g != 0 ? g : a.Order.CompareTo(b.Order);
            });

            foreach (var cmd in commands)
            {
                if (!grouped.ContainsKey(cmd.Group))
                {
                    grouped[cmd.Group] = new List<CheatCommand>();
                    ordering.Add(cmd.Group);
                }
                grouped[cmd.Group].Add(cmd);
            }

            foreach (var groupName in ordering)
                CreateAccordionGroup(groupName, grouped[groupName]);
        }

        private void CreateAccordionGroup(string groupName, List<CheatCommand> cmds)
        {
            bool expanded = false;

            // ── 1. Header (clickable) added FIRST ────────────────────────────
            var headerGO = new GameObject($"Group_{groupName}",
                typeof(RectTransform), typeof(Image),
                typeof(HorizontalLayoutGroup), typeof(Button));
            headerGO.transform.SetParent(ContentParent, false);

            // Header background – use in-game sprite, fall back to flat colour
            var headerImg = headerGO.GetComponent<Image>();
            headerImg.sprite = ResourcesLoader.LoadSprite(ResourcesPath.Frame.TabSelectOff);
            if (headerImg.sprite != null)
            {
                headerImg.color = Color.white;
                headerImg.type  = Image.Type.Sliced;
            }
            else
            {
                headerImg.color = ColHeader;
            }

            var hle = headerGO.AddComponent<LayoutElement>();
            hle.minHeight     = 100f;
            hle.flexibleWidth = 1f;

            var hlg = headerGO.GetComponent<HorizontalLayoutGroup>();
            hlg.padding                = new RectOffset(14, 12, 0, 0);
            hlg.spacing                = 10f;
            hlg.childAlignment         = TextAnchor.MiddleLeft;
            hlg.childForceExpandHeight = true;
            hlg.childForceExpandWidth  = false;

            // ── Arrow image (button_arrow, right=collapsed / down=expanded) ──
            var arrowGO = new GameObject("Arrow", typeof(RectTransform), typeof(Image));
            arrowGO.transform.SetParent(headerGO.transform, false);
            var arrowLE = arrowGO.AddComponent<LayoutElement>();
            arrowLE.minWidth        = 30f;
            arrowLE.preferredWidth  = 30f;
            arrowLE.minHeight       = 30f;
            arrowLE.preferredHeight = 30f;
            var arrowImg = arrowGO.GetComponent<Image>();
            arrowImg.sprite         = ResourcesLoader.LoadSprite(ResourcesPath.Button.Arrow);
            arrowImg.color          = Color.white;
            arrowImg.type           = Image.Type.Simple;
            arrowImg.preserveAspect = true;
            // 0° = pointing right (collapsed ▶), –90° = pointing down (expanded ▼)
            arrowGO.transform.localEulerAngles = Vector3.zero;

            // Group label
            var labelGO = new GameObject("GroupLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGO.transform.SetParent(headerGO.transform, false);
            labelGO.AddComponent<LayoutElement>().flexibleWidth = 1f;
            var labelTMP = labelGO.GetComponent<TextMeshProUGUI>();
            labelTMP.text               = groupName.ToUpper();
            labelTMP.fontSize           = 24f;
            labelTMP.fontStyle          = FontStyles.Bold;
            labelTMP.color              = ColText;
            labelTMP.alignment          = TextAlignmentOptions.MidlineLeft;
            labelTMP.enableWordWrapping = false;

            // Count badge
            var countGO = new GameObject("Count", typeof(RectTransform), typeof(TextMeshProUGUI));
            countGO.transform.SetParent(headerGO.transform, false);
            countGO.AddComponent<LayoutElement>().minWidth = 44f;
            var countTMP = countGO.GetComponent<TextMeshProUGUI>();
            countTMP.text               = $"({cmds.Count})";
            countTMP.fontSize           = 19f;
            countTMP.color              = new Color(1f, 1f, 1f, 0.55f);
            countTMP.alignment          = TextAlignmentOptions.MidlineRight;
            countTMP.enableWordWrapping = false;

            // ── 2. Rows container added AFTER header ──────────────────────────
            var rowsContainer = new GameObject($"Rows_{groupName}",
                typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            rowsContainer.transform.SetParent(ContentParent, false);

            var rowsVLG = rowsContainer.GetComponent<VerticalLayoutGroup>();
            rowsVLG.padding                = new RectOffset(0, 0, 0, 2);
            rowsVLG.spacing                = 2f;
            rowsVLG.childControlWidth      = true;
            rowsVLG.childForceExpandWidth  = true;
            rowsVLG.childControlHeight     = true;
            rowsVLG.childForceExpandHeight = false;

            var rowsCSF = rowsContainer.GetComponent<ContentSizeFitter>();
            rowsCSF.verticalFit   = ContentSizeFitter.FitMode.PreferredSize;
            rowsCSF.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

            rowsContainer.AddComponent<LayoutElement>().flexibleWidth = 1f;

            // Populate rows
            foreach (var cmd in cmds)
                CreateCommandRow(cmd, rowsContainer.transform);

            // Start collapsed
            rowsContainer.SetActive(false);

            // ── 3. Wire toggle ────────────────────────────────────────────────
            var btn = headerGO.GetComponent<Button>();
            btn.onClick.AddListener(() =>
            {
                expanded = !expanded;
                rowsContainer.SetActive(expanded);
                // Rotate arrow: right (0°) when collapsed, down (–90°) when expanded
                arrowGO.transform.localEulerAngles = new Vector3(0f, 0f, expanded ? -90f : 0f);
            });
        }

        // ── Command row ───────────────────────────────────────────────────────

        private void CreateCommandRow(CheatCommand cmd, Transform parent = null)
        {
            var p = parent != null ? parent : ContentParent;

            var row = new GameObject($"Row_{cmd.Id}",
                typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
            row.transform.SetParent(p, false);
            row.GetComponent<Image>().color = ColRow;

            var hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.padding                = new RectOffset(10, 10, 6, 6);
            hlg.spacing                = 6f;
            hlg.childAlignment         = TextAnchor.MiddleLeft;
            hlg.childForceExpandHeight = true;
            hlg.childForceExpandWidth  = false;

            var rowLE = row.AddComponent<LayoutElement>();
            rowLE.minHeight     = 76f;
            rowLE.flexibleWidth = 1f;

            CreateLabel(row.transform, cmd.Label, 0f);

            switch (cmd.InputType)
            {
                case CheatInputType.Amount:
                {
                    // Seed from GetValue when the command has persisted state (so the row opens
                    // showing what is actually in effect, not the authored default); commands
                    // without one fall back to DefaultValue exactly as before.
                    string initialAmount = cmd.GetValue?.Invoke() ?? cmd.DefaultValue ?? "0";
                    var field = CreateInputField(row.transform, initialAmount, 140f);
                    CreateExecButton(row.transform, "Run", () => cmd.Execute?.Invoke(field.text, null));
                    break;
                }
                case CheatInputType.DecimalAmount:
                {
                    // Same as Amount, but the field accepts decimals (e.g. the ocean-wave duration).
                    // TMP's built-in Decimal validation can reject the separator depending on the
                    // device locale, so install a custom validator instead: allow digits and a
                    // single separator, and normalise a typed ',' into '.' so the value always
                    // parses with InvariantCulture regardless of locale.
                    string initialAmount = cmd.GetValue?.Invoke() ?? cmd.DefaultValue ?? "0";
                    var field = CreateInputField(row.transform, initialAmount, 140f,
                                    TMP_InputField.ContentType.DecimalNumber);
                    field.onValidateInput = (curText, pos, ch) =>
                    {
                        if (ch >= '0' && ch <= '9') return ch;
                        if (ch == ',') ch = '.';                       // comma-locale keyboards → dot
                        if (ch == '.' && !curText.Contains(".")) return '.';
                        return '\0';                                   // reject everything else
                    };
                    CreateExecButton(row.transform, "Run", () => cmd.Execute?.Invoke(field.text, null));
                    break;
                }
                case CheatInputType.Text:
                {
                    // Wide free-text row (server URLs and the like): pin the label to a narrow
                    // fixed column so the field can take everything the Run button doesn't need.
                    var labelLE = row.transform.GetChild(0).GetComponent<LayoutElement>();
                    if (labelLE != null)
                    {
                        labelLE.flexibleWidth  = 0f;
                        labelLE.minWidth       = 160f;
                        labelLE.preferredWidth = 160f;
                    }

                    string initial = cmd.GetValue?.Invoke() ?? cmd.DefaultValue ?? "";
                    var field = CreateInputField(row.transform, initial, 200f,
                                    TMP_InputField.ContentType.Standard);
                    var fieldLE = field.GetComponent<LayoutElement>();
                    fieldLE.flexibleWidth = 1f;
                    if (!string.IsNullOrEmpty(cmd.Placeholder))
                        AddPlaceholder(field, cmd.Placeholder);

                    CreateExecButton(row.transform, "Run", () => cmd.Execute?.Invoke(field.text, null));
                    break;
                }
                case CheatInputType.Toggle:
                {
                    string currentVal = cmd.GetValue?.Invoke() ?? cmd.DefaultValue ?? "false";
                    bool state = currentVal == "true";
                    var box = new bool[] { state };

                    // ── Toggle switch widget ──────────────────────────────────
                    var switchGO = new GameObject("ToggleSwitch", typeof(RectTransform), typeof(Button));
                    switchGO.transform.SetParent(row.transform, false);
                    var switchLE = switchGO.AddComponent<LayoutElement>();
                    switchLE.minWidth        = 130f;
                    switchLE.preferredWidth  = 130f;
                    switchLE.minHeight       = 48f;
                    switchLE.preferredHeight = 48f;

                    // Background track — swaps sprite on toggle
                    var bgGO = new GameObject("SwitchBg", typeof(RectTransform), typeof(Image));
                    bgGO.transform.SetParent(switchGO.transform, false);
                    var bgRT = bgGO.GetComponent<RectTransform>();
                    bgRT.anchorMin = Vector2.zero;
                    bgRT.anchorMax = Vector2.one;
                    bgRT.offsetMin = Vector2.zero;
                    bgRT.offsetMax = Vector2.zero;
                    var sprOn  = ResourcesLoader.LoadSprite(ResourcesPath.Button.SwitchOn);
                    var sprOff = ResourcesLoader.LoadSprite(ResourcesPath.Button.SwitchOff);
                    var bgImg  = bgGO.GetComponent<Image>();
                    bgImg.sprite = state ? sprOn : sprOff;
                    bgImg.color  = bgImg.sprite != null ? Color.white : (state ? ColToggleOn : ColToggleOff);
                    bgImg.type   = Image.Type.Simple;

                    // Handle — slides between OFF (left) and ON (right) positions
                    var handleGO = new GameObject("Handle", typeof(RectTransform), typeof(Image));
                    handleGO.transform.SetParent(bgGO.transform, false);
                    float handleOnX  = 100f;
                    float handleOffX = 20f;
                    var handleRT = handleGO.GetComponent<RectTransform>();
                    handleRT.anchorMin        = new Vector2(0f, 0.5f);
                    handleRT.anchorMax        = new Vector2(0f, 0.5f);
                    handleRT.pivot            = new Vector2(0.5f, 0.5f);
                    handleRT.sizeDelta        = new Vector2(65f, 65f);
                    handleRT.anchoredPosition = new Vector2(state ? handleOnX : handleOffX, 0f);
                    var handleImg = handleGO.GetComponent<Image>();
                    handleImg.sprite = ResourcesLoader.LoadSprite(ResourcesPath.Button.SwitchWay);
                    handleImg.color  = Color.white;
                    handleImg.type   = Image.Type.Simple;

                    // Redraws the switch to a given state, whether from a user tap or a programmatic
                    // correction (see ApplyToggleState / CheatManagerApp.OnToggleStateChanged).
                    void SetVisual(bool newState)
                    {
                        box[0] = newState;
                        bgImg.sprite = newState ? sprOn : sprOff;
                        if (bgImg.sprite == null)
                            bgImg.color = newState ? ColToggleOn : ColToggleOff;
                        handleRT.anchoredPosition = new Vector2(newState ? handleOnX : handleOffX, 0f);
                    }

                    // Tapping the switch toggles state visuals and immediately executes the command
                    var switchBtn = switchGO.GetComponent<Button>();
                    switchBtn.targetGraphic = bgImg;
                    switchBtn.onClick.AddListener(() =>
                    {
                        SetVisual(!box[0]);
                        cmd.Execute?.Invoke(box[0] ? "true" : "false", null);
                    });

                    _toggleVisualSetters[cmd.Id] = SetVisual;
                    break;
                }
                case CheatInputType.Rarity:
                {
                    var dropdown = CreateDropdown(row.transform, RarityLabels, 160f);
                    var field    = CreateInputField(row.transform, cmd.DefaultValue ?? "1", 70f);
                    CreateExecButton(row.transform, "Run", () =>
                    {
                        int    idx    = dropdown.value;
                        string rarity = idx < RarityValues.Length ? RarityValues[idx] : "common";
                        cmd.Execute?.Invoke(field.text, rarity);
                    });
                    break;
                }
                case CheatInputType.RarityWithSize:
                {
                    var dropdown  = CreateDropdown(row.transform, RarityLabels, 140f);
                    var countFld  = CreateInputField(row.transform, cmd.DefaultValue ?? "1", 50f);
                    var sizeFld   = CreateInputField(row.transform, "1", 60f,
                                        TMP_InputField.ContentType.DecimalNumber);
                    AddPlaceholder(sizeFld, "size");
                    CreateExecButton(row.transform, "Run", () =>
                    {
                        int    idx    = dropdown.value;
                        string rarity = idx < RarityValues.Length ? RarityValues[idx] : "common";
                        cmd.Execute?.Invoke(countFld.text, rarity + "|" + sizeFld.text);
                    });
                    break;
                }
                case CheatInputType.AchievementTypeAmount:
                {
                    string[] typeNames = Enum.GetNames(typeof(AchievementType));
                    var dropdown = CreateDropdown(row.transform, typeNames, 220f);
                    var field    = CreateInputField(row.transform, cmd.DefaultValue ?? "1", 70f);
                    CreateExecButton(row.transform, "Run", () =>
                    {
                        string typeName = dropdown.options[dropdown.value].text;
                        cmd.Execute?.Invoke(field.text, typeName);
                    });
                    break;
                }
                case CheatInputType.Language:
                {
                    string[] langCodes = LocalizationService.GetAvailableLanguages();
                    var dropdown = CreateDropdown(row.transform, langCodes, 160f);
                    string current = cmd.GetValue?.Invoke() ?? cmd.DefaultValue;
                    int selectedIdx = Array.IndexOf(langCodes, current);
                    if (selectedIdx >= 0) dropdown.SetValueWithoutNotify(selectedIdx);
                    CreateExecButton(row.transform, "Run", () =>
                    {
                        string langCode = dropdown.options[dropdown.value].text;
                        cmd.Execute?.Invoke(null, langCode);
                    });
                    break;
                }
                case CheatInputType.NotificationEvent:
                {
                    var config = UnityEngine.Resources.Load<Spiro.Notification.NotificationConfig>("NotificationData");
                    System.Collections.Generic.List<string> cats = new System.Collections.Generic.List<string>();
                    
                    if (config != null && config.categories != null)
                    {
                        foreach (var cat in config.categories)
                            if (!string.IsNullOrEmpty(cat.categoryName)) cats.Add(cat.categoryName);
                    }
                    if (cats.Count == 0) cats.Add("None");
                    
                    // Narrow the label so the dropdowns have more room
                    var labelLE = row.transform.GetChild(0).GetComponent<LayoutElement>();
                    if (labelLE != null)
                    {
                        labelLE.flexibleWidth  = 0f;
                        labelLE.minWidth       = 90f;
                        labelLE.preferredWidth = 90f;
                    }

                    var catDropdown = CreateDropdown(row.transform, cats.ToArray(), 100f);
                    var eventDropdown = CreateDropdown(row.transform, new string[] { "None" }, 140f);
                    
                    catDropdown.GetComponent<LayoutElement>().flexibleWidth = 1f;
                    eventDropdown.GetComponent<LayoutElement>().flexibleWidth = 1.5f;
                    
                    System.Action<int> updateEvents = (catIdx) => 
                    {
                        string catName = catDropdown.options[catIdx].text;
                        var evts = new System.Collections.Generic.List<string>();
                        if (config != null && config.categories != null)
                        {
                            var c = config.categories.Find(x => x.categoryName == catName);
                            if (c != null && c.triggers != null)
                            {
                                foreach (var t in c.triggers)
                                    if (!string.IsNullOrEmpty(t.id)) evts.Add(t.id);
                            }
                        }
                        if (evts.Count == 0) evts.Add("none");
                        eventDropdown.ClearOptions();
                        eventDropdown.AddOptions(evts);
                        eventDropdown.value = 0;
                        eventDropdown.RefreshShownValue();
                    };
                    
                    catDropdown.onValueChanged.AddListener((idx) => updateEvents(idx));
                    updateEvents(0); // Initialize first category
                    
                    CreateExecButton(row.transform, "Run", () =>
                    {
                        if (eventDropdown.options.Count > 0)
                        {
                            string selected = eventDropdown.options[eventDropdown.value].text;
                            cmd.Execute?.Invoke(selected, null);
                        }
                    });
                    break;
                }
                case CheatInputType.FtueFlowDropdown:
                {
                    string[] flowNames = new string[] { "QuestionFTUE", "LegacyFTUE", "Off" };
                    var dropdown = CreateDropdown(row.transform, flowNames, 220f);
                    string current = cmd.GetValue?.Invoke() ?? cmd.DefaultValue;
                    int selectedIdx = Array.IndexOf(flowNames, current);
                    if (selectedIdx >= 0) dropdown.SetValueWithoutNotify(selectedIdx);
                    CreateExecButton(row.transform, "Run", () =>
                    {
                        string flowId = dropdown.options[dropdown.value].text;
                        cmd.Execute?.Invoke(flowId, null);
                    });
                    break;
                }
                case CheatInputType.Display:
                {
                    string text = cmd.GetValue?.Invoke() ?? cmd.DefaultValue ?? "";
                    var valueLabel = CreateLabel(row.transform, text, 0f);
                    valueLabel.alignment = TextAlignmentOptions.MidlineRight;
                    _displayRefreshers[cmd.Id] = () =>
                        valueLabel.text = cmd.GetValue?.Invoke() ?? cmd.DefaultValue ?? "";
                    break;
                }
                default:
                {
                    CreateSpacer(row.transform);
                    CreateExecButton(row.transform, "Run",
                        () => cmd.Execute?.Invoke(null, null), 130f);
                    break;
                }
            }
        }

        // ── Element helpers ───────────────────────────────────────────────────

        private TMP_Text CreateLabel(Transform parent, string text, float minWidth)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var le = go.AddComponent<LayoutElement>();
            le.flexibleWidth = 1f;
            if (minWidth > 0f) le.minWidth = minWidth;
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text               = text;
            tmp.fontSize           = 26f;
            tmp.color              = ColText;
            tmp.alignment          = TextAlignmentOptions.MidlineLeft;
            tmp.enableWordWrapping = true;
            return tmp;
        }

        private TMP_InputField CreateInputField(Transform parent, string defaultVal, float width,
            TMP_InputField.ContentType contentType = TMP_InputField.ContentType.IntegerNumber)
        {
            var go = new GameObject("InputField",
                typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = ColInput;

            var le = go.AddComponent<LayoutElement>();
            le.minWidth       = width;
            le.preferredWidth = width;
            le.minHeight      = 48f;

            var field = go.GetComponent<TMP_InputField>();
            field.contentType = contentType;

            var textGO = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            textGO.transform.SetParent(go.transform, false);
            var textRT = textGO.GetComponent<RectTransform>();
            textRT.anchorMin = Vector2.zero;
            textRT.anchorMax = Vector2.one;
            textRT.offsetMin = new Vector2(6f, 0f);
            textRT.offsetMax = new Vector2(-6f, 0f);
            var tmp = textGO.GetComponent<TextMeshProUGUI>();
            tmp.fontSize           = 24f;
            tmp.color              = ColText;
            tmp.alignment          = TextAlignmentOptions.MidlineLeft;
            tmp.enableWordWrapping = false;

            field.textComponent = tmp;
            field.text          = defaultVal;
            return field;
        }

        private static void AddPlaceholder(TMP_InputField field, string text)
        {
            var go = new GameObject("Placeholder", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(field.transform, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(6f, 0f);
            rt.offsetMax = new Vector2(-6f, 0f);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text               = text;
            tmp.fontSize           = 22f;
            tmp.color              = new Color(1f, 1f, 1f, 0.35f);
            tmp.fontStyle          = FontStyles.Italic;
            tmp.alignment          = TextAlignmentOptions.MidlineLeft;
            tmp.enableWordWrapping = false;
            field.placeholder      = tmp;
        }

        private TMP_Dropdown CreateDropdown(Transform parent, string[] options, float width)
        {
            // ── Root dropdown GO ──────────────────────────────────────────────
            var go = new GameObject("Dropdown",
                typeof(RectTransform), typeof(Image), typeof(TMP_Dropdown));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(0.20f, 0.25f, 0.35f, 1f);

            var le = go.AddComponent<LayoutElement>();
            le.minWidth       = width;
            le.preferredWidth = width;
            le.minHeight      = 48f;

            var dd = go.GetComponent<TMP_Dropdown>();

            // ── Caption label (shown when closed) ────────────────────────────
            var labelGO = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGO.transform.SetParent(go.transform, false);
            var labelRT = labelGO.GetComponent<RectTransform>();
            labelRT.anchorMin = Vector2.zero;
            labelRT.anchorMax = Vector2.one;
            labelRT.offsetMin = new Vector2(6f, 0f);
            labelRT.offsetMax = new Vector2(-24f, 0f);
            var labelTMP = labelGO.GetComponent<TextMeshProUGUI>();
            labelTMP.fontSize           = 22f;
            labelTMP.color              = ColText;
            labelTMP.alignment          = TextAlignmentOptions.MidlineLeft;
            labelTMP.enableWordWrapping = false;
            dd.captionText = labelTMP;

            // ── Template (ScrollRect – hidden; shown by TMP_Dropdown when opened) ──
            var templateGO = new GameObject("Template",
                typeof(RectTransform), typeof(ScrollRect), typeof(CanvasGroup));
            templateGO.transform.SetParent(go.transform, false);

            var templateRT = templateGO.GetComponent<RectTransform>();
            templateRT.anchorMin        = new Vector2(0f, 0f);
            templateRT.anchorMax        = new Vector2(1f, 0f);
            templateRT.pivot            = new Vector2(0.5f, 1f);
            templateRT.anchoredPosition = new Vector2(0f, 2f);
            templateRT.sizeDelta        = new Vector2(0f, 150f);

            var scrollRect = templateGO.GetComponent<ScrollRect>();
            scrollRect.horizontal        = false;
            scrollRect.vertical          = true;
            scrollRect.scrollSensitivity = 20f;
            scrollRect.movementType      = ScrollRect.MovementType.Clamped;

            // Viewport
            var viewportGO = new GameObject("Viewport",
                typeof(RectTransform), typeof(Image), typeof(Mask));
            viewportGO.transform.SetParent(templateGO.transform, false);
            var viewportRT = viewportGO.GetComponent<RectTransform>();
            viewportRT.anchorMin = Vector2.zero;
            viewportRT.anchorMax = Vector2.one;
            viewportRT.offsetMin = Vector2.zero;
            viewportRT.offsetMax = Vector2.zero;
            viewportRT.pivot     = new Vector2(0f, 1f);
            viewportGO.GetComponent<Image>().color           = new Color(0f, 0f, 0f, 0.01f);
            viewportGO.GetComponent<Mask>().showMaskGraphic  = false;
            scrollRect.viewport = viewportRT;

            // Content
            var contentGO = new GameObject("Content",
                typeof(RectTransform));
            contentGO.transform.SetParent(viewportGO.transform, false);
            var contentRT = contentGO.GetComponent<RectTransform>();
            contentRT.anchorMin = new Vector2(0f, 1f);
            contentRT.anchorMax = new Vector2(1f, 1f);
            contentRT.pivot     = new Vector2(0.5f, 1f);
            contentRT.sizeDelta = new Vector2(0f, 28f);
            scrollRect.content  = contentRT;

            // Item (template row – Toggle required by TMP_Dropdown)
            var itemGO = new GameObject("Item",
                typeof(RectTransform), typeof(Toggle));
            itemGO.transform.SetParent(contentGO.transform, false);
            var itemRT = itemGO.GetComponent<RectTransform>();
            itemRT.anchorMin = new Vector2(0f, 0.5f);
            itemRT.anchorMax = new Vector2(1f, 0.5f);
            itemRT.sizeDelta = new Vector2(0f, 44f);

            // Item Background
            var itemBgGO = new GameObject("Item Background",
                typeof(RectTransform), typeof(Image));
            itemBgGO.transform.SetParent(itemGO.transform, false);
            var itemBgRT = itemBgGO.GetComponent<RectTransform>();
            itemBgRT.anchorMin = Vector2.zero;
            itemBgRT.anchorMax = Vector2.one;
            itemBgRT.offsetMin = Vector2.zero;
            itemBgRT.offsetMax = Vector2.zero;
            itemBgGO.GetComponent<Image>().color = new Color(0.15f, 0.20f, 0.30f, 1f);

            // Item Checkmark
            var itemCheckGO = new GameObject("Item Checkmark",
                typeof(RectTransform), typeof(Image));
            itemCheckGO.transform.SetParent(itemGO.transform, false);
            var itemCheckRT = itemCheckGO.GetComponent<RectTransform>();
            itemCheckRT.anchorMin        = new Vector2(0f, 0.5f);
            itemCheckRT.anchorMax        = new Vector2(0f, 0.5f);
            itemCheckRT.sizeDelta        = new Vector2(20f, 20f);
            itemCheckRT.anchoredPosition = new Vector2(10f, 0f);
            itemCheckGO.GetComponent<Image>().color = new Color(0.25f, 0.75f, 0.35f, 1f);

            // Item Label
            var itemLabelGO = new GameObject("Item Label",
                typeof(RectTransform), typeof(TextMeshProUGUI));
            itemLabelGO.transform.SetParent(itemGO.transform, false);
            var itemLabelRT = itemLabelGO.GetComponent<RectTransform>();
            itemLabelRT.anchorMin = Vector2.zero;
            itemLabelRT.anchorMax = Vector2.one;
            itemLabelRT.offsetMin = new Vector2(26f, 0f);
            itemLabelRT.offsetMax = new Vector2(-6f,  0f);
            var itemLabelTMP = itemLabelGO.GetComponent<TextMeshProUGUI>();
            itemLabelTMP.fontSize           = 22f;
            itemLabelTMP.color              = ColText;
            itemLabelTMP.alignment          = TextAlignmentOptions.MidlineLeft;
            itemLabelTMP.enableWordWrapping  = false;

            // Wire Toggle graphics
            var toggle = itemGO.GetComponent<Toggle>();
            toggle.targetGraphic = itemBgGO.GetComponent<Image>();
            toggle.graphic       = itemCheckGO.GetComponent<Image>();

            // Assign item template references to TMP_Dropdown
            dd.itemText = itemLabelTMP;

            // Template must start inactive – TMP_Dropdown activates/deactivates it
            templateGO.SetActive(false);
            dd.template = templateRT;

            // ── Populate options ──────────────────────────────────────────────
            dd.ClearOptions();
            var list = new List<TMP_Dropdown.OptionData>();
            foreach (var o in options) list.Add(new TMP_Dropdown.OptionData(o));
            dd.AddOptions(list);
            return dd;
        }

        private Button CreateColorButton(Transform parent, string label, Color color,
            float width, Action onClick)
        {
            var go = new GameObject("Btn",
                typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = color;

            var le = go.AddComponent<LayoutElement>();
            le.minWidth  = width;
            le.minHeight = 48f;

            var btn = go.GetComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());

            var textGO = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            textGO.transform.SetParent(go.transform, false);
            var rt = textGO.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var tmp = textGO.GetComponent<TextMeshProUGUI>();
            tmp.text               = label;
            tmp.fontSize           = 24f;
            tmp.color              = ColText;
            tmp.alignment          = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = false;

            return btn;
        }

        private void CreateExecButton(Transform parent, string label, Action onClick, float width = 96f)
            => CreateColorButton(parent, label, ColExec, width, onClick);

        private void CreateSpacer(Transform parent)
        {
            var go = new GameObject("Spacer", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.AddComponent<LayoutElement>().flexibleWidth = 1f;
        }

    }
}
