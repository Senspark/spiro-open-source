using System;
using System.Collections.Generic;
using Spiro.Shop;
using UnityEngine;

public enum IconTab
{
    Capacity,
    DecorSlot,
    BonusRate,
    DecorWeight,
    Energy,
    Bounce,
    FishSize,
    FishTank,
    Fish,
    Landscape,
    BoxFishTank,
    BoxFishLandscape,
    Diamond,
    ZenPoint,
    StarCore,
    StreakFreeze,
}

[Serializable]
public class IconData
{
    public string label;
    public string desc;
    public Sprite icon;
}

[CreateAssetMenu(fileName = "IconConfig", menuName = "Config/Icon Config")]
public class IconConfig : ScriptableObject
{
    [SerializeField] private List<MeditateModeEntry> _entries = new();

    public Dictionary<IconTab, IconData> Data { get; private set; }

    private void OnEnable()
    {
        Data = new Dictionary<IconTab, IconData>();
        foreach (var entry in _entries)
            Data[entry.Tab] = entry.Data;
    }

    public IconData Get(IconTab mode) =>
        Data.TryGetValue(mode, out var data) ? data : null;

    public Sprite GetIcon(string label)
    {
        foreach (var entry in _entries)
            if (entry.Data.label == label) return entry.Data.icon;
        return null;
    }
    
    public Sprite GetIcon(ShopItemType type)
    {
        var label = "";
        switch (type)
        {
            case ShopItemType.FishTank:
                label = "Fish Tank";
                break;
            case ShopItemType.Fish:
                label = "Fish";
                break;
            case ShopItemType.Landscape:
                label = "Landscape";
                break;
            case ShopItemType.BoxFishTank:
                label = "Box Fish Tank";
                break;
            case ShopItemType.BoxFishLandscape:
                label = "Box Fish & Landscape";
                break;
            case ShopItemType.StreakFreeze:
                label = "Streak Freeze";
                break;
        }

        return GetIcon(label);
    }
    
    public string GetLabel(ShopItemType type)
    {
        foreach (var entry in _entries)
            if (entry.Tab.ToString() == type.ToString()) return entry.Data.label;
        return null;
    }

    [Serializable]
    private class MeditateModeEntry
    {
        public IconTab Tab;
        public IconData Data;
    }
}