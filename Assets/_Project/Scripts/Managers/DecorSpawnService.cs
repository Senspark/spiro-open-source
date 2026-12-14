using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Data needed to spawn one fish via <see cref="DecorSpawnService.SpawnFishes"/>.
/// </summary>
public readonly struct FishSpawnRequest
{
    public readonly FishName Name;
    public readonly FishRendererData Renderer;

    public FishSpawnRequest(FishName name, FishRendererData renderer)
    {
        Name = name;
        Renderer = renderer;
    }
}

/// <summary>
/// Data needed to spawn one landscape (and its optional creature) via
/// <see cref="DecorSpawnService.SpawnLandscapes"/>.
/// </summary>
public readonly struct LandscapeSpawnRequest
{
    public readonly int Id;
    public readonly string Name;
    public readonly int PedestalPos;
    public readonly bool UseAnimation;
    public readonly Creature Creature;

    public LandscapeSpawnRequest(int id, string name, int pedestalPos, bool useAnimation, Creature creature)
    {
        Id = id;
        Name = name;
        PedestalPos = pedestalPos;
        UseAnimation = useAnimation;
        Creature = creature;
    }
}

/// <summary>
/// Shared spawning logic for pedestals, fish, and landscapes in the aquarium/decor scenes
/// (MeditateController, Decor, RandomFishTank). Callers stay responsible for selecting WHICH
/// data to spawn (reading from MeditationManager/FishManager/FishTankManager/LandscapeManager);
/// this service only owns the HOW — the actual PedestalManager/FishBoidManager calls and prefab
/// instantiation. See docs/decor_spawn_service.md.
/// </summary>
public static class DecorSpawnService
{
    public enum FishClearMode
    {
        /// <summary>FishBoidManager.RemoveOldFishes() — used by MeditateController/Decor.</summary>
        RemoveOld,
        /// <summary>FishBoidManager.ClearAllFish() — used by RandomFishTank.</summary>
        ClearAll,
    }

    /// <summary>Spawns the pedestal prefab for the given rarity/id. Thin wrapper kept so all
    /// spawning goes through one entry point.</summary>
    public static void SpawnPedestal(Rarity pedestalRarity, int pedestalId)
    {
        if (!PedestalManager.Instance)
        {
            LogManager.LogError("[DecorSpawnService] PedestalManager.Instance is null");
            return;
        }

        PedestalManager.Instance.SpawnPedestal(pedestalRarity, pedestalId);
    }

    /// <summary>
    /// Clears existing fish (per <paramref name="clearMode"/>), spawns each requested fish,
    /// runs <paramref name="afterSpawn"/> (e.g. emitting an event), then optionally warms up
    /// the boid simulation so fish settle before the first render.
    /// </summary>
    public static void SpawnFishes(
        IEnumerable<FishSpawnRequest> fishes,
        FishClearMode clearMode = FishClearMode.RemoveOld,
        Action afterSpawn = null,
        bool warmUp = true)
    {
        var fishBoidManager = FishBoidManager.Instance;
        if (!fishBoidManager)
        {
            LogManager.LogError("[DecorSpawnService] FishBoidManager.Instance is null");
            return;
        }

        if (clearMode == FishClearMode.RemoveOld)
            fishBoidManager.RemoveOldFishes();
        else
            fishBoidManager.ClearAllFish();

        foreach (var fish in fishes)
            fishBoidManager.SpawnFish(fish.Name, fish.Renderer);

        afterSpawn?.Invoke();

        if (warmUp)
            fishBoidManager.WarmUpSimulation(); // settle grouping/rotation/flip before first render
    }

    /// <summary>
    /// Assigns each requested landscape to its pedestal position, instantiates its prefab, and
    /// drives its <see cref="LandscapeAnimation"/> (play/stop + optional creature overlay).
    /// </summary>
    public static void SpawnLandscapes(IEnumerable<LandscapeSpawnRequest> landscapes)
    {
        if (!PedestalManager.Instance)
        {
            LogManager.LogError("[DecorSpawnService] PedestalManager.Instance is null");
            return;
        }

        var landscapePrefabs = MeditationManager.Instance.GetLandscapeSettings();

        foreach (var item in landscapes)
        {
            PedestalManager.Instance.SetLandscapePedestalPos(item.Id, item.PedestalPos);

            var prefabToUse = landscapePrefabs.Find(p => p.name == item.Name);
            if (!prefabToUse)
            {
                LogManager.LogWarning($"[DecorSpawnService] Prefab not found: {item.Name}");
                continue;
            }

            var decorPos = PedestalManager.Instance.GetPedestalDecorPosition(item.PedestalPos);
            var landscape = UnityEngine.Object.Instantiate(prefabToUse, decorPos, false);
            landscape.name = item.Id.ToString();

            var landscapeAnimation = landscape.GetComponent<LandscapeAnimation>();
            if (landscapeAnimation)
            {
                if (item.UseAnimation) landscapeAnimation.Play();
                else landscapeAnimation.Stop();

                if (item.Creature != null)
                    landscapeAnimation.EnableCreatures(item.Creature.name, item.Creature.useAnimation);
            }
            
            PedestalManager.Instance.UpdateSortingOrder(item.PedestalPos);
        }
    }

    /// <summary>
    /// Spawns one FeedFish2 food pellet by Instantiating <paramref name="prefab"/> under WorldLayer
    /// at the given sim-space position and returns its <see cref="FishFood"/> (the caller —
    /// FeedingScene — tracks it for the eat/expire loop). The prefab keeps its own art and scale;
    /// this only parents it and sets its position.
    /// </summary>
    public static FishFood SpawnFood(GameObject prefab, Vector2 simPosition)
    {
        if (!prefab)
        {
            LogManager.LogWarning("[DecorSpawnService] SpawnFood called with null prefab");
            return null;
        }

        var go = UnityEngine.Object.Instantiate(prefab);

        var parent = WorldLayerProvider.Get();
        if (parent) go.transform.SetParent(parent, false);
        go.transform.localPosition = simPosition;

        // Reuse a FishFood on the prefab; add one only if the prefab doesn't already carry it.
        var food = go.GetComponent<FishFood>();
        if (!food) food = go.AddComponent<FishFood>();
        return food;
    }
    
}
