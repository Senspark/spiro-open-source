using UnityEngine;
using System.Runtime.InteropServices;
using Spiro.Shop;

public class NativeMediaController : MonoBehaviour
{
    private static NativeMediaController _instance;
    public static NativeMediaController Instance
    {
        get
        {
            if (_instance == null)
            {
                var go = new GameObject("NativeMediaController");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<NativeMediaController>();
            }
            return _instance;
        }
    }

#if UNITY_IOS && !UNITY_EDITOR
    [DllImport("__Internal")] static extern void _ActivateAudioSession();
    [DllImport("__Internal")] static extern void _InitAudioSession();
    [DllImport("__Internal")] static extern void _SetupRemoteCommands();
    [DllImport("__Internal")] static extern void _UpdateNowPlaying(string title, string artist, double duration, double position);
    [DllImport("__Internal")] static extern void _SetPlaybackRateWithPosition(float rate, double position);
    [DllImport("__Internal")] static extern void _SetArtwork(byte[] data, int length);
    [DllImport("__Internal")] static extern void _CleanupRemoteCommands();
    [DllImport("__Internal")] static extern void _SetMeditationTimer(double seconds, string sfxPath);
    [DllImport("__Internal")] static extern void _CancelMeditationTimer();

    // Native AVAudioPlayer music + SFX (keeps playing while backgrounded / screen-locked).
    [DllImport("__Internal")] static extern double _PlayMusic(string path);
    [DllImport("__Internal")] static extern void _PauseMusic();
    [DllImport("__Internal")] static extern void _SetMusicKeepAliveInBackground(bool keepAlive);
    [DllImport("__Internal")] static extern void _ResumeMusic();
    [DllImport("__Internal")] static extern void _StopMusic();
    [DllImport("__Internal")] static extern void _SeekMusic(double seconds);
    [DllImport("__Internal")] static extern void _SetMusicVolume(float v);
    [DllImport("__Internal")] static extern double _GetMusicPosition();
    [DllImport("__Internal")] static extern double _GetMusicDuration();
    [DllImport("__Internal")] static extern void _SetPlaylistIOS(string pathsPipe, string titlesPipe, int index, int mode);
    [DllImport("__Internal")] static extern void _SetSkipEnabled(bool enabled);
    [DllImport("__Internal")] static extern void _PlaySfx(string path, float volume);
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
    private static AndroidJavaObject _activity;
    private static AndroidJavaClass _plugin;
    private static AndroidJavaClass _musicPlayer;

    private static AndroidJavaObject Activity =>
        _activity ??= new AndroidJavaClass("com.unity3d.player.UnityPlayer")
            .GetStatic<AndroidJavaObject>("currentActivity");

    private static AndroidJavaClass Plugin =>
        _plugin ??= new AndroidJavaClass("network.spiro.MediaControllerPlugin");

    private static AndroidJavaClass MusicPlayer =>
        _musicPlayer ??= new AndroidJavaClass("network.spiro.MusicPlayer");

    private static AndroidJavaClass _sfxPlayer;
    private static AndroidJavaClass SfxPlayer =>
        _sfxPlayer ??= new AndroidJavaClass("network.spiro.SfxPlayer");
#endif

    // Whether music is played by the native plugin (vs. Unity AudioSource).
    // Native path keeps audio alive while backgrounded / screen off — used on both
    // Android (MediaPlayer) and iOS (AVAudioPlayer). Editor still uses Unity AudioSource.
    public static bool UsesNativeMusic =>
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        true;
#else
        false;
#endif

    // Resolves a song key to the native playback argument for the current platform:
    //  • Android: relative ".m4a" path opened from the APK via AssetManager.
    //  • iOS: absolute ".m4a" path under StreamingAssets.
    public static string AudioArg(string key)
    {
#if UNITY_IOS && !UNITY_EDITOR
        return $"{Application.streamingAssetsPath}/meditation/Audio/{key}.m4a";
#else
        return $"meditation/Audio/{key}.m4a";
#endif
    }

    // Reverse of AudioArg — extracts the song key from a native playback argument.
    public static string KeyFromAudioArg(string path) =>
        System.IO.Path.GetFileNameWithoutExtension(path);

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
    }

    public void ActivateAudioSession()
    {
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _ActivateAudioSession();
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] ActivateAudioSession failed: {e.Message}");
        }
    }

    public void Init()
    {
        LogManager.Log("[Audio] NativeMediaController.Init");
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _InitAudioSession();
            _SetupRemoteCommands();
#elif UNITY_ANDROID && !UNITY_EDITOR
            Plugin.CallStatic("init", Activity);
            // Activate the session BEFORE starting the foreground service: the service's initial
            // buildNotification() links Notification.MediaStyle to this session's token, and Android
            // silently degrades/hides a MediaStyle notification whose session was inactive at that
            // first render — it does not recover later even once SetSessionActive(true) is called
            // elsewhere (e.g. PlayMusicNative's meditation branch). init() itself creates the
            // session inactive (see MediaControllerPlugin.kt) so Home's InitAudioSessionOnly() never
            // triggers the OS-level media control; meditation must opt in explicitly here instead.
            Plugin.CallStatic("setSessionActive", true);
            Plugin.CallStatic("startForegroundService", Activity);
#endif
            LogManager.Log("[Audio][NotifDiag] NativeMediaController.Init — native show calls completed OK");
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] Init failed: {e.Message}");
        }
    }

    // Minimal init for HOME music: sets up the audio session / MediaSession and audio focus
    // but does NOT start the foreground service (Android) or register lock-screen remote
    // commands (iOS) — so no OS media bar appears. The full Init() (which does show the bar)
    // is called only when entering a meditation session.
    // Safe to call multiple times.
    public void InitAudioSessionOnly()
    {
        LogManager.Log("[Audio][NotifDiag] NativeMediaController.InitAudioSessionOnly — no-notification path");
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            // Audio session only — NOT _SetupRemoteCommands(), so no lock-screen controls.
            _InitAudioSession();
#elif UNITY_ANDROID && !UNITY_EDITOR
            // Creates the MediaSession and requests audio focus, but NOT startForegroundService,
            // so no media notification is posted. Home music calls SetSessionActive(false),
            // which keeps the MediaSession off the lock screen.
            Plugin.CallStatic("init", Activity);
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] InitAudioSessionOnly failed: {e.Message}");
        }
    }

    public void SetNowPlaying(string title, string artist, float durationSec)
    {
        LogManager.Log($"[Audio] SetNowPlaying: '{title}' by '{artist}' ({durationSec:F0}s)");
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _UpdateNowPlaying(title, artist, durationSec, 0.0);
#elif UNITY_ANDROID && !UNITY_EDITOR
            Plugin.CallStatic("setMetadata", title, artist, (long)(durationSec * 1000));
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] SetNowPlaying failed: {e.Message}");
        }
    }

    // positionSec is used on iOS to keep the lock-screen elapsed-time display accurate
    // after pause/resume; pass the current playback position in seconds.
    public void SetPlaybackState(bool isPlaying, float positionSec = 0f)
    {
        LogManager.Log($"[Audio] SetPlaybackState: {isPlaying} pos={positionSec:F1}s");
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _SetPlaybackRateWithPosition(isPlaying ? 1f : 0f, positionSec);
#elif UNITY_ANDROID && !UNITY_EDITOR
            Plugin.CallStatic("updatePlaybackState", isPlaying);
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] SetPlaybackState failed: {e.Message}");
        }
    }

    private Texture2D _lastArtworkTexture;
    private byte[] _cachedArtworkPng;

    public void SetArtwork(Texture2D texture)
    {
        if (texture == null) return;
        try
        {
            byte[] png;
            if (_lastArtworkTexture == texture && _cachedArtworkPng != null && _cachedArtworkPng.Length > 0)
            {
                png = _cachedArtworkPng;
            }
            else
            {
                png = EncodeToPNGSafe(texture);
                if (png == null || png.Length == 0)
                {
                    LogManager.LogError("[Audio] SetArtwork failed: could not encode texture to PNG");
                    return;
                }
                _lastArtworkTexture = texture;
                _cachedArtworkPng = png;
            }
            LogManager.Log($"[Audio] SetArtwork: {png.Length} bytes");
#if UNITY_IOS && !UNITY_EDITOR
            _SetArtwork(png, png.Length);
#elif UNITY_ANDROID && !UNITY_EDITOR
            Plugin.CallStatic("setArtwork", png);
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] SetArtwork failed: {e.Message}");
        }
    }

    // Compressed GPU formats (ASTC, ETC, DXT, etc.) can't be passed to EncodeToPNG directly —
    // Unity logs an error and returns null. Blit to an uncompressed RenderTexture first so
    // ReadPixels always gives us a PNG-encodable RGBA32 buffer, for any texture format.
    private static byte[] EncodeToPNGSafe(Texture2D texture)
    {
        if (!IsUncompressedFormat(texture.format))
        {
            return BlitAndEncode(texture);
        }
        var png = texture.EncodeToPNG();
        return (png != null && png.Length > 0) ? png : BlitAndEncode(texture);
    }

    private static bool IsUncompressedFormat(TextureFormat fmt)
    {
        return fmt == TextureFormat.RGB24   || fmt == TextureFormat.RGBA32  ||
               fmt == TextureFormat.ARGB32  || fmt == TextureFormat.RGB565  ||
               fmt == TextureFormat.Alpha8  || fmt == TextureFormat.BGRA32  ||
               fmt == TextureFormat.RGBAFloat || fmt == TextureFormat.RGBAHalf;
    }

    private static byte[] BlitAndEncode(Texture2D texture)
    {
        var rt = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
        Graphics.Blit(texture, rt);
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var readable = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
        readable.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        readable.Apply();
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
        var png = readable.EncodeToPNG();
        Destroy(readable);
        return png;
    }

    public void Release()
    {
        LogManager.Log("[Audio] NativeMediaController.Release");
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _CleanupRemoteCommands();
#elif UNITY_ANDROID && !UNITY_EDITOR
            MusicPlayer.CallStatic("stop");
            Plugin.CallStatic("stopForegroundService", Activity);
            Plugin.CallStatic("release");
#endif
            LogManager.Log("[Audio][NotifDiag] NativeMediaController.Release — native teardown calls completed OK");
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] Release failed: {e.Message}");
        }
    }

    public void DismissNativeUI()
    {
        LogManager.Log("[Audio] NativeMediaController.DismissNativeUI");
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _CleanupRemoteCommands();
#elif UNITY_ANDROID && !UNITY_EDITOR
            MusicPlayer.CallStatic("stop");
            Plugin.CallStatic("stopForegroundService", Activity);
            Plugin.CallStatic("release");
#endif
            LogManager.Log("[Audio][NotifDiag] NativeMediaController.DismissNativeUI — native hide calls completed OK");
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] DismissNativeUI failed: {e.Message}");
        }
    }

    // Active = true shows lock-screen controls; false hides them (home mode).
    // iOS has no MediaSession; nowPlayingInfo nil/non-nil already handles visibility.
    public void SetSessionActive(bool active)
    {
        try
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Plugin.CallStatic("setSessionActive", active);
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] SetSessionActive failed: {e.Message}");
        }
    }

    // --- Native music playback (Android) ---

    // Returns track duration in seconds, or -1 on failure.
    public float PlayMusicAsset(string assetPath)
    {
        LogManager.Log($"[Audio] PlayMusicAsset: {assetPath}");
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            return (float)_PlayMusic(assetPath);
#elif UNITY_ANDROID && !UNITY_EDITOR
            int ms = MusicPlayer.CallStatic<int>("play", assetPath);
            return ms < 0 ? -1f : ms / 1000f;
#else
            return 0f;
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] PlayMusicAsset failed: {e.Message}");
            return -1f;
        }
    }

    // Plays a track from an absolute file-system path (downloaded tracks).
    // Returns track duration in seconds, or -1 on failure.
    public float PlayMusicFile(string absolutePath)
    {
        LogManager.Log($"[Audio] PlayMusicFile: {absolutePath}");
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            // iOS _PlayMusic accepts any absolute path including persistentDataPath.
            return (float)_PlayMusic(absolutePath);
#elif UNITY_ANDROID && !UNITY_EDITOR
            int ms = MusicPlayer.CallStatic<int>("playFile", absolutePath);
            return ms < 0 ? -1f : ms / 1000f;
#else
            return 0f;
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] PlayMusicFile failed: {e.Message}");
            return -1f;
        }
    }

    // Returns the playback argument for a song: localFilePath if the song was
    // downloaded, otherwise the bundled-asset path via AudioArg.
    public static string AudioArgForSong(SongConfig song)
    {
        if (!string.IsNullOrEmpty(song.localFilePath))
            return song.localFilePath;
        return AudioArg(song.key);
    }

    public void PauseMusic()
    {
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _PauseMusic();
#elif UNITY_ANDROID && !UNITY_EDITOR
            MusicPlayer.CallStatic("pause");
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] PauseMusic failed: {e.Message}");
        }
    }

    // iOS only: whether the current native track keeps playing while the app is
    // backgrounded / screen-locked. Meditation music = true; home music = false so it
    // pauses on lock and resumes on return.
    // No-op on Android (its background behavior is driven by OnApplicationPause in C#) and
    // in the Editor.
    public void SetMusicKeepAliveInBackground(bool keepAlive)
    {
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _SetMusicKeepAliveInBackground(keepAlive);
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] SetMusicKeepAliveInBackground failed: {e.Message}");
        }
    }

    public void ResumeMusic()
    {
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _ResumeMusic();
#elif UNITY_ANDROID && !UNITY_EDITOR
            MusicPlayer.CallStatic("resume");
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] ResumeMusic failed: {e.Message}");
        }
    }

    public void StopMusic()
    {
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _StopMusic();
#elif UNITY_ANDROID && !UNITY_EDITOR
            MusicPlayer.CallStatic("stop");
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] StopMusic failed: {e.Message}");
        }
    }

    public void SeekMusic(float seconds)
    {
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _SeekMusic(seconds);
            _SetPlaybackRateWithPosition(1f, seconds);
#elif UNITY_ANDROID && !UNITY_EDITOR
            MusicPlayer.CallStatic("seekTo", Mathf.RoundToInt(seconds * 1000));
            Plugin.CallStatic("updatePlaybackPosition", (long)(seconds * 1000));
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] SeekMusic failed: {e.Message}");
        }
    }

    public float GetMusicPosition()
    {
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            return (float)_GetMusicPosition();
#elif UNITY_ANDROID && !UNITY_EDITOR
            return MusicPlayer.CallStatic<int>("getPositionMs") / 1000f;
#else
            return 0f;
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] GetMusicPosition failed: {e.Message}");
            return 0f;
        }
    }

    public void SetMusicVolume(float v)
    {
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _SetMusicVolume(v);
#elif UNITY_ANDROID && !UNITY_EDITOR
            MusicPlayer.CallStatic("setVolume", v);
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] SetMusicVolume failed: {e.Message}");
        }
    }

    // Push the full ordered playlist to native so it can skip tracks indefinitely in the
    // background without waiting for Unity. Paths and titles are pipe-delimited strings.
    // playMode matches the C# PlayMode enum: Shuffle=0, NonRepeat=1, RepeatAll=2, RepeatOne=3.
    public void SetPlaylist(string[] paths, string[] titles, int currentIndex, int playMode)
    {
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _SetPlaylistIOS(string.Join("|", paths), string.Join("|", titles), currentIndex, playMode);
#elif UNITY_ANDROID && !UNITY_EDITOR
            Plugin.CallStatic("setPlaylist",
                string.Join("|", paths),
                string.Join("|", titles),
                currentIndex,
                playMode);
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] SetPlaylist failed: {e.Message}");
        }
    }

    // Controls whether the OS media controls (lock screen / notification) expose the
    // next/previous skip buttons. Skipping is a premium feature — pass false for users
    // without an active subscription benefit so the buttons are hidden natively.
    public void SetSkipEnabled(bool enabled)
    {
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _SetSkipEnabled(enabled);
#elif UNITY_ANDROID && !UNITY_EDITOR
            Plugin.CallStatic("setSkipEnabled", enabled);
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] SetSkipEnabled failed: {e.Message}");
        }
    }

    public float GetMusicDuration()
    {
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            return (float)_GetMusicDuration();
#elif UNITY_ANDROID && !UNITY_EDITOR
            return MusicPlayer.CallStatic<int>("getDurationMs") / 1000f;
#else
            return 0f;
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] GetMusicDuration failed: {e.Message}");
            return 0f;
        }
    }

    public void PlaySfxAsset(string assetPath, float volume)
    {
        LogManager.Log($"[Audio] PlaySfxAsset: {assetPath} vol={volume}");
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _PlaySfx(assetPath, volume);
#elif UNITY_ANDROID && !UNITY_EDITOR
            SfxPlayer.CallStatic("play", assetPath, volume);
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] PlaySfxAsset failed: {e.Message}");
        }
    }

    // --- Meditation background timer ---

    // Start a native timer for the meditation session. When it fires (even while the screen
    // is locked / app backgrounded), native code stops the music and plays the completion
    // chime natively — Android via SfxPlayer, iOS via _PlaySfx — then notifies Unity.
    // sfxKey is that chime; it is resolved to a per-platform asset path via AudioArg.
    public void SetMeditationTimer(float seconds, string sfxKey)
    {
        if (seconds <= 0)
        {
            LogManager.LogWarning($"[Audio][NotifDiag] SetMeditationTimer — skipped, seconds={seconds} <= 0 (native background timer NOT armed)");
            return;
        }
        LogManager.Log($"[Audio] SetMeditationTimer: {seconds:F0}s sfx={sfxKey}");
        try
        {
            var sfxPath = AudioArg(sfxKey);
#if UNITY_IOS && !UNITY_EDITOR
            _SetMeditationTimer(seconds, sfxPath);
#elif UNITY_ANDROID && !UNITY_EDITOR
            Plugin.CallStatic("setMeditationTimer", (long)(seconds * 1000), sfxPath);
#else
            _ = sfxPath;
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] SetMeditationTimer failed: {e.Message}");
        }
    }

    public void CancelMeditationTimer()
    {
        LogManager.Log("[Audio] CancelMeditationTimer");
        try
        {
#if UNITY_IOS && !UNITY_EDITOR
            _CancelMeditationTimer();
#elif UNITY_ANDROID && !UNITY_EDITOR
            Plugin.CallStatic("cancelMeditationTimer");
#endif
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] CancelMeditationTimer failed: {e.Message}");
        }
    }

    // --- Callbacks from native via UnitySendMessage ---

    // Called by native after re-activating the AVAudioSession in the background.
    // The AudioSource may have stopped when the session was deactivated; restart it.
    void OnNativeAudioSessionReactivated(string _)
    {
        LogManager.Log("[Audio] OnNativeAudioSessionReactivated");
        try { AudioController.Instance?.EnsureAudioSourcePlaying(); }
        catch (System.Exception e) { LogManager.LogError($"[Audio] OnNativeAudioSessionReactivated failed: {e.Message}"); }
    }

    void OnNativePlay(string _)
    {
        LogManager.Log("[Audio] NativeMediaController.OnNativePlay → emitting EventKey.NativePlay then calling Resume");
        try
        {
            // Notify PopupChooseMode first so it can set isRestartSession before Resume fires.
            EventManager.Instance.Emit(EventKey.NativePlay);
            LogManager.Log("[Audio] NativeMediaController.OnNativePlay → EventKey.NativePlay emitted, now calling AudioController.Resume");
            AudioController.Instance?.Resume();
        }
        catch (System.Exception e) { LogManager.LogError($"[Audio] OnNativePlay failed: {e.Message}"); }
    }

    void OnNativePause(string _)
    {
        LogManager.Log("[Audio] OnNativePause");
        try { AudioController.Instance?.Pause(); }
        catch (System.Exception e) { LogManager.LogError($"[Audio] OnNativePause failed: {e.Message}"); }
    }

    void OnNativeNext(string _)
    {
        LogManager.Log("[Audio] OnNativeNext");
        // Skipping tracks is a premium feature — ignore system music-bar next for users
        // without an active subscription benefit.
        if (!SubscriptionService.HasBenefit()) return;
        try { AudioController.Instance?.PlayNext(); }
        catch (System.Exception e) { LogManager.LogError($"[Audio] OnNativeNext failed: {e.Message}"); }
    }

    void OnNativePrev(string _)
    {
        LogManager.Log("[Audio] OnNativePrev");
        // Skipping tracks is a premium feature — ignore system music-bar previous for users
        // without an active subscription benefit.
        if (!SubscriptionService.HasBenefit()) return;
        try { AudioController.Instance?.PlayPrevious(); }
        catch (System.Exception e) { LogManager.LogError($"[Audio] OnNativePrev failed: {e.Message}"); }
    }

    void OnNativeTogglePlayPause(string _)
    {
        LogManager.Log("[Audio] OnNativeTogglePlayPause");
        try
        {
            if (AudioController.Instance == null) return;
            if (AudioController.Instance.IsPlayingAudio())
                AudioController.Instance.Pause();
            else
                AudioController.Instance.Resume();
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[Audio] OnNativeTogglePlayPause failed: {e.Message}");
        }
    }

    void OnNativeSkippedTo(string assetPath)
    {
        LogManager.Log($"[Audio] OnNativeSkippedTo: {assetPath}");
        try { AudioController.Instance?.SyncToNativeSong(assetPath); }
        catch (System.Exception e) { LogManager.LogError($"[Audio] OnNativeSkippedTo failed: {e.Message}"); }
    }

    void OnNativeCompletion(string _)
    {
        LogManager.Log("[Audio] OnNativeCompletion");
        try { AudioController.Instance?.OnMusicCompleted(); }
        catch (System.Exception e) { LogManager.LogError($"[Audio] OnNativeCompletion failed: {e.Message}"); }
    }

    void OnNativeError(string code)
    {
        LogManager.LogError($"[Audio] OnNativeError: {code}");
    }

    void OnMeditationTimerExpired(string _)
    {
        LogManager.Log("[Audio] OnMeditationTimerExpired");
        try { EventManager.Instance.Emit(EventKey.MeditationBackgroundExpired); }
        catch (System.Exception e) { LogManager.LogError($"[Audio] OnMeditationTimerExpired failed: {e.Message}"); }
    }

    void OnNativeHomeBackgrounded(string _)
    {
        LogManager.Log("[Audio] OnNativeHomeBackgrounded");
        try { AudioController.Instance?.OnNativeBackgroundChange(true); }
        catch (System.Exception e) { LogManager.LogError($"[Audio] OnNativeHomeBackgrounded failed: {e.Message}"); }
    }

    void OnNativeHomeForeground(string _)
    {
        LogManager.Log("[Audio] OnNativeHomeForeground");
        try { AudioController.Instance?.OnNativeBackgroundChange(false); }
        catch (System.Exception e) { LogManager.LogError($"[Audio] OnNativeHomeForeground failed: {e.Message}"); }
    }

    private void OnApplicationPause(bool paused)
    {
#if (UNITY_ANDROID && !UNITY_EDITOR) || UNITY_EDITOR
        // AudioController lives on a permanent, always-active root object (not inside any
        // gameplay-scene prefab), so it can't rely on activeInHierarchy to tell home mode apart
        // from meditation. Relay unconditionally — HandleHomeBackgroundPause itself no-ops
        // while meditating (that path is instead handled directly by AudioController's own
        // OnApplicationPause).
        AudioController.Instance?.HandleHomeBackgroundPause(paused);
#endif
    }
}
