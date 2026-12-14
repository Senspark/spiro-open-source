using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Localization;
using Spiro.Shared;

namespace Spiro.Inventory
{
    /// <summary>
    /// Cell prefab renderer for a single inventory item (FishTank / Fish / Landscape).
    /// Mirrors: InventoryItem.tsx
    ///
    /// Prefab path: Resources/Prefabs/Inventory/InventoryItemCell
    /// Attach to:   the root of the InventoryItemCell prefab.
    ///
    /// The Button on this root GameObject is self-wired in Awake().
    /// InventoryItemBuilder creates the full prefab hierarchy and assigns all refs below.
    /// </summary>
    public class InventoryItemCell : MonoBehaviour
    {
        // ── Sub-object refs (wired by InventoryItemBuilder) ───────────────────
        [Header("Backgrounds")]
        public Image backgroundImage;     // Background – rarity colour fill
        public Image headerImage;         // Header     – rarity ID colour strip

        [Header("Texts")]
        public TMP_Text nameText;         // Header/NameText – item.displayName

        [Header("Item Art")]
        public Image itemImage;           // ItemImage     – main item sprite
        public Image creatureImage;       // CreatureImage – Landscape creature (bottom-right)

        [Header("Status Dots")]
        public Image activeDot;           // ActiveDot – icon_status_active / _inactive
        public Image decorDot;            // DecorDot  – icon_decor_fishTank (FishTank only)
        public GameObject redDot;         // RedDot – notification indicator

        [Header("Progress Bar (FishTank only)")]
        public GameObject progressBarRoot;
        public Image      progressFill;
        public TMP_Text   progressText;   // "curStarCore/starCoreCapacity"

        [Header("Bonus Rate (Fish / Landscape only)")]
        public GameObject bonusRateRoot;  // BonusRate container – hidden by default
        public Image      bonusRateIcon;  // StarCoreIcon inside BonusRate
        public TMP_Text   bonusRateText;  // "+{bonusRate}%" label

        [Header("Selection")]
        public GameObject selectionBorderGO; // SelectionBorder – frame_selector; shown when selected in DropIn

        [Header("Refactor")]
        [SerializeField] private FishTankIconConfig fishTankIconConfig;

        // ── Sprites (loaded once, cached) ─────────────────────────────────────
        private static Sprite _spriteActive;
        private static Sprite _spriteInactive;
        private static Sprite _spriteMainBg;
        private static Sprite _spriteDecor;
        private static Sprite _spriteProgressOff;
        private static Sprite _spriteProgressOn;
        private static Sprite _spriteStarCore;

        // ── Runtime data ──────────────────────────────────────────────────────
        private int         _itemId;
        private Action<int> _onPress;
        private LocalizedText _nameLocalized;

        public int ItemId => _itemId;

        // ── Lifecycle ─────────────────────────────────────────────────────────

        private void Awake()
        {
            // Self-wire the Button so a click always calls OnCellClicked.
            // This follows the README rule: components wire their own buttons in Awake().
            var btn = GetComponent<Button>();
            if (btn != null) btn.onClick.AddListener(OnCellClicked);

            _nameLocalized = nameText != null ? nameText.GetComponent<LocalizedText>() : null;

            // Cache shared sprites. Paths (case-sensitive) live in ResourcesPath.Icon / .Frame.
            if (_spriteActive      == null) _spriteActive      = ResourcesLoader.LoadSprite(ResourcesPath.Icon.StatusActive);
            if (_spriteInactive    == null) _spriteInactive    = ResourcesLoader.LoadSprite(ResourcesPath.Icon.StatusInactive);
            if (_spriteMainBg      == null) _spriteMainBg      = ResourcesLoader.LoadSprite(ResourcesPath.Icon.StatusMainBg);
            if (_spriteDecor       == null) _spriteDecor       = ResourcesLoader.LoadSprite(ResourcesPath.Icon.DecorFishtank);
            if (_spriteProgressOff == null) _spriteProgressOff = ResourcesLoader.LoadSprite(ResourcesPath.Frame.ProgressOff);
            if (_spriteProgressOn  == null) _spriteProgressOn  = ResourcesLoader.LoadSprite(ResourcesPath.Frame.ProgressOn);
            if (_spriteStarCore    == null) _spriteStarCore    = ResourcesLoader.LoadSprite(ResourcesPath.Icon.StarCore);
        }

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>
        /// Populate this cell with inventory item data.
        /// <paramref name="itemData"/> must be FishTankData, FishData, or LandscapeData.
        /// </summary>
        public void SetData(object itemData, Action<int> onPress)
        {
            _onPress = onPress;

            if (itemData is FishTankData tank)
            {
                _itemId = tank.id;
                SetupAsFishTank(tank);
            }
            else if (itemData is FishData fish)
            {
                _itemId = fish.id;
                SetupAsFish(fish);
            }
            else if (itemData is LandscapeData land)
            {
                _itemId = land.id;
                SetupAsLandscape(land);
            }
            else
            {
                LogManager.LogWarning("[InventoryItemCell] Unknown itemData type: " + itemData?.GetType());
            }
        }

        // ── Setup by type ─────────────────────────────────────────────────────

        private void SetupAsFishTank(FishTankData tank)
        {
            ApplyRarityColors(tank.rarity);
            SetName(tank.displayName);

            // React: getImage(`icon_fishTank`) — getImageId() always returns 0 for FishTank,
            //        so no number suffix is appended. ⚠️ Filename is icon_fishtank (lowercase 't').
            var fishTankRarity = RarityHelper.Parse(tank.rarity);
            var sprite = fishTankIconConfig.GetSprite(fishTankRarity);
            SetItemImage(sprite);

            SetActiveDotFishTank(tank);

            // Decor dot – shown when curDecorSlot > 0
            if (decorDot != null)
            {
                decorDot.gameObject.SetActive(tank.curDecorSlot > 0);
                decorDot.sprite = _spriteDecor;
            }

            // Notification dot
            if (redDot != null)
            {
                redDot.SetActive(tank.hasCooldownRedDot || tank.isNew);
            }

            // Progress bar
            if (progressBarRoot != null)
            {
                progressBarRoot.SetActive(true);
                float fraction = tank.starCoreCapacity > 0
                    ? (float)tank.curStarCore / tank.starCoreCapacity
                    : 0f;
                if (progressFill != null)
                {
                    progressFill.sprite     = _spriteProgressOn;
                    progressFill.fillAmount = fraction; // Filled/Horizontal image type
                }
                if (progressText != null)
                    progressText.text = $"{tank.curStarCore}/{tank.starCoreCapacity}";
            }

            // Hide creature image
            if (creatureImage  != null) creatureImage.gameObject.SetActive(false);
            // FishTank never shows bonus rate
            if (bonusRateRoot  != null) bonusRateRoot.SetActive(false);
        }

        private void SetupAsFish(FishData fish)
        {
            ApplyRarityColors(fish.rarity);
            // Display: prefer displayName; fall back to auto-formatting the asset key.
            SetName(!string.IsNullOrEmpty(fish.displayName) ? fish.displayName : SnakeToTitleCase(fish.name));

            // Asset loading always uses the snake_case asset key (fish.name).
            var sprite = LoadFishSprite(fish.name);
            SetItemImage(sprite);

            // Fish always shows active OR inactive dot based on fishTankId
            SetActiveDotUnit(fish.fishTankId >= 0);

            // No decor dot, no progress bar
            if (decorDot        != null) decorDot.gameObject.SetActive(false);
            if (progressBarRoot != null) progressBarRoot.SetActive(false);
            if (creatureImage   != null) creatureImage.gameObject.SetActive(false);
            if (redDot          != null) redDot.SetActive(fish.isNew);

            // Bonus rate — shown for Fish (mirrors: {'bonusRate' in item && <View>…</View>})
            // bonusRate is stored as a decimal fraction (e.g. 0.1 = 10% in React display "+0.1%")
            SetBonusRate(fish.bonusRate);
        }

        private void SetupAsLandscape(LandscapeData land)
        {
            ApplyRarityColors(land.rarity);
            // Display: prefer displayName; fall back to auto-formatting the asset key.
            SetName(!string.IsNullOrEmpty(land.displayName) ? land.displayName : SnakeToTitleCase(land.name));

            // Asset loading always uses the snake_case asset key (land.name).
            var sprite = LoadLandscapeSprite(land.name);
            SetItemImage(sprite);

            // Landscape always shows active OR inactive dot based on fishTankId
            SetActiveDotUnit(land.fishTankId >= 0);

            // No decor dot, no progress bar
            if (decorDot        != null) decorDot.gameObject.SetActive(false);
            if (progressBarRoot != null) progressBarRoot.SetActive(false);
            if (redDot          != null) redDot.SetActive(land.isNew);

            // Creature image: shown if LandscapeData has a creature
            if (creatureImage != null)
            {
                if (land.creature != null && !string.IsNullOrEmpty(land.creature.name))
                {
                    var creatureSprite = LoadCreatureSprite(land.creature.name);
                    creatureImage.sprite = creatureSprite;
                    creatureImage.gameObject.SetActive(creatureSprite != null);
                }
                else
                {
                    creatureImage.gameObject.SetActive(false);
                }
            }

            // Bonus rate — shown for Landscape (mirrors: {'bonusRate' in item && <View>…</View>})
            SetBonusRate(land.bonusRate);
        }

        public void SetSelected(bool selected)
        {
            if (selectionBorderGO != null) selectionBorderGO.SetActive(selected);
        }

        // ── Button click ──────────────────────────────────────────────────────

        public void OnCellClicked()
        {
            // Tutorial check
            if (UserService.Instance != null && 
                UserService.Instance.TutorialSubState > TutorialSubState.ToDecorate &&
                UserService.Instance.TutorialSubState < TutorialSubState.Done)
            {
                return;
            }
            _onPress?.Invoke(_itemId);
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private void ApplyRarityColors(string rarity)
        {
            var r = RarityHelper.Parse(rarity);
            if (!RarityHelper.RarityColors.TryGetValue(r, out var colors)) return;
            headerImage.color = colors.topColor;
            backgroundImage.color = colors.bodyColor;
        }

        private void SetName(string displayName)
        {
            if (_nameLocalized != null) _nameLocalized.SetText(displayName);
            else if (nameText != null) nameText.text = displayName;
        }

        private void SetItemImage(Sprite sprite)
        {
            if (itemImage == null) return;
            if (sprite != null)
            {
                itemImage.sprite  = sprite;
                itemImage.enabled = true;
            }
            else
            {
                itemImage.enabled = false;
            }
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
            if (activeDot == null) return;
            activeDot.gameObject.SetActive(true);

            Sprite sprite;
            if (!Spiro.Shop.SubscriptionService.HasBenefit())
                sprite = tank.active ? _spriteActive : _spriteInactive;
            else if (tank.active && tank.mainBackground)
                sprite = _spriteMainBg;
            else if (tank.active)
                sprite = _spriteActive;
            else
                sprite = _spriteInactive;

            activeDot.sprite = sprite;
        }

        /// <summary>
        /// Fish / Landscape: always shows the dot; sprite toggles between active and inactive.
        /// Mirrors React: {'fishTankId' in item &amp;&amp; (&lt;Image source={active ? icon_status_active : icon_status_inactive} /&gt;)}
        /// </summary>
        private void SetActiveDotUnit(bool active)
        {
            if (activeDot == null) return;
            activeDot.gameObject.SetActive(true);
            activeDot.sprite = active ? _spriteActive : _spriteInactive;
        }

        /// <summary>
        /// Show/hide the BonusRate panel for Fish and Landscape items.
        /// Mirrors React: {'bonusRate' in item} block with icon_star_core + "+{bonusRate}%" text.
        /// bonusRate is stored as a decimal fraction (e.g. 0.1 = displayed as "+0.1%"), matching React.
        /// </summary>
        private void SetBonusRate(float bonusRate)
        {
            if (bonusRateRoot == null) return;
            bonusRateRoot.SetActive(true);
            if (bonusRateIcon != null)
            {
                bonusRateIcon.sprite = _spriteStarCore;
                bonusRateIcon.preserveAspect = true;
            }
            if (bonusRateText != null)
                bonusRateText.text = $"+{bonusRate}%";
        }

        /// <summary>Convert snake_case asset key → "Title Case" for display. E.g. "golden_arowana" → "Golden Arowana".</summary>
        private static string SnakeToTitleCase(string snake)
        {
            if (string.IsNullOrEmpty(snake)) return snake;
            var parts = snake.Split('_');
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].Length > 0)
                    parts[i] = char.ToUpper(parts[i][0]) + parts[i].Substring(1);
            return string.Join(" ", parts);
        }


        /// <summary>
        /// Maps a fish name key (matching React's ImageLoader key) to the correct Unity Resources path.
        /// <paramref name="name"/> must be the snake_case asset key stored in <see cref="FishData.name"/>,
        /// NOT the human-readable display name.
        /// fish1-fish6 → assets/export/fish/Type_X_full
        /// epic fish   → assets/export/fish/epic/<name>
        /// legend      → assets/export/fish/legend/<name>
        /// super legend→ assets/export/fish/super_legend/<name>
        /// </summary>
        private static Sprite LoadFishSprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            // Common fish: fish1 … fish6 → Type_1_full … Type_6_full
            if (name.Length >= 5 && name.StartsWith("fish") && char.IsDigit(name[4]))
            {
                int idx = int.Parse(name.Substring(4)); // "1" … "6"
                var sp = ResourcesLoader.LoadSprite(ResourcesPath.Fish.CellFull(idx));
                if (sp != null) return sp;
            }
            // Epic → Legend → Super-Legend sub-folders (try in rarity order)
            Sprite s;
            s = ResourcesLoader.LoadSprite(ResourcesPath.Fish.CellRarity("epic", name));         if (s != null) return s;
            s = ResourcesLoader.LoadSprite(ResourcesPath.Fish.CellRarity("legend", name));       if (s != null) return s;
            s = ResourcesLoader.LoadSprite(ResourcesPath.Fish.CellRarity("super_legend", name)); if (s != null) return s;
            // Flat fish folder fallback
            s = ResourcesLoader.LoadSprite(ResourcesPath.Fish.CellNamed(name));              if (s != null) return s;
            LogManager.LogWarning($"[InventoryItemCell] Fish sprite not found for name: {name}");
            return null;
        }

        /// <summary>
        /// Maps a landscape name key (matching React's ImageLoader key) to the correct Unity Resources path.
        /// common      → assets/export/landscapes/<name>
        /// legend      → assets/export/landscapes/legend/<name>
        /// super legend→ assets/export/landscapes/super_legend/<name>
        /// Also checks creatures sub-folder for creature items.
        /// </summary>
        private static Sprite LoadLandscapeSprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Sprite s;
            s = ResourcesLoader.LoadSprite(ResourcesPath.Landscape.CellRarity("normal", name));              if (s != null) return s;
            s = ResourcesLoader.LoadSprite(ResourcesPath.Landscape.CellRarity("legend", name));       if (s != null) return s;
            s = ResourcesLoader.LoadSprite(ResourcesPath.Landscape.CellRarity("super_legend", name)); if (s != null) return s;
            s = ResourcesLoader.LoadSprite(ResourcesPath.Creature.Plain(name));               if (s != null) return s;
            LogManager.LogWarning($"[InventoryItemCell] Landscape sprite not found for name: {name}");
            return null;
        }

        /// <summary>
        /// Maps a creature name key to assets/export/creatures/<name>.
        /// Used for the CreatureImage overlay on Landscape cards.
        /// </summary>
        public static Sprite LoadCreatureSprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var s = ResourcesLoader.LoadSprite(ResourcesPath.Creature.Plain(name));
            if (s == null) LogManager.LogWarning($"[InventoryItemCell] Creature sprite not found: {name}");
            return s;
        }
    }
}

