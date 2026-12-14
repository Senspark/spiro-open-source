using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class AvatarData
{
    public string colorSection;
    public string optionSection;
    public Sprite partTabIcon;
    public string freeIds;
    public string[] colors;
    public Sprite[] options;
    public Sprite[] displays;
}

[CreateAssetMenu(fileName = "AvatarConfig", menuName = "Config/Avatar Config")]
public class AvatarConfig : ScriptableObject
{
    [SerializeField] private List<DataEntry> _entries = new();

    // Square-avatar background displays, indexed by UserAvatarData.background. Separate from the
    // per-Part `displays` in _entries so the square (e.g. leaderboard/profile) layout can use its
    // own background artwork.
    [SerializeField] private Sprite[] avatarDisplays;

    public Dictionary<Part, AvatarData> Data { get; private set; }

    private void OnEnable()
    {
        Data = new Dictionary<Part, AvatarData>();
        foreach (var entry in _entries)
            Data[entry.part] = entry.Data;
    }

    public AvatarData Get(Part part) =>
        Data.TryGetValue(part, out var data) ? data : null;
    
    public string GetColorSection(Part part) =>
        Data.TryGetValue(part, out var data) ? data.colorSection : "";
    
    public string GetOptionSection(Part part) =>
        Data.TryGetValue(part, out var data) ? data.optionSection : "";
    
    public Sprite GetPartTabIcon(Part part) =>
        Data.TryGetValue(part, out var data) ? data.partTabIcon : null;
    
    public string[] GetColors(Part part) =>
        Data.TryGetValue(part, out var data) ? data.colors : null;
    
    public Sprite[] GetOptions(Part part) =>
        Data.TryGetValue(part, out var data) ? data.options : null;
    
    public Sprite GetDisplay(Part part, int index) =>
        Data.TryGetValue(part, out var data) && data.displays != null
        && index >= 0 && index < data.displays.Length
            ? data.displays[index] : null;

    /// <summary>Square-avatar background display at the given index (see <see cref="avatarDisplays"/>).</summary>
    public Sprite GetAvatarDisplay(int index) =>
        avatarDisplays != null && index >= 0 && index < avatarDisplays.Length
            ? avatarDisplays[index] : null;

    /// <summary>
    /// True if the given option index is free (not premium-locked) for this part. freeIds is a
    /// "0-1-2-3" dash-separated list of unlocked indices; an empty/unset freeIds means the part is
    /// not gated at all, so every option is free.
    /// </summary>
    public bool IsFreeOption(Part part, int index)
    {
        if (!Data.TryGetValue(part, out var data) || string.IsNullOrEmpty(data.freeIds))
            return true;

        foreach (var token in data.freeIds.Split('-'))
            if (int.TryParse(token, out var id) && id == index)
                return true;
        return false;
    }

    [Serializable]
    private class DataEntry
    {
        public Part part;
        public AvatarData Data;
    }
}