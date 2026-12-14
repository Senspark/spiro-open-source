using System;
using System.Collections.Generic;
using UnityEngine;

public enum AchievementFrameType
{
	Frame1,
	Frame2,
	Frame3,
	Frame4,
	Frame5,
	Frame6,
	Frame7,
	Frame8,
}

[CreateAssetMenu(fileName = "AchievementFrameConfig", menuName = "Config/Achievement Frame Config")]
public class AchievementFrameConfig : ScriptableObject
{
	[Header("Locked State")]
	public Material lockedMat;
	public Color lockedColor;
	
    [Header("Frames")]
    [SerializeField]
    private List<AchievementFrameEntry> entries = new();

    [Header("Frames By Achievement Type")]
    [SerializeField]
    private List<AchievementTypeFrameEntry> typeEntries = new();

    private Dictionary<AchievementFrameType, AchievementFrameEntry> _frameDict;
    private Dictionary<AchievementType, AchievementTypeFrameEntry> _typeFrameDict;

    private void EnsureDictionary()
    {
        if (_frameDict != null && _typeFrameDict != null) return;

        _frameDict = new Dictionary<AchievementFrameType, AchievementFrameEntry>();
        foreach (var entry in entries)
            _frameDict[entry.type] = entry;

        _typeFrameDict = new Dictionary<AchievementType, AchievementTypeFrameEntry>();
        foreach (var entry in typeEntries)
            _typeFrameDict[entry.type] = entry;
    }

    public AchievementFrameEntry GetFrame(AchievementFrameType type)
    {
        EnsureDictionary();
        return _frameDict.TryGetValue(type, out var entry) ? entry : null;
    }

    public AchievementTypeFrameEntry GetFrame(AchievementType type)
    {
        EnsureDictionary();
        return _typeFrameDict.TryGetValue(type, out var entry) ? entry : null;
    }
}

[Serializable]
public class AchievementFrameEntry
{
    public AchievementFrameType type;
    public AchievementFrameDataEntry dataEntry;
}

[Serializable]
public class AchievementTypeFrameEntry
{
    public AchievementType type;
    public AchievementFrameDataEntry dataEntry;
}

[Serializable]
public class AchievementFrameDataEntry
{
    public Sprite frameImg;
    public Material frameMat;
    public Color frameColor;
}
