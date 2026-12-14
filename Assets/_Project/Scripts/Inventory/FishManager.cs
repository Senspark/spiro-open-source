using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Inventory
{
    // ── Rarity config (mirrors rarityConfigs in src/Types/Fish.ts) ────────────

    [Serializable]
    public class FishRarityConfig
    {
        public string rarity;
        public int    weight;    // decor slot cost
        public float  bonusRate; // bonus multiplier
    }

    /// <summary>
    /// Singleton manager for all Fish inventory data.
    ///
    /// Mirrors the business logic of FishManager.ts (src/Services/FishManager.ts).
    /// Persistence: SaveManager (Category.Fish, see FishSaveData).
    ///
    /// Attach to a persistent GameObject (e.g. "Managers") in the Loading scene.
    /// DontDestroyOnLoad is applied in Awake.
    /// </summary>
    public class FishManager
    {
        public static FishManager Instance { get; private set; }

        // ── Sort preference for the Fish inventory sub-tab ────────────────────
        // Persisted per-tab so each aquarium sub-tab keeps its own main/sub sort. Read when the Fish
        // tab is shown and written when its sort buttons are cycled (AquariumInventoryPanel). Stored
        // on this manager's own save file; written straight through SaveManager (local UI pref, no
        // server push).
        public MainSortingType MainSort
        {
            get => SaveManager.Get<FishSaveData>().mainSort;
            set { var d = SaveManager.Get<FishSaveData>(); d.mainSort = value; SaveManager.Save(d); }
        }
        public SubSortingType SubSort
        {
            get => SaveManager.Get<FishSaveData>().subSort;
            set { var d = SaveManager.Get<FishSaveData>(); d.subSort = value; SaveManager.Save(d); }
        }

        // ── Keys now centralised in SaveManager ───────────────────────────────

        // ── Internal state ────────────────────────────────────────────────────
        private List<FishData> _fishes = new();
        private int _nextId = 0;

        /// <summary>id → signature (SyncSignatureUtil.Compute) of that fish as of the last
        /// successful push. Used by <see cref="PushToServerAsync"/> to diff and send
        /// only new/changed fish, plus tombstones for fish removed since.</summary>
        private Dictionary<int, string> _syncedSignatures = new();

        /// <summary>True only when the last push attempt failed and its delta is still unsynced.
        /// Set false on every successful push. Gates the PendingSyncCoordinator flush (triggered by
        /// another manager's successful push) so it only retries when there's a real, known-failed
        /// delta to resend — not a speculative re-check on every unrelated push.</summary>
        private bool _hasPendingPush;

        public int Count => _fishes.Count;

        public List<FishData> TestFishes { get; private set; } = new();

        // ── Rarity table (mirrors rarityConfigs in Fish.ts) ──────────────────
        public static readonly FishRarityConfig[] RarityConfigs =
        {
            new() { rarity="common",       weight=1, bonusRate=0.10f },
            new() { rarity="rare",         weight=2, bonusRate=0.30f },
            new() { rarity="super_rare",   weight=3, bonusRate=0.50f },
            new() { rarity="epic",         weight=4, bonusRate=0.70f },
            new() { rarity="legend",       weight=5, bonusRate=0.95f },
            new() { rarity="super_legend", weight=6, bonusRate=1.20f },
        };

        // ── Fish names (mirrors fishNames / epicAnimations / legendAnimations / superLegendAnimations in Fish.ts) ─
        // common, rare, super_rare all use FishNames
        private static readonly string[] FishNames = { "fish1", "fish2", "fish3", "fish4", "fish5", "fish6" };

        private static readonly string[] EpicAnimations = {
            "spirit_catfish", "twilight_angelfish", "sunscle_guppy", "glass_butterfly_fish",
            "golden_leaf_tetra", "lotus_carp", "sakura_medaka", "luminious_seahorse",
            "jade_puffer", "moonlight_arowana"
        };
        private static readonly string[] LegendAnimations = {
            "crystal_shrimp", "crystal_jelly_fish", "celestial_betta", "pearl_lantern_fish",
            "obsidian_lion_fish", "rainbow_discus", "aurora_gourami", "golden_butterfly_fish",
            "koi_of_the_four", "wisper_eel", "mystic_stingray"
        };
        private static readonly string[] SuperLegendAnimations = {
            "crystal_lotus_jellyfish", "phoenix_koi", "dragon_carp", "mythic_kirin_fish",
            "ice_crystal_betta", "thunder_eel", "nebula_discus", "void_ray", "solar_arowana"
        };

        // ── Lifecycle ─────────────────────────────────────────────────────────

        public FishManager()
        {
            Instance = this;
            PendingSyncCoordinator.Register(() => _hasPendingPush ? PushToServerAsync() : Task.CompletedTask);
        }

        public async UniTask InitAsync()
        {
            Load();
            CreateAllFishForTesting();
        }

        // ── Persistence ───────────────────────────────────────────────────────

        /// <summary>
        /// Load fish from SaveManager.
        /// If no saved data exists, seeds test data.
        /// Mirrors loadFishes() in FishManager.ts.
        /// </summary>
        private void Load()
        {
            var d = SaveManager.Get<FishSaveData>();
            _syncedSignatures = new Dictionary<int, string>(d.syncSignatures);
            _nextId = d.nextId;

            if (d.fishes != null && d.fishes.Count > 0)
            {
                _fishes = new List<FishData>(d.fishes);
                foreach (var f in _fishes)
                {
                    if (f.id >= _nextId) _nextId = f.id + 1;
                    if (f.fishSize == 0f) f.fishSize = 1.0f;
                }
                LogManager.Log($"[FishManager] Loaded {_fishes.Count} fish from SaveManager.");
                _ = PushToServerAsync(); // flush any delta left unsynced by a previously-failed push
                return;
            }
            // We dont add seed test data anymore, if not have we buy new item on shop like a normal flow

//             LogManager.Log("[FishManager] No saved data found – seeding test data.");
//             SeedTestData();
        }

        // ── Delta-sync baseline persistence ───────────────────────────────────

        private void SaveSyncBaseline()
        {
            var d = SaveManager.Get<FishSaveData>();
            d.syncSignatures = new Dictionary<int, string>(_syncedSignatures);
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        /// <summary>Reset the baseline to exactly match the current in-memory collection.
        /// Used after a full server restore so pulled data is never echoed back as a push.</summary>
        private void RebuildSyncBaseline()
        {
            _syncedSignatures = new Dictionary<int, string>();
            foreach (var f in _fishes)
                _syncedSignatures[f.id] = Signature(f);
            SaveSyncBaseline();
        }

        /// <summary>Stable signature of a fish's persisted fields, used to detect changes.</summary>
        private static string Signature(FishData f) => SyncSignatureUtil.Compute(f);

        // Newly-created Rare-and-up fish awaiting credit to the MasterCollector personal best. Deferred
        // so a batched create (save:false) credits once when the caller finally calls Save(), rather
        // than pushing per item. Flushed in Save().
        private int _pendingMasterCollector;

        // Newly-created fish (ALL rarities) awaiting credit to the MarineCollector reward. MarineCollector
        // counts the cumulative quantity of fish ever CREATED — it only ever increases, so fusion
        // consuming materials (RemoveFishById, which doesn't touch this) never lowers it; a fusion of
        // 3→1 nets +1 (the created output only). Same deferred/batched flushing as _pendingMasterCollector.
        private int _pendingMarineCollector;

        // Queue created fish toward achievements: every fish counts toward MarineCollector (cumulative
        // total created, all rarities); Rare-and-up additionally count toward MasterCollector.
        private void QueueMasterCollector(List<FishData> created)
        {
            foreach (var f in created)
            {
                _pendingMarineCollector++;
                if (RarityToInt(f.rarity) >= RarityToInt("rare")) _pendingMasterCollector++;
            }
        }

        /// <summary>Save fish to persistent storage via SaveManager. Mirrors saveFishes().</summary>
        public void Save(bool isPushToServer = true)
        {
            var d = SaveManager.Get<FishSaveData>();
            d.nextId = _nextId;
            d.fishes = new List<FishData>(_fishes);
            SaveManager.Save(d);
            SaveManager.Flush();
            Spiro.Notification.NotificationDecorTrigger.CheckAndScheduleDecorEvents();
            if (isPushToServer) _ = PushToServerAsync();
            EventManager.Instance.Emit(EventKey.RefreshInventoryRedDot);
            // Only clear the pending count once it has actually been handed off to AchievementManager;
            // if the manager isn't available yet (early boot / post-sign-out), keep it pending so the
            // next Save() retries the credit instead of silently dropping it.
            if (_pendingMasterCollector > 0 && AchievementManager.Instance != null)
            {
                AchievementManager.Instance.UpdatePersonalBest(
                    AchievementType.MasterCollector, _pendingMasterCollector);
                _pendingMasterCollector = 0;
            }
            // Credit newly-created fish toward the cumulative MarineCollector count. Increment-only —
            // NOT set from GetFishes().Count, because fusion removes materials from inventory, so the
            // live count isn't the number of fish ever created; only creates add to it (fusion 3→1 nets
            // +1). The never-below-inventory floor is applied once at boot in
            // AchievementManager.UpdateRewardsInternal (set-if-greater), not per-save.
            // Same null-guard as _pendingMasterCollector above: keep the count pending until it's
            // actually handed off, so an unavailable AchievementManager can't silently drop the credit.
            if (_pendingMarineCollector > 0 && AchievementManager.Instance != null)
            {
                AchievementManager.Instance.UpdateReward(
                    AchievementType.MarineCollector, _pendingMarineCollector);
                _pendingMarineCollector = 0;
            }
            AchievementManager.Instance?.RefreshSuperLegendCollection();
        }

        private static int RarityToInt(string rarity) => rarity switch
        {
            "common"       => 1,
            "rare"         => 2,
            "super_rare"   => 3,
            "epic"         => 4,
            "legend"       => 5,
            "super_legend" => 6,
            _              => 1
        };

        private static int FishImageId(string name)
        {
            int idx = System.Array.IndexOf(FishNames, name);
            return idx >= 0 ? idx : 0;
        }

        /// <summary>Build the server wire object for a single fish (full field set).</summary>
        private static object BuildWireObject(FishData f)
        {
            bool isAnimated = (f.rarity == "epic" || f.rarity == "legend" || f.rarity == "super_legend");
            int imgId = isAnimated ? 0 : FishImageId(f.name);
            return new {
                id          = f.id,
                name        = f.name,
                displayName = f.displayName,
                rarity      = RarityToInt(f.rarity),
                weight      = f.weight,
                bonusRate   = f.bonusRate,
                fishTankId  = f.fishTankId,
                imageId     = imgId,
                isDeleted   = false,
                type        = "fish",
                renderer    = new {
                    type      = isAnimated ? 1 : imgId + 1,
                    fin       = 1,
                    tail      = 1,
                    animation = isAnimated ? f.name : (string)null,
                },
            };
        }

        /// <summary>
        /// Push only fish that are new or changed since the last successful push, plus
        /// tombstones for fish that existed in the last synced baseline but are gone now
        /// (e.g. consumed by fusion). Skips the network call entirely if nothing changed.
        /// The server is expected to upsert by id and delete on isDeleted=true — see
        /// _Project/Plan/delta_sync_server.md.
        /// </summary>
        private async Task PushToServerAsync()
        {
            if (ServerApiCall.Instance == null) return;

            var payload  = new List<object>();
            var sentSigs = new Dictionary<int, string>(); // new/updated ids about to be sent
            var sentDeletes = new List<int>();            // baseline ids about to be tombstoned

            foreach (var f in _fishes)
            {
                var sig = Signature(f);
                if (_syncedSignatures.TryGetValue(f.id, out var baselineSig) && baselineSig == sig)
                    continue; // unchanged since last successful push

                payload.Add(BuildWireObject(f));
                sentSigs[f.id] = sig;
            }

            var currentIds = new HashSet<int>();
            foreach (var f in _fishes) currentIds.Add(f.id);
            foreach (var kv in _syncedSignatures)
            {
                if (currentIds.Contains(kv.Key)) continue;
                payload.Add(new { id = kv.Key, isDeleted = true, type = "fish" });
                sentDeletes.Add(kv.Key);
            }

            if (payload.Count == 0) return; // nothing new/changed/removed since last successful sync

            var resp = await ServerApiCall.Instance.Push<object>("push_fish", payload);
            if (resp.Success)
            {
                foreach (var kv in sentSigs) _syncedSignatures[kv.Key] = kv.Value;
                foreach (var id in sentDeletes) _syncedSignatures.Remove(id);
                SaveSyncBaseline();
                _hasPendingPush = false;
                LogManager.Log($"[FishManager] Pushed {payload.Count} fish delta(s) to server.");
            }
            else
            {
                _hasPendingPush = true;
                LogManager.LogWarning($"[FishManager] Push fish failed: {resp.Error?.Message}");
            }
        }

        // ── Test data ─────────────────────────────────────────────────────────

        /// <summary>
        /// Seed a variety of fish across all rarity tiers for testing.
        /// Some fish are pre-assigned to fish tank id=1 (the first test tank).
        /// Mirrors createAllFishes() in FishManager.ts.
        /// </summary>
        public void SeedTestData()
        {
            // common, rare, super_rare use FishNames; epic/legend/super_legend use animation names
            // (mirrors createAllFishes() in FishManager.ts)
            CreateFishBatch(FishNames,              "common",       assignFirstToTank: 1);
            CreateFishBatch(FishNames,              "rare",         assignFirstToTank: 1);
            CreateFishBatch(FishNames,              "super_rare",   assignFirstToTank: 1);
            CreateFishBatch(EpicAnimations,         "epic",         assignFirstToTank: -1);
            CreateFishBatch(LegendAnimations,       "legend",       assignFirstToTank: -1);
            CreateFishBatch(SuperLegendAnimations,  "super_legend", assignFirstToTank: -1);

            Save();
            LogManager.Log($"[FishManager] Seeded {_fishes.Count} test fish.");
        }

        /// <summary>
        /// Create one test FishData per unique fish variant across all rarities.
        /// Items use id=-1 (never persisted). Result is stored in <see cref="TestFishes"/>.
        /// Mirrors createAllFishForTesting() in FishManager.ts.
        /// </summary>
        public List<FishData> CreateAllFishForTesting()
        {
            var created = new List<FishData>();

            foreach (var anim in EpicAnimations)
            {
                var cfg = GetConfig("epic");
                created.Add(new FishData { id = -1, name = anim,
                    displayName = $"FI {FishTankManager.RarityDisplayName("epic")} {anim}",
                    rarity = "epic", weight = cfg.weight, bonusRate = cfg.bonusRate, fishTankId = -1 });
            }
            foreach (var anim in LegendAnimations)
            {
                var cfg = GetConfig("legend");
                created.Add(new FishData { id = -1, name = anim,
                    displayName = $"FI {FishTankManager.RarityDisplayName("legend")} {anim}",
                    rarity = "legend", weight = cfg.weight, bonusRate = cfg.bonusRate, fishTankId = -1 });
            }
            foreach (var anim in SuperLegendAnimations)
            {
                var cfg = GetConfig("super_legend");
                created.Add(new FishData { id = -1, name = anim,
                    displayName = $"FI {FishTankManager.RarityDisplayName("super_legend")} {anim}",
                    rarity = "super_legend", weight = cfg.weight, bonusRate = cfg.bonusRate, fishTankId = -1 });
            }
            for (int i = 0; i < 6; i++)
            {
                var cfg = GetConfig("common");
                created.Add(new FishData { id = -1, name = FishNames[i],
                    displayName = $"FI {FishTankManager.RarityDisplayName("common")} {FishNames[i]}",
                    rarity = "common", weight = cfg.weight, bonusRate = cfg.bonusRate, fishTankId = -1 });
            }
            for (int i = 0; i < 6; i++)
            {
                var cfg = GetConfig("rare");
                created.Add(new FishData { id = -1, name = FishNames[i],
                    displayName = $"FI {FishTankManager.RarityDisplayName("rare")} {FishNames[i]}",
                    rarity = "rare", weight = cfg.weight, bonusRate = cfg.bonusRate, fishTankId = -1 });
            }
            for (int i = 0; i < 6; i++)
            {
                var cfg = GetConfig("super_rare");
                created.Add(new FishData { id = -1, name = FishNames[i],
                    displayName = $"FI {FishTankManager.RarityDisplayName("super_rare")} {FishNames[i]}",
                    rarity = "super_rare", weight = cfg.weight, bonusRate = cfg.bonusRate, fishTankId = -1 });
            }

            TestFishes = created;
            LogManager.Log($"[FishManager] CreateAllFishForTesting – {created.Count} test fish generated.");
            return created;
        }

        public bool CreateFishFromTestData(FishCreationData testData, bool save = true)
        {
            if (FishTankManager.GetTotalSlotCount() >= FishTankManager.MAX_SLOT) return false;
            string rarity = RarityHelper.ToSnakeCase(testData.rarity);
            string name = testData.name;
            var cfg = GetConfig(rarity);
            int id = GenerateId();

            _fishes.Add(new FishData
            {
                id          = id,
                name        = name,
                displayName = $"FI {FishTankManager.RarityDisplayName(rarity)} {id}",
                rarity      = rarity,
                isNew       = true,
                weight      = cfg.weight,
                bonusRate   = cfg.bonusRate,
                fishTankId  = testData.fishTankId,
                fishSize    = RandomFishSize(),
            });
            FishTankManager.Instance.AddFish(id, testData.fishTankId, cfg.weight, save);
            _pendingMarineCollector++;
            if (RarityToInt(rarity) >= RarityToInt("rare")) _pendingMasterCollector++;
            // Pass save == false when creating several fish in a loop (e.g. granting a premium tank's
            // full fish set), then call Save() once afterwards to avoid per-item server pushes.
            if (save) Save();
            return true;
        }

        private void CreateFishBatch(string[] names, string rarity, int assignFirstToTank)
        {
            var cfg = GetConfig(rarity);
            int count = Mathf.Min(Mathf.Min(2, names.Length), FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
            for (int i = 0; i < count; i++)
            {
                int id = GenerateId();
                int tankId = (i == 0) ? assignFirstToTank : -1;
                _fishes.Add(new FishData
                {
                    id          = id,
                    name        = names[i],
                    displayName = $"FI {FishTankManager.RarityDisplayName(rarity)} {id}",
                    rarity      = rarity,
                    isNew       = true,
                    weight      = cfg.weight,
                    bonusRate   = cfg.bonusRate,
                    fishTankId  = tankId,
                    fishSize    = RandomFishSize(),
                });
            }
        }

        /// <summary>Convert "golden_leaf_tetra" → "Golden Leaf Tetra".</summary>
        private static string SnakeToTitleCase(string snake)
        {
            if (string.IsNullOrEmpty(snake)) return snake;
            var parts = snake.Split('_');
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].Length > 0)
                    parts[i] = char.ToUpper(parts[i][0]) + parts[i].Substring(1);
            return string.Join(" ", parts);
        }

        // ── Queries ───────────────────────────────────────────────────────────

        /// <summary>
        /// Return all non-deleted fish using the canonical sort order.
        /// Sort: in-tank first → higher rarity → higher weight → higher id.
        /// Mirrors getFishes() in FishManager.ts.
        /// </summary>
        public List<FishData> GetFishes()
        {
            var result = new List<FishData>(_fishes);
            result.Sort((a, b) =>
            {
                bool inTankA = a.fishTankId != -1;
                bool inTankB = b.fishTankId != -1;
                if (inTankA != inTankB) return inTankA ? -1 : 1;

                int rd = FishTankManager.RarityOrder(b.rarity) - FishTankManager.RarityOrder(a.rarity);
                if (rd != 0) return rd;

                var cfgA = GetConfig(a.rarity);
                var cfgB = GetConfig(b.rarity);
                if (cfgA.weight != cfgB.weight) return cfgB.weight - cfgA.weight;

                return b.id - a.id;
            });
            return result;
        }

        /// <summary>Sort fish by id (newest or oldest first). Mirrors getFishesIdSort().</summary>
        public List<FishData> GetFishesIdSort(bool newestFirst)
        {
            var result = new List<FishData>(_fishes);
            result.Sort((a, b) => newestFirst ? b.id - a.id : a.id - b.id);
            return result;
        }

        /// <summary>Return a single fish by id, or null. Mirrors getById().</summary>
        public FishData GetById(int id) => _fishes.Find(f => f.id == id);

        /// <summary>
        /// Highest number of fish equipped in any single Fish Tank (fish not in a tank, fishTankId
        /// == -1, are ignored). Returns 0 when no fish are equipped. Drives the Feeding unlock.
        /// </summary>
        public int GetMaxFishInSingleTank()
        {
            var counts = new Dictionary<int, int>();
            int max = 0;
            foreach (var f in _fishes)
            {
                if (f.fishTankId == -1) continue;
                int c = counts.TryGetValue(f.fishTankId, out var v) ? v + 1 : 1;
                counts[f.fishTankId] = c;
                if (c > max) max = c;
            }
            return max;
        }

        // ── Mutations ─────────────────────────────────────────────────────────

        /// <summary>
        /// Assign a fish to a fish tank.
        /// Mirrors addFishTank() in FishManager.ts.
        /// Pass <paramref name="save"/> = false when assigning several fish in a loop, then call
        /// <see cref="Save()"/> once afterwards — Save() pushes to the server on every call.
        /// </summary>
        public void AddFishTank(int fishId, int fishTankId, bool save = true)
        {
            var fish = _fishes.Find(f => f.id == fishId);
            if (fish == null) { LogManager.LogError($"[FishManager] AddFishTank – fish {fishId} not found."); return; }
            if (fish.fishTankId != -1)
            {
                LogManager.LogWarning($"[FishManager] Fish {fishId} already in tank {fish.fishTankId}.");
                return;
            }
            fish.fishTankId = fishTankId;
            if (save)
            {
                Save();
                // Equipping changed the per-tank fish distribution — refresh the Feeding unlock.
                // Skipped for batched (save == false) calls; the caller's single Save() covers those,
                // and the Feeding gate recomputes on demand anyway.
                DailyManager.Instance?.RefreshFeedingUnlock();
            }
            LogManager.Log($"[FishManager] AddFishTank fishId={fishId} → tankId={fishTankId}");
        }

        /// <summary>
        /// Remove a fish from its current fish tank (set fishTankId to -1).
        /// Mirrors removeFishTank() in FishManager.ts.
        /// </summary>
        public void RemoveFishTank(int fishId, bool save = true)
        {
            var fish = _fishes.Find(f => f.id == fishId);
            if (fish == null) { LogManager.LogError($"[FishManager] RemoveFishTank – fish {fishId} not found."); return; }
            fish.fishTankId = -1;
            if (save)
            {
                Save();
                // Unequipping changed the per-tank fish distribution — refresh the Feeding unlock
                // (a no-op once already unlocked, since the value is frozen at the threshold).
                DailyManager.Instance?.RefreshFeedingUnlock();
            }
            LogManager.Log($"[FishManager] RemoveFishTank fishId={fishId}");
        }

        /// <summary>Remove a fish by id. Used by fusion to consume materials.</summary>
        public void RemoveFishById(int id, bool save = true)
        {
            _fishes.RemoveAll(f => f.id == id);
            if (save) Save();
            LogManager.Log($"[FishManager] RemoveFishById id={id}");
        }

        /// <summary>Clear all data (use for cheat/reset). Mirrors cheatClear().</summary>
        public void ClearData()
        {
            _fishes.Clear();
            _nextId = 0;
            _syncedSignatures.Clear();
            SaveSyncBaseline();
            Save();
        }

        // ── Shop creation ─────────────────────────────────────────────────────

        /// <summary>
        /// Cheat: create fish with a forced rarity (mirrors createFishWithRarity() in setup.ts).
        /// </summary>
        /// <summary>
        /// Cheat only: force every owned fish to <paramref name="size"/> (clamped to [0.5, 2.0] and
        /// rounded to 2 dp, matching the create paths), then persist + push once. Returns how many
        /// fish were changed.
        /// </summary>
        public int SetAllFishSize(float size)
        {
            float clamped = Mathf.Round(Mathf.Clamp(size, 0.5f, 2.0f) * 100f) / 100f;
            foreach (var f in _fishes)
                f.fishSize = clamped;
            Save();
            LogManager.Log($"[FishManager] SetAllFishSize count={_fishes.Count} size={clamped:F2}");
            return _fishes.Count;
        }

        // fishSize <= 0 means randomise; otherwise clamp to [0.5, 2.0] and round to 2 dp.
        public List<FishData> CreateFishWithRarity(int count, string rarity, float fishSize = -1f, bool save = true)
        {
            // An explicit size (cheat "force size") applies to every fish in the batch; a non-positive
            // size randomises, and each fish is rolled independently so a multi-fish grant (e.g. an
            // achievement tier awarding N fish) gets varied sizes — matching the Shop/Fusion paths,
            // which create one fish per call and so already re-roll per fish.
            bool  randomize = fishSize <= 0f;
            float forcedSize = randomize ? 0f : Mathf.Round(Mathf.Clamp(fishSize, 0.5f, 2.0f) * 100f) / 100f;

            var created = new List<FishData>();
            count = Mathf.Min(count, FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
            for (int i = 0; i < count; i++)
            {
                string name = GetFishNameByRarity(rarity);
                var cfg     = GetConfig(rarity);
                int id      = GenerateId();

                _fishes.Add(new FishData
                {
                    id          = id,
                    name        = name,
                    displayName = $"FI {FishTankManager.RarityDisplayName(rarity)} {id}",
                    rarity      = rarity,
                isNew       = true,
                    weight      = cfg.weight,
                    bonusRate   = cfg.bonusRate,
                    fishTankId  = -1,
                    fishSize    = randomize ? RandomFishSize() : forcedSize,
                });
                created.Add(_fishes[_fishes.Count - 1]);
            }
            QueueMasterCollector(created);
            if (save) Save();
            UserService.MaybeReadyFusionTutorial(_fishes.Count);
            LogManager.Log($"[FishManager] CreateFishWithRarity count={created.Count} rarity={rarity}");
            return created;
        }

        /// <summary>
        /// Create <paramref name="count"/> fish of the given rarity with distinct names where possible,
        /// in a single batch (one Save / one server push / one achievement credit). Unlike a
        /// create-then-reroll dedup (create a fish, discard it if the name collides, create again),
        /// this picks the names up front and never creates-and-discards — so it neither burns ids
        /// (GenerateId is monotonic and RemoveFishById doesn't reclaim) nor over-credits MarineCollector
        /// (increment-only; a discarded fish still counts). If the rarity's name pool has fewer than
        /// <paramref name="count"/> entries, names repeat once the distinct pool is exhausted.
        /// </summary>
        public List<FishData> CreateDistinctFishWithRarity(int count, string rarity, float fishSize = -1f)
        {
            bool  randomize  = fishSize <= 0f;
            float forcedSize = randomize ? 0f : Mathf.Round(Mathf.Clamp(fishSize, 0.5f, 2.0f) * 100f) / 100f;

            var created = new List<FishData>();
            count = Mathf.Min(count, FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
            var names = PickDistinctNames(GetNamePoolByRarity(rarity), count);
            for (int i = 0; i < count; i++)
            {
                var cfg = GetConfig(rarity);
                int id  = GenerateId();

                _fishes.Add(new FishData
                {
                    id          = id,
                    name        = names[i],
                    displayName = $"FI {FishTankManager.RarityDisplayName(rarity)} {id}",
                    rarity      = rarity,
                    isNew       = true,
                    weight      = cfg.weight,
                    bonusRate   = cfg.bonusRate,
                    fishTankId  = -1,
                    fishSize    = randomize ? RandomFishSize() : forcedSize,
                });
                created.Add(_fishes[_fishes.Count - 1]);
            }
            QueueMasterCollector(created);
            Save();
            UserService.MaybeReadyFusionTutorial(_fishes.Count);
            LogManager.Log($"[FishManager] CreateDistinctFishWithRarity count={created.Count} rarity={rarity}");
            return created;
        }

        /// Mirrors createFish() in FishManager.ts.
        /// isFree=true → only common/rare/super_rare (ad reward).
        /// </summary>
        public List<FishData> CreateFishes(int count, bool isFree = false)
        {
            var created = new List<FishData>();
            count = Mathf.Min(count, FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
            for (int i = 0; i < count; i++)
            {
                string rarity = FishTankManager.GetRandomRarity(isFree);
                string name   = GetFishNameByRarity(rarity);
                var cfg       = GetConfig(rarity);
                int id        = GenerateId();

                _fishes.Add(new FishData
                {
                    id          = id,
                    name        = name,
                    displayName = $"FI {FishTankManager.RarityDisplayName(rarity)} {id}",
                    rarity      = rarity,
                isNew       = true,
                    weight      = cfg.weight,
                    bonusRate   = cfg.bonusRate,
                    fishTankId  = -1,
                    fishSize    = RandomFishSize(),
                });
                created.Add(_fishes[_fishes.Count - 1]);
            }
            QueueMasterCollector(created);
            Save();
            UserService.MaybeReadyFusionTutorial(_fishes.Count);
            LogManager.Log($"[FishManager] CreateFishes count={created.Count} isFree={isFree}");
            return created;
        }

        private string GetFishNameByRarity(string rarity)
        {
            switch (rarity)
            {
                case "epic":
                    return EpicAnimations[UnityEngine.Random.Range(0, EpicAnimations.Length)];
                case "legend":
                    return LegendAnimations[UnityEngine.Random.Range(0, LegendAnimations.Length)];
                case "super_legend":
                    return SuperLegendAnimations[UnityEngine.Random.Range(0, SuperLegendAnimations.Length)];
                default:
                    return FishNames[UnityEngine.Random.Range(0, FishNames.Length)];
            }
        }

        // The name pool backing GetFishNameByRarity — common/rare/super_rare all draw from FishNames.
        private string[] GetNamePoolByRarity(string rarity) => rarity switch
        {
            "epic"         => EpicAnimations,
            "legend"       => LegendAnimations,
            "super_legend" => SuperLegendAnimations,
            _              => FishNames,
        };

        // Draws `count` names from `pool`: distinct while the pool lasts (sampled without replacement
        // from a shuffled copy), then — only if more are requested than the pool holds — wraps to a
        // freshly shuffled pool and repeats. Guarantees no create-and-discard is needed to avoid dupes.
        private static List<string> PickDistinctNames(string[] pool, int count)
        {
            var result = new List<string>(Mathf.Max(0, count));
            if (pool == null || pool.Length == 0) return result;
            var bag = new List<string>();
            while (result.Count < count)
            {
                if (bag.Count == 0)
                {
                    bag.AddRange(pool);
                    for (int i = bag.Count - 1; i > 0; i--)
                    {
                        int j = UnityEngine.Random.Range(0, i + 1);
                        (bag[i], bag[j]) = (bag[j], bag[i]);
                    }
                }
                result.Add(bag[^1]);
                bag.RemoveAt(bag.Count - 1);
            }
            return result;
        }

        // ── Server backup ─────────────────────────────────────────────────────

        /// <summary>
        /// Replace all local fish with server data.
        /// Called by <see cref="Spiro.Shared.ServerBackup"/> after a successful
        /// Google login restore. Mirrors loadFishFromServer() → saveFishes(false)
        /// in FishManager.ts.
        /// </summary>
        public void ApplyServerData(List<FishData> fishes)
        {
            _fishes = fishes ?? new List<FishData>();
            _nextId = 0;
            foreach (var f in _fishes)
                if (f.id >= _nextId) _nextId = f.id + 1;
            // The data we just pulled IS the server's current state — reset the delta baseline
            // to match it exactly, so it is never immediately re-pushed as "new".
            RebuildSyncBaseline();
            Save(false);
            LogManager.Log($"[FishManager] ApplyServerData – {_fishes.Count} fish loaded from server.");
        }

        // ── Private helpers ───────────────────────────────────────────────────

        private int GenerateId() => ++_nextId;

        // Weighted random size roll matching the four probability tiers.
        private static float RandomFishSize()
        {
            float[] rates  = { 0.49f, 0.49f, 0.01f, 0.01f };
            float   total  = 1.0f;
            float   rand   = UnityEngine.Random.Range(0f, total);
            float   cumulative = 0f;
            for (int i = 0; i < rates.Length; i++)
            {
                cumulative += rates[i];
                if (rand <= cumulative)
                {
                    float raw = i switch
                    {
                        0 => UnityEngine.Random.Range(1.0f, 1.2f),
                        1 => UnityEngine.Random.Range(0.8f, 1.0f),
                        2 => UnityEngine.Random.Range(1.8f, 2.0f),
                        _ => UnityEngine.Random.Range(0.5f, 0.6f),
                    };
                    return Mathf.Round(raw * 100f) / 100f;
                }
            }
            return 1.0f;
        }

        /// <summary>
        /// Public alias for the internal rarity config lookup.
        /// Used by <see cref="Spiro.Shared.ServerBackup"/> to map rarity strings
        /// to weight / bonusRate without importing FishManager internals.
        /// </summary>
        public static FishRarityConfig GetRarityConfig(string rarity) => GetConfig(rarity);

        internal static FishRarityConfig GetConfig(string rarity)
        {
            foreach (var c in RarityConfigs)
                if (c.rarity == rarity) return c;
            return RarityConfigs[0];
        }
    }
}

