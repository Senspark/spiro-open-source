using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Inventory
{
    // ── Rarity config (mirrors rarityConfigs in src/Types/Landscape.ts) ───────

    [Serializable]
    public class LandscapeRarityConfig
    {
        public string rarity;
        public int    decorWeight; // decor slot cost
        public float  bonusRate;
        public bool   useAnimation;
        public bool   hasCreature;
        public bool   creatureAnimated;
    }

    /// <summary>
    /// Singleton manager for all Landscape inventory data.
    ///
    /// Mirrors the business logic of LandscapeManager.ts (src/Services/LandscapeManager.ts).
    /// Persistence: SaveManager (Category.Landscape, see LandscapeSaveData).
    ///
    /// Attach to a persistent GameObject (e.g. "Managers") in the Loading scene.
    /// DontDestroyOnLoad is applied in Awake.
    /// </summary>
    public class LandscapeManager
    {
        public static LandscapeManager Instance { get; private set; }

        // ── Sort preference for the Landscape inventory sub-tab ───────────────
        // Persisted per-tab so each aquarium sub-tab keeps its own main/sub sort. Read when the
        // Landscape tab is shown and written when its sort buttons are cycled (AquariumInventoryPanel).
        // Stored on this manager's own save file; written straight through SaveManager (local UI pref,
        // no server push).
        public MainSortingType MainSort
        {
            get => SaveManager.Get<LandscapeSaveData>().mainSort;
            set { var d = SaveManager.Get<LandscapeSaveData>(); d.mainSort = value; SaveManager.Save(d); }
        }
        public SubSortingType SubSort
        {
            get => SaveManager.Get<LandscapeSaveData>().subSort;
            set { var d = SaveManager.Get<LandscapeSaveData>(); d.subSort = value; SaveManager.Save(d); }
        }

        // ── Keys now centralised in SaveManager ───────────────────────────────

        // ── Internal state ────────────────────────────────────────────────────
        private List<LandscapeData> _landscapes = new();
        private int _nextId = 0;

        /// <summary>id → signature (SyncSignatureUtil.Compute) of that landscape as of the last
        /// successful push. Used by <see cref="PushToServerAsync"/> to diff and send
        /// only new/changed landscapes, plus tombstones for landscapes removed since.</summary>
        private Dictionary<int, string> _syncedSignatures = new();

        /// <summary>True only when the last push attempt failed and its delta is still unsynced.
        /// Gates the PendingSyncCoordinator flush so it only retries on a real, known-failed delta.</summary>
        private bool _hasPendingPush;

        public int Count => _landscapes.Count;

        public List<LandscapeData> TestLandscapes { get; private set; } = new();

        // ── Rarity table (mirrors rarityConfigs in Landscape.ts) ─────────────
        public static readonly LandscapeRarityConfig[] RarityConfigs =
        {
            new() { rarity="common",       decorWeight=1, bonusRate=0.10f, useAnimation=false, hasCreature=false, creatureAnimated=false },
            new() { rarity="rare",         decorWeight=2, bonusRate=0.30f, useAnimation=true,  hasCreature=false, creatureAnimated=false },
            new() { rarity="super_rare",   decorWeight=3, bonusRate=0.50f, useAnimation=true,  hasCreature=true,  creatureAnimated=false },
            new() { rarity="epic",         decorWeight=4, bonusRate=0.70f, useAnimation=true,  hasCreature=true,  creatureAnimated=true  },
            new() { rarity="legend",       decorWeight=5, bonusRate=0.95f, useAnimation=true,  hasCreature=false, creatureAnimated=false },
            new() { rarity="super_legend", decorWeight=6, bonusRate=1.20f, useAnimation=true,  hasCreature=false, creatureAnimated=false },
        };

        // ── Creature names (mirrors creatureNames in src/Types/Creature.ts) ──────
        private static readonly string[] CreatureNames = {
            "anemone_tectacles", "barnacle_cluster", "jelly_sprout", "kelp_leaf",
            "mini_shell", "sea_sponge", "seaweed_strands", "tiny_starfish"
        };

        // ── Landscape names (mirrors landscapeNames / legendNames / superLegendNames in Landscape.ts) ─
        // common, rare, super_rare, epic all use LandscapeNames
        private static readonly string[] LandscapeNames = {
            "boulder_coral", "brain_coral", "branch_coral", "bush_coral", "cluster_coral",
            "fan_coral", "finger_coral", "lace_coral", "plate_coral", "tube_coral"
        };
        private static readonly string[] LegendNames = {
            "aquatic_stone_gate", "fish_house", "frozen_aurora_spire", "phoenix_coral_flame",
            "shiny_huge_stone", "water_wind_chimes", "mini_waterfall", "pearl_dragon_statue"
        };
        private static readonly string[] SuperLegendNames = {
            "crystal_lotus", "crystal_reef_gate", "golden_koi_statue", "hermit_crab",
            "rainbow_shiny_stone", "treasure_chest", "mini_aurora_waterfall"
        };

        // ── Lifecycle ─────────────────────────────────────────────────────────

        public LandscapeManager()
        {
            Instance = this;
            PendingSyncCoordinator.Register(() => _hasPendingPush ? PushToServerAsync() : Task.CompletedTask);
        }

        public async UniTask InitAsync()
        {
            Load();
            CreateAllLandscapeForTesting();
        }

        // ── Persistence ───────────────────────────────────────────────────────

        /// <summary>
        /// Load landscapes from SaveManager.
        /// If no saved data exists, seeds test data.
        /// Mirrors loadLandscapes() in LandscapeManager.ts.
        /// </summary>
        private void Load()
        {
            var d = SaveManager.Get<LandscapeSaveData>();
            _syncedSignatures = new Dictionary<int, string>(d.syncSignatures);
            _nextId = d.nextId;

            if (d.landscapes != null && d.landscapes.Count > 0)
            {
                _landscapes = new List<LandscapeData>(d.landscapes);
                foreach (var l in _landscapes)
                    if (l.id >= _nextId) _nextId = l.id + 1;
                LogManager.Log($"[LandscapeManager] Loaded {_landscapes.Count} landscapes from SaveManager.");
                _ = PushToServerAsync(); // flush any delta left unsynced by a previously-failed push
                return;
            }

            // We dont add seed test data anymore, if not have we buy new item on shop like a normal flow

//             LogManager.Log("[LandscapeManager] No saved data found – seeding test data.");
//             SeedTestData();
        }

        // ── Delta-sync baseline persistence ───────────────────────────────────

        private void SaveSyncBaseline()
        {
            var d = SaveManager.Get<LandscapeSaveData>();
            d.syncSignatures = new Dictionary<int, string>(_syncedSignatures);
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        /// <summary>Reset the baseline to exactly match the current in-memory collection.
        /// Used after a full server restore so pulled data is never echoed back as a push.</summary>
        private void RebuildSyncBaseline()
        {
            _syncedSignatures = new Dictionary<int, string>();
            foreach (var l in _landscapes)
                _syncedSignatures[l.id] = Signature(l);
            SaveSyncBaseline();
        }

        /// <summary>Stable signature of a landscape's persisted fields, used to detect changes.</summary>
        private static string Signature(LandscapeData l) => SyncSignatureUtil.Compute(l);

        /// <summary>Save landscapes via SaveManager. Mirrors saveLandscapes().</summary>
        // Newly-created Rare-and-up landscapes awaiting credit to the MasterCollector personal best.
        // Deferred so a batched create (save:false) credits once when the caller finally calls Save(),
        // rather than pushing per item. Flushed in Save().
        private int _pendingMasterCollector;

        // Newly-created landscapes (ALL rarities) awaiting credit to the LandscapeCurator reward.
        // LandscapeCurator counts the cumulative quantity of landscapes ever CREATED — it only ever
        // increases, so fusion consuming materials (RemoveLandscapeById, which doesn't touch this)
        // never lowers it; a fusion that consumes 3 and creates 1 nets +1 (the created output only).
        // Same deferred/batched flushing as _pendingMasterCollector.
        private int _pendingLandscapeCurator;

        // Queue created landscapes toward achievements: every landscape counts toward LandscapeCurator
        // (cumulative total created, all rarities); Rare-and-up additionally count toward MasterCollector.
        private void QueueMasterCollector(List<LandscapeData> created)
        {
            foreach (var l in created)
            {
                _pendingLandscapeCurator++;
                if (RarityToInt(l.rarity) >= RarityToInt("rare")) _pendingMasterCollector++;
            }
        }

        public void Save(bool isPushToServer = true)
        {
            var d = SaveManager.Get<LandscapeSaveData>();
            d.nextId = _nextId;
            d.landscapes = new List<LandscapeData>(_landscapes);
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
            // Credit newly-created landscapes toward the cumulative LandscapeCurator count. This is
            // increment-only — it is NOT set from GetLandscapes().Count, because fusion removes
            // materials from inventory, so the live count is not the number of landscapes ever
            // created. Only creates add to it; a fusion of 3→1 nets +1 (the created output). The
            // "never below current inventory" floor is applied once at boot in
            // AchievementManager.UpdateRewardsInternal (set-if-greater), not per-save.
            // Same null-guard as _pendingMasterCollector above: keep the count pending until it's
            // actually handed off, so an unavailable AchievementManager can't silently drop the credit.
            if (_pendingLandscapeCurator > 0 && AchievementManager.Instance != null)
            {
                AchievementManager.Instance.UpdateReward(
                    AchievementType.LandscapeCurator, _pendingLandscapeCurator);
                _pendingLandscapeCurator = 0;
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

        /// <summary>Build the server wire object for a single landscape (full field set).</summary>
        private static object BuildWireObject(LandscapeData l)
        {
            var cfg = GetConfig(l.rarity);
            object creatureObj = null;
            if (l.creature != null)
                creatureObj = new { name = l.creature.name, useAnimation = (l.rarity == "epic") };
            return new {
                id           = l.id,
                name         = l.name,
                displayName  = l.displayName,
                rarity       = RarityToInt(l.rarity),
                weight       = l.weight,
                bonusRate    = l.bonusRate,
                fishTankId   = l.fishTankId,
                pedestalPos  = l.pedestalPos,
                useAnimation = cfg.useAnimation,
                creature     = creatureObj,
                imageId      = 0,
                isDeleted    = false,
                type         = "landscape",
            };
        }

        /// <summary>
        /// Push only landscapes that are new or changed since the last successful push, plus
        /// tombstones for landscapes that existed in the last synced baseline but are gone now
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

            foreach (var l in _landscapes)
            {
                var sig = Signature(l);
                if (_syncedSignatures.TryGetValue(l.id, out var baselineSig) && baselineSig == sig)
                    continue; // unchanged since last successful push

                payload.Add(BuildWireObject(l));
                sentSigs[l.id] = sig;
            }

            var currentIds = new HashSet<int>();
            foreach (var l in _landscapes) currentIds.Add(l.id);
            foreach (var kv in _syncedSignatures)
            {
                if (currentIds.Contains(kv.Key)) continue;
                payload.Add(new { id = kv.Key, isDeleted = true, type = "landscape" });
                sentDeletes.Add(kv.Key);
            }

            if (payload.Count == 0) return; // nothing new/changed/removed since last successful sync

            var resp = await ServerApiCall.Instance.Push<object>("push_landscape", payload);
            if (resp.Success)
            {
                foreach (var kv in sentSigs) _syncedSignatures[kv.Key] = kv.Value;
                foreach (var id in sentDeletes) _syncedSignatures.Remove(id);
                SaveSyncBaseline();
                _hasPendingPush = false;
                LogManager.Log($"[LandscapeManager] Pushed {payload.Count} landscape delta(s) to server.");
            }
            else
            {
                _hasPendingPush = true;
                LogManager.LogWarning($"[LandscapeManager] Push landscape failed: {resp.Error?.Message}");
            }
        }

        // ── Test data ─────────────────────────────────────────────────────────

        /// <summary>
        /// Seed one landscape per rarity tier (with appropriate creature/animation flags).
        /// The first landscape (common) is pre-assigned to fish tank id=1.
        /// Mirrors createAllLandscapes() in LandscapeManager.ts.
        /// </summary>
        public void SeedTestData()
        {
            // common, rare, super_rare, epic all use LandscapeNames (mirrors Landscape.ts)
            CreateLandscapeBatch(LandscapeNames, "common",       assignFirstToTank: 1);
            CreateLandscapeBatch(LandscapeNames, "rare",         assignFirstToTank: -1);
            CreateLandscapeBatch(LandscapeNames, "super_rare",   assignFirstToTank: -1);
            CreateLandscapeBatch(LandscapeNames, "epic",         assignFirstToTank: -1);
            CreateLandscapeBatch(LegendNames,      "legend",       assignFirstToTank: -1);
            CreateLandscapeBatch(SuperLegendNames, "super_legend", assignFirstToTank: -1);

            Save();
            LogManager.Log($"[LandscapeManager] Seeded {_landscapes.Count} test landscapes.");
        }

        /// <summary>
        /// Create one test LandscapeData per unique landscape variant across all rarities.
        /// Items use id=-1 (never persisted). Result is stored in <see cref="TestLandscapes"/>.
        /// Mirrors createAllLandscapeForTesting() in LandscapeManager.ts.
        /// </summary>
        public List<LandscapeData> CreateAllLandscapeForTesting()
        {
            var created = new List<LandscapeData>();

            foreach (var landscapeName in LandscapeNames)
            {
                var cfg = GetConfig("common");
                created.Add(new LandscapeData { id = -1, name = landscapeName,
                    displayName = $"LA {FishTankManager.RarityDisplayName("common")} {landscapeName}",
                    rarity = "common", weight = cfg.decorWeight, bonusRate = cfg.bonusRate,
                    fishTankId = -1, pedestalPos = -1, creature = null });
            }
            foreach (var landscapeName in LandscapeNames)
            {
                var cfg = GetConfig("rare");
                created.Add(new LandscapeData { id = -1, name = landscapeName,
                    displayName = $"LA {FishTankManager.RarityDisplayName("rare")} {landscapeName}",
                    rarity = "rare", weight = cfg.decorWeight, bonusRate = cfg.bonusRate,
                    fishTankId = -1, pedestalPos = -1, creature = null });
            }
            foreach (var landscapeName in LandscapeNames)
            {
                foreach (var creatureName in CreatureNames)
                {
                    var cfg = GetConfig("super_rare");
                    created.Add(new LandscapeData { id = -1, name = landscapeName,
                        displayName = $"LA {FishTankManager.RarityDisplayName("super_rare")} {landscapeName}_{creatureName}",
                        rarity = "super_rare", weight = cfg.decorWeight, bonusRate = cfg.bonusRate,
                        fishTankId = -1, pedestalPos = -1,
                        creature = new CreatureData { name = creatureName } });
                }
            }
            foreach (var landscapeName in LandscapeNames)
            {
                foreach (var creatureName in CreatureNames)
                {
                    var cfg = GetConfig("epic");
                    created.Add(new LandscapeData { id = -1, name = landscapeName,
                        displayName = $"LA {FishTankManager.RarityDisplayName("epic")} {landscapeName}_{creatureName}",
                        rarity = "epic", weight = cfg.decorWeight, bonusRate = cfg.bonusRate,
                        fishTankId = -1, pedestalPos = -1,
                        creature = new CreatureData { name = creatureName } });
                }
            }
            foreach (var legendName in LegendNames)
            {
                var cfg = GetConfig("legend");
                created.Add(new LandscapeData { id = -1, name = legendName,
                    displayName = $"LA {FishTankManager.RarityDisplayName("legend")} {legendName}",
                    rarity = "legend", weight = cfg.decorWeight, bonusRate = cfg.bonusRate,
                    fishTankId = -1, pedestalPos = -1, creature = null });
            }
            foreach (var superLegendName in SuperLegendNames)
            {
                var cfg = GetConfig("super_legend");
                created.Add(new LandscapeData { id = -1, name = superLegendName,
                    displayName = $"LA {FishTankManager.RarityDisplayName("super_legend")} {superLegendName}",
                    rarity = "super_legend", weight = cfg.decorWeight, bonusRate = cfg.bonusRate,
                    fishTankId = -1, pedestalPos = -1, creature = null });
            }

            TestLandscapes = created;
            LogManager.Log($"[LandscapeManager] CreateAllLandscapeForTesting – {created.Count} test landscapes generated.");
            return created;
        }
        
        public bool CreateLandscapeFromTestData(LandscapeCreationData testData, bool save = true)
        {
            if (FishTankManager.GetTotalSlotCount() >= FishTankManager.MAX_SLOT) return false;
            string rarity = RarityHelper.ToSnakeCase(testData.rarity);
            string name = testData.name;
            var cfg     = GetConfig(rarity);
            int id      = GenerateId();

            _landscapes.Add(new LandscapeData
            {
                id          = id,
                name        = name,
                displayName = $"LA {FishTankManager.RarityDisplayName(rarity)} {id}",
                rarity      = rarity,
                isNew       = true,
                weight      = cfg.decorWeight,
                bonusRate   = cfg.bonusRate,
                fishTankId  = testData.fishTankId,
                pedestalPos = testData.pedestalPos,
                creature    = testData.creature != null ? new CreatureData() { name = testData.creature.name } : null,
            });
            _pendingLandscapeCurator++;
            if (RarityToInt(rarity) >= RarityToInt("rare")) _pendingMasterCollector++;
            // Pass save == false when creating several landscapes in a loop (e.g. granting a premium
            // tank's full landscape set), then call Save() once afterwards to avoid per-item pushes.
            if (save) Save();
            FishTankManager.Instance.AddLandscape(id, testData.fishTankId, cfg.decorWeight, save);
            FishTankManager.Instance.SetLandscapeAtPedestal(testData.fishTankId, id, testData.pedestalPos, save);
            return true;
        }

        private void CreateLandscapeBatch(string[] names, string rarity, int assignFirstToTank)
        {
            var cfg = GetConfig(rarity);
            int count = Mathf.Min(Mathf.Min(2, names.Length), FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
            for (int i = 0; i < count; i++)
            {
                int id = GenerateId();
                int tankId = (i == 0) ? assignFirstToTank : -1;
                _landscapes.Add(new LandscapeData
                {
                    id          = id,
                    name        = names[i],
                    displayName = $"LA {FishTankManager.RarityDisplayName(rarity)} {id}",
                    rarity      = rarity,
                    isNew       = true,
                    weight      = cfg.decorWeight,
                    bonusRate   = cfg.bonusRate,
                    fishTankId  = tankId,
                    creature    = CreateCreatureForRarity(rarity),
                });
            }
        }

        /// <summary>Convert "boulder_coral" → "Boulder Coral".</summary>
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
        /// Return all non-deleted landscapes using the canonical sort order.
        /// Sort: in-tank first → higher rarity → higher weight → higher id.
        /// Mirrors getLandscapes() in LandscapeManager.ts.
        /// </summary>
        public List<LandscapeData> GetLandscapes()
        {
            var result = new List<LandscapeData>(_landscapes);
            result.Sort((a, b) =>
            {
                bool inTankA = a.fishTankId != -1;
                bool inTankB = b.fishTankId != -1;
                if (inTankA != inTankB) return inTankA ? -1 : 1;

                int rd = FishTankManager.RarityOrder(b.rarity) - FishTankManager.RarityOrder(a.rarity);
                if (rd != 0) return rd;

                var cfgA = GetConfig(a.rarity);
                var cfgB = GetConfig(b.rarity);
                if (cfgA.decorWeight != cfgB.decorWeight) return cfgB.decorWeight - cfgA.decorWeight;

                return b.id - a.id;
            });
            return result;
        }

        /// <summary>Sort landscapes by id (newest or oldest first). Mirrors getLandscapesIdSort().</summary>
        public List<LandscapeData> GetLandscapesIdSort(bool newestFirst)
        {
            var result = new List<LandscapeData>(_landscapes);
            result.Sort((a, b) => newestFirst ? b.id - a.id : a.id - b.id);
            return result;
        }

        /// <summary>Return a single landscape by id, or null. Mirrors getById().</summary>
        public LandscapeData GetById(int id) => _landscapes.Find(l => l.id == id);

        // ── Mutations ─────────────────────────────────────────────────────────

        /// <summary>
        /// Assign a landscape to a fish tank (at an optional pedestal position).
        /// Mirrors addFishTank() in LandscapeManager.ts.
        /// </summary>
        public void AddFishTank(int landscapeId, int fishTankId, int pedestalPos = -1)
        {
            var landscape = _landscapes.Find(l => l.id == landscapeId);
            if (landscape == null) { LogManager.LogError($"[LandscapeManager] AddFishTank – landscape {landscapeId} not found."); return; }
            if (landscape.fishTankId != -1)
            {
                LogManager.LogWarning($"[LandscapeManager] Landscape {landscapeId} already in tank {landscape.fishTankId}.");
                return;
            }
            landscape.fishTankId = fishTankId;
            if (pedestalPos >= 0) landscape.pedestalPos = pedestalPos;
            Save();
            LogManager.Log($"[LandscapeManager] AddFishTank landscapeId={landscapeId} → tankId={fishTankId} pedestalPos={pedestalPos}");
        }

        /// <summary>
        /// Remove a landscape from its current fish tank (set fishTankId to -1).
        /// Mirrors removeFishTank() in LandscapeManager.ts.
        /// </summary>
        public void RemoveFishTank(int landscapeId, bool save = true)
        {
            var landscape = _landscapes.Find(l => l.id == landscapeId);
            if (landscape == null) { LogManager.LogError($"[LandscapeManager] RemoveFishTank – landscape {landscapeId} not found."); return; }
            landscape.fishTankId = -1;
            landscape.pedestalPos = -1;
            if (save) Save();
            LogManager.Log($"[LandscapeManager] RemoveFishTank landscapeId={landscapeId}");
        }

        /// <summary>
        /// Update the pedestal position of a placed landscape.
        /// Mirrors updateLandscapePosition() in LandscapeManager.ts.
        /// </summary>
        public void UpdateLandscapePosition(int landscapeId, int pedestalPos)
        {
            var landscape = _landscapes.Find(l => l.id == landscapeId);
            if (landscape == null)
            {
                LogManager.LogError($"[LandscapeManager] UpdateLandscapePosition – landscape {landscapeId} not found.");
                return;
            }
            landscape.pedestalPos = pedestalPos;
            Save();
            LogManager.Log($"[LandscapeManager] UpdateLandscapePosition id={landscapeId} pos={pedestalPos}");
        }

        /// <summary>Remove a landscape by id. Used by fusion to consume materials.</summary>
        public void RemoveLandscapeById(int id, bool save = true)
        {
            _landscapes.RemoveAll(l => l.id == id);
            if (save) Save();
            LogManager.Log($"[LandscapeManager] RemoveLandscapeById id={id}");
        }

        /// <summary>Clear all data (use for cheat/reset). Mirrors cheatClear().</summary>
        public void ClearData()
        {
            _landscapes.Clear();
            _nextId = 0;
            _syncedSignatures.Clear();
            SaveSyncBaseline();
            Save();
        }

        // ── Shop creation ─────────────────────────────────────────────────────

        /// <summary>
        /// Cheat: create landscapes with a forced rarity (mirrors createLandscapeWithRarity() in setup.ts).
        /// </summary>
        public List<LandscapeData> CreateLandscapeWithRarity(int count, string rarity, bool save = true)
        {
            var created = new List<LandscapeData>();
            count = Mathf.Min(count, FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
            for (int i = 0; i < count; i++)
            {
                string name = GetLandscapeNameByRarity(rarity);
                var cfg     = GetConfig(rarity);
                int id      = GenerateId();

                _landscapes.Add(new LandscapeData
                {
                    id          = id,
                    name        = name,
                    displayName = $"LA {FishTankManager.RarityDisplayName(rarity)} {id}",
                    rarity      = rarity,
                    isNew       = true,
                    weight      = cfg.decorWeight,
                    bonusRate   = cfg.bonusRate,
                    fishTankId  = -1,
                    pedestalPos = -1,
                    creature    = CreateCreatureForRarity(rarity),
                });
                created.Add(_landscapes[_landscapes.Count - 1]);
            }
            QueueMasterCollector(created);
            if (save) Save();
            UserService.MaybeReadyFusionTutorial(_landscapes.Count);
            LogManager.Log($"[LandscapeManager] CreateLandscapeWithRarity count={created.Count} rarity={rarity}");
            return created;
        }

        /// <summary>
        /// Create <paramref name="count"/> landscapes of the given rarity with distinct names where
        /// possible, in a single batch (one Save / one server push / one achievement credit). Unlike a
        /// create-then-reroll dedup (create a landscape, discard it if the name collides, create again),
        /// this picks the names up front and never creates-and-discards — so it neither burns ids
        /// (GenerateId is monotonic and RemoveLandscapeById doesn't reclaim) nor over-credits
        /// LandscapeCurator (increment-only; a discarded landscape still counts). If the rarity's name
        /// pool has fewer than <paramref name="count"/> entries, names repeat once it is exhausted.
        /// </summary>
        public List<LandscapeData> CreateDistinctLandscapeWithRarity(int count, string rarity)
        {
            var created = new List<LandscapeData>();
            count = Mathf.Min(count, FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
            var names = PickDistinctNames(GetNamePoolByRarity(rarity), count);
            for (int i = 0; i < count; i++)
            {
                var cfg = GetConfig(rarity);
                int id  = GenerateId();

                _landscapes.Add(new LandscapeData
                {
                    id          = id,
                    name        = names[i],
                    displayName = $"LA {FishTankManager.RarityDisplayName(rarity)} {id}",
                    rarity      = rarity,
                    isNew       = true,
                    weight      = cfg.decorWeight,
                    bonusRate   = cfg.bonusRate,
                    fishTankId  = -1,
                    pedestalPos = -1,
                    creature    = CreateCreatureForRarity(rarity),
                });
                created.Add(_landscapes[_landscapes.Count - 1]);
            }
            QueueMasterCollector(created);
            Save();
            UserService.MaybeReadyFusionTutorial(_landscapes.Count);
            LogManager.Log($"[LandscapeManager] CreateDistinctLandscapeWithRarity count={created.Count} rarity={rarity}");
            return created;
        }

        /// <summary>
        /// Create new landscapes from the shop (with random rarity roll).
        /// Mirrors createLandscape() in LandscapeManager.ts.
        /// isFree=true → only common/rare/super_rare (ad reward).
        /// </summary>
        public List<LandscapeData> CreateLandscapes(int count, bool isFree = false)
        {
            var created = new List<LandscapeData>();
            count = Mathf.Min(count, FishTankManager.MAX_SLOT - FishTankManager.GetTotalSlotCount());
            for (int i = 0; i < count; i++)
            {
                string rarity = FishTankManager.GetRandomRarity(isFree);
                string name   = GetLandscapeNameByRarity(rarity);
                var cfg       = GetConfig(rarity);
                int id        = GenerateId();

                _landscapes.Add(new LandscapeData
                {
                    id          = id,
                    name        = name,
                    displayName = $"LA {FishTankManager.RarityDisplayName(rarity)} {id}",
                    rarity      = rarity,
                    isNew       = true,
                    weight      = cfg.decorWeight,
                    bonusRate   = cfg.bonusRate,
                    fishTankId  = -1,
                    pedestalPos = -1,
                    creature    = CreateCreatureForRarity(rarity),
                });
                created.Add(_landscapes[_landscapes.Count - 1]);
            }
            QueueMasterCollector(created);
            Save();
            UserService.MaybeReadyFusionTutorial(_landscapes.Count);
            LogManager.Log($"[LandscapeManager] CreateLandscapes count={created.Count} isFree={isFree}");
            return created;
        }

        private string GetLandscapeNameByRarity(string rarity)
        {
            switch (rarity)
            {
                case "legend":
                    return LegendNames[UnityEngine.Random.Range(0, LegendNames.Length)];
                case "super_legend":
                    return SuperLegendNames[UnityEngine.Random.Range(0, SuperLegendNames.Length)];
                default:
                    return LandscapeNames[UnityEngine.Random.Range(0, LandscapeNames.Length)];
            }
        }

        // The name pool backing GetLandscapeNameByRarity — all rarities below legend draw from LandscapeNames.
        private string[] GetNamePoolByRarity(string rarity) => rarity switch
        {
            "legend"       => LegendNames,
            "super_legend" => SuperLegendNames,
            _              => LandscapeNames,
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

        // ── Private helpers ───────────────────────────────────────────────────

        /// <summary>
        /// Mirrors createCreatureForRarity() in src/Types/Landscape.ts.
        /// super_rare → creature with useAnimation=false
        /// epic       → creature with useAnimation=true
        /// all others → null
        /// </summary>
        private static CreatureData CreateCreatureForRarity(string rarity)
        {
            switch (rarity)
            {
                case "super_rare":
                case "epic":
                    return new CreatureData
                    {
                        name = CreatureNames[UnityEngine.Random.Range(0, CreatureNames.Length)]
                    };
                default:
                    return null;
            }
        }

        // ── Server backup ─────────────────────────────────────────────────────

        /// <summary>
        /// Replace all local landscapes with server data.
        /// Called by <see cref="Spiro.Shared.ServerBackup"/> after a successful
        /// Google login restore. Mirrors loadLandscapesFromServer() → saveLandscapes(false)
        /// in LandscapeManager.ts.
        /// </summary>
        public void ApplyServerData(List<LandscapeData> landscapes)
        {
            _landscapes = landscapes ?? new List<LandscapeData>();
            _nextId = 0;
            foreach (var l in _landscapes)
                if (l.id >= _nextId) _nextId = l.id + 1;
            // The data we just pulled IS the server's current state — reset the delta baseline
            // to match it exactly, so it is never immediately re-pushed as "new".
            RebuildSyncBaseline();
            Save(false);
            LogManager.Log($"[LandscapeManager] ApplyServerData – {_landscapes.Count} landscapes loaded from server.");
        }

        /// <summary>
        /// Public alias for the internal rarity config lookup.
        /// Used by <see cref="Spiro.Shared.ServerBackup"/>.
        /// </summary>
        public static LandscapeRarityConfig GetRarityConfig(string rarity) => GetConfig(rarity);

        private int GenerateId() => ++_nextId;

        internal static LandscapeRarityConfig GetConfig(string rarity)
        {
            foreach (var c in RarityConfigs)
                if (c.rarity == rarity) return c;
            return RarityConfigs[0];
        }
    }
}

