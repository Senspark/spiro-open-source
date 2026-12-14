# AudioDownloadService

Manages downloading and caching audio tracks from the server.  
Singleton — access via `AudioDownloadService.Instance`.  
Initialized automatically by `LoadingSceneManager` at boot.

---

## What it does

- Fetches the track list from the server on startup, caches it in PlayerPrefs as fallback
- Scans `Application.persistentDataPath/audio/` for already-downloaded `.m4a` files
- Provides download, delete, and query methods for any class that needs audio files
- Dedupes concurrent downloads of the same key (see below)

---

## In-flight downloads (dedupe + state)

`DownloadAudio` is split into a deduping entry point and `DownloadAudioInternal`. A
`Dictionary<string, Task<string>> _inFlight` keyed by audioKey holds the running Task:

- **Dedupe:** if a download for a key is already running, `DownloadAudio` returns that *same* Task
  instead of starting a second concurrent writer to the same file path. So a re-tap (including one
  after the music popup was closed and reopened mid-download) can't double-download.
- **State:** `IsDownloading(key)` lets UI ask what's still in flight. `MusicPopup` uses it on rebuild
  to restore the in-progress spinner on a track row whose download outlived a close/reopen.
- The key is removed from `_inFlight` on completion (just before `RaiseDownloadedTracksChanged`, so a
  listener sees a consistent "downloaded, not downloading" state) and on failure. The map is mutated
  only on the Unity main thread — same as `_downloadedFiles` — so a plain `Dictionary` is safe.
- There is still **no real byte-level progress** — a download is a single awaited `Task<string>`.
  Any percentage shown in the UI is simulated by the caller.

---

## Quick reference

| Method | Returns | Description |
|---|---|---|
| `GetAudioUri(key)` | `string?` | Local path if downloaded, null if not |
| `GetOrDownloadAudioUri(key)` | `Task<string>` | Local path — downloads first if missing |
| `Download(key)` | `Task<string>` | Force-download (re-downloads even if cached) |
| `DownloadTrack(key)` | `Task<string>` | Same as Download — preferred entry point |
| `IsDownloaded(key)` | `bool` | True if the file exists on disk |
| `IsDownloading(key)` | `bool` | True while that track's download Task is still running |
| `GetAllDownloadedAudio()` | `HashSet<string>` | All downloaded track keys |
| `GetAudioConfig()` | `Task<List<AudioConfig>>` | Full server track list |
| `GetDownloadableAudioConfig()` | `Task<List<AudioConfig>>` | Tracks not yet downloaded |
| `GetDownloadTracks()` | `List<DownloadTrackConfig>` | All tracks with download state (for UI) |
| `DeleteAudio(key)` | `bool` | Deletes one track |
| `DeleteAllAudio()` | `bool` | Deletes all downloaded tracks |

---

## AudioConfig fields

```csharp
public class AudioConfig
{
    public int    Id          // server ID
    public string Key         // unique identifier used in all API calls
    public string DisplayName // human-readable title
    public string Mode        // "relax" | "focus" | "calm" | "move" | "sleep"
    public float? Duration    // seconds, nullable
    public string Size        // e.g. "4.2MB", nullable
    public int?   Tempo       // BPM, nullable (null when server has no data)
}
```

## DownloadTrackConfig fields (for UI lists)

```csharp
public class DownloadTrackConfig
{
    public int    Id
    public string Key
    public string DisplayName
    public int    IconId       // same as Id, used for icon lookup
    public bool   IsDownloaded
    public string Mode
    public float? Duration
    public string Size
    public int?   Tempo        // BPM, nullable (null when server has no data)
}
```

---

## Usage examples

### Show download list in a UI screen

```csharp
var tracks = AudioDownloadService.Instance.GetDownloadTracks();
foreach (var track in tracks)
{
    // track.IsDownloaded tells you whether to show a download button or a play button
}
```

### Download a track on button press

```csharp
async void OnDownloadPressed(string audioKey)
{
    try
    {
        var path = await AudioDownloadService.Instance.DownloadTrack(audioKey);
        Debug.Log($"Ready at {path}");
    }
    catch (Exception ex)
    {
        Debug.LogError($"Download failed: {ex.Message}");
    }
}
```

### Play a track (download if needed)

```csharp
async void PlayAudio(string audioKey)
{
    var path = await AudioDownloadService.Instance.GetOrDownloadAudioUri(audioKey);
    // pass 'path' to AudioSource or MeditationAudioService
}
```

### Check before playing

```csharp
if (AudioDownloadService.Instance.IsDownloaded(audioKey))
{
    var path = AudioDownloadService.Instance.GetAudioUri(audioKey);
    // play immediately
}
```

### Delete a single track

```csharp
bool ok = AudioDownloadService.Instance.DeleteAudio(audioKey);
```

### Get tracks filtered by mode

```csharp
var allTracks = await AudioDownloadService.Instance.GetAudioConfig();
var relaxTracks = allTracks.FindAll(t => t.Mode == "relax");
```

### Filter tracks by tempo range

```csharp
var allTracks = await AudioDownloadService.Instance.GetAudioConfig();
// Only tracks that have tempo data and are within a BPM range
var slowTracks = allTracks.FindAll(t => t.Tempo.HasValue && t.Tempo.Value <= 60);
var mediumTracks = allTracks.FindAll(t => t.Tempo.HasValue && t.Tempo.Value is > 60 and <= 100);
// Skip tracks with no tempo data
var withTempo = allTracks.FindAll(t => t.Tempo.HasValue);
```

---

## Server API (handled internally)

| Action | Method | Endpoint |
|---|---|---|
| Get config | GET | `{ServerApiCall.BaseUrl}/api/audio_config` |
| Download track | GET | `{ServerApiCall.AudioDownloadBaseUrl}/api/audio/{hash}`, where `{hash}` is the lowercase hex SHA-256 digest of the trimmed, lowercased track key. Public/unauthenticated — no `x-signature`/`x-device`/`x-timestamp` headers are sent, so the URL is safe to cache (CDN or client HTTP cache). The older signed `POST /api/audio` with `{type, name, ext}` still exists server-side but is no longer used by this client. |

`AudioDownloadBaseUrl` is a **separate** editor/test/production URL set from the main `BaseUrl` — see
`ServerApiCall.AudioUrlEditor` / `AudioUrlTest` / `AudioUrlProduction`. It is not affected by the
"Change Server" cheat override. `GetAudioConfig` keeps using `BaseUrl` exactly as before.

You never need to call `ServerApiCall` directly — `AudioDownloadService` handles all server communication.
