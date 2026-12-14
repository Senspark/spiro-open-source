using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using Spiro.Inventory;

namespace Spiro.Fusion
{
    /// <summary>
    /// Base MonoBehaviour for all item-type fusion managers.
    /// Concrete subclasses implement FusionAsync with full client-side logic:
    ///   1. Remove input items from inventory (always consumed, even on failure)
    ///   2. Roll random 0–100 vs fusionRate
    ///   3. On success: create new item of the given rarity, return as FusionItemResult
    ///   4. On failure: return null
    ///
    /// Mirrors the fusion() method in each TS manager (FishTankManager.ts etc.).
    /// </summary>
    public abstract class BaseFusionItemManager<T> : MonoBehaviour, IFusionItemManager
        where T : BaseFusionItemManager<T>
    {
        public static T Instance { get; private set; }

        protected virtual void Awake()
        {
            if (Instance != null && Instance != this as T) { Destroy(gameObject); return; }
            Instance = this as T;
        }

        public virtual async Task<FusionItemResult> FusionAsync(string rarity, List<int> itemIds, int fusionRate = 100)
        {
            LogManager.LogWarning($"[{GetType().Name}] FusionAsync not implemented. rarity={rarity} items={itemIds.Count}");
            await Task.Yield();
            return null;
        }

        public virtual async Task<FusionItemResult> GetByIdAsync(int id)
        {
            LogManager.LogWarning($"[{GetType().Name}] GetByIdAsync not implemented. id={id}");
            await Task.Yield();
            return null;
        }

        public virtual async Task SaveAsync()
        {
            await Task.Yield();
        }

        protected static FusionRarity ParseRarity(string rarity) => rarity switch
        {
            "super_rare"   => FusionRarity.SuperRare,
            "epic"         => FusionRarity.Epic,
            "legend"       => FusionRarity.Legend,
            "super_legend" => FusionRarity.SuperLegend,
            _              => FusionRarity.Rare,
        };
    }

    // ── Concrete singletons ──────────────────────────────────────────────────────

    /// <summary>Handles FishTank fusion. Mirrors services.fishTankManager.fusion()</summary>
    public class FishTankFusionManager : BaseFusionItemManager<FishTankFusionManager>
    {
        // Set when a fused-away tank contained fish/landscape, so SaveAsync() knows to
        // also flush those managers once — FusionAsync itself defers all pushes.
        private bool _fishDirty;
        private bool _landscapeDirty;

        public override async Task<FusionItemResult> FusionAsync(string rarity, List<int> itemIds, int fusionRate = 100)
        {
            await Task.Yield();
            var mgr = FishTankManager.Instance;
            if (mgr == null) { LogManager.LogError("[FishTankFusionManager] FishTankManager not found."); return null; }

            foreach (int id in itemIds)
            {
                var inputTank = mgr.GetById(id);
                if (inputTank != null)
                {
                    if (inputTank.listFish != null)
                        foreach (int fishId in inputTank.listFish)
                        {
                            FishManager.Instance?.RemoveFishTank(fishId, save: false);
                            _fishDirty = true;
                        }

                    if (inputTank.listLandscape != null)
                        foreach (int landscapeId in inputTank.listLandscape)
                            if (landscapeId >= 0)
                            {
                                LandscapeManager.Instance?.RemoveFishTank(landscapeId, save: false);
                                _landscapeDirty = true;
                            }
                }
                mgr.RemoveFishTankById(id, save: false);
            }

            float roll = Random.Range(0f, 100f);
            if (roll >= fusionRate)
            {
                LogManager.Log($"[FishTankFusionManager] Fusion FAILED – rarity={rarity} roll={roll:F1} rate={fusionRate}");
                return null;
            }

            var created = mgr.CreateFishTankWithRarity(1, rarity, save: false);
            if (created == null || created.Count == 0) return null;

            var tank = created[0];
            LogManager.Log($"[FishTankFusionManager] Fusion SUCCESS – rarity={rarity} newId={tank.id}");
            return new FusionItemResult
            {
                id          = tank.id,
                itemType    = FusionItemType.FishTank,
                rarity      = ParseRarity(rarity),
                name        = tank.name,
                displayName = tank.displayName ?? tank.name,
                firstStat   = tank.starCoreCapacity,
                secondStat  = tank.decorSlot,
            };
        }

        public override async Task<FusionItemResult> GetByIdAsync(int id)
        {
            await Task.Yield();
            var tank = FishTankManager.Instance?.GetById(id);
            if (tank == null) return null;
            return new FusionItemResult
            {
                id          = tank.id,
                itemType    = FusionItemType.FishTank,
                rarity      = ParseRarity(tank.rarity),
                name        = tank.name,
                displayName = tank.displayName ?? tank.name,
                firstStat   = tank.starCoreCapacity,
                secondStat  = tank.decorSlot,
            };
        }

        public override async Task SaveAsync()
        {
            await Task.Yield();
            FishTankManager.Instance?.Save();
            if (_fishDirty)
            {
                FishManager.Instance?.Save();
                _fishDirty = false;
            }
            if (_landscapeDirty)
            {
                LandscapeManager.Instance?.Save();
                _landscapeDirty = false;
            }
        }
    }

    /// <summary>Handles Fish fusion. Mirrors services.fishManager.fusion()</summary>
    public class FishFusionManager : BaseFusionItemManager<FishFusionManager>
    {
        // Set when a consumed fish was equipped in a tank, so SaveAsync() also flushes
        // FishTankManager once — FusionAsync itself defers all pushes.
        private bool _fishTankDirty;

        public override async Task<FusionItemResult> FusionAsync(string rarity, List<int> itemIds, int fusionRate = 100)
        {
            await Task.Yield();
            var mgr = FishManager.Instance;
            if (mgr == null) { LogManager.LogError("[FishFusionManager] FishManager not found."); return null; }

            foreach (int id in itemIds)
            {
                // If this material is currently equipped in a tank, unequip it first so the tank's
                // listFish / curDecorSlot stay consistent before the fish itself is removed.
                var fishData = mgr.GetById(id);
                if (fishData != null && fishData.fishTankId != -1)
                {
                    FishTankManager.Instance?.RemoveFish(fishData.id, fishData.fishTankId, fishData.weight, save: false);
                    _fishTankDirty = true;
                }
                mgr.RemoveFishById(id, save: false);
            }

            float roll = Random.Range(0f, 100f);
            if (roll >= fusionRate)
            {
                LogManager.Log($"[FishFusionManager] Fusion FAILED – rarity={rarity} roll={roll:F1} rate={fusionRate}");
                return null;
            }

            var created = mgr.CreateFishWithRarity(1, rarity, save: false);
            if (created == null || created.Count == 0) return null;

            var fish = created[0];
            LogManager.Log($"[FishFusionManager] Fusion SUCCESS – rarity={rarity} newId={fish.id} fishSize={fish.fishSize:F2}");
            return new FusionItemResult
            {
                id          = fish.id,
                itemType    = FusionItemType.Fish,
                rarity      = ParseRarity(rarity),
                name        = fish.name,
                displayName = fish.displayName ?? fish.name,
                firstStat   = fish.bonusRate,
                secondStat  = fish.weight,
                fishSize    = fish.fishSize,
            };
        }

        public override async Task<FusionItemResult> GetByIdAsync(int id)
        {
            await Task.Yield();
            var fish = FishManager.Instance?.GetById(id);
            if (fish == null) return null;
            return new FusionItemResult
            {
                id          = fish.id,
                itemType    = FusionItemType.Fish,
                rarity      = ParseRarity(fish.rarity),
                name        = fish.name,
                displayName = fish.displayName ?? fish.name,
                firstStat   = fish.weight,
                secondStat  = fish.bonusRate,
                fishSize    = fish.fishSize,
            };
        }

        public override async Task SaveAsync()
        {
            await Task.Yield();
            FishManager.Instance?.Save();
            if (_fishTankDirty)
            {
                FishTankManager.Instance?.Save();
                _fishTankDirty = false;
            }
        }
    }

    /// <summary>Handles Landscape fusion. Mirrors services.landscapeManager.fusion()</summary>
    public class LandscapeFusionManager : BaseFusionItemManager<LandscapeFusionManager>
    {
        // Set when a consumed landscape was equipped in a tank, so SaveAsync() also flushes
        // FishTankManager once — FusionAsync itself defers all pushes.
        private bool _fishTankDirty;

        public override async Task<FusionItemResult> FusionAsync(string rarity, List<int> itemIds, int fusionRate = 100)
        {
            await Task.Yield();
            var mgr = LandscapeManager.Instance;
            if (mgr == null) { LogManager.LogError("[LandscapeFusionManager] LandscapeManager not found."); return null; }

            foreach (int id in itemIds)
            {
                // If this material is currently equipped in a tank, unequip it first so the tank's
                // listLandscape / curDecorSlot stay consistent before the landscape itself is removed.
                var landscapeData = mgr.GetById(id);
                if (landscapeData != null && landscapeData.fishTankId != -1)
                {
                    FishTankManager.Instance?.RemoveLandscape(landscapeData.id, landscapeData.fishTankId, landscapeData.weight, save: false);
                    _fishTankDirty = true;
                }
                mgr.RemoveLandscapeById(id, save: false);
            }

            float roll = Random.Range(0f, 100f);
            if (roll >= fusionRate)
            {
                LogManager.Log($"[LandscapeFusionManager] Fusion FAILED – rarity={rarity} roll={roll:F1} rate={fusionRate}");
                return null;
            }

            var created = mgr.CreateLandscapeWithRarity(1, rarity, save: false);
            if (created == null || created.Count == 0) return null;

            var landscape = created[0];
            LogManager.Log($"[LandscapeFusionManager] Fusion SUCCESS – rarity={rarity} newId={landscape.id}");
            return new FusionItemResult
            {
                id           = landscape.id,
                itemType     = FusionItemType.Landscape,
                rarity       = ParseRarity(rarity),
                name         = landscape.name,
                displayName  = landscape.displayName ?? landscape.name,
                firstStat    = landscape.bonusRate,
                secondStat   = landscape.weight,
                creatureName = landscape.creature?.name,
            };
        }

        public override async Task<FusionItemResult> GetByIdAsync(int id)
        {
            await Task.Yield();
            var landscape = LandscapeManager.Instance?.GetById(id);
            if (landscape == null) return null;
            return new FusionItemResult
            {
                id           = landscape.id,
                itemType     = FusionItemType.Landscape,
                rarity       = ParseRarity(landscape.rarity),
                name         = landscape.name,
                displayName  = landscape.displayName ?? landscape.name,
                firstStat    = landscape.weight,
                secondStat   = landscape.bonusRate,
                creatureName = landscape.creature?.name,
            };
        }

        public override async Task SaveAsync()
        {
            await Task.Yield();
            LandscapeManager.Instance?.Save();
            if (_fishTankDirty)
            {
                FishTankManager.Instance?.Save();
                _fishTankDirty = false;
            }
        }
    }

    /// <summary>Handles Sneaker fusion. No Unity-side manager yet — stub.</summary>
    public class SneakerFusionManager : BaseFusionItemManager<SneakerFusionManager> { }

    /// <summary>Handles Insole fusion. No Unity-side manager yet — stub.</summary>
    public class InsoleFusionManager : BaseFusionItemManager<InsoleFusionManager> { }
}
