using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class PedestalManager : MonoBehaviour
{
    public static PedestalManager Instance { get; private set; }

    [SerializeField] private GameObject[] common;
    [SerializeField] private GameObject[] rare;
    [SerializeField] private GameObject[] superRare;
    [SerializeField] private GameObject[] epic;
    [SerializeField] private GameObject[] legend;
    [SerializeField] private GameObject[] superLegend;

    private PedestalGroup currentGroup;
    private List<int> currentLandscapes = new();
    private int currentCount;

    private readonly List<Action> beforeClearCallbacks = new();
    
    private void Awake()
    {
        Instance = this;
    }

    public void AddBeforeClearListener(Action fn)
    {
        if (!beforeClearCallbacks.Contains(fn))
            beforeClearCallbacks.Add(fn);
    }

    public void RemoveBeforeClearListener(Action fn)
    {
        beforeClearCallbacks.Remove(fn);
    }

    public void ClearPedestal()
    {
        foreach (var cb in beforeClearCallbacks)
        {
            try { cb(); }
            catch (Exception e) { LogManager.LogError(e.Message); }
        }

        if (currentGroup && currentGroup.gameObject)
            Destroy(currentGroup.gameObject);

        currentGroup = null;
    }

    public void SpawnPedestal(Rarity pedestalRarity, int pedestalId)
    {
        ClearPedestal();

        GameObject prefab = null;
        switch (pedestalRarity)
        {
            case Rarity.Common:
                prefab = pedestalId >= 0 && pedestalId < common.Length ? common[pedestalId] : null;
                currentCount = common.Length;
                break;
            case Rarity.Rare:
                prefab = pedestalId >= 0 && pedestalId < rare.Length ? rare[pedestalId] : null;
                currentCount = rare.Length;
                break;
            case Rarity.SuperRare:
                prefab = pedestalId >= 0 && pedestalId < superRare.Length ? superRare[pedestalId] : null;
                currentCount = superRare.Length;
                break;
            case Rarity.Epic:
                prefab = pedestalId >= 0 && pedestalId < epic.Length ? epic[pedestalId] : null;
                currentCount = epic.Length;
                break;
            case Rarity.Legend:
                prefab = pedestalId >= 0 && pedestalId < legend.Length ? legend[pedestalId] : null;
                currentCount = legend.Length;
                break;
            case Rarity.SuperLegend:
                prefab = pedestalId >= 0 && pedestalId < superLegend.Length ? superLegend[pedestalId] : null;
                currentCount = superLegend.Length;
                break;
            default:
                LogManager.LogWarning($"PedestalManager: Unknown rarity {pedestalRarity}");
                break;
        }

        if (!prefab) return;

        var instance = Instantiate(prefab);
        var worldLayer = WorldLayerProvider.Get();
        WorldLayerProvider.AttachPreservingWorldPos(instance.transform, worldLayer);

        currentGroup = instance.GetComponent<PedestalGroup>();
        if (!currentGroup)
        {
            LogManager.LogError($"PedestalManager: Prefab missing PedestalGroup component");
            Destroy(instance);
            return;
        }
        currentGroup.EnableGroup(true);
        int count = currentGroup.GetPedestalCount();
        currentLandscapes = Enumerable.Repeat(-1, count).ToList();
        EnableHandAnimation(false);

        EventManager.Instance.Emit(EventKey.CheatPedestal, new CheatPedestalData
        {
            rarity = pedestalRarity,
            value = pedestalId,
            count = currentCount,
        });
    }

    public void EnableHandAnimation(bool enable)
    {
        if (currentGroup) currentGroup.EnableHandAnimation(enable);
    }

    public void EnableUnequipButton(bool enable)
    {
        if (currentGroup) currentGroup.EnableUnequipButton(enable);
    }

    public void SetLandscapePedestalPos(int landscapeId, int index)
    {
        currentLandscapes[index] = landscapeId;
    }

    public void RemoveLandscapePedestalPos(int landscapeId)
    {
        int pos = currentLandscapes.IndexOf(landscapeId);
        if (pos != -1)
        {
            currentLandscapes[pos] = -1;
            currentGroup.RemoveDecorPosition(pos);
        }
    }

    public int GetLandscapePedestalPos(int landscapeId)
    {
        return currentLandscapes.IndexOf(landscapeId);
    }

    public Transform GetPedestalDecorPosition(int index)
    {
        if (currentGroup) return currentGroup.GetDecorPosition(index);
        return transform;
    }

    public List<int> GetCurrentLandscapes() => currentLandscapes;

    public bool IsFullPedestal() => currentLandscapes.All(id => id != -1);

    /// <summary>
    /// Probe every pedestal prefab to find the one with the most slots.
    /// Matches Cocos PedestalManager.findLargestGroup().
    /// </summary>
    public (Rarity rarity, int id) FindLargestGroup()
    {
        var variants = new (Rarity rarity, GameObject[] prefabs)[]
        {
            (Rarity.Common, common),
            (Rarity.Rare, rare),
            (Rarity.SuperRare, superRare),
            (Rarity.Epic, epic),
            (Rarity.Legend, legend),
            (Rarity.SuperLegend, superLegend),
        };

        Rarity bestRarity = Rarity.Common;
        int bestId = 0;
        int bestCount = 0;

        foreach (var (rarity, prefabs) in variants)
        {
            if (prefabs == null) continue;
            for (int i = 0; i < prefabs.Length; i++)
            {
                if (!prefabs[i]) continue;
                var probe = Instantiate(prefabs[i]);
                var group = probe.GetComponent<PedestalGroup>();
                int slots = group ? group.GetPedestalCount() : 0;
                DestroyImmediate(probe);
                if (slots > bestCount)
                {
                    bestRarity = rarity;
                    bestId = i;
                    bestCount = slots;
                }
            }
        }

        return (bestRarity, bestId);
    }

    public int GetRandomPedestalId(Rarity rarity)
    {
        int count = rarity switch
        {
            Rarity.Common => common.Length,
            Rarity.Rare => rare.Length,
            Rarity.SuperRare => superRare.Length,
            Rarity.Epic => epic.Length,
            Rarity.Legend => legend.Length,
            Rarity.SuperLegend => superLegend.Length,
            _ => 0,
        };

        if (count == 0)
        {
            LogManager.LogWarning($"PedestalManager: No pedestals for rarity {rarity}");
            return -1;
        }

        return UnityEngine.Random.Range(0, count);
    }

    public (Rarity rarity, int id) GetRandomPedestal(Rarity rarity)
    {
        var prefabs = rarity switch
        {
            Rarity.Common => common,
            Rarity.Rare => rare,
            Rarity.SuperRare => superRare,
            Rarity.Epic => epic,
            Rarity.Legend => legend,
            Rarity.SuperLegend => superLegend,
            _ => null,
        };

        if (prefabs == null || prefabs.Length == 0)
        {
            LogManager.LogWarning($"PedestalManager: No pedestals for rarity {rarity}");
            return (rarity, -1);
        }

        int id = UnityEngine.Random.Range(0, prefabs.Length);
        return (rarity, id);
    }

    public int GetPedestalCount()
    {
        return currentGroup ? currentGroup.GetPedestalCount() : 0;
    }

    public PedestalGroup GetCurrentGroup() => currentGroup;

    public void UpdateSortingOrder(int index)
    {
        if (currentGroup) currentGroup.UpdateSortingOrder(index);
    }
}
