using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Spiro.Inventory;
using Spiro.Meditation;
using UnityEngine;

namespace Spiro.Shared
{
    [Serializable]
    public class PersonalBestData
    {
        public AchievementType type;
        public int             count;
        public string          date;
        public bool            isNew;
        public int             maxCount;

        // For the per-day records (StarCoreRecordDay / MeditationRecordDay / PlaytimeRecordDay):
        // the UTC day ("yyyy-MM-dd") the running <see cref="count"/> belongs to. When it isn't today,
        // count restarts from 0. "" = never counted. Persisted + server-synced (mirrors RewardData's
        // lastCountDate) so today's running total survives across devices/logins. Unused ("") for every
        // other personal-best type. See AchievementManager.UpdatePerDayRecord.
        public string          lastCountDate;

        // League tier ordinal (Spiro.Leaderboard.League: Bronze=0 … Mega=5) captured alongside the
        // record. Only meaningful for rank records whose standing is tier-then-number (see
        // SeasonRankRecord); 0 (Bronze) and unused for every other personal-best type.
        public int             league;
    }

    [Serializable]
    public class RewardData
    {
        public AchievementType type;
        public int             count;
        public string          date;
        public bool            isNew;
        public int             progress;
        public bool            isClaimed;

        // Local calendar date ("yyyy-MM-dd") this reward was last incremented, for rewards capped to
        // one increment per day (EarlyBird / NightOwl). "" = never. Persisted + server-synced so the
        // once-per-day gate holds across logout/login of multiple accounts on the same day (a device-
        // local marker can't — it's overwritten by the server pull on account switch). Unused ("") for
        // every reward that isn't day-capped. See AchievementManager.UpdateRewardOncePerDay.
        public string          lastCountDate;
    }

    // ── Server DTOs ───────────────────────────────────────────────────────────

    public class ServerAchievementEntry
    {
        [JsonProperty("type")]      public string Type      { get; set; }
        [JsonProperty("count")]     public int    Count     { get; set; }
        [JsonProperty("date")]      public string Date      { get; set; }
        [JsonProperty("isNew")]     public bool   IsNew     { get; set; }
        
        // For rewards
        [JsonProperty("progress")]  public int    Progress  { get; set; }
        [JsonProperty("isClaimed")] public bool   IsClaimed { get; set; }
        // Local date ("yyyy-MM-dd") of the last once-per-day increment (EarlyBird / NightOwl); null when
        // unused/never. The server must treat a MISSING key on push as "leave the stored value
        // unchanged" (see _Project/Plan/reward_last_count_date_sync_server.md) so old clients that don't
        // send it can't clobber the marker during the rollout.
        [JsonProperty("lastCountDate")] public string LastCountDate { get; set; }

        // For personal bests
        [JsonProperty("maxCount")]  public int    MaxCount     { get; set; }
    }

    public class ServerAchievementData
    {
        [JsonProperty("personalBests")] public List<ServerAchievementEntry> PersonalBests { get; set; }
        [JsonProperty("rewards")]       public List<ServerAchievementEntry> Rewards       { get; set; }
    }

    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Stores, pushes, and pulls achievement data (personal bests + rewards).
    /// Singleton – attach to the persistent Managers GameObject.
    /// </summary>
    public class AchievementManager
    {
        public static AchievementManager Instance { get; private set; }

        private const string ConfigResourcePath = "AchievementConfig";
        private AchievementConfig config;

        private List<PersonalBestData> _personalBests = new();
        private List<RewardData>       _rewards       = new();

        // Delta-sync baselines: type → signature (SyncSignatureUtil hash of the stored entry) as of
        // the last successful server push. PushToServer diffs against these and sends only changed
        // entries. See _Project/Plan/delta_sync_client.md.
        private Dictionary<AchievementType, string> _syncedPbSignatures     = new();
        private Dictionary<AchievementType, string> _syncedRewardSignatures = new();

        public event Action<AchievementType, int> OnRewardUnlocked; // type, newProgressLevel
        public event Action<AchievementType, int, int> OnPersonalBestUpdated; // type, oldCount, newCount

        /// <summary>True only when the last push attempt failed and its delta is still unsynced.
        /// Gates the PendingSyncCoordinator flush so it only retries on a real, known-failed delta.</summary>
        private bool _hasPendingPush;

        // Debounced push state (mirrors BalancesManager): every mutator calls PushToServer(), and a
        // fresh-guest boot fires ~10 of them within a few hundred ms (seed → spirit level → first-gift
        // grants → boot sync). Without debouncing they all diff against the same not-yet-committed
        // baseline and each sends the identical full payload.
        private CancellationTokenSource _pushCts;
        private const int PushDebounceMs = 2000;

        // Single-flight guard: the baseline is only committed after the HTTP response, so a push
        // started while another is in flight would re-send the same entries. Flag it instead and
        // re-run once the in-flight push has committed its signatures.
        private bool _pushInFlight;
        private bool _pushQueued;

        // Set by Load() when it had to seed default entries because the local save held no
        // achievement data — a fresh install, OR a device whose achievement.sav was lost/corrupted
        // (or whose entries were dropped by RemoveUnknown* after an enum change). While set, every
        // push is suppressed (see PushDeltaAsync) so a defaulted/empty local set can't overwrite a
        // populated server record: normal boot never pulls achievements, so without this a lost
        // local save would push zeros over good server data (the reported data-loss). It's cleared
        // only once the data has been reconciled with the server (ApplyServerData) or intentionally
        // (re)established (EnsureSeededAndPush for an account, SeedDefaults for a guest) — each of
        // those is the legitimate path that establishes/merges the authoritative set before pushing.
        // Session-scoped (not persisted): a returning launch with a now-populated save loads normally
        // and pushes as usual. See docs/achievement.md § Boot push gating.
        private bool _pushSuppressedUntilReconcile;

        // ── Lifecycle ─────────────────────────────────────────────────────────

        public AchievementManager()
        {
            Instance = this;
            config = Resources.Load<AchievementConfig>(ConfigResourcePath);
            if (config == null)
                LogManager.LogWarning($"[AchievementManager] AchievementConfig not found at Resources/{ConfigResourcePath}.");
            Load();
            // PushDeltaAsync, not the debounced PushToServer(): a retry has nothing to coalesce with,
            // and the coordinator needs the Task back so it can await this flush before the next one.
            PendingSyncCoordinator.Register(() => _hasPendingPush ? PushDeltaAsync() : Task.CompletedTask);
        }
        
        // ── Persistence ───────────────────────────────────────────────────────

        private static readonly AchievementType[] PersonalBestTypes =
        {
            AchievementType.MeditationRecord,
            AchievementType.MeditationRecordDay,
            AchievementType.StreakRecord,
            AchievementType.StarCoreRecord,
            AchievementType.StarCoreRecordDay,
            AchievementType.QualitySession,
            AchievementType.PlaytimeRecord,
            AchievementType.PlaytimeRecordDay,
            AchievementType.ZenRecord,
            AchievementType.FusionRecord,
            AchievementType.MasterCollector,
            AchievementType.HighestRankRecord,
            AchievementType.SeasonRankRecord,
        };

        // Personal bests that live only on this device: they are re-derived from the leaderboard's own
        // data on every fetch (which is itself server-sourced), so there's nothing to gain from syncing
        // them through the achievement push/pull. They are still seeded, saved locally, and displayed
        // like any other record — just excluded from PushDeltaOnceAsync and ApplyServerData.
        private static readonly HashSet<AchievementType> LocalOnlyPersonalBestTypes = new()
        {
            AchievementType.HighestRankRecord,
            AchievementType.SeasonRankRecord,
        };

        private static readonly AchievementType[] RewardTypes =
        {
            AchievementType.FirstSplash,
            AchievementType.FocusChampion,
            AchievementType.RelaxGuru,
            AchievementType.CalmTitan,
            AchievementType.WalkGuru,
            AchievementType.SleepAngel,
            AchievementType.AutoplayTitan,
            AchievementType.ManualEngineer,
            AchievementType.SportChampion,
            AchievementType.ZenHarmony,
            
            AchievementType.QualityMeditator, AchievementType.MeditationAdept,
            
            AchievementType.StreakGuru, AchievementType.StreakRecover,
            
            AchievementType.ZenMaster,
            
            AchievementType.Fusion,
            AchievementType.RareSeeker,
            AchievementType.TreasureHunter,
            AchievementType.EpicCollector, 
            AchievementType.LegendChaser,
            AchievementType.MythicAscendant,
            
            AchievementType.CoreHunter,
            AchievementType.SilverAscendant,
            AchievementType.GoldenChampion,
            AchievementType.PlatinumElite,
            AchievementType.DiamondMaster,
            AchievementType.MegaLegend,
            
            AchievementType.AquariumCurator, AchievementType.MarineCollector, AchievementType.LandscapeCurator,
            
            AchievementType.OceanElite,
            AchievementType.AbyssMonarch,
            AchievementType.OceanSovereign,
            AchievementType.LeviathanKing,
            AchievementType.OceanResonance, AchievementType.CommunityBuilder,
            
            AchievementType.LoyalVoyager, AchievementType.FoundingFlow, AchievementType.ZenGrandmaster, AchievementType.UltimateCurator,
            
            AchievementType.DawnGuardian, AchievementType.MoonDreamer, AchievementType.MasterOfConsistency, AchievementType.EarlyBird, AchievementType.NightOwl,
        };

        /// <summary>The types a fresh account is seeded with, in seed order (see SeedDefaults).</summary>
        public static IReadOnlyList<AchievementType> DefaultPersonalBestTypes => PersonalBestTypes;
        public static IReadOnlyList<AchievementType> DefaultRewardTypes       => RewardTypes;

        private void Load()
        {
            var d = SaveManager.Get<AchievementSaveData>();
            LoadSyncBaseline();
            if (d.personalBests != null && d.personalBests.Count > 0)
                _personalBests = d.personalBests;

            RemoveUnknownPersonalBests();

            if (_personalBests.Count == 0)
            {
                SeedPersonalBestDefaults();
                // No local data → don't let the seeded defaults push over a populated server record
                // until they've been reconciled/established (see _pushSuppressedUntilReconcile).
                _pushSuppressedUntilReconcile = true;
            }
            else
                BackfillMissingPersonalBests();

            if (d.rewards != null && d.rewards.Count > 0)
                _rewards = d.rewards;

            RemoveUnknownRewards();

            if (_rewards.Count == 0)
            {
                SeedRewardDefaults();
                _pushSuppressedUntilReconcile = true;
            }
            else
                BackfillMissingRewards();

            LogManager.Log($"[AchievementManager] Loaded – personalBests={_personalBests.Count} rewards={_rewards.Count}");
        }
        
        // Remove any stored personal-best entry whose type is no longer in PersonalBestTypes — i.e. a
        // type that was removed or renamed in the AchievementType enum. Because the enum is persisted
        // by ordinal, old local data can resolve to a value outside the current set; this clears those
        // stale/mismatched slots before backfill so only valid types remain. Saves if anything changed.
        private void RemoveUnknownPersonalBests()
        {
            int removed = _personalBests.RemoveAll(pb => !PersonalBestTypes.Contains(pb.type));
            if (removed > 0)
            {
                Save();
                LogManager.Log($"[AchievementManager] Removed {removed} unknown/deprecated personal best entries.");
            }
        }

        // Reward counterpart of RemoveUnknownPersonalBests: drop entries whose type isn't in RewardTypes.
        private void RemoveUnknownRewards()
        {
            int removed = _rewards.RemoveAll(rw => !RewardTypes.Contains(rw.type));
            if (removed > 0)
            {
                Save();
                LogManager.Log($"[AchievementManager] Removed {removed} unknown/deprecated reward entries.");
            }
        }

        private void BackfillMissingPersonalBests()
        {
            bool added = false;
            foreach (var type in PersonalBestTypes)
            {
                if (_personalBests.Any(pb => pb.type == type)) continue;
                _personalBests.Add(new PersonalBestData { type = type, count = 0, maxCount = 0, date = "", isNew = false });
                added = true;
            }
            if (added)
            {
                Save();
                LogManager.Log("[AchievementManager] Backfilled missing personal best entries.");
            }
        }

        private void BackfillMissingRewards()
        {
            bool added = false;
            foreach (var type in RewardTypes)
            {
                if (_rewards.Any(rw => rw.type == type)) continue;
                _rewards.Add(new RewardData { type = type, count = 0, isNew = false });
                added = true;
            }
            if (added)
            {
                Save();
                LogManager.Log("[AchievementManager] Backfilled missing reward entries.");
            }
        }

        private void SeedPersonalBestDefaults()
        {
            foreach (var type in PersonalBestTypes)
                _personalBests.Add(new PersonalBestData { type = type, count = 0, maxCount = 0, date = "", isNew = false});
            Save();
            LogManager.Log("[AchievementManager] Seeded default personal best entries.");
        }
        
        private void SeedRewardDefaults()
        {
            foreach (var type in RewardTypes)
                _rewards.Add(new RewardData { type = type, count = 0, isNew = false});
            Save();
            LogManager.Log("[AchievementManager] Seeded reward best entries.");
        }
        
        public async UniTask InitAsync()
        {
            Load();

            // Reconcile each reward's progression state against the CURRENT config thresholds before
            // the boot push, so a build that RAISED a reward's conditions (e.g. 1/5/10 → 10/50/100)
            // re-locks / claws back any reward whose stored count no longer reaches the new tiers.
            // Folded into the same dirty check so it shares the single Save() + boot PushToServer().
            // Runs for every user on the first launch of the new build (boot always calls InitAsync);
            // idempotent, so later launches are a no-op once the data is consistent. See
            // ReconcileRewardConditionsInternal / the after-pull call in PullFromServerAsync.
            if (UpdatePersonalBestsInternal() | UpdateRewardsInternal() | ReconcileRewardConditionsInternal())
                Save();

            // Attempt a push (not only when the boot sync changed something): this also flushes a
            // delta left unsynced by a previously-failed push or by the app being closed inside the
            // debounce window. Costs nothing when the baseline is already up to date — PushDeltaOnceAsync
            // returns without a network call when the delta is empty. Suppressed entirely when Load()
            // had to seed defaults from an empty save (_pushSuppressedUntilReconcile) so a lost local
            // save doesn't push defaults over a populated server record before a reconcile/seed.
            PushToServer();
        }
        
        // Re-derives the singleton-backed personal bests from their live sources. These are absolute
        // values (current streak, level, balance, total hours, collection size), so they go through
        // SetPersonalBestInternal (set-if-greater) — not UpdatePersonalBestInternal, which would add
        // the source value to the stored count on every boot and grow it without bound.
        public bool UpdatePersonalBestsInternal()
        {
            bool dirty = false;

            if (StreakManager.Instance != null)
                dirty |= SetPersonalBestInternal(AchievementType.StreakRecord,
                    StreakManager.Instance.GetMeditationStreakCount());

            if (SpiritLevelManager.Instance != null)
                dirty |= SetPersonalBestInternal(AchievementType.ZenRecord,
                    SpiritLevelManager.Instance.Level);

            if (BalancesManager.Instance != null)
                dirty |= SetPersonalBestInternal(AchievementType.StarCoreRecord,
                    (int)BalancesManager.Instance.StarCore);

            dirty |= SetPersonalBestInternal(AchievementType.PlaytimeRecord,
                Mathf.FloorToInt(SaveManager.Get<PlaytimeSaveData>().totalPlaytime / 60f));

            return dirty;
        }
        
        private bool UpdateRewardsInternal()
        {
            bool dirty = false;

            if (StreakManager.Instance != null)
                dirty |= SetRewardInternal(AchievementType.StreakGuru, 
                    StreakManager.Instance.GetMeditationStreakCount());

            if (SpiritLevelManager.Instance != null)
                dirty |= SetRewardInternal(AchievementType.ZenMaster, 
                    SpiritLevelManager.Instance.Level);

            if (BalancesManager.Instance != null)
                dirty |= SetRewardInternal(AchievementType.CoreHunter, 
                    (int)BalancesManager.Instance.StarCore);

            if (FishTankManager.Instance != null)
                dirty |= SetRewardInternal(AchievementType.AquariumCurator, 
                    FishTankManager.Instance.GetFishTanks().Count);

            if (FishManager.Instance != null)
                dirty |= SetRewardInternal(AchievementType.MarineCollector, 
                    FishManager.Instance.GetFishes().Count);

            if (LandscapeManager.Instance != null)
                dirty |= SetRewardInternal(AchievementType.LandscapeCurator, 
                    LandscapeManager.Instance.GetLandscapes().Count);

            dirty |= SetRewardInternal(AchievementType.MeditationAdept, 
                Mathf.FloorToInt(SaveManager.Get<PlaytimeSaveData>().totalPlaytime / 60f));
            
            dirty |= CheckSuperLegendCollection();

            dirty |= CheckZenHarmony();

            return dirty;
        }
        
        private bool UpdatePersonalBestInternal(AchievementType type, int delta)
        {
            if (delta == 0) return false;
            var entry = _personalBests.Find(pb => pb.type == type);
            if (entry == null) return false;
            return SetPersonalBestInternal(type, entry.count + delta);
        }
        
        private bool SetPersonalBestInternal(AchievementType type, int value)
        {
            var entry = _personalBests.Find(pb => pb.type == type);
            if (entry == null || value <= entry.count) return false;
            
            int oldCount = entry.count;
            entry.count = Mathf.Max(0, value);
            
            if (entry.count >= entry.maxCount)
            {
                entry.maxCount = entry.count;
                entry.date = DateTime.Now.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
                entry.isNew = true;
            }
            
            OnPersonalBestUpdated?.Invoke(type, oldCount, entry.count);
            return true;
        }
        
        private bool UpdateRewardInternal(AchievementType type, int delta)
        {
            if (delta == 0) return false;
            var entry = _rewards.Find(r => r.type == type);
            if (entry == null) return false;
            return SetRewardInternal(type, entry.count + delta);
        }
        
        private bool SetRewardInternal(AchievementType type, int value)
        {
            var entry = _rewards.Find(r => r.type == type);
            if (entry == null || value <= entry.count) return false;
            entry.count = Mathf.Max(0, value);
            
            if (!entry.isClaimed && config != null)
            {
                var conditions = config.GetReward(entry.type)?.dataEntry?.conditions;
                if (conditions != null && conditions.Length > 0)
                {
                    int idx = Mathf.Clamp(entry.progress, 0, conditions.Length - 1);
                    var cond = conditions[idx];
                    if (cond != null && entry.count >= cond.condition)
                    {
                        bool wasNew = entry.isNew;
                        entry.date  = DateTime.Now.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
                        entry.isNew = true;
                        
                        if (!wasNew)
                        {
                            OnRewardUnlocked?.Invoke(entry.type, idx);
                        }

                        string achievementName = config.GetReward(entry.type)?.dataEntry?.name ?? entry.type.ToString();
                        Spiro.NewsFeed.NewsFeedTriggerHandler.Instance?.OnAchievementUnlocked(achievementName);
                    }
                }
            }
            return true;
        }
        
        public void ClearIsNew(AchievementType type)
        {
            bool dirty = false;

            var pb = _personalBests.Find(e => e.type == type);
            if (pb != null && pb.isNew) { pb.isNew = false; dirty = true; }

            var rw = _rewards.Find(e => e.type == type);
            if (rw != null && rw.isNew) { rw.isNew = false; dirty = true; }

            if (dirty)
            {
                Save();
                // isNew is part of each entry's sync signature, so clearing it must be pushed too —
                // otherwise the "new" badge would reappear on the next device / server restore.
                PushToServer();
            }
        }
        
        private void Save()
        {
            var d = SaveManager.Get<AchievementSaveData>();
            d.personalBests = _personalBests;
            d.rewards = _rewards;
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        // ── Delta-sync baseline ────────────────────────────────────────────────

        private static string Signature(PersonalBestData pb) => SyncSignatureUtil.Compute(pb);
        private static string Signature(RewardData rw)       => SyncSignatureUtil.Compute(rw);

        private void LoadSyncBaseline()
        {
            var d = SaveManager.Get<AchievementSaveData>();
            _syncedPbSignatures     = new Dictionary<AchievementType, string>(d.personalBestSignatures ?? new());
            _syncedRewardSignatures = new Dictionary<AchievementType, string>(d.rewardSignatures ?? new());
        }

        private void SaveSyncBaseline()
        {
            var d = SaveManager.Get<AchievementSaveData>();
            d.personalBestSignatures = new Dictionary<AchievementType, string>(_syncedPbSignatures);
            d.rewardSignatures       = new Dictionary<AchievementType, string>(_syncedRewardSignatures);
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        // Reset the baseline to exactly match the current in-memory data — used after a full server
        // restore so the just-pulled data isn't immediately re-pushed as a delta.
        private void RebuildSyncBaseline()
        {
            _syncedPbSignatures = new Dictionary<AchievementType, string>();
            foreach (var pb in _personalBests) _syncedPbSignatures[pb.type] = Signature(pb);

            _syncedRewardSignatures = new Dictionary<AchievementType, string>();
            foreach (var rw in _rewards) _syncedRewardSignatures[rw.type] = Signature(rw);

            SaveSyncBaseline();
        }
        
        private bool CheckSuperLegendCollection()
        {
            bool hasTank      = FishTankManager.Instance != null &&
                                FishTankManager.Instance.GetFishTanks().Any(t => t.rarity == "super_legend");
            bool hasFish      = FishManager.Instance != null &&
                                FishManager.Instance.GetFishes().Any(f => f.rarity == "super_legend");
            bool hasLandscape = LandscapeManager.Instance != null &&
                                LandscapeManager.Instance.GetLandscapes().Any(l => l.rarity == "super_legend");

            return hasTank && hasFish && hasLandscape &&
                   SetRewardInternal(AchievementType.UltimateCurator, 1);
        }

        // The per-mode mastery rewards that must all reach ZenHarmonyThreshold for ZenHarmony to unlock.
        private static readonly AchievementType[] ZenHarmonySources =
        {
            AchievementType.FocusChampion,
            AchievementType.RelaxGuru,
            AchievementType.CalmTitan,
            AchievementType.WalkGuru,
            AchievementType.SleepAngel,
            AchievementType.AutoplayTitan,
            AchievementType.ManualEngineer,
            AchievementType.SportChampion,
        };

        // Fixed count every per-mode mastery reward must reach for ZenHarmony to unlock.
        private const int ZenHarmonyThreshold = 50;

        // ZenHarmony is a one-time meta-reward: it unlocks (count → 1) once every per-mode mastery
        // reward above has reached a count of ZenHarmonyThreshold. Uses SetRewardInternal, so it
        // can't be lowered once unlocked. Returns true if it changed.
        private bool CheckZenHarmony()
        {
            foreach (var type in ZenHarmonySources)
                if (GetRewardCount(type) < ZenHarmonyThreshold) return false;

            return SetRewardInternal(AchievementType.ZenHarmony, 1);
        }

        // ── Public API ────────────────────────────────────────────────────────

        public List<PersonalBestData> GetPersonalBestData() =>
            _personalBests.FindAll(pb => pb.maxCount > 0);

        /// <summary>
        /// All-time record (maxCount) stored for a personal-best type, or 0 if there's no entry.
        /// Used by StreakManager to detect a streak "recovery" — the live streak climbing back up to
        /// a previous best on a later run (see StreakRecover).
        /// </summary>
        public int GetPersonalBestMaxCount(AchievementType type) =>
            _personalBests.Find(pb => pb.type == type)?.maxCount ?? 0;
        
        /// <summary>Current stored count for a reward type, or 0 if there's no entry.</summary>
        public int GetRewardCount(AchievementType type) =>
            _rewards.Find(r => r.type == type)?.count ?? 0;

        // Ordered for display: newly-reached (isNew) first, then unlocked, then still-locked;
        // within the same group, higher count first.
        public List<RewardData> GetRewardData() =>
            _rewards
                .OrderByDescending(r => r.isNew)
                .ThenByDescending(r => IsRewardUnlocked(r))
                .ThenByDescending(r => r.count)
                .ToList();

        /// <summary>
        /// True when at least one reward is currently claimable: its count has reached the threshold
        /// for its active tier (conditions[progress]) and it has not been claimed yet. Mirrors the
        /// claim-button visibility check in AchievementInfo.RefreshInfo. Drives the Home "unclaimed
        /// reward" red dot.
        /// </summary>
        public bool HasClaimableReward()
        {
            foreach (var rw in _rewards)
            {
                if (rw.isClaimed) continue;
                var conditions = config?.GetReward(rw.type)?.dataEntry?.conditions;
                if (conditions == null || rw.progress < 0 || rw.progress >= conditions.Length) continue;
                var cond = conditions[rw.progress];
                if (cond != null && rw.count >= cond.condition) return true;
            }
            return false;
        }

        // A reward is unlocked once its count reaches its first condition threshold (or it has no
        // conditions); still-locked while below it. Mirrors the cell's locked check in AchievementItemCell.
        private bool IsRewardUnlocked(RewardData data)
        {
            var conditions = config?.GetReward(data.type)?.dataEntry?.conditions;
            var firstCondition = conditions != null && conditions.Length > 0 ? conditions[0] : null;
            return firstCondition == null || data.count >= firstCondition.condition;
        }
        
        /// <summary>
        /// Add <paramref name="delta"/> (default 1) to today's
        /// <see cref="PersonalBestData.count"/> and refresh the all-time record. Primary path for the
        /// per-day types (meditations, sessions, fusions, playtime, star cores, high-rarity items).
        /// Saves + pushes if changed.
        /// </summary>
        public void UpdatePersonalBest(AchievementType type, int delta = 1)
        {
            if (UpdatePersonalBestInternal(type, delta))
            {
                Save();
                PushToServer();
            }
        }

        /// <summary>
        /// Set the personal best's count to an absolute <paramref name="value"/> (never lowers it),
        /// refreshing the all-time record (maxCount/date/isNew) when it's a new high. Use for records
        /// sourced from an absolute progression (streak, spirit level, star-core balance, playtime
        /// hours, collection size). Saves + pushes if changed.
        /// </summary>
        public void SetPersonalBest(AchievementType type, int value)
        {
            if (SetPersonalBestInternal(type, value))
            {
                Save();
                PushToServer();
            }
        }

        /// <summary>
        /// Update a per-day personal record (StarCoreRecordDay / MeditationRecordDay /
        /// PlaytimeRecordDay). <see cref="PersonalBestData.lastCountDate"/> is the UTC day today's
        /// running <c>count</c> belongs to; <c>maxCount</c> is the all-time best single-day value the
        /// UI shows, and <c>date</c> is the day that best was set.
        /// <list type="bullet">
        /// <item>Today's run is "in progress" when EITHER <c>lastCountDate</c> (the running-count day)
        /// OR <c>date</c> (the day the record was set) is today → keep accumulating <c>count</c>.</item>
        /// <item>Only a genuinely new day (neither is today) restarts <c>count</c> from 0.</item>
        /// <item><c>lastCountDate</c> is always stamped to today; whenever <c>count</c> beats
        /// <c>maxCount</c> the record is raised and <c>date</c> stamped with today.</item>
        /// </list>
        /// Every change to <c>count</c>/<c>lastCountDate</c> is saved AND pushed so today's running
        /// progress is preserved server-side (survives app kill / device switch). <c>maxCount</c> only
        /// ever rises, so pushing a below-record daily count never lowers the stored record.
        /// <paramref name="absolute"/> = false adds <paramref name="value"/> (star cores / sessions);
        /// true sets the count to the max of itself and value (the playtime hour total).
        /// </summary>
        public void UpdatePerDayRecord(AchievementType type, int value, bool absolute = false)
        {
            var entry = _personalBests.Find(e => e.type == type);
            if (entry == null) return;

            // Two forms of "today": UTC "yyyy-MM-dd" for lastCountDate (mirrors RewardData and matches
            // DailyManager's UTC rollover), and the "MMM d, yyyy" display form for the record date.
            string todayKey     = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string todayDisplay = DateTime.UtcNow.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

            // Same day (don't reset) when the running-count day OR the record day is today — so a record
            // set today keeps accumulating even if lastCountDate wasn't synced back yet.
            bool sameDay = entry.lastCountDate == todayKey || entry.date == todayDisplay;

            bool changed = false;
            if (!sameDay && entry.count != 0)          { entry.count = 0;               changed = true; }
            if (entry.lastCountDate != todayKey)       { entry.lastCountDate = todayKey; changed = true; }

            int newCount = absolute ? Mathf.Max(entry.count, value) : entry.count + Mathf.Max(0, value);
            if (newCount != entry.count)               { entry.count = newCount;         changed = true; }

            if (entry.count > entry.maxCount)
            {
                // New all-time best → raise the record and stamp the record date (display format
                // matching every other personal-best date, e.g. "Sep 29, 2026").
                entry.maxCount = entry.count;
                entry.date     = todayDisplay;
                entry.isNew    = true;
                changed        = true;
            }

            if (!changed) return; // nothing to persist

            // Persist + push today's progress (count + lastCountDate, plus maxCount/date on a new best).
            Save();
            PushToServer();
        }

        /// <summary>
        /// Record the user's lifetime/overall leaderboard rank (HighestRankRecord). Ranks count
        /// down — a smaller number is a higher rank — so this only ever accepts a strictly better
        /// (smaller, positive) rank than the one already stored, never a worse one. Fed from the
        /// leaderboard's lifetime data on each load. Device-only — saves locally if it improved, but is
        /// never pushed to the server (see LocalOnlyPersonalBestTypes).
        /// </summary>
        public void UpdateHighestOverallRank(int rank)
        {
            if (SetHighestOverallRankInternal(rank))
                Save(); // local-only record — no PushToServer()
        }

        private bool SetHighestOverallRankInternal(int rank)
        {
            if (rank <= 0) return false; // unranked / not loaded yet
            var entry = _personalBests.Find(pb => pb.type == AchievementType.HighestRankRecord);
            if (entry == null) return false;
            // maxCount == 0 means no record yet; otherwise only a strictly better (smaller) rank wins.
            if (entry.maxCount != 0 && rank >= entry.maxCount) return false;
            entry.count    = rank;
            entry.maxCount = rank;
            entry.date     = DateTime.Now.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
            entry.isNew    = true;
            return true;
        }

        /// <summary>
        /// Record the user's this-season leaderboard standing (SeasonRankRecord). Standing is
        /// compared by tier first (Bronze &lt; Silver &lt; Gold &lt; … &lt; Mega), then by rank within
        /// the tier where a smaller number is higher. Only a strictly better standing than the one
        /// stored is accepted, never a worse one. <paramref name="league"/> is the League tier ordinal
        /// (see Spiro.Leaderboard.League). Fed from the leaderboard's season data on each load.
        /// Device-only — saves locally if it improved, but is never pushed to the server (see
        /// LocalOnlyPersonalBestTypes).
        /// </summary>
        public void UpdateHighestSeasonRank(int league, int rank)
        {
            if (SetHighestSeasonRankInternal(league, rank))
                Save(); // local-only record — no PushToServer()
        }

        private bool SetHighestSeasonRankInternal(int league, int rank)
        {
            if (rank <= 0) return false; // unranked / not loaded yet
            var entry = _personalBests.Find(pb => pb.type == AchievementType.SeasonRankRecord);
            if (entry == null) return false;

            bool better = entry.maxCount == 0                                  // no record yet
                          || league > entry.league                            // a higher tier always wins
                          || (league == entry.league && rank < entry.maxCount); // same tier, better rank
            if (!better) return false;

            entry.league   = league;
            entry.count    = rank;
            entry.maxCount = rank;
            entry.date     = DateTime.Now.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
            entry.isNew    = true;
            return true;
        }

        /// <summary>
        /// Add <paramref name="delta"/> (default 1) to the reward's current count. Use for
        /// count-up achievements that increment once per event (per-mode sessions, fusions,
        /// quality meditations, etc.). Saves + pushes if changed.
        /// </summary>
        public void UpdateReward(AchievementType type, int delta = 1)
        {
            bool dirty = UpdateRewardInternal(type, delta);

            // Completing a per-mode mastery reward can complete the ZenHarmony meta-reward.
            dirty |= CheckZenHarmony();

            if (dirty)
            {
                Save();
                PushToServer();
            }
        }

        /// <summary>
        /// Increment a reward's count by 1 <b>at most once per local calendar day</b>. Used for rewards
        /// that count DAYS rather than sessions (<see cref="AchievementType.EarlyBird"/> /
        /// <see cref="AchievementType.NightOwl"/>): a second qualifying session on the same day no-ops.
        ///
        /// <para>The "already counted today" marker is <see cref="RewardData.lastCountDate"/>, which is
        /// persisted and server-synced — so the gate holds even when the user logs out and into other
        /// accounts on the same day (a device-local marker would be overwritten by the account's server
        /// pull, or wrongly shared across accounts). The <b>local</b> date is used to match the local
        /// time-of-day windows these rewards key off.</para>
        /// </summary>
        public void UpdateRewardOncePerDay(AchievementType type)
        {
            var entry = _rewards.Find(r => r.type == type);
            if (entry == null) return;

            string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (entry.lastCountDate == today) return; // already counted for this account today

            entry.lastCountDate = today;
            // Stamp-then-count: always dirty (lastCountDate changed) even if the count itself is capped,
            // so the marker still reaches the server. CheckZenHarmony() for parity with UpdateReward.
            UpdateRewardInternal(type, 1);
            CheckZenHarmony();
            Save();
            PushToServer();
        }

        /// <summary>
        /// Set the reward's count to an absolute <paramref name="value"/> (never lowers it).
        /// Use for achievements sourced from an absolute progression/collection size (levels,
        /// star cores, collection counts, streaks) or one-time unlock flags. Saves + pushes if changed.
        /// </summary>
        public void SetReward(AchievementType type, int value)
        {
            if (SetRewardInternal(type, value))
            {
                Save();
                PushToServer();
            }
        }

        public void RefreshSuperLegendCollection()
        {
            if (CheckSuperLegendCollection()) Save();
        }

        /// <summary>
        /// Re-derive the source-backed rewards (star core, spirit level, streak, collection sizes,
        /// playtime, super-legend + ZenHarmony checks) from their live singletons, then save + push
        /// if anything changed. Must be called at boot AFTER the inventory (FishTank/Fish/Landscape)
        /// and meditation (Streak) managers exist: <see cref="InitAsync"/> runs
        /// <see cref="UpdateRewardsInternal"/> while those managers are still null (they're created
        /// after AchievementManager in the boot order), so StreakGuru and the three collection rewards
        /// can't be derived there. Without this second pass, a reset/re-seeded reward list can never
        /// recover those rewards at boot (they'd stay 0 until an unrelated gameplay event or a server
        /// restore). Values only ever rise (SetRewardInternal is set-if-greater), so this can't lower
        /// a genuine reward. Mirrors StreakManager.InitAsync re-running UpdatePersonalBestsInternal.
        /// </summary>
        public void RefreshDerivedRewards()
        {
            if (UpdateRewardsInternal())
            {
                Save();
                PushToServer();
            }
        }
        
        public void ResetState()
        {
            // Drop any push still waiting in the debounce window — it belongs to the account being
            // signed out and would otherwise fire against the next user's session.
            _pushCts?.Cancel();
            _pushQueued = false;

            _personalBests.Clear();
            _rewards.Clear();
            // Drop the delta baseline too, so the next account/guest data starts a clean sync
            // (achievement.sav is wiped by SaveManager.DeleteAll on logout, so no disk write here).
            _syncedPbSignatures.Clear();
            _syncedRewardSignatures.Clear();
            // Clean slate: the next login re-establishes push-eligibility through its own path
            // (guest SeedDefaults / account EnsureSeededAndPush after restore).
            _pushSuppressedUntilReconcile = false;
        }
        
        public void ResetDailyCount()
        {
            bool dirty = false;

            // Zero the per-day records so they count up again from the start of the new day.
            // maxCount/date/isNew are left intact so the best single-day figure survives.
            AchievementType[] dailyTypes =
            {
                AchievementType.MeditationRecordDay,
                AchievementType.StarCoreRecordDay,
                AchievementType.PlaytimeRecordDay,
            };
            foreach (var type in dailyTypes)
            {
                var pb = _personalBests.Find(e => e.type == type);
                if (pb != null && pb.count != 0)
                {
                    pb.count = 0;
                    dirty = true;
                }
            }

            if (dirty)
            {
                Save();
                PushToServer();
                LogManager.Log("[AchievementManager] New day – per-day personal best counts reset.");
            }
        }
        
        /// <summary>
        /// Clears and re-seeds default achievement entries for a fresh guest session.
        /// Needed because this manager is DontDestroyOnLoad — Awake()/Load() (which seed
        /// defaults) only run once at app start. After sign-out (ResetState + DeleteAll)
        /// the lists are empty and, unlike the account path (ApplyServerData), guest login
        /// has no server data to restore from, so defaults must be re-created here.
        /// </summary>
        public void SeedDefaults()
        {
            _personalBests.Clear();
            _rewards.Clear();
            // Empty baseline → the freshly seeded defaults are treated as a full delta on the first
            // push (guest has no server data to reconcile against).
            _syncedPbSignatures.Clear();
            _syncedRewardSignatures.Clear();
            SeedPersonalBestDefaults();
            SeedRewardDefaults();
            // Intentional (re)establish for a guest — this seed is authoritative and is meant to be
            // pushed to create the guest's server record, so re-enable pushing (unlike a boot
            // seed-from-empty, which stays suppressed until reconciled).
            _pushSuppressedUntilReconcile = false;
        }

        /// <summary>
        /// Guest-login seed: re-seed the default achievement entries, re-derive the singleton-backed
        /// records (SuperLevel, LongestStreak, …) from the now-reset singletons, then push the freshly
        /// seeded dataset to the server **once** so the new guest's achievement data is stored
        /// server-side. Unlike the account path (which restores via ApplyServerData), a guest has no
        /// server data yet, so this establishes it. SeedDefaults cleared the sync baseline, so the push
        /// sends every entry as a single full delta. Fire-and-forget: the push's MakeSureAuthenticate
        /// lazily awaits guest registration first (sharing the in-flight Register call), so no data is
        /// lost if registration hasn't completed yet.
        /// </summary>
        public void SeedDefaultsAndPush()
        {
            SeedDefaults();
            UpdatePersonalBestsInternal();
            Save();
            PushToServer();
        }

        // ── Server sync ───────────────────────────────────────────────────────

        /// <summary>
        /// Fire-and-forget entry point kept for all existing call sites. Debounced: each call cancels
        /// the pending push and restarts the window, so a burst of mutations (guest seed, first-gift
        /// grants, boot sync) collapses into **one** request instead of one per mutated entry. Pushes
        /// only the delta (entries whose signature differs from the last successful push); see
        /// PushDeltaAsync.
        /// </summary>
        public void PushToServer()
        {
            _pushCts?.Cancel();
            _pushCts = new CancellationTokenSource();
            DebouncedPushAsync(_pushCts.Token).Forget();
        }

        private async UniTaskVoid DebouncedPushAsync(CancellationToken token)
        {
            try
            {
                await UniTask.Delay(PushDebounceMs, cancellationToken: token);
                await PushDeltaAsync();
            }
            catch (OperationCanceledException)
            {
                // Benign: superseded by a newer PushToServer() call inside the debounce window (or
                // cancelled by ResetState on logout). Not an error — no bug report.
            }
        }

        /// <summary>
        /// Push only the personal-best / reward entries that are new or changed since the last
        /// successful push (diffed against the persisted signature baseline), skipping the network
        /// call entirely when nothing changed. The server must upsert each entry by its Type key
        /// (partial arrays, not a full replace) — see _Project/Plan/delta_sync_server.md.
        /// Achievement entries are a fixed, ever-growing enum set that is never deleted, so there
        /// are no tombstones (unlike the inventory managers).
        /// Single-flight: only one push runs at a time — a concurrent request is coalesced into one
        /// re-run after the current push commits its baseline (see _pushQueued), so overlapping
        /// pushes can never re-send the same delta.
        /// </summary>
        private async Task PushDeltaAsync()
        {
            if (ServerApiCall.Instance == null) return;

            // Guard: the local set was seeded from an empty save this session and hasn't been
            // reconciled/established with the server yet. Pushing now (against an empty baseline,
            // it would send every entry) could overwrite a populated server record with defaults —
            // normal boot never pulls, so this is the only thing standing between a lost local save
            // and a server wipe. The reconcile/establish paths clear the flag before their own push.
            if (_pushSuppressedUntilReconcile)
            {
                LogManager.Log("[AchievementManager] Push suppressed – data seeded from an empty local save; awaiting server reconcile/seed before pushing (protects server data).");
                return;
            }

            if (_pushInFlight)
            {
                _pushQueued = true; // re-run once the in-flight push has committed its signatures
                return;
            }

            _pushInFlight = true;
            try
            {
                do
                {
                    _pushQueued = false;
                    await PushDeltaOnceAsync();
                } while (_pushQueued);
            }
            finally
            {
                _pushInFlight = false;
            }
        }

        // One delta round-trip: build the payload from the current baseline, send it, and commit the
        // sent signatures on success. Always called through PushDeltaAsync's single-flight gate.
        private async Task PushDeltaOnceAsync()
        {
            var pbEntries = new List<ServerAchievementEntry>();
            var sentPbSigs = new Dictionary<AchievementType, string>();
            foreach (var pb in _personalBests)
            {
                if (LocalOnlyPersonalBestTypes.Contains(pb.type)) continue; // device-only, never synced
                var sig = Signature(pb);
                if (_syncedPbSignatures.TryGetValue(pb.type, out var baseSig) && baseSig == sig)
                    continue; // unchanged since last successful push
                pbEntries.Add(new ServerAchievementEntry
                {
                    Type = pb.type.ToString(),
                    Count = pb.count,
                    MaxCount = pb.maxCount,
                    Date = pb.date,
                    IsNew = pb.isNew,
                    LastCountDate = pb.lastCountDate,
                });
                sentPbSigs[pb.type] = sig;
            }

            var rwEntries = new List<ServerAchievementEntry>();
            var sentRwSigs = new Dictionary<AchievementType, string>();
            foreach (var rw in _rewards)
            {
                var sig = Signature(rw);
                if (_syncedRewardSignatures.TryGetValue(rw.type, out var baseSig) && baseSig == sig)
                    continue; // unchanged since last successful push
                rwEntries.Add(new ServerAchievementEntry
                {
                    Type = rw.type.ToString(),
                    Count = rw.count,
                    Date = rw.date,
                    IsNew = rw.isNew,
                    Progress = rw.progress,
                    IsClaimed = rw.isClaimed,
                    LastCountDate = rw.lastCountDate,
                });
                sentRwSigs[rw.type] = sig;
            }

            if (pbEntries.Count == 0 && rwEntries.Count == 0)
                return; // nothing new/changed since last successful sync

            var payload = new ServerAchievementData { PersonalBests = pbEntries, Rewards = rwEntries };
            var resp = await ServerApiCall.Instance.Push<bool>("push_achievement", payload);
            if (resp.Success)
            {
                // Commit the sent signatures to the baseline only on success, so a failed push is
                // retried (as the same delta) on the next Save()/PushToServer.
                foreach (var kv in sentPbSigs) _syncedPbSignatures[kv.Key] = kv.Value;
                foreach (var kv in sentRwSigs) _syncedRewardSignatures[kv.Key] = kv.Value;
                SaveSyncBaseline();
                _hasPendingPush = false;
                LogManager.Log($"[AchievementManager] Pushed delta – personalBests={pbEntries.Count} rewards={rwEntries.Count}");
            }
            else
            {
                _hasPendingPush = true;
                LogManager.LogWarning($"[AchievementManager] Push achievement failed: {resp.Error?.Message}");
            }
        }

        // Returns (success, hadData): success is true only when the pull succeeded and was applied
        // (callers gate the seed+push on it so a failed pull never overwrites an existing account with
        // stale/default local lists); hadData is true when the server actually returned achievement
        // entries — false means a brand-new account with an empty server record.
        public async Task<(bool success, bool hadData)> PullFromServerAsync()
        {
            if (ServerApiCall.Instance == null) return (false, false);
            var resp = await ServerApiCall.Instance.Pull<ServerAchievementData>("user_achievement");
            if (!resp.Success)
            {
                LogManager.LogWarning($"[AchievementManager] PullFromServer failed: {resp.Error?.Message}");
                return (false, false);
            }
            bool hadData = HasAnyEntries(resp.Data);
            ApplyServerData(resp.Data);

            // Reconcile the just-merged server data against the CURRENT config thresholds, so an
            // account whose data was last written by an OLD build (e.g. restored on a fresh device, or
            // switched into on this one) is clawed back the same way the boot pass handles local data.
            // Idempotent + pushes only when it actually changed something (delta vs the baseline
            // ApplyServerData just rebuilt), so an already-consistent account makes no extra call.
            ReconcileRewardConditions();

            // Right after pulling the achievement data, refresh the friend-count-driven CommunityBuilder
            // reward from the server (same as opening the own profile does). Awaited so a brand-new
            // account's EnsureSeededAndPush that follows includes the updated reward in its push.
            await UpdateCommunityBuilderFromServerAsync();
            await UpdateOceanResonanceFromServerAsync();
            return (true, hadData);
        }

        /// <summary>
        /// Fetch the current user's friend total (POST /api/community/friend_count, all_friend = true)
        /// and feed it into the <see cref="AchievementType.CommunityBuilder"/> reward through the same
        /// set-if-greater path every other derived reward uses (<see cref="SetRewardInternal"/>): when
        /// the friend count exceeds the stored count it raises count + stamps date/isNew on reaching a
        /// tier, saves, and pushes; an equal-or-lower count no-ops. Returns true when the reward changed.
        /// Called after an achievement-data pull (<see cref="PullFromServerAsync"/>) and when the current
        /// user opens their own profile (PopupProfile). A failed / unavailable call leaves the reward
        /// untouched (only logged).
        /// </summary>
        public async Task<bool> UpdateCommunityBuilderFromServerAsync()
        {
            if (ServerApiCall.Instance == null) return false;

            var resp = await ServerApiCall.Instance.GetFriendCount(allFriend: true);
            if (!resp.Success || resp.Data == null)
            {
                LogManager.LogWarning($"[AchievementManager] GetFriendCount failed: {resp.Error?.Message}");
                return false;
            }

            bool changed = SetRewardInternal(AchievementType.CommunityBuilder, Mathf.Max(0, resp.Data.FriendCount));
            if (changed)
            {
                Save();
                PushToServer();
                LogManager.Log($"[AchievementManager] CommunityBuilder raised to friend_count={resp.Data.FriendCount}.");
            }
            return changed;
        }

        /// <summary>
        /// Fetch the current user's like total (POST /api/community/like_count, all_like = true)
        /// and feed it into the <see cref="AchievementType.OceanResonance"/> reward through the same
        /// set-if-greater path every other derived reward uses (<see cref="SetRewardInternal"/>): when
        /// the like count exceeds the stored count it raises count + stamps date/isNew on reaching a
        /// tier, saves, and pushes; an equal-or-lower count no-ops. Returns true when the reward changed.
        /// Called after an achievement-data pull (<see cref="PullFromServerAsync"/>) and when the current
        /// user opens their own profile (PopupProfile). A failed / unavailable call leaves the reward
        /// untouched (only logged).
        /// </summary>
        public async Task<bool> UpdateOceanResonanceFromServerAsync()
        {
            if (ServerApiCall.Instance == null) return false;

            var resp = await ServerApiCall.Instance.GetLikeCount(allLike: true);
            if (!resp.Success || resp.Data == null)
            {
                LogManager.LogWarning($"[AchievementManager] GetLikeCount failed: {resp.Error?.Message}");
                return false;
            }

            bool changed = SetRewardInternal(AchievementType.OceanResonance, Mathf.Max(0, resp.Data.LikeCount));
            if (changed)
            {
                Save();
                PushToServer();
                LogManager.Log($"[AchievementManager] OceanResonance raised to like_count={resp.Data.LikeCount}.");
            }
            return changed;
        }

        private static bool HasAnyEntries(ServerAchievementData data) =>
            data != null &&
            ((data.PersonalBests != null && data.PersonalBests.Count > 0) ||
             (data.Rewards       != null && data.Rewards.Count       > 0));

        /// <summary>
        /// Boot self-heal for a lost/reset local save. Normal boot never pulls achievements — it only
        /// pushes — so a device whose achievement.sav was lost would (once <see cref="PushToServer"/>
        /// is re-enabled on a later launch) push its defaulted set over a populated server record.
        /// This runs the same pull+reconcile the login restore does, but **only** when this session
        /// seeded from an empty save (<c>_pushSuppressedUntilReconcile</c>). It must be called from a
        /// login-confirmed point in boot (<see cref="LoadingSceneManager"/>): by then every other
        /// path that seeds from empty — a fresh guest (<see cref="SeedDefaults"/>) or an account
        /// login restore (<see cref="ApplyServerData"/>/<see cref="EnsureSeededAndPush"/>) — has
        /// already cleared the flag, so a flag still set here means precisely the "returning
        /// signed-in user, lost local data, no re-login this launch" case. A successful pull merges
        /// the authoritative server data (clearing the suppression); a failed pull leaves it set so
        /// pushes stay suppressed and it retries next launch — never pushing defaults over server data.
        /// </summary>
        public async Task ReconcileFromServerIfSeededEmptyAsync()
        {
            if (!_pushSuppressedUntilReconcile) return; // loaded normally — nothing to heal

            LogManager.Log("[AchievementManager] Local data was seeded from an empty save — pulling from server to reconcile before any push.");
            var (pulled, hadData) = await PullFromServerAsync();
            if (pulled)
                EnsureSeededAndPush(forceFullPush: !hadData);
        }

        // ── FoundingFlow one-time check ───────────────────────────────────────

        // PlayerPrefs flag (default false) that latches true once the server has confirmed this
        // account as a founding user and the FoundingFlow reward has been granted, so the check
        // never runs again after a positive result.
        private const string CheckFoundingFlowPrefKey = "checkFoundingFlow";

        /// <summary>
        /// One-time check for the FoundingFlow reward (called at startup from
        /// LoadingSceneManager.LoadTabBarAndNavigateAsync, after the first online session). Runs only
        /// when the "checkFoundingFlow" flag is still false AND the FoundingFlow reward hasn't been
        /// granted locally (count == 0).
        /// <para>
        /// Guests (no linked Google/Apple account) can't qualify — they just latch the flag and
        /// return. For linked accounts it asks the server; a <c>true</c> response grants the reward
        /// (SetReward also pushes it). Once the flag is latched the check runs exactly once; only a
        /// failed server call leaves it unlatched so a later launch retries.
        /// </para>
        /// </summary>
        public async Task CheckFoundingFlowAsync()
        {
            if (PlayerPrefs.GetInt(CheckFoundingFlowPrefKey, 0) == 1) return;
            if (GetRewardCount(AchievementType.FoundingFlow) != 0) return;

            var user = UserService.Instance;
            bool isLinked = user != null && (user.IsGoogleLinked() || user.IsAppleLinked());
            if (!isLinked)
            {
                // Not a linked account — can't qualify. Latch the flag so this runs only once, after
                // the first time the user is online, and never repeats.
                LatchFoundingFlowChecked();
                return;
            }

            if (ServerApiCall.Instance == null) return;

            var resp = await ServerApiCall.Instance.Pull<bool>("user_checkFoundingFlow");
            if (!resp.Success)
            {
                // Failed call — leave the flag unlatched so a later launch retries.
                LogManager.LogWarning($"[AchievementManager] CheckFoundingFlow failed: {resp.Error?.Message}");
                return;
            }

            // Grant the reward only when the server confirms a founding account (SetReward saves +
            // pushes to the server).
            if (resp.Data)
            {
                SetReward(AchievementType.FoundingFlow, 1);
                LogManager.Log("[AchievementManager] FoundingFlow granted via server check.");
            }

            // Latch the flag on any successful response (true or false) so this runs exactly once.
            LatchFoundingFlowChecked();
        }

        private static void LatchFoundingFlowChecked()
        {
            PlayerPrefs.SetInt(CheckFoundingFlowPrefKey, 1);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// Account-login store: after a successful restore (PullFromServerAsync → ApplyServerData),
        /// make sure every default entry exists (backfill any type the server didn't provide), then
        /// push **once**. Two cases:
        /// <list type="bullet">
        /// <item><paramref name="forceFullPush"/> = true (brand-new account, empty server record):
        /// ApplyServerData re-baselined the local defaults, so the baseline is cleared to force the
        /// full seeded set to be stored server-side as one delta.</item>
        /// <item><paramref name="forceFullPush"/> = false (existing account): the baseline already
        /// matches the merged server data, so this is a normal delta push — it sends only the
        /// newly-backfilled types, or makes no network call at all when nothing was missing.</item>
        /// </list>
        /// Call only after a successful pull (see PullFromServerAsync's return value).
        /// </summary>
        public void EnsureSeededAndPush(bool forceFullPush)
        {
            // Called only after a successful pull (see PullFromServerAsync). This is the account's
            // authoritative establish/reconcile step, so re-enable pushing even when the server
            // returned nothing (ApplyServerData early-returns on null data and can't clear it there):
            // forceFullPush stores the seeded set for a brand-new account.
            _pushSuppressedUntilReconcile = false;
            BackfillMissingPersonalBests();
            BackfillMissingRewards();
            // Re-derive the singleton-backed records (ZenRecord=level, StarCoreRecord=balance,
            // collection counts, …) from the live sources the other LoadXAsync calls just applied,
            // so a backfilled count=0 placeholder reflects current state instead of staying 0 until
            // the next boot. Set-if-greater, so this can never lower a legitimate server value.
            UpdatePersonalBestsInternal();
            UpdateRewardsInternal();
            if (forceFullPush)
            {
                _syncedPbSignatures.Clear();
                _syncedRewardSignatures.Clear();
            }
            Save();
            PushToServer();
        }

        /// <summary>
        /// Merge server achievement data into the local lists by upserting each entry by its type
        /// (symmetric with the delta push): an existing entry is updated in place, an unknown one is
        /// added. Types the server didn't send are left untouched — so a partial/delta pull won't
        /// wipe local entries (and any locally-seeded default survives). Then re-baselines the merged
        /// state so it isn't immediately re-pushed, and saves.
        /// </summary>
        public void ApplyServerData(ServerAchievementData data)
        {
            if (data == null) return;

            if (data.PersonalBests != null)
            {
                foreach (var entry in data.PersonalBests)
                {
                    if (!Enum.TryParse<AchievementType>(entry.Type, out var t)) continue;
                    if (LocalOnlyPersonalBestTypes.Contains(t)) continue; // device-only, keep local value
                    var pb = _personalBests.Find(e => e.type == t);
                    if (pb == null)
                    {
                        pb = new PersonalBestData { type = t };
                        _personalBests.Add(pb);
                    }
                    pb.count         = entry.Count;
                    pb.maxCount      = entry.MaxCount;
                    pb.date          = entry.Date;
                    pb.isNew         = entry.IsNew;
                    pb.lastCountDate = entry.LastCountDate;
                }
            }

            if (data.Rewards != null)
            {
                foreach (var entry in data.Rewards)
                {
                    if (!Enum.TryParse<AchievementType>(entry.Type, out var t)) continue;
                    var rw = _rewards.Find(e => e.type == t);
                    if (rw == null)
                    {
                        rw = new RewardData { type = t };
                        _rewards.Add(rw);
                    }
                    rw.count         = entry.Count;
                    rw.date          = entry.Date;
                    rw.isNew         = entry.IsNew;
                    rw.progress      = entry.Progress;
                    rw.isClaimed     = entry.IsClaimed;
                    rw.lastCountDate = entry.LastCountDate;
                }
            }

            // Baseline the merged data so it isn't immediately re-pushed as a delta.
            RebuildSyncBaseline();
            // Data is now reconciled with the server — safe to push again (a boot seed-from-empty
            // no longer risks overwriting the server, since the authoritative set is merged in).
            _pushSuppressedUntilReconcile = false;
            Save();
            LogManager.Log($"[AchievementManager] ApplyServerData (merge) – personalBests={_personalBests.Count} rewards={_rewards.Count}");
        }

        // ── Reward condition reconcile (config threshold increase) ──────────────

        /// <summary>
        /// Reconcile every reward's progression state against the CURRENT <see cref="AchievementConfig"/>
        /// condition thresholds, then save + push the delta if anything changed. Call after a server
        /// fetch (see <see cref="PullFromServerAsync"/>); the boot pass folds
        /// <see cref="ReconcileRewardConditionsInternal"/> into <see cref="InitAsync"/>'s own save/push.
        /// Idempotent: once a reward is consistent it's left untouched, so this makes no network call on
        /// an already-reconciled account.
        /// </summary>
        public void ReconcileRewardConditions()
        {
            if (ReconcileRewardConditionsInternal())
            {
                Save();
                PushToServer();
                LogManager.Log("[AchievementManager] Reward condition reconcile applied changes – pushing delta.");
            }
        }

        /// <summary>
        /// Clamp each reward's progression (<see cref="RewardData.progress"/> / <see
        /// cref="RewardData.isClaimed"/> / <see cref="RewardData.date"/> / <see cref="RewardData.isNew"/>)
        /// so it is consistent with the reward's stored <see cref="RewardData.count"/> under the CURRENT
        /// config thresholds. Needed because a build can RAISE a reward's conditions (e.g. 1/5/10 →
        /// 10/50/100): a user whose count sat above the OLD thresholds would otherwise stay "unlocked /
        /// claimed / dated" for tiers their count no longer reaches.
        /// <para>
        /// Rules (per reward): count the tiers the stored <c>count</c> now reaches (<c>reachedTiers</c>),
        /// and the tiers already claimed (<c>progress</c>, bumped to the full length when
        /// <c>isClaimed</c>). The claimed-tier count is clamped DOWN to <c>reachedTiers</c> — never
        /// raised (we never auto-claim, since claiming grants items) — and converted back to
        /// progress/isClaimed. When the count no longer reaches even the first tier the reward re-locks
        /// (<c>date</c>/<c>isNew</c> cleared; the UI then hides the mascot and shows the locked frame).
        /// The "new" badge (<c>isNew</c>) is also cleared whenever the count no longer reaches the current
        /// (clamped) progress tier, even if earlier tiers are still reached — a stale badge from a build
        /// that raised that tier's threshold.
        /// The raw <c>count</c> is never modified, and a reward whose conditions were unchanged or made
        /// EASIER is left exactly as-is. By construction the clamped current tier always has
        /// <c>count &lt; its threshold</c>, so no reward is left immediately claimable (no accidental
        /// re-grant). Returns true if any entry changed.
        /// </para>
        /// </summary>
        private bool ReconcileRewardConditionsInternal()
        {
            if (config == null) return false;
            bool changed = false;
            foreach (var rw in _rewards)
                changed |= ReconcileRewardCondition(rw);
            return changed;
        }

        private bool ReconcileRewardCondition(RewardData rw)
        {
            var conditions = config.GetReward(rw.type)?.dataEntry?.conditions;
            if (conditions == null || conditions.Length == 0) return false;

            int length = conditions.Length;

            // Tiers the stored count reaches under the current thresholds (conditions are ascending).
            // A null/zero-threshold slot counts as reached so a malformed config can't lock a reward.
            int reachedTiers = 0;
            for (int i = 0; i < length; i++)
            {
                var c = conditions[i];
                if (c != null && rw.count < c.condition) break;
                reachedTiers++;
            }

            // Tiers already claimed: progress is the next-to-claim index, implicitly the full length
            // once the final tier was claimed (isClaimed).
            int claimedTiers = rw.isClaimed ? length : Mathf.Clamp(rw.progress, 0, length);

            // Clamp claimed tiers DOWN to what the count now reaches — never raise (no auto-claim).
            int newClaimedTiers = Mathf.Min(claimedTiers, reachedTiers);

            int  newProgress;
            bool newIsClaimed;
            if (newClaimedTiers >= length)
            {
                // Still fully claimed (count reaches every tier and it was already complete).
                newProgress  = length - 1;
                newIsClaimed = true;
            }
            else
            {
                newProgress  = newClaimedTiers;
                newIsClaimed = false;
            }

            // Below the first tier → fully re-locked: clear the date and the "new" badge so the cell
            // renders as locked (count is left intact so the user keeps their progress toward the tier).
            // Unlocked (reachedTiers > 0) but with a missing unlock date (e.g. legacy/partial server
            // data) → fall back to today so the cell still shows a date instead of a blank. Same
            // date format as SetRewardInternal.
            bool locked = reachedTiers == 0;
            string newDate = locked
                ? ""
                : (string.IsNullOrEmpty(rw.date)
                    ? DateTime.Now.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)
                    : rw.date);

            // The "new" badge means a freshly-reached tier is still awaiting the user. SetRewardInternal
            // only turns it on once count >= conditions[progress], so once a build RAISES that tier's
            // threshold and the count no longer reaches the (clamped) current progress tier, the badge is
            // stale and must be cleared here — otherwise it keeps showing for a tier the user hasn't
            // actually reached anymore. Mirrors that set-side condition; locked already implies not-reached.
            var progressCond = conditions[Mathf.Clamp(newProgress, 0, length - 1)];
            bool reachesProgressTier = progressCond == null || rw.count >= progressCond.condition;
            bool newIsNew = !locked && rw.isNew && reachesProgressTier;

            if (rw.progress == newProgress && rw.isClaimed == newIsClaimed &&
                rw.date == newDate && rw.isNew == newIsNew)
                return false;

            rw.progress  = newProgress;
            rw.isClaimed = newIsClaimed;
            rw.date      = newDate;
            rw.isNew     = newIsNew;
            LogManager.Log($"[AchievementManager] Reconciled {rw.type}: count={rw.count} progress={newProgress} isClaimed={newIsClaimed} locked={locked}.");
            return true;
        }

        // ── Cheat API ─────────────────────────────────────────────────────────

        public void CheatResetPersonalBests()
        {
            _personalBests.Clear();
            SeedPersonalBestDefaults();
            UpdatePersonalBestsInternal();
            LogManager.Log("[AchievementManager] Cheat: personal bests reset.");
        }

        public void CheatResetRewards()
        {
            _rewards.Clear();
            SeedRewardDefaults();
            UpdateRewardsInternal();
            LogManager.Log("[AchievementManager] Cheat: rewards reset.");
        }

        /// <summary>
        /// Cheat: simulate a first-launch / lost-save achievement state, then seed a fresh default
        /// set. Wipes the in-memory lists and the persisted <c>achievement.sav</c>, then re-seeds
        /// defaults (all counts 0) via <see cref="SeedDefaults"/>. Deliberately does NOT re-derive
        /// from the live singletons and does NOT pull from the server, so every reward stays at 0 and
        /// renders LOCKED in AchievementSceneManager. Push is suppressed afterwards so these fresh
        /// zeros are never sent to the server — the account's real data is restored by the normal
        /// login reconcile.
        /// </summary>
        public void CheatSimulateLoadFailAndReseed()
        {
            _pushCts?.Cancel();
            _pushQueued = false;

            // 1. Wipe the persisted save so there is genuinely no prior local data on disk.
            var d = SaveManager.Get<AchievementSaveData>();
            d.personalBests          = new List<PersonalBestData>();
            d.rewards                = new List<RewardData>();
            d.personalBestSignatures = new Dictionary<AchievementType, string>();
            d.rewardSignatures       = new Dictionary<AchievementType, string>();
            SaveManager.Save(d);
            SaveManager.Flush();

            // 2. Seed a brand-new default set (count 0). SeedDefaults clears the lists + delta baseline
            //    and persists the seeded entries; it does NOT re-derive from live singletons, so every
            //    reward stays at 0 → all render locked.
            SeedDefaults();

            // 3. Suppress pushes so the fresh zeros don't overwrite the server's real record.
            _pushSuppressedUntilReconcile = true;

            LogManager.Log("[AchievementManager] Cheat: wiped local + save data and re-seeded fresh defaults (all locked).");
        }
        
        public void CheatUnlockPersonalBests(int count = 1)
        {
            var date = DateTime.Now.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
            foreach (var type in PersonalBestTypes)
            {
                var pb = _personalBests.Find(e => e.type == type);
                if (pb == null)
                {
                    pb = new PersonalBestData { type = type, count = 0, maxCount = 0, date = "", isNew = false };
                    _personalBests.Add(pb);
                }
                if (pb.count > 0) continue;
                pb.count = count;
                pb.maxCount = Mathf.Max(pb.maxCount, count);
                pb.date = date;
                if (count > 0) pb.isNew = true;
            }
            Save();
            LogManager.Log($"[AchievementManager] Cheat: unlocked personal bests still at 0 (set to {count}).");
        }

        // Advances every reward one tier: raises its count to the current progress tier's condition
        // threshold (conditions[progress].condition) so it reads as freshly reached and becomes
        // claimable. Claiming then bumps progress, so re-running walks each reward up its tiers.
        // Rewards already at/above their current tier, or whose config has no conditions, are skipped.
        public void CheatAdvanceRewards()
        {
            int changed = 0;
            foreach (var rw in _rewards)
            {
                var conditions = config?.GetReward(rw.type)?.dataEntry?.conditions;
                if (conditions == null || conditions.Length == 0) continue;

                int idx = Mathf.Clamp(rw.progress, 0, conditions.Length - 1);
                var cond = conditions[idx];
                if (cond == null) continue;

                if (SetRewardInternal(rw.type, cond.condition)) changed++;
            }
            Save();
            PushToServer();
            LogManager.Log($"[AchievementManager] Cheat: advanced {changed} rewards to next progress.");
        }

        // Sets every reward's count to the largest condition threshold defined in the config
        // (conditions[max].condition), advancing progress to the final tier so they all read as
        // unlocked and maxed out. Rewards whose config has no conditions are left untouched.
        public void CheatMaxRewards()
        {
            var date = DateTime.Now.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
            int changed = 0;
            foreach (var rw in _rewards)
            {
                var conditions = config?.GetReward(rw.type)?.dataEntry?.conditions;
                if (conditions == null || conditions.Length == 0) continue;

                int maxCondition = 0;
                foreach (var c in conditions)
                    if (c != null && c.condition > maxCondition) maxCondition = c.condition;

                rw.count = maxCondition;
                rw.progress = conditions.Length - 1;
                rw.date = date;
                rw.isNew = true; // count is forced to the final tier's threshold, so it's always a new unlock
                changed++;
            }
            Save();
            PushToServer();
            LogManager.Log($"[AchievementManager] Cheat: maxed {changed} rewards.");
        }

        /// <summary>
        /// Cheat: backdate the once-per-day rewards' (<see cref="AchievementType.EarlyBird"/> /
        /// <see cref="AchievementType.NightOwl"/>) <see cref="RewardData.lastCountDate"/> to yesterday,
        /// so the day-cap gate in <see cref="UpdateRewardOncePerDay"/> lets them count again today.
        /// Only touches the marker (not the count/progress), then saves + pushes so the server-synced
        /// gate is cleared too. Returns the number of rewards actually changed.
        /// </summary>
        public int CheatBackdateDayCappedRewards()
        {
            string yesterday = (DateTime.Now.Date - TimeSpan.FromDays(1))
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            int changed = 0;
            foreach (var type in new[] { AchievementType.EarlyBird, AchievementType.NightOwl })
            {
                var rw = _rewards.Find(r => r.type == type);
                if (rw == null || rw.lastCountDate == yesterday) continue;
                rw.lastCountDate = yesterday;
                changed++;
            }

            if (changed > 0)
            {
                Save();
                PushToServer();
                LogManager.Log($"[AchievementManager] Cheat: backdated {changed} day-capped reward(s) to {yesterday}.");
            }
            return changed;
        }

        /// <summary>
        /// Current raw <c>count</c> stored for an achievement (personal best OR reward), or 0 if the
        /// type isn't stored. Used by the AchievementInfo dev cheat panel to display the live count.
        /// </summary>
        public int CheatGetCount(AchievementType type)
        {
            var pb = _personalBests.Find(e => e.type == type);
            if (pb != null) return pb.count;
            var rw = _rewards.Find(e => e.type == type);
            return rw?.count ?? 0;
        }

        /// <summary>
        /// Cheat: set an achievement's count to an EXACT value — unlike the real set-if-greater path
        /// this can also LOWER it (down to 0), so the AchievementInfo cheat panel's add/reset buttons
        /// work. Handles whichever list holds the type; for a personal best it also raises the all-time
        /// record (maxCount/date/isNew) when the new value is a new high. Saves + pushes if changed.
        /// </summary>
        public void CheatSetCountExact(AchievementType type, int value)
        {
            value = Mathf.Max(0, value);

            var pb = _personalBests.Find(e => e.type == type);
            if (pb != null)
            {
                if (pb.count == value) return;
                // Raising routes through the real core so a new high refreshes maxCount/date/isNew
                // exactly like a real record (set-if-greater, count >= maxCount). Lowering (Reset →
                // 0) just drops the running count and keeps the all-time record untouched.
                if (value > pb.count) SetPersonalBestInternal(type, value);
                else pb.count = value;
                Save();
                PushToServer();
                LogManager.Log($"[AchievementManager] Cheat: {type} count set to {value}.");
                return;
            }

            var rw = _rewards.Find(e => e.type == type);
            if (rw != null)
            {
                if (rw.count == value) return;
                // Raising routes through the real core so reaching the current tier's condition sets
                // date/isNew exactly like a real award; then re-check the ZenHarmony meta-reward.
                // Lowering (Reset → 0) just assigns the count.
                if (value > rw.count) { SetRewardInternal(type, value); CheckZenHarmony(); }
                else rw.count = value;
                Save();
                PushToServer();
                LogManager.Log($"[AchievementManager] Cheat: {type} count set to {value}.");
            }
        }

        /// <summary>
        /// Cheat: fully reset an achievement back to its untouched state — not just the running count
        /// but all progression too. For a reward that means count/progress → 0 and date/isClaimed/isNew
        /// cleared (so it re-locks to the first tier); for a personal best count/maxCount → 0 and
        /// date/isNew cleared (so the all-time record is wiped, not just today's count). Saves + pushes
        /// if anything changed. Used by the AchievementInfo cheat panel's Reset button.
        /// </summary>
        public void CheatReset(AchievementType type)
        {
            var pb = _personalBests.Find(e => e.type == type);
            if (pb != null)
            {
                if (pb.count == 0 && pb.maxCount == 0 && string.IsNullOrEmpty(pb.date) && !pb.isNew) return;
                pb.count    = 0;
                pb.maxCount = 0;
                pb.date     = "";
                pb.isNew    = false;
                Save();
                PushToServer();
                LogManager.Log($"[AchievementManager] Cheat: {type} personal best reset.");
                return;
            }

            var rw = _rewards.Find(e => e.type == type);
            if (rw != null)
            {
                if (rw.count == 0 && rw.progress == 0 && string.IsNullOrEmpty(rw.date) && !rw.isClaimed && !rw.isNew && string.IsNullOrEmpty(rw.lastCountDate)) return;
                rw.count         = 0;
                rw.progress      = 0;
                rw.date          = "";
                rw.isClaimed     = false;
                rw.isNew         = false;
                rw.lastCountDate = "";
                Save();
                PushToServer();
                LogManager.Log($"[AchievementManager] Cheat: {type} reward reset.");
            }
        }
    }
}