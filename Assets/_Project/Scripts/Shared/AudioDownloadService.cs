using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;

namespace Spiro.Shared
{
    public class DownloadTrackConfig
    {
        public int    Id          { get; set; }
        public string Key         { get; set; }
        public string DisplayName { get; set; }
        public int    IconId      { get; set; }
        public bool   IsDownloaded { get; set; }
        public string Mode          { get; set; }
        public string SecondaryMode { get; set; }
        public float? Duration      { get; set; }
        public string Size        { get; set; }
        public int?   Tempo       { get; set; }
    }

    /// <summary>
    /// Manages downloading and caching audio tracks from the server.
    /// Mirrors AudioDownloadService.ts from the React Native source.
    ///
    /// Init: LoadingSceneManager calls InitAsync() then Initialize() (fire-and-forget) during boot.
    /// Access: AudioDownloadService.Instance
    /// </summary>
    public class AudioDownloadService
    {
        public static AudioDownloadService Instance { get; private set; }

        public bool IsInitialized => _isInitialized;

        private const string AudioExt = ".m4a";

        private readonly HashSet<string>  _downloadedFiles = new();
        private          string           _audioDirectory;
        private          bool             _isInitialized;
        private          List<AudioConfig> _audioConfig      = new();

        // Keyed by audioKey while that track's download Task is running. Two jobs:
        //  1. Dedupe — a repeat request for a key already downloading hands back the same Task instead
        //     of starting a second concurrent writer to the same file (e.g. a re-tap, including after
        //     the music popup was closed and reopened mid-download).
        //  2. State — lets the UI ask what's still downloading (IsDownloading) so it can restore the
        //     in-progress visual when the popup reopens mid-download.
        // Mutated only on the Unity main thread (same as _downloadedFiles), so a plain Dictionary is safe.
        private readonly Dictionary<string, Task<string>> _inFlight = new();

        /// <summary>Fired after downloads, deletes, or initialization so listeners can refresh their song lists.</summary>
        public event Action OnDownloadedTracksChanged;

        // >0 while a caller has an explicit batch open (see BeginBatch). Every listener of
        // OnDownloadedTracksChanged does a full rebuild — AudioController re-runs BuildSongConfigs,
        // rebuilds its song list and re-pushes the whole native playlist — so firing it once per
        // track during a "download all" is O(n²) main-thread work and visibly hitches the UI.
        private int _batchDepth;
        private bool _batchHadChange;

        /// <summary>
        /// Suppresses OnDownloadedTracksChanged until the matching <see cref="EndBatch"/>, then
        /// fires it once if anything actually changed. Use around any loop that downloads or deletes
        /// several tracks; always pair it in a finally block. Nestable.
        /// </summary>
        public void BeginBatch() => _batchDepth++;

        /// <summary>Closes a <see cref="BeginBatch"/> scope, firing one coalesced change event.</summary>
        public void EndBatch()
        {
            if (_batchDepth == 0) return;
            _batchDepth--;
            if (_batchDepth > 0 || !_batchHadChange) return;
            _batchHadChange = false;
            OnDownloadedTracksChanged?.Invoke();
        }

        private void RaiseDownloadedTracksChanged()
        {
            if (_batchDepth > 0)
            {
                _batchHadChange = true;
                return;
            }
            OnDownloadedTracksChanged?.Invoke();
        }

        public UniTask InitAsync()
        {
            Instance = this;
            _audioDirectory = Path.Combine(Application.persistentDataPath, "audio");
            return UniTask.CompletedTask;
        }

        // ── Init ─────────────────────────────────────────────────────────────────

        public async UniTask Initialize()
        {
            if (_isInitialized)
            {
                LogManager.Log("[Audio] DownloadService.Initialize skipped — already initialized");
                return;
            }
            try
            {
                if (!Directory.Exists(_audioDirectory))
                {
                    Directory.CreateDirectory(_audioDirectory);
                    LogManager.Log("[Audio] DownloadService — created audio directory");
                }

                await LoadAudioConfig();
                ScanDownloadedFiles();
                _isInitialized = true;
                LogManager.Log($"[Audio] DownloadService.Initialize complete — configTracks={_audioConfig.Count}, downloadedFiles={_downloadedFiles.Count}");
                RaiseDownloadedTracksChanged();
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[Audio] DownloadService.Initialize FAILED: {ex}");
                throw;
            }
        }

        // ── Public API ────────────────────────────────────────────────────────────

        /// <summary>Returns keys of all locally downloaded tracks.</summary>
        public HashSet<string> GetAllDownloadedAudio()
        {
            if (!_isInitialized)
                LogManager.LogWarning("[Audio] DownloadService.GetAllDownloadedAudio called before initialization");
            return _downloadedFiles;
        }

        /// <summary>Returns the local file path for a downloaded track, or null if not downloaded.</summary>
        public string GetAudioUri(string audioKey)
        {
            if (_downloadedFiles.Contains(audioKey))
                return GetFilePath(audioKey);
            return null;
        }

        /// <summary>Returns the local path, downloading first if needed.</summary>
        public async Task<string> GetOrDownloadAudioUri(string audioKey)
        {
            var filePath = GetFilePath(audioKey);
            if (File.Exists(filePath))
                return filePath;

            LogManager.Log($"[Audio] DownloadService.GetOrDownload — not cached, downloading: {audioKey}");
            return await DownloadAudio(audioKey);
        }

        /// <summary>Force-downloads a track even if already cached.</summary>
        public Task<string> Download(string audioKey)
            => DownloadAudio(audioKey);

        /// <summary>True if the track has been downloaded to disk.</summary>
        public bool IsDownloaded(string audioKey)
            => _downloadedFiles.Contains(audioKey);

        /// <summary>True while a download for this track is currently running (not yet finished/failed).</summary>
        public bool IsDownloading(string audioKey)
            => _inFlight.ContainsKey(audioKey);

        /// <summary>Deletes a single downloaded track from disk. Returns false on error.</summary>
        public bool DeleteAudio(string audioKey)
        {
            LogManager.Log($"[Audio] DownloadService.Delete — key={audioKey}");
            try
            {
                var filePath = GetFilePath(audioKey);
                bool existed = File.Exists(filePath);
                if (existed)
                    File.Delete(filePath);
                _downloadedFiles.Remove(audioKey);
                LogManager.Log($"[Audio] DownloadService.Delete OK — key={audioKey}, fileExisted={existed}, remaining={_downloadedFiles.Count}");
                RaiseDownloadedTracksChanged();
                return true;
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[Audio] DownloadService.Delete FAILED — key={audioKey}: {ex}");
                return false;
            }
        }

        /// <summary>Deletes all downloaded tracks from disk. Returns false on error.</summary>
        public bool DeleteAllAudio()
        {
            LogManager.Log($"[Audio] DownloadService.DeleteAll — count={_downloadedFiles.Count}");
            try
            {
                int deleted = 0;
                foreach (var key in new HashSet<string>(_downloadedFiles))
                {
                    var filePath = GetFilePath(key);
                    if (File.Exists(filePath)) { File.Delete(filePath); deleted++; }
                }
                var count = _downloadedFiles.Count;
                _downloadedFiles.Clear();
                LogManager.Log($"[Audio] DownloadService.DeleteAll OK — removedFromDisk={deleted}, clearedFromIndex={count}");
                RaiseDownloadedTracksChanged();
                return true;
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[Audio] DownloadService.DeleteAll FAILED: {ex}");
                return false;
            }
        }

        /// <summary>Returns the full audio config list, fetching from API if cache is empty.</summary>
        public async Task<List<AudioConfig>> GetAudioConfig()
        {
            if (_audioConfig.Count > 0)
                return _audioConfig;
            await LoadAudioConfig();
            return _audioConfig;
        }

        /// <summary>
        /// Re-fetches the audio config from the server when it is empty.
        /// Call this after login so that a config fetch that failed before the user
        /// had credentials (first-launch race) is retried with valid credentials.
        /// </summary>
        public async UniTask RefreshConfig()
        {
            if (_audioConfig.Count > 0) return;
            LogManager.Log("[Audio] DownloadService.RefreshConfig — retrying config fetch after login");
            await LoadAudioConfig();
            if (_audioConfig.Count > 0)
            {
                LogManager.Log($"[Audio] DownloadService.RefreshConfig — loaded {_audioConfig.Count} tracks");
                RaiseDownloadedTracksChanged();
            }
            else
            {
                LogManager.LogWarning("[Audio] DownloadService.RefreshConfig — still no config after retry");
            }
        }

        /// <summary>Returns only tracks that have not yet been downloaded.</summary>
        public async Task<List<AudioConfig>> GetDownloadableAudioConfig()
        {
            await GetAudioConfig();
            return _audioConfig.FindAll(c => !_downloadedFiles.Contains(c.Key));
        }

        /// <summary>
        /// Returns a flat list of all tracks with download state.
        /// Includes config tracks (for download) plus any locally-downloaded files
        /// that are no longer in the server config (still playable and deletable).
        /// </summary>
        public List<DownloadTrackConfig> GetDownloadTracks()
        {
            var result     = new List<DownloadTrackConfig>();
            var configKeys = new HashSet<string>();

            foreach (var audio in _audioConfig)
            {
                configKeys.Add(audio.Key);
                result.Add(new DownloadTrackConfig
                {
                    Id            = audio.Id,
                    Key           = audio.Key,
                    DisplayName   = audio.DisplayName,
                    IconId        = audio.Id,
                    IsDownloaded  = _downloadedFiles.Contains(audio.Key),
                    Mode          = audio.Mode,
                    SecondaryMode = audio.SecondaryMode,
                    Duration      = audio.Duration,
                    Size          = audio.Size,
                    Tempo         = audio.Tempo,
                });
            }

            // Include locally-downloaded files that were removed from the server config.
            // Config is only used for downloading; local files remain valid until explicitly deleted.
            foreach (var key in _downloadedFiles)
            {
                if (configKeys.Contains(key)) continue;
                result.Add(new DownloadTrackConfig
                {
                    Id            = 0,
                    Key           = key,
                    DisplayName   = key,
                    IconId        = 0,
                    IsDownloaded  = true,
                    Mode          = "",
                    SecondaryMode = null,
                    Duration      = null,
                    Size          = null,
                });
            }

            return result;
        }

        /// <summary>Downloads a track and returns its local path.</summary>
        public Task<string> DownloadTrack(string audioKey)
        {
            LogManager.Log($"[Audio] DownloadService.DownloadTrack — key={audioKey}");
            return DownloadAudio(audioKey);
        }

        // ── Song config bridge ────────────────────────────────────────────────────

        /// <summary>
        /// Builds a SongConfig list for all currently downloaded tracks.
        /// Uses AudioConfig metadata (mode, display name) when available.
        /// Tracks not in the server config get a Calm fallback mode.
        /// </summary>
        public List<SongConfig> BuildSongConfigs()
        {
            var result = new List<SongConfig>();
            var missingFiles = new List<string>();

            foreach (var key in _downloadedFiles)
            {
                var filePath = GetFilePath(key);
                if (!File.Exists(filePath))
                {
                    missingFiles.Add(key);
                    continue;
                }

                // Deliberately no per-track log here: Debug.Log captures a stack trace on every
                // call, so logging one line per track turned this O(n) helper into a measurable
                // main-thread stall once a user had a few dozen tracks. The summary line below
                // covers the same information in aggregate.
                result.Add(MakeSongConfig(key, filePath));
            }

            if (missingFiles.Count > 0)
                LogManager.LogWarning($"[Audio] DownloadService.BuildSongConfigs — {missingFiles.Count} keys in index but file missing on disk: [{string.Join(", ", missingFiles)}]");

            LogManager.Log($"[Audio] DownloadService.BuildSongConfigs — built {result.Count} SongConfigs from {_downloadedFiles.Count} index entries");
            return result;
        }

        /// <summary>
        /// Builds the SongConfig for a single downloaded track, or null if it isn't on disk.
        /// Callers that just downloaded one track (e.g. patching that one row in MusicPopup) should
        /// use this instead of scanning the whole <see cref="BuildSongConfigs"/> list — during a
        /// "download all" the full scan runs once per completed track, which is O(n²) File.Exists
        /// calls on the main thread.
        /// </summary>
        public SongConfig BuildSongConfig(string key)
        {
            if (!_downloadedFiles.Contains(key)) return null;
            var filePath = GetFilePath(key);
            return File.Exists(filePath) ? MakeSongConfig(key, filePath) : null;
        }

        private SongConfig MakeSongConfig(string key, string filePath)
        {
            var cfg     = _audioConfig.Find(c => c.Key == key);
            var primary = cfg != null ? ModeToAudioType(cfg.Mode) : AudioMode.Calm;
            AudioMode? secondary = cfg?.SecondaryMode != null ? ModeToAudioType(cfg.SecondaryMode) : (AudioMode?)null;

            return new SongConfig
            {
                key           = key,
                displayName   = cfg?.DisplayName ?? key,
                iconId        = cfg?.Id ?? 0,
                isDownloaded  = true,
                primaryType   = primary,
                secondaryType = secondary,
                localFilePath = filePath,
                tempo         = cfg?.Tempo,
            };
        }

        // ── Private helpers ───────────────────────────────────────────────────────

        private string GetFilePath(string audioKey)
            => Path.Combine(_audioDirectory, audioKey + AudioExt);

        private static AudioMode ModeToAudioType(string mode)
            => mode?.ToLower() switch
            {
                "focus"  => AudioMode.Focus,
                "calm"   => AudioMode.Calm,
                "move"   => AudioMode.Move,
                "sleep"  => AudioMode.Sleep,
                "relax"  => AudioMode.Relax,
                "sport"  => AudioMode.Sport,
                "manual" => AudioMode.Manual,
                _ => AudioMode.Calm
            };

        // Deduping entry point: if a download for this key is already running, hand back that same
        // Task rather than starting a second concurrent download to the same file. The actual work
        // (and the _inFlight bookkeeping) lives in DownloadAudioInternal.
        private Task<string> DownloadAudio(string audioKey)
        {
            if (_inFlight.TryGetValue(audioKey, out var existing))
            {
                LogManager.Log($"[Audio] DownloadService — reuse in-flight download: key={audioKey}");
                return existing;
            }

            var task = DownloadAudioInternal(audioKey);
            // A synchronous completion (shouldn't happen past the first await, but cheap to guard)
            // already removed itself below; only track a task that's still pending.
            if (!task.IsCompleted) _inFlight[audioKey] = task;
            return task;
        }

        private async Task<string> DownloadAudioInternal(string audioKey)
        {
            var start = DateTime.UtcNow;
            LogManager.Log($"[Audio] DownloadService — begin download: key={audioKey}");
            try
            {
                var filePath = GetFilePath(audioKey);
                LogManager.Log($"[Audio] DownloadService — calling API for key={audioKey}");
                // Streams straight to disk — the payload is never held in managed memory, so no
                // multi-MB allocations (and no GC hitch) land on the main thread mid-batch.
                var response = await ServerApiCall.Instance.DownloadAudioToFile(audioKey, filePath);

                if (!response.Success || response.Data == null)
                    throw new Exception($"API error: {response.Error?.Message}");

                _downloadedFiles.Add(audioKey);
                // Settled — drop from the in-flight map before notifying, so a listener handling
                // OnDownloadedTracksChanged sees a consistent "downloaded, not downloading" state.
                _inFlight.Remove(audioKey);

                var elapsed = (DateTime.UtcNow - start).TotalSeconds;
                LogManager.Log($"[Audio] DownloadService — download OK: key={audioKey}, elapsed={elapsed:F2}s, path={filePath}");
                RaiseDownloadedTracksChanged();
                return filePath;
            }
            catch (Exception ex)
            {
                _inFlight.Remove(audioKey);
                var elapsed = (DateTime.UtcNow - start).TotalSeconds;
                LogManager.LogError($"[Audio] DownloadService — download FAILED: key={audioKey}, elapsed={elapsed:F2}s, error={ex.Message}");
                throw;
            }
        }

        private void ScanDownloadedFiles()
        {
            try
            {
                _downloadedFiles.Clear();
                var files = Directory.GetFiles(_audioDirectory, $"*{AudioExt}");
                foreach (var file in files)
                    _downloadedFiles.Add(Path.GetFileNameWithoutExtension(file));
                LogManager.Log($"[Audio] DownloadService.Scan — found {_downloadedFiles.Count} files: [{string.Join(", ", _downloadedFiles)}]");
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[Audio] DownloadService.Scan FAILED: {ex}");
            }
        }

        private async Task LoadAudioConfig()
        {
            // 1. Try API first
            try
            {
                LogManager.Log("[Audio] DownloadService — fetching audio config from API");
                var response = await ServerApiCall.Instance.GetAudioConfig();
                if (response.Success && response.Data != null)
                {
                    _audioConfig = response.Data;
                    var d = SaveManager.Get<AudioSaveData>();
                    d.configs = _audioConfig;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    LogManager.Log($"[Audio] DownloadService — config from API: {_audioConfig.Count} tracks");
                    return;
                }
                LogManager.LogWarning($"[Audio] DownloadService — API config response not successful: {response.Error?.Message}");
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[Audio] DownloadService — API config fetch failed (will use cache): {ex.Message}");
            }

            // 2. Fallback to PlayerPrefs cache
            try
            {
                var cached = SaveManager.Get<AudioSaveData>().configs;
                if (cached != null && cached.Count > 0)
                {
                    _audioConfig = cached;
                    LogManager.Log($"[Audio] DownloadService — config from cache: {_audioConfig.Count} tracks");
                }
                else
                {
                    _audioConfig = new List<AudioConfig>();
                    LogManager.LogWarning("[Audio] DownloadService — no cached config found, starting empty");
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[Audio] DownloadService — cache load failed: {ex}");
                _audioConfig = new List<AudioConfig>();
            }
        }
    }
}
