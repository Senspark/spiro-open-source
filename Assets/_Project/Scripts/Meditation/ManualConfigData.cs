using Newtonsoft.Json;

/// <summary>
/// Configuration data for the Manual meditation mode.
/// Serialized as JSON to PlayerPrefs (KEY_MANUAL_DATA) and synced to server
/// via push/pull type "manual_data".
/// </summary>
public class ManualConfigData
{
    /// <summary>Target BPM used to filter the music list (±20 range). Range: 20–200.</summary>
    [JsonProperty("bpm")]            public int   Bpm            { get; set; } = 100;

    /// <summary>Fish speed multiplier applied in Manual mode. Range: 0.2–1.5.</summary>
    [JsonProperty("fishSpeed")]      public float FishSpeed      { get; set; } = 1f;

    /// <summary>Landscape animation speed multiplier applied in Manual mode. Range: 0.2–1.5.</summary>
    [JsonProperty("landscapeSpeed")] public float LandscapeSpeed { get; set; } = 1f;
}
