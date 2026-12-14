using System.Collections.Generic;
using Spiro.Shared;
using UnityEngine;

// ─── Presets ─────────────────────────────────────────────────────────────────

public enum Preset
{
    None, Warm, Cool, Sepia, Night, Dreamlike, Paper, Comic, Pixel, CRT
}

// ─── EffectManager ───────────────────────────────────────────────────────────

/// <summary>
/// Central entry point for applying global VFX presets via ColorToneFilter.
/// By default, the configured preset is only active during an active
/// meditation session; outside of it the filter is reset to normal.
/// </summary>
public static class EffectManager
{
    public static Preset CurrentPreset { get; private set; } = Preset.Warm;

    /// <summary>Preset chosen in the picker UI but not yet applied/persisted.</summary>
    public static Preset SelectedPreset { get; private set; } = Preset.Warm;

    /// <summary>If false, the current preset applies all the time instead of only during a meditation session.</summary>
    public static bool ApplyOnlyDuringMeditation = true;

    private static bool _meditationSessionActive;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Init()
    {
        CurrentPreset = SaveManager.Get<EffectsSaveData>().preset;
        SelectedPreset = CurrentPreset;

        if (!ApplyOnlyDuringMeditation)
            ApplyToFilter(CurrentPreset);
    }

    public static void SetPreset(Preset preset)
    {
        CurrentPreset = preset;
        if (ShouldApplyEffect())
            ApplyToFilter(preset);
    }

    /// <summary>Marks a preset as chosen in the picker UI without applying or persisting it.</summary>
    public static void SelectPreset(Preset preset)
    {
        SelectedPreset = preset;
    }

    /// <summary>Applies the currently selected preset and persists it as the new current preset.</summary>
    public static void ApplySelectedPreset()
    {
        SetPreset(SelectedPreset);
        var d = SaveManager.Get<EffectsSaveData>();
        d.preset = CurrentPreset;
        SaveManager.Save(d);
        SaveManager.Flush();

        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ChangeFilter,
            new Dictionary<string, object> { { "preset", CurrentPreset.ToString() } });
    }

    /// <summary>Call when a meditation session starts or ends to apply/reset the current preset.</summary>
    public static void SetMeditationSessionActive(bool active)
    {
        _meditationSessionActive = active;
        if (!ApplyOnlyDuringMeditation) return;

        ApplyToFilter(active ? CurrentPreset : Preset.None);
    }

    private static bool ShouldApplyEffect()
    {
        return !ApplyOnlyDuringMeditation || _meditationSessionActive;
    }

    private static void ApplyToFilter(Preset preset)
    {
        var filter = ColorToneFilter.Current;
        if (filter == null) return;

        if (preset == Preset.None)
        {
            filter.ResetToDefault();
            return;
        }

        filter.preset = ToColorTonePreset(preset);
    }

    private static ColorTonePreset ToColorTonePreset(Preset preset) => preset switch
    {
        Preset.Warm => ColorTonePreset.Warm,
        Preset.Cool => ColorTonePreset.Cool,
        Preset.Sepia => ColorTonePreset.Sepia,
        Preset.Night => ColorTonePreset.Night,
        Preset.Dreamlike => ColorTonePreset.Dreamlike,
        Preset.Paper => ColorTonePreset.Paper,
        Preset.Comic => ColorTonePreset.Comic,
        Preset.Pixel => ColorTonePreset.Pixel,
        Preset.CRT => ColorTonePreset.CRT,
        _ => ColorTonePreset.Custom,
    };
}
