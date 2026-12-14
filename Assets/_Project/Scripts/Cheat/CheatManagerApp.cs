using System;
using System.Collections.Generic;
using UnityEngine;
using Spiro.Notification;
using Spiro.Shared;
using Spiro.Inventory;
using Spiro.Home;
using Spiro.Loading;
using Spiro.Localization;
using Spiro.Shop;
using Utilities;

namespace Spiro.Cheat
{
    // ── Input type for each command row ────────────────────────────────────────

    public enum CheatInputType
    {
        None,                  // Execute button only
        Amount,                // Numeric text field + Execute
        DecimalAmount,         // Decimal (float) text field + Execute
        Text,                  // Free-text (wide) field + Execute
        Toggle,                // On/Off toggle + Execute
        Rarity,                // Rarity dropdown + amount text field + Execute
        RarityWithSize,        // Rarity dropdown + count field + fishSize decimal field + Execute
        AchievementTypeAmount, // AchievementType dropdown + amount text field + Execute
        Language,              // Language dropdown (dynamically loaded) + Execute
        Display,               // Read-only value (from GetValue) — no input, no Execute button
        FtueFlowDropdown,      // FTUE Flow dropdown
        NotificationEvent      // Notification event dropdown + Execute
    }

    // ── Command data ───────────────────────────────────────────────────────────

    public class CheatCommand
    {
        public string         Id;
        public string         Label;
        public string         Group;
        public int            Order;
        public CheatInputType InputType;
        public string         DefaultValue;   // "1000", "false", "common", etc.
        public string         Placeholder;    // hint shown in an empty text field (Text input type)
        public Func<string>   GetValue;       // reads persisted state; overrides DefaultValue when set
        public Action<string, string> Execute; // (inputValue, dropdownValue) => ...
        public string         DropdownFilter; // filter string for dropdowns
    }

    /// <summary>
    /// Singleton that holds all cheat command definitions and FAB visibility state.
    ///
    /// Mirrors the React cheat system in src/cheat/setup.ts.
    ///
    /// Cheats are active only in Editor or Development builds.  To permanently
    /// disable them in production just make sure DEVELOPMENT_BUILD is not set when
    /// building the release APK/IPA, or set <see cref="ForceDisable"/> = true.
    ///
    /// Attach to the CheatPanel prefab root (alongside CheatPanelUI).
    /// </summary>
    public class CheatManagerApp : MonoBehaviour
    {
        // ── Singleton ──────────────────────────────────────────────────────────
        public static CheatManagerApp Instance { get; private set; }

        // ── Production gate ────────────────────────────────────────────────────
        /// <summary>
        /// Hard-disable cheats regardless of build type.
        /// Set this to true before making a store release build.
        /// </summary>
        public static bool ForceDisable = false;

        public static bool CheatsEnabled
        {
            get
            {
                if (ForceDisable) return false;

                return true;
            }
        }

        // ── Key now centralised in SaveManager ────────────────────────────────

        public bool FabVisible
        {
            get => SaveManager.Get<CheatSaveData>().fabVisible;
            set
            {
                var d = SaveManager.Get<CheatSaveData>();
                d.fabVisible = value;
                SaveManager.Save(d);
                SaveManager.Flush();
                OnFabVisibilityChanged?.Invoke(value);
            }
        }

        public event Action<bool> OnFabVisibilityChanged;

        /// <summary>
        /// (commandId, newState) — fired to force a Toggle-type command's row to a specific visual
        /// state regardless of the last tap, e.g. reverting the "tester_mode" switch back to OFF
        /// after a failed start_testing call, or after the boot-time is_ready_test check turns
        /// Tester Mode off behind the panel's back. CheatPanelUI listens and redraws the matching row.
        /// </summary>
        public event Action<string, bool> OnToggleStateChanged;

        // ── Command registry ──────────────────────────────────────────────────
        private readonly List<CheatCommand> _commands = new();
        public IReadOnlyList<CheatCommand> Commands => _commands;

        // ── Color Tone UI (lazy-loaded) ───────────────────────────────────────
        private ColorToneFilterUI _toneColorUI;

        // ── Audio Download Panel (lazy-loaded) ────────────────────────────────
        private AudioDownloadPanel _audioDownloadPanel;

        // ── Lifecycle ─────────────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            gameObject.AddComponent<PerformanceOverlay>();
            RegisterAllCommands();
            LoadCheatState();
            TesterHelper.OnActiveChanged += HandleTesterActiveChanged;
        }

        private void OnDestroy()
        {
            TesterHelper.OnActiveChanged -= HandleTesterActiveChanged;
            if (Instance == this) Instance = null;
        }

        // Forwards a state change TesterHelper made on its own (boot-time is_ready_test turning
        // Tester Mode off, or start_testing resolving) to whichever CheatPanelUI row is showing it.
        private void HandleTesterActiveChanged(bool active) => OnToggleStateChanged?.Invoke("tester_mode", active);

        private void OnUserKicked(bool _) => ResetAllCheatState();

        public void ResetAllCheatState()
        {
            // Reset in-memory cheat toggles
            CheatManager.SetCheatData(new CheatMeditation());
            CheatManager.ForceNoConnection = false;

            // Reset AdsManager in-memory state to defaults
            if (AdsManager.Instance != null)
            {
                AdsManager.Instance.RewardedEnable = true;
                AdsManager.Instance.ToggleBanner(true);
            }

            // Undo the "Become Premium/Free User" session-only override, if it was on
            SubscriptionService.Instance?.CheatClearBenefitOverride();

            // Clear cheat and ads-cheat state
            var cheatData = SaveManager.Get<CheatSaveData>();
            cheatData.cheatTimeMeditation = false;
            cheatData.cheatBackground     = false;
            cheatData.cheatPedestal       = false;
            cheatData.cheatDecor          = false;
            cheatData.cheatScaleFish      = false;
            cheatData.cheatShuffle        = false;
            cheatData.cheatAchievement    = false;
            cheatData.cheatNotificationOffsetSeconds = 0;
            cheatData.fabVisible          = false;
            cheatData.fabPosX             = null;
            cheatData.fabPosY             = null;
            cheatData.funnelTrackingIntervalSeconds = null;
            SaveManager.Save(cheatData);
            FunnelTrackingService.Instance.SetTrackingInterval(
                FunnelTrackingService.DefaultTrackingIntervalSeconds);

            var adsData = SaveManager.Get<ShopAdsSaveData>();
            adsData.adsRewardedEnabled = true;
            adsData.adsTestMode        = false;
            SaveManager.Save(adsData);

            SaveManager.Flush();

            // Hide panel overlay and FAB
            GetComponent<CheatPanelUI>()?.HidePanel();
            OnFabVisibilityChanged?.Invoke(false);
        }

        private void ResetTutorialState()
        {
            if (UserService.Instance == null) return;
            
            UserService.Instance.TutorialMainState = TutorialMainState.Tutorial1;
            UserService.Instance.TutorialSubState = TutorialSubState.HomePanel1;
            UserService.Instance.FusionTutorialMainState = FusionTutorialMainState.NotShow;
            UserService.Instance.FusionTutorialSubState = FusionTutorialSubState.ReadyToShowHome;

            var d = SaveManager.Get<TutorialSaveData>();
            d.mainState       = TutorialMainState.Tutorial1;
            d.subState        = TutorialSubState.HomePanel1;
            d.fusionMainState = FusionTutorialMainState.NotShow;
            d.fusionSubState  = FusionTutorialSubState.ReadyToShowHome;
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        private void LoadCheatState()
        {
            var d = SaveManager.Get<CheatSaveData>();
            CheatManager.SetCheatData(new CheatMeditation
            {
                cheatTimeMeditation = d.cheatTimeMeditation,
                cheatBackground     = d.cheatBackground,
                cheatPedestal       = d.cheatPedestal,
                cheatDecor          = d.cheatDecor,
                cheatScaleFish      = d.cheatScaleFish,
                cheatShuffle        = d.cheatShuffle,
                cheatNotificationOffsetSeconds = d.cheatNotificationOffsetSeconds,
            });

            // Re-apply the persisted funnel tick override; null just leaves the service default.
            if (d.funnelTrackingIntervalSeconds.HasValue)
                FunnelTrackingService.Instance.SetTrackingInterval(d.funnelTrackingIntervalSeconds.Value);
        }

        // ── Registration helper ───────────────────────────────────────────────

        private void Register(string id, string label, string group, int order,
            CheatInputType inputType, string defaultValue,
            Action<string, string> execute, string dropdownFilter = null)
        {
            _commands.Add(new CheatCommand
            {
                Id             = id,
                Label          = label,
                Group          = group,
                Order          = order,
                InputType      = inputType,
                DefaultValue   = defaultValue,
                Execute        = execute,
                DropdownFilter = dropdownFilter
            });
        }

        // ── Quick alert helper (mirrors showSuccess in React) ─────────────────

        public event Action<string> OnCommandSuccess;

        /// <summary>(title, message) — raised for failures that need a blocking dialog, not a toast.</summary>
        public event Action<string, string> OnCommandError;

        private void Success(string msg)
        {
            LogManager.Log($"[Cheat] ✅ {msg}");
            OnCommandSuccess?.Invoke(msg);
        }

        private void Error(string title, string message)
        {
            LogManager.LogWarning($"[Cheat] ❌ {title}: {message}");
            OnCommandError?.Invoke(title, message);
        }

        // ── All command registrations (mirrors setup.ts) ──────────────────────

        private void RegisterAllCommands()
        {
            // ── Resources ────────────────────────────────────────────────────
            // Add Star Core only tops up the wallet balance — it deliberately skips
            // FishTankManager.IncreaseStarCore (fish tank capacity is a separate pool
            // this cheat shouldn't touch). Pushing to the server ranking plus the
            // balance change (which drives the local leaderboard refresh via
            // BalancesManager.OnBalanceChanged -> LeaderboardManager.HandleBalanceChanged)
            // is enough to update ranking and leaderboard; achievement trackers still
            // follow the balance the same way the real award path does.
            Register("add_starcore", "Add Star Core", "Resources", 0,
                CheatInputType.Amount, "1000",
                (val, _) =>
                {
                    int v = ParseInt(val, 0);
                    if (v <= 0) { Success("Enter an amount greater than 0."); return; }

                    if (ServerApiCall.Instance != null)
                        ServerApiCall.Instance.Push<bool>("push_ranking", new { starCore = (long)v });

                    if (BalancesManager.Instance != null)
                        BalancesManager.Instance.StarCore += v;

                    int totalStarCore = (int)(BalancesManager.Instance?.StarCore ?? 0);
                    AchievementManager.Instance?.SetPersonalBest(AchievementType.StarCoreRecord, totalStarCore);
                    AchievementManager.Instance?.UpdatePerDayRecord(AchievementType.StarCoreRecordDay, v);
                    AchievementManager.Instance?.SetReward(AchievementType.CoreHunter, totalStarCore);

                    Success($"Added {v} Star Core!");
                });

            Register("add_zenpoint", "Add Zen Point", "Resources", 1,
                CheatInputType.Amount, "1000",
                (val, _) =>
                {
                    int v = ParseInt(val, 0);
                    if (BalancesManager.Instance != null) BalancesManager.Instance.ZenPoint += v;
                    Success($"Added {v} Zen Point!");
                });

            Register("add_token", "Add Token", "Resources", 2,
                CheatInputType.Amount, "1000",
                (val, _) =>
                {
                    int v = ParseInt(val, 0);
                    if (BalancesManager.Instance != null) BalancesManager.Instance.Token += v;
                    Success($"Added {v} Token!");
                });

            // ── Zen Level ────────────────────────────────────────────────────
            Register("set_zen_sub_level", "Set Sub-Level (1-21)", "Zen Level", 0,
                CheatInputType.Amount, "1",
                (val, _) =>
                {
                    int sub = ParseInt(val, 1);
                    if (sub < ZenLevelConfig.MinSubLevel || sub > ZenLevelConfig.MaxSubLevel)
                    {
                        Error("Invalid Sub-Level", $"Enter a sub-level between {ZenLevelConfig.MinSubLevel} and {ZenLevelConfig.MaxSubLevel}.");
                        return;
                    }
                    SpiritLevelManager.Instance?.CheatSetSubLevel(sub);
                    Success($"Zen Level set to {ZenLevelConfig.GetLocalizedSubName(sub)} (Sub-Level {sub})!");
                });
            _commands[^1].GetValue = () => (SpiritLevelManager.Instance?.SubLevel ?? 1).ToString();

            Register("set_zen_main_level", "Set Main Level (1-7)", "Zen Level", 1,
                CheatInputType.Amount, "1",
                (val, _) =>
                {
                    int main = ParseInt(val, 1);
                    if (main < ZenLevelConfig.MinMainLevel || main > ZenLevelConfig.MaxMainLevel)
                    {
                        Error("Invalid Main Level", $"Enter a main level between {ZenLevelConfig.MinMainLevel} and {ZenLevelConfig.MaxMainLevel}.");
                        return;
                    }
                    SpiritLevelManager.Instance?.CheatSetMainLevel(main);
                    Success($"Zen Level set to {ZenLevelConfig.GetLocalizedMainName(main)} (Main Level {main})!");
                });
            _commands[^1].GetValue = () => (SpiritLevelManager.Instance?.MainLevel ?? 1).ToString();

            Register("add_cumulative_zenpoint", "Add Cumulative ZP", "Zen Level", 2,
                CheatInputType.Amount, "500",
                (val, _) =>
                {
                    long v = ParseLong(val, 0);
                    if (v == 0) { Success("Enter an amount other than 0."); return; }
                    SpiritLevelManager.Instance?.CheatAddCumulativeZenPoint(v);
                    Success($"Added {v} Cumulative Zen Point! (Total: {SpiritLevelManager.Instance?.CumulativeZenPoint})");
                });

            Register("set_cumulative_zenpoint", "Set Cumulative ZP", "Zen Level", 3,
                CheatInputType.Amount, "0",
                (val, _) =>
                {
                    long v = ParseLong(val, 0);
                    SpiritLevelManager.Instance?.CheatSetCumulativeZenPoint(v);
                    Success($"Cumulative Zen Point set to {v}!");
                });
            _commands[^1].GetValue = () => (SpiritLevelManager.Instance?.CumulativeZenPoint ?? 0).ToString();

            Register("set_current_rp", "Set Current RP", "Zen Level", 4,
                CheatInputType.Amount, "50",
                (val, _) =>
                {
                    float v = ParseFloat(val, 0f);
                    SpiritLevelManager.Instance?.CheatSetCurrentRP(v);
                    Success($"Current RP set to {v:F1}!");
                });
            _commands[^1].GetValue = () => Mathf.RoundToInt(SpiritLevelManager.Instance?.CurrentRP ?? 0f).ToString();

            Register("simulate_inactivity_rp_decay", "Simulate Inactivity (RP Decay)", "Zen Level", 5,
                CheatInputType.Amount, "3",
                (val, _) =>
                {
                    int days = ParseInt(val, 3);
                    if (days <= 0) { Success("Enter days > 0."); return; }
                    SpiritLevelManager.Instance?.CheatSimulateInactivityDays(days);
                    Success($"Simulated {days} days of inactivity! Current RP: {SpiritLevelManager.Instance?.CurrentRP:F1}");
                });

            Register("reset_zen_level", "Reset Zen Level & RP", "Zen Level", 6,
                CheatInputType.None, null,
                (_, _) =>
                {
                    SpiritLevelManager.Instance?.ClearData();
                    Success("Zen Level and RP reset to default (Level 1, RP 0)!");
                });

            // ── Ads Control ──────────────────────────────────────────────────
            Register("toggle_rewarded_ads", "Rewarded Ads On/Off", "Ads Control", 1,
                CheatInputType.Toggle, "true",
                (val, _) =>
                {
                    bool on = val == "true";
                    var d = SaveManager.Get<ShopAdsSaveData>();
                    d.adsRewardedEnabled = on;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    if (AdsManager.Instance != null) AdsManager.Instance.RewardedEnable = on;
                    Success($"Rewarded Ads {(on ? "Enabled" : "Disabled")}!");
                });
            _commands[^1].GetValue = () => SaveManager.Get<ShopAdsSaveData>().adsRewardedEnabled ? "true" : "false";

            Register("toggle_test_ads", "Test Ads Mode (restart)", "Ads Control", 4,
                CheatInputType.Toggle, "false",
                (val, _) =>
                {
                    bool on = val == "true";
                    var d = SaveManager.Get<ShopAdsSaveData>();
                    d.adsTestMode = on;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    Success(on ? "Test ads ON — restart app to apply!" : "Test ads OFF — restart to apply!");
                });
            _commands[^1].GetValue = () => SaveManager.Get<ShopAdsSaveData>().adsTestMode ? "true" : "false";

            // Dev-only diagnostic — never registered in store-release builds. AppLovin's debugger
            // activities have also been hardened against a restore-after-process-death crash;
            // see the matching entries in Assets/Plugins/Android/AndroidManifest.xml.
            if (!AppConfig.IsProd)
            {
                Register("show_mediation_debugger", "Show Mediation Debugger", "Ads Control", 5,
                    CheatInputType.None, null,
                    (_, _) =>
                    {
                        MaxSdk.ShowMediationDebugger();
                        Success("Mediation Debugger opened!");
                    });
            }

            // ── Notification ─────────────────────────────────────────────────
            Register("send_feature_notification", "Test Event", "Notification", 0,
                CheatInputType.NotificationEvent, "",
                (val, _) =>
                {
                    if (string.IsNullOrEmpty(val)) return;
                    string preview = Spiro.Notification.NotificationManager.Instance?.CheatSendFeature(val);
                    if (!string.IsNullOrEmpty(preview))
                    {
                        if (preview.StartsWith("[Bỏ qua]"))
                        {
                            Error("Notification Skipped", preview);
                        }
                        else
                        {
                            Success($"[Firing in 10s]:\n{preview}");
                        }
                    }
                    else
                    {
                        Success($"Scheduled notification: {val}");
                    }
                });

            Register("send_all_feature_messages", "Test All Texts", "Notification", 1,
                CheatInputType.NotificationEvent, "",
                (val, _) =>
                {
                    if (string.IsNullOrEmpty(val)) return;
                    Spiro.Notification.NotificationManager.Instance?.CheatSendAllMessages(val);
                    Success($"Scheduled ALL texts for {val}!");
                });

            Register("cheat_notification_offset", "Fast-Forward Notifs (HH:mm:ss)", "Notification", 2,
                CheatInputType.Text, "07:59:50",
                (val, _) =>
                {
                    if (TimeSpan.TryParse(val, out TimeSpan ts))
                    {
                        int totalSeconds = (int)ts.TotalSeconds;
                        CheatManager.NotificationOffsetSeconds = totalSeconds;
                        var d = SaveManager.Get<CheatSaveData>();
                        d.cheatNotificationOffsetSeconds = totalSeconds;
                        SaveManager.Save(d);
                        SaveManager.Flush();
                        Spiro.Notification.NotificationManager.Instance?.CheatRefreshFeatureEvents();
                        Success($"Notification time offset set to {val} ({totalSeconds}s).");
                    }
                    else
                    {
                        Error("Invalid Format", "Please use HH:mm:ss (e.g., 07:59:50).");
                    }
                });
            _commands[^1].GetValue = () => TimeSpan.FromSeconds(SaveManager.Get<CheatSaveData>().cheatNotificationOffsetSeconds).ToString(@"hh\:mm\:ss");

            Register("cheat_fast_forward_to_time", "Fast-Forward To Time (HH:mm)", "Notification", 3,
                CheatInputType.Text, "08:30",
                (val, _) =>
                {
                    if (TimeSpan.TryParse(val, out TimeSpan targetTimeSpan))
                    {
                        DateTime now = DateTime.Now;
                        DateTime target = new DateTime(now.Year, now.Month, now.Day, targetTimeSpan.Hours, targetTimeSpan.Minutes, targetTimeSpan.Seconds);
                        if (target <= now) target = target.AddDays(1);
                        
                        int totalSeconds = (int)(target - now).TotalSeconds;
                        CheatManager.NotificationOffsetSeconds = totalSeconds;
                        var d = SaveManager.Get<CheatSaveData>();
                        d.cheatNotificationOffsetSeconds = totalSeconds;
                        SaveManager.Save(d);
                        SaveManager.Flush();
                        Spiro.Notification.NotificationManager.Instance?.CheatRefreshFeatureEvents();
                        Success($"Fast-forwarded to {val} (Added {totalSeconds}s).");
                    }
                    else
                    {
                        Error("Invalid Format", "Please use HH:mm (e.g., 08:30).");
                    }
                });

            Register("cheat_reset_notification_offset", "Reset Notif Time Offset", "Notification", 4,
                CheatInputType.None, null,
                (_, _) =>
                {
                    CheatManager.NotificationOffsetSeconds = 0;
                    var d = SaveManager.Get<CheatSaveData>();
                    d.cheatNotificationOffsetSeconds = 0;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    Spiro.Notification.NotificationManager.Instance?.CheatRefreshFeatureEvents();
                    Success("Notification time offset reset to 0.");
                });

            // ── Item ─────────────────────────────────────────────────────────
            Register("cheat_setup_item", "Cheat Add All Items", "Item", 0,
                CheatInputType.None, null,
                (_, _) =>
                {
                    FishTankManager.Instance?.SeedTestData();
                    LandscapeManager.Instance?.SeedTestData();
                    FishManager.Instance?.SeedTestData();
                    Success("Setup default items successfully!");
                });

            Register("cheat_setup_fish", "Cheat Add All Fishes", "Item", 1,
                CheatInputType.None, null,
                (_, _) =>
                {
                    FishManager.Instance?.SeedTestData();
                    Success("Created all fishes!");
                });

            Register("cheat_setup_landscape", "Cheat Add All Landscapes", "Item", 2,
                CheatInputType.None, null,
                (_, _) =>
                {
                    LandscapeManager.Instance?.SeedTestData();
                    Success("Created all landscapes!");
                });

            Register("create_fish", "Add Fish", "Item", 3,
                CheatInputType.RarityWithSize, "1",
                (val, rarityAndSize) =>
                {
                    int n = ParseInt(val, 1);
                    var parts = (rarityAndSize ?? "common|1").Split('|');
                    string r = parts.Length > 0 && !string.IsNullOrEmpty(parts[0]) ? parts[0] : "common";
                    float fishSize = 1f;
                    if (parts.Length > 1 && float.TryParse(parts[1],
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out float parsed))
                        fishSize = Mathf.Clamp(parsed, 0.5f, 2.0f);
                    FishManager.Instance?.CreateFishWithRarity(n, r, fishSize);
                    Success($"Created {n} {r} fish (size={fishSize:F2})!");
                });

            Register("create_fish_tank", "Add Fish Tank", "Item", 4,
                CheatInputType.Rarity, "1",
                (val, rarity) =>
                {
                    int n = ParseInt(val, 1);
                    string r = string.IsNullOrEmpty(rarity) ? "common" : rarity;
                    FishTankManager.Instance?.CreateFishTankWithRarity(n, r);
                    Success($"Created {n} {r} fish tank{(n > 1 ? "s" : "")}!");
                });

            Register("create_landscape", "Add Landscape", "Item", 5,
                CheatInputType.Rarity, "1",
                (val, rarity) =>
                {
                    int n = ParseInt(val, 1);
                    string r = string.IsNullOrEmpty(rarity) ? "common" : rarity;
                    LandscapeManager.Instance?.CreateLandscapeWithRarity(n, r);
                    Success($"Created {n} {r} landscape{(n > 1 ? "s" : "")}!");
                });

            // Mirrors PreRegistrationRewardService.RunCheckAsync's success branch (same reward
            // grant + same popup chain: PreRegistrationRewardPopup -> 2x BuySummary), but skips
            // the ClaimPreRegistrationReward server call and the PreRegistrationRewardSaveData
            // "claimed" flag entirely, so this can be re-triggered any number of times and never
            // touches the real claim state.
            Register("cheat_claim_pre_registration_reward", "Claim Pre-Registration Reward", "Item", 6,
                CheatInputType.None, null,
                (_, _) =>
                {
                    GetComponent<CheatPanelUI>()?.HidePanel();

                    var boxFishTanks = ShopManager.Instance?.CreateItems(
                        ShopItemType.BoxFishTank, PreRegistrationRewardService.RewardBoxFishTankCount)
                        ?? new List<ShopItemResult>();
                    var boxFishLandscapes = ShopManager.Instance?.CreateItems(
                        ShopItemType.BoxFishLandscape, PreRegistrationRewardService.RewardBoxFishLandscapeCount)
                        ?? new List<ShopItemResult>();

                    PopupManager.Instance?.ShowPreRegistrationReward(boxFishTanks, boxFishLandscapes, "cheat_trigger");
                    Success("Pre-registration reward popup shown (cheat) — claim state/server untouched.");
                });

            Register("cheat_max_size_fish", "Cheat Max Size Fish", "Item", 7,
                CheatInputType.None, null,
                (_, _) =>
                {
                    int changed = FishManager.Instance?.SetAllFishSize(2.0f) ?? 0;
                    Success($"Set {changed} fish to max size (2.00)!");
                });

            // ── Cheat in game ─────────────────────────────────────────────────
            Register("cheat_time_meditation", "Cheat Meditation Time On/Off", "Cheat in game", 0,
                CheatInputType.Toggle, "false",
                (val, _) =>
                {
                    bool on = val == "true";
                    CheatManager.CheatTimeMeditation = on;
                    var d = SaveManager.Get<CheatSaveData>();
                    d.cheatTimeMeditation = on;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    // If the meditate screen is live, show/hide its cheat-time node now instead of
                    // waiting for the next scene enter (SetCheats reads CheatTimeMeditation).
                    MeditateController.Current?.SetCheatNodeActive(on);
                    Success($"Meditation time cheat {(on ? "Enabled" : "Disabled")}!");
                });
            _commands[^1].GetValue = () => SaveManager.Get<CheatSaveData>().cheatTimeMeditation ? "true" : "false";

            Register("cheat_background", "Cheat Background On/Off", "Cheat in game", 1,
                CheatInputType.Toggle, "false",
                (val, _) =>
                {
                    bool on = val == "true";
                    CheatManager.CheatBackground = on;
                    var d = SaveManager.Get<CheatSaveData>();
                    d.cheatBackground = on;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    Success($"Background cheat {(on ? "Enabled" : "Disabled")}!");
                });
            _commands[^1].GetValue = () => SaveManager.Get<CheatSaveData>().cheatBackground ? "true" : "false";

            Register("cheat_pedestal", "Cheat Pedestal On/Off", "Cheat in game", 2,
                CheatInputType.Toggle, "false",
                (val, _) =>
                {
                    bool on = val == "true";
                    CheatManager.CheatPedestal = on;
                    var d = SaveManager.Get<CheatSaveData>();
                    d.cheatPedestal = on;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    Success($"Pedestal cheat {(on ? "Enabled" : "Disabled")}!");
                });
            _commands[^1].GetValue = () => SaveManager.Get<CheatSaveData>().cheatPedestal ? "true" : "false";

            Register("cheat_decor", "Cheat Decor On/Off", "Cheat in game", 3,
                CheatInputType.Toggle, "false",
                (val, _) =>
                {
                    bool on = val == "true";
                    CheatManager.CheatDecor = on;
                    var d = SaveManager.Get<CheatSaveData>();
                    d.cheatDecor = on;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    Success($"Decor cheat {(on ? "Enabled" : "Disabled")}!");
                });
            _commands[^1].GetValue = () => SaveManager.Get<CheatSaveData>().cheatDecor ? "true" : "false";

            Register("cheat_scale_fish", "Cheat Scale Fish On/Off", "Cheat in game", 4,
                CheatInputType.Toggle, "false",
                (val, _) =>
                {
                    bool on = val == "true";
                    CheatManager.CheatScaleFish = on;
                    var d = SaveManager.Get<CheatSaveData>();
                    d.cheatScaleFish = on;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    Success($"Scale fish cheat {(on ? "Enabled" : "Disabled")}!");
                });
            _commands[^1].GetValue = () => SaveManager.Get<CheatSaveData>().cheatScaleFish ? "true" : "false";

            Register("cheat_shuffle", "Cheat Random Fish Tank On/Off", "Cheat in game", 5,
                CheatInputType.Toggle, "false",
                (val, _) =>
                {
                    bool on = val == "true";
                    CheatManager.CheatShuffle = on;
                    var d = SaveManager.Get<CheatSaveData>();
                    d.cheatShuffle = on;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    Success($"Random fish tank cheat {(on ? "Enabled" : "Disabled")}!");
                });
            // NOTE: reads cheatScaleFish, not cheatShuffle — mirrors a pre-existing quirk in the
            // old KEY_CHEAT_SCALE_FISH-reading GetValue here; not introduced by this refactor.
            _commands[^1].GetValue = () => SaveManager.Get<CheatSaveData>().cheatScaleFish ? "true" : "false";

            Register("reset_fish_size", "Reset Fish Size", "Cheat in game", 6,
                CheatInputType.None, null,
                (_, _) =>
                {
                    // Wipe the persisted feeding size buff (disk store) and undo the enlargement on
                    // any fish currently on screen, returning them to their base size.
                    FishFeedingBuffStore.ClearAll();
                    var stacks = UnityEngine.Object.FindObjectsByType<FishFeedingSizeStack>(FindObjectsInactive.Include);
                    foreach (var s in stacks)
                    {
                        s.ResetToBase();
                        Destroy(s);
                    }
                    Success($"Reset {stacks.Length} fish to base size!");
                });

            // Sweep hold-bubble haptic intensity on-device: type an index, the formula in
            // FishBoidManager.SetHoldBubbleVibrateFromIndex maps it to a (millis, amp) pair, a test
            // pulse fires so it can be felt, and the resulting numbers are echoed in the toast. Note
            // the winning index's millis/amp, then hardcode them into HoldBubbleVibrateMillis/Amp for
            // the release build. Session-only — NOT persisted; resets to the code defaults on launch.
            Register("bubble_vibrate", "Bubble Vibrate (index → ms/amp)",
                "Cheat in game", 7,
                CheatInputType.Amount, "0",
                (val, _) =>
                {
                    int index = Mathf.Max(0, ParseInt(val, 0));
                    var (ms, amp) = FishBoidManager.SetHoldBubbleVibrateFromIndex(index);
                    VibrationHelper.VibrateDetail(ms, amp); // test pulse so the value can be felt now
                    Success($"Bubble vibrate index {index} → millis={ms}, amp={amp} (session only).");
                });

            // Session-only: pretend the device is offline so the no-connection UI (e.g. FindFriendScene's
            // noConnectionArea) can be checked with a real network. ON forces offline; resets on restart.
            Register("cheat_force_no_connection", "Force No Connection On/Off", "Cheat in game", 8,
                CheatInputType.Toggle, "false",
                (val, _) =>
                {
                    bool on = val == "true";
                    CheatManager.ForceNoConnection = on;
                    Success(on
                        ? "Force No Connection Enabled — reopen FindFriend to see the offline popup!"
                        : "Force No Connection Disabled!");
                });
            _commands[^1].GetValue = () => CheatManager.ForceNoConnection ? "true" : "false";

            // ── Streak ───────────────────────────────────────────────────────
            Register("change_streak", "Change Streak", "Streak", 0,
                CheatInputType.Amount, "0",
                (val, _) =>
                {
                    int v = Mathf.Max(0, ParseInt(val, 0));
                    Meditation.StreakManager.Instance.SetMeditationStreak(v);
                    Success($"Streak set to {v}!");
                });

            // Clamped to [0, StreakManager.MaxFreeze]; SetFreeze persists and pushes to the server.
            Register("set_streak_freeze", "Set Streak Freeze", "Streak", 1,
                CheatInputType.Amount, "0",
                (val, _) =>
                {
                    int v = ParseInt(val, 0);
                    Meditation.StreakManager.Instance.SetFreeze(v);
                    int applied = Meditation.StreakManager.Instance.GetFreezeCount();
                    Success($"Streak freeze set to {applied} (max {Meditation.StreakManager.MaxFreeze})!");
                });

            // Backdates the last meditation by N days so the next 5-min session hits the freeze-restore
            // path. N=1 → yesterday (no gap); N=2 → 1 missed day (needs 1 freeze); etc.
            Register("skip_streak_days", "Skip Streak Days", "Streak", 2,
                CheatInputType.Amount, "2",
                (val, _) =>
                {
                    int v = Mathf.Max(1, ParseInt(val, 1));
                    int missed = Meditation.StreakManager.Instance.SkipMeditationDays(v);
                    int freeze = Meditation.StreakManager.Instance.GetFreezeCount();
                    Success($"Last meditation set to {v} day(s) ago → {missed} missed day(s); " +
                            $"next session needs {missed} freeze(s) (have {freeze}).");
                });

            Register("streak_complete_today", "Complete Today Streak (5 min)", "Streak", 3,
                CheatInputType.None, null,
                (_, _) =>
                {
                    Meditation.StreakManager.Instance?.IncreaseStreak("meditation");
                    if (MeditationManager.Instance != null)
                    {
                        var streakData = Meditation.StreakManager.Instance?.GetStreak("meditation");
                        if (streakData != null)
                        {
                            MeditationManager.Instance.streak = streakData.streakCount;
                            MeditationManager.Instance.alreadyIncreaseToday = streakData.alreadyIncreaseToday;
                            MeditationManager.Instance.alreadyClaimedToday = streakData.alreadyClaimedToday;
                        }
                    }
                    var pt = SaveManager.Get<PlaytimeSaveData>();
                    pt.dailyPlaytime = Mathf.Max(pt.dailyPlaytime, 5f);
                    SaveManager.Save(pt);
                    SaveManager.Flush();
                    Success("Today streak marked as completed (5 minutes added)!");
                });

            Register("streak_advance_time", "Simulate Next Day (Advance Time)", "Streak", 4,
                CheatInputType.None, null,
                (_, _) =>
                {
                    Meditation.StreakManager.DebugTimeOffset += TimeSpan.FromDays(1);
                    if (MeditationManager.Instance != null)
                    {
                        var streakData = Meditation.StreakManager.Instance.GetStreak("meditation");
                        MeditationManager.Instance.streak = streakData.streakCount;
                        MeditationManager.Instance.alreadyIncreaseToday = streakData.alreadyIncreaseToday;
                        MeditationManager.Instance.alreadyClaimedToday = streakData.alreadyClaimedToday;
                    }
                    UnityEngine.PlayerPrefs.DeleteKey("ValidSession_" + Meditation.StreakManager.TodayUtc());
                    EventManager.Instance.Emit(EventKey.RefreshAchievement);
                    Success($"Time advanced! Simulated Date: {Meditation.StreakManager.TodayUtc()}");
                });

            Register("expire_recovery_window", "Expire Recovery Window", "Streak", 5,
                CheatInputType.None, null,
                (_, _) =>
                {
                    Meditation.StreakManager.Instance.ForceExpireRecoveryWindowForCheat();
                    Success("Forced Recovery Window to expire.");
                });

            Register("shorten_recovery_window", "Time Left on Recovery (mins)", "Streak", 6,
                CheatInputType.Amount, "1",
                (val, _) =>
                {
                    float mins = ParseFloat(val, 1f);
                    int secs = Mathf.RoundToInt(mins * 60f);
                    Meditation.StreakManager.Instance.SetRecoveryWindowRemainingTimeForCheat(secs);
                    Success($"Forced Recovery Window to expire in {mins} minutes ({secs}s).");
                });

            // ── Localization ─────────────────────────────────────────────────
            Register("change_language", "Change Language", "Localization", 0,
                CheatInputType.Language, LocalizationService.CurrentLanguage,
                (_, langCode) =>
                {
                    if (string.IsNullOrEmpty(langCode)) return;
                    LocalizationService.SetLanguage(langCode);
                    Success($"Language set to '{langCode}'!");
                });
            _commands[^1].GetValue = () => LocalizationService.CurrentLanguage;

            // ── Daily ────────────────────────────────────────────────────────
            Register("daily_reset", "Reset Daily Data", "Daily", 0,
                CheatInputType.None, null,
                (_, _) =>
                {
                    DailyManager.Instance?.ResetData();
                    Success("Daily data reset!");
                });
            
            Register("daily_clear", "Clear Daily Data", "Daily", 1,
                CheatInputType.None, null,
                (_, _) =>
                {
                    DailyManager.Instance?.ClearData();
                    Success("Daily data clear!");
                });

            Register("change_step", "Add Step", "Daily", 2,
                CheatInputType.Amount, "0",
                (val, _) =>
                {
                    int v = Mathf.Max(0, ParseInt(val, 0));
                    if (DailyManager.Instance != null)
                    {
                        DailyManager.Instance.Step += v;
                        DailyManager.Instance.AddWalkingUnlock(v);
                    }
                    Success($"Daily step add {v}!");
                });

            Register("change_star_core", "Add Star Core (daily)", "Daily", 3,
                CheatInputType.Amount, "0",
                (val, _) =>
                {
                    int v = Math.Max(0, ParseInt(val, 0));
                    if (DailyManager.Instance != null)
                    {
                        DailyManager.Instance.StarCore += v;
                    }
                    Success($"Daily star core add {v}!");
                });
            
            Register("change_kcal", "Add Kcal", "Daily", 4,
                CheatInputType.Amount, "0",
                (val, _) =>
                {
                    int v = Math.Max(0, ParseInt(val, 0));
                    if (DailyManager.Instance != null)
                    {
                        DailyManager.Instance.Kcal += v;
                        DailyManager.Instance.AddKcalUnlock(v);
                    }
                    Success($"Daily kcal add {v}!");
                });

            Register("reset_walking_tutorial", "Reset Walking Tutorial", "Daily", 5,
                CheatInputType.None, null,
                (_, _) =>
                {
                    if (UserService.Instance != null)
                    {
                        UserService.Instance.WalkingTutorialState = WalkingTutorialState.NotShow;
                    }
                    Success("Walking tutorial state reset!");
                });

            Register("reset_star_core_tutorial", "Reset Star Core Tutorial", "Daily", 6,
                CheatInputType.None, null,
                (_, _) =>
                {
                    if (UserService.Instance != null)
                    {
                        UserService.Instance.StarCoreTutorialState = StarCoreTutorialState.NotShow;
                    }
                    Success("Star core tutorial state reset!");
                });
            
            Register("reset_kcal_tutorial", "Reset Kcal Tutorial", "Daily", 7,
                CheatInputType.None, null,
                (_, _) =>
                {
                    if (UserService.Instance != null)
                    {
                        UserService.Instance.KcalTutorialState = KcalTutorialState.NotShow;
                    }
                    Success("Kcal tutorial state reset!");
                });

            Register("daily_simulate_new_day", "Simulate New Day", "Daily", 8,
                CheatInputType.None, null,
                (_, _) =>
                {
                    DailyManager.Instance?.SimulateNewDay();
                    Success("Simulated new day – star core & step reset!");
                });

            // Fires the daily reset 5s after tapping (not immediately) so you can open a daily screen
            // (Kcal / Star Core / Walking) and watch it live-refresh via OnDailyReset when it rolls over.
            Register("daily_simulate_reset_5s", "Simulate Reset in 5s", "Daily", 9,
                CheatInputType.None, null,
                (_, _) =>
                {
                    DailyManager.Instance?.SimulateResetAfter(5f);
                    Success("Daily resets in 5s – open a daily screen and watch it refresh!");
                });

            Register("set_all_tutorials_ready", "Set All Tutorials Ready", "Daily", 10,
                CheatInputType.None, null,
                (_, _) =>
                {
                    if (UserService.Instance != null)
                    {
                        UserService.Instance.StarCoreTutorialState = StarCoreTutorialState.ReadyToShow;
                        UserService.Instance.WalkingTutorialState  = WalkingTutorialState.ReadyToShow;
                        UserService.Instance.KcalTutorialState     = KcalTutorialState.ReadyToShow;
                        UserService.Instance.FusionTutorialMainState = FusionTutorialMainState.ReadyToShow;
                        UserService.Instance.FusionTutorialSubState  = FusionTutorialSubState.ReadyToShowHome;
                    }
                    Success("All tutorials set to ReadyToShow!");
                });

            Register("show_ftue_progress", "Show FTUE progress", "Daily", 11,
                CheatInputType.Toggle, "false",
                (val, _) =>
                {
                    bool on = val == "true";
                    var d = SaveManager.Get<CheatSaveData>();
                    d.cheatShowFtueProgress = on;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    Success($"FTUE progress display {(on ? "Enabled" : "Disabled")}!");
                });
            _commands[^1].GetValue = () => SaveManager.Get<CheatSaveData>().cheatShowFtueProgress ? "true" : "false";

            Register("set_all_ftue_ready", "Set All FTUE Ready", "Daily", 12,
                CheatInputType.None, null,
                (_, _) =>
                {
                    DailyManager.Instance?.MarkAllFtueUnlocked();
                    Success("All FTUE conditions set to threshold – features unlocked!");
                });
            
            // ── Tutorial ────────────────────────────────────────────────────
            Register("set_ftue_flow", "Set FTUE Flow ID", "Tutorial", -1,
                CheatInputType.FtueFlowDropdown, "QuestionFTUE",
                (val, _) =>
                {
                    // Wipe ALL tutorial progress from PlayerPrefs so the flow starts fresh
                    PlayerPrefs.DeleteKey("TutorialSystem_SelectedFlow");
                    PlayerPrefs.DeleteKey("TutorialSystem_FlowId");
                    PlayerPrefs.DeleteKey("TutorialSystem_StepIndex");
                    PlayerPrefs.DeleteKey("TutorialV2_Completed");
                    PlayerPrefs.DeleteKey("NewTutorial_CurrentModule");
                    PlayerPrefs.DeleteKey("NewTutorial_TankIndex");
                    PlayerPrefs.DeleteKey("TutorialSystem_PendingLogin");
                    
                    // Set the newly chosen flow ID
                    PlayerPrefs.SetString("TutorialSystem_SelectedFlow", val);
                    PlayerPrefs.Save();
                    
                    // Reload the flow into memory since TutorialSystem is DontDestroyOnLoad
                    Spiro.Tutorial.NewFlow.TutorialSystem.Instance?.ReloadFlow();
                    
                    // Bypass the choose login popup so they go straight to Home
                    Spiro.Loading.LoadingSceneManager.ForceShowChooseLoginOnce = false;
                    
                    // Force a full sign-out and state wipe, which throws them to LoadingScene and auto-guests them
                    AuthManager.Instance?.HandleKicked(false);
                    
                    Success($"Flow set to '{val}'. Data wiped and restarting...");
                });
            _commands[^1].GetValue = () => PlayerPrefs.GetString("TutorialSystem_SelectedFlow", "QuestionFTUE");

            Register("reset_tutorial_v2", "Reset Tutorial V2", "Tutorial", 0,
	            CheatInputType.None, null,
	            (_, _) =>
	            {
		            PlayerPrefs.DeleteKey("TutorialV2_Completed");
		            PlayerPrefs.DeleteKey("NewTutorial_CurrentModule");
		            PlayerPrefs.DeleteKey("NewTutorial_TankIndex");
		            PlayerPrefs.Save();
		            Success("Tutorial V2 state reset!");
	            });
	            
            Register("cheat_change_fishtank_index", "Change Fish Tank by Index", "Tutorial", 1,
	            CheatInputType.Amount, "1",
	            (val, _) =>
	            {
		            // Store a one-shot premium-tank override for the next clear-data + guest login:
		            // ShowMeditationScreenForTutorialV2 uses it instead of UnityEngine.Random to choose
		            // the TutorialV2Config option set to premium, then clears it (one-shot). Input is
		            // 1–5 for readability but maps to the 0-based config index (1 → config[0]). Lives in
		            // its own PlayerPrefs key so it survives the data wipe (see NewTutorialManager).
		            if (!int.TryParse(val, out int input))
		            {
			            Error("Error", "Enter a whole number 1–5");
			            return;
		            }
		            if (input < 1 || input > 5)
		            {
			            Error("Error", "Index must be 1–5");
			            return;
		            }

		            int configIndex = input - 1;
		            NewTutorialManager.CheatPremiumTankIndex = configIndex;
		            Success($"Next guest tutorial will force premium tank {input} (config[{configIndex}]) — clear data + log in as guest to apply (one-shot)");
	            });
            // Show the stored override back as the 1–5 input value; "0" means no override set.
            _commands[^1].GetValue = () =>
            {
                int i = NewTutorialManager.CheatPremiumTankIndex;
                return i < 0 ? "0" : (i + 1).ToString();
            };

            // ── Clear Data ───────────────────────────────────────────────────
            Register("clear_data", "Clear All Local Data", "Clear Data", 0,
                CheatInputType.None, null,
                (_, _) =>
                {
                    AuthManager.Instance?.HandleKicked(false);
                });

            Register("test_kick", "Test Kick", "Clear Data", 1,
                CheatInputType.None, null,
                (_, _) =>
                {
                    GetComponent<CheatPanelUI>()?.HidePanel();
                    // Mirror React: kick(true) → show KickedUserPopup first, then on Reload go to login.
                    // Routed through AuthManager.HandleKicked so this stays identical to the real
                    // 401/kick handling in ServerApiCall.
                    AuthManager.Instance?.HandleKicked(true);
                });

            Register("test_kick_and_login", "Test kick and login", "Clear Data", 2,
                CheatInputType.None, null,
                (_, _) =>
                {
                    GetComponent<CheatPanelUI>()?.HidePanel();
                    // Boot normally auto-continues as guest and never shows ChooseLoginPopup.
                    // Arm the one-shot flag so the kick's login flow surfaces the popup once,
                    // letting us re-test the account-vs-guest choice.
                    Spiro.Loading.LoadingSceneManager.ForceShowChooseLoginOnce = true;
                    AuthManager.Instance?.HandleKicked(true);
                });

            // ── Admin ─────────────────────────────────────────────────────────
            Register("open_admin_premium", "Open Premium Admin Panel", "Admin", 0,
                CheatInputType.None, null,
                (_, _) =>
                {
                    var adminUrl = AppSecrets.AdminPanelUrl;
                    if (string.IsNullOrEmpty(adminUrl))
                    {
                        Error("Admin Panel Not Configured", "Set adminPanelUrl in Resources/AppSecrets.json.");
                        return;
                    }
                    Application.OpenURL(adminUrl);
                    Success("Opening admin panel…");
                });

            Register("cheat_become_premium", "Become Premium User (this session only)", "Admin", 1,
                CheatInputType.None, null,
                (_, _) =>
                {
                    SubscriptionService.Instance?.CheatSetBenefitSessionOnly(true);
                    Success("Premium faked for this session — reverts to the real value on next app launch.");
                });

            Register("cheat_become_free", "Become Free User (this session only)", "Admin", 1,
                CheatInputType.None, null,
                (_, _) =>
                {
                    SubscriptionService.Instance?.CheatSetBenefitSessionOnly(false);
                    Success("Free faked for this session (overrides any active subscription/premium) — reverts to the real value on next app launch.");
                });

            Register("change_server", "Change server", "DEV", 5,
                CheatInputType.Text, null,
                (url, _) => ChangeServerAsync(url));
            _commands[^1].GetValue    = () => ServerApiCall.CheatServerUrl
                                              ?? "";
            _commands[^1].Placeholder = "";

            // Read-only: shows which server the app is actually talking to right now (not what's
            // typed into "Change server" above, which only ever holds a cheat override). Friendly
            // name for the built-in production/test URLs, raw URL for anything else (localhost, a
            // custom cheat override) — never editable from here.
            Register("current_server", "Current Server", "DEV", 6,
                CheatInputType.Display, null, null);
            _commands[^1].GetValue = () => ServerApiCall.CurrentServerDisplayName;

            // See docs/tester_mode.md. ON starts (or resumes) TesterHelper's push loop and
            // shows the 6-digit test code; OFF is the only thing that stops it — it keeps running
            // across app restarts and logout/login otherwise.
            Register("tester_mode", "Tester Mode", "DEV", 0,
                CheatInputType.Toggle, "false",
                (val, _) =>
                {
                    bool on = val == "true";
                    if (on)
                    {
                        StartTesterModeAsync();
                    }
                    else
                    {
                        TesterHelper.StopTesting();
                        Success("Tester Mode stopped.");
                    }
                });
            _commands[^1].GetValue = () => TesterHelper.IsActive ? "true" : "false";

            Register("show_performance_stats", "Performance Stats", "DEV", 1,
                CheatInputType.Toggle, "false",
                (val, _) =>
                {
                    bool on = val == "true";
                    var d = SaveManager.Get<CheatSaveData>();
                    d.showPerformanceStats = on;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    Success($"Performance Stats {(on ? "Enabled" : "Disabled")}!");
                });
            _commands[^1].GetValue = () => SaveManager.Get<CheatSaveData>().showPerformanceStats ? "true" : "false";

            // Funnel ticks are one-per-minute in production, which makes verifying t_funnel_* /
            // feature_name painfully slow — this shortens the tick so events land while testing.
            // Persisted, so it survives a restart; "0" (or anything out of range) restores the default.
            Register("funnel_tracking_interval", "Funnel Tracking Interval (s)", "DEV", 2,
                CheatInputType.Amount, ((int)FunnelTrackingService.DefaultTrackingIntervalSeconds).ToString(),
                (val, _) =>
                {
                    int secs = ParseInt(val, 0);
                    var d = SaveManager.Get<CheatSaveData>();

                    // Out of range (including the 0 the field falls back to on a non-numeric entry)
                    // means "drop the override" rather than clamping to the nearest bound silently.
                    if (secs < FunnelTrackingService.MinTrackingIntervalSeconds ||
                        secs > FunnelTrackingService.MaxTrackingIntervalSeconds)
                    {
                        d.funnelTrackingIntervalSeconds = null;
                        SaveManager.Save(d);
                        SaveManager.Flush();
                        FunnelTrackingService.Instance.SetTrackingInterval(
                            FunnelTrackingService.DefaultTrackingIntervalSeconds);
                        Success($"Funnel interval reset to default " +
                                $"{FunnelTrackingService.DefaultTrackingIntervalSeconds:0}s " +
                                $"(valid range {FunnelTrackingService.MinTrackingIntervalSeconds:0}" +
                                $"-{FunnelTrackingService.MaxTrackingIntervalSeconds:0}s).");
                        return;
                    }

                    float applied = FunnelTrackingService.Instance.SetTrackingInterval(secs);
                    d.funnelTrackingIntervalSeconds = applied;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    Success($"Funnel tracking interval set to {applied:0}s.");
                });
            _commands[^1].GetValue = () =>
                ((int)(SaveManager.Get<CheatSaveData>().funnelTrackingIntervalSeconds
                       ?? FunnelTrackingService.DefaultTrackingIntervalSeconds)).ToString();

            // ── Shop ─────────────────────────────────────────────────────────
            Register("reset_meditation_pack", "Reset Meditation Pack (allow re-buy)", "Shop", 0,
                CheatInputType.None, null,
                (_, _) =>
                {
                    PackPurchaseService.ResetLocalCheat(PackPurchaseService.KeyMeditation);
                    ShopAdsManager.Instance?.EnableMeditation();
                    Success("Meditation pack reset — user can buy again.");
                });

            Register("reset_diamond_ads", "Reset Diamond Ads (5/5)", "Shop", 1,
                CheatInputType.None, null,
                (_, _) =>
                {
                    ShopAdsManager.Instance?.ResetDiamondAds();
                    Success("Diamond ads reset to 5/5!");
                });
            
            Register("set_meditation_pack_purchased", "Set Meditation Pack Purchased", "Shop", 2,
                CheatInputType.None, null,
                (_, _) =>
                {
                    PackPurchaseService.SetPurchasedLocalCheat(PackPurchaseService.KeyMeditation);
                    ShopAdsManager.Instance?.DisableMeditation();
                    Success("Meditation pack marked as purchased.");
                });

            // ── Music ─────────────────────────────────────────────────────────
            Register("open_download_panel", "Open Download Panel", "Music", 0,
                CheatInputType.None, null,
                (_, _) =>
                {
                    GetComponent<CheatPanelUI>()?.HidePanel();
                    OpenAudioDownloadPanel();
                });

            // ── Visual ───────────────────────────────────────────────────────
            Register("open_color_tone", "Open Color Tone Filter", "Visual", 0,
                CheatInputType.None, null,
                (_, _) =>
                {
                    GetComponent<CheatPanelUI>()?.HidePanel();
                    OpenToneColorUI();
                });

            Register("ocean_wave_duration", "Ocean Wave Duration (sec)", "Visual", 1,
                CheatInputType.DecimalAmount, "3",
                (val, _) =>
                {
                    float sec = ParseFloat(val, 3f);
                    OceanWaveTransition.SetDurationOverride(sec);
                    Success($"Ocean wave duration set to {sec.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}s");
                });
            // Seed the field with the current override so reopening the panel shows what's in effect.
            _commands[^1].GetValue = () =>
                (OceanWaveTransition.DurationOverride ?? 3f)
                    .ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

            // ── Fitness ──────────────────────────────────────────────────────
            // Health Connect's ActiveCaloriesBurnedRecord is only ever populated by a
            // third-party app/wearable — on a test device with none installed, the real
            // query always returns 0. This writes a fake manual-entry record so Sport
            // mode's read path has something real to find.
            Register("write_test_calories", "Write Test Calories to Health Connect", "Fitness", 0,
                CheatInputType.Amount, "100",
                (val, _) =>
                {
                    float kcal = ParseInt(val, 100);
                    WriteTestCaloriesAsync(kcal);
                });

            // ── Achievement ──────────────────────────────────────────────────
            Register("achievement_reset_personal_records", "Reset Personal Records", "Achievement", 0,
                CheatInputType.None, null,
                (_, _) =>
                {
                    AchievementManager.Instance?.CheatResetPersonalBests();
                    Success("All personal records reset!");
                });

            // Mirrors the new-day rollover: zero today's count (except LongestStreak / SuperLevel),
            // keeping the all-time best.
            Register("achievement_reset_personal_records_daily", "Reset Personal Records (Daily)", "Achievement", 1,
                CheatInputType.None, null,
                (_, _) =>
                {
                    AchievementManager.Instance?.ResetDailyCount();
                    Success("Personal record today counts reset!");
                });

            Register("achievement_reset_awards", "Reset Awards", "Achievement", 2,
                CheatInputType.None, null,
                (_, _) =>
                {
                    AchievementManager.Instance?.CheatResetRewards();
                    Success("All awards reset!");
                });

            // Advance every reward one tier — raise each to its current progress tier's threshold.
            Register("achievement_advance_awards", "Next Award Tier", "Achievement", 3,
                CheatInputType.None, null,
                (_, _) =>
                {
                    AchievementManager.Instance?.CheatAdvanceRewards();
                    Success("All awards advanced to their next tier!");
                });

            // Set every reward's count to its largest condition threshold — all rewards unlocked + maxed.
            Register("achievement_max_awards", "Max Awards", "Achievement", 6,
                CheatInputType.None, null,
                (_, _) =>
                {
                    AchievementManager.Instance?.CheatMaxRewards();
                    Success("All awards unlocked and maxed out!");
                });

            // Backdate the day-capped rewards (EarlyBird / NightOwl) lastCountDate to yesterday and push,
            // so their once-per-day gate is cleared and both can be counted again today.
            Register("achievement_simulate_next_day", "Simulate Next Day", "Achievement", 8,
                CheatInputType.None, null,
                (_, _) =>
                {
                    int changed = AchievementManager.Instance?.CheatBackdateDayCappedRewards() ?? 0;
                    Success($"Backdated {changed} day-capped reward(s) (EarlyBird / NightOwl) to yesterday — " +
                            "they can be earned again today.");
                });

            // Simulate a first-launch / lost-save achievement state: wipe local in-memory + save-file
            // data, then seed a fresh default set (all counts 0). No server pull and no re-derive from
            // live singletons, so every reward stays at 0 and renders locked in AchievementScene.
            Register("achievement_simulate_load_fail", "Simulate Load Fail & Reseed", "Achievement", 9,
                CheatInputType.None, null,
                (_, _) => SimulateAchievementLoadFail());

            // Set every personal-best type's count to 1 so they all surface in the UI.
            Register("achievement_unlock_personal_records", "Unlock All Personal Records", "Achievement", 4,
                CheatInputType.None, null,
                (_, _) =>
                {
                    AchievementManager.Instance?.CheatUnlockPersonalBests(1);
                    Success("All personal records set to 1!");
                });

            // Override the local start time used by the time-of-day rewards (DawnGuardian /
            // MoonDreamer / EarlyBird / NightOwl). Takes "HH:mm" and stamps
            // MeditationManager.meditateStartTime with today's date at that time, so the next
            // session end (≥5 min) evaluates the reward windows against it.
            Register("achievement_set_meditate_start", "Set Meditate Start Time (HH:mm)", "Achievement", 5,
                CheatInputType.Text, "",
                (val, _) =>
                {
                    var parts = (val ?? "").Trim().Split(':');
                    if (parts.Length != 2
                        || !int.TryParse(parts[0], out int hh)
                        || !int.TryParse(parts[1], out int mm)
                        || hh < 0 || hh > 23 || mm < 0 || mm > 59)
                    {
                        Error("Invalid time", "Enter time as HH:mm (00:00–23:59), e.g. 06:30.");
                        return;
                    }
                    var now = DateTime.Now;
                    MeditationManager.Instance.meditateStartTime =
                        new DateTime(now.Year, now.Month, now.Day, hh, mm, 0, DateTimeKind.Local);
                    Success($"Meditate start time set to {hh:D2}:{mm:D2} — applied at next ≥5-min session end.");
                });
            _commands[^1].Placeholder = "HH:mm";

            // Toggle the AchievementInfo cheat panel (default off). AchievementInfo reads this
            // flag from CheatSaveData when it opens and SetActive's its cheatPanel accordingly.
            Register("achievement_info", "Achievement info On/Off", "Achievement", 7,
                CheatInputType.Toggle, "false",
                (val, _) =>
                {
                    bool on = val == "true";
                    var d = SaveManager.Get<CheatSaveData>();
                    d.cheatAchievement = on;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    // Live-update any AchievementInfo popup currently listening.
                    EventManager.Instance.Emit(EventKey.CheatAchievement, on);
                    Success($"Achievement info {(on ? "Enabled" : "Disabled")}!");
                });
            _commands[^1].GetValue = () => SaveManager.Get<CheatSaveData>().cheatAchievement ? "true" : "false";

            // ── Community ──────────────────────────────────────────────────────
            // Override the follower / following count on the currently open ProfileScene so the
            // Helpers.ShortenCount formatting (e.g. 11100 → 11.1K, 1111111 → 1.1M, 1111111111 → 1.1B;
            // counts below 10000 stay as-is) can be eyeballed without needing real server data. Open
            // the profile first; this is display-only and gets replaced by the real count on the
            // next Refresh / server fetch.
            Register("set_follower", "Set Follower", "Community", 0,
                CheatInputType.Amount, "0",
                (val, _) =>
                {
                    int v = Mathf.Max(0, ParseInt(val, 0));
                    var profile = FindObjectOfType<PopupProfile>();
                    if (profile == null) { Error("Profile not open", "Open the Profile scene first, then run this."); return; }
                    profile.SetFollowerCount(v);
                    Success($"Follower count set to {v} ({Helpers.ShortenCount(v)}).");
                });

            Register("set_following", "Set Following", "Community", 1,
                CheatInputType.Amount, "0",
                (val, _) =>
                {
                    int v = Mathf.Max(0, ParseInt(val, 0));
                    var profile = FindObjectOfType<PopupProfile>();
                    if (profile == null) { Error("Profile not open", "Open the Profile scene first, then run this."); return; }
                    profile.SetFollowingCount(v);
                    Success($"Following count set to {v} ({Helpers.ShortenCount(v)}).");
                });

            // ── Quest ──────────────────────────────────────────────────────────
            Register("quest_complete_slot_1", "Complete Daily Slot 1", "Quest", 0,
                CheatInputType.None, null,
                (_, _) =>
                {
                    Spiro.Quest.QuestManager.Instance?.CheatCompleteSlot(0);
                    Success("Daily Quest Slot 1 completed (+1 Monthly Point if not already granted).");
                });

            Register("quest_complete_slot_2", "Complete Daily Slot 2", "Quest", 1,
                CheatInputType.None, null,
                (_, _) =>
                {
                    Spiro.Quest.QuestManager.Instance?.CheatCompleteSlot(1);
                    Success("Daily Quest Slot 2 completed (+1 Monthly Point if not already granted).");
                });

            Register("quest_complete_slot_3", "Complete Daily Slot 3", "Quest", 2,
                CheatInputType.None, null,
                (_, _) =>
                {
                    Spiro.Quest.QuestManager.Instance?.CheatCompleteSlot(2);
                    Success("Daily Quest Slot 3 completed (+1 Monthly Point if not already granted).");
                });

            Register("quest_add_monthly_points", "Add Monthly Quest Points", "Quest", 3,
                CheatInputType.Amount, "1",
                (val, _) =>
                {
                    int v = ParseInt(val, 1);
                    Spiro.Quest.QuestManager.Instance?.CheatAddMonthlyPoints(v);
                    Success($"Added {v} Monthly Quest Points.");
                });

            Register("quest_unlock_month_badge", "Unlock Month Badge (1-12)", "Quest", 4,
                CheatInputType.Amount, "11",
                (val, _) =>
                {
                    int m = ParseInt(val, 11);
                    Spiro.Quest.QuestManager.Instance?.CheatUnlockMonthBadge(m);
                    Success($"Unlocked Monthly Badge for month {m}.");
                });

            Register("quest_lock_month_badge", "Lock Month Badge (1-12)", "Quest", 5,
                CheatInputType.Amount, "11",
                (val, _) =>
                {
                    int m = ParseInt(val, 11);
                    Spiro.Quest.QuestManager.Instance?.CheatLockMonthBadge(m);
                    Success($"Locked Monthly Badge for month {m}.");
                });

            Register("quest_unlock_all_month_badges", "Unlock All 12 Month Badges", "Quest", 6,
                CheatInputType.None, null,
                (_, _) =>
                {
                    Spiro.Quest.QuestManager.Instance?.CheatSetUnlockedBadgesCount(12);
                    Success("Unlocked all 12 monthly badges. ProfileScene shows 4 most recent active badges.");
                });

            Register("quest_toggle_scenario_2029", "Toggle Scenario 2029 (ON / OFF)", "Quest", 7,
                CheatInputType.None, null,
                (_, _) =>
                {
                    bool isNowOn = Spiro.Quest.QuestManager.Instance != null && Spiro.Quest.QuestManager.Instance.CheatToggleScenario2029();
                    if (isNowOn)
                        Success("Đã BẬT kịch bản 2029! (2027: 2 badges, 2028: 1 badge, 2029: 0 badges). Bấm lại nút này để Reset.");
                    else
                        Success("Đã TẮT kịch bản 2029! Trở về năm 2026 thực tế sạch sẽ.");
                });

            Register("quest_reset_all", "Reset All Quests & Badges", "Quest", 8,
                CheatInputType.None, null,
                (_, _) =>
                {
                    Spiro.Quest.QuestManager.Instance?.CheatResetAllQuests();
                    Success("Reset toàn bộ Quests & Badges về mặc định.");
                });

            // ── Hide this cheat ───────────────────────────────────────────────
            Register("toggle_fab", "Hide This Cheat Button", "Hide Cheat", 0,
                CheatInputType.None, null,
                (_, _) =>
                {
                    GetComponent<CheatPanelUI>()?.HidePanel();
                    FabVisible = false;
                    // If the meditate screen is live, hide its cheat node now instead of
                    // waiting for the next scene enter (SetCheats reads fabVisible).
                    MeditateController.Current?.SetCheatNodeActive(false);
                    Success("FAB hidden. Tap version text 15× in Settings to restore.");
                });
        }

        // ── Color Tone UI ─────────────────────────────────────────────────────

        private void OpenToneColorUI()
        {
            if (_toneColorUI == null)
            {
                var prefab = ResourcesLoader.LoadPrefab(ResourcesPath.Prefab.CheatToneColorUI);
                if (prefab == null)
                {
                    return;
                }
                var go = Instantiate(prefab);
                DontDestroyOnLoad(go);
                _toneColorUI = go.GetComponent<ColorToneFilterUI>();
                _toneColorUI?.HidePanel();   // starts hidden; ShowPanel called below
            }

            _toneColorUI?.ShowPanel();
        }

        // ── Audio Download Panel ──────────────────────────────────────────────

        private void OpenAudioDownloadPanel()
        {
            if (_audioDownloadPanel == null)
            {
                var go = new GameObject("AudioDownloadPanel");
                DontDestroyOnLoad(go);
                _audioDownloadPanel = go.AddComponent<AudioDownloadPanel>();
            }

            _audioDownloadPanel.ShowPanel();
        }

        // ── Change Server ─────────────────────────────────────────────────────

        /// <summary>
        /// Points the app at <paramref name="rawUrl"/> from now on.
        ///
        /// Order matters. The URL is only accepted once GET {url}/api/health answers 200 or 304; then the
        /// normal clear-data/re-login flow runs (identical to the "Clear All Local Data" cheat), and
        /// only AFTER that is the URL saved. It has to be that way round: RestartLoginFlow calls
        /// SaveManager.DeleteAll(), which wipes server.sav along with everything else — saving first
        /// would just delete what we saved. RestartLoginFlow is synchronous up to the point where its
        /// re-login sequence hits its first await, so this line still lands well before any request
        /// goes out, and the fresh sign-in already talks to the new server.
        ///
        /// Consequence, by design: a later normal logout / kick / clear-data resets the app to the
        /// build's own server, same as any other saved data.
        ///
        /// A URL that can't be reached changes nothing at all: no clear, no logout, just a popup.
        /// </summary>
        private async void ChangeServerAsync(string rawUrl)
        {
            var url = ServerApiCall.NormalizeServerUrl(rawUrl);
            if (url == null)
            {
                Error("Invalid URL",
                      $"\"{rawUrl}\" is not a valid server URL.\n\n" +
                      "Expected something like http://localhost:8333 or https://api.example.com.");
                return;
            }

            Success($"Checking {url}/api/health …");

            try
            {
                bool reachable = await ServerApiCall.ProbeServerAsync(url);
                if (!reachable)
                {
                    Error("Server unreachable",
                          $"{url}/api/health did not answer with 200 or 304.\n\n" +
                          "The server was NOT changed and your data was NOT cleared.");
                    return;
                }

                // Same teardown as the "Clear All Local Data" cheat — this wipes server.sav too.
                AuthManager.Instance?.HandleKicked(false);

                // Save last, so the wipe above can't take it back out again.
                ServerApiCall.SetCheatServerUrl(url);
            }
            catch (Exception ex)
            {
                Error("Change server failed", $"{url}\n\n{ex.Message}");
            }
        }

        /// <summary>
        /// Awaits TesterHelper's start_testing call before showing the code — the toggle already
        /// flipped to ON optimistically in CheatPanelUI when the user tapped it, so on failure we
        /// have to explicitly tell the panel to flip it back to OFF via OnToggleStateChanged (isTesting
        /// itself was never set true on this path, only the row's visual was ahead of it).
        /// </summary>
        private async void StartTesterModeAsync()
        {
            var (success, numbers, error) = await TesterHelper.StartTestingAsync();
            if (success)
            {
                Error("Tester Mode Started", $"Your test code:\n{string.Join("  ", numbers)}");
            }
            else
            {
                OnToggleStateChanged?.Invoke("tester_mode", false);
                Error("Tester Mode failed to start",
                      $"Could not register the test session with the server.\n\n{error}\n\nTester Mode was NOT enabled — try again.");
            }
        }

        // ── Achievement ───────────────────────────────────────────────────────

        private void SimulateAchievementLoadFail()
        {
            if (AchievementManager.Instance == null)
            {
                Error("Simulate Load Fail", "AchievementManager is not available.");
                return;
            }

            AchievementManager.Instance.CheatSimulateLoadFailAndReseed();
            EventManager.Instance.Emit(EventKey.RefreshAchievement);
            Success("Wiped local + save data and re-seeded fresh defaults — all rewards should now show locked.");
        }

        // ── Fitness ───────────────────────────────────────────────────────────

        private async void WriteTestCaloriesAsync(float kcal)
        {
            if (!AppConfig.AllowTestCaloriesWritePermission)
            {
                Success("Disabled in this build.");
                return;
            }

            bool ok = await FitnessManager.Instance.WriteTestCalories(kcal);
            Success(ok
                ? $"Wrote {kcal:N0} kcal to Health Connect!"
                : $"Failed to write {kcal:N0} kcal — check Health Connect availability/permission.");
        }

        // ── Utility ───────────────────────────────────────────────────────────

        private static int ParseInt(string s, int fallback)
        {
            return int.TryParse(s, out int v) ? v : fallback;
        }

        private static long ParseLong(string s, long fallback)
        {
            return long.TryParse(s, out long v) ? v : fallback;
        }

        private static float ParseFloat(string s, float fallback)
        {
            return float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : fallback;
        }
    }
}

