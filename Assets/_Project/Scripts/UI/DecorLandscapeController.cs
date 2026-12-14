using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Manages landscape placement on pedestal positions in the decor screen.
/// Handles equipping/unequipping landscapes and maintaining the pedestal-to-landscape mapping.
/// </summary>
public class DecorLandscapeController : MonoBehaviour
{
    [SerializeField] private Transform landscapeContainer;

    private readonly Dictionary<int, GameObject> activeLandscapes = new();

    void Awake()
    {
        // Register cleanup callback with PedestalManager
        if (PedestalManager.Instance)
            PedestalManager.Instance.AddBeforeClearListener(OnBeforePedestalClear);
    }

    void OnDestroy()
    {
        if (PedestalManager.Instance)
            PedestalManager.Instance.RemoveBeforeClearListener(OnBeforePedestalClear);
    }

    public void PlaceLandscape(int landscapeId, int pedestalIndex, LandscapeDecor decor)
    {
        // Remove existing landscape at this position
        RemoveLandscape(landscapeId);

        var decorPosition = PedestalManager.Instance.GetPedestalDecorPosition(pedestalIndex);
        if (!decorPosition) return;

        // Get landscape prefab from MeditationManager
        var prefab = MeditationManager.Instance.GetLandscapeAnimation(decor.name);
        if (!prefab) return;

        var instance = Instantiate(prefab);
        WorldLayerProvider.AttachPreservingWorldPos(instance.transform, decorPosition);
        var local = WorldLayerProvider.WorldToLocal(instance.transform.position);
        int zIndex = ZIndexConfig.GetZIndexLandscape(local.y);
        ZIndexConfig.ApplySortingOrder(instance, zIndex);

        activeLandscapes[landscapeId] = instance;

        // Enable creature if landscape has one
        var landscapeAnim = instance.GetComponent<LandscapeAnimation>();
        if (landscapeAnim && decor.creature != null)
        {
            landscapeAnim.EnableCreatures(decor.creature.name, decor.useAnimation);
        }

        // Register scene element for band reroll safety check
        SceneElementRegistry.Register(
            $"landscape_{landscapeId}",
            (Vector2)instance.transform.localPosition
        );

        PedestalManager.Instance.SetLandscapePedestalPos(landscapeId, pedestalIndex);
    }

    public void RemoveLandscape(int landscapeId)
    {
        if (activeLandscapes.TryGetValue(landscapeId, out var instance))
        {
            SceneElementRegistry.Unregister($"landscape_{landscapeId}");
            if (instance) Destroy(instance);
            activeLandscapes.Remove(landscapeId);
        }
    }

    private void OnBeforePedestalClear()
    {
        // Destroy all active landscapes before pedestal is cleared
        foreach (var kvp in activeLandscapes)
        {
            SceneElementRegistry.Unregister($"landscape_{kvp.Key}");
            if (kvp.Value) Destroy(kvp.Value);
        }
        activeLandscapes.Clear();
    }

    public void ClearAll()
    {
        OnBeforePedestalClear();
    }
}
