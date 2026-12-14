using System;
using System.Collections.Generic;
using UnityEngine;

public enum EventKey
{
    StartGame,
    ExitGame,
    ShowAds,
    HideAds,
    AudioStatus,
    UpdateSongName,
    EarPhoneStatus,
    ReturnForeground,
    PermissionDenied,
    MoveToHome,
    CheatPedestal,
    UpdateThumbnail,
    ChangeSong,
    SelectedFish,
    SelectedLandscape,
    ShowPopupFull,
    DropIn,
    DropInMultiple,
    DropInCheat,
    Unequip,
    PedestalEquip,
    PedestalUnequip,
    LoadingStatus,
    AddSong,
    ResetFishToBeginState,
    ToggleMeditateChanged,
    FeedFish,
    FeedAllFish,

    FeedFish2,
    FeedAllFish2,
     
    GoMeditate,
    AudioPlayStateChanged,
    MeditationEndByUser,
    ChooseTrack,
    MeditationBackgroundExpired,
    ScaleFish,
    NativePlay,
    ActiveBackground,
    UserLogin,
    TutorialTrigger,
    TutorialNext,
    TutorialSkip,
    HidePopupFull,
    RefreshAchievement,
    RefreshShopRedDot,
    RefreshInventoryRedDot,
    PlayModeButtonSelected,
    CheatAchievement,
}

/// <summary>
/// Type-safe event payload reference (mirrors TS EventRegister):
///   StartGame       → StartGameData
///   ExitGame        → void (no payload)
///   AudioStatus     → AudioData
///   UpdateSongName      → string
///   EarPhoneStatus  → bool
///   MoveToHome      → Vector2
///   CheatPedestal   → CheatPedestalData
///   UpdateThumbnail → UpdateThumbnailData
///   ChangeSong      → DownloadTrackConfig
///   ShowPopupFull   → string
///   DropIn          → (DropType drop, int id, int fishTankId, Action onFail)
///   DropInMultiple  → List of DropInMultipleData
///   DropInCheat     → (DropType drop, int id, int fishTankId, Action onFail)
///   Unequip         → (DropType drop, int id, int fishTankId)
///   PedestalEquip   → int
///   PedestalUnequip → int
///   LoadingStatus   → bool
///   AddSong                   → string
///   ToggleMeditateChanged     → bool
///   FeedFish                  → float
///   FeedAllFish               → float
///   FeedFish2                 → float (feeding duration; spawns one food-on-path pellet instead of instant feed)
///   FeedAllFish2              → float (feeding duration; spawns one food-on-path pellet ahead of every feedable fish)
///   GoMeditate                → void (no payload)
///   AudioPlayStateChanged     → bool (true = playing, false = paused/stopped)
///   MeditationEndByUser       → void (no payload)
///   ChooseTrack               → void (no payload)
///   PlayModeButtonSelected    → GameModeManager.GameMode
///   CheatAchievement          → bool (true = show AchievementInfo cheat panel)
///   Others                    → void (no payload)
/// </summary>
public class EventManager
{
    private static EventManager _instance;
    public static EventManager Instance => _instance ??= new EventManager();

    private readonly Dictionary<EventKey, List<Delegate>> _listeners = new();

    public void On<T>(EventKey key, Action<T> callback)
    {
        if (!_listeners.ContainsKey(key))
            _listeners[key] = new List<Delegate>();
        _listeners[key].Add(callback);
    }

    public void On(EventKey key, Action callback)
    {
        if (!_listeners.ContainsKey(key))
            _listeners[key] = new List<Delegate>();
        _listeners[key].Add(callback);
    }

    public void Off<T>(EventKey key, Action<T> callback)
    {
        if (_listeners.TryGetValue(key, out var list))
            list.Remove(callback);
    }

    public void Off(EventKey key, Action callback)
    {
        if (_listeners.TryGetValue(key, out var list))
            list.Remove(callback);
    }

    public void Emit<T>(EventKey key, T payload)
    {
        if (!_listeners.TryGetValue(key, out var list)) return;
        // ToArray() to allow listener list modifications during iteration
        foreach (var d in list.ToArray())
        {
            try
            {
                if (d is Action<T> typed)
                    typed(payload);
            }
            catch (Exception e)
            {
                LogManager.LogError($"[EventManager] Error emitting {key}: {e}");
            }
        }
    }

    public void Emit(EventKey key)
    {
        if (!_listeners.TryGetValue(key, out var list)) return;
        foreach (var d in list.ToArray())
        {
            try
            {
                if (d is Action action)
                    action();
            }
            catch (Exception e)
            {
                LogManager.LogError($"[EventManager] Error emitting {key}: {e}");
            }
        }
    }
}
