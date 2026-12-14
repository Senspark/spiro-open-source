using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Spiro.Shared;
using UnityEngine;
using Utilities;
using Random = UnityEngine.Random;

public class RandomFishTank : MonoBehaviour
{
    // Now a persistent global service (created by LoadingSceneManager) rather than a
    // scene-embedded Inspector reference.
    private static FishBoidManager fishBoidManager => FishBoidManager.Instance;

    private Rarity rarity;
    private List<string> registeredLandscapeIds = new();
    private List<GameObject> landscapeSpawned = new();

    private bool _isActiveScene;

    // Fires when RandomFishTankScene's root is activated by ScenePrefabNavigator (or during
    // preload). Replaces SceneController.OnEnable's RandomFishTank branch: bootstrap + reset
    // mode + ordered init.
    private void OnEnable()
    {
        if (ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene != "RandomFishTankScene")
            return;

        _isActiveScene = true;
        GameplaySceneContext.EnterScene();
        GameModeManager.Instance.SetMode(GameModeManager.GameMode.None);
        FishBoidManager.Instance?.EnterScene();

        StartCoroutine(DoRandomFishTankAfterFrames(2));
    }

    private void OnDisable()
    {
        if (!_isActiveScene) return;
        _isActiveScene = false;

        ClearAll();
        // Stop looping music when scene is hidden via navigation (not just the in-game back button).
        AudioController.Instance?.Stop();

        GameplaySceneContext.ExitScene();
        FishBoidManager.Instance?.LeaveScene();
    }
    
    IEnumerator DoRandomFishTankAfterFrames(int frameCount)
    {
        for (int i = 0; i < frameCount; i++)
            yield return null; // wait 1 frame

        DoRandomFishTank();
    }
    

    public void OnRandomButton()
    {
        VibrationHelper.Vibrate();
        DoRandomFishTank();
    }

    public void OnBackButton()
    {
        ClearAll();
        AudioController.Instance.Stop();
        EventManager.Instance.Emit(EventKey.ExitGame);
        BackgroundAnimation.Instance?.PlayBackground();
    }

    private void ClearAll()
    {
        ClearPedestal();
        ClearFish();
        ClearLandscape();
    }

    private void ClearPedestal()
    {
        if (PedestalManager.Instance) PedestalManager.Instance.ClearPedestal();
    }

    private void ClearFish()
    {
        if (fishBoidManager) fishBoidManager.ClearAllFish();
    }

    private void ClearLandscape()
    {
        foreach (var id in registeredLandscapeIds)
            SceneElementRegistry.Unregister(id);
        registeredLandscapeIds.Clear();
        
        foreach (var go in landscapeSpawned)
            Destroy(go);
        landscapeSpawned.Clear();
    }

    private void DoRandomFishTank()
    {
        rarity = GetRandomRarity();
        ClearAll();

        SpawnBackground();
        SpawnPedestal();
        SpawnLandscape();
        SpawnFish();

        AudioController.Instance.PlayRandomMusic();
        EventManager.Instance.Emit(EventKey.ResetFishToBeginState);
        fishBoidManager.WarmUpSimulation(); // settle grouping/rotation/flip before first render
    }

    private Rarity GetRandomRarity()
    {
        var rarities = new[]
        {
            Rarity.Common, Rarity.Rare, Rarity.SuperRare,
            Rarity.Epic, Rarity.Legend, Rarity.SuperLegend
        };
        return rarities[Random.Range(0, rarities.Length)];
    }

    private void SpawnBackground()
    {
        var mgr = MeditationManager.Instance;
        string backgroundPath = mgr.GetRandomBackgroundPath(rarity);
        BackgroundAnimation.Instance.ChangeBackgroundByPath(backgroundPath);
    }

    private void SpawnPedestal()
    {
        var (pedestalRarity, pedestalId) = PedestalManager.Instance.GetRandomPedestal(rarity);
        if (pedestalId < 0) return;

        LogManager.Log($"[RandomFishTank] spawning pedestal: rarity={pedestalRarity}, id={pedestalId}");
        DecorSpawnService.SpawnPedestal(pedestalRarity, pedestalId);
    }

    private void SpawnFish()
    {
        var rarityConfigs = new[]
        {
            (rarity: Rarity.Common, multiplier: 1),
            (rarity: Rarity.Rare, multiplier: 2),
            (rarity: Rarity.SuperRare, multiplier: 3),
            (rarity: Rarity.Epic, multiplier: 4),
            (rarity: Rarity.Legend, multiplier: 5),
            (rarity: Rarity.SuperLegend, multiplier: 6),
        };

        var config = rarityConfigs.FirstOrDefault(r => r.rarity == rarity);
        int fishCount = config.multiplier * 10;
        var fishAll = MeditationManager.Instance.listFishesRandom;

        var randomFishes = GetRandomElements(fishAll, fishCount);
        // Random-pool fish aren't in listFishes, so their renderer comes straight off the pool
        // entry rather than MeditationManager.GetFishRendererById.
        var requests = randomFishes.Select(fish => new FishSpawnRequest(
            FishNameHelper.GetFishName(fish.name), fish.renderer));

        // DoRandomFishTank() emits ResetFishToBeginState and warms up the simulation itself,
        // once, after Background/Pedestal/Landscape/Fish have all spawned.
        DecorSpawnService.SpawnFishes(requests, DecorSpawnService.FishClearMode.ClearAll, warmUp: false);
    }

    private void SpawnLandscape()
    {
        int landscapeCount = PedestalManager.Instance.GetPedestalCount();
        var landscapeAll = MeditationManager.Instance.listLandscapesRandom;

        var randomLandscapes = GetRandomElements(landscapeAll, landscapeCount);
        var requests = randomLandscapes.Select((decor, i) =>
            new LandscapeSpawnRequest(decor.id, decor.name, i, decor.useAnimation, decor.creature));

        DecorSpawnService.SpawnLandscapes(requests);
    }

    private static List<T> GetRandomElements<T>(List<T> list, int count)
    {
        var shuffled = new List<T>(list);
        for (int i = shuffled.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
        }
        return shuffled.Take(count).ToList();
    }
}
