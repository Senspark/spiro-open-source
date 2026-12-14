# Music Popup

`MusicPopup.cs` is the production track picker/downloader shown from the main menu (music-note
button on `ChooseModePopup`) and from an in-session meditation screen. It replaces the previous
`TrackMusicPopup` + `Cheat/AudioDownloadPanel` pairing — that older pair is left in place (the cheat
panel still opens `AudioDownloadPanel` directly as a dev tool), but nothing in the normal app flow
opens `TrackMusicPopup` anymore.

## What it does

One scrollable list, grouped into per-mode sections (matches `AudioMode`). A mode section is only
spawned if it has at least one track. Within a section, rows are ordered: built-in tracks →
already-downloaded tracks → not-yet-downloaded tracks.

### Filtering by `GameModeManager.UserIntent`

`BuildList` reads `GameModeManager.Instance.UserIntent` on every rebuild and picks one of two modes:

- **Concrete mode** (`Calm`/`Relax`/`Focus`/`Sleep`/`Move`/`Sport` — i.e. whatever mode the user
  picked in `PopupChooseMode` before opening this popup): only tracks *suitable* for that mode are
  shown — `primaryType == mode` **or** `secondaryType == mode` — matching
  `MeditationManager.GetTracksForCurrentMode`'s own filter. Each suitable track is still grouped
  under the header of its own `primaryType`, not the selected mode — e.g. selecting Calm with a
  Sleep track whose `secondaryType` is Calm shows that track under the **Sleep** header, not Calm
  (`SuitableForTarget`/`DownloadableSuitableForTarget` decide inclusion; the section loop's
  `s.primaryType == mode` check decides which header it lands under). This applies to built-in,
  downloaded, and not-yet-downloaded (`DownloadTrackConfig.Mode`/`SecondaryMode`) tracks alike —
  a downloadable/downloaded track only shows under a secondary-type header if the server's audio
  config actually has `secondary_mode` set for that track (mirrors `AudioConfig.SecondaryMode` /
  `DownloadTrackConfig.SecondaryMode`); built-in tracks always have a chance to since their
  `secondaryType` is hardcoded per-track in `DataManager.cs`. The selected mode's own header sorts
  first (`sections.OrderBy(s => s.mode == target ? 0 : 1)`, a stable sort), then the other headers
  shown only via a secondary-type match follow in their usual relative order.
- **AutoPlay**: every section is shown, unfiltered by mode — the user hasn't committed to one yet,
  so they can browse the whole catalog before picking. This is the only path that still uses the
  free/premium section-count split below; free users never reach AutoPlay in practice
  (`SubscriptionBenefits.IsModeAllowed`), so that split is a defensive fallback more than a live path.
- **Manual**: tracks are still grouped under each track's own `primaryType` header the same way
  AutoPlay is — no built-in or downloadable track is ever tagged `AudioMode.Manual` (see
  `DataManager.cs`'s `listSong`), so running it through the concrete-mode filter above would always
  match zero tracks. But unlike AutoPlay, every section is additionally filtered down to tracks
  whose `tempo`/`Tempo` falls within `MeditationManager.Instance.manualData.Bpm ± 20` — the same
  window and nearest-tempo fallback `MeditationManager.GetTracksForCurrentMode`'s Manual branch uses
  to pick what actually plays (see `MusicPopup.BuildList`'s `isManual` block: computed once per
  `BuildList` into a `manualAllowedKeys` set for built-in/downloaded `SongConfig`s; not-yet-downloaded
  `DownloadTrackConfig` rows are filtered directly by `DownloadTrackConfig.Tempo`, with no
  nearest-tempo fallback since an undownloaded track can't be "what would actually play" anyway).
  Since `BuildList` reruns from scratch on every popup open (`OnEnable` → `Refresh`), the BPM used is
  always whatever `manualData.Bpm` was most recently saved by `ManualPopup` — changing the BPM slider
  and then opening the music popup shows only tracks matching the new range.

- **Free users** (`SubscriptionService.Current.CanUseDownloadMusic == false`): built-in tracks only
  (`MeditationManager.Instance.listSong`), no delete button. In AutoPlay browsing, only the `Focus`
  and `Calm` sections are shown, matched by either `primaryType` **or** `secondaryType` (e.g. a
  Sleep track with a Calm secondary type still shows under Calm) — so free users see more of the
  catalog than a primary-type-only filter would allow. In a concrete mode, the mode filter above
  already restricts to one mode's worth of suitable tracks (and free users can only ever select
  Focus or Calm as that mode), so no separate section-count restriction is needed.
- **Premium users**: in AutoPlay, see every section (`Focus`, `Relax`, `Calm`, `Sleep`, `Move`,
  `Sport`, `Manual`), matched by `primaryType` only (no secondary-type duplication); plus, in any
  mode, already-downloaded tracks (delete button) and not-yet-downloaded tracks (download button).
  Tapping download calls
  `AudioDownloadService.Instance.DownloadTrack(key)` directly and shows a per-row rotating loading
  icon while in flight — this fixes the old `DownloadableTrackItem.DownloadTrack()` path, which
  called the dead `AudioBridge.DownloadTrack` stub and never actually downloaded anything. The
  loading icon always shows for at least `MusicPopup.MinDownloadLoadingDuration` (2s) even if the
  download itself resolves sooner — `DownloadTrackAsync` awaits `UniTask.WhenAll` of the real
  download task and a `UniTask.Delay(2s)`, so a fast/cached download doesn't just flash the spinner,
  while a slower one still waits for the real completion.
- **Selecting a track**: tapping anywhere on a playable row (no dedicated play button) mirrors the
  old `DownloadedTrackItem.OnTrackSelected`: sets `MeditationManager.SetCurrentSong` (Home state) or
  emits `EventKey.ChangeSong` (Meditate state), then calls `GameModeManager.Instance.SetMusicMode(song)`
  so the mode stays in sync, and logs `AnalyticEvent.ChooseTrack`. **The popup stays open** — the
  user can keep browsing/previewing tracks; only the back button or dim background closes it. The
  selected row is immediately re-highlighted (tracked via `MusicPopup._rowsByKey`, not a full list
  rebuild) by activating `MusicTrackItem`'s `selectedFrame` GameObject — not a color tint — so the
  current track stays visible as the user picks between rows.
- **Which row is highlighted on open/rebuild** (`BuildList`'s `selectedKey`, also used by
  `OnTrackDownloaded` when patching a row in place): reads `AudioController.Instance.CurrentSong`
  (falling back to `MeditationManager.Instance.currentSong` only if nothing has ever played) rather
  than `MeditationManager.Instance.currentSong` alone. That field is written only by this popup's own
  `SelectTrack` (Home branch); every other way the track changes — `PlayNext`/`PlayPrevious`,
  shuffle/auto-advance, `PlayRandomMusic` — updates only `AudioController`'s internal `_song`. Reading
  `AudioController.CurrentSong` keeps the highlighted row matching whatever is actually loaded/playing
  no matter how it got there. See `docs/audio_native.md` for the native/Unity playback split
  `CurrentSong` sits on top of.
- Tapping anywhere on a not-yet-downloaded row starts its download, same as tapping the dedicated
  download button — `InitDownloadable` wires both `rowButton`'s and the download button's callback to
  the same `onDownload` action, and enables `rowButton` (rather than leaving it disabled as in the
  older behavior). `rowButton` lives on the row's root GameObject (same object as
  `backgroundImage`/`MusicTrackItem`), so this only toggles `Button.enabled`, never
  `gameObject.SetActive` — doing the latter would deactivate the whole row (icon, name, download
  button included), not just the row-tap interaction. `MusicPopup.StartDownload` already guards
  against duplicate calls via `IsKeyDownloading` (which checks `_downloadingKeys`, any active batch,
  **and** `AudioDownloadService.IsDownloading`), so both entry points funnel into the same
  in-flight-safe download; `MusicTrackItem.SetLoading` additionally disables `rowButton` for the
  duration of the download (for rows with a non-null `onDownload`) so a mid-download tap is a no-op
  instead of a redundant vibration.
- **Delete is hidden**: `MusicTrackItem` never shows its delete button (any `MusicRowKind.Downloaded`
  row is still rendered `canDelete: true` and wired to `onDelete: () => DeleteTrack(...)`, but
  `InitPlayable` force-hides the button regardless — a deliberate product decision, kept wired for a
  one-line re-enable rather than ripped out). `DeleteTrack`/`OnTrackDeleted` are consequently dead
  from the UI today; they still exist for a future re-enable.
- **Download all (per section)**: a premium section header shows a "download all" button whenever
  it has at least one not-yet-downloaded track (`MusicPopup.SpawnHeader` passes the section's
  downloadable count into `MusicModeHeaderItem.SetDownloadAll`). Free users never see the button
  (`canDownloadAll = isPremium && downloadableCount > 0`), so premium-locked rows are never part of
  a batch — the count is always the section's actually-downloadable tracks. Tapping it
  (`StartDownloadAll` → `DownloadAllTracksAsync`) downloads every downloadable track currently in
  that section. Each row gets its own per-row loading spinner exactly like a single-row download,
  while the header swaps its button for an indicator (`MusicModeHeaderItem.BeginDownloadAll(total)`):
  `downloadIcon` fill + `downloadTxt` show a `{downloaded}/{total}` counter instead of a percentage,
  ticking up once per finished track (`SetDownloadProgress`) — the batch runs the tracks one at a
  time (`foreach ... await DownloadOneForAll`) and the counter always reaches `total/total` (a
  failed track still counts as finished). The whole indicator stays up for at least
  `MinDownloadLoadingDuration` (2s) overall, not per track. Rows already downloading individually
  are skipped (guarded by `IsKeyDownloading`, same guard the single-row path uses). A track that
  fails inside the batch is caught individually (`DownloadOneForAll`) so one failure doesn't stop
  the rest — it just stays downloadable with its spinner cleared.
- When the batch finishes, if **at least one** track downloaded the header flashes its
  `downloadDone` visual for 2s (`CompleteDownloadAll` → `DownloadDoneHold`) then hides it; if every
  track failed it skips the tick and restores the button directly. `_activeBatches`
  (`Dictionary<AudioMode, BatchState>`, where `BatchState` holds `Total` / `Done` / the `Pending`
  key set) tracks which sections have a batch in flight; while a mode is in it,
  `RefreshHeaderDownloadAllVisibility` is a no-op for it so a mid-batch per-row `OnTrackDownloaded`
  patch can't prematurely clear the header indicator — only the batch's own `finally` block (which
  removes the mode) ends it. The counter is driven off `BatchState.Done`/`Total` (not a task-local)
  precisely so a reopened popup can restore it. The `CompleteDownloadAll` done-routine's
  `onDoneHidden` callback (fired after the 2s) recomputes whether the button should come back (hidden
  once the section has nothing left to download, still shown if any row failed and now shows retry).

### Surviving a close/reopen mid-download

The in-flight download **state** lives below the popup so a close/reopen mid-download shows the real
state instead of a stale idle row:

- The download `UniTask`s (`DownloadTrackAsync` / `DownloadAllTracksAsync`) are owned by the popup
  **instance**, which `PopupManager` only `SetActive(false)`s (never destroys) — so they keep running
  across a close/reopen and patch the current row by **key** (`OnTrackDownloaded`, and the finally
  blocks resolve the row via `_rowsByKey[key]` rather than a captured `MusicTrackItem`, so recycling
  can't make them patch a stale row). `_activeBatches` likewise persists across the close.
- `OnDisable` clears the per-session `_downloadingKeys`, so on reopen `BuildList` rehydrates it:
  - **Per row** — `SpawnDownloadableRow` calls `IsKeyDownloading(key)` (service `IsDownloading` ∪
    any batch `Pending` ∪ `_downloadingKeys`); if true it re-adds the key and calls
    `item.SetLoading(true, startAtEnd: true)`. There's no real byte progress to resume to (the % is
    simulated), so `startAtEnd` **pins the row at 99%** instead of replaying the 0→99 climb.
  - **Per header** — `SpawnHeader` restores `BeginDownloadAll(Total)` + `SetDownloadProgress(Done,
    Total)` from the mode's `BatchState` when one is active, so the `{done}/{total}` counter reappears
    at its real value.
- A download that **finished while closed** isn't in `_inFlight` anymore and its file is on disk, so
  `BuildList` just classifies it as downloaded → a normal `Ready` row (no restore needed).
- Because the service dedupes (`AudioDownloadService._inFlight`), even if a restore path and the
  original task briefly overlap, a repeat `DownloadTrack` returns the same `Task` — no second
  download, and completion is handled once by the still-running original task.

### Why "download all" doesn't hitch the UI

`async`/`await` alone does *not* keep a Unity frame free: UniTask continuations resume on the main
thread, so anything expensive between awaits still stalls rendering. Three things made a batch
visibly lag, all of them fixed by keeping per-track main-thread work flat:

- **No payload in managed memory.** `ServerApiCall.DownloadAudioToFile` uses `DownloadHandlerFile`,
  so the response streams from the socket to disk on UnityWebRequest's worker thread. The previous
  path buffered the whole file, Base64-encoded it, decoded it back and then `File.WriteAllBytes`,
  i.e. three multi-MB allocations per track — enough large-object churn to trigger a GC pause per
  completed download. It writes to a sibling `.part` file and only moves it into place on a 200, so
  a failed download can't leave a truncated file that later scans as "downloaded". Because
  `DownloadHandlerFile` throws `NotSupportedException` from `.text`/`.data`,
  `ServerApiCall.ReadResponseText` guards every read of the response body in `SendRequest`.
- **One change event per batch, not per track.** `AudioDownloadService.BeginBatch()`/`EndBatch()`
  coalesce `OnDownloadedTracksChanged`. Each firing makes *every* listener rebuild wholesale —
  `AudioController` re-runs `BuildSongConfigs`, `RefreshSongList` and re-pushes the entire native
  playlist — so firing it per track was O(n²) main-thread work. `DownloadAllTracksAsync` opens the
  batch for the whole loop and calls `EndBatch()` *before* dropping `_suppressChangeDepth`, so the
  single coalesced event reaches other listeners but not this popup, whose rows were already patched
  individually. `AudioDownloadPanel.OnDownloadAll` wraps its loop the same way.
- **Single-key row patching.** `OnTrackDownloaded` calls `AudioDownloadService.BuildSongConfig(key)`
  rather than scanning the full `BuildSongConfigs()` list, which re-`File.Exists`-es every downloaded
  track. `BuildSongConfigs` also no longer logs one line per track — `Debug.Log` captures a stack
  trace on every call, so that loop alone was a measurable stall for users with many tracks.

### Scrolling to the top when the mode changed since last open

`OnEnable` calls `ScrollToTopIfModeChanged()` before `Refresh()`. It compares
`GameModeManager.Instance.UserIntent` against the value cached from the popup's *previous* open
(`_lastUserIntent`, `null` until the first-ever `OnEnable` so a cold app start never scrolls
anything) — since `BuildList` always sorts the selected mode's section first, a mode picked since
last time means whatever the scroll position was pointing at is very likely the wrong section now.
If the mode did change *and* `listContent`'s `anchoredPosition.y` is past a 200-unit threshold (so
a barely-scrolled list isn't yanked for no reason), it's snapped back to `0` (top) and the
`ScrollRect`'s `velocity` is zeroed so any residual drag inertia doesn't immediately scroll it away
again. The `ScrollRect` itself lives on an ancestor of `listContent` (the `ScrollView` object, two
levels up), not on `listContent`, so `Awake` finds it once via
`listContent.GetComponentInParent<ScrollRect>()` — no new prefab wiring needed. Mode selection
(`PopupChooseMode`'s mode buttons → `GameModeManager.SetMode`) always happens before this popup
opens in every current call site, since `MusicPopup` is a full-screen overlay sitting on top of
`ChooseModePopup` while active, so the mode can't change again mid-session — this check only ever
fires between one open and the next.

### Forcing an immediate layout rebuild after every `BuildList`

`listContent`'s outer `VerticalLayoutGroup` has `childControlHeight` off — it positions each
section purely by trusting whatever height is already sitting on that section's grid-container
`RectTransform`, which comes from that container's own `GridLayoutGroup` + `ContentSizeFitter`
(see "One grid container per mode section" above). Unity only recomputes that height during its
own deferred layout pass, not the instant `BuildList` reparents/activates rows, so without forcing
a rebuild a section whose row count just changed (the target mode jumping to the front, or a
secondary-type-match section gaining/losing rows) could still be positioned using the *previous*
build's height for a frame — every section after it then renders overlapping/out of order until
something else (e.g. scrolling to the end) happens to force Unity to catch up. `BuildList` calls
`Canvas.ForceUpdateCanvases()` + `LayoutRebuilder.ForceRebuildLayoutImmediate(listContent)` as its
last step so the corrected layout always applies synchronously, in the same frame, instead of by
chance.

### Object pooling (no Destroy/Instantiate churn on open/close)

Every popup open used to call `Refresh()` → `BuildList()`, which destroyed every header, grid
container and row and re-`Instantiate`d the whole list from scratch — the visible symptom was rows
"popping in" right after the popup appeared, since a full section's worth of GameObjects (each with
its own `Awake`, `Instantiate` allocation, and first layout pass) was built in the same frame the
popup became visible. `BuildList` now reuses existing GameObjects instead:

- **Headers and grid containers** are cached one-per-`AudioMode` (7 max) in `_headerGoByMode`/
  `_headerItemByMode`/`_gridContainerByMode` and are **never destroyed** once created. Each
  `BuildList` only repositions (`Transform.SetSiblingIndex`, so the selected mode's section can still
  jump to the front) and `SetActive`s the ones the current filter needs; `DeactivateUnusedSections`
  hides (not destroys) any cached section a rebuild no longer needs. `GetOrCreateGridContainer`
  still refreshes `GridLayoutGroup.cellSize` on every reuse since that can change across builds
  (orientation/resolution).
- **Track-item rows** are drawn from `_rowPool`, a flat list of inactive, previously-used row
  GameObjects (regardless of which mode/song they last represented). `BuildList` starts by calling
  `RecycleActiveRows()`, which `SetActive(false)`s every currently-tracked row and pushes it onto
  `_rowPool` instead of destroying it; `RentRow` then pops a spare off that pool (reparenting it
  under the row's target grid container) for each row the new build needs, falling back to
  `Instantiate` only once the pool is empty. Either way, the caller still calls
  `InitPlayable`/`InitDownloadable` on it with that row's actual data — pooling only removes the
  Instantiate/Destroy cost, not the re-Init, so content is always correct for the reused object.
  `RentRow` always explicitly calls `SetAsLastSibling()` on the row after reparenting it, rather than
  trusting `SetParent` alone to place it at the end — `Transform.SetParent(sameParent, ...)` is a
  no-op for sibling index when the row happens to already be a child of that exact container (e.g. a
  row recycled from this same section on a previous build and never reparented elsewhere in
  between), which otherwise leaves it sitting at its old, possibly-stale position. Without the
  explicit `SetAsLastSibling()`, that stale row could render above rows that *were* freshly
  reparented this build even though `BuildList` spawned them in the correct built-in → downloaded →
  downloadable call order — visible as a section whose not-yet-downloaded tracks render above its
  built-in/downloaded ones after switching away from that mode's section and back.
- The very first time a section/row is needed (a cold app start with nothing pooled yet) still pays
  the normal `Instantiate` cost — pooling only pays off from the second `BuildList` (subscription
  change, popup reopen, etc.) onward, which is when the "recreated every open" hitch actually showed
  up.
- `OnTrackDeleted`'s orphaned-row branch and its section-emptied branch changed to match: the row is
  recycled into `_rowPool` (not `Destroy`ed), and an emptied section's header/grid are `SetActive(false)`
  (not destroyed) rather than removed from the `_headerGoByMode`/`_gridContainerByMode` caches.

### Incremental updates (no full-list rebuild per download/delete)

`MusicPopup` keeps every spawned row (`RowEntry`: GameObject + `MusicTrackItem` + key + mode +
`MusicRowKind`) in `_rowsByKey`/`_rowsByGo`, plus each section's header in `_headerGoByMode`. A
download or delete this popup itself starts is patched onto that same row in place instead of
destroying and re-instantiating the whole list:

- `StartDownload`/`DownloadTrackAsync` → on success, `OnTrackDownloaded(key)` re-inits the row's
  existing `MusicTrackItem` as playable (`canDelete: true`) and moves it (via
  `Transform.SetSiblingIndex`) to just past the last built-in/downloaded row in its own section —
  `GetPlayableBoundaryIndex`/`GetSectionRange` compute that position by scanning only that section's
  sibling range, not the whole list.
- `DeleteTrack` → `OnTrackDeleted(key)` either re-inits the same row as downloadable (track still in
  the server config, moved back to the end of the built-in/downloaded block) or recycles just that
  row into the row pool — and deactivates its section header too, if that was the section's last row
  — when the track was an orphaned local file no longer in the server config (see "Object pooling").
- `GetPlayableBoundaryIndex(mode, excluding)` takes the row being moved as `excluding` and skips it
  while scanning, rather than relying on its already-updated `Kind` to disqualify it as the "first
  downloadable" match. The row being moved is still physically sitting in the list at its old sibling
  index when the boundary is computed, and `Transform.SetSiblingIndex` removes-then-inserts — so a
  target index computed while still counting that row leads to an off-by-one once it's removed.
  Concretely, this used to break ordering whenever the row nearest the built-in/downloaded block
  changed state (e.g. downloading the section's first not-yet-downloaded track, or deleting a
  downloaded track that had a downloadable track right after it): the moved row would land one slot
  too far, ending up *after* a downloadable row instead of before it.
- While one of these is in flight, `_suppressChangeDepth` (an int, so concurrent downloads/deletes
  nest correctly) is held above zero so the generic `OnDownloadedTracksChanged` handler skips its
  `Refresh()` for that same change — `AudioDownloadService` fires that event synchronously as part
  of `DownloadTrack`/`DeleteAudio` completing, before the awaiting/calling code in `MusicPopup`
  resumes, so the suppress flag set just before the call is guaranteed to be seen by the handler.
- A full `Refresh()` (re-run `BuildList` — see "Object pooling" above for why that's no longer a
  destroy/re-instantiate of everything) still happens on `SubscriptionService.OnSubscriptionChanged`
  (premium status flip) and whenever the popup re-`OnEnable`s — those change *which* sections/rows
  should exist, not just one row's state — and is also the fallback if a change comes from anywhere
  other than this popup (e.g. another screen deleting a track), since `OnDownloadedTracksChanged`
  carries no info about which key changed for those callers to target.

## Key files

- `Scripts/UI/MusicPopup.cs` — the popup controller (state, grouping, gating, download/delete/select
  actions).
- `Scripts/Audio/MusicTrackItem.cs` — one row: tap-to-select (`selectedFrame` GameObject shown for
  the current track, `readyIcon` GameObject shown otherwise on any playable row — both assigned in
  the inspector, no color tint; delete is wired but always hidden) or download (+ loading state).
  Its artwork (`backgroundImage`) is loaded from `Resources/meditation/music/<mode>_music` per the
  row's `AudioMode` — every track in a mode section shares that one image; `Manual` has no dedicated
  art and keeps whatever sprite is already on the prefab.
- `Scripts/Audio/MusicModeHeaderItem.cs` — one section header label, driven by a real localization
  key (`focus`, `relax`, `calm`, `sleep`, `move`, `sport`, `manual`), plus an optional "download all"
  button that, while a batch runs, becomes a `{downloaded}/{total}` progress indicator and ends with
  a 2s `downloadDone` flash (no delete-equivalent, button-only — no tap-anywhere).
- `Resources/Prefabs/Popups/MusicPopup.prefab` — registered as `PopupManager.MusicPopup`
  ("MusicPopup"); shown via `PopupManager.Instance.ShowMusicPopup(MusicPopupState.Home|Meditate)`,
  hidden via `HideMusicPopup()`.
- `Prefabs/Meditation/MusicTrackItem.prefab`, `Prefabs/Meditation/MusicModeHeader.prefab` — runtime-
  instantiated row/header templates referenced by `MusicPopup`'s `trackItemPrefab`/
  `modeHeaderPrefab` fields.

## Call sites

- `PopupChooseMode.OnOpenTrackMusicButtonClicked` → `ShowMusicPopup(MusicPopupState.Home)`.
- `MeditateController.OnTrackMusicButtonClicked` → `ShowMusicPopup(MusicPopupState.Meditate)`.
- `MeditateController.OnTimeEnded`/`OnBackgroundTimerExpired` (foreground/background completion,
  respectively, of a meditation session's countdown) → `HideMusicPopup()`, so the popup doesn't stay
  open over the reward/streak popup shown right after. `Hide()` is a no-op if the popup was never
  opened or is already hidden, so this is unconditional rather than gated on an "is it open" check.
  Manually ending a session early (`OnMeditationEndedByUser`) does not close it — only the timer
  actually reaching zero does.

## Data model (unchanged)

No ScriptableObject — plain `SongConfig`/`DownloadTrackConfig`/`AudioMode`. See
`MeditationManager.GetAvailableSongs`/`GetTracksForCurrentMode` and `AudioDownloadService` for how
built-in vs. downloaded/downloadable tracks are resolved; `MusicPopup` reads from the same sources
directly rather than through `GetTracksForCurrentMode` (which filters to *one* mode) since it needs
every mode's tracks at once for the grouped list.

### Row order matches the actual playback order (concrete mode)

`ModeSections`' section order comes from `GameModeManager.AudioModeOrder` (`Focus, Relax, Calm,
Sleep, Move, Sport, Manual`) rather than a separately-hardcoded array — this is the same array
`MeditationManager.GetTracksForCurrentMode` sorts its concrete-mode result by, so
`AudioController._songList` (the real `PlayNext`/`PlayPrevious`/auto-advance queue) always lands in
the exact same order as this popup's rows, top to bottom: the selected mode's own header (built-in
then downloaded, in `listSong`/download order) first, then any other headers that only show up via
a secondary-type match, in `AudioModeOrder`'s relative order. See `docs/music_mode_sync.md` →
"Track order: the actual playlist matches what the picker shows, top to bottom" for the
`MeditationManager` side of this. Choosing `PlayMode.Shuffle` does not change this order — shuffle
only randomizes which song plays next, never `_songList`'s order — so the picker's row order stays
a reliable "what plays next in sequence" preview regardless of play mode.
