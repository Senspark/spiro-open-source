namespace Spiro.Shared
{
    /// <summary>
    /// Single source of truth for every path passed to <see cref="ResourcesLoader"/>.
    /// Grouped into nested static classes by asset domain so the whole project's
    /// Resources layout can be reviewed and changed from this one file.
    ///
    /// See docs/resources_loading.md for the full design write-up, including
    /// why the "export" and non-"export" fish/landscape conventions below are kept
    /// separate rather than merged (they point at genuinely different folders).
    /// </summary>
    public static class ResourcesPath
    {
        // ── assets/export/icon/... ────────────────────────────────────────────
        public static class Icon
        {
            public const string Fish            = "assets/export/icon/icon_fish";
            public const string Landscape       = "assets/export/icon/icon_landscape";
            public const string Diamond         = "assets/export/icon/icon_diamond";
            public const string FishTank        = "assets/export/icon/icon_fishTank";
            public const string Sneaker         = "assets/export/icon/icon_sneaker";
            public const string Insole          = "assets/export/icon/icon_insole";
            public const string StatusActive    = "assets/export/icon/icon_status_active";
            public const string StatusInactive  = "assets/export/icon/icon_status_inactive";
            public const string StatusMainBg    = "assets/export/icon/icon_status_mainBg";
            public const string DecorFishtank   = "assets/export/icon/icon_decor_fishtank"; // lowercase 't'
            public const string StarCore        = "assets/export/icon/Icon_Star_Core";      // capital I, S, C

            public static string FishTankId(int id) => $"assets/export/icon/icon_fishTank{id}";
            public static string ForType(string typeLower) => $"assets/export/icon/icon_{typeLower}";
        }

        // ── assets/export/button/... ──────────────────────────────────────────
        public static class Button
        {
            public const string OrangeMedium = "assets/export/button/button_orange_medium";
            public const string GreenMedium  = "assets/export/button/button_green_medium";
            public const string YellowMedium = "assets/export/button/button_yellow_medium";
            public const string GreyMedium   = "assets/export/button/button_grey_medium";
            public const string Arrow        = "assets/export/button/button_arrow";
            public const string SwitchOn     = "assets/export/button/button_switch_on";
            public const string SwitchOff    = "assets/export/button/button_switch_off";
            public const string SwitchWay    = "assets/export/button/button_switch_way";
        }

        // ── assets/export/frame/... ───────────────────────────────────────────
        public static class Frame
        {
            public const string ProgressOn      = "assets/export/frame/frame_progress_on";
            public const string ProgressOff     = "assets/export/frame/frame_progress_off";
            public const string TabSelectOn     = "assets/export/frame/frame_tab_select_on";
            public const string TabSelectOff    = "assets/export/frame/frame_tab_select_off";
            public const string RaritySelectOn  = "assets/export/frame/frame_rarity_select_on";
            public const string RaritySelectOff = "assets/export/frame/frame_rarity_select_off";
        }

        // ── Fish sprites ───────────────────────────────────────────────────────
        // Two coexisting conventions — do not merge, they point at different folders.
        public static class Fish
        {
            // "export" convention: Shop, Fusion, PopupInventoryFish.
            public static string Full(int typeIndex)                    => $"assets/export/fish/Type_{typeIndex}_full";
            public static string Rarity(string rarityKey, string name)  => $"assets/export/fish/{rarityKey}/{name}";
            public static string Named(string name)                     => $"assets/export/fish/{name}";
            public static string Anim(string name)                      => $"assets/export/anim/{name}"; // LoadFishSprite fallback

            // non-"export" convention: InventoryItemCell, MeditationLoader (full-body sprite only).
            public static string CellFull(int typeIndex)                   => $"assets/fish/type{typeIndex}/Type_{typeIndex}_full";
            public static string CellRarity(string rarityKey, string name) => $"assets/fish/{rarityKey}/{name}";
            public static string CellNamed(string name)                    => $"assets/fish/{name}";

            // Bubble prefab spawned by the double-tap gesture (see FishBoidManager.SpawnBubble).
            // The prefab must live at Assets/_Project/Resources/assets/fish/Bubble.prefab.
            public const string BubblePrefab = "assets/fish/Bubble";

            // Particle burst spawned when a bubble is popped by a fish (see FishBoidManager.SpawnBubbleEffect).
            // The prefab must live at Assets/_Project/Resources/assets/fish/BubbleEffect.prefab.
            public const string BubbleEffectPrefab = "assets/fish/BubbleEffect";
        }

        // ── Landscape sprites ──────────────────────────────────────────────────
        public static class Landscape
        {
            // "export" convention: Shop, Fusion, PopupInventoryLandscape.
            // Only "legend" / "super_legend" live in a rarity subfolder; common/normal is flat.
            public static string Rarity(string rarityKey, string name) => $"assets/export/landscapes/{rarityKey}/{name}";
            public static string Named(string name)                    => $"assets/export/landscapes/{name}";

            // non-"export" convention: InventoryItemCell. "normal" IS a subfolder here (unlike export).
            public static string CellRarity(string rarityKey, string name) => $"assets/landscapes/{rarityKey}/{name}";
        }

        // ── Creature sprites (landscape overlay creature) ─────────────────────
        public static class Creature
        {
            public static string Export(string name) => $"assets/export/creatures/{name}";
            public static string Plain(string name)  => $"assets/creatures/{name}"; // InventoryItemCell / MeditationLoader
        }

        // ── assets/export/fusion/... ───────────────────────────────────────────
        // Rarity/frame icon keys use fixed abbreviations (sprare, splegend) that don't
        // follow the rarityKey string mechanically, so they're named consts, not a
        // formula-based builder. FusionData.RarityList assigns these directly.
        public static class Fusion
        {
            public const string RarityCommon     = "assets/export/fusion/fusion_rarity_common";
            public const string RarityRare        = "assets/export/fusion/fusion_rarity_rare";
            public const string RaritySuperRare    = "assets/export/fusion/fusion_rarity_sprare";
            public const string RarityEpic        = "assets/export/fusion/fusion_rarity_epic";
            public const string RarityLegend      = "assets/export/fusion/fusion_rarity_legend";
            public const string RaritySuperLegend  = "assets/export/fusion/fusion_rarity_splegend";

            public const string FrameRare        = "assets/export/fusion/fusion_frame_rare";
            public const string FrameSuperRare    = "assets/export/fusion/fusion_frame_sprare";
            public const string FrameEpic        = "assets/export/fusion/fusion_frame_epic";
            public const string FrameLegend      = "assets/export/fusion/fusion_frame_legend";
            public const string FrameSuperLegend  = "assets/export/fusion/fusion_frame_splegend";

            public const string FrameMaterialOn  = "assets/export/fusion/fusion_frame_material_on";
            public const string FrameMaterialOff = "assets/export/fusion/fusion_frame_material_off";
            public const string IconPlus         = "assets/export/fusion/fusion_icon_plus";
            public const string IconBuff         = "assets/export/fusion/fusion_icon_buff";
            public const string TierOn           = "assets/export/fusion/fusion_tier_on";
            public const string TierOff          = "assets/export/fusion/fusion_tier_off";
        }

        // ── Prefabs/... ────────────────────────────────────────────────────────
        public static class Prefab
        {
            public const string InventoryItemCell = "Prefabs/Inventory/InventoryItemCell";
            public const string CheatToneColorUI  = "Prefabs/Cheat/ToneColorUI";
            public const string FusionRow         = "Prefabs/Fusion/FusionRow";
            public const string TabBar            = "Prefabs/Specials/TabBar";
            public const string CheatPanel        = "Prefabs/Cheat/CheatPanel";
            public const string PedestalManager   = "meditation/PedestalManager";

            /// <summary>Prefix under which every popup prefab lives: Resources/Prefabs/Popups/&lt;name&gt;.</summary>
            public const string PopupsRoot = "Prefabs/Popups/";
        }

        // ── audio/... , meditation/Audio/... ──────────────────────────────────
        public static class Audio
        {
            public static string Track(string name)      => $"audio/{name}";
            public static string Meditation(string key)  => $"meditation/Audio/{key}";
        }

        // ── meditation/... (MeditationLoader) ─────────────────────────────────
        public static class Meditation
        {
            public const string CreaturesRoot = "meditation/creatures";

            public static string FishSettingsRoot(string rarity) => $"meditation/fishSettings/{rarity}";
            public static string LandscapesRoot(string rarity)   => $"meditation/landscapes/{rarity}";

            // Fish body-part sprites (base/fin/tail) — meditation-specific, no export equivalent.
            public static string FishBase(int type)             => $"assets/fish/type{type}/Type_{type}_base";
            public static string FishFin(int type, int fin)     => $"assets/fish/type{type}/Type_{type}.{fin}_fin";
            public static string FishTail(int type, int tail)   => $"assets/fish/type{type}/Type_{type}.{tail}_tail";

            public static string TrackIcon(string id)            => $"meditation/sprite/trackIcons/{id}";
            public static string BackgroundFrame(string animPath) => $"assets/animation/{animPath}/0";
        }

        // ── Sound thumbnails (DownloadedTrackItem) ────────────────────────────
        public static class SoundThumbnail
        {
            public static string Icon(string id) => $"assets/soundThumbnail/{id}";
        }

        // ── Setting/Resource legacy folder (DynamicSettingsUI) ────────────────
        // NOTE: root is singular "Resource", not "Resources" — see SettingUI.cs
        // header comment for the rename caveat this preserves.
        public static class Setting
        {
            public const string Buttons = "Resource/button";
            public const string Frames  = "Resource/frame";
            public const string Icons   = "Resource/icon";
        }

        // ── AppConfig.json, RemoteConfigDefault.json ───────────────────────────
        public static class Config
        {
            public const string AppConfig = "AppConfig";
            public const string AppSecrets = "AppSecrets";
            public const string RemoteConfigDefault = "RemoteConfigDefault";
        }

        // ── Localization/<lang>.json, Localization/FontMap.json, Localization/Fonts/<fontAssetName>.asset ────
        public static class Localization
        {
            public static string Language(string code) => $"Localization/{code}";

            // language code -> font asset name map (see Resources/Localization/FontMap.json) —
            // lets multiple languages share one font asset without renaming it per-language.
            public const string FontMap = "Localization/FontMap";

            // fontAssetName here is the font asset's own file name (from FontMap.json), NOT the
            // language code — resolve through FontMap first, see LocalizationService.LoadFontForLanguage.
            public static string Font(string fontAssetName) => $"Localization/Fonts/{fontAssetName}";

            // The single style catalog every font's material variants are generated from at
            // runtime — see LocalizationService.ResolveMaterialVariant. Only these 10 materials
            // need to exist; no font gets its own duplicate set.
            public static string StyleMaterial(string materialSuffix) =>
                $"Fonts & Materials/LiberationSans SDF - {materialSuffix}";
        }
    }
}
