using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class MeditateModeData
{
    public Sprite icon;
}

[CreateAssetMenu(fileName = "MeditateModeConfig", menuName = "Config/MeditateMode Config")]
public class MeditateModeConfig : ScriptableObject
{
    [SerializeField] private List<MeditateModeEntry> _entries = new();

    public Dictionary<GameModeManager.GameMode, MeditateModeData> Data { get; private set; }

    private void OnEnable()
    {
        Data = new Dictionary<GameModeManager.GameMode, MeditateModeData>();
        foreach (var entry in _entries)
            Data[entry.Mode] = entry.Data;
    }

    public MeditateModeData Get(GameModeManager.GameMode mode) =>
        Data.TryGetValue(mode, out var data) ? data : null;
    
    public Sprite GetModeIcon(GameModeManager.GameMode mode) =>
        Data.TryGetValue(mode, out var data) ? data.icon : null;

    [Serializable]
    private class MeditateModeEntry
    {
        public GameModeManager.GameMode Mode;
        public MeditateModeData Data;
    }
}