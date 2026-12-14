using System;
using System.Collections.Generic;
using UnityEngine;
using Spine.Unity;

[CreateAssetMenu(fileName = "SpineConfig", menuName = "Config/Spine Config")]
public class SpineConfig : ScriptableObject
{
    [SerializeField]
    private Sprite fishTankIcon;
    
    [SerializeField]
    private List<SkeletonGraphicEntry> entries = new();

    private Dictionary<string, SkeletonDataAsset> _spineDict;
    private Dictionary<string, Sprite> _spriteDict;
    
    private void EnsureDictionaries()
    {
        if (_spineDict != null) return;

        _spineDict = new Dictionary<string, SkeletonDataAsset>();
        _spriteDict = new Dictionary<string, Sprite>();

        foreach (var entry in entries)
        {
            if (string.IsNullOrEmpty(entry.name)) continue;
            var key = entry.name.ToLower();

            if (entry.spine != null)  _spineDict[key] = entry.spine;
            if (entry.sprite != null) _spriteDict[key] = entry.sprite;
        }
    }
    
    public SkeletonDataAsset GetSpine(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            LogManager.LogWarning("[SpineConfig] Get called with null or empty key.");
            return null;
        }

        EnsureDictionaries();
        var normalizedKey = key.ToLower();
        if (_spineDict.TryGetValue(normalizedKey, out var sg)) return sg;

        LogManager.LogWarning($"[SpineConfig] Spine key '{normalizedKey}' not found.");
        return null;
    }

    public Sprite GetSprite(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            LogManager.LogWarning("[SpineConfig] Get called with null or empty key.");
            return null;
        }

        EnsureDictionaries();
        var normalizedKey = key.ToLower();
        if (_spriteDict.TryGetValue(normalizedKey, out var sprite)) return sprite;

        LogManager.LogWarning($"[SpineConfig] Sprite key '{normalizedKey}' not found.");
        return fishTankIcon;
    }
}

[Serializable]
public class SkeletonGraphicEntry
{
    public string name;
    public SkeletonDataAsset spine;
    public Sprite sprite;
}