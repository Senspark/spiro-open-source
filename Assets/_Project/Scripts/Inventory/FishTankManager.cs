using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Inventory
{
    // ── Rarity config (mirrors rarityConfigs in src/Types/FishTank.ts) ────────

    [Serializable]
    public class FishTankRarityConfig
    {
        public string rarity;
        public int    decorSlot;
        public int    starCoreCapacityMin;
        public int    starCoreCapacityMax;
        public float  minBase;
        public float  maxBase;
        public int    claimTimeMinutes; // cooldown duration in minutes
    }

    /// <summary>
    /// Singleton manager for all FishTank inventory data.
    ///
    /// Mirrors the business logic of FishTankManager.ts (src/Services/FishTankManager.ts).
    /// Persistence: SaveManager (Category.FishTank, see FishTankSaveData).
    ///
    /// Attach to a persistent GameObject (e.g. "Managers") in the Loading scene.
    /// DontDestroyOnLoad is applied in Awake.
    /// </summary>
    public class FishTankManager
    {
        public static FishTankManager Instance { get; private set; }

        // ── Sort preference for the FishTank inventory sub-tab ────────────────
        // Persisted per-tab so each aquarium sub-tab keeps its own main/sub sort. Read when the
        // FishTank tab is shown and written when its sort buttons are cycled (AquariumInventoryPanel).
        // Stored on this manager's own save file; written straight through SaveManager (it's a local
        // UI pref, so no server push).
        public MainSortingType MainSort
        {
            get => SaveManager.Get<FishTankSaveData>().mainSort;
            set { var d = SaveManager.Get<FishTankSaveData>(); d.mainSort = value; SaveManager.Save(d); }
        }
        public SubSortingType SubSort
        {
            get => SaveManager.Get<FishTankSaveData>().subSort;
            set { var d = SaveManager.Get<FishTankSaveData>(); d.subSort = value; SaveManager.Save(d); }
        }

        // ── Keys now centralised in SaveManager ───────────────────────────────

        // ── Slot limit (shared across fish tanks, fish, and landscapes combined) ─
        public const int MAX_SLOT = 1000;

        // ── Internal state ────────────────────────────────────────────────────
        private List<FishTankData> _fishTanks = new();
        private int   _nextId = 0;

        /// <summary>id → signature (SyncSignatureUtil.Compute) of that tank as of the last
        /// successful push. Used by <see cref="PushToServerAsync"/> to diff and send
        /// only new/changed tanks, plus tombstones for tanks removed since.</summary>
        private Dictionary<int, string> _syncedSignatures = new();

        /// <summary>True only when the last push attempt failed and its delta is still unsynced.
        /// Gates the PendingSyncCoordinator flush so it only retries on a real, known-failed delta.</summary>
        private bool _hasPendingPush;

        public int Count => _fishTanks.Count;

        /// <summary>Combined item count across all three inventory managers.</summary>
        public static int GetTotalSlotCount()
        {
            int fish       = FishManager.Instance      != null ? FishManager.Instance.Count      : 0;
            int tanks      = Instance                  != null ? Instance._fishTanks.Count       : 0;
            int landscapes = LandscapeManager.Instance != null ? LandscapeManager.Instance.Count : 0;
            return fish + tanks + landscapes;
        }

        // ── Premium multipliers (set by UserService.SetIsPremium) ─────────────
        // Mirrors fishTankManager.setStarCoreMultiplier / setCooldownMultiplier in React.
        private float _starCoreMultiplier  = 1.0f;
        private float _cooldownMultiplier  = 1.0f;

        /// <summary>Multiplier applied to star-core capacity for premium users (React: 1.3).</summary>
        public float StarCoreMultiplier => _starCoreMultiplier;

        /// <summary>Multiplier applied to cooldown duration for premium users (React: 0.3).</summary>
        public float CooldownMultiplier => _cooldownMultiplier;

        public void SetStarCoreMultiplier(float multiplier) => _starCoreMultiplier = multiplier;
        public void SetCooldownMultiplier(float multiplier) => _cooldownMultiplier  = multiplier;

        // ── Rarity table (mirrors rarityConfigs in FishTank.ts) ───────────────
        public static readonly FishTankRarityConfig[] RarityConfigs =
        {
            new() { rarity="common",       decorSlot=8,   starCoreCapacityMin=70,  starCoreCapacityMax=98,  minBase=0.1280f, maxBase=0.1856f, claimTimeMinutes=30 },
            new() { rarity="rare",         decorSlot=20,  starCoreCapacityMin=105, starCoreCapacityMax=150, minBase=0.1856f, maxBase=0.2691f, claimTimeMinutes=15 },
            new() { rarity="super_rare",   decorSlot=40,  starCoreCapacityMin=160, starCoreCapacityMax=224, minBase=0.2691f, maxBase=0.3902f, claimTimeMinutes=10 },
            new() { rarity="epic",         decorSlot=60,  starCoreCapacityMin=238, starCoreCapacityMax=323, minBase=0.3902f, maxBase=0.5658f, claimTimeMinutes=8  },
            new() { rarity="legend",       decorSlot=90,  starCoreCapacityMin=342, starCoreCapacityMax=486, minBase=0.5658f, maxBase=0.8204f, claimTimeMinutes=6  },
            new() { rarity="super_legend", decorSlot=150, starCoreCapacityMin=513, starCoreCapacityMax=722, minBase=0.8204f, maxBase=1.1896f, claimTimeMinutes=5  },
        };

        // ── Rarity helpers ────────────────────────────────────────────────────

        /// <summary>Numeric order for rarity comparisons. Mirrors rarityOrder in Rarity.ts.</summary>
        public static int RarityOrder(string rarity) => rarity switch
        {
            "common"       => 0,
            "rare"         => 1,
            "super_rare"   => 2,
            "epic"         => 3,
            "legend"       => 4,
            "super_legend" => 5,
            _              => 0
        };

        public static string RarityDisplayName(string rarity) => rarity switch
        {
            "common"       => "Common",
            "rare"         => "Rare",
            "super_rare"   => "SR",
            "epic"         => "Epic",
            "legend"       => "Legend",
            "super_legend" => "SL",
            _              => rarity
        };

        // ── Lifecycle ─────────────────────────────────────────────────────────

        public FishTankManager()
        {
            Instance = this;
            PendingSyncCoordinator.Register(() => _hasPendingPush ? PushToServerAsync() : Task.CompletedTask);
        }

        public async UniTask InitAsync()
        {
            Load();
        }

        // ── Subscription binding ──────────────────────────────────────────────
        private bool _subscriptionHooked;

        /// <summary>
        /// Subscribe to <see cref="Spiro.Shop.SubscriptionService.OnSubscriptionChanged"/> so the
        /// active fish tanks are trimmed down to the free limit the instant a subscription lapses,
        /// instead of lazily on the next inventory/meditation read.
        ///
        /// Must be called by the boot sequence once <see cref="Spiro.Shop.SubscriptionService"/> exists:
        /// this manager is created before it, so it cannot subscribe from <see cref="InitAsync"/>.
        /// Safe to call more than once (only the first call binds).
        /// </summary>
        public void BindSubscriptionChanges()
        {
            if (_subscriptionHooked) return;
            var svc = Spiro.Shop.SubscriptionService.Instance;
            if (svc == null) return;
            svc.OnSubscriptionChanged += HandleSubscriptionChanged;
            _subscriptionHooked = true;
        }

        /// <summary>
        /// Fired whenever the combined subscription benefit changes.
        /// • Benefit gained: subscribers get zero cooldown (see <see cref="SubscriptionBenefitConfig.CooldownMultiplier"/>),
        ///   so any cooldown already running from before the purchase (started while the user was free) is
        ///   cleared immediately instead of being left to run out at its original, pre-purchase duration.
        /// • Benefit lost: the active-tank cap drops from 10 to 1, so force a scan across all fish tanks and
        ///   keep only the single highest-priority active tank (see <see cref="EnforceActiveTankLimit"/>).
        /// </summary>
        private void HandleSubscriptionChanged(bool hasBenefit)
        {
            bool changed = false;

            if (hasBenefit)
            {
                foreach (var tank in _fishTanks)
                {
                    if (tank.cooldownEnd <= 0) continue;
                    tank.cooldownEnd = 0;
                    tank.curStarCore = 0;
                    changed = true;
                }
            }

            if (EnforceActiveTankLimit()) changed = true;

            if (changed)
            {
                Save();
                LogManager.Log($"[FishTankManager] Subscription changed (hasBenefit={hasBenefit}) – cooldowns cleared / active tanks trimmed to cap.");
            }
        }

        // ── Persistence ───────────────────────────────────────────────────────

        /// <summary>
        /// Load fish tanks from SaveManager.
        /// If no saved data exists, seeds test data instead.
        /// Mirrors loadFishTanks() in FishTankManager.ts.
        /// </summary>
        private void Load()
        {
            var d = SaveManager.Get<FishTankSaveData>();
            _syncedSignatures = new Dictionary<int, string>(d.syncSignatures);
            _nextId = d.nextId;

            if (d.fishTanks != null && d.fishTanks.Count > 0)
            {
                _fishTanks = new List<FishTankData>(d.fishTanks);
                // Keep _nextId consistent with highest id in loaded data
                foreach (var t in _fishTanks)
                    if (t.id >= _nextId) _nextId = t.id + 1;

                // Migrate tanks created before backgroundPath existed: roll once and persist.
                bool migrated = false;
                foreach (var t in _fishTanks)
                {
                    if (string.IsNullOrEmpty(t.backgroundPath))
                    {
                        t.backgroundPath = GetRandomBackgroundPath(t.rarity);
                        migrated = true;
                    }
                }
                // Duplicate/stale ids in listFish are repaired separately by
                // ReconcileFishAssignments — it needs FishManager, which loads after this manager.

                LogManager.Log($"[FishTankManager] Loaded {_fishTanks.Count} fish tanks from SaveManager.");
                if (migrated)
                    Save();
                else
                    _ = PushToServerAsync(); // flush any delta left unsynced by a previously-failed push
                return;
            }

            // We dont add seed test data anymore, if not have we buy new item on shop like a normal flow

//             LogManager.Log("[FishTankManager] No saved data found – seeding test data.");
//             SeedTestData();
        }

        /// <summary>
        /// Rebuild every tank's <c>listFish</c> from <see cref="FishManager"/>, which owns the
        /// source of truth for equipped state (<c>FishData.fishTankId</c>). Drops duplicate and
        /// stale ids and adds back any fish assigned to the tank but missing from the list.
        ///
        /// Repairs data written by builds where <c>Decor.DropFish</c>/<c>DropFishMultiple</c> added
        /// the fish id directly to the tank's list on top of <see cref="AddFish"/> — the shared
        /// <c>List&lt;int&gt;</c> handed out by <c>MiddleBridge.ToFishTank</c> meant that second add
        /// landed on the persisted tank, so ids were duplicated and, once unequipped, left behind.
        ///
        /// Must run after <c>FishManager.InitAsync</c> — this manager loads first — so it is called
        /// from <c>LoadingSceneManager</c>, not from <see cref="Load"/>. Saves (and therefore pushes
        /// the repaired lists to the server) only when something actually changed.
        /// </summary>
        public void ReconcileFishAssignments()
        {
            var fishManager = FishManager.Instance;
            if (fishManager == null) return;

            // tank id → ids of the fish FishManager says are equipped in it.
            var equippedByTank = new Dictionary<int, List<int>>();
            foreach (var fish in fishManager.GetFishes())
            {
                if (fish.fishTankId < 0) continue;
                if (!equippedByTank.TryGetValue(fish.fishTankId, out var ids))
                    equippedByTank[fish.fishTankId] = ids = new List<int>();
                ids.Add(fish.id);
            }

            bool changed = false;
            foreach (var tank in _fishTanks)
            {
                if (!equippedByTank.TryGetValue(tank.id, out var equipped))
                    equipped = new List<int>();

                var current = tank.listFish ?? new List<int>();
                var equippedSet = new HashSet<int>(equipped);

                // Keep the existing order for ids that are still valid, then append any missing.
                var rebuilt = new List<int>(equipped.Count);
                var added   = new HashSet<int>();
                foreach (int id in current)
                    if (equippedSet.Contains(id) && added.Add(id)) rebuilt.Add(id);
                foreach (int id in equipped)
                    if (added.Add(id)) rebuilt.Add(id);

                if (SameIds(current, rebuilt)) continue;

                LogManager.LogWarning($"[FishTankManager] ReconcileFishAssignments – tank {tank.id} listFish repaired: {current.Count} → {rebuilt.Count} entries.");
                tank.listFish = rebuilt;
                changed = true;
            }

            if (changed) Save();
        }

        private static bool SameIds(List<int> a, List<int> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        // ── Delta-sync baseline persistence ───────────────────────────────────

        private void SaveSyncBaseline()
        {
            var d = SaveManager.Get<FishTankSaveData>();
            d.syncSignatures = new Dictionary<int, string>(_syncedSignatures);
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        /// <summary>Reset the baseline to exactly match the current in-memory collection.
        /// Used after a full server restore so pulled data is never echoed back as a push.</summary>
        private void RebuildSyncBaseline()
        {
            _syncedSignatures = new Dictionary<int, string>();
            foreach (var t in _fishTanks)
                _syncedSignatures[t.id] = Signature(t);
            SaveSyncBaseline();
        }

        /// <summary>Stable signature of a tank's persisted fields, used to detect changes.
        /// Computed from the stored <see cref="FishTankData"/> (not the server wire object),
        /// so it never includes time-derived fields like canActive/lastClaimedTime.
        /// See <see cref="SyncSignatureUtil"/> for why this is a hash and not the raw JSON.</summary>
        private static string Signature(FishTankData t) => SyncSignatureUtil.Compute(t);

        /// <summary>
        /// Save fish tanks via SaveManager and optionally emit the FishTankChanged event.
        /// Mirrors saveFishTanks() in FishTankManager.ts.
        /// </summary>
        // Newly-created Rare-and-up tanks awaiting credit to the MasterCollector personal best. Deferred
        // so a batched create (save:false) credits once when the caller finally calls Save(), rather
        // than pushing per item. Flushed in Save().
        private int _pendingMasterCollector;

        // Newly-created tanks (ALL rarities) awaiting credit to the AquariumCurator reward. AquariumCurator
        // counts the cumulative quantity of tanks ever CREATED — it only ever increases, so fusion
        // consuming materials (RemoveFishTankById, which doesn't touch this) never lowers it; a fusion of
        // 3→1 nets +1 (the created output only). Same deferred/batched flushing as _pendingMasterCollector.
        private int _pendingAquariumCurator;

        // Queue created tanks toward achievements: every tank counts toward AquariumCurator (cumulative
        // total created, all rarities); Rare-and-up additionally count toward MasterCollector.
        private void QueueMasterCollector(List<FishTankData> created)
        {
            foreach (var t in created)
            {
                _pendingAquariumCurator++;
                if (RarityToInt(t.rarity) >= RarityToInt("rare")) _pendingMasterCollector++;
            }
        }

        public void Save(bool emitEvent = true, bool isPushToServer = true)
        {
            var d = SaveManager.Get<FishTankSaveData>();
            d.nextId = _nextId;
            d.fishTanks = new List<FishTankData>(_fishTanks);
            SaveManager.Save(d);
            SaveManager.Flush();
            Spiro.Notification.NotificationDecorTrigger.CheckAndScheduleDecorEvents();

            if (emitEvent) FishTankEventBus.Emit();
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
            // Credit newly-created tanks toward the cumulative AquariumCurator count. Increment-only —
            // NOT set from GetFishTanks().Count, because fusion removes materials from inventory, so the
            // live count isn't the number of tanks ever created; only creates add to it (fusion 3→1 nets
            // +1). The never-below-inventory floor is applied once at boot in
            // AchievementManager.UpdateRewardsInternal (set-if-greater), not per-save.
            // Same null-guard as _pendingMasterCollector above: keep the count pending until it's
            // actually handed off, so an unavailable AchievementManager can't silently drop the credit.
            if (_pendingAquariumCurator > 0 && AchievementManager.Instance != null)
            {
                AchievementManager.Instance.UpdateReward(
                    AchievementType.AquariumCurator, _pendingAquariumCurator);
                _pendingAquariumCurator = 0;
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

        private static int GetPedestalCount(string rarity) => rarity switch
        {
            "common"       => 3,
            "rare"         => 6,
            "super_rare"   => 7,
            "epic"         => 8,
            "legend"       => 8,
            "super_legend" => 9,
            _              => 3,
        };

        private static int GetRandomPedestalId(string rarity)
        {
            int count = rarity == "common" ? 1 : 6;
            return UnityEngine.Random.Range(0, count);
        }

        /// <summary>
        /// Roll a random background variant for a newly created fish tank.
        /// "common" only has 1 variant (c1); all other rarities have 6 (e.g. r1..r6).
        /// The result is stored on FishTankData.backgroundPath and persists forever.
        /// </summary>
        public static string GetRandomBackgroundPath(string rarity) => rarity switch
        {
            "common"       => "c1",
            "rare"         => $"r{UnityEngine.Random.Range(1, 7)}",
            "super_rare"   => $"sr{UnityEngine.Random.Range(1, 7)}",
            "epic"         => $"e{UnityEngine.Random.Range(1, 7)}",
            "legend"       => $"l{UnityEngine.Random.Range(1, 7)}",
            "super_legend" => $"sl{UnityEngine.Random.Range(1, 7)}",
            _              => "c1",
        };

        /// <summary>Build the server wire object for a single tank (full field set).</summary>
        private static object BuildWireObject(FishTankData t)
        {
            var cfg          = GetConfig(t.rarity);
            long claimTimeMs = (long)cfg.claimTimeMinutes * 60_000L;
            long lastClaimed = (t.cooldownEnd > 0) ? t.cooldownEnd - claimTimeMs : 0L;

            return new {
                id               = t.id,
                name             = t.name,
                displayName      = t.displayName,
                rarity           = RarityToInt(t.rarity),
                active           = t.active,
                isBackground     = t.isBackground,
                decorSlot        = t.decorSlot,
                curDecorSlot     = t.curDecorSlot,
                starCoreCapacity = t.starCoreCapacity,
                curStarCore      = t.curStarCore,
                lastClaimedTime  = lastClaimed,
                claimTime        = cfg.claimTimeMinutes,
                listFish         = t.listFish     ?? new List<int>(),
                listLandscape    = t.listLandscape ?? new List<int>(),
                imageId          = -1,
                isDeleted        = false,
                canActive        = t.canActive,
                type             = "fishTank",
                minBase          = cfg.minBase,
                maxBase          = cfg.maxBase,
                backgroundPath   = t.backgroundPath,
                pedestalId       = t.pedestalId,
            };
        }

        /// <summary>
        /// Push only tanks that are new or changed since the last successful push, plus
        /// tombstones for tanks that existed in the last synced baseline but are gone now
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

            foreach (var t in _fishTanks)
            {
                var sig = Signature(t);
                if (_syncedSignatures.TryGetValue(t.id, out var baselineSig) && baselineSig == sig)
                    continue; // unchanged since last successful push

                payload.Add(BuildWireObject(t));
                sentSigs[t.id] = sig;
            }

            var currentIds = new HashSet<int>();
            foreach (var t in _fishTanks) currentIds.Add(t.id);
            foreach (var kv in _syncedSignatures)
            {
                if (currentIds.Contains(kv.Key)) continue;
                payload.Add(new { id = kv.Key, isDeleted = true, type = "fishTank" });
                sentDeletes.Add(kv.Key);
            }

            if (payload.Count == 0) return; // nothing new/changed/removed since last successful sync

            var resp = await ServerApiCall.Instance.Push<object>("push_fish_tank", payload);
            if (resp.Success)
            {
                foreach (var kv in sentSigs) _syncedSignatures[kv.Key] = kv.Value;
                foreach (var id in sentDeletes) _syncedSignatures.Remove(id);
                SaveSyncBaseline();
                _hasPendingPush = false;
                LogManager.Log($"[FishTankManager] Pushed {payload.Count} fish tank delta(s) to server.");
            }
            else
            {
                _hasPendingPush = true;
                LogManager.LogWarning($"[FishTankManager] Push fish tank failed: {resp.Error?.Message}");
            }
        }

        // ── Test data ─────────────────────────────────────────────────────────

        /// <summary>
        /// Create one FishTank per rarity tier as test/initial data.
        /// Called automatically when no PlayerPrefs data is found.
        /// </summary>
        public void SeedTestData()
        {
            string[] rarities = { "common", "rare", "super_rare", "epic", "legend", "super_legend" };
            bool hasExisting = _fishTanks.Count > 0;
            int available = MAX_SLOT - GetTotalSlotCount();
            int toCreate = Mathf.Min(rarities.Length, available);

            for (int i = 0; i < toCreate; i++)
            {
                string rarity = rarities[i];
                var cfg = GetConfig(rarity);
                int id = GenerateId();
                bool isFirst = !hasExisting && (i == 0);
                int pCount = GetPedestalCount(rarity);
                var listLandscape = new List<int>(pCount);
                for (int j = 0; j < pCount; j++) listLandscape.Add(-1);

                var tank = new FishTankData
                {
                    id               = id,
                    fishTankId       = id,
                    name             = $"FT {RarityDisplayName(rarity)} {id}",
                    displayName      = $"FT {RarityDisplayName(rarity)} {id}",
                    rarity           = rarity,
                    active           = isFirst,
                    isBackground     = isFirst,
                    decorSlot        = cfg.decorSlot,
                    curDecorSlot     = 0,
                    starCoreCapacity = UnityEngine.Random.Range(cfg.starCoreCapacityMin, cfg.starCoreCapacityMax + 1),
                    curStarCore      = 0,
                    cooldownEnd      = 0,
                    listLandscape    = listLandscape,
                    pedestalId       = GetRandomPedestalId(rarity),
                    isNew            = true,
                    backgroundPath   = GetRandomBackgroundPath(rarity),
                };
                _fishTanks.Add(tank);
            }

            Save(false, false);
            LogManager.Log($"[FishTankManager] Seeded {_fishTanks.Count} test fish tanks.");
        }

        // ── Queries ───────────────────────────────────────────────────────────

        /// <summary>
        /// Return all non-deleted fish tanks using the canonical sort order.
        /// Sort: active first → higher rarity → higher starCoreCapacity → higher id.
        /// Mirrors getFishTanks() in FishTankManager.ts.
        /// </summary>
        public List<FishTankData> GetFishTanks()
        {
            CheckCooldown();
            if (EnforceActiveTankLimit()) Save();
            var result = new List<FishTankData>(_fishTanks);
            result.Sort((a, b) =>
            {
                if (a.active != b.active) return a.active ? -1 : 1;
                int rd = RarityOrder(b.rarity) - RarityOrder(a.rarity);
                if (rd != 0) return rd;
                if (a.starCoreCapacity != b.starCoreCapacity) return b.starCoreCapacity - a.starCoreCapacity;
                return b.id - a.id;
            });
            return result;
        }

        /// <summary>Sort fish tanks by id (newest or oldest first). Mirrors getFishTanksIdSort().</summary>
        public List<FishTankData> GetFishTanksIdSort(bool newestFirst)
        {
            CheckCooldown();
            var result = new List<FishTankData>(_fishTanks);
            result.Sort((a, b) => newestFirst ? b.id - a.id : a.id - b.id);
            return result;
        }

        /// <summary>Return a single fish tank by id, or null. Mirrors getById().</summary>
        public FishTankData GetById(int id)
        {
            CheckCooldown(id);
            return _fishTanks.Find(t => t.id == id);
        }

        /// <summary>Return all active fish tanks (trimmed to the current subscription cap). Mirrors getActiveFishTanks().</summary>
        public List<FishTankData> GetActiveFishTanks()
        {
            if (EnforceActiveTankLimit()) Save();
            return _fishTanks.FindAll(t => t.active);
        }

        /// <summary>
        /// Estimate the average star core mining speed for a single fish tank, using the same
        /// per-tank formula as RewardPopupController.ReceiveStarCore() — rarity weight, spirit
        /// level term, this tank's fish + landscape bonus rate, and the subscription star-core
        /// multiplier — with meditateTime factored out to 1 minute and the Random.Range(minAmount,
        /// maxAmount) roll replaced by its midpoint (the expected value), then converted from a
        /// per-minute rate to per-second. Session-only factors ReceiveStarCore applies after
        /// summing across all active tanks (streak bonus, daily-claim bonus, session completion
        /// percentage) are intentionally excluded since they aren't properties of a single tank.
        /// Can be called at any time, not just during an active meditation session. Returns 0 if
        /// the tank doesn't exist.
        /// </summary>
        public float GetMineSpeed(int fishTankId)
        {
            var tank = GetById(fishTankId);
            if (tank == null) return 0f;

            var cfg = GetConfig(tank.rarity);
            int rarityWeight = RarityHelper.GetNumber(RarityHelper.Parse(tank.rarity));
            float bonusRate = MeditationManager.Instance.GetFishTankBonusRate(tank.id);
            float spiritTerm = 1f + (MeditationManager.Instance.spiritLevel * 0.02f);
            float subscriptionMultiplier = Spiro.Shop.SubscriptionService.Current.StarCoreRewardMultiplier;

            float minPerMinute = rarityWeight * cfg.minBase * spiritTerm * (1f + bonusRate / 100f);
            float maxPerMinute = rarityWeight * cfg.maxBase * spiritTerm * (1f + bonusRate / 100f);

            float perMinute = (minPerMinute + maxPerMinute) / 2f * subscriptionMultiplier;
            return perMinute;
        }

        // ── Mutations ─────────────────────────────────────────────────────────

        /// <summary>
        /// Mark one fish tank as the background, clear all others.
        /// Mirrors setActiveBackground() in FishTankManager.ts.
        /// </summary>
        public void SetActiveBackground(int fishTankId)
        {
            foreach (var t in _fishTanks)
                t.isBackground = (t.id == fishTankId);
            Save();
            // The mainBackground changed → reset the swap index and refresh so it moves to index 0 of
            // the background path list and the rendered background updates.
            BackgroundAnimation.Instance?.ResetBackgroundIndex();
            BackgroundAnimation.Instance?.PlayBackground();
            LogManager.Log($"[FishTankManager] SetActiveBackground tankId={fishTankId}");
        }

        /// <summary>
        /// Activate a fish tank, respecting the subscription-based active-tank cap
        /// (<see cref="Spiro.Shop.SubscriptionBenefits.MaxActiveFishTanks"/>: 1 for free users,
        /// up to 10 for subscribers/premium).
        ///
        /// • Free users (cap 1): activating a tank deactivates every other tank and makes it the
        ///   background — a single-active switch.
        /// • Subscribers (cap &gt; 1): activating adds the tank to the active set without deactivating
        ///   the others, up to the cap. Exactly one active tank stays the background.
        ///
        /// Returns <c>true</c> if the tank became active; <c>false</c> (and no change) if it was
        /// already active or the active cap is already reached.
        /// Mirrors activeFishTank() in FishTankManager.ts.
        /// </summary>
        public bool ActiveFishTank(int id)
        {
            var target = _fishTanks.Find(t => t.id == id);
            if (target == null)
            {
                LogManager.LogError($"[FishTankManager] ActiveFishTank – id {id} not found.");
                return false;
            }
            if (target.active) return false;

            int maxActive = Mathf.Max(1, Spiro.Shop.SubscriptionService.Current.MaxActiveFishTanks);

            if (maxActive <= 1)
            {
                // Single-active: exactly one active tank, which is also the background.
                foreach (var t in _fishTanks)
                {
                    t.active       = (t.id == id);
                    t.isBackground = (t.id == id);
                }
            }
            else
            {
                if (_fishTanks.FindAll(t => t.active).Count >= maxActive)
                {
                    LogManager.Log($"[FishTankManager] ActiveFishTank – active cap {maxActive} reached, cannot activate id={id}.");
                    return false;
                }
                target.active = true;
                // Keep exactly one background among the active tanks.
                if (!_fishTanks.Exists(t => t.active && t.isBackground))
                    target.isBackground = true;
            }

            Save();
            // Active tank set changed → reset the swap index back to the mainBackground.
            BackgroundAnimation.Instance?.ResetBackgroundIndex();
            BackgroundAnimation.Instance?.PlayBackground();
            LogManager.Log($"[FishTankManager] ActiveFishTank id={id} (maxActive={maxActive})");
            return true;
        }

        /// <summary>
        /// Deactivate an active fish tank. Only permitted for subscribers (free users keep the
        /// single-active switch model) and only for a tank that is active and is NOT the current
        /// background: the background tank always stays active, so there is always at least one
        /// active tank left. Deactivating down to a single tank therefore leaves the background one.
        ///
        /// Returns <c>true</c> if the tank was deactivated; <c>false</c> (and no change) if the tank
        /// is inactive, is the background, or the user has no multi-active benefit.
        /// </summary>
        public bool DeactivateFishTank(int id)
        {
            var target = _fishTanks.Find(t => t.id == id);
            if (target == null)
            {
                LogManager.LogError($"[FishTankManager] DeactivateFishTank – id {id} not found.");
                return false;
            }
            if (!target.active) return false;

            // Free users (cap 1) never deactivate — their one active tank is the background.
            if (Spiro.Shop.SubscriptionService.Current.MaxActiveFishTanks <= 1)
                return false;

            if (target.isBackground)
            {
                LogManager.Log($"[FishTankManager] DeactivateFishTank – id {id} is the background, cannot deactivate.");
                return false;
            }

            target.active = false;
            Save();
            // Active tank set changed → reset the swap index back to the mainBackground.
            BackgroundAnimation.Instance?.ResetBackgroundIndex();
            BackgroundAnimation.Instance?.PlayBackground();
            LogManager.Log($"[FishTankManager] DeactivateFishTank id={id}");
            return true;
        }

        /// <summary>
        /// Trim the number of active fish tanks down to the current subscription cap
        /// (<see cref="Spiro.Shop.SubscriptionBenefits.MaxActiveFishTanks"/> — 1 for free users,
        /// up to 10 for subscribers). Needed when a subscription lapses: a user who had several
        /// active tanks must fall back to the free limit. Keeps the background tank plus the
        /// highest-priority tanks (rarity → starCoreCapacity → id) and deactivates the rest.
        /// Returns <c>true</c> if any tank was deactivated (caller is responsible for saving).
        ///
        /// <see cref="Spiro.Shop.SubscriptionService.Instance"/> can still be null this early in boot
        /// (FishTankManager is created in SetupInventoryManagers, before SetupShopManagers constructs
        /// SubscriptionService) — <see cref="Spiro.Shop.SubscriptionService.Current"/> would silently
        /// default to the free-tier cap in that window. Skip enforcement entirely until the service
        /// exists so a subscriber's active tanks are never trimmed (and the trim persisted) based on an
        /// assumed free tier.
        /// </summary>
        private bool EnforceActiveTankLimit()
        {
            if (Spiro.Shop.SubscriptionService.Instance == null) return false;

            int maxActive = Mathf.Max(1, Spiro.Shop.SubscriptionService.Current.MaxActiveFishTanks);
            var active = _fishTanks.FindAll(t => t.active);
            if (active.Count <= maxActive) return false;

            // Which active tanks to keep: background first, then rarer / bigger capacity / newer id.
            active.Sort((a, b) =>
            {
                if (a.isBackground != b.isBackground) return a.isBackground ? -1 : 1;
                int rd = RarityOrder(b.rarity) - RarityOrder(a.rarity);
                if (rd != 0) return rd;
                if (a.starCoreCapacity != b.starCoreCapacity) return b.starCoreCapacity - a.starCoreCapacity;
                return b.id - a.id;
            });

            for (int i = maxActive; i < active.Count; i++)
                active[i].active = false;

            // Ensure a background remains among the still-active tanks.
            if (active.Count > 0 && !_fishTanks.Exists(t => t.active && t.isBackground))
                active[0].isBackground = true;

            LogManager.Log($"[FishTankManager] EnforceActiveTankLimit – trimmed active tanks to cap {maxActive}.");
            return true;
        }

        /// <summary>Return true if the fish tank has enough slot capacity for 'weight' more units.</summary>
        public bool CanAddFish(int fishTankId, int weight)
        {
            var tank = GetById(fishTankId);
            return tank != null && (tank.curDecorSlot + weight) <= tank.decorSlot;
        }

        /// <summary>
        /// Add a fish (by weight) to a fish tank's decor slot counter.
        /// Mirrors addFish() in FishTankManager.ts.
        /// </summary>
        public void AddFish(int fishId, int fishTankId, int weight, bool save = true)
        {
            var tank = GetById(fishTankId);
            if (tank == null) { LogManager.LogError($"[FishTankManager] AddFish – tank {fishTankId} not found."); return; }
            if (!CanAddFish(fishTankId, weight)) { LogManager.LogWarning($"[FishTankManager] AddFish – insufficient capacity."); return; }
            tank.curDecorSlot += weight;
            if (tank.listFish == null) tank.listFish = new List<int>();
            if (!tank.listFish.Contains(fishId)) tank.listFish.Add(fishId);
            // Pass save == false when adding several fish in a loop (e.g. granting a premium tank's
            // full fish set), then call Save() once afterwards to avoid per-item server pushes.
            if (save) Save();
        }

        /// <summary>
        /// Remove a fish (by weight) from a fish tank's decor slot counter.
        /// Mirrors removeFish() in FishTankManager.ts.
        /// </summary>
        public void RemoveFish(int fishId, int fishTankId, int weight, bool save = true)
        {
            var tank = GetById(fishTankId);
            if (tank == null) return;
            tank.curDecorSlot = Mathf.Max(0, tank.curDecorSlot - weight);
            // RemoveAll, not Remove: Remove() strips a single occurrence, so any duplicate id left
            // by an older build would survive an unequip and keep the fish "in" this tank forever
            // (fusing the tank would then unassign a fish that now lives in another tank).
            tank.listFish?.RemoveAll(id => id == fishId);
            // Pass save == false when unequipping several fish in a loop (e.g. fusion consuming
            // equipped materials), then call Save() once afterwards to avoid per-item server pushes.
            if (save) Save();
        }

        /// <summary>
        /// Add multiple fish to a fish tank at once.
        /// Mirrors addMultipleFish() in FishTankManager.ts.
        /// </summary>
        public void AddMultipleFish(int fishTankId, Spiro.Meditation.FishWithWeight[] listItem)
        {
            if (listItem == null || listItem.Length == 0) return;
            var tank = GetById(fishTankId);
            if (tank == null) { LogManager.LogError($"[FishTankManager] AddMultipleFish – tank {fishTankId} not found."); return; }

            int totalWeight = 0;
            foreach (var item in listItem) totalWeight += item.decorWeight;
            if (!CanAddFish(fishTankId, totalWeight))
            {
                LogManager.LogWarning($"[FishTankManager] AddMultipleFish – insufficient capacity for {listItem.Length} fish.");
                return;
            }
            tank.curDecorSlot += totalWeight;
            if (tank.listFish == null) tank.listFish = new List<int>();
            foreach (var item in listItem)
                if (!tank.listFish.Contains(item.fishId)) tank.listFish.Add(item.fishId);
            Save();
            LogManager.Log($"[FishTankManager] AddMultipleFish {listItem.Length} fish to tank {fishTankId}");
        }

        /// <summary>
        /// Add a landscape (by weight) to a fish tank's decor slot counter.
        /// Mirrors addLandscape() in FishTankManager.ts.
        /// </summary>
        public void AddLandscape(int landscapeId, int fishTankId, int weight, bool save = true)
        {
            var tank = GetById(fishTankId);
            if (tank == null) { LogManager.LogError($"[FishTankManager] AddLandscape – tank {fishTankId} not found."); return; }
            tank.curDecorSlot += weight;
            // Pass save == false when adding several landscapes in a loop (e.g. granting a premium
            // tank's full landscape set), then call Save() once afterwards to avoid per-item pushes.
            if (save) Save();
        }

        /// <summary>
        /// Remove a landscape (by weight) from a fish tank's decor slot counter.
        /// Mirrors removeLandscape() in FishTankManager.ts.
        /// </summary>
        public void RemoveLandscape(int landscapeId, int fishTankId, int weight, bool save = true)
        {
            var tank = GetById(fishTankId);
            if (tank == null) return;
            tank.curDecorSlot = Mathf.Max(0, tank.curDecorSlot - weight);
            if (tank.listLandscape != null)
            {
                int idx = tank.listLandscape.IndexOf(landscapeId);
                if (idx >= 0) tank.listLandscape[idx] = -1;
            }
            // Pass save == false when unequipping several landscapes in a loop (e.g. fusion consuming
            // equipped materials), then call Save() once afterwards to avoid per-item server pushes.
            if (save) Save();
        }

        /// <summary>Set a landscape id at a specific pedestal slot in the tank's listLandscape.</summary>
        public void SetLandscapeAtPedestal(int fishTankId, int landscapeId, int pedestalPos, bool save = true)
        {
            var tank = GetById(fishTankId);
            if (tank?.listLandscape == null) return;
            if (pedestalPos < 0 || pedestalPos >= tank.listLandscape.Count) return;
            tank.listLandscape[pedestalPos] = landscapeId;
            if (save) Save();
        }

        // ── Star core fill ────────────────────────────────────────────────────

        /// <summary>
        /// Distribute <paramref name="amount"/> star cores across active tanks, filling the
        /// mainBackground (isBackground) tank first, then the rest by descending starCoreCapacity,
        /// capping each at its starCoreCapacity. Tanks that reach full capacity enter cooldown.
        /// Mirrors increaseStarCore() in FishTankManager.ts.
        /// </summary>
        public void IncreaseStarCore(int amount)
        {
            if (amount <= 0) return;

            var activeTanks = GetActiveFishTanks();
            // mainBackground (isBackground) tank first, then the rest by descending starCoreCapacity.
            activeTanks.Sort((a, b) =>
            {
                if (a.isBackground != b.isBackground) return a.isBackground ? -1 : 1;
                return b.starCoreCapacity - a.starCoreCapacity;
            });

            int remaining = amount;
            foreach (var tank in activeTanks)
            {
                if (remaining <= 0) break;
                remaining = AddStarCoreToTank(tank, remaining);
            }

            Save();
            LogManager.Log($"[FishTankManager] IncreaseStarCore +{amount}, unabsorbed={remaining}");
        }

        /// <summary>
        /// Add up to <paramref name="amount"/> star cores to a single tank, capped at its capacity,
        /// setting its cooldown if it becomes full. Returns the unabsorbed remainder. Does not Save —
        /// the caller is responsible for persisting.
        /// </summary>
        private int AddStarCoreToTank(FishTankData tank, int amount)
        {
            if (amount <= 0) return amount;

            int maxCanAdd = tank.starCoreCapacity - tank.curStarCore;
            if (maxCanAdd <= 0) return amount;

            int toAdd = Mathf.Min(amount, maxCanAdd);
            tank.curStarCore += toAdd;

            // Debug: which tank got how many star cores.
            LogManager.Log($"[FishTankManager] AddStarCoreToTank – tank id={tank.id} (bg={tank.isBackground}) +{toAdd} star core → {tank.curStarCore}/{tank.starCoreCapacity}");

            if (tank.curStarCore >= tank.starCoreCapacity)
            {
                var cfg = GetConfig(tank.rarity);
                float cooldownMultiplier = Spiro.Shop.SubscriptionService.Current.CooldownMultiplier;
                long cooldownMs = (long)(cfg.claimTimeMinutes * 60_000L * cooldownMultiplier);
                tank.cooldownEnd = NowMs() + cooldownMs;
                LogManager.Log($"[FishTankManager] Tank {tank.id} full ({tank.curStarCore}/{tank.starCoreCapacity}), cooldown set for {cfg.claimTimeMinutes}m (multiplier={cooldownMultiplier})");
            }

            return amount - toAdd;
        }

        // ── Cooldown ──────────────────────────────────────────────────────────

        /// <summary>
        /// Force-pass (skip) the cooldown of a fish tank.
        /// Mirrors passCooldown() in FishTankManager.ts.
        /// </summary>
        public void PassCooldown(int id)
        {
            var tank = _fishTanks.Find(t => t.id == id);
            if (tank == null) return;
            tank.cooldownEnd = 0;
            tank.curStarCore = 0;
            Save();
        }

        /// <summary>
        /// Return the remaining cooldown in seconds for the given fish tank.
        /// Returns 0 if not on cooldown.
        /// Mirrors getCooldownRemaining() in FishTankManager.ts.
        /// </summary>
        public int GetCooldownRemaining(int id)
        {
            var tank = GetById(id);
            if (tank == null || tank.cooldownEnd <= 0) return 0;
            long now = NowMs();
            long remaining = tank.cooldownEnd - now;
            return remaining > 0 ? (int)(remaining / 1000) : 0;
        }

        /// <summary>
        /// Check all fish tanks and clear any expired cooldowns.
        /// Mirrors checkCooldown() in FishTankManager.ts.
        /// </summary>
        public void CheckCooldown()
        {
            long now = NowMs();
            bool changed = false;
            foreach (var tank in _fishTanks)
            {
                if (tank.cooldownEnd <= 0) continue;
                if (now >= tank.cooldownEnd)
                {
                    tank.cooldownEnd = 0;
                    tank.curStarCore = 0;
                    tank.hasCooldownRedDot = true;
                    changed = true;
                }
            }
            if (changed) Save();
        }

        /// <summary>
        /// Check cooldown for a single fish tank.
        /// Mirrors checkCooldown(id) overload in FishTankManager.ts.
        /// </summary>
        public void CheckCooldown(int id)
        {
            var tank = _fishTanks.Find(t => t.id == id);
            if (tank == null || tank.cooldownEnd <= 0) return;
            long now = NowMs();
            if (now >= tank.cooldownEnd)
            {
                tank.cooldownEnd = 0;
                tank.curStarCore = 0;
                tank.hasCooldownRedDot = true;
                Save();
            }
        }

        /// <summary>Remove a fish tank by id. Used by fusion to consume materials.</summary>
        public void RemoveFishTankById(int id, bool save = true)
        {
            _fishTanks.RemoveAll(t => t.id == id);
            if (save) Save();
            LogManager.Log($"[FishTankManager] RemoveFishTankById id={id}");
        }

        /// <summary>Clear all data (use for cheat/reset). Mirrors cheatClear().</summary>
        public void ClearData()
        {
            _fishTanks.Clear();
            _nextId = 0;
            _syncedSignatures.Clear();
            SaveSyncBaseline();
            Save(false, false);
        }

        // ── Shop creation ─────────────────────────────────────────────────────

        /// <summary>
        /// Cheat: create fish tanks with a forced rarity (mirrors createFishTankWithRarity() in setup.ts).
        /// </summary>
        public List<FishTankData> CreateFishTankWithRarity(int count, string rarity, bool save = true)
        {
            var created = new List<FishTankData>();
            count = Mathf.Min(count, MAX_SLOT - GetTotalSlotCount());
            for (int i = 0; i < count; i++)
            {
                var cfg = GetConfig(rarity);
                int id = GenerateId();
                int pCount = GetPedestalCount(rarity);
                var listLandscape = new List<int>(pCount);
                for (int j = 0; j < pCount; j++) listLandscape.Add(-1);

                var tank = new FishTankData
                {
                    id               = id,
                    fishTankId       = id,
                    name             = $"FT {RarityDisplayName(rarity)} {id}",
                    displayName      = $"FT {RarityDisplayName(rarity)} {id}",
                    rarity           = rarity,
                    active           = GetActiveFishTanks().Count == 0,
                    isBackground     = GetActiveFishTanks().Count == 0,
                    decorSlot        = cfg.decorSlot,
                    curDecorSlot     = 0,
                    starCoreCapacity = UnityEngine.Random.Range(cfg.starCoreCapacityMin, cfg.starCoreCapacityMax + 1),
                    curStarCore      = 0,
                    cooldownEnd      = 0,
                    listLandscape    = listLandscape,
                    pedestalId       = GetRandomPedestalId(rarity),
                    isNew            = true,
                    backgroundPath   = GetRandomBackgroundPath(rarity),
                };
                _fishTanks.Add(tank);
                created.Add(tank);
            }
            QueueMasterCollector(created);
            if (save) Save();
            UserService.MaybeReadyFusionTutorial(_fishTanks.Count);
            LogManager.Log($"[FishTankManager] CreateFishTankWithRarity count={created.Count} rarity={rarity}");
            return created;
        }

        /// <summary>
        /// Create new fish tanks from the shop (with random rarity roll).
        /// Mirrors createFishTank() in FishTankManager.ts.
        /// isFree=true → only common/rare/super_rare (ad reward).
        /// </summary>
        public List<FishTankData> CreateFishTanks(int count, bool isFree = false)
        {
            var created = new List<FishTankData>();
            count = Mathf.Min(count, MAX_SLOT - GetTotalSlotCount());
            for (int i = 0; i < count; i++)
            {
                string rarity = GetRandomRarity(isFree);
                var cfg = GetConfig(rarity);
                int id = GenerateId();
                int pCount = GetPedestalCount(rarity);
                var listLandscape = new List<int>(pCount);
                for (int j = 0; j < pCount; j++) listLandscape.Add(-1);

                var tank = new FishTankData
                {
                    id               = id,
                    fishTankId       = id,
                    name             = $"FT {RarityDisplayName(rarity)} {id}",
                    displayName      = $"FT {RarityDisplayName(rarity)} {id}",
                    rarity           = rarity,
                    active           = GetActiveFishTanks().Count == 0,
                    isBackground     = GetActiveFishTanks().Count == 0,
                    decorSlot        = cfg.decorSlot,
                    curDecorSlot     = 0,
                    starCoreCapacity = UnityEngine.Random.Range(cfg.starCoreCapacityMin, cfg.starCoreCapacityMax + 1),
                    curStarCore      = 0,
                    cooldownEnd      = 0,
                    listLandscape    = listLandscape,
                    pedestalId       = GetRandomPedestalId(rarity),
                    isNew            = true,
                    backgroundPath   = GetRandomBackgroundPath(rarity),
                };
                _fishTanks.Add(tank);
                created.Add(tank);
            }
            QueueMasterCollector(created);
            Save();
            UserService.MaybeReadyFusionTutorial(_fishTanks.Count);
            LogManager.Log($"[FishTankManager] CreateFishTanks count={created.Count} isFree={isFree}");
            return created;
        }

        /// <summary>
        /// Weighted random rarity roll.
        /// Mirrors getRandomRarity() in FishTank.ts.
        /// </summary>
        public static string GetRandomRarity(bool isFree = false)
        {
            if (isFree)
            {
                string[] adRarities = { "common", "rare", "super_rare" };
                return adRarities[UnityEngine.Random.Range(0, adRarities.Length)];
            }

            // Rates: common=84.01, rare=10.50, super_rare=3.11, epic=1.31, legend=0.67, super_legend=0.39
            float[] rates   = { 84.01f, 10.50f, 3.11f, 1.31f, 0.67f, 0.39f };
            string[] names  = { "common", "rare", "super_rare", "epic", "legend", "super_legend" };
            float total = 0f;
            foreach (var r in rates) total += r;

            float rand = UnityEngine.Random.Range(0f, total);
            float cumulative = 0f;
            for (int i = 0; i < rates.Length; i++)
            {
                cumulative += rates[i];
                if (rand <= cumulative) return names[i];
            }
            return "common";
        }

        // ── Server backup ─────────────────────────────────────────────────────

        /// <summary>
        /// Replace all local fish tanks with server data.
        /// Called by <see cref="Spiro.Shared.ServerBackup"/> after a successful
        /// Google login restore. Mirrors loadFishTankFromServer() → saveFishTanks(false)
        /// in FishTankManager.ts.
        /// </summary>
        public void ApplyServerData(List<FishTankData> tanks)
        {
            _fishTanks = tanks ?? new List<FishTankData>();
            _nextId = 0;
            foreach (var t in _fishTanks)
                if (t.id >= _nextId) _nextId = t.id + 1;
            // The data we just pulled IS the server's current state — reset the delta baseline
            // to match it exactly, so it is never immediately re-pushed as "new".
            RebuildSyncBaseline();
            Save(true, false);
            // The restored data can itself carry duplicate/stale listFish ids written by an older
            // build (on this device or another). ServerBackup restores fish before fish tanks, so
            // FishManager is already current here — repair now, and let the resulting Save() push
            // the corrected lists back so the server copy stops carrying them.
            ReconcileFishAssignments();
            LogManager.Log($"[FishTankManager] ApplyServerData – {_fishTanks.Count} fish tanks loaded from server.");
        }

        /// <summary>
        /// Public alias for the internal rarity config lookup.
        /// Used by <see cref="Spiro.Shared.ServerBackup"/>.
        /// </summary>
        public static FishTankRarityConfig GetRarityConfig(string rarity) => GetConfig(rarity);

        // ── Private helpers ───────────────────────────────────────────────────

        private int GenerateId() => ++_nextId;

        internal static FishTankRarityConfig GetConfig(string rarity)
        {
            foreach (var c in RarityConfigs)
                if (c.rarity == rarity) return c;
            return RarityConfigs[0];
        }

        private static long NowMs() =>
            (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
    }
}

