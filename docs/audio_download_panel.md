# AudioDownloadPanel

Cheat overlay panel for managing audio downloads. Created programmatically by `CheatManagerApp` — no prefab needed. Access via `ShowPanel()` / `HidePanel()`.

---

## Features

- **Music list display**: Shows all tracks from the server with download state, mode, duration, and file size
- **Category filtering**: Filter tracks by mode (All, Calm, Focus, Move, etc.)
- **Individual download**: Click "Download" on any undownloaded track to download it
- **Download All**: Download all remaining tracks at once — prevents manual downloads while in progress
- **Delete**: Remove individual tracks or all tracks at once
- **Live status**: Shows current operation and progress

---

## UI Layout

```
┌─────────────────────────────────────────────────────────────────┐
│  Music Download Panel                                           X│
├─────────────────────────────────────────────────────────────────┤
│ Status: Loaded 42 tracks.                                        │
├─────────────────────────────────────────────────────────────────┤
│ [Refresh]  [Download All]  [Delete All]                          │
├─────────────────────────────────────────────────────────────────┤
│ [All] [Calm] [Focus] [Move] [Relax] [Sleep] [Sport]             │
├─────────────────────────────────────────────────────────────────┤
│ ┌─────────────────────────────────────────────────────────────┐ │
│ │ Morning Meditation [Calm]  4.2MB  12:34  [Download] [Delete]│ │
│ │ Evening Relax [Relax]       3.8MB  10:15  [Download] [Delete]│ │
│ │ Focus Session [Focus]       5.1MB  15:45  (downloaded) [Delete] │
│ │ ...                                                           │ │
│ └─────────────────────────────────────────────────────────────┘ │
└─────────────────────────────────────────────────────────────────┘
```

---

## Download All Behavior

When you click **[Download All]**:

1. The button is disabled immediately
2. All music on the server that you don't have yet is identified
3. Downloads begin one track at a time (sequential, not parallel)
4. During download:
   - Individual download buttons are **disabled** (cannot click to download manually)
   - Individual delete buttons are **disabled**
   - Status updates show progress: `"Downloading Song Name... (5/12)"`
5. When finished:
   - Status shows: `"Download all complete! Downloaded: 10, Failed: 2"`
   - All buttons are re-enabled
   - Rows update to show newly downloaded tracks

If any track fails, the download continues with the next track and reports the failures at the end.

The whole loop runs inside `AudioDownloadService.BeginBatch()`/`EndBatch()` (paired in the `finally`),
so `OnDownloadedTracksChanged` fires once for the batch instead of once per track. Every listener of
that event rebuilds its full song list, so firing per track is O(n²) main-thread work that hitches
the UI — see the "Why 'download all' doesn't hitch the UI" section in `music_popup.md`.

---

## Buttons

| Button | Action | Active When |
|---|---|---|
| **Refresh** | Re-fetch track list from server | Always |
| **Download All** | Download all missing tracks sequentially | When not downloading, when tracks remain |
| **Delete All** | Delete all downloaded tracks | Always |
| Download (per row) | Download this track | Track not downloaded AND not downloading all |
| Delete (per row) | Delete this track | Track downloaded AND not downloading all |

---

## Key Implementation Details

### State management

- `_isDownloadingAll`: Bool flag set to true while "Download All" is running
- `_downloadAllBtn`: Reference to the button widget so it can be disabled during download

### Button interactability

During "Download All":
- Download button: disabled (no manual downloads while bulk operation runs)
- Delete button: disabled (prevent file deletions during bulk downloads)
- Refresh: still enabled (safe to refresh list anytime)

### Row UI updates

Each row displays:
- **DisplayName**: Track title
- **Mode badge**: `[Mode]` or `[Mode/SecondaryMode]` (e.g. `[Calm/Focus]`)
- **Tempo badge**: `40BPM` — omitted entirely when the server returns `null` for tempo
- **Size**: Server size (e.g. `4.2MB`) or disk size if downloaded (e.g. `disk:4.1MB`)
- **Duration**: `MM:SS` or `H:MM:SS` for long tracks
- **Label color**: Green if downloaded, white if pending

---

## Code structure

| Method | Purpose |
|---|---|
| `ShowPanel()` | Make panel visible and refresh track list |
| `HidePanel()` | Hide the panel |
| `RefreshList()` | Fetch tracks from service and rebuild UI |
| `OnDownload(row)` | Download single track on button press |
| `OnDownloadAll()` | Entry point for bulk download — orchestrates the queue |
| `OnDelete(row)` | Delete single track |
| `OnDeleteAll()` | Delete all tracks |
| `RefreshRowButtons(row)` | Update button interactability and display for one row |
| `RefreshAllRowButtons()` | Update all rows at once |
| `ApplyFilter()` | Show/hide rows based on active category filter |
| `RebuildCategoryBar()` | Build category filter buttons from track list |

---

## Error handling

- **Download failure**: Logged and counted; download continues with next track
- **Service not initialized**: Shows error in status label
- **No tracks available**: Shows message and exits gracefully
- **Network error**: Caught in try-catch, displays error message, re-enables buttons

---

## Integration with AudioDownloadService

```csharp
var tracks = _service.GetDownloadTracks();           // Get all tracks with state
var downloadable = await _service.GetDownloadableAudioConfig();  // Get missing tracks
var path = await _service.DownloadTrack(audioKey);    // Download single track
_service.DeleteAudio(audioKey);                       // Delete single track
_service.DeleteAllAudio();                            // Delete all
```
