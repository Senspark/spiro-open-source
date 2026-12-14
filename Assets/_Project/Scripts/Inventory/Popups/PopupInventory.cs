using System;
using System.Collections;
using Spine.Unity;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Utilities;
using Spiro.Shop;
using Spiro.Localization;
using Spiro.Shared;

namespace Spiro.Inventory
{
    public class PopupInventory : MonoBehaviour
    {
        // ── Mode ──────────────────────────────────────────────────────────────
        private enum Mode { FishTank, Fish, Landscape }
        
        
        [SerializeField] private SpineConfig config;
        [SerializeField] private IconConfig iconConfig;

        // ── Inspector fields ──────────────────────────────────────────────────
        [SerializeField] private GameObject popupRoot;
        [SerializeField] private RectTransform frame;
        [SerializeField] private GameObject fishTankCard;
        [SerializeField] private GameObject fishCard;
        [SerializeField] private GameObject landscapeCard;
        [SerializeField] private GameObject fishTankGroup;
        [SerializeField] private GameObject nonFishTankGroup;
        
        [Header("Header")]
        [SerializeField] private Button    closeButton;
        [SerializeField] private TMP_Text  titleText;
        
        [Header("Item Card")]
        [SerializeField] private Image    itemCardBG;
        [SerializeField] private Image    itemHeaderBG;
        [SerializeField] private TMP_Text itemDisplayName;
        [SerializeField] private Image    itemActiveDot;

        [Header("FishTank")] 
        [SerializeField] private FishTankIconConfig fishTankIconConfig;
        [SerializeField] private Image      fishTankImage;
        [SerializeField] private Image      fishTankDecorIcon; 
        [SerializeField] private Image      progressFill;
        [SerializeField] private TMP_Text   progressText;
        [SerializeField] private TMP_Text   cooldownLabel;
        [SerializeField] private Toggle     activeToggle;
        [SerializeField] private Toggle     mainBgToggle;
        [SerializeField] private SwitchItemController activeSwitchCtrl;
        [SerializeField] private SwitchItemController mainBgSwitchCtrl;
        [SerializeField] private GameObject mainBg;
        [SerializeField] private RectTransform layoutFrame;
        [SerializeField] private TMP_Text   activeStateTxt;
        
        [Header("Fish")]
        [SerializeField] private SkeletonGraphic fishSpine;
        
        [Header("Landscape")]
        [SerializeField] private SkeletonGraphic landscapeSpine;
        [SerializeField] private SkeletonGraphic creatureSpine;
        
        [Header("Stats")] 
        [SerializeField] private StatSingle statSinglePrefab;
        [SerializeField] private StatDouble statDoublePrefab;
        [SerializeField] private Transform  statsArea;

        [Header("Buttons")]
        [SerializeField] private Button     activateButton;
        [SerializeField] private Button     decorateButton;
        [SerializeField] private Button     equipButton;
        [SerializeField] private Button     unequipButton;

        [Header("Navigation Buttons")]
        [SerializeField] private Button nextButton;
        [SerializeField] private Button previousButton;
        [SerializeField] private Button nextButtonNonFishTank;
        [SerializeField] private Button previousButtonNonFishTank;

        // ── Runtime state ──────────────────────────────────────────────────────
        private Mode          _mode;
        private FishTankData  _tankData;
        private FishData      _fishData;
        private LandscapeData _landscapeData;

        private int       _cooldownSeconds;
        private Coroutine _cooldownCoroutine;

        private Action _onClose;
        private Action _onNext;
        private Action _onPrevious;
        // FishTank callbacks
        private Action _onActivate, _onDeactivate, _onSetBackground, _onSkipAds, _onPassCooldown, _onDecorate;
        // Fish/Landscape callbacks
        private Action _onDropIn, _onUnequip;

        private LocalizedText _titleLocalized;
        private LocalizedText _itemDisplayNameLocalized;
        private LocalizedText _cooldownLabelLocalized;
        
        // ── Sprites (loaded once, cached) ─────────────────────────────────────
        private static Sprite _spriteActive;
        private static Sprite _spriteInactive;
        private static Sprite _spriteMainBg;

        // activeStateTxt colours: amber #F5AC05 when actionable, grey #707070 while on cooldown.
        private static readonly Color ActiveStateColor   = new Color(245f / 255f, 172f / 255f,   5f / 255f);
        private static readonly Color CooldownStateColor = new Color(112f / 255f, 112f / 255f, 112f / 255f);

        // ── mainBg reveal animation ────────────────────────────────────────────
        // The "set as background" section (mainBg) appears/disappears as a subscriber tank is
        // activated/deactivated, which changes the card height. FishTankGroup (VerticalLayoutGroup)
        // has "Control Child Size Height" OFF, so the layout uses mainBg's own rect.height. We ease
        // mainBg's RectTransform height (sizeDelta.y) instead of it snapping in/out. The expanded
        // target height is read from the dormant LayoutElement.preferredHeight (authored 142.5).
        //
        // IMPORTANT: mainBg stays *active* for its whole lifetime. A VerticalLayoutGroup adds one
        // `spacing` gap around every active child regardless of its height, so toggling mainBg via
        // SetActive would pop the card by a whole spacing step (30px) on the first/last frame — the
        // height ease can't smooth that discrete jump. Instead the collapsed height is -spacing,
        // which cancels the extra gap: a hidden-but-active mainBg leaves the exact same footprint as
        // if it were removed, and the ease from -spacing → fullHeight moves the card continuously.
        private const float   MainBgAnimDuration  = 0.5f;
        private const float   MainBgMaxFrameDelta = 1f / 30f; // clamp per-frame step so a hitch can't snap the ease
        private const float   MainBgFullHeight    = 142.5f; // fallback expanded height (prefab: 142.5)
        private RectTransform _mainBgRect;                  // required: drives mainBg's height
        private CanvasGroup   _mainBgGroup;                 // optional: fades content if present
        private float         _mainBgFullHeight;            // resolved from the prefab (fallback above)
        private float         _mainBgCollapsedHeight;       // = -parent spacing, hides without a gap
        private Coroutine     _mainBgAnim;
        private bool          _mainBgDesired;               // last requested visible state
        private bool          _popupJustOpened;             // suppress animation on first refresh after open

#if UNITY_EDITOR
        private Action _onDebugShorten;

        /// <summary>Called by AquariumInventoryPanel to wire the debug shorten-cooldown button.</summary>
        public void SetDebugShortenCallback(Action cb) => _onDebugShorten = cb;
#endif

        // ── Unity lifecycle ────────────────────────────────────────────────────

        void Awake()
        {
            closeButton?.onClick.AddListener(HandleClose);
            nextButton?.onClick.AddListener(HandleNext);
            previousButton?.onClick.AddListener(HandlePrevious);
            nextButtonNonFishTank?.onClick.AddListener(HandleNext);
            previousButtonNonFishTank?.onClick.AddListener(HandlePrevious);
            
            // Cache shared sprites. Paths (case-sensitive) live in ResourcesPath.Icon / .Frame.
            if (_spriteActive      == null) _spriteActive      = ResourcesLoader.LoadSprite(ResourcesPath.Icon.StatusActive);
            if (_spriteInactive    == null) _spriteInactive    = ResourcesLoader.LoadSprite(ResourcesPath.Icon.StatusInactive);
            if (_spriteMainBg      == null) _spriteMainBg      = ResourcesLoader.LoadSprite(ResourcesPath.Icon.StatusMainBg);

            // Fish Tank
            // activeToggle drives active/inactive, mainBgToggle drives the background selection
            // (each visualised by its SwitchItemController); skipButton handles the cooldown state.
            activeToggle?.onValueChanged.AddListener(OnActiveToggleChanged);
            mainBgToggle?.onValueChanged.AddListener(OnMainBgToggleChanged);
            activateButton?.onClick.AddListener(HandleActivateOrSkip);
            decorateButton?.onClick.AddListener(() => _onDecorate?.Invoke());

            // Fish - Landscape
            equipButton?.onClick.AddListener(HandleAction);
            unequipButton?.onClick.AddListener(HandleAction);

            _titleLocalized = titleText != null ? titleText.GetComponent<LocalizedText>() : null;
            _itemDisplayNameLocalized = itemDisplayName != null ? itemDisplayName.GetComponent<LocalizedText>() : null;
            _cooldownLabelLocalized = cooldownLabel != null ? cooldownLabel.GetComponent<LocalizedText>() : null;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  SHOW / HIDE
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>Show the popup in FishTank mode.</summary>
        public void ShowFishTank(FishTankData data,
            Action onClose,
            Action onActivate,
            Action onDeactivate,
            Action onSetBackground,
            Action onSkipAds,
            Action onPassCooldown,
            Action onDecorate,
            Action onNext = null,
            Action onPrevious = null)
        {
            _mode            = Mode.FishTank;
            _tankData        = data;
            _onClose         = onClose;
            _onActivate      = onActivate;
            _onDeactivate    = onDeactivate;
            _onSetBackground = onSetBackground;
            _onSkipAds       = onSkipAds;
            _onPassCooldown  = onPassCooldown;
            _onDecorate      = onDecorate;
            _onNext          = onNext;
            _onPrevious      = onPrevious;

            if (nextButton) nextButton.gameObject.SetActive(onNext != null);
            if (previousButton) previousButton.gameObject.SetActive(onPrevious != null);
            if (nextButtonNonFishTank) nextButtonNonFishTank.gameObject.SetActive(onNext != null);
            if (previousButtonNonFishTank) previousButtonNonFishTank.gameObject.SetActive(onPrevious != null);

            _popupJustOpened = true;   // first refresh sets mainBg instantly, no reveal animation
            RefreshFishTankUI();

            if (_cooldownCoroutine != null) StopCoroutine(_cooldownCoroutine);
            _cooldownSeconds = FishTankManager.Instance != null
                ? FishTankManager.Instance.GetCooldownRemaining(data.id) : 0;

            if (_cooldownSeconds == 0 && !data.canActive)
            {
                _onPassCooldown?.Invoke();
                return;
            }
            if (!data.canActive)
                _cooldownCoroutine = StartCoroutine(CooldownTick());

            ResetCard();
        }

        /// <summary>Show the popup in Fish mode.</summary>
        public void ShowFish(FishData data, Action onClose, Action onDropIn, Action onUnequip, Action onNext = null, Action onPrevious = null)
        {
            _mode      = Mode.Fish;
            _fishData  = data;
            _onClose   = onClose;
            _onDropIn  = onDropIn;
            _onUnequip = onUnequip;
            _onNext    = onNext;
            _onPrevious = onPrevious;

            if (nextButton) nextButton.gameObject.SetActive(onNext != null);
            if (previousButton) previousButton.gameObject.SetActive(onPrevious != null);
            if (nextButtonNonFishTank) nextButtonNonFishTank.gameObject.SetActive(onNext != null);
            if (previousButtonNonFishTank) previousButtonNonFishTank.gameObject.SetActive(onPrevious != null);

            RefreshFishUI();
            ResetCard();
        }

        /// <summary>Show the popup in Landscape mode.</summary>
        public void ShowLandscape(LandscapeData data, Action onClose, Action onDropIn, Action onUnequip, Action onNext = null, Action onPrevious = null)
        {
            _mode          = Mode.Landscape;
            _landscapeData = data;
            _onClose       = onClose;
            _onDropIn      = onDropIn;
            _onUnequip     = onUnequip;
            _onNext        = onNext;
            _onPrevious    = onPrevious;

            if (nextButton) nextButton.gameObject.SetActive(onNext != null);
            if (previousButton) previousButton.gameObject.SetActive(onPrevious != null);
            if (nextButtonNonFishTank) nextButtonNonFishTank.gameObject.SetActive(onNext != null);
            if (previousButtonNonFishTank) previousButtonNonFishTank.gameObject.SetActive(onPrevious != null);

            RefreshLandscapeUI();
            ResetCard();
        }

        public void Hide()
        {
            StopCooldownCoroutine();
            if (_mainBgAnim != null) { StopCoroutine(_mainBgAnim); _mainBgAnim = null; }
            if (popupRoot) popupRoot.SetActive(false);
        }

        private void ResetCard()
        {
            popupRoot.SetActive(true);
            LayoutRebuilder.ForceRebuildLayoutImmediate(frame);
            
            fishTankCard.SetActive(_mode == Mode.FishTank);
            fishCard.SetActive(_mode == Mode.Fish);
            landscapeCard.SetActive(_mode == Mode.Landscape);
            
            fishTankGroup.SetActive(_mode == Mode.FishTank);
            nonFishTankGroup.SetActive(_mode != Mode.FishTank);
        }

        // ── Refresh helpers called from AquariumInventoryPanel ────────────────

        public void RefreshFishTank(FishTankData data)   { _tankData = data;       RefreshFishTankUI(); }
        public void RefreshFish(FishData data)           { _fishData = data;       RefreshFishUI(); }
        public void RefreshLandscape(LandscapeData data) { _landscapeData = data;  RefreshLandscapeUI(); }

        /// <summary>
        /// Called each second from AquariumInventoryPanel while FishTank cooldown ticks.
        /// Stops the popup's own coroutine so the panel stays the authoritative source.
        /// </summary>
        public void UpdateCooldown(int seconds)
        {
            StopCooldownCoroutine();
            _cooldownSeconds = seconds;
            SetCooldownLabelText(seconds);
            if (_mode == Mode.FishTank && _tankData != null)
            {
                if (seconds == 0 && progressFill != null) progressFill.fillAmount = 0f;
                RefreshActivateButton();
                progressText.text = $"{_tankData.curStarCore}/{_tankData.starCoreCapacity}";
                var firstStat  = $"{_tankData.curStarCore}/{_tankData.starCoreCapacity}";
                var secondStat = $"{_tankData.curDecorSlot}/{_tankData.decorSlot}";
                RefreshStats(ShopItemType.FishTank, firstStat, secondStat, GetMineSpeedStat(_tankData));
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        //  UI REFRESH
        // ══════════════════════════════════════════════════════════════════════

        private void RefreshFishTankUI()
        {
            var data = _tankData;
            if (data == null) return;

            // Title and name
            if (_titleLocalized != null) _titleLocalized.SetText(data.name);
            else titleText.text = data.name;
            ApplyRarityColors(data.rarity);
            var displayNameFishTank = !string.IsNullOrEmpty(data.displayName) ? data.displayName : data.name;
            if (_itemDisplayNameLocalized != null) _itemDisplayNameLocalized.SetText(displayNameFishTank);
            else itemDisplayName.text = displayNameFishTank;

            // Icon
            var fishTankRarity = RarityHelper.Parse(data.rarity);
            fishTankImage.sprite = fishTankIconConfig.GetSprite(fishTankRarity);
            
            // Decor icon indicator
            fishTankDecorIcon.gameObject.SetActive(data.curDecorSlot > 0);

            // Active dot – sprite depends on the user's subscription benefit and the tank state.
            SetActiveDotFishTank(data);

            // Progress bar
            var fill = data.starCoreCapacity > 0
                ? (float)data.curStarCore / data.starCoreCapacity : 0f;
            progressFill.fillAmount = fill;
            progressText.text = $"{data.curStarCore}/{data.starCoreCapacity}";

            // Stats (2 for FishTank, plus Star Core/minute)
            var firstStat = $"{data.curStarCore}/{data.starCoreCapacity}";
            var secondStat = $"{data.curDecorSlot}/{data.decorSlot}";
            RefreshStats(ShopItemType.FishTank, firstStat, secondStat, GetMineSpeedStat(data));

            RefreshActivateButton();
        }

        /// <summary>Formats <see cref="FishTankManager.GetMineSpeed"/> as "12.34 / s" for the stats row.</summary>
        private static string GetMineSpeedStat(FishTankData data)
        {
            float perSecond = FishTankManager.Instance != null
                ? FishTankManager.Instance.GetMineSpeed(data.id) : 0f;
            return $"{perSecond:0.00}/m";
        }

        /// <summary>
        /// FishTank active dot. Two cases based on the user's subscription benefit:
        /// • Free user: active → active sprite, otherwise inactive sprite.
        /// • Subscriber (benefit): active + mainBackground → mainBg sprite; active only → active
        ///   sprite; otherwise inactive sprite.
        /// The dot is always visible; only the sprite changes.
        /// </summary>
        private void SetActiveDotFishTank(FishTankData tank)
        {
            if (itemActiveDot == null) return;
            itemActiveDot.gameObject.SetActive(true);

            Sprite sprite;
            if (!SubscriptionService.HasBenefit())
                sprite = tank.active ? _spriteActive : _spriteInactive;
            else if (tank.active && tank.mainBackground)
                sprite = _spriteMainBg;
            else if (tank.active)
                sprite = _spriteActive;
            else
                sprite = _spriteInactive;

            itemActiveDot.sprite = sprite;
        }

        private void RefreshFishUI()
        {
            var data = _fishData;
            if (data == null) return;

            var fishName = Helpers.ToTitleCase(Helpers.GetItemName(data.name));
            if (_titleLocalized != null) _titleLocalized.SetText(fishName);
            else titleText.text = fishName;
            ApplyRarityColors(data.rarity);
            if (_itemDisplayNameLocalized != null) _itemDisplayNameLocalized.SetText(data.displayName);
            else itemDisplayName.text = data.displayName;

            // Fish icon — every fish renders through the Spine graphic now. Basic fish (fish1–fish6)
            // share one skeleton (CRT_-_Basic_Fish) and differ only by skin: fishType N selects skin
            // index N-1, i.e. fishType 1 → SKIN_01.
            if (fishSpine)
            {
                fishSpine.skeletonDataAsset = config.GetSpine(data.name);
                fishSpine.Initialize(true);

                if (TryGetBasicFishType(data.name, out int fishType))
                    ApplyBasicFishSkin(fishType);
            }

            // Active dot
            var equipped = data.fishTankId != -1;
            itemActiveDot.sprite = equipped ? _spriteActive : _spriteInactive;

            // Stats (4 for Fish)
            var firstStat = $"{data.bonusRate}%";
            var secondStat = data.weight.ToString();
            var thirdStat = data.fishSize.ToString();
            var forthStat = equipped ? data.fishTankId.ToString() : "none";
            RefreshStats(ShopItemType.Fish, firstStat, secondStat, thirdStat, forthStat);

            // Action button
            equipButton.gameObject.SetActive(!equipped);
            unequipButton.gameObject.SetActive(equipped);
        }

        // Basic fish are named "fish1"…"fish6". Returns true + the 1-based type for those; false otherwise.
        private static bool TryGetBasicFishType(string name, out int fishType)
        {
            fishType = 0;
            if (string.IsNullOrEmpty(name) || !name.StartsWith("fish")) return false;
            if (!int.TryParse(name.Substring(4), out fishType)) return false;
            return fishType >= 1 && fishType <= 6;
        }

        // Basic fish all share the CRT_-_Basic_Fish skeleton and differ only by skin. Its skins list is
        // ordered SKIN_01…SKIN_06, so fishType N maps to skin index N-1 (fishType 1 → SKIN_01, index 0).
        // Select the skin, reset slots to the setup pose so the new attachments take, then play the idle loop.
        private void ApplyBasicFishSkin(int fishType)
        {
            if (fishSpine == null || fishSpine.Skeleton == null) return;

            var skeletonData = fishSpine.Skeleton.Data;
            var skins = skeletonData.Skins;
            if (skins != null && skins.Count > 0)
            {
                int index = Mathf.Clamp(fishType - 1, 0, skins.Count - 1);
                fishSpine.Skeleton.SetSkin(skins.Items[index]);
                fishSpine.Skeleton.SetSlotsToSetupPose();
            }

            if (skeletonData.FindAnimation("Idle") != null)
                fishSpine.AnimationState.SetAnimation(0, "Idle", true);

            fishSpine.LateUpdate();
        }

        private void RefreshLandscapeUI()
        {
            var data = _landscapeData;
            if (data == null) return;

            var landscapeName = Helpers.ToTitleCase(data.name);
            if (_titleLocalized != null) _titleLocalized.SetText(landscapeName);
            else titleText.text = landscapeName;
            ApplyRarityColors(data.rarity);
            if (_itemDisplayNameLocalized != null) _itemDisplayNameLocalized.SetText(data.displayName);
            else itemDisplayName.text = data.displayName;

            // Landscape icon
            var scale = RarityHelper.ToSpineScale(data.rarity);
            landscapeSpine.skeletonDataAsset = config.GetSpine(data.name);
            landscapeSpine.Initialize(true);
            landscapeSpine.transform.localScale = new Vector3(scale, scale, 1);

            // Creature overlay
            var hasCreature = data.creature != null && !string.IsNullOrEmpty(data.creature.name);
            creatureSpine.gameObject.SetActive(hasCreature);
            if (hasCreature)
            {
                creatureSpine.skeletonDataAsset = config.GetSpine(data.creature.name);
                creatureSpine.Initialize(true);
            }

            // Active dot
            var equipped = data.fishTankId != -1;
            itemActiveDot.sprite = equipped ? _spriteActive : _spriteInactive;

            // Stats (3 for Landscape)
            var firstStat  = $"{data.bonusRate}%";
            var secondStat  = data.weight.ToString();
            var thirdStat = equipped ? data.fishTankId.ToString() : "none";
            RefreshStats(ShopItemType.Landscape, firstStat, secondStat, thirdStat);

            // Action button
            equipButton.gameObject.SetActive(!equipped);
            unequipButton.gameObject.SetActive(equipped);
        }

        // ── Activate button refresh (FishTank only) ────────────────────────────
        
        private void RefreshStats(
            ShopItemType type, 
            string firstStat, string secondStat, 
            string thirdStat = null, string forthStat = null
            )
        {
            var label1 = Helpers.GetStat1Label(type);
            var label2 = Helpers.GetStat2Label(type);
            var label3 = Helpers.GetStat3Label(type);
            var label4 = Helpers.GetStat4Label(type);

            var label1Key = Helpers.GetStat1LabelKey(type);
            var label2Key = Helpers.GetStat2LabelKey(type);
            var label3Key = Helpers.GetStat3LabelKey(type);
            var label4Key = Helpers.GetStat4LabelKey(type);

            var icon1 = GetStatIcon(label1);
            var icon2 = GetStatIcon(label2);
            var icon3 = GetStatIcon(label3);
            var icon4 = GetStatIcon(label4);

            // Clear item in stat area
            foreach (Transform child in statsArea)
            {
                Destroy(child.gameObject);
            }

            // Create stats prefab
            switch (type)
            {
                case ShopItemType.FishTank:
                    // Capacity - Decor Slot
                    var ftStat1 = Instantiate(statDoublePrefab, statsArea).GetComponent<StatDouble>();
                    ftStat1.SetStat(label1Key, icon1, firstStat, label2Key, null, secondStat);
                    // Star Core / minute
                    var ftStat2 = Instantiate(statSinglePrefab, statsArea).GetComponent<StatSingle>();
                    ftStat2.SetStat(label3Key, icon3, thirdStat);
                    break;
                case ShopItemType.Fish:
                    // Bonus Rate - Decor Weight
                    var fStat1 = Instantiate(statDoublePrefab, statsArea).GetComponent<StatDouble>();
                    fStat1.SetStat(label1Key, icon1, firstStat, label2Key, icon2, secondStat);
                    // Fish Size - Fish Tank
                    var fStat2 = Instantiate(statDoublePrefab, statsArea).GetComponent<StatDouble>();
                    fStat2.SetStat(label3Key, icon3, thirdStat, label4Key, icon4, forthStat);
                    break;
                case ShopItemType.Landscape:
                    // Bonus Rate - Decor Weight
                    var lsStat1 = Instantiate(statDoublePrefab, statsArea).GetComponent<StatDouble>();
                    lsStat1.SetStat(label1Key, icon1, firstStat, label2Key, icon2, secondStat);
                    // Fish Tank
                    var lsStat2 = Instantiate(statDoublePrefab, statsArea).GetComponent<StatDouble>();
                    lsStat2.SetStat(label3Key, icon3, thirdStat);
                    break;
            }
        }

        // Resolve a stat's icon, hiding the "Fish Tank" stat's icon (return null) so it isn't shown.
        private Sprite GetStatIcon(string label)
        {
            if (string.IsNullOrEmpty(label) || label == Helpers.GetStat3Label(ShopItemType.Landscape)) return null;
            return iconConfig.GetIcon(label);
        }

        private void RefreshActivateButton()
        {
            if (_tankData == null) return;

            bool cooldownOn = _cooldownSeconds > 0;

            // activeStateTxt: amber when actionable, grey while on cooldown.
            if (activeStateTxt != null)
                activeStateTxt.color = cooldownOn ? CooldownStateColor : ActiveStateColor;

            // activeToggle is only actionable off cooldown — hide it during cooldown, show otherwise.
            if (activeToggle != null)
                activeToggle.gameObject.SetActive(!cooldownOn);

            // The "set as background" control is only meaningful when the user can have more than
            // one active tank and needs to pick which one is the background. Show it only for a
            // subscriber whose tank is currently active; a free user (single active tank that is
            // always the background) never sees it. Toggle the mainBg container's visibility before
            // syncing so the switch visual updates while its GameObject is active.
            if (mainBg)
            {
                bool showMainBg = SubscriptionService.HasBenefit() && _tankData.active;
                // During tutorial, hide MainBg to keep the layout consistent
                // so the spotlight aligns correctly with the DecorateButton.
                if (UserService.Instance != null && UserService.Instance.TutorialSubState < TutorialSubState.Done)
                    showMainBg = false;
                if (_popupJustOpened)
                {
                    // Popup just appeared — snap to the correct state, no reveal animation.
                    _mainBgDesired = showMainBg;
                    SetMainBgVisible(showMainBg, animate: false);
                }
                else if (showMainBg != _mainBgDesired)
                {
                    // State changed while the popup is open (user toggled active) — animate the
                    // reveal/collapse so the card height eases instead of snapping.
                    _mainBgDesired = showMainBg;
                    SetMainBgVisible(showMainBg, animate: true);
                }
            }
            _popupJustOpened = false;

            // Reflect the active + background state on the toggles and their switch visuals
            // (SetIsOnWithoutNotify → doesn't fire the onValueChanged handlers).
            SyncActiveToggle();
            SyncMainBgToggle();

            // The skip button is shown only during cooldown, hidden when the tank is active or inactive.
            activateButton.gameObject.SetActive(cooldownOn);

            if (cooldownOn)
                SetCooldownLabelText(_cooldownSeconds);
        }

        // ── mainBg reveal animation ────────────────────────────────────────────

        // Resolve mainBg's RectTransform once and cache its expanded target height. The height is
        // read from the LayoutElement's preferredHeight when present (its authored 142.5 survives as
        // plain data even though the layout, with Control Child Size Height off, drives rect.height
        // instead). A CanvasGroup is optional — if the prefab has one we also fade the content.
        private bool EnsureMainBgRefs()
        {
            if (_mainBgRect != null) return true;
            if (mainBg == null) return false;

            _mainBgRect = (RectTransform)mainBg.transform;

            _mainBgFullHeight = MainBgFullHeight;
            if (mainBg.TryGetComponent(out LayoutElement layout) && layout.preferredHeight > 1f)
                _mainBgFullHeight = layout.preferredHeight;

            // Collapsed height = -parent spacing, so a hidden-but-active mainBg cancels the extra
            // gap the VerticalLayoutGroup would otherwise reserve for it (see the field comment).
            // Falls back to 0 if the parent isn't a Horizontal/VerticalLayoutGroup.
            _mainBgCollapsedHeight = 0f;
            if (_mainBgRect.parent != null &&
                _mainBgRect.parent.TryGetComponent(out HorizontalOrVerticalLayoutGroup group))
                _mainBgCollapsedHeight = -group.spacing;

            mainBg.TryGetComponent(out _mainBgGroup);   // optional fade
            return true;
        }

        private void SetMainBgHeight(float height)
        {
            var size = _mainBgRect.sizeDelta;
            size.y = height;
            _mainBgRect.sizeDelta = size;
        }

        // Frame (the visible card) is a VerticalLayoutGroup with "Control Child Size Height" OFF, so
        // it sizes FishTankGroup by reading its sizeDelta — but that value is only written by
        // FishTankGroup's own ContentSizeFitter during its rebuild. A single ForceRebuildLayoutImmediate
        // on the frame can therefore read a one-pass-stale inner height and snap a frame later (an
        // intermittent size pop mid-animation). Rebuild the inner group first so its size is settled,
        // then rebuild the outer frame so it reads the correct value in the same frame.
        private void RebuildCardLayout()
        {
            if (fishTankGroup != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)fishTankGroup.transform);
            if (frame != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(frame);
        }

        // Show or hide mainBg. animate:false snaps to the state (used on first open);
        // animate:true eases the height (+ optional alpha) so the card doesn't jump.
        private void SetMainBgVisible(bool show, bool animate)
        {
            if (mainBg == null) return;

            // No refs available (mainBg missing) → just snap active state.
            if (!EnsureMainBgRefs())
            {
                if (mainBg.activeSelf != show) mainBg.SetActive(show);
                LayoutRebuilder.ForceRebuildLayoutImmediate(frame);
                return;
            }

            // mainBg stays active for its whole lifetime; hidden = collapsed height + alpha 0. Never
            // SetActive(false) — that would pop the layout by one spacing step (see field comment).
            if (!mainBg.activeSelf) mainBg.SetActive(true);

            if (_mainBgAnim != null) { StopCoroutine(_mainBgAnim); _mainBgAnim = null; }

            if (!animate)
            {
                SetMainBgHeight(show ? _mainBgFullHeight : _mainBgCollapsedHeight);
                if (_mainBgGroup != null)
                {
                    _mainBgGroup.alpha          = show ? 1f : 0f;
                    _mainBgGroup.interactable   = show;
                    _mainBgGroup.blocksRaycasts = show;
                }
                RebuildCardLayout();
                return;
            }

            _mainBgAnim = StartCoroutine(AnimateMainBg(show));
        }

        private IEnumerator AnimateMainBg(bool show)
        {
            // mainBg stays active throughout; hidden is height=_mainBgCollapsedHeight (= -spacing),
            // never SetActive(false) — that would pop the card by one spacing step (see field comment).
            // Start from the live height/alpha, so a toggle that interrupts a running animation
            // continues seamlessly from where it is instead of snapping to an endpoint.
            float fromH = _mainBgRect.sizeDelta.y;
            float toH   = show ? _mainBgFullHeight : _mainBgCollapsedHeight;
            float fromA = _mainBgGroup != null ? _mainBgGroup.alpha : 1f;
            float toA   = show ? 1f : 0f;

            if (_mainBgGroup != null)
            {
                _mainBgGroup.interactable   = false;          // no taps mid-transition
                _mainBgGroup.blocksRaycasts = show;
            }

            // Sample BEFORE advancing t, so frame 1 renders exactly fromH. StartCoroutine runs this
            // body synchronously on the tap frame, where Time.unscaledDeltaTime is the *previous*
            // frame's duration (often a large spike in the editor after an idle/GC/click frame).
            // Advancing t first would make frame 1 jump far along the ease — the "scale dài ra" pop.
            // The per-frame delta is also clamped so a mid-anim hitch can't snap the height forward.
            float t = 0f;
            while (true)
            {
                float k = Mathf.Clamp01(t / MainBgAnimDuration);
                float e = k * k * (3f - 2f * k);              // smoothstep easing
                SetMainBgHeight(Mathf.Lerp(fromH, toH, e));
                if (_mainBgGroup != null) _mainBgGroup.alpha = Mathf.Lerp(fromA, toA, e);
                RebuildCardLayout();
                if (k >= 1f) break;
                yield return null;
                t += Mathf.Min(Time.unscaledDeltaTime, MainBgMaxFrameDelta);
            }

            SetMainBgHeight(toH);
            if (_mainBgGroup != null)
            {
                _mainBgGroup.alpha = toA;
                if (show) { _mainBgGroup.interactable = true; _mainBgGroup.blocksRaycasts = true; }
            }
            // Do NOT SetActive(false) when collapsed — mainBg stays active at height=-spacing so the
            // layout keeps its footprint continuous (no one-frame spacing pop).
            RebuildCardLayout();
            _mainBgAnim = null;
        }

        // ── Shared helpers ─────────────────────────────────────────────────────

        private void ApplyRarityColors(string rarity)
        {
            if (!RarityHelper.RarityColors.TryGetValue(RarityHelper.Parse(rarity), out var colors)) return;
            itemHeaderBG.color = colors.topColor;
            itemCardBG.color = colors.bodyColor;
        }

        // ── Cooldown coroutine ─────────────────────────────────────────────────

        private IEnumerator CooldownTick()
        {
            while (_cooldownSeconds > 0)
            {
                yield return new WaitForSeconds(1f);
                _cooldownSeconds--;
                SetCooldownLabelText(_cooldownSeconds);
                if (_cooldownSeconds <= 0)
                {
                    _onPassCooldown?.Invoke();
                    yield break;
                }
            }
        }

        private void StopCooldownCoroutine()
        {
            if (_cooldownCoroutine != null)
            {
                StopCoroutine(_cooldownCoroutine);
                _cooldownCoroutine = null;
            }
        }

        private void SetCooldownLabelText(int seconds)
        {
            if (cooldownLabel == null) return;
            var text = FormatCooldown(seconds);
            if (_cooldownLabelLocalized != null) _cooldownLabelLocalized.SetText(text);
            else cooldownLabel.text = text;
        }

        private string FormatCooldown(int seconds)
        {
            if (seconds <= 0) return "";
            int h = seconds / 3600, m = (seconds % 3600) / 60, s = seconds % 60;
            if (h > 0) return LocalizationService.Format("cooldown_hm", h, m);
            if (m > 0) return LocalizationService.Format("cooldown_ms", m, s);
            return $"{s}s";
        }

        // ── Button handlers ────────────────────────────────────────────────────
        
        private float _lastNavTime = 0f;
        private const float NAV_DEBOUNCE = 0.2f;

        private void HandleNext()
        {
            if (Time.unscaledTime - _lastNavTime < NAV_DEBOUNCE) return;
            _lastNavTime = Time.unscaledTime;
            
            VibrationHelper.Vibrate();
            _onNext?.Invoke();
        }

        private void HandlePrevious()
        {
            if (Time.unscaledTime - _lastNavTime < NAV_DEBOUNCE) return;
            _lastNavTime = Time.unscaledTime;
            
            VibrationHelper.Vibrate();
            _onPrevious?.Invoke();
        }

        private void HandleClose()
        {
            VibrationHelper.Vibrate();
            _onClose?.Invoke();
        }

        // activeToggle reflects the tank's active state; flipping it is an activate/deactivate
        // request. Turning an inactive tank on is an activation request. Turning an active tank off
        // is a deactivation request, but only allowed for a non-mainBackground tank (the background
        // tank must stay active); everything else snaps the toggle + switch back to the real state.
        private void OnActiveToggleChanged(bool isOn)
        {
            if (_tankData == null) return;

            if (isOn && !_tankData.active)
            {
                if (activeSwitchCtrl) activeSwitchCtrl.SetState(true);
                LogManager.Log($"[PopupInventory] ACTIVATE tank id={_tankData.id}");
                _onActivate?.Invoke();
            }
            else if (!isOn && _tankData.active && !_tankData.mainBackground)
            {
                if (activeSwitchCtrl) activeSwitchCtrl.SetState(false);
                LogManager.Log($"[PopupInventory] DEACTIVATE tank id={_tankData.id}");
                _onDeactivate?.Invoke();
            }
            else
            {
                SyncActiveToggle();
            }
        }

        // mainBgToggle reflects the tank's mainBackground state; flipping it is a
        // "set as background" request. A tank can be set but not un-set as background, so we
        // only act when it isn't already the background; any other change snaps back.
        private void OnMainBgToggleChanged(bool isOn)
        {
            if (_tankData == null) return;

            if (isOn && !_tankData.mainBackground)
            {
                if (mainBgSwitchCtrl) mainBgSwitchCtrl.SetState(true);
                LogManager.Log($"[PopupInventory] SET BACKGROUND tank id={_tankData.id}");
                _onSetBackground?.Invoke();
            }
            else
            {
                SyncMainBgToggle();
            }
        }

        // Sync the active toggle + its switch visual to the real tank state without firing
        // onValueChanged (used on refresh and to revert a disallowed toggle change). Only snaps
        // the switch when it actually differs, so the SetState slide started by the user's tap
        // isn't cut short by the refresh that immediately follows activation.
        private void SyncActiveToggle()
        {
            bool active = _tankData != null && _tankData.active;
            bool changed = activeToggle != null && activeToggle.isOn != active;
            if (activeToggle) activeToggle.SetIsOnWithoutNotify(active);
            if (activeSwitchCtrl && changed) activeSwitchCtrl.SetStateImmediate(active);
        }

        // Sync the background toggle + its switch visual to the real tank state without firing
        // onValueChanged. Only snaps the switch when it differs (see SyncActiveToggle).
        private void SyncMainBgToggle()
        {
            bool mainBackground = _tankData != null && _tankData.mainBackground;
            bool changed = mainBgToggle != null && mainBgToggle.isOn != mainBackground;
            if (mainBgToggle) mainBgToggle.SetIsOnWithoutNotify(mainBackground);
            if (mainBgSwitchCtrl && changed) mainBgSwitchCtrl.SetStateImmediate(mainBackground);
        }

        private void HandleActivateOrSkip()
        {
            if (_tankData == null) return;
            VibrationHelper.Vibrate();
            LogManager.Log($"[PopupInventory] SKIP ads – tankId={_tankData.id}");  
            _onSkipAds?.Invoke(); 
        }

        private void HandleAction()
        {
            VibrationHelper.Vibrate();
            if (_mode == Mode.Fish && _fishData != null)
            {
                if (_fishData.fishTankId == -1)
                { LogManager.Log($"[PopupInventory] DROP IN fishId={_fishData.id}"); _onDropIn?.Invoke(); }
                else
                { LogManager.Log($"[PopupInventory] UNEQUIP fishId={_fishData.id}"); _onUnequip?.Invoke(); }
            }
            else if (_mode == Mode.Landscape && _landscapeData != null)
            {
                if (_landscapeData.fishTankId == -1)
                { LogManager.Log($"[PopupInventory] DROP IN landscapeId={_landscapeData.id}"); _onDropIn?.Invoke(); }
                else
                { LogManager.Log($"[PopupInventory] UNEQUIP landscapeId={_landscapeData.id}"); _onUnequip?.Invoke(); }
            }
        }
    }
}

