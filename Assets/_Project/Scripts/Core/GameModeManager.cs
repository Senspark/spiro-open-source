using System;
using System.Collections.Generic;
using Spiro.Shared;

public class GameModeManager
{
    private static GameModeManager _instance;
    public static GameModeManager Instance => _instance ??= new GameModeManager();

    public enum GameMode { None, Calm, Relax, Focus, Sleep, Move, AutoPlay, Sport, Manual }

    // Canonical mode ordering for track lists: which mode's songs sort first when a track only
    // matches the current effective mode via its secondaryType. MeditationManager.
    // GetTracksForCurrentMode orders its concrete-mode result by this array so AudioController's
    // actual play/next order always lines up with MusicPopup's per-mode header order — MusicPopup
    // builds its section list from this same array (see MusicPopup.ModeSections), so the two can't
    // drift apart.
    public static readonly AudioMode[] AudioModeOrder =
    {
        AudioMode.Focus, AudioMode.Relax, AudioMode.Calm, AudioMode.Sleep, AudioMode.Move, AudioMode.Sport, AudioMode.Manual,
    };

    public class BackgroundSettingMode { public float speed; }
    public class LandscapeSettingMode  { public float speed; }
    public class FishSettingMode       { public float speed; public FishState state; }

    private class GameModeSettings
    {
        public BackgroundSettingMode background;
        public LandscapeSettingMode  landscape;
        public FishSettingMode       fish;
    }

    // What the user chose (can be AutoPlay or None).
    public GameMode UserIntent { get; private set; } = GameMode.AutoPlay;

    // The resolved concrete mode (never AutoPlay or None).
    // Precedence: UserIntent (if concrete) → music override → time of day.
    public GameMode EffectiveMode { get; private set; } = GameMode.Calm;

    // Set when the user picks a track; drives EffectiveMode only in AutoPlay.
    private GameMode _musicOverride = GameMode.None;

    // Fired whenever EffectiveMode actually changes.
    public event Action<GameMode> OnEffectiveModeChanged;

    // Fired whenever UserIntent changes (can be None, AutoPlay, or a concrete mode).
    public event Action<GameMode> OnUserIntentChanged;

    // Base speeds for GameMode.None. Every other mode's speed is one of these
    // values multiplied by its percent below — change these to scale all modes at once.
    private const float BaseBackgroundSpeed = 1f;
    private const float BaseFishSpeed = 1f;

    // Background/landscape speed = BaseBackgroundSpeed * percent.
    private static readonly Dictionary<GameMode, float> _speedPercent = new()
    {
        { GameMode.None,     1f },
        { GameMode.Calm,     0.5f },
        { GameMode.Relax,    0.75f },
        { GameMode.Focus,    1f },
        { GameMode.Sleep,    0.2f },
        { GameMode.Move,     1.2f },
        { GameMode.AutoPlay, 1f },
        { GameMode.Sport,    1f },
        { GameMode.Manual,   1f },
    };

    // Fish speed = BaseFishSpeed * percent (kept separate since fish speed
    // doesn't always scale 1:1 with background/landscape speed).
    private static readonly Dictionary<GameMode, float> _fishSpeedPercent = new()
    {
        { GameMode.None,     1f },
        { GameMode.Calm,     0.6f },
        { GameMode.Relax,    0.8f },
        { GameMode.Focus,    1f },
        { GameMode.Sleep,    0.4f },
        { GameMode.Move,     1.2f },
        { GameMode.AutoPlay, 1f },
        { GameMode.Sport,    1f },
        { GameMode.Manual,   1f },
    };

    private static readonly Dictionary<GameMode, FishState> _fishStates = new()
    {
        { GameMode.None,     FishState.NORMAL },
        { GameMode.Calm,     FishState.CALM },
        { GameMode.Relax,    FishState.RELAX },
        { GameMode.Focus,    FishState.FOCUS },
        { GameMode.Sleep,    FishState.SLEEP },
        { GameMode.Move,     FishState.MOVE },
        { GameMode.AutoPlay, FishState.AUTO_PLAY },
        { GameMode.Sport,    FishState.SPORT },
        { GameMode.Manual,   FishState.MANUAL },
    };

    private readonly Dictionary<GameMode, GameModeSettings> _modeData = BuildModeData();

    private static Dictionary<GameMode, GameModeSettings> BuildModeData()
    {
        var data = new Dictionary<GameMode, GameModeSettings>();
        foreach (var mode in _speedPercent.Keys)
        {
            float speed = BaseBackgroundSpeed * _speedPercent[mode];
            float fishSpeed = BaseFishSpeed * _fishSpeedPercent[mode];
            data[mode] = new GameModeSettings
            {
                background = new BackgroundSettingMode { speed = speed },
                landscape  = new LandscapeSettingMode  { speed = speed },
                fish       = new FishSettingMode       { state = _fishStates[mode], speed = fishSpeed },
            };
        }
        return data;
    }

    public BackgroundSettingMode CurrentBackground { get; private set; }
    public LandscapeSettingMode  CurrentLandscape  { get; private set; }
    public FishSettingMode       CurrentFish       { get; private set; }

    public FishState CurrentFishState =>
        Spiro.Shared.ScenePrefabNavigator.Instance != null &&
        Spiro.Shared.ScenePrefabNavigator.Instance.CurrentScene == "MeditateScene"
            ? CurrentFish.state
            : FishState.NORMAL;

    public GameModeManager()
    {
        ApplySettings(_modeData[GameMode.Calm]);
        EffectiveMode = GameMode.Calm;
    }

    // Called when the user picks a mode from the UI (including AutoPlay).
    public void SetMode(GameMode mode)
    {
        LogManager.Log($"[GameModeManager] SetMode: {mode}");
        var prev = UserIntent;
        UserIntent = mode;
        if (UserIntent != prev)
            OnUserIntentChanged?.Invoke(UserIntent);
        RefreshEffectiveMode();
        // Tracking cho AI (đánh dấu đã chủ động chọn mode)
        Spiro.Meditation.AiMeditationService.Instance.MarkModeActivelySelected(mode.ToString());
        
        Spiro.Notification.NotificationManager.Instance?.ScheduleFeatureEvent("play_mode_changed");
    }

    // Updates settings without changing UserIntent (used by fish state machine
    // to apply the effective mode's speed/state after resolving AutoPlay).
    public void SetFishState(GameMode mode)
    {
        LogManager.Log($"[GameModeManager] SetFishState: {mode}");
        ApplySettings(_modeData[mode]);
    }

    // Called when the user picks a track. Sets a music-driven mode override that
    // only takes effect while UserIntent is AutoPlay.
    public void SetMusicMode(SongConfig config)
    {
        _musicOverride = config.primaryType switch
        {
            AudioMode.Calm   => GameMode.Calm,
            AudioMode.Relax  => GameMode.Relax,
            AudioMode.Focus  => GameMode.Focus,
            AudioMode.Sleep  => GameMode.Sleep,
            AudioMode.Move   => GameMode.Move,
            AudioMode.Sport  => GameMode.Sport,
            AudioMode.Manual => GameMode.Manual,
            _                => GameMode.None,
        };
        LogManager.Log($"[GameModeManager] SetMusicMode: {config.primaryType} -> {_musicOverride}");
        RefreshEffectiveMode();
    }

    /// <summary>
    /// Overrides the fish and landscape/background speed multipliers for Manual mode.
    /// Call this whenever the user applies new Manual config values.
    /// If Manual mode is currently effective the change takes effect immediately;
    /// fish speed is also re-read every frame in NormalPathState.Update so it
    /// adjusts live without requiring a path or state reset.
    /// </summary>
    public void SetManualSpeeds(float fishMul, float landscapeMul)
    {
        var m = _modeData[GameMode.Manual];
        m.fish.speed      = fishMul;
        m.landscape.speed = landscapeMul;
        m.background.speed = landscapeMul;
        if (EffectiveMode == GameMode.Manual)
            ApplySettings(m);
    }

    // Clears the music override so AutoPlay falls back to time-of-day.
    public void ClearMusicOverride()
    {
        _musicOverride = GameMode.None;
        RefreshEffectiveMode();
    }

    public static AudioMode? ToAudioMode(GameMode mode) => mode switch
    {
        GameMode.Calm   => AudioMode.Calm,
        GameMode.Relax  => AudioMode.Relax,
        GameMode.Focus  => AudioMode.Focus,
        GameMode.Sleep  => AudioMode.Sleep,
        GameMode.Move   => AudioMode.Move,
        GameMode.Sport  => AudioMode.Sport,
        GameMode.Manual => AudioMode.Manual,
        _               => null,
    };

    // Resolves EffectiveMode from current state and fires OnEffectiveModeChanged
    // if it changed. Precedence:
    //   1. None (Decor scene) — resolves to Calm, so the background/landscape move at Calm's slow
    //      0.5 speed and fish use the CALM state.
    //   2. Concrete UserIntent (Calm/Relax/…) — music cannot override this.
    //   3. _musicOverride — active only in AutoPlay.
    //   4. Time-of-day fallback — when AutoPlay and no track selected.
    private void RefreshEffectiveMode()
    {
        GameMode next;
        if (UserIntent == GameMode.None)
            next = GameMode.Calm;
        else if (UserIntent != GameMode.AutoPlay)
            next = UserIntent;
        else if (_musicOverride != GameMode.None)
            next = _musicOverride;
        else
            next = GetModeForCurrentTime();

        LogManager.Log($"[GameModeManager] RefreshEffectiveMode: {EffectiveMode} -> {next}");

        if (next == EffectiveMode) return;
        EffectiveMode = next;
        ApplySettings(_modeData[next]);
        OnEffectiveModeChanged?.Invoke(EffectiveMode);
    }

    private void ApplySettings(GameModeSettings s)
    {
        CurrentBackground = new BackgroundSettingMode { speed = s.background.speed };
        CurrentLandscape  = new LandscapeSettingMode  { speed = s.landscape.speed  };
        CurrentFish       = new FishSettingMode       { state = s.fish.state, speed = s.fish.speed };
    }

    private static GameMode GetModeForCurrentTime()
    {
        int hour = DateTime.Now.Hour;
        if (hour >= 6 && hour < 11)  return GameMode.Focus;
        if (hour >= 11 && hour < 17) return GameMode.Relax;
        if (hour >= 17 && hour < 21) return GameMode.Calm;
        return GameMode.Sleep;
    }
}
