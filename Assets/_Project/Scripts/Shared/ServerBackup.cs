using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using Spiro.Inventory;
using Spiro.Home;
using Spiro.Meditation;
using Spiro.Shop;
using Spiro.Leaderboard;

namespace Spiro.Shared
{
    // ══════════════════════════════════════════════════════════════════════════
    // Server response types
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Raw fish animation renderer as returned by the server.</summary>
    public class ServerFishRenderer
    {
        [JsonProperty("animation")] public string Animation { get; set; }
    }

    /// <summary>
    /// Raw fish item as returned by the server (mirrors FishItem server shape in React).
    /// pull type: "user_fish"
    /// </summary>
    public class ServerFishItem
    {
        [JsonProperty("id")]         public int              Id         { get; set; }
        [JsonProperty("imageId")]    public int              ImageId    { get; set; }
        [JsonProperty("rarity")]     public int              Rarity     { get; set; }   // 0-5
        [JsonProperty("fishTankId")] public int?             FishTankId { get; set; }
        [JsonProperty("renderer")]   public ServerFishRenderer Renderer { get; set; }
    }

    /// <summary>
    /// Raw fish-tank item as returned by the server.
    /// pull type: "user_fish_tank"
    /// </summary>
    public class ServerFishTankItem
    {
        [JsonProperty("id")]               public int       Id               { get; set; }
        [JsonProperty("imageId")]          public int       ImageId          { get; set; }
        [JsonProperty("rarity")]           public int       Rarity           { get; set; }   // 0-5
        [JsonProperty("starCoreCapacity")] public int       StarCoreCapacity { get; set; }
        [JsonProperty("curStarCore")]      public int       CurStarCore      { get; set; }
        [JsonProperty("curDecorSlot")]     public int       CurDecorSlot     { get; set; }
        [JsonProperty("lastClaimedTime")]  public long?     LastClaimedTime  { get; set; }   // unix ms, null if never claimed
        [JsonProperty("active")]           public bool      Active           { get; set; }
        [JsonProperty("isBackground")]     public bool      IsBackground     { get; set; }
        [JsonProperty("listFish")]         public List<int> ListFish         { get; set; }
        [JsonProperty("listLandscape")]    public List<int> ListLandscape    { get; set; }
        [JsonProperty("pedestalId")]       public int       PedestalId       { get; set; }
        [JsonProperty("backgroundPath")]   public string    BackgroundPath   { get; set; }
    }

    /// <summary>
    /// Raw landscape item as returned by the server.
    /// pull type: "user_landscape"
    /// </summary>
    public class ServerLandscapeItem
    {
        [JsonProperty("id")]           public int          Id           { get; set; }
        [JsonProperty("imageId")]      public int          ImageId      { get; set; }
        [JsonProperty("rarity")]       public int          Rarity       { get; set; }   // 0-5
        [JsonProperty("fishTankId")]   public int?         FishTankId   { get; set; }
        [JsonProperty("name")]         public string       Name         { get; set; }
        [JsonProperty("pedestalPos")]  public int          PedestalPos  { get; set; }
        [JsonProperty("useAnimation")] public bool         UseAnimation { get; set; }
        [JsonProperty("creature")]     public CreatureData Creature     { get; set; }
        [JsonProperty("isDeleted")]    public bool         IsDeleted    { get; set; }
    }

    /// <summary>
    /// Balance snapshot as returned by the server.
    /// pull type: "user_balance_v2"
    /// </summary>
    public class ServerBalanceData
    {
        [JsonProperty("token")]       public long Token       { get; set; }
        [JsonProperty("starCore")]    public long StarCore    { get; set; }
        [JsonProperty("zenPoint")] public long ZenPoint { get; set; }
    }

    /// <summary>
    /// Spirit level data as returned by the server.
    /// pull type: "user_spirit_level"
    /// </summary>
    public class ServerSpiritLevelData
    {
        [JsonProperty("level")]          public int    Level         { get; set; }
        [JsonProperty("levelName")]      public string LevelName     { get; set; }
        [JsonProperty("minZenPoint")] public int    MinZenPoint { get; set; }
        [JsonProperty("maxZenPoint")] public int    MaxZenPoint { get; set; }
    }

    /// <summary>
    /// Reward-ads snapshot as returned by the server.
    /// pull type: "user_reward_ads" / push type: "push_user_reward_ads"
    /// Mirrors UserRewardAds in ShopAdsData.ts — all fields kept to match server shape
    /// even though only "diamond" is actively tracked in Unity.
    /// </summary>
    public class ServerRewardAdsData
    {
        [JsonProperty("diamond")]    public int  Diamond    { get; set; }
        [JsonProperty("meditation")] public int  Meditation { get; set; } // 0=enabled, 1=disabled (React convention)
        [JsonProperty("fish")]       public int  Fish       { get; set; }
        [JsonProperty("fishTank")]   public int  FishTank   { get; set; }
        [JsonProperty("landscape")]  public int  Landscape  { get; set; }
        [JsonProperty("lastUpdate")] public long LastUpdate { get; set; }
    }

    /// <summary>
    /// Tutorial state as returned by the server.
    /// pull type: "user_tutorial"
    /// </summary>
    public class ServerTutorialData
    {
        [JsonProperty("tutorialMainState")]         public int TutorialMainState         { get; set; }
        [JsonProperty("fusionTutorialMainState")]   public int FusionTutorialMainState   { get; set; }
        [JsonProperty("walkingTutorialState")]      public int WalkingTutorialState      { get; set; }
        [JsonProperty("starCoreTutorialState")]     public int StarCoreTutorialState     { get; set; }
        [JsonProperty("kcalTutorialState")]         public int KcalTutorialState         { get; set; }
    }

    /// <summary>
    /// Daily-progress snapshot as returned by / pushed to the server.
    /// pull type: "user_daily" / push type: "push_user_daily"
    /// Mirrors the full DailyManager state (see Assets/_Project/Plan/daily_sync_server.md):
    ///   • date + per-day counters (starCore/step/kcal) + claimed-checkpoint bitmasks reset at
    ///     00:00 UTC (the server stores the UTC day they belong to via <see cref="Date"/>).
    ///   • the *Unlock accumulators are all-time (persist across day rollover).
    /// </summary>
    public class ServerDailyData
    {
        [JsonProperty("date")]                public string Date                { get; set; } // UTC yyyy-MM-dd
        [JsonProperty("starCore")]            public int    StarCore            { get; set; }
        [JsonProperty("step")]                public int    Step                { get; set; }
        [JsonProperty("kcal")]                public int    Kcal                { get; set; }
        [JsonProperty("starCoreClaimedMask")] public int    StarCoreClaimedMask { get; set; }
        [JsonProperty("stepClaimedMask")]     public int    StepClaimedMask     { get; set; }
        [JsonProperty("kcalClaimedMask")]     public int    KcalClaimedMask     { get; set; }
        [JsonProperty("feedingUnlock")]       public int    FeedingUnlock       { get; set; }
        [JsonProperty("kcalUnlock")]          public int    KcalUnlock          { get; set; }
        [JsonProperty("kcalTimeUnlock")]      public float  KcalTimeUnlock      { get; set; }
        [JsonProperty("walkingUnlock")]       public int    WalkingUnlock       { get; set; }
        [JsonProperty("walkingTimeUnlock")]   public float  WalkingTimeUnlock   { get; set; }
        [JsonProperty("lastUpdate")]          public long   LastUpdate          { get; set; } // unix ms
    }

    /// <summary>
    /// Single streak entry as returned by the server.
    /// pull type: "user_streak"
    /// </summary>
    public class ServerStreakEntry
    {
        [JsonProperty("type")]              public string Type             { get; set; }
        [JsonProperty("streakCount")]       public int    StreakCount      { get; set; }
        [JsonProperty("lastActivityDate")]  public long?  LastActivityDate { get; set; }  // unix ms
        [JsonProperty("claimed")]           public bool   Claimed          { get; set; }
        // Only used by the "days" entry: latest-7-days status array (see StreakDayStatus).
        [JsonProperty("daysStatus")]        public int[]  DaysStatus       { get; set; }
        // Only used by the "days" entry: unix-ms of the first day of the current unbroken Checked run
        // (the weekly MasterOfConsistency anchor); null = no active run.
        [JsonProperty("firstDayChecked")]   public long?  FirstDayChecked  { get; set; }
        // Only used by the "recovery" entry: start of the active Recovery Window (unix-ms; null = no
        // active window) and the actual meditation seconds accumulated toward the recovery target.
        [JsonProperty("recoveryStartDate")]       public long?  RecoveryStartDate       { get; set; }
        [JsonProperty("recoveryTimeAccumulated")] public float  RecoveryTimeAccumulated { get; set; }
    }

    // ══════════════════════════════════════════════════════════════════════════
    // ServerBackup
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Unity equivalent of ServerBackup.ts.
    ///
    /// Responsible for:
    ///   1. Clearing all local PlayerPrefs data.
    ///   2. Pulling all user data from the server and feeding it back into each
    ///      singleton manager.
    ///
    /// Call <see cref="LoadFromServerAsync"/> after a successful Google login
    /// (login or force-login) so the device mirrors the server state exactly.
    ///
    /// API pull types used (matches React ServerBackup.ts):
    ///   "user_fish"         → FishManager
    ///   "user_fish_tank"    → FishTankManager
    ///   "user_landscape"    → LandscapeManager
    ///   "user_balance_v2"      → BalancesManager
    ///   "user_spirit_level" → SpiritLevelManager
    ///   "user_reward_ads"   → ShopAdsManager
    ///   "user_daily"        → DailyManager
    ///   "user_streak"       → StreakManager
    ///   "user_avatar"       → AvatarManager
    ///   "user_achievement"  → AchievementManager
    /// </summary>
    public class ServerBackup
    {
        public static ServerBackup Instance { get; private set; }

        // ── Fish names by imageId (mirrors fishNames in Fish.ts) ─────────────
        private static readonly string[] FishNames =
            { "fish1", "fish2", "fish3", "fish4", "fish5", "fish6" };

        // ── Rarity int → string (mirrors rarityFromNumber in Fish.ts) ────────
        private static string RarityFromNumber(int n) => n switch
        {
            0 => "common",
            1 => "rare",
            2 => "super_rare",
            3 => "epic",
            4 => "legend",
            5 => "super_legend",
            _ => "common"
        };

        // ── Lifecycle ─────────────────────────────────────────────────────────

        public ServerBackup()
        {
            Instance = this;
        }

        public async UniTask InitAsync()
        {
        }

        // ══════════════════════════════════════════════════════════════════════
        // Main entry point
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Load all user data from the server for <paramref name="userName"/>.
        ///
        /// Steps (mirrors ServerBackup.ts – loadFromServer):
        ///   1. Clear all local PlayerPrefs data.
        ///   2. Pull each data type from the server and apply to the managers.
        ///
        /// Assumes the server is reachable and credentials are already saved in
        /// <see cref="UserService"/> / <see cref="SaveManager"/>.
        /// </summary>
        public async Task LoadFromServerAsync(string userName)
        {
            LogManager.Log($"[ServerBackup] Starting data restore for user: {userName}");

            // ── Step 1: Clear all local storage data ──────────────────────────
            // Preserve subscription state – tied to App/Play Store account,
            // not to the game account.
            SaveManager.DeleteAll();
            SaveManager.Flush();
            CheatManager.SetCheatData(new CheatMeditation());

            // Reset the LeaderboardManager's in-memory cache too. It's a session-long singleton, and
            // an account switch from Settings does NOT go through RestartLoginFlow (which is what
            // resets it on sign-out), so without this the previous account's cached season standing
            // survives. The post-login fetch's ApplySeasonData then floors the new account's freshly
            // fetched season star core with that stale (often higher) previous value via the season
            // "never goes down" merge — the season board keeps showing the old account's data even
            // though lifetime updates fine (ApplyLifetimeData fully trusts the server, no floor).
            // DeleteAll above only wipes the persisted save, not these in-memory fields.
            LeaderboardManager.Instance?.ResetState();

            // Same story for Avatar and Achievement: an account switch from Settings does NOT go
            // through RestartLoginFlow, and DeleteAll only wipes the persisted save — not these
            // session-long singletons' in-memory fields. Unlike Fish/Balances/etc. (whose
            // ApplyServerData is a wholesale replace), these two do NOT fully replace on restore:
            //   • AchievementManager.ApplyServerData is a MERGE (upsert-by-type) — types the new
            //     account's server record omits keep the previous account's values.
            //   • Avatar's LoadAvatarAsync SKIPS ApplyServerData when the server returns null (a
            //     brand-new account has no stored avatar), leaving the previous avatar in place.
            // Resetting to defaults here turns both into an effective replace: the pull then merges/
            // applies onto a clean slate, and a new account is left at defaults (avatar=Default,
            // achievements re-seeded by EnsureSeededAndPush) instead of inheriting the old account's
            // data. The merge's local-null guard still protects the boot self-heal path
            // (ReconcileFromServerIfSeededEmptyAsync), which does not run through here.
            AvatarManager.Instance?.ResetState();
            AchievementManager.Instance?.ResetState();

            // Same story for the pack-purchase cache (meditation_pack "bought today" state): it's a
            // session-long static that survives the account switch, and DeleteAll only wipes the
            // persisted save. Without this reset + the SyncFromServer pull below, the previous
            // account's "bought" bool leaks into the new account and keeps the pack hidden in the shop.
            PackPurchaseService.ResetState();
            LogManager.Log("[ServerBackup] Local data cleared.");

            // ── Step 2: Re-save credentials so subsequent API calls still work ─
            // (DeleteAll wiped them; UserService still has them in memory)
            UserService.Instance?.PersistCredentials();

            // ── Step 3: Pull and apply each data domain ───────────────────────
            await LoadFishAsync();
            await LoadFishTankAsync();
            await LoadLandscapeAsync();
            await LoadBalancesAsync();
            await LoadSpiritLevelAsync();
            await LoadStreakAsync();
            await LoadShopAdsAsync();
            await LoadDailyAsync();
            await LoadAvatarAsync();
            await LoadPlaytimeAsync();
            await LoadTutorialAsync();
            await LoadAchievementAsync();
            await ManualConfigService.SyncFromServer();
            await PackPurchaseService.SyncFromServer();

            // Clear stale MeditationManager decor/background state that references the
            // previous user's data, then re-render the background for the new user.
            MeditationManager.Instance.SyncUserStats();
            MeditationManager.Instance.RefreshBackgroundForNewUser();
            BackgroundAnimation.Instance?.PlayBackground();
            AdsManager.Instance?.RefreshBannerForNewLogin();

            LogManager.Log($"[ServerBackup] Data restore completed for user: {userName}");
        }

        // ══════════════════════════════════════════════════════════════════════
        // Per-domain load helpers
        // ══════════════════════════════════════════════════════════════════════

        // ── Fish ──────────────────────────────────────────────────────────────

        private async Task LoadFishAsync()
        {
            if (ServerApiCall.Instance == null) { Warn("fish"); return; }

            var resp = await ServerApiCall.Instance.Pull<List<ServerFishItem>>("user_fish");
            if (!resp.Success)
            {
                LogManager.LogWarning($"[ServerBackup] LoadFish failed: {resp.Error?.Message}");
                return;
            }

            var serverList = resp.Data ?? new List<ServerFishItem>();
            var fishes     = new List<FishData>();

            foreach (var s in serverList)
            {
                var rarity   = RarityFromNumber(s.Rarity -1);
                var cfg      = FishManager.GetRarityConfig(rarity);
                var name     = (!string.IsNullOrEmpty(s.Renderer?.Animation))
                    ? s.Renderer.Animation
                    : (s.ImageId < FishNames.Length ? FishNames[s.ImageId] : "fish1");

                fishes.Add(new FishData
                {
                    id          = s.Id,
                    name        = name,
                    displayName = $"FI {FishTankManager.RarityDisplayName(rarity)} {s.Id}",
                    rarity      = rarity,
                    weight      = cfg?.weight    ?? 1,
                    bonusRate   = cfg?.bonusRate ?? 0f,
                    fishTankId  = s.FishTankId ?? -1,
                });
            }

            FishManager.Instance?.ApplyServerData(fishes);
            LogManager.Log($"[ServerBackup] Loaded {fishes.Count} fish.");
        }

        // ── Fish Tank ─────────────────────────────────────────────────────────

        private async Task LoadFishTankAsync()
        {
            if (ServerApiCall.Instance == null) { Warn("fish_tank"); return; }

            var resp = await ServerApiCall.Instance.Pull<List<ServerFishTankItem>>("user_fish_tank");
            if (!resp.Success)
            {
                LogManager.LogWarning($"[ServerBackup] LoadFishTank failed: {resp.Error?.Message}");
                return;
            }

            var serverList = resp.Data ?? new List<ServerFishTankItem>();
            var tanks      = new List<FishTankData>();

            foreach (var s in serverList)
            {
                var rarity          = RarityFromNumber(s.Rarity - 1);
                var cfg             = FishTankManager.GetRarityConfig(rarity);
                var claimTimeMs     = (cfg != null) ? (long)cfg.claimTimeMinutes * 60_000L : 0L;
                var cooldownEnd     = (s.LastClaimedTime > 0) ? (s.LastClaimedTime ?? 0L) + claimTimeMs : 0L;

                tanks.Add(new FishTankData
                {
                    id               = s.Id,
                    name             = rarity,
                    displayName      = $"FT {FishTankManager.RarityDisplayName(rarity)} {s.Id}",
                    rarity           = rarity,
                    active           = s.Active,
                    isBackground     = s.IsBackground,
                    decorSlot        = cfg?.decorSlot            ?? 8,
                    curDecorSlot     = s.CurDecorSlot,
                    cooldownEnd      = cooldownEnd,
                    fishTankId       = s.Id,
                    curStarCore      = s.CurStarCore,
                    starCoreCapacity = s.StarCoreCapacity,
                    listFish         = s.ListFish     ?? new List<int>(),
                    listLandscape    = s.ListLandscape ?? new List<int>(),
                    pedestalId       = s.PedestalId,
                    backgroundPath   = !string.IsNullOrEmpty(s.BackgroundPath)
                        ? s.BackgroundPath
                        : FishTankManager.GetRandomBackgroundPath(rarity),
                });
            }

            FishTankManager.Instance?.ApplyServerData(tanks);
            LogManager.Log($"[ServerBackup] Loaded {tanks.Count} fish tanks.");
        }

        // ── Landscape ─────────────────────────────────────────────────────────

        private async Task LoadLandscapeAsync()
        {
            if (ServerApiCall.Instance == null) { Warn("landscape"); return; }

            var resp = await ServerApiCall.Instance.Pull<List<ServerLandscapeItem>>("user_landscape");
            if (!resp.Success)
            {
                LogManager.LogWarning($"[ServerBackup] LoadLandscape failed: {resp.Error?.Message}");
                return;
            }

            var serverList = resp.Data ?? new List<ServerLandscapeItem>();
            var landscapes = new List<LandscapeData>();

            foreach (var s in serverList)
            {
                if (s.IsDeleted) continue;          // skip soft-deleted records

                var rarity = RarityFromNumber(s.Rarity -1);
                var cfg    = LandscapeManager.GetRarityConfig(rarity);
                var name   = (s.Name ?? "").Replace("\"", "");
                if (string.IsNullOrEmpty(name)) name = "landscape";

                landscapes.Add(new LandscapeData
                {
                    id          = s.Id,
                    name        = name,
                    displayName = $"LA {FishTankManager.RarityDisplayName(rarity)} {s.Id}",
                    rarity      = rarity,
                    weight      = cfg?.decorWeight ?? 1,
                    bonusRate   = cfg?.bonusRate   ?? 0f,
                    fishTankId  = s.FishTankId ?? -1,
                    pedestalPos = s.PedestalPos,
                    creature    = s.Creature,
                });
            }

            LandscapeManager.Instance?.ApplyServerData(landscapes);
            LogManager.Log($"[ServerBackup] Loaded {landscapes.Count} landscapes.");
        }

        // ── Balances ──────────────────────────────────────────────────────────

        private async Task LoadBalancesAsync()
        {
            if (ServerApiCall.Instance == null) { Warn("balance"); return; }

            var resp = await ServerApiCall.Instance.Pull<ServerBalanceData>("user_balance_v2");
            if (!resp.Success || resp.Data == null)
            {
                LogManager.LogWarning($"[ServerBackup] LoadBalances failed: {resp.Error?.Message}");
                return;
            }

            BalancesManager.Instance?.ApplyServerData(resp.Data.Token, resp.Data.StarCore, resp.Data.ZenPoint);
            LogManager.Log($"[ServerBackup] Loaded balances – token={resp.Data.Token} starCore={resp.Data.StarCore} zenPoint={resp.Data.ZenPoint}");
        }

        // ── Spirit Level ──────────────────────────────────────────────────────

        private async Task LoadSpiritLevelAsync()
        {
            if (ServerApiCall.Instance == null) { Warn("spirit_level"); return; }

            var resp = await ServerApiCall.Instance.Pull<ServerSpiritLevelData>("user_spirit_level");
            if (!resp.Success || resp.Data == null)
            {
                LogManager.LogWarning($"[ServerBackup] LoadSpiritLevel failed: {resp.Error?.Message}");
                return;
            }

            SpiritLevelManager.Instance?.ApplyServerData(resp.Data.Level);
            LogManager.Log($"[ServerBackup] Loaded spirit level: {resp.Data.Level}");
        }

        // ── Streak ────────────────────────────────────────────────────────────

        /// <summary>
        /// Pulls streak data from the server and applies it via StreakManager.
        /// Mirrors StreakManager.loadStreakDataFromServer() in React.
        /// </summary>
        private async Task LoadStreakAsync()
        {
            if (ServerApiCall.Instance == null) { Warn("streak"); return; }

            var resp = await ServerApiCall.Instance.Pull<List<ServerStreakEntry>>("user_streak");
            if (!resp.Success || resp.Data == null)
            {
                LogManager.LogWarning($"[ServerBackup] LoadStreak failed: {resp.Error?.Message}");
                return;
            }

            if (StreakManager.Instance != null)
            {
                StreakManager.Instance.ApplyServerData(resp.Data);
            }
            else
            {
                // Fallback: StreakManager not yet created — write the fields directly so
                // Load() picks them up later.
                var d = SaveManager.Get<StreakSaveData>();
                foreach (var entry in resp.Data)
                {
                    if (string.IsNullOrEmpty(entry.Type)) continue;
                    var act = entry.Type.ToLower();
                    string dateStr = entry.LastActivityDate.HasValue
                        ? DateTimeOffset.FromUnixTimeMilliseconds(entry.LastActivityDate.Value)
                            .UtcDateTime.ToString("yyyy-MM-dd")
                        : "";
                    if (act == "meditation")
                    {
                        d.meditationCount   = entry.StreakCount;
                        d.meditationClaimed = entry.Claimed;
                        d.meditationDate    = dateStr;
                        if (d.meditationCount != 1 || d.meditationDate != d.tutorialStreakDate || d.meditationClaimed)
                            d.tutorialStreakDate = "";
                    }
                    else if (act == "walk")
                    {
                        d.walkCount   = entry.StreakCount;
                        d.walkClaimed = entry.Claimed;
                        d.walkDate    = dateStr;
                    }
                    else if (act == "recovery")
                    {
                        d.recoveryWindowStartDate = entry.RecoveryStartDate.HasValue
                            ? DateTimeOffset.FromUnixTimeMilliseconds(entry.RecoveryStartDate.Value).UtcDateTime.ToString("O")
                            : "";
                        d.recoveryTimeAccumulated = entry.RecoveryTimeAccumulated;
                    }
                }
                SaveManager.Save(d);
                SaveManager.Flush();
            }
            LogManager.Log($"[ServerBackup] Loaded {resp.Data.Count} streak entries.");
        }

        // ── Shop Ads ──────────────────────────────────────────────────────────

        private async Task LoadShopAdsAsync()
        {
            if (ServerApiCall.Instance == null) { Warn("reward_ads"); return; }

            var resp = await ServerApiCall.Instance.Pull<ServerRewardAdsData>("user_reward_ads");
            if (!resp.Success || resp.Data == null)
            {
                LogManager.LogWarning($"[ServerBackup] LoadShopAds failed: {resp.Error?.Message}");
                return;
            }

            ShopAdsManager.Instance?.ApplyServerData(resp.Data);
            LogManager.Log($"[ServerBackup] Loaded shop ads – diamondUsed={resp.Data.Diamond} meditation={resp.Data.Meditation}");
        }

        // ── Daily ─────────────────────────────────────────────────────────────

        private async Task LoadDailyAsync()
        {
            if (ServerApiCall.Instance == null) { Warn("daily"); return; }

            var resp = await ServerApiCall.Instance.Pull<ServerDailyData>("user_daily");
            if (!resp.Success || resp.Data == null)
            {
                LogManager.LogWarning($"[ServerBackup] LoadDaily failed: {resp.Error?.Message}");
                return;
            }

            DailyManager.Instance?.ApplyServerData(resp.Data);
            LogManager.Log($"[ServerBackup] Loaded daily – date={resp.Data.Date} starCore={resp.Data.StarCore} step={resp.Data.Step} kcal={resp.Data.Kcal}");
        }

        // ── Avatar ────────────────────────────────────────────────────────────

        private async Task LoadAvatarAsync()
        {
            if (ServerApiCall.Instance == null) { Warn("avatar"); return; }

            var resp = await ServerApiCall.Instance.Pull<string>("user_avatar");
            if (!resp.Success || resp.Data == null)
            {
                LogManager.LogWarning($"[ServerBackup] LoadAvatar failed: {resp.Error?.Message}");
                return;
            }

            var avatarData = UserAvatarData.ParseFromServer(resp.Data);
            AvatarManager.Instance?.ApplyServerData(avatarData);
            LogManager.Log("[ServerBackup] Loaded avatar.");
        }
        
        // ── Playtime ────────────────────────────────────────────────────────────

        private async Task LoadPlaytimeAsync()
        {
            if (ServerApiCall.Instance == null) { Warn("playtime"); return; }

            var resp = await ServerApiCall.Instance.Pull<float>("user_playtime");
            if (!resp.Success || resp.Data == null)
            {
                LogManager.LogWarning($"[ServerBackup] LoadPlaytime failed: {resp.Error?.Message}");
                return;
            }

            MeditationManager.Instance?.ApplyServerPlaytimeData(resp.Data);
            LogManager.Log("[ServerBackup] Loaded playtime.");
        }

        // ── Tutorial ──────────────────────────────────────────────────────────

        private async Task LoadTutorialAsync()
        {
            if (ServerApiCall.Instance == null) { Warn("tutorial"); return; }

            var resp = await ServerApiCall.Instance.PullTutorialAsync();
            if (!resp.Success || resp.Data == null) return;

            UserService.Instance?.ApplyServerTutorialData(resp.Data.TutorialMainState, resp.Data.FusionTutorialMainState, resp.Data.WalkingTutorialState, resp.Data.StarCoreTutorialState, resp.Data.KcalTutorialState);
            LogManager.Log($"[ServerBackup] Loaded tutorial – tutorialMainState={resp.Data.TutorialMainState} fusionTutorialMainState={resp.Data.FusionTutorialMainState} walkingTutorialMainState={resp.Data.WalkingTutorialState} starCoreTutorialState={resp.Data.StarCoreTutorialState} kcalTutorialState={resp.Data.KcalTutorialState}");
        }

        // ── Achievement ───────────────────────────────────────────────────────

        private async Task LoadAchievementAsync()
        {
            if (ServerApiCall.Instance == null) { Warn("achievement"); return; }
            if (AchievementManager.Instance == null) return;

            var (pulled, hadData) = await AchievementManager.Instance.PullFromServerAsync();
            if (pulled)
            {
                // Backfill any missing default entry, then push once. A brand-new account (empty
                // server record) stores its full seeded set; an existing account only pushes newly
                // backfilled types (or makes no call when nothing was missing).
                AchievementManager.Instance.EnsureSeededAndPush(forceFullPush: !hadData);
            }
            LogManager.Log("[ServerBackup] Loaded achievement.");
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static void Warn(string domain)
            => LogManager.LogWarning($"[ServerBackup] ServerApiCall not available – skipping {domain}.");
    }
}


