# Music & Mode Sync

## Core concepts

| Term | Where | Meaning |
|------|-------|---------|
| `UserIntent` | `GameModeManager` | What the user picked in the UI — Calm, Relax, Focus, Sleep, Move, or AutoPlay. Never changes unless the user taps a mode button. |
| `EffectiveMode` | `GameModeManager` | The resolved, concrete mode that everything reacts to. Never AutoPlay or None. |
| `_musicOverride` | `GameModeManager` (private) | The mode carried by the currently-selected track (its `primaryType`). Active only when `UserIntent == AutoPlay`. |
| `OnEffectiveModeChanged` | `GameModeManager` event | Fired once whenever `EffectiveMode` actually changes. Consumers subscribe here instead of emitting their own events. |

---

## EffectiveMode resolution (precedence)

```
1. UserIntent is a concrete mode (Calm / Relax / Focus / Sleep / Move / Manual / Sport)
   → EffectiveMode = UserIntent
   → music selection has NO effect on the mode

2. UserIntent is AutoPlay AND a track is selected
   → EffectiveMode = track's primaryType

3. UserIntent is AutoPlay AND no track selected
   → EffectiveMode = time-of-day
       06:00–10:59 → Focus
       11:00–16:59 → Relax
       17:00–20:59 → Calm
       21:00–05:59 → Sleep
```

`RefreshEffectiveMode()` runs this logic and fires `OnEffectiveModeChanged` only if the result actually changed.

---

## Scenario: Specific mode — user changes track

User is in Meditate with UserIntent = Calm.

1. Track picker shows songs where `primaryType == Calm OR secondaryType == Calm`.
2. User picks any song (even one whose `primaryType` is Focus and `secondaryType` is Calm).
3. `SetMusicMode(song)` stores `_musicOverride = Focus`.
4. `RefreshEffectiveMode()`: UserIntent = Calm (concrete) → `EffectiveMode` stays Calm.
5. `OnEffectiveModeChanged` does NOT fire — mode did not change.
6. Icon stays Calm. Fish/background unchanged. Only the playing song changes.

---

## Track order: the actual playlist matches what the picker shows, top to bottom

`AudioController._songList` (the real play queue driving `PlayNext`/`PlayPrevious`/auto-advance —
see `docs/audio_native.md`) is built by `RefreshSongList()` → `GetTracksForCurrentMode(false)`. For
a concrete `EffectiveMode`, that method no longer just filters-and-preserves-`listSong`-order — it
orders the result so it lines up exactly with how `MusicPopup` lays its sections out:

1. Tracks whose own `primaryType` **is** the effective mode sort first (its own header in
   `MusicPopup`), in their original `listSong`/downloaded order.
2. Tracks that only qualify via `secondaryType` sort after, grouped by their own `primaryType` in
   `GameModeManager.AudioModeOrder` order (`Focus, Relax, Calm, Sleep, Move, Sport, Manual`) — the
   same order `MusicPopup.ModeSections` lays its headers out in (it's built directly from that same
   array, so the two can never drift apart).

The sort (`suitable.OrderBy(...)`, `MeditationManager.GetTracksForCurrentMode`) is stable, so within
each group, built-in tracks still precede downloaded ones (`GetAvailableSongs`'s
`MergeSongLists` already puts built-in before downloaded as two blocks) — matching
`MusicPopup.BuildList`'s own built-in-then-downloaded row order per section.

**Shuffle is unaffected by this**: `AudioController.GetRandomSong()` only picks a random *index*
into `_songList` each time — it never reorders the list itself. So `PlayMode.Shuffle` still jumps
between songs unpredictably during playback, while the picker's visible order (now guaranteed to
match `_songList`) stays exactly the same, letting the user see what "Next" would play in
non-shuffle order.

---

## Scenario: AutoPlay mode — user changes track (different primary mode)

User is in Meditate with UserIntent = AutoPlay, currently resolved to Focus (time-of-day).

1. Track picker shows Focus songs (primary OR secondary = Focus).
2. User picks a Calm song.
3. `SetMusicMode(song)` stores `_musicOverride = Calm`.
4. `RefreshEffectiveMode()`: UserIntent = AutoPlay, `_musicOverride = Calm` → `EffectiveMode` changes to Calm.
5. `OnEffectiveModeChanged(Calm)` fires.
6. `MeditateController.OnEffectiveModeChanged(Calm)`:
   - Updates mode icon to Calm.
   - Calls `SetFishState(Calm)` — updates fish/background speed settings.
   - Emits `ResetFishToBeginState` — fish re-enter the state machine and adopt Calm behavior.
7. UserIntent remains AutoPlay the whole time.

### Why `SetMusicMode` must run before `ChangeSong` is emitted

`MusicPopup.SelectTrack` (`MusicPopupState.Meditate` branch) calls `GameModeManager.Instance
.SetMusicMode(song)` **before** emitting `EventKey.ChangeSong` — not after. `EventKey.ChangeSong`'s
handler, `AudioController.ChangeSong`, runs synchronously off that emit and calls `PlayMusicByName`,
which looks the picked song up by key in the cached `_songList`. If that lookup misses (the picked
song belongs to a mode `_songList` wasn't built for — exactly the case here, since AutoPlay's picker
shows every mode, not just the currently-resolved one), it calls `RefreshSongList()` and retries.
`RefreshSongList()` reads `GameModeManager.EffectiveMode` live, so it only rebuilds `_songList` for
the *new* mode (Calm, in this scenario) if `SetMusicMode`'s `RefreshEffectiveMode()` call has
already run. Emitting `ChangeSong` first would mean that rebuild still targets the *old* mode, the
retry lookup would still miss, and `PlayMusicByName` would fall through to `PlayRandomMusic()` —
silently discarding the user's actual pick and playing a random song from the old mode's list
instead. Selecting a track in a concrete (non-AutoPlay) mode is unaffected either way — the picker
only shows tracks already suitable for that mode, so the picked song is always already in
`_songList` and this reordering is a no-op there.

---

## Scenario: AutoPlay mode — track picker in MainMenu

`PopupTrackMusic` calls `GetTracksForCurrentMode(showAllIfAutoPlay: true)`.

When `UserIntent == AutoPlay`, all songs *available to the current user* are returned so they can browse everything before committing to a mode. "All songs" means the built-in list only for a free user, or built-in + downloaded for a subscriber/premium user — see `SubscriptionService.Current.CanUseDownloadMusic` in `docs/subscription.md`.

`MusicPopup` (the production picker — see `docs/music_popup.md`) follows the same UserIntent-based
split independently: AutoPlay browses every mode section unfiltered; any concrete mode filters to
tracks suitable for that mode only (primary or secondary type match), each still grouped under its
own primary-type header.

---

## Scenario: Home-picked song no longer suitable when meditation starts

A song picked via `MusicPopup` in `MusicPopupState.Home` is stored in
`MeditationManager.Instance.currentSong` and carried into the next session — but `UserIntent` can
change after the pick and before the user actually taps Meditate (e.g. pick a Calm song, then
switch `PopupChooseMode`'s mode to Focus). `MeditateController.Init()` guards against playing a
now-mismatched song:

1. Reads `currentSong`.
2. `IsSongSuitableForEffectiveMode(currentSong)` checks `primaryType`/`secondaryType` against
   `GameModeManager.ToAudioMode(EffectiveMode)` — the same condition
   `GetTracksForCurrentMode` uses.
3. If it no longer matches, `ClearCurrentSong()` is called and `currentSong` is treated as null for
   the rest of `Init()` — falling through to `AudioController.Instance.PlayRandomMusic()`, which
   picks a fresh track for the mode actually being started, then advances through that mode's list
   normally as playback continues.
4. If it still matches, playback proceeds exactly as before: `PlayMusicByName(currentSong.key)`,
   then the current mode's list takes over for subsequent auto-advances.

In AutoPlay this check is always a no-op: `GameModeManager.SetMusicMode` (called by
`MusicPopup.SelectTrack` on every pick) sets `EffectiveMode` to the picked song's own
`primaryType`, so the song is suitable for `EffectiveMode` by construction — see the AutoPlay
scenario above for how that mode carry-over already works.

---

## When music override is cleared

`ClearMusicOverride()` is called when:
- Meditation session ends (complete or user-ended).
- User pauses and opens the mode/resume popup.

After clearing, AutoPlay falls back to time-of-day until the user picks another track.

---

---

## Scenario: Manual mode — music filtering by BPM

Manual mode bypasses the `AudioMode`-based filter entirely, both for what actually plays and for
what the track picker (`MusicPopup`) offers.

1. User sets BPM = 80 in ManualPopup and taps Apply.
2. `ManualConfigService.Save()` updates `MeditationManager.Instance.manualData.Bpm = 80` and applies speeds.
3. User opens the track picker (`MusicPopup`, from Home or from an in-session meditation screen).
4. Playback side: `GetTracksForCurrentMode(showAllIfAutoPlay: false)` detects `EffectiveMode == Manual` and returns tracks with `tempo` in [60, 100]. If none match, returns the nearest-tempo track(s).
   Picker side: `MusicPopup.BuildList` detects `UserIntent == Manual` and applies the identical
   ±20 range + nearest-tempo fallback (independently computed, same window — see
   `docs/music_popup.md`'s Manual section) to every mode section's built-in/downloaded tracks;
   not-yet-downloaded tracks are filtered by `DownloadTrackConfig.Tempo` directly (no fallback).
   Both reads happen fresh each time (`GetTracksForCurrentMode` on every playback pick,
   `MusicPopup.BuildList` on every popup open), so a BPM change is reflected immediately either way.
5. User picks a track from the filtered picker → plays. If user is currently in Manual meditation session, `ChangeSong` stops the current track and starts the new one.

**Manual mode does NOT auto-play music on session entry.** Music is silent until the user picks a track from the BPM-filtered list. This is intentional: the user must first configure BPM in ManualPopup, then open the track picker to hear music.

---

## Why the playing track can't go stale on mode change

`AudioController.PlayRandomMusic()` unconditionally calls `RefreshSongList()` before
picking a track — it does NOT trust that some other code path (`OnGoMeditate`,
`OnDownloadedTracksChanged`, etc.) already refreshed the cached `_songList` for the
current mode. `RefreshSongList()` always rebuilds from
`MeditationManager.Instance.GetTracksForCurrentMode(false)`, which reads
`GameModeManager.EffectiveMode` live.

This matters because `PlayRandomMusic()` is called from two places where mode may
have just changed:
- `MeditateController.Init()` — entering Meditate with no explicit track chosen.
- `MeditateController.OnAudioPlayStateChanged(true)` restart branch — mid-session
  mode change via `PopupChooseMode` (`isRestartSession == true`).

Previously `PlayRandomMusic()` only refreshed the list when it was empty, so it could
pick a track left over from whatever mode was active before — correct
`GetTracksForCurrentMode()` output, wrong song actually playing. Refreshing
unconditionally (cheap in-memory filter) makes the random pick always match the
current `EffectiveMode`, regardless of event/call ordering elsewhere.

---

## Settings music toggle controls all music

The Settings screen's music toggle (`SettingSceneManager` → `AudioController.SetHomeMusicEnabled`)
silences/stops **both home background music and meditation music**. Starting a meditation session
with the toggle off plays no music (the session still counts down and the completion chime still
fires). The toggle is read at session start — a session already running isn't re-muted mid-way
(moot: Settings isn't reachable during a session). See `docs/audio_native.md` → "Settings Music
Toggle Scope (all music)" for the implementation.

**Pause button with music off:** the meditate-screen pause button (`PauseMeditationByButton`)
drives the pause flow — pausing the countdown and showing the `ChooseMode` popup — through
`AudioController.Pause()` emitting `AudioPlayStateChanged(false)`. With the music toggle off nothing
is playing, so `Pause()` no-ops and never emits that event. `PauseMeditationByButton` therefore
captures `IsPlayingAudio()` *before* calling `Pause()`, and when audio wasn't playing it calls
`OnAudioPlayStateChanged(false)` directly so the pause button behaves identically whether music is
on or off. The resume direction needs no equivalent: `AudioController.Resume()` runs (and emits
`AudioPlayStateChanged(true)`) whenever `_isPlaying` is false, which resumes the countdown and hides
the popup.

**Restart (changed duration/mode) with music off:** resuming after picking a different duration or
mode goes through `isRestartSession` → the restart branch of `OnAudioPlayStateChanged(true)`, which
ends with `PlayRandomMusic()`. With music on, the new track starting fires a *second*
`AudioPlayStateChanged(true)` that clears the `_isRestarting` guard (via the `else if
(_isRestarting)` branch). With music off, `PlayRandomMusic` skips playback and never emits that
event, so the restart branch clears `_isRestarting` itself (gated on `AudioController.MusicEnabled`)
— otherwise the stuck guard would suppress the ChooseMode popup and `isPaused` on the *next* pause,
leaving the timer frozen with no popup.

---

## Key files

| File | Role |
|------|------|
| `Assets/Cocos/Scripts/Core/GameModeManager.cs` | Single source of truth: UserIntent, EffectiveMode, RefreshEffectiveMode, OnEffectiveModeChanged |
| `Assets/Cocos/Scripts/Managers/MeditationManager.cs` | `GetTracksForCurrentMode(bool showAllIfAutoPlay)` — track list filtering |
| `Assets/Cocos/Scripts/Audio/AudioController.cs` | Plays tracks; does NOT call `SetMusicMode` (auto-advance must not change mode) |
| `Assets/Cocos/Scripts/Audio/DownloadedTrackItem.cs` | Calls `SetMusicMode` on explicit user track selection — the only place that may change `_musicOverride` |
| `Assets/_Project/Scripts/UI/MeditateController.cs` | Subscribes to `OnEffectiveModeChanged`; updates icon and resets fish in AutoPlay; `Init()` validates a Home-picked `currentSong` is still suitable for `EffectiveMode` (`IsSongSuitableForEffectiveMode`) before playing it |
| `Assets/Cocos/Scripts/UI/PopupTrackMusic.cs` | Calls `GetTracksForCurrentMode(showAllIfAutoPlay: true)` |
| `Assets/_Project/Scripts/UI/MusicPopup.cs` | Production track picker (see `docs/music_popup.md`); filters by `UserIntent` — AutoPlay browses every section, a concrete mode filters to tracks suitable for it, Manual filters every section by BPM ±20 (mirrors `GetTracksForCurrentMode`), all grouped under each track's own primary-type header |
| `Assets/_Project/Scripts/UI/PopupChooseMode.cs` | Listens for `EventKey.PlayModeButtonSelected` and calls `GameModeManager.Instance.SetMode()` — holds no direct reference to any mode button |
| `Assets/_Project/Scripts/UI/ModeButton.cs` | Attached to each of the 8 mode buttons (Calm/Relax/Focus/Sleep/Move/AutoPlay/Sport/Manual); on tap, emits `EventKey.PlayModeButtonSelected` with its `GameMode`; every ModeButton also listens for that event to show/hide its own selection frame |
| `Assets/Cocos/Scripts/FishBoidSystem/AutoPlayFishState.cs` | Reads `EffectiveMode` on entry to resolve which concrete fish state to use |

---

## What was removed

| Removed | Replaced by |
|---------|-------------|
| `ModeByAutoPlay` enum | `GameMode` (use `GameMode.None` for "not set") |
| `MusicMode` property | `_musicOverride` (private), exposed via `SetMusicMode` / `ClearMusicOverride` |
| `GetMode()` (with side effects) | `EffectiveMode` property (always up to date, no side effects) |
| `GetModeByMusicForSoundTrack()` (scene-aware) | Caller passes `showAllIfAutoPlay` param |
| `SetAutoMode()` | Merged into `SetMusicMode()` |
| `ToAutoPlayMode()` | Removed (was only needed to set the old `MusicMode`) |
| `MeditationManager.ModeForMeditate` | `GameModeManager.UserIntent` |
| `MeditationManager.SetMode()` | `GameModeManager.Instance.SetMode()` directly |
| `GetSongsByGameMode()` + `GetSongsByGameModeForSoundTrack()` | `GetTracksForCurrentMode(bool showAllIfAutoPlay)` |
| `EventKey.ChooseTrack` (for icon update) | `GameModeManager.OnEffectiveModeChanged` |
