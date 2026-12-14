using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spiro.Shared;
using Spiro.Shop;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class AudioController : MonoBehaviour
{
    private static AudioController _instance;
    public static AudioController Instance => _instance;

    [Header("Audio Sources")]
    [SerializeField] private AudioSource musicSource;
    [SerializeField] private AudioSource soundSource;

    [Header("Display")]
    private AudioSlider _audioSlider;
    private Slider audioSlider => _audioSlider ? _audioSlider.Slider : null;

    // ── Native Control UI (lock screen / notification) ───────────────
    // Small icon  → app launcher icon            (set in Player Settings)
    // Song title  → SongConfig.displayName       (automatic)
    // Artist name → artistName field below
    // Thumbnail   → musicThumbnail field below   (falls back to app icon)
    // ─────────────────────────────────────────────────────────────────
    [Header("Native Control UI")]
    private string artistName = "Zen Fish";
    [SerializeField] private Texture2D musicThumbnail;

    private bool _musicEnabled = true;
    private bool _soundEnabled = true;
    public bool MusicEnabled => _musicEnabled;
    public bool SoundEnabled => _soundEnabled;

    private PlayMode _playMode = PlayMode.Shuffle;
    private float _duration = 0f;
    private float _position = 0f;
    private float _updateTimer = 0f;

    private float _meditateDuration = 0f;
    private bool _isPlaying = true;
    private bool _updatingSlider = false;
    private bool _nativeUIDismissed = false;
    private SongConfig _song;
    private List<SongConfig> _songList = new List<SongConfig>();

    // ── AI Tracking ──────────────────────────────────────────────────
    private string _aiCurrentSongKey = null;
    private float _aiSongStartTime = 0f;

    // Home-music state (replaces MainMusic)
    private bool _isMeditationMode = false;
    private bool _homeSceneStopped = false;   // true while a gameplay scene (Decor/Meditate/RandomFishTank) is active
    private bool _homeLoadingStopped = true;  // true until first HomeScene visit after login
    private bool _isInBackground = false;
    private float _backgroundEnterTime = 0f;
    // Set by InitHomeMusic() so Start() knows native is already initialized
    private bool _homeMusicInitialized = false;

    // Captured from SubscriptionService.Current.AllowPlayMusicOnBackground when meditation is
    // entered. Free users (false) get home-like behavior for meditation music: pauses on
    // background, no OS media control panel. Only users with the benefit (true) get the full
    // background-playback + media-notification experience. See docs/subscription.md.
    private bool _meditationBgAllowed = false;
    private bool MeditationNativeUIActive => _isMeditationMode && _meditationBgAllowed;

    public void SetMeditateDuration(float dur) => _meditateDuration = dur;
    public bool IsPlayingAudio() => _isPlaying;
    // The track actually loaded/playing right now — kept internal to PlayNext/PlayPrevious/
    // PlayRandomMusic/PlayMusicByName/SetNextSongByPlayMode/SyncToNativeSong, none of which write
    // back to MeditationManager.currentSong. UI that needs to reflect what's really playing
    // (e.g. MusicPopup's row highlight) must read this, not MeditationManager.currentSong.
    public SongConfig CurrentSong => _song;

    private void Awake()
    {
        // if (_instance != null && _instance != this)
        // {
        //     Destroy(gameObject);
        //     return;
        // }

        _instance = this;
        Application.runInBackground = true;
        // DontDestroyOnLoad(gameObject);
    }

    private void Start()
    {
        // EventManager.Instance.On<AudioData>(EventKey.AudioStatus, ReceiveAudioStatus);
        EventManager.Instance.On<SongConfig>(EventKey.ChangeSong, ChangeSong);
        EventManager.Instance.On(EventKey.GoMeditate, OnGoMeditate);
        // EventManager.Instance.On<string>(EventKey.AddSong, AddSong);

        if (_homeMusicInitialized)
        {
            // InitHomeMusic() already ran: native is initialized and settings loaded.
            // Re-subscribe to DownloadService (idempotent) so any completed downloads
            // since boot are reflected when the meditation screen first activates.
            if (AudioDownloadService.Instance != null)
            {
                AudioDownloadService.Instance.OnDownloadedTracksChanged -= OnDownloadedTracksChanged;
                AudioDownloadService.Instance.OnDownloadedTracksChanged += OnDownloadedTracksChanged;
            }
            if (SubscriptionService.Instance != null)
            {
                SubscriptionService.Instance.OnSubscriptionChanged -= OnSubscriptionBenefitChanged;
                SubscriptionService.Instance.OnSubscriptionChanged += OnSubscriptionBenefitChanged;
            }
            // Do NOT call Reset() — that would set _isPlaying=false and break the
            // "continue home song into meditation" check in MeditateController.Init().
        }
        else if (Spiro.Loading.LoadingSceneManager.Instance == null)
        {
            // Fallback path for standalone Editor play-in-scene when LoadingSceneManager is not
            // present. During a normal app boot via LoadingSceneManager, AudioController lives on
            // MainScene (so Start() fires on Frame 1) and LoadingSceneManager calls InitHomeMusic()
            // later in the boot sequence — skip duplicate init + ReadPixels/EncodeToPNG on Frame 1.
            StartCoroutine(SubscribeToDownloadService());
            StartCoroutine(SubscribeToSubscriptionService());
            Reset();
            Init();
            NativeMediaController.Instance.InitAudioSessionOnly();
        }

        LogManager.Log($"[Audio] Start — homeMusicInit={_homeMusicInitialized}, music={_musicEnabled}, sound={_soundEnabled}");
    }

    private void OnApplicationPause(bool paused)
    {
        // This GameObject is always active, so this fires on every background/foreground
        // transition regardless of scene — the MeditationNativeUIActive guard below is what
        // actually limits this handler to benefit-gated (background-playing) meditation. Free
        // meditation (no benefit) and home mode are both handled instead by
        // HandleHomeBackgroundPause (relayed from NativeMediaController.OnApplicationPause).
        if (!MeditationNativeUIActive) return;
        if (paused) return;

        // Meditation resume: sync position from native/AudioSource after returning from background.
        if (_isPlaying && NativeMediaController.UsesNativeMusic)
        {
            // Android: native MediaPlayer may have advanced while backgrounded.
            _position = NativeMediaController.Instance.GetMusicPosition();
            _updatingSlider = true;
            if (audioSlider) audioSlider.value = _position;
            _updatingSlider = false;
        }
        else if (_isPlaying && musicSource != null)
        {
            // iOS: re-assert Now Playing rate+position so lock screen stays accurate.
            _position = musicSource.time;
            NativeMediaController.Instance.SetPlaybackState(true, _position);
        }
    }

    private void OnDestroy()
    {
        // EventManager.Instance.Off<AudioData>(EventKey.AudioStatus, ReceiveAudioStatus);
        EventManager.Instance.Off<SongConfig>(EventKey.ChangeSong, ChangeSong);
        EventManager.Instance.Off(EventKey.GoMeditate, OnGoMeditate);
        // EventManager.Instance.Off<string>(EventKey.AddSong, AddSong);
        ScenePrefabNavigator.OnSceneChanged -= OnSceneChanged;

        if (AudioDownloadService.Instance != null)
            AudioDownloadService.Instance.OnDownloadedTracksChanged -= OnDownloadedTracksChanged;

        if (SubscriptionService.Instance != null)
            SubscriptionService.Instance.OnSubscriptionChanged -= OnSubscriptionBenefitChanged;

        NativeMediaController.Instance.Release();
        Reset();
    }

    private void Reset()
    {
        _duration = 0;
        _position = 0;
        _updateTimer = 0;
        _meditateDuration = 0;
        _isPlaying = false;

        _updatingSlider = true;
        if (audioSlider) audioSlider.value = 0;
        _updatingSlider = false;
    }

    private void Init()
    {
        _playMode = PlayMode.Shuffle;
        // Loop is driven by C# via OnMusicCompleted → SetNextSongByPlayMode (covers RepeatOne too).
        if (musicSource) musicSource.loop = false;
        if (soundSource) soundSource.loop = false;

        LoadSetting();
        ApplySetting();
        LogManager.Log($"[Audio] Init - music={_musicEnabled}, sound={_soundEnabled}");
    }

    private void LoadSetting()
    {
        var d = SaveManager.Get<SettingsSaveData>();
        _musicEnabled = d.music;
        // Settings' sound-effects toggle persists to SettingsSaveData.sound (the field the
        // SettingScene UI reads/writes). The old soundEnabled field was a stale second copy the
        // UI never wrote, so SFX ignored the toggle entirely — read the live field instead.
        _soundEnabled = d.sound;
    }

    private void ApplySetting()
    {
        // _musicEnabled is the Settings "music" toggle. It governs ALL music — both HOME
        // background music and meditation music (the toggle-off state is captured at session
        // start; a session already running isn't re-muted mid-way). See docs/music_mode_sync.md.
        bool musicAudible = _musicEnabled;
        if (NativeMediaController.UsesNativeMusic)
        {
            NativeMediaController.Instance.SetMusicVolume(musicAudible ? 1f : 0f);
        }
        else
        {
            if (musicSource) musicSource.mute = !musicAudible;
            if (soundSource) soundSource.mute = !_soundEnabled;
        }
    }

    private void Update()
    {
        if (_isPlaying && audioSlider && audioSlider.gameObject.activeInHierarchy)
        {
            // Native path: completion is delivered via OnMusicCompleted callback,
            // so no _position >= _duration check is needed here.
            if (!NativeMediaController.UsesNativeMusic && _position >= _duration)
            {
                _updateTimer = 0f;
                AdvanceToNextSong();
                return;
            }
            _updateTimer += Time.deltaTime;
            if (_updateTimer >= 1f)
            {
                _updateTimer = 0f;
                if (NativeMediaController.UsesNativeMusic)
                    _position = NativeMediaController.Instance.GetMusicPosition();
                else
                    _position += 1f;
                _updatingSlider = true;
                audioSlider.value = _position;
                _updatingSlider = false;
            }
        }
    }

    // Called from native MediaPlayer onCompletion (Android), or from Update()
    // when the Unity AudioSource path reaches end of clip.
    public void OnMusicCompleted()
    {
        if (!_isPlaying) return;
        AdvanceToNextSong();
    }

    private void AdvanceToNextSong()
    {
        SetNextSongByPlayMode();
        if (_song == null && _playMode == PlayMode.NonRepeat)
        {
            Stop();
            EventManager.Instance.Emit(EventKey.UpdateSongName, "");
            return;
        }
        PlayMusicByName();
    }

    private void PlayMusicById(int id)
    {
        var trackConfig = _songList[id];
        if (string.IsNullOrEmpty(trackConfig.key))
        {
            LogManager.LogError($"[Audio] No key found with id: {id}");
            StopMusicInternal();
            return;
        }

        PlayMusicByName(trackConfig.key);
    }

    public void UserResumeMeditate()
    {
        RefreshSongList();
        PlayRandomMusic();
    }

    public void PlayRandomMusic()
    {
        RefreshSongList();

        if (_songList.Count == 0)
        {
            LogManager.LogWarning("[Audio] PlayRandomMusic - song list is empty after refresh");
            return;
        }

        if (_song == null)
            _song = _songList[Random.Range(0, _songList.Count)];
        else
            _song = GetRandomSong();

        LogManager.Log($"[Audio] PlayRandomMusic: '{_song?.displayName}'");
        PlayMusicByName();
    }

    private void PlayMusicByName()
    {
        PlayMusicByName(_song.key);
    }

    public void PlayMusicByName(string key)
    {
        _song = _songList.Find(t => t.key == key);
        if (_song == null)
        {
            LogManager.LogError($"[Audio] PlayMusicByName — key '{key}' not in _songList (count={_songList.Count}), refreshing");
            RefreshSongList();
            _song = _songList.Find(t => t.key == key);
            if (_song == null)
            {
                LogManager.LogError($"[Audio] PlayMusicByName — key '{key}' still missing after refresh, falling back to random");
                PlayRandomMusic();
                return;
            }
        }

        bool isLocal = !string.IsNullOrEmpty(_song.localFilePath);
        LogManager.Log($"[Audio] PlayMusicByName — key='{key}' displayName='{_song.displayName}' isDownloaded={isLocal} localPath='{_song.localFilePath ?? "none"}' useNative={NativeMediaController.UsesNativeMusic}");

        // Kết thúc bài nhạc cũ (nếu có) để tính toán đúng số giây nghe bài cũ
        TrackAiMusicListenTime();

        // Đánh dấu bắt đầu bài mới
        _aiCurrentSongKey = key;
        _aiSongStartTime = Time.unscaledTime;

        EventManager.Instance.Emit(EventKey.UpdateSongName, _song.displayName);

        // The music toggle governs all music, including meditation — starting a session with
        // the toggle off plays nothing (the chosen duration still counts down normally; session
        // timing and the completion chime are independent of music playback).
        if (!_musicEnabled)
        {
            LogManager.Log("[Audio] PlayMusicByName — skipped, music disabled");
            StopMusicInternal();
            _isPlaying = false;
            return;
        }

        if (NativeMediaController.UsesNativeMusic)
        {
            PlayMusicNative(key);
        }
        else
        {
            PlayMusicUnity(key);
        }
    }

    private void PlayMusicNative(string key)
    {
        try
        {
            if (_nativeUIDismissed)
            {
                LogManager.Log($"[Audio][NotifDiag] PlayMusicNative — re-init branch: _nativeUIDismissed=true, MeditationNativeUIActive={MeditationNativeUIActive} → will call {(MeditationNativeUIActive ? "Init() (show notification)" : "InitAudioSessionOnly() (NO notification)")}");
                if (!MeditationNativeUIActive)
                {
                    // Returning to home after a session, OR a free (non-benefit) meditation
                    // session: clear the stale meditation playlist and re-init WITHOUT the
                    // foreground service / lock-screen controls, so the OS media bar stays off.
                    NativeMediaController.Instance.SetPlaylist(
                        System.Array.Empty<string>(), System.Array.Empty<string>(), 0, 0);
                    NativeMediaController.Instance.InitAudioSessionOnly();
                }
                else
                {
                    // Benefit-gated meditation (defensive — EnterMeditationMode normally already ran Init()).
                    NativeMediaController.Instance.Init();
                }
                _nativeUIDismissed = false;
            }

            float durationSec;
            if (!string.IsNullOrEmpty(_song?.localFilePath) && File.Exists(_song.localFilePath))
            {
                LogManager.Log($"[Audio] PlayMusicNative — using local file: '{_song.localFilePath}'");
                durationSec = NativeMediaController.Instance.PlayMusicFile(_song.localFilePath);
            }
            else
            {
                if (!string.IsNullOrEmpty(_song?.localFilePath))
                    LogManager.LogWarning($"[Audio] PlayMusicNative — localFilePath set but file missing ('{_song.localFilePath}'), falling back to bundled asset");
                var assetPath = NativeMediaController.AudioArg(key);
                LogManager.Log($"[Audio] PlayMusicNative — using bundled asset: '{assetPath}'");
                durationSec = NativeMediaController.Instance.PlayMusicAsset(assetPath);
            }

            if (durationSec < 0)
            {
                LogManager.LogError($"[Audio] PlayMusicNative — play returned -1 for key='{key}', aborting");
                _isPlaying = false;
                return;
            }

            _duration = Mathf.CeilToInt(durationSec);
            _position = 0f;
            if (audioSlider)
            {
                _updatingSlider = true;
                audioSlider.maxValue = _duration;
                audioSlider.value = _position;
                _updatingSlider = false;
            }
            _isPlaying = true;

            LogManager.Log($"[Audio] PlayMusicNative — OK: '{_song?.displayName}' duration={_duration}s");
            if (MeditationNativeUIActive)
            {
                // Being in meditation mode WITH the background-play benefit is itself sufficient
                // authorization to show the OS media UI — home music (and free/non-benefit
                // meditation) is already kept off via the else branch below
                // (SetSessionActive(false)), so no extra one-shot flag is needed here.
                NativeMediaController.Instance.SetSessionActive(true);
                NativeMediaController.Instance.SetNowPlaying(_song?.displayName ?? "", artistName, durationSec);
                NativeMediaController.Instance.SetPlaybackState(true);
                PushAdjacentTracksToNative();
            }
            else
            {
                // Home music, or free (non-benefit) meditation: no lock-screen controls; clear
                // playlist so native completion is a no-op (auto-advance is driven by
                // OnMusicCompleted → AdvanceToNextSong)
                NativeMediaController.Instance.SetPlaylist(
                    System.Array.Empty<string>(), System.Array.Empty<string>(), 0, 0);
                NativeMediaController.Instance.SetMusicKeepAliveInBackground(false);
                NativeMediaController.Instance.SetSessionActive(false);
            }
            EventManager.Instance.Emit<bool>(EventKey.AudioPlayStateChanged, true);
        }
        catch (System.Exception ex)
        {
            LogManager.LogError($"[Audio] PlayMusicNative EXCEPTION for key='{key}': {ex}");
            _isPlaying = false;
        }
    }

    private void PlayMusicUnity(string key)
    {
        try
        {
#if UNITY_EDITOR
            PlayEditorFakeMusic(_song);
            return;
#endif

            if (!string.IsNullOrEmpty(_song?.localFilePath) && File.Exists(_song.localFilePath))
            {
                LogManager.Log($"[Audio] PlayMusicUnity — loading from local file (coroutine): '{_song.localFilePath}'");
                StartCoroutine(PlayMusicUnityFromFile(_song, _song.localFilePath));
                return;
            }

            if (!string.IsNullOrEmpty(_song?.localFilePath))
                LogManager.LogWarning($"[Audio] PlayMusicUnity — localFilePath set but file missing ('{_song.localFilePath}'), falling back to Resources");

            var resourcePath = ResourcesPath.Audio.Meditation(key);
            LogManager.Log($"[Audio] PlayMusicUnity — loading from Resources: '{resourcePath}'");
            var clip = ResourcesLoader.LoadAudio(resourcePath);
            if (!clip)
            {
                LogManager.LogError($"[Audio] PlayMusicUnity — Resources.Load returned null for '{resourcePath}'");
                StopMusicInternal();
                return;
            }

            ApplyClipToMusicSource(_song, clip);
        }
        catch (System.Exception ex)
        {
            LogManager.LogError($"[Audio] PlayMusicUnity EXCEPTION for key='{key}': {ex}");
            _isPlaying = false;
        }
    }

#if UNITY_EDITOR
    private void PlayEditorFakeMusic(SongConfig song)
    {
        _duration = Random.Range(120, 300);
        _position = 0f;
        if (audioSlider)
        {
            _updatingSlider = true;
            audioSlider.maxValue = _duration;
            audioSlider.value = 0f;
            _updatingSlider = false;
        }
        _isPlaying = true;
        LogManager.Log($"[Audio] PlayEditorFakeMusic: '{song?.displayName}' (simulated {_duration:F0}s)");
        EventManager.Instance.Emit<bool>(EventKey.AudioPlayStateChanged, true);
    }
#endif

    private IEnumerator PlayMusicUnityFromFile(SongConfig song, string filePath)
    {
        var url = "file://" + filePath;
        LogManager.Log($"[Audio] PlayMusicUnityFromFile — begin UnityWebRequest: url='{url}'");
        using var req = UnityWebRequestMultimedia.GetAudioClip(url, AudioType.MPEG);
        yield return req.SendWebRequest();

        if (_song != song)
        {
            LogManager.Log($"[Audio] PlayMusicUnityFromFile — song changed while loading (was '{song.key}'), aborting");
            yield break;
        }

        if (req.result != UnityWebRequest.Result.Success)
        {
            LogManager.LogError($"[Audio] PlayMusicUnityFromFile — request failed for '{filePath}': result={req.result} error='{req.error}'");
            _isPlaying = false;
            yield break;
        }

        AudioClip clip = null;
        try
        {
            clip = DownloadHandlerAudioClip.GetContent(req);
        }
        catch (System.Exception ex)
        {
            LogManager.LogError($"[Audio] PlayMusicUnityFromFile — GetContent EXCEPTION for '{filePath}': {ex}");
            _isPlaying = false;
            yield break;
        }

        if (clip == null)
        {
            LogManager.LogError($"[Audio] PlayMusicUnityFromFile — clip is null after GetContent for '{filePath}'");
            _isPlaying = false;
            yield break;
        }

        LogManager.Log($"[Audio] PlayMusicUnityFromFile — clip loaded OK: '{song.displayName}' length={clip.length:F1}s");
        ApplyClipToMusicSource(song, clip);
    }

    private void ApplyClipToMusicSource(SongConfig song, AudioClip clip)
    {
        _duration = Mathf.CeilToInt(clip.length);
        _position = 0f;
        if (audioSlider)
        {
            _updatingSlider = true;
            audioSlider.maxValue = _duration;
            audioSlider.value = _position;
            _updatingSlider = false;
        }

        LogManager.Log($"[Audio] PlayMusicUnity: '{song?.displayName}' ({_duration}s)");
        if (musicSource)
        {
            musicSource.volume = 1f;
            musicSource.clip = clip;
            musicSource.Play();
        }
        _isPlaying = true;
        if (_isMeditationMode)
        {
            NativeMediaController.Instance.SetNowPlaying(song?.displayName ?? "", artistName, clip.length);
            NativeMediaController.Instance.SetPlaybackState(true);
        }
        EventManager.Instance.Emit<bool>(EventKey.AudioPlayStateChanged, true);
    }

    private void StopMusicInternal()
    {
        TrackAiMusicListenTime();

        if (NativeMediaController.UsesNativeMusic)
        {
            NativeMediaController.Instance.StopMusic();
        }
        else
        {
            musicSource.volume = 0f;
            musicSource.Stop();
            musicSource.clip = null;
        }
    }

    // Sends the full ordered playlist to native so the MediaSession callback can resolve
    // next/prev for any number of consecutive background skips without waiting for Unity.
    private void PushAdjacentTracksToNative()
    {
        if (!NativeMediaController.UsesNativeMusic || _song == null) return;

        var paths  = new string[_songList.Count];
        var titles = new string[_songList.Count];
        for (int i = 0; i < _songList.Count; i++)
        {
            paths[i]  = NativeMediaController.AudioArgForSong(_songList[i]);
            titles[i] = _songList[i].displayName;
        }

        var currentIndex = _songList.IndexOf(_song);
        LogManager.Log($"[Audio] PushAdjacentTracksToNative — {_songList.Count} tracks, currentIndex={currentIndex}, playMode={_playMode}");
        for (int i = 0; i < _songList.Count; i++)
            LogManager.Log($"[Audio] PushAdjacentTracksToNative [{i}] '{titles[i]}' → '{paths[i]}'");
        NativeMediaController.Instance.SetPlaylist(paths, titles, currentIndex, (int)_playMode);
    }

    // Called when native already started playing an adjacent track while backgrounded.
    // Syncs Unity state to the new track without restarting native playback.
    public void SyncToNativeSong(string assetPath)
    {
        var key = NativeMediaController.KeyFromAudioArg(assetPath);
        _song = _songList.Find(t => t.key == key);
        if (_song == null)
        {
            LogManager.LogError($"[Audio] SyncToNativeSong: no song for key: {key}");
            return;
        }

        var durationSec = NativeMediaController.Instance.GetMusicDuration();
        _duration = Mathf.CeilToInt(durationSec);
        _position = 0f;
        if (audioSlider)
        {
            _updatingSlider = true;
            audioSlider.maxValue = _duration;
            audioSlider.value = _position;
            _updatingSlider = false;
        }
        _isPlaying = true;

        LogManager.Log($"[Audio] SyncToNativeSong: '{_song.displayName}' ({_duration}s)");
        EventManager.Instance.Emit(EventKey.UpdateSongName, _song.displayName);
        // In-session background auto-advance: skip system UI update per meditateButton-only rule.
        if (!_isMeditationMode)
        {
            NativeMediaController.Instance.SetNowPlaying(_song.displayName, artistName, durationSec);
            NativeMediaController.Instance.SetPlaybackState(true);
        }
        PushAdjacentTracksToNative();
        EventManager.Instance.Emit<bool>(EventKey.AudioPlayStateChanged, true);
    }

    public void PlaySoundByName(string key)
    {
        if (!_soundEnabled)
        {
            LogManager.Log($"[Audio] PlaySound skipped ({key}) - sound disabled");
            return;
        }

        if (NativeMediaController.UsesNativeMusic)
        {
            // SFX also goes through native — Unity's audio engine is disabled
            // (ProjectSettings/AudioManager.asset: m_DisableAudio=1) so FMOD never owns the
            // iOS AVAudioSession (which would silence native background playback), and to
            // avoid the Android MediaPlayer stuttering from dual audio output streams.
            NativeMediaController.Instance.PlaySfxAsset(NativeMediaController.AudioArg(key), 1f);
            return;
        }

        // Editor / iOS path: Unity AudioSource.
        var clip = ResourcesLoader.LoadAudio(ResourcesPath.Audio.Meditation(key));
        if (!clip)
        {
            LogManager.LogError($"[Audio] No sound clip found with key: {key}");
            if (soundSource) { soundSource.volume = 0f; soundSource.Stop(); soundSource.clip = null; }
            return;
        }
        if (soundSource)
        {
            soundSource.volume = 1f;
            soundSource.clip = clip;
            soundSource.Play();
        }
    }

    public void Pause()
    {
        if (!_isPlaying) return;
        LogManager.Log("[Audio] Pause");
        if (NativeMediaController.UsesNativeMusic)
            NativeMediaController.Instance.PauseMusic();
        else if (musicSource)
            musicSource.Pause();
        _isPlaying = false;
        NativeMediaController.Instance.SetPlaybackState(false, _position);
        EventManager.Instance.Emit<bool>(EventKey.AudioPlayStateChanged, false);
    }

    // Ensures the Unity AudioSource is actually outputting audio.
    // Called after the AVAudioSession is reactivated in the background, or when
    // a lock-screen play command arrives but _isPlaying is already true (stale state
    // after an OS-level audio interruption stopped the source without our knowledge).
    public void EnsureAudioSourcePlaying()
    {
        if (!_isPlaying || NativeMediaController.UsesNativeMusic) return;
        if (musicSource == null || musicSource.clip == null) return;
        NativeMediaController.Instance.ActivateAudioSession();
        if (!musicSource.isPlaying)
        {
            // Prefer musicSource.time (accurate if source was paused by OS);
            // fall back to our tracked _position if time reset to 0.
            var pos = musicSource.time > 0.5f ? musicSource.time : _position;
            LogManager.Log($"[Audio] EnsureAudioSourcePlaying: restarting at {pos:F1}s");
            musicSource.time = pos;
            musicSource.Play();
            _position = pos;
            NativeMediaController.Instance.SetPlaybackState(true, pos);
        }
    }

    public void Resume()
    {
        if (_isPlaying)
        {
            // _isPlaying is true but the AudioSource may have been stopped by an OS
            // audio interruption without our Pause() being called. Restart it.
            EnsureAudioSourcePlaying();
            return;
        }
        LogManager.Log("[Audio] Resume");
        if (NativeMediaController.UsesNativeMusic)
            NativeMediaController.Instance.ResumeMusic();
        else if (musicSource)
        {
            NativeMediaController.Instance.ActivateAudioSession();
            musicSource.UnPause();
        }
        _isPlaying = true;
        NativeMediaController.Instance.SetPlaybackState(true, _position);
        EventManager.Instance.Emit<bool>(EventKey.AudioPlayStateChanged, true);
    }

    public void Stop()
    {
        LogManager.Log("[Audio] Stop");
        StopMusicInternal();
        _isPlaying = false;
        NativeMediaController.Instance.SetPlaybackState(false, 0f);
        EventManager.Instance.Emit<bool>(EventKey.AudioPlayStateChanged, false);
        Reset();
    }

    // Removes the OS media notification / lock-screen controls after the meditation session ends.
    // The next call to PlayMusicByName will restart the native service automatically.
    public void DismissNativeUI()
    {
        LogManager.Log($"[Audio][NotifDiag] DismissNativeUI — called with _isMeditationMode={_isMeditationMode}");
        NativeMediaController.Instance.DismissNativeUI();
        _nativeUIDismissed = true;
    }

    private void OnGoMeditate()
    {
        RefreshSongList();
        PushAdjacentTracksToNative();
        LogManager.Log($"[Audio] OnGoMeditate - {_songList.Count} songs loaded");
    }

    // ── Home-music API (replaces MainMusic) ──────────────────────────────────

    // Called from LoadingSceneManager during app boot (after scene preloading).
    // The gameplay scenes (Decor/Meditate/RandomFishTank) are still inactive at this point
    // so Start() hasn't run yet; this method performs the full initialization that Start()
    // would normally do.
    public void InitHomeMusic()
    {
        _homeMusicInitialized = true;
        // Reset initial state — Start() is skipped in home-init mode, but _isPlaying
        // defaults to true, which would block the first StartHomePlayback() call.
        Reset();
        ScenePrefabNavigator.OnSceneChanged += OnSceneChanged;

        // Load settings and initialize native music subsystem.
        // (Start() won't run until GamePlayScene first activates for meditation.)
        Init();
        // Home music must NOT show the OS media bar: use the session-only init (no
        // foreground service / lock-screen controls). The full Init() — which starts the
        // media notification and encodes/pushes the lock-screen artwork — is deferred to
        // EnterMeditationMode() when the user meditates.
        NativeMediaController.Instance.InitAudioSessionOnly();

        // Subscribe to download-service without a coroutine (can't StartCoroutine on
        // an inactive GameObject; AudioDownloadService already exists at this point).
        if (AudioDownloadService.Instance != null)
        {
            AudioDownloadService.Instance.OnDownloadedTracksChanged -= OnDownloadedTracksChanged;
            AudioDownloadService.Instance.OnDownloadedTracksChanged += OnDownloadedTracksChanged;
            if (AudioDownloadService.Instance.IsInitialized)
                OnDownloadedTracksChanged();
        }

        // SubscriptionService is created earlier in the boot sequence (SetupShopManagers,
        // before SetupMainMusic/InitHomeMusic), so it already exists here — no coroutine needed.
        if (SubscriptionService.Instance != null)
        {
            SubscriptionService.Instance.OnSubscriptionChanged -= OnSubscriptionBenefitChanged;
            SubscriptionService.Instance.OnSubscriptionChanged += OnSubscriptionBenefitChanged;
        }

        LogManager.Log("[Audio] InitHomeMusic");
    }

    private void OnSceneChanged(string sceneName)
    {
        if (ScenePrefabNavigator.IsGameplayScene(sceneName))
        {
            _homeSceneStopped = true;
            // Do NOT stop music here. MeditateController.Init() calls EnterMeditationMode
            // which decides whether to keep the current song or start a new one.
            // Stopping now would break the "continue home song into meditation" check.
        }
        else
        {
            // Track whether this is the first HomeScene visit after login.
            bool wasLoadingStopped = _homeLoadingStopped;
            if (sceneName == "HomeScene" && _homeLoadingStopped)
                _homeLoadingStopped = false;

            bool wasStopped = _homeSceneStopped;
            _homeSceneStopped = false;

            // Start music when returning from a gameplay scene OR on first HomeScene visit.
            // Skip if already playing (e.g., user backed out of mode selection without meditating).
            bool shouldStart = (wasStopped || wasLoadingStopped) && !_homeLoadingStopped && !_isMeditationMode;
            if (shouldStart && _musicEnabled && !_isPlaying)
                StartHomePlayback();
        }
    }

    private void StartHomePlayback()
    {
        RefreshSongList();
        if (_songList.Count == 0) return;
        PlayRandomMusic();
        LogManager.Log("[Audio] StartHomePlayback");
    }

    // Enters meditation mode. If keepCurrentSong is true, the song already playing from
    // home mode continues uninterrupted; native controls are enabled on top of it and
    // the meditation slider is synced to the current position.
    public void EnterMeditationMode(bool keepCurrentSong)
    {
        _isMeditationMode = true;
        // Capture the benefit once at session entry — free (non-benefit) users get home-like
        // behavior for the whole session (no OS media bar, pauses on background); users with
        // the benefit keep the existing background-playback + media-notification experience.
        // In Tutorial, background playback is never allowed so music pauses when screen is locked/backgrounded.
        bool isTutorial = (GameNavigationService.Instance != null && GameNavigationService.Instance.GamePlayIsTutorialV2)
                       || NewTutorialManager.IsFlowActive();
        _meditationBgAllowed = !isTutorial && SubscriptionService.Current.AllowPlayMusicOnBackground;
        // Re-apply the music toggle for this session. The toggle governs meditation music too:
        // if it's off, this keeps native music volume at 0 / musicSource muted, and the
        // PlayMusicByName gate below skips playback entirely.
        ApplySetting();
        if (_meditationBgAllowed)
        {
            // Bring up the full native media service (foreground service on Android /
            // lock-screen remote commands on iOS) — this is what shows the OS media bar, and
            // it must only appear for meditation sessions with the background-play benefit.
            // Boot only did InitAudioSessionOnly().
            NativeMediaController.Instance.Init();
            if (musicThumbnail != null)
                NativeMediaController.Instance.SetArtwork(musicThumbnail);
            NativeMediaController.Instance.SetMusicKeepAliveInBackground(true);
            LogManager.Log($"[Audio][NotifDiag] EnterMeditationMode — _isMeditationMode=true, _meditationBgAllowed=true, called NativeMediaController.Init() (show notification)");
        }
        else
        {
            // Free (non-benefit) user: meditation music behaves like home music — no OS media
            // bar, and it pauses on background (see HandleHomeBackgroundPause).
            NativeMediaController.Instance.InitAudioSessionOnly();
            NativeMediaController.Instance.SetMusicKeepAliveInBackground(false);
            LogManager.Log($"[Audio][NotifDiag] EnterMeditationMode — _isMeditationMode=true, _meditationBgAllowed=false, called InitAudioSessionOnly() (NO notification)");
        }
        _nativeUIDismissed = false;
        // Track-skipping is a premium feature — hide the OS media-bar next/previous buttons
        // for users without an active subscription benefit.
        NativeMediaController.Instance.SetSkipEnabled(SubscriptionService.HasBenefit());
        LogManager.Log($"[Audio][NotifDiag] EnterMeditationMode — _isMeditationMode=true, _nativeUIDismissed=false, called NativeMediaController.Init() (show notification)");
        LogManager.Log($"[Audio] EnterMeditationMode keepCurrentSong={keepCurrentSong} song='{_song?.displayName}'");

        if (keepCurrentSong && _isPlaying && _song != null)
        {
            // Sync actual position: _position is stale when Update() was not running
            // (audioSlider inactive on home screen while music was already playing).
            var stalePos = _position;
            if (NativeMediaController.UsesNativeMusic)
                _position = NativeMediaController.Instance.GetMusicPosition();
            else if (musicSource != null)
                _position = musicSource.time;

            LogManager.Log($"[Audio] EnterMeditationMode keepSong — stalePos={stalePos:F1}s syncedPos={_position:F1}s duration={_duration:F1}s usesNative={NativeMediaController.UsesNativeMusic} sliderActive={audioSlider?.gameObject.activeInHierarchy}");

            if (MeditationNativeUIActive)
            {
                // PushAdjacentTracksToNative must come BEFORE SetPlaybackState:
                // setPlaylist on Android resets PlaybackState to POSITION_UNKNOWN, which would
                // wipe out the correct position set by SetPlaybackState if called after it.
                PushAdjacentTracksToNative();
                NativeMediaController.Instance.SetSessionActive(true);
                NativeMediaController.Instance.SetNowPlaying(_song.displayName, artistName, _duration);
                NativeMediaController.Instance.SetPlaybackState(true, _position);
                LogManager.Log($"[Audio] EnterMeditationMode keepSong — SetPlaybackState sent pos={_position:F1}s");
            }
            else
            {
                // Free (non-benefit) user: no OS media UI — mirror PlayMusicNative's home branch
                // so native state stays consistent (no stale playlist/session).
                NativeMediaController.Instance.SetPlaylist(
                    System.Array.Empty<string>(), System.Array.Empty<string>(), 0, 0);
                NativeMediaController.Instance.SetMusicKeepAliveInBackground(false);
                NativeMediaController.Instance.SetSessionActive(false);
            }
            EventManager.Instance.Emit(EventKey.UpdateSongName, _song.displayName);
            if (audioSlider)
            {
                _updatingSlider = true;
                audioSlider.maxValue = _duration;
                audioSlider.value = _position;
                _updatingSlider = false;
            }
        }
        else if (keepCurrentSong)
        {
            // keepCurrentSong was requested (home music was playing), but _song is null —
            // RefreshSongList() (called by OnGoMeditate, which fires before this) clears _song
            // whenever the home track isn't part of the newly selected mode's list. Without this
            // fallback the block above is skipped entirely: SetSessionActive/SetNowPlaying/
            // SetPlaybackState never run, leaving the foreground-service notification shell with
            // no active session/metadata, so it never becomes visible/functional to the user.
            LogManager.Log("[Audio][NotifDiag] EnterMeditationMode — keepCurrentSong requested but _song is null, falling back to PlayRandomMusic");
            PlayRandomMusic();
        }
    }

    // Clears meditation mode. Called from MeditateController.OnDisable() — covers every way
    // the meditation screen can be left (tab-bar/back nav mid-session, not just the three
    // completion handlers that already call DismissNativeUI() explicitly). DismissNativeUI()
    // is idempotent, so calling it again here from a completion path is harmless.
    public void ExitMeditationMode()
    {
        if (!_isMeditationMode)
        {
            LogManager.LogWarning("[Audio][NotifDiag] ExitMeditationMode — guard BLOCKED (already _isMeditationMode=false), DismissNativeUI() NOT called");
            return;
        }
        LogManager.Log("[Audio][NotifDiag] ExitMeditationMode — guard passed (_isMeditationMode was true), dismissing native UI");
        _isMeditationMode = false;
        _meditationBgAllowed = false;
        // Leaving meditation: re-apply the home music toggle now that the meditation
        // audibility override no longer applies (re-mutes if the Settings toggle is off).
        ApplySetting();
        NativeMediaController.Instance.SetMusicKeepAliveInBackground(false);
        DismissNativeUI();
        LogManager.Log("[Audio] ExitMeditationMode");
    }

    // Stops home music and prevents it from resuming until the next HomeScene visit.
    // Equivalent of MainMusic.StopForLoading().
    public void StopHomeMusicForLoading()
    {
        _homeLoadingStopped = true;
        _homeSceneStopped = false;
        if (!_isMeditationMode) Stop();
        LogManager.Log("[Audio] StopHomeMusicForLoading");
    }

    // Called from SettingSceneManager when the music toggle changes.
    public void SetHomeMusicEnabled(bool enabled)
    {
        _musicEnabled = enabled;
        ApplySetting();
        if (enabled)
        {
            if (!_homeSceneStopped && !_homeLoadingStopped && !_isMeditationMode)
                StartHomePlayback();
        }
        else if (!_isMeditationMode)
        {
            Stop();
        }
        LogManager.Log($"[Audio] SetHomeMusicEnabled: {enabled}");
    }

    // Called from SettingSceneManager when the sound-effects toggle changes. Mirrors
    // SetHomeMusicEnabled: update the live flag and re-apply so the change takes effect
    // immediately (ApplySetting mutes soundSource in the Editor; on device PlaySoundByName
    // gates on _soundEnabled before each SFX plays).
    public void SetSoundEnabled(bool enabled)
    {
        _soundEnabled = enabled;
        ApplySetting();
        LogManager.Log($"[Audio] SetSoundEnabled: {enabled}");
    }

    // Called unconditionally by NativeMediaController.OnApplicationPause on Android — this
    // GameObject lives on a permanent, always-active root object (not inside any gameplay-scene
    // prefab), so it can't gate the relay on activeInHierarchy. The MeditationNativeUIActive guard
    // below is what actually distinguishes "should pause on background" (home mode, and free/
    // non-benefit meditation) from benefit-gated meditation (handled instead by this class's own
    // OnApplicationPause, which keeps playing in the background).
    public void HandleHomeBackgroundPause(bool paused)
    {
        if (MeditationNativeUIActive) return;
        if (paused)
        {
            if (!_isPlaying || _homeLoadingStopped) return;
            _isInBackground = true;
            _backgroundEnterTime = Time.time;
            if (NativeMediaController.UsesNativeMusic)
                NativeMediaController.Instance.PauseMusic();
            else if (musicSource)
                musicSource.Pause();
            LogManager.Log("[Audio] HandleHomeBackgroundPause: paused home music");
        }
        else
        {
            if (!_isInBackground) return;
            _isInBackground = false;
            // Resume only if the music toggle is on — mirrors ApplySetting()'s
            // musicAudible = _musicEnabled. (With the toggle off, music never started this
            // session, so _isPlaying is already false and this branch is skipped anyway.)
            if (_isPlaying && _musicEnabled)
            {
                if (NativeMediaController.UsesNativeMusic)
                    NativeMediaController.Instance.ResumeMusic();
                else if (musicSource)
                    musicSource.UnPause();
                LogManager.Log("[Audio] HandleHomeBackgroundPause: resumed home music");
            }
        }
    }

    // Relay for iOS native background/foreground callbacks (from NativeMediaController).
    public void OnNativeBackgroundChange(bool isBackground)
    {
        if (MeditationNativeUIActive) return;
        if (isBackground)
        {
            if (_isInBackground) return;
            _isInBackground = true;
            _backgroundEnterTime = Time.time;
            LogManager.Log("[Audio] OnNativeBackgroundChange: entered background (home mode)");
        }
        else
        {
            if (!_isInBackground) return;
            _isInBackground = false;
            LogManager.Log("[Audio] OnNativeBackgroundChange: returned to foreground (home mode)");
        }
    }

    private IEnumerator SubscribeToDownloadService()
    {
        // AudioDownloadService is created dynamically by LoadingSceneManager, so it may not
        // exist yet when AudioController.Start() runs. Wait until the instance is ready.
        yield return new WaitUntil(() => AudioDownloadService.Instance != null);
        AudioDownloadService.Instance.OnDownloadedTracksChanged += OnDownloadedTracksChanged;
        LogManager.Log($"[Audio] AudioController — subscribed to OnDownloadedTracksChanged (isInitialized={AudioDownloadService.Instance.IsInitialized})");
        // If Initialize() already completed before we subscribed, we missed the event — sync now.
        if (AudioDownloadService.Instance.IsInitialized)
        {
            LogManager.Log("[Audio] AudioController — service already initialized, syncing downloaded tracks now");
            OnDownloadedTracksChanged();
        }
    }

    private void OnDownloadedTracksChanged()
    {
        LogManager.Log("[Audio] OnDownloadedTracksChanged — rebuilding song list from downloaded tracks");
        try
        {
            var downloaded = AudioDownloadService.Instance?.BuildSongConfigs();
            int dlCount = downloaded?.Count ?? 0;
            LogManager.Log($"[Audio] OnDownloadedTracksChanged — BuildSongConfigs returned {dlCount} songs");
            MeditationManager.Instance.RefreshDownloadedSongs(downloaded);
            RefreshSongList();
            PushAdjacentTracksToNative();
            LogManager.Log($"[Audio] OnDownloadedTracksChanged — done, _songList now has {_songList.Count} songs, currentSong='{_song?.key ?? "null"}'");
        }
        catch (System.Exception ex)
        {
            LogManager.LogError($"[Audio] OnDownloadedTracksChanged EXCEPTION: {ex}");
        }
    }

    private IEnumerator SubscribeToSubscriptionService()
    {
        // SubscriptionService is created dynamically by LoadingSceneManager, so it may not
        // exist yet when AudioController.Start() runs. Wait until the instance is ready.
        yield return new WaitUntil(() => SubscriptionService.Instance != null);
        SubscriptionService.Instance.OnSubscriptionChanged -= OnSubscriptionBenefitChanged;
        SubscriptionService.Instance.OnSubscriptionChanged += OnSubscriptionBenefitChanged;
    }

    // Downloaded (non-built-in) tracks drop out of MeditationManager's available song list the
    // instant a subscription/premium benefit lapses (SubscriptionService.Current.CanUseDownloadMusic) —
    // rebuild _songList so a free user's list/current song reflect that immediately.
    private void OnSubscriptionBenefitChanged(bool hasBenefit)
    {
        LogManager.Log($"[Audio] OnSubscriptionBenefitChanged — hasBenefit={hasBenefit}, refreshing song list");
        RefreshSongList();
        PushAdjacentTracksToNative();
    }

    private void RefreshSongList()
    {
        try
        {
            _songList.Clear();
            var tracks = MeditationManager.Instance.GetTracksForCurrentMode(showAllIfAutoPlay: false);
            foreach (var track in tracks)
                _songList.Add(track);

            // If current song was removed (e.g. its local file was deleted), clear it.
            if (_song != null)
            {
                var refreshed = _songList.Find(t => t.key == _song.key);
                if (refreshed == null)
                {
                    LogManager.Log($"[Audio] RefreshSongList — current song '{_song.key}' no longer in list, clearing");
                    _song = null;
                }
                else
                {
                    // Update song reference so localFilePath stays in sync after delete/re-download.
                    bool pathChanged = refreshed.localFilePath != _song.localFilePath;
                    _song = refreshed;
                    if (pathChanged)
                        LogManager.Log($"[Audio] RefreshSongList — updated localFilePath for '{_song.key}': '{_song.localFilePath}'");
                }
            }

            // Discard an explicitly-picked song from a different mode.
            var currentSong = MeditationManager.Instance.currentSong;
            if (currentSong != null && _songList.Find(t => t.key == currentSong.key) == null)
            {
                LogManager.Log($"[Audio] RefreshSongList — MeditationManager.currentSong '{currentSong.key}' not in list, clearing");
                MeditationManager.Instance.ClearCurrentSong();
            }

            LogManager.Log($"[Audio] RefreshSongList — {_songList.Count} songs: [{string.Join(", ", _songList.Select(s => (s.localFilePath != null ? "DL:" : "") + s.key))}]");
        }
        catch (System.Exception ex)
        {
            LogManager.LogError($"[Audio] RefreshSongList EXCEPTION: {ex}");
        }
    }

    private void ChangeSong(SongConfig songConfig)
    {
        LogManager.Log($"[Audio] ChangeSong: '{songConfig?.displayName}'");
        _song = songConfig;
        // Stop() emits AudioPlayStateChanged(false); normally the following PlayMusicByName emits
        // (true) once the new track starts, which cancels it (HideChooseMode). With the music
        // toggle off, PlayMusicByName skips playback and never emits (true), so that stray (false)
        // would pop the meditation pause popup (ChooseMode) even though nothing is/was playing.
        // Skip the Stop() when music is disabled — PlayMusicByName still refreshes _song and the
        // song-name label, then no-ops the actual playback.
        if (_musicEnabled) Stop();
        PlayMusicByName();
    }

    // Called by AudioSlider.OnEnable() so the slider in the current scene can drive/display
    // playback without AudioController holding an Inspector-assigned reference to it.
    public void RegisterAudioSlider(AudioSlider slider)
    {
        _audioSlider = slider;
        audioSlider.onValueChanged.AddListener(OnProgressChanged);

        _updatingSlider = true;
        audioSlider.maxValue = _duration;
        audioSlider.value = _position;
        _updatingSlider = false;
    }

    // Called by AudioSlider.OnDisable() when it leaves the hierarchy (screen swapped out).
    public void UnregisterAudioSlider(AudioSlider slider)
    {
        if (_audioSlider != slider) return;
        audioSlider.onValueChanged.RemoveListener(OnProgressChanged);
        _audioSlider = null;
    }

    private void OnProgressChanged(float value)
    {
        if (_updatingSlider) return;
        var sec = Mathf.FloorToInt(value);
        _position = sec;
        if (NativeMediaController.UsesNativeMusic)
            NativeMediaController.Instance.SeekMusic(_position);
        else if (musicSource)
            musicSource.time = _position;
        if (audioSlider)
            audioSlider.value = value;
    }

    private SongConfig GetRandomSong()
    {
        if (_songList.Count <= 1)
            return _songList.Count == 1 ? _songList[0] : _song;

        // _song can be null here (e.g. RefreshSongList cleared it because the previous song
        // isn't in the current mode's list) — skip the "avoid repeating current song" check
        // in that case instead of dereferencing a null _song.key.
        if (_song == null)
            return _songList[Random.Range(0, _songList.Count)];

        SongConfig randomSong;
        do
        {
            randomSong = _songList[Random.Range(0, _songList.Count)];
        }
        while (randomSong.key == _song.key);

        return randomSong;
    }

    public void PlayPrevious()
    {
        if (_playMode == PlayMode.RepeatOne) return;
        var index = _songList.IndexOf(_song);
        if (_playMode == PlayMode.NonRepeat && index <= 0) return;
        var prev = index <= 0 ? _songList.Count - 1 : index - 1;
        LogManager.Log($"[Audio] PlayPrevious: {index} -> {prev}");
        PlayMusicById(prev);
    }

    public void PlayNext()
    {
        if (_playMode == PlayMode.RepeatOne) return;
        var index = _songList.IndexOf(_song);
        if (_playMode == PlayMode.NonRepeat && index >= _songList.Count - 1) return;
        if (_playMode == PlayMode.Shuffle)
        {
            _song = GetRandomSong();
            LogManager.Log($"[Audio] PlayNext (Shuffle): '{_song?.displayName}'");
            PlayMusicByName();
            return;
        }
        int next = (index + 1) % _songList.Count;
        LogManager.Log($"[Audio] PlayNext: {index} -> {next}");
        PlayMusicById(next);
    }

    public void SetPlayMode(PlayMode mode)
    {
        LogManager.Log($"[Audio] SetPlayMode: {mode}");
        _playMode = mode;
        if (_isMeditationMode)
            PushAdjacentTracksToNative();
    }

    private void SetNextSongByPlayMode()
    {
        var index = _songList.IndexOf(_song);
        var next = (index + 1) % _songList.Count;

        switch (_playMode)
        {
            case PlayMode.Shuffle:
                _song = GetRandomSong();
                break;
            case PlayMode.NonRepeat:
                if (index >= _songList.Count - 1)
                {
                    _song = null;
                }
                else
                {
                    _song = _songList[next];
                }
                break;
            case PlayMode.RepeatAll:
                _song = _songList[next];
                break;
            case PlayMode.RepeatOne:
                // Keep the same song
                break;
        }
        LogManager.Log($"[Audio] SetNextSongByPlayMode ({_playMode}): -> '{_song?.displayName}'");
    }

    private void TrackAiMusicListenTime()
    {
        if (!string.IsNullOrEmpty(_aiCurrentSongKey))
        {
            float listenDuration = Time.unscaledTime - _aiSongStartTime;
            if (listenDuration > 0)
            {
                Spiro.Meditation.AiMeditationService.Instance.TrackMusicPlayed(_aiCurrentSongKey, listenDuration);
            }
            _aiCurrentSongKey = null;
        }
    }
}
