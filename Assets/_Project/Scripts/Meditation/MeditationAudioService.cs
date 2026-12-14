using System;
using System.Collections;
using System.Collections.Generic;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Meditation
{
    /// <summary>
    /// Lightweight audio service for the Meditation scene.
    ///
    /// Mirrors the subset of AudioPlayerService.ts used by
    /// MeditationCommunicateService (play, pause, resume, stop, seek,
    /// playlist mode, earphone-pause callback, status callback).
    ///
    /// Attach to a persistent GameObject (e.g. "Managers") – or instantiate it as
    /// a child of MeditationCommunicateService's GameObject.
    ///
    /// Implementation notes
    /// ─────────────────────
    /// • Wire the AudioSource field in the Inspector (or let Awake add one).
    /// • Replace the stub bodies with your actual audio pipeline (AudioSource,
    ///   FMOD, Unity Audio Mixer, etc.).
    /// • The _statusUpdateInterval coroutine fires OnStatusUpdate every second
    ///   while audio is playing, matching the TypeScript interval behaviour.
    /// </summary>
    public class MeditationAudioService : MonoBehaviour
    {
        public static MeditationAudioService Instance { get; private set; }

        // ── Inspector ─────────────────────────────────────────────────────────
        [Header("Audio Source")]
        public AudioSource AudioSource;

        // ── Events ────────────────────────────────────────────────────────────

        /// <summary>Fired every ~1 second while audio is playing (mirrors _statusUpdateCallback).</summary>
        public event Action<MeditationAudioStatus> OnStatusUpdate;

        /// <summary>Fired when the earphone is unplugged / autopause triggers.</summary>
        public event Action<bool> OnEarphonePauseToggle;

        /// <summary>Fired when an audio error occurs.</summary>
        public event Action<string> OnAudioError;

        // ── Internal state ────────────────────────────────────────────────────
        private List<string> _playlist      = new();
        private int          _currentIndex  = 0;
        private bool         _isPlaylistMode = false;
        private string       _playMode      = "0";
        private float        _sessionDuration = -1f; // -1 = unlimited
        private float        _sessionStart    = 0f;
        private bool         _initialized     = false;
        private List<string> _downloadedTracks = new();

        // ── Keys ──────────────────────────────────────────────────────────────
        // PlayMode now persisted via MeditationSaveData.playMode

        // ── Lifecycle ─────────────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            if (AudioSource == null)
                AudioSource = gameObject.AddComponent<AudioSource>();

            _playMode = SaveManager.Get<MeditationSaveData>().playMode;
        }

        private void OnEnable()
        {
            StartCoroutine(StatusUpdateLoop());
        }

        private void OnDisable()
        {
            StopAllCoroutines();
        }

        // ── Status loop (mirrors _statusUpdateInterval in TS) ─────────────────

        private IEnumerator StatusUpdateLoop()
        {
            while (true)
            {
                yield return new WaitForSeconds(1f);
                if (AudioSource != null && AudioSource.isPlaying)
                    OnStatusUpdate?.Invoke(GetStatus());
            }
        }

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>
        /// Play an audio clip by asset key / file name.
        /// Mirrors playAudioFromPlaylist(audioName, duration).
        /// </summary>
        public void PlayAudio(string audioName, float duration = -1f)
        {
            _sessionDuration = duration;
            _sessionStart    = Time.realtimeSinceStartup;

            // TODO: load clip from Resources / Addressables and assign to AudioSource
            var clip = ResourcesLoader.LoadAudio(ResourcesPath.Audio.Track(audioName));
            if (clip == null)
            {
                LogManager.LogWarning($"[MeditationAudioService] Clip not found: {audioName}");
                OnAudioError?.Invoke($"Clip not found: {audioName}");
                return;
            }
            AudioSource.clip = clip;
            AudioSource.Play();

            LogManager.Log($"[MeditationAudioService] Playing: {audioName}  duration limit: {duration}s");

            if (duration > 0)
                StartCoroutine(AutoStopAfter(duration));
        }

        /// <summary>Pause playback. Mirrors pauseAudio().</summary>
        public void PauseAudio()
        {
            if (AudioSource == null) return;
            AudioSource.Pause();
            OnStatusUpdate?.Invoke(GetStatus());
            LogManager.Log("[MeditationAudioService] Paused.");
        }

        /// <summary>Resume playback. Mirrors resumeAudio().</summary>
        public void ResumeAudio()
        {
            if (AudioSource == null) return;
            AudioSource.UnPause();
            OnStatusUpdate?.Invoke(GetStatus());
            LogManager.Log("[MeditationAudioService] Resumed.");
        }

        /// <summary>Stop playback. Mirrors stopAudio().</summary>
        public void StopAudio()
        {
            if (AudioSource == null) return;
            AudioSource.Stop();
            OnStatusUpdate?.Invoke(GetStatus());
            LogManager.Log("[MeditationAudioService] Stopped.");
        }

        /// <summary>Seek to position in seconds. Mirrors seekTo(position).</summary>
        public void SeekTo(float positionSeconds)
        {
            if (AudioSource == null || AudioSource.clip == null) return;
            AudioSource.time = Mathf.Clamp(positionSeconds, 0f, AudioSource.clip.length);
            LogManager.Log($"[MeditationAudioService] Seeked to {positionSeconds}s");
        }

        /// <summary>
        /// Get the current playback status.
        /// Mirrors getStatus() in AudioPlayerService.ts.
        /// </summary>
        public MeditationAudioStatus GetStatus()
        {
            bool hasClip = AudioSource != null && AudioSource.clip != null;
            return new MeditationAudioStatus
            {
                isPlaying   = AudioSource != null && AudioSource.isPlaying,
                position    = hasClip ? AudioSource.time : 0f,
                duration    = hasClip ? AudioSource.clip.length : 0f,
                currentFile = hasClip ? AudioSource.clip.name : null,
                name        = hasClip ? AudioSource.clip.name : null,
            };
        }

        // ── Playlist ──────────────────────────────────────────────────────────

        /// <summary>
        /// Update playback mode and optional playlist.
        /// Mirrors updatePlayMode({ mode, playList }) in AudioPlayerService.ts.
        /// </summary>
        public void UpdatePlayMode(string mode, string[] playList)
        {
            _playMode = mode ?? "0";
            var d = SaveManager.Get<MeditationSaveData>();
            d.playMode = _playMode;
            SaveManager.Save(d);

            if (playList != null && playList.Length > 0)
            {
                _playlist      = new List<string>(playList);
                _currentIndex  = 0;
                _isPlaylistMode = true;
            }
            LogManager.Log($"[MeditationAudioService] PlayMode={_playMode}  playlist={_playlist.Count} tracks");
        }

        /// <summary>Play next track in playlist. Mirrors playNext().</summary>
        public void PlayNext()
        {
            if (_playlist.Count == 0) return;
            _currentIndex = (_currentIndex + 1) % _playlist.Count;
            PlayAudio(_playlist[_currentIndex]);
        }

        /// <summary>Play previous track in playlist. Mirrors playPrevious().</summary>
        public void PlayPrevious()
        {
            if (_playlist.Count == 0) return;
            _currentIndex = (_currentIndex - 1 + _playlist.Count) % _playlist.Count;
            PlayAudio(_playlist[_currentIndex]);
        }

        /// <summary>Current zero-based playlist index.</summary>
        public int CurrentIndex => _currentIndex;

        /// <summary>All tracks in the current playlist.</summary>
        public List<string> GetPlaylist() => new List<string>(_playlist);

        // ── Downloaded tracks ─────────────────────────────────────────────────

        /// <summary>Register a downloaded audio key. Mirrors addDownloadedTracks().</summary>
        public void AddDownloadedTrack(string audioKey)
        {
            if (!_downloadedTracks.Contains(audioKey))
                _downloadedTracks.Add(audioKey);
        }

        /// <summary>Returns all registered downloaded track keys.</summary>
        public List<string> GetDownloadedTracks() => new List<string>(_downloadedTracks);

        // ── Earphone simulation ───────────────────────────────────────────────

        /// <summary>
        /// Call this when earphone is plugged/unplugged to simulate the earphone
        /// pause toggle that TS code sends to the game.
        /// </summary>
        public void SimulateEarphonePause(bool paused)
        {
            OnEarphonePauseToggle?.Invoke(paused);
        }

        // ── Private helpers ───────────────────────────────────────────────────

        private IEnumerator AutoStopAfter(float seconds)
        {
            yield return new WaitForSeconds(seconds);
            if (AudioSource != null && AudioSource.isPlaying)
            {
                StopAudio();
                LogManager.Log("[MeditationAudioService] Auto-stopped after session duration.");
            }
        }
    }
}

