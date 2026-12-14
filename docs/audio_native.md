# Audio System

## Overview

Two parallel audio paths depending on platform:

| Platform | Music | SFX |
|---|---|---|
| Android (device) | Native `MediaPlayer` via `MusicPlayer.kt` | Native `SfxPlayer` |
| iOS (device) | Native `AVAudioPlayer` in `MediaControllerPlugin.mm` | Native `AVAudioPlayer` (`_PlaySfx`) |
| Editor | Unity `AudioSource` | Unity `AudioSource` |

`NativeMediaController.UsesNativeMusic` returns `true` on Android **and iOS** devices, `false` in the Editor. All branching in `AudioController.cs` uses this flag.

**Why native on both:** Unity `AudioSource` goes silent when the app is backgrounded / screen-locked (its output stream is tied to the active app). Native players (`MediaPlayer` / `AVAudioPlayer`) are not, so they keep playing in the background — which is the whole point of a meditation app.

### Unity audio engine is disabled (`m_DisableAudio = 1`)

`ProjectSettings/AudioManager.asset` has `m_DisableAudio: 1`. This is **required**, primarily for iOS: iOS has a single process-wide `AVAudioSession`, and if Unity's FMOD engine is enabled it *owns* that session and forces a foreground-only category (`SoloAmbient`, because `muteOtherAudioSources = 1`). That category silences **all** audio — including the native `AVAudioPlayer` — the instant the screen locks. Disabling Unity audio leaves the native player as the sole owner of the session, so the `Playback` category set in `MediaControllerPlugin.mm` sticks and background playback works.

Consequences:
- On device, **everything** is native: meditation music + SFX via `AudioController`, and the home/menu loop via `MainMusic.cs` (also native — see below).
- In the **Editor there is no audio at all** (the Editor uses Unity `AudioSource`, which is disabled, and native plugins don't run in-Editor). Test audio on device.


### Audio file formats

- Android opens **`.ogg`** directly from the APK via `AssetManager` (relative path
  `meditation/Audio/<key>.ogg`).
- iOS `AVAudioPlayer` cannot decode OGG/Vorbis, so the same tracks are also shipped as
  **`.m4a`** (AAC) in `StreamingAssets/meditation/Audio/`, loaded by absolute path
  (`Application.streamingAssetsPath/...`).
- `NativeMediaController.AudioArg(key)` resolves the right path/extension per platform;
  `NativeMediaController.KeyFromAudioArg(path)` is the reverse. Always go through these
  rather than hard-coding `.ogg`/`.m4a`.

---

## Files

| File | Role |
|---|---|
| `AudioController.cs` | C# singleton — playback logic, play/pause/stop/next/prev, slider sync |
| `UIHelper/AudioSlider.cs` | Attached to the progress slider GameObject; self-registers with `AudioController.Instance` (see below) instead of AudioController holding an Inspector reference |
| `NativeMediaController.cs` | C# bridge — marshals calls to/from Kotlin via JNI |
| `MusicPlayer.kt` | Kotlin object — wraps Android `MediaPlayer`, plays OGG from StreamingAssets |
| `MusicForegroundService.kt` | Android foreground service — keeps process alive, shows media notification |
| `MediaControllerPlugin.kt` | Kotlin object — `MediaSession`, audio focus, playlist tracking, notification actions |
| `AudioController.cs` (home-music mode) | Home/menu background loop — replaces the old standalone `MainMusic.cs` (removed). Same `AudioController` instance handles both Home and meditation playback via `_isMeditationMode`; Home mode plays the same tracks via the native player on device (Editor uses `AudioSource`). **Foreground-only:** it pauses when the app is backgrounded so only meditation music keeps playing while locked. The pause is enforced differently per platform: on iOS via `SetMusicKeepAliveInBackground(false)` (the native layer pauses it on lock, resumes on foreground); on Android via `NativeMediaController.OnApplicationPause` relaying to `AudioController.HandleHomeBackgroundPause`. Does not set up lock-screen controls while in Home mode (`SetSessionActive(false)`). |

---

## Subscription-Gated Background Playback & Notification (`AllowPlayMusicOnBackground`)

Background playback + the OS media control panel during meditation are gated behind the
`SubscriptionService.Current.AllowPlayMusicOnBackground` benefit (see `docs/subscription.md`):

- **User with the benefit (subscribed/premium):** unchanged prior behavior — described everywhere
  else in this doc under "meditation mode" / `_isMeditationMode`. Music keeps playing when the app
  is backgrounded and the OS media control panel (notification / lock-screen card) is shown.
- **Free user:** meditation music behaves exactly like **home music** instead — it pauses on
  background and no notification/lock-screen panel ever appears. On Android this means the
  foreground service (the only thing capable of posting a notification) is never started at all.

`AudioController` snapshots the benefit once per session in `EnterMeditationMode()`:

```csharp
_meditationBgAllowed = SubscriptionService.Current.AllowPlayMusicOnBackground;
private bool MeditationNativeUIActive => _isMeditationMode && _meditationBgAllowed;
```

`MeditationNativeUIActive` — not the raw `_isMeditationMode` flag — is the actual gate at every
decision point that used to key off "is this meditation":

| Decision point | With benefit (`MeditationNativeUIActive`) | Free (`_isMeditationMode && !_meditationBgAllowed`) |
|---|---|---|
| `EnterMeditationMode()` init | `NativeMediaController.Init()` + `SetMusicKeepAliveInBackground(true)` | `InitAudioSessionOnly()` + `SetMusicKeepAliveInBackground(false)` — same as Home boot |
| `EnterMeditationMode(keepCurrentSong: true)` | Arms native UI: `SetSessionActive(true)`/`SetNowPlaying`/`SetPlaybackState`, pushes playlist | Clears playlist, `SetSessionActive(false)` — same as Home |
| `PlayMusicNative()` re-init branch | Re-inits via `Init()` | Re-inits via `InitAudioSessionOnly()` (same branch Home already used) |
| `PlayMusicNative()` now-playing branch | Arms native UI (see "Arming the Media UI from C#" below) | Takes the existing Home `else` branch |
| `AudioController.OnApplicationPause` (native resume-sync) | Runs (background playback resumed, sync position) | Skipped — handled by `HandleHomeBackgroundPause` instead, like Home |
| `HandleHomeBackgroundPause` / `OnNativeBackgroundChange` | Skipped (this session isn't paused on background) | **Runs** — meditation music pauses on background exactly like Home music |
| `ExitMeditationMode()` | Tears down as before, and resets `_meditationBgAllowed = false` | Same teardown call (`DismissNativeUI()` is a harmless no-op if only `InitAudioSessionOnly()` ever ran) |

The benefit is captured once at session entry (matching how `PopupChooseMode`'s mode/duration
limits are captured) rather than reacting live mid-session — a benefit change takes effect on the
*next* `EnterMeditationMode()` call, not the current session. `OnSubscriptionBenefitChanged` (the
existing `SubscriptionService.OnSubscriptionChanged` handler in `AudioController`) still only
refreshes the downloaded-music song list; it does not re-evaluate `_meditationBgAllowed`.

No native (Kotlin/iOS) changes were required for this — free meditation simply reuses the
already-existing Home code paths (`InitAudioSessionOnly`, `SetMusicKeepAliveInBackground(false)`,
`HandleHomeBackgroundPause`) that were built for Home music.

---

## Settings Music Toggle Scope (all music)

The music toggle on the Settings screen (`SettingSceneManager.OnMusicToggle` →
`AudioController.SetHomeMusicEnabled(bool)`, persisted as `SettingsSaveData.music`, see
`docs/save_system.md`) controls **all music — home background music *and* meditation music**.
`_musicEnabled` is the flag backing it, applied at two gates:

```csharp
// ApplySetting()  — native music volume 0 / musicSource muted when off
bool musicAudible = _musicEnabled;

// PlayMusicByName() — skip playback entirely when off
if (!_musicEnabled) { StopMusicInternal(); _isPlaying = false; return; }
```

Meditation used to be **exempt** (both gates also OR-ed in `_isMeditationMode`, so meditation
music always played regardless of the toggle — this was "Home only" scope). That exemption was
removed: the toggle now silences meditation too.

**Scope is new-sessions-only (by design).** The toggle is read at session start —
`EnterMeditationMode()` calls `ApplySetting()`, and the per-song `PlayMusicByName()` gate runs as
each track starts. A session already in progress is **not** re-muted mid-way (which is moot in
practice: Settings isn't reachable during a session). Starting a session with the toggle off plays
no music, but the chosen duration still counts down normally and the completion chime still fires —
session timing and the chime are independent of music playback. `SetHomeMusicEnabled()` still
guards its own `Stop()`/`StartHomePlayback()` with `!_isMeditationMode` (don't disturb a running
session), and `HandleHomeBackgroundPause()`'s resume branch now checks `_musicEnabled` only.

**`ChangeSong()` and the meditation pause popup when music is off.** Picking a track in
`MusicPopup` (Meditate state) emits `EventKey.ChangeSong` → `AudioController.ChangeSong`. That
method used to always `Stop()` then `PlayMusicByName()`; `Stop()` fires
`AudioPlayStateChanged(false)` and the follow-up play fires `(true)`, which
`MeditateController.OnAudioPlayStateChanged` turns into a `HideChooseMode()`. With music off,
`PlayMusicByName` skips (no `(true)`), so the stray `(false)` opened the ChooseMode pause popup and
left it open. Fix: `ChangeSong` only calls `Stop()` when `_musicEnabled` — with music off there is
nothing playing to stop, and `PlayMusicByName` still updates `_song` + the song-name label before
no-oping. (Note the meditation pause/resume UI is otherwise driven by audio play-state, so with
music off the in-session pause button — routed through `Pause()`, which early-returns when
`!_isPlaying` — does nothing; that coupling is pre-existing and out of scope here.)

## Settings Sound-Effects Toggle

The sound toggle (`SettingSceneManager.OnSoundToggle` → `AudioController.SetSoundEnabled(bool)`,
persisted as `SettingsSaveData.sound`) gates SFX. `_soundEnabled` backs it: `PlaySoundByName()`
early-returns when it's `false` (and `ApplySetting()` mutes `soundSource` in the Editor).

This toggle used to do nothing, for two reasons, both now fixed:

- **Field split:** the UI read/wrote `SettingsSaveData.sound`, but `AudioController.LoadSetting()`
  read a *second*, stale field `SettingsSaveData.soundEnabled` that the UI never wrote — so
  `_soundEnabled` was permanently its default. `soundEnabled` has been removed; `LoadSetting()` now
  reads `d.sound`. The one-time PlayerPrefs migration's legacy `SOUND_ENABLED` key also migrates into
  `d.sound` now (see `docs/save_system.md`).
- **No runtime apply:** `OnSoundToggle` only saved the value (a dead `// TODO` where the apply
  should be). It now calls `SetSoundEnabled(value)`, mirroring the music toggle's
  `SetHomeMusicEnabled` — the flag updates and `ApplySetting()` runs immediately.

Unlike music, the sound toggle has **no meditation exemption** — the only SFX going through
`PlaySoundByName` is the meditation session-complete chime, which the user is expected to be able
to silence.

---

## Gameplay-scene split (Decor / Meditate / RandomFishTank) — resolved

`AudioController` and `NativeMediaController` used to key their background-pause relay off
`AudioController.gameObject.activeInHierarchy`, assuming a **single** `GamePlayScene` prefab
that stayed active for all of Decor/Meditate/RandomFishTank and was only inactive at Home.
After that prefab was split into three independent `ScenePrefabNavigator` scenes (`DecorScene`,
`MeditateScene`, `RandomFishTankScene` — see `Assets/docs/scene_navigation.md`), this broke
silently: `AudioController`'s GameObject is actually a **permanent, always-active root object**
in `MainScene.unity` (verified directly in the scene file — it is not nested inside any of the
three gameplay prefabs, and nothing ever calls `SetActive` on it), so `activeInHierarchy` was
always `true` and the Android relay (`NativeMediaController.OnApplicationPause` →
`AudioController.HandleHomeBackgroundPause`) never fired — Home music never paused when the app
was backgrounded on Android.

**Fix:** the relay no longer checks `activeInHierarchy` at all. `NativeMediaController.OnApplicationPause`
calls `AudioController.Instance?.HandleHomeBackgroundPause(paused)` unconditionally on Android;
`HandleHomeBackgroundPause`'s own `_isMeditationMode` guard (it no-ops while meditating, since that
case is handled instead by `AudioController`'s own `OnApplicationPause`) is what correctly
distinguishes Home mode from meditation — scene/GameObject placement is no longer relevant.

---

## Background Playback (Android)

Three things work together to keep audio alive when the app is minimized or the screen is off:

1. **Foreground Service** (`MusicForegroundService`) — Android requires a foreground service with `mediaPlayback` type to allow background audio. Started in `NativeMediaController.Init()` → `Plugin.CallStatic("startForegroundService", Activity)`. Holds a `PARTIAL_WAKE_LOCK` to prevent CPU sleep.

   **`startForeground()` timing:** Android 8+ requires any service started via `Context.startForegroundService()` to call `Service.startForeground()` within ~5s, or the OS kills the process with `RemoteServiceException("did not then call Service.startForeground()")`. `MusicForegroundService.onStartCommand()` calls a shared `ensureForeground()` helper *unconditionally, before* branching on the intent's action — this covers not just the app's own explicit start call, but also a cold start triggered by the OS delivering the `ACTION_MEDIA_BUTTON` `PendingIntent` (registered via `mediaSession.setMediaButtonReceiver` in `MediaControllerPlugin.init()`, e.g. a Bluetooth/headset button press) when the service process wasn't already running. `ensureForeground()` always calls `startForeground()` to satisfy the OS contract, but only keeps the notification/wake lock when `MediaControllerPlugin.notificationEnabled` is `true` (meditation) — for Home music (`notificationEnabled == false`), it calls `stopForeground()` immediately afterward so no notification is ever left visible, per the no-notification invariant Home music relies on.

2. **Native MediaPlayer** (`MusicPlayer.kt`) — Android's `MediaPlayer` is not tied to Unity's audio output stream. Unity `AudioSource` goes silent when the activity pauses; `MediaPlayer` does not.

3. **Audio Focus** (`MediaControllerPlugin.kt`) — Requests `AUDIOFOCUS_GAIN` on init so the OS knows this app owns audio output. Without this, Android can silently duck or stop playback.

Audio files live in `StreamingAssets/meditation/Audio/*.ogg` and are opened directly from the APK via `AssetManager`.

---

## Background Playback (iOS)

`MediaControllerPlugin.mm` owns an `AVAudioPlayer` for music and a second one for one-shot SFX. Background playback relies on:

1. **`UIBackgroundModes = audio`** — added to Info.plist by `iOSBuildPostProcessor.cs`.
2. **`AVAudioSessionCategoryPlayback`, active** — Unity defaults to `Ambient` (no background) and resets it on `applicationDidBecomeActive`; `ApplyPlaybackCategory()` re-asserts Playback on init and on every resign/background/foreground/interruption notification.
3. **Native player** — `AVAudioPlayer` keeps producing audio while backgrounded, unlike Unity's `AudioSource`.

**Background keep-alive:** When the app resigns active / enters background, Unity calls `UnityPause` which can `setActive:NO`. The resign/background notification blocks re-apply Playback and call `[_musicPlayer play]` again. These blocks run on the **iOS main run loop** (which keeps executing in the background while audio plays), so recovery does **not** depend on Unity — the same reason Android handles media actions natively (see below).

**Foreground-only tracks (`_musicKeepAliveInBackground`):** The keep-alive blocks above would otherwise resume *any* playing track on background, but home music must pause when locked. `_PlayMusic` defaults the flag to `true` (meditation keeps playing); `MainMusic` calls `_SetMusicKeepAliveInBackground(false)` after starting its track, so the resign/background block pauses it instead of resuming it. `_isAudioPlaying` is left `true`, so the become-active (foreground) block resumes it on return. With home music paused and no other audio, iOS suspends the run loop — and because game time freezes while suspended, `MainMusic`'s `_playEndTime` advance timer stays correct without any managed background bookkeeping (which is why `MainMusic.OnApplicationPause` early-returns on iOS).

**Lock-screen controls** (`MPRemoteCommandCenter`) drive the native player **directly** (play/pause/next/prev/toggle) so they work while backgrounded, then send `UnitySendMessage` only for deferred UI sync. Next/prev resolve from a native playlist (`_SetPlaylistIOS` + `RefreshAdjacent`) mirroring the Android `MediaControllerPlugin.kt` logic for each `PlayMode`. Natural track-end auto-advances natively via the `AVAudioPlayerDelegate`.

---

## Session-complete Chime in the Background (both platforms)

When the app is backgrounded mid-session, `MeditateController.OnApplicationPause(true)` schedules a **native** meditation timer (`SetMeditationTimer(seconds, "sound_session_complete")`). When it fires — even while locked — the native code stops the music and **plays the chime natively** (Android `SfxPlayer`, iOS `_PlaySfx`), then notifies Unity (`OnMeditationTimerExpired` → `OnBackgroundTimerExpired`).

- The native timer is the **source of truth** for background completion. `MeditateController.OnTimeEnded()` early-returns when `_isInBackground` so it neither cancels the native timer (which would kill the chime) nor double-plays it — important on iOS where Unity's `Update()` keeps running in the background.
- Android `setMeditationTimer` defers tearing down the `MediaSession` / foreground service until the chime finishes (via `SfxPlayer.play(..., onDone)`) so the process and audio focus stay alive long enough for it to be heard.

---

## Arming the Media UI from C# (both platforms)

The native notification/lock-screen UI is not automatic — `AudioController` must explicitly call
three `NativeMediaController` methods to show it:

```
NativeMediaController.Instance.SetSessionActive(true);   // Android: MediaSession.isActive = true
                                                           // iOS: no-op — nowPlayingInfo non-nil already governs visibility
NativeMediaController.Instance.SetNowPlaying(title, artist, durationSec);
NativeMediaController.Instance.SetPlaybackState(true);
```

These run **unconditionally whenever a song starts or resumes while `MeditationNativeUIActive` is
true** (meditation mode *and* the user has the `AllowPlayMusicOnBackground` benefit — see
"Subscription-Gated Background Playback & Notification" above) — in `PlayMusicNative()` (new song)
and in `EnterMeditationMode()` (resuming a song that was already playing from home, e.g.
`AutoPlay` mode with nothing chosen). Home music, and free (non-benefit) meditation, both take the
`else` branch instead and call `SetSessionActive(false)`, which is what keeps the media bar off.

There used to be an additional one-shot gating flag (`_systemUIAuthorized`, set only by
`OnGoMeditate()` and consumed the first time the UI was armed) meant to restrict *when* the
notification could appear. It was removed: being in meditation mode is already sufficient
authorization, and the extra gate could end up `false` at the moment `PlayMusicNative` /
`EnterMeditationMode` ran (depending on event ordering), silently skipping all three calls above —
music kept playing natively, but the notification/lock-screen banner never appeared on either
platform. If you see that symptom again, check the `[Audio] SetNowPlaying` / `[Audio]
SetPlaybackState` log lines (`SetSessionActive` itself only logs on failure) to confirm whether
these calls are being reached at all before suspecting a platform-specific SDK/permission issue.

**A second way the same symptom can happen:** `EnterMeditationMode(keepCurrentSong: true)`
guards the three calls above with `_song != null`. `_song` can be `null` at that point even
though home music was actively playing — `OnMeditateButtonClicked()` emits `EventKey.GoMeditate`
*before* the meditation screen activates, so `AudioController.OnGoMeditate() → RefreshSongList()`
runs first and clears `_song` whenever the home track isn't part of the newly selected mode's
track list. `EnterMeditationMode` now handles this: if `keepCurrentSong` was requested but
`_song` came back `null`, it falls back to `PlayRandomMusic()` instead of silently skipping
`SetSessionActive`/`SetNowPlaying`/`SetPlaybackState`. (`GetRandomSong()` also guards against
`_song == null` for the same reason — it used to NRE on `_song.key` when Next/Previous was
pressed while stuck in this state.)

---

## Android Native Media Notification (OS UI Controls)

The notification bar / lock screen player UI is built entirely in `MusicForegroundService.kt`. It is **not** a system-provided widget — the app constructs a `Notification` manually with action buttons.

### How the notification is built

`MusicForegroundService.buildNotification()` creates a `Notification` with:
- `Notification.MediaStyle` — tells Android this is a media notification.
- A `MediaSession.Token` attached via `setMediaSession(token)` — links to the active `MediaSession` so lock screen and Bluetooth controls work.
- `setOngoing(true)` when playing — prevents the user from swiping it away.
- `setVisibility(VISIBILITY_PUBLIC)` — shows on the lock screen without needing to unlock.

**Button visibility** is determined by `showPrev` / `showNext` booleans derived from the current play mode and the skip entitlement:
```kotlin
val isRepeatOne = mode == 3
val skipAllowed = MediaControllerPlugin.skipEnabled
val showPrev = skipAllowed && !isRepeatOne && MediaControllerPlugin.pendingPrevPath.isNotEmpty()
val showNext = skipAllowed && !isRepeatOne && MediaControllerPlugin.pendingNextPath.isNotEmpty()
```
- `skipEnabled == false`: both buttons hidden (premium feature not unlocked — see "Premium skip gating" below).
- RepeatOne: both buttons hidden.
- NonRepeat at first song: Previous hidden (`pendingPrevPath` is empty).
- NonRepeat at last song: Next hidden (`pendingNextPath` is empty).
- Shuffle / RepeatAll: both buttons shown (always have adjacent tracks).

### Updating the notification

Two companion methods on `MusicForegroundService`:
- `MusicForegroundService.updateTitle(title)` — called from `MediaControllerPlugin.setMetadata()` whenever a new song starts.
- `MusicForegroundService.updateNotification(isPlaying)` — called from `MediaControllerPlugin.updatePlaybackStateAt()` on every play/pause or mode change. Swaps the Play/Pause button icon and rebuilds.

Both call `notificationManager.notify(NOTIFICATION_ID, buildNotification())` internally.

### When notification buttons are pressed

Each button sends a `PendingIntent` that fires an `Intent` back to `MusicForegroundService` with one of four action strings:
```
network.spiro.ACTION_PLAY
network.spiro.ACTION_PAUSE
network.spiro.ACTION_NEXT
network.spiro.ACTION_PREV
```
`onStartCommand` catches these and routes them to `MediaSession.transportControls`, which fires the corresponding `MediaSession.Callback` method in `MediaControllerPlugin`.

### Premium skip gating (both platforms)

Skipping tracks (next/previous) is a premium feature. It is gated by the **same** entitlement as the rest of the app: `SubscriptionService.HasBenefit()` (see `docs/subscription.md`).

Flow:
1. `AudioController.EnterMeditationMode()` calls `NativeMediaController.Instance.SetSkipEnabled(SubscriptionService.HasBenefit())` right after arming the native UI.
2. `NativeMediaController.SetSkipEnabled(bool)` bridges to the native layer:
   - **Android**: `MediaControllerPlugin.setSkipEnabled(enabled)` sets the `skipEnabled` flag, then rebuilds the `PlaybackState` skip actions and re-posts the notification.
   - **iOS**: `_SetSkipEnabled(enabled)` sets `_skipEnabled` and toggles `nextTrackCommand.enabled` / `previousTrackCommand.enabled` on the `MPRemoteCommandCenter` (hides the lock-screen buttons).

When skipping is disabled the buttons are **hidden**, not just no-op'd:
- Android: `skipEnabled` is AND-ed into both `buildNotification()`'s `showPrev`/`showNext` and `updatePlaybackStateAt()`'s `skipActions`. The `onSkipToNext` / `onSkipToPrevious` callbacks also early-return as defense-in-depth (covers hardware/Bluetooth buttons).
- iOS: the command `.enabled = NO` removes the buttons; the `nextTrackCommand` / `previousTrackCommand` handlers also early-return.

The in-app buttons (`MeditateController.OnNextTrackBtn` / `OnPreviousTrackBtn` / `OnChangeModeBtn`) and the C# native callbacks (`NativeMediaController.OnNativeNext` / `OnNativePrev`) apply the same `SubscriptionService.HasBenefit()` guard. The flag is pushed on meditation entry; a subscription change mid-session isn't re-pushed (rare — the subscription UI isn't reachable during an active session).

### Tearing down the notification

The notification/lock-screen UI must disappear as soon as a meditation session ends, however it
ends (timer completes, user taps End, or the user just navigates away from the meditation screen).

- `AudioController.ExitMeditationMode()` (called from `MeditateController.OnDisable()`, which runs
  on **every** exit from the meditation screen) calls `DismissNativeUI()` unconditionally. The
  three completion handlers (`OnTimeEnded`, `OnBackgroundTimerExpired`,
  `OnMeditationEndedByUser`) also call it directly for immediate teardown before the popup shows;
  `DismissNativeUI()` is idempotent, so the second call from `OnDisable()` is a harmless no-op.
- `DismissNativeUI()` → `NativeMediaController.DismissNativeUI()` → `MusicPlayer.stop()`,
  `stopForegroundService`, `MediaControllerPlugin.release()`. On the next `PlayMusicByName`, the
  `_nativeUIDismissed` flag makes `PlayMusicNative` re-init via `InitAudioSessionOnly()` when not
  in meditation mode — so home music resumes exactly like a fresh app open, with no banner.

**Degraded-banner race (fixed):** every end-of-session path calls `AudioController.Stop()`
*before* `DismissNativeUI()`. `Stop()` → `SetPlaybackState(false)` → `updatePlaybackStateAt()` →
`MusicForegroundService.updateNotification()` → `rebuildNotification()` → `notify(...)`, deferred
onto `MediaControllerPlugin`'s `mainHandler`. Because the session is still alive at that point,
this re-posts a **valid** MediaStyle notification. `DismissNativeUI()` then runs and
`MediaControllerPlugin.release()` releases and nulls `mediaSession` — but that leaves the
notification just posted by `Stop()` pointing at a now-dead session token. Android drops the
seekbar/time from a media notification whose session is dead, producing exactly the degraded
banner (Play/Next/Previous buttons + title, no time).

Removing that stale notification needs two things: it must run *after* `Stop()`'s re-post, and it
must actually detach the **foreground** notification — a plain `NotificationManager.cancel()`
called from outside the service (e.g. via a context) is silently ignored by Android as long as
`MusicForegroundService` still owns that notification ID as its foreground notification; only the
service itself calling `stopForeground(STOP_FOREGROUND_REMOVE)` (or being destroyed) actually
removes it. Relying on the async `stopService() → onDestroy()` teardown for that meant removal was
a race against `Stop()`'s re-post — intermittent, and unrelated to backgrounding, exactly as
observed.

Three things close this:
1. `rebuildNotification()` no-ops when `MediaControllerPlugin.sessionToken == null` — protects
   other null-session rebuild paths (e.g. `updateTitle` during teardown) from posting the
   degraded form.
2. `MusicForegroundService.clearForeground()` (companion function) synchronously calls
   `stopForeground(STOP_FOREGROUND_REMOVE)` + `notificationManager.cancel(NOTIFICATION_ID)` on the
   **live service instance** — the only way to reliably detach a foreground notification.
3. `MediaControllerPlugin.release()`'s `mainHandler.post` block calls `clearForeground()` **last**,
   after releasing the session. Because this post is enqueued on the same single-threaded
   main-looper queue as `Stop()`'s earlier `notify()`, and `Stop()` always runs first (it's called
   before `DismissNativeUI()`), `clearForeground()` is guaranteed to run *after* that re-post —
   deterministically detaching the banner every time. `release()` then also calls `stopService()`
   (full teardown / wake lock release) and a context `NotificationManager.cancel()` as a fallback
   for the case where the service was already destroyed and a stray `notify()` posted a plain
   (non-foreground) notification.

**Zombie notification after returning to Home (fixed):** the fixes above make teardown remove the
notification, but the very next `PlayMusicNative()` call for **Home** music re-posts it — producing
a notification whose buttons work (they drive the live Home session) but whose title/play-pause icon
never update again, because Android detached the visual/style from the original render.

The cause: `_nativeUIDismissed` makes `PlayMusicNative()` call `InitAudioSessionOnly()` →
`MediaControllerPlugin.init()`, which creates a **new** `MediaSession` for Home music (Home
legitimately needs a session so `SetPlaybackState` etc. don't no-op — it just must never surface a
notification). That makes `sessionToken` non-null again, so `rebuildNotification()`'s
`sessionToken == null` guard no longer blocks the very next `updateNotification()` call (triggered by
Home's own `SetPlaylist`/`updatePlaybackState`), and the banner gets re-posted against a
soon-to-be-destroyed service instance — a stale, unupdatable "zombie".

The fix: `sessionToken == null` is the wrong signal for "must not show a notification" — a live
session doesn't mean meditation is active. `MediaControllerPlugin.notificationEnabled` is an explicit
flag decoupled from session existence:
- `startForegroundService()` (the meditation-only entry point) sets it `true`.
- `stopForegroundService()`, `release()`, and the meditation-timer's background teardown all set it
  `false` — `release()` sets it synchronously *before* posting to `mainHandler`, so it is already
  `false` by the time any Home-restart `notify()` reaches the queue.
- `rebuildNotification()`'s guard is now
  `if (!MediaControllerPlugin.notificationEnabled || MediaControllerPlugin.sessionToken == null) return`.

With this, Home re-creating a `MediaSession` no longer re-enables the notification; only
`startForegroundService()` (meditation) does.

### Diagnosing intermittent show/hide failures (log instrumentation)

Despite the fixes above, the notification can still intermittently fail to show on entering
Meditate or fail to hide when a session ends — this hasn't been fully root-caused (no single
static bug found; several guards/races are plausible: `AudioController.ExitMeditationMode()`'s
`_isMeditationMode` guard, `PlayMusicNative()`'s `Init()` vs `InitAudioSessionOnly()` branch,
`MusicForegroundService.rebuildNotification()`'s silent guard, `MediaControllerPlugin.release()`'s
previously-silent swallowed catch, the SFX-completion-gated meditation-timer teardown, and the
missing runtime `POST_NOTIFICATIONS` request on API 33+).

**Related but distinct symptom — OS-level media control lingering after returning Home (fixed):**
everything above is about the app's *own* `MusicForegroundService` notification. A separate
symptom is Android's OS-level media control surface (the system "media" card in the notification
shade / lock screen on Android 11+, driven purely by `MediaSessionManager` off of any
`isActive = true` session, independent of whether an app posts its own notification) staying
visible after leaving Meditate. Log trace showed the app's own notification tearing down cleanly
(`clearForeground()` + `cancel()` + service `onDestroy()` all completing), yet the OS media
control still appeared — ruling out `MusicForegroundService`/`notificationEnabled` as the cause.

The cause: `MediaControllerPlugin.init()` set `isActive = true` unconditionally at `MediaSession`
creation, for **both** the meditation path (`Init()`) and the Home-only path
(`InitAudioSessionOnly()`). Returning Home re-creates a fresh session via
`InitAudioSessionOnly()` (`PlayMusicNative()`'s re-init branch, since `_nativeUIDismissed` is
true after leaving Meditate) — that session is briefly `active=true` at the moment of creation,
before the Home branch's separate, asynchronously-queued `SetSessionActive(false)` call catches
up. An active session is exactly what the OS media control keys off, and some OEM skins don't
reliably clear it the instant `isActive` flips back to `false` moments later.

The fix: `init()` now creates the session with `isActive = false`. Meditation entry points
(`PlayMusicNative()`'s meditation branch, `EnterMeditationMode()`'s keep-current-song branch)
already call `SetSessionActive(true)` explicitly right after arming the session — see "Arming the
Media UI from C#" above — so this is a no-op for meditation and simply removes the window where
Home's session was briefly active with no purpose.

**Follow-up regression (fixed): notification missing on Meditate entry, appearing (degraded) on
exit instead.** Making `init()` create the session inactive broke meditation's *own* notification:
`NativeMediaController.Init()` (Android) calls `Plugin.init(Activity)` then immediately
`Plugin.startForegroundService(Activity)`, and the service's initial `onStartCommand` posts the
**first** notification via `buildNotification()`, which links `Notification.MediaStyle` to the
session's token via `setMediaSession(token)` — at that point the session was still inactive (the
explicit `SetSessionActive(true)` in `PlayMusicNative`'s meditation branch runs much later, only
once a song actually starts playing). Android silently degrades/hides a `MediaStyle` notification
whose session was inactive at that first render, and does **not** retroactively fix it once the
session becomes active and subsequent `notify()` calls fire (`SetNowPlaying`/`SetPlaybackState`/
`PushAdjacentTracksToNative` all re-notify) — explaining why it stayed invisible on entry, then a
stale/degraded version surfaced once exit-path `notify()` calls (`Pause()`/`Stop()`) raced ahead of
teardown.

The fix: `NativeMediaController.Init()` now calls `Plugin.CallStatic("setSessionActive", true)`
immediately after `Plugin.init(Activity)` and **before** `Plugin.startForegroundService(Activity)`,
so the session is already active by the time the service builds its first notification. Home's
`InitAudioSessionOnly()` is untouched — it never calls `setSessionActive(true)`, so its session
stays inactive and the OS-level media control fix above still holds.

**Third variant (fixed): OS media control still lingering after ending meditation, even though our
own notification/session teardown is provably clean.** A log capture of end-meditation → Home
showed `release()`'s teardown completing fully (`clearForeground()` → `stopService()` →
`cancel(1001)` → "teardown block completed OK") and Home's fresh session created correctly
`active=false` — i.e. both mechanisms above were confirmed working, yet the system media control
still showed. Root cause is a different, Android-11+-specific behavior: the OS's own media
resumption feature (the "Media" card in the notification shade / lock screen) is driven by the
**last `PlaybackState` a `MediaStyle` session reported**, and Android deliberately keeps offering
resumption for a session last seen as `STATE_PAUSED` — even after the notification is cancelled and
the session released — since that's indistinguishable from "temporarily paused, might resume soon"
by design. Every teardown path only ever called `updatePlaybackState(false)`, i.e.
`PlaybackState.STATE_PAUSED`, never `STATE_STOPPED` — there was no code path that told the OS
playback had actually *ended* rather than merely paused.

The fix: `MediaControllerPlugin.markSessionStopped()` sets the session's `PlaybackState` to
`STATE_STOPPED` immediately before `mediaSession?.release()`, in both `release()` and the
meditation-timer's background-completion `teardown` Runnable — the two places a session is ever
torn down. This is the documented Android signal that ends resumption eligibility, as opposed to
`STATE_PAUSED`.

**Fourth variant, OEM-specific (not app-fixable): OnePlus/OxygenOS media control survives even a
full force-stop.** On a OnePlus device, a repro showed the control still present after every one of
the above mechanisms was confirmed correctly torn down by log — including after fully force-stopping
the app (which kills the process, and with it every `MediaSession`/notification/audio-focus resource
the app owned, automatically, via the OS). If the control survives the owning process being killed
outright, it cannot be driven by anything this app's code does at runtime — the code fixes above
stand (they're correct and necessary), but this remaining symptom is OxygenOS caching/rendering a
stale "recent media" snapshot independent of live app/session state. Not something `MediaSession`/
notification APIs can force-clear from the app side.

**Not OS-version-dependent — a genuine, separate boot-race bug (fixed): notification showing on
Xiaomi at cold boot, before ever entering Meditate.** Traced to `AudioController.Start()`'s `else`
branch (originally intended only for Editor play-in-scene testing, per its comment) calling the
**full** `NativeMediaController.Instance.Init()` — which starts the real foreground-service
notification. `AudioController`'s GameObject is a permanent, always-active root object in the main
scene (see "Gameplay-scene split" above), so Unity calls its `Start()` automatically on frame 1,
racing against `LoadingSceneManager`'s boot sequence calling `AudioController.InitHomeMusic()`
(which sets `_homeMusicInitialized = true`, making `Start()` take the correct `if` branch instead).
Which one wins is a matter of per-device frame/IO timing (slower storage, GC pauses, etc.) — not an
OEM quirk — so it can show up on one device and not another despite being the same underlying race
everywhere. When the fallback `else` branch wins, nothing ever tears down the notification it starts,
since that branch isn't expected to run in a production build at all.

The fix: the fallback now calls `NativeMediaController.Instance.InitAudioSessionOnly()` instead of
`Init()`. This is idempotent with the `InitHomeMusic()` call that follows shortly after regardless of
which one wins the race (Kotlin's `init()` no-ops if a session already exists), and is functionally
identical to `Init()` in the Editor (both native calls are `#if UNITY_ANDROID/IOS && !UNITY_EDITOR`
no-ops there).

Diagnostic logs (tagged `[NotifDiag]`, e.g. `[Audio][NotifDiag]` in C# / `[MediaCtrl][NotifDiag]`
and `[FGService][NotifDiag]` in Kotlin) were added at these guard/branch points to make the next
repro diagnosable from a log dump, without changing any behavior:
- `AudioController.cs`: `EnterMeditationMode`, `ExitMeditationMode` (both guard outcomes),
  `PlayMusicNative` (re-init branch decision), `DismissNativeUI`.
- `NativeMediaController.cs`: success-confirmation logs on `Init`/`DismissNativeUI`/`Release`,
  `InitAudioSessionOnly` entry, `SetMeditationTimer`'s `seconds <= 0` guard.
- `MeditateController.cs`: `OnDisable`, `OnTimeEnded`, `OnBackgroundTimerExpired`,
  `OnMeditationEndedByUser` (guard outcomes), `OnApplicationPause`'s background-timer arm
  condition, `BackToMenu`.
- `MediaControllerPlugin.kt`: `startForegroundService`/`stopForegroundService`, `release()`
  (including the previously-silent catch), the `setMeditationTimer` fired Runnable + its deferred
  `teardown` Runnable.
- `MusicForegroundService.kt`: `rebuildNotification()`'s skip reason and successful `notify()`
  calls, `onTaskRemoved`/`onDestroy` entry, and a one-time `areNotificationsEnabled()` checkpoint
  in the initial `onStartCommand` branch (to catch the missing-permission theory).

To capture a repro: build to an Android device, reproduce the flaky show/hide, then run
`adb logcat -v time | grep -E "Unity|SpiroAudio"` during the repro window — `LogManager` (C#)
routes through `Debug.Log`, which lands under the `Unity` tag, interleaved by wall-clock time
with the Kotlin `Log.d("SpiroAudio", ...)` lines, so a single capture covers both sides of the
state machine.

---

## OS Media Controls — Background Action Handling

### The problem (why actions must be handled in native)

`UnitySendMessage` delivers messages to Unity's main game thread. When the app is backgrounded, Unity's main thread suspends, so the message queue does not drain until the app returns to foreground. This means: if the callback chain for a button press only calls `UnitySendMessage`, the action is deferred — the music keeps playing until the user reopens the app.

### The fix: native-first callbacks

`MediaSession.Callback` in `MediaControllerPlugin.kt` handles the actual audio operation **directly in native**, then sends `UnitySendMessage` only for UI state sync (which can safely be deferred):

**Play / Pause** (immediate in background):
```
OS button tap
  → MusicForegroundService.onStartCommand (Intent action)
  → MediaSession.transportControls.pause() / .play()
  → MediaSession.Callback.onPause() / .onPlay()
  → MusicPlayer.pause() / .resume()             ← immediate, no Unity needed
  → MediaControllerPlugin.updatePlaybackState()  ← updates notification icon immediately
  → UnitySendMessage("OnNativePause/Play")       ← deferred UI sync when Unity resumes
```

**Skip Next / Previous** (immediate in background via precomputed paths):
```
OS button tap
  → MusicForegroundService.onStartCommand
  → MediaSession.transportControls.skipToNext()
  → MediaSession.Callback.onSkipToNext()
  → reads pendingNextPath (precomputed for current play mode)
  → MusicPlayer.play(pendingNextPath)            ← immediate
  → MediaControllerPlugin.updatePlaybackState(true)
  → UnitySendMessage("OnNativeSkippedTo", assetPath)  ← Unity syncs state on resume
```

If `pendingNextPath` is empty (NonRepeat at last song, or RepeatOne), the callback returns early and nothing plays.

### Full playlist push (adjacent track precomputation)

When `AudioController` starts a song via `PlayMusicNative`, it calls `PushAdjacentTracksToNative()`, which sends the **full ordered playlist** to `MediaControllerPlugin.setPlaylist(pathsCsv, titlesCsv, currentIndex, playMode)`. Native stores the whole list so it can resolve any number of consecutive background skips without waiting for Unity.

`setPlaylist` calls `refreshAdjacentFromPlaylist()` which computes `pendingPrevPath` / `pendingNextPath` according to the active play mode (see Play Modes below). It then calls `updatePlaybackStateAt()` to immediately rebuild the notification and lock-screen button state.

**`SetPlayMode()` in `AudioController` also calls `PushAdjacentTracksToNative()`** so that changing the mode in-game updates the native notification instantly, without waiting for the next song change.

### Unity state sync after a background skip

When the app returns to foreground, Unity processes the queued `UnitySendMessage("OnNativeSkippedTo", assetPath)`. `NativeMediaController.OnNativeSkippedTo` calls `AudioController.SyncToNativeSong(assetPath)`, which:
1. Extracts the song key from the path.
2. Finds the `SongConfig` in `_songList`.
3. Reads the current duration from native (`MusicPlayer.getDurationMs()`).
4. Updates `_song`, `_duration`, slider, now-playing metadata.
5. Calls `PushAdjacentTracksToNative()` again with the new adjacent paths.
6. Emits `AudioPlayStateChanged(true)` so `MeditateController` UI syncs.

Full callback chain for a background skip action:
```
OS button tap
  → MusicForegroundService (Intent)
  → MediaSession.Callback
  → MusicPlayer (native, immediate)
  → [app foregrounded]
  → UnitySendMessage delivered
  → NativeMediaController.OnNativeSkippedTo
  → AudioController.SyncToNativeSong
  → EventManager.Emit(AudioPlayStateChanged)
  → MeditateController.OnAudioPlayStateChanged  ← UI updates
```

---

## Background Earphone Resume — Popup State Discard

### The problem

When music is paused the `PopupChooseMode` popup appears. The user can change mode / time before resuming. If the user:

1. Changes mode or time in the popup
2. Locks the screen (app goes to background)
3. Presses the earphone play button

…the earphone correctly resumes music in the background via the native layer. But when the app was later opened, `MeditateController.OnAudioPlayStateChanged(true)` saw `isRestartSession = true` (set by `ApplyRestartCheck` inside `OnNativePlay`) and restarted the session with the new mode/time — wrong behavior.

**Desired behavior:**
- **Background earphone resume** — discard any pending popup changes; just resume the current music. When user opens the screen, nothing changes (popup is already hidden, session is running).
- **Foreground earphone resume** — apply changes normally; if mode/time changed, restart the session.

### Android timing quirk

On Android, when the earphone play button is pressed while the app is backgrounded, Android **brings the app to the foreground first** before firing the media button event. The sequence in a single Unity frame (~8 ms apart):

```
OnApplicationPause(false)        ← Android wakes up the activity
UnitySendMessage("OnNativePlay") ← earphone event arrives ~8 ms later, same frame
```

A simple `_isInBackground` flag read in `OnNativePlay` would already be `false` by the time the event arrives — the check misses.

### Fix: `_resumedFromBackground` + 2-frame coroutine (`PopupChooseMode.cs`)

`OnApplicationPause(false)` sets `_resumedFromBackground = true` and starts a coroutine that clears it after 2 frames. Because `OnNativePlay` fires in the **same frame**, it sees the flag still `true` and identifies the event as a background wakeup.

```
Frame N:
  OnApplicationPause(false) → _resumedFromBackground = true, coroutine started
  OnNativePlay              → sees true → discard changes, restore _finalMode/_finalTime

Frame N+2 (no OnNativePlay received):
  ClearResumedFlagAfterDelay → _resumedFromBackground = false
  (user manually returned to foreground — next earphone press applies changes normally)
```

### What "discard changes" means in `OnNativePlay`

When `_resumedFromBackground` is `true`, `OnNativePlay` does **all** of:

| Action | Why |
|---|---|
| `MeditationManager.isRestartSession = false` | Prevents `MeditateController` from restarting the session |
| `GameModeManager.Instance.SetMode(_finalMode)` | Restores the mode that was active when the session was paused; this fires `OnEffectiveModeChanged` → `UpdateIconMode()` so the mode icon reverts |
| `SetSelectorActive(_finalMode)` | Resets the frame selector inside the popup UI |
| `_hourPicker / _minutePicker SetValue(...)` | Resets the time pickers to `_finalTime` |
| `MeditationManager.meditateTime = _finalTime` | Keeps the manager in sync with the restored time |

`_finalMode` and `_finalTime` are captured by `SetState(Pause)` and `SetMeditateTime()` respectively when the popup is first opened — they represent the session state at the moment of pause.

### Key files

| File | Role in this flow |
|---|---|
| `PopupChooseMode.cs` | Owns `_finalMode`, `_finalTime`, `_resumedFromBackground`, `OnNativePlay`, `ApplyRestartCheck` |
| `NativeMediaController.cs` | Emits `EventKey.NativePlay` then calls `AudioController.Resume()` |
| `MeditateController.cs` | Listens to `AudioPlayStateChanged`; reads `isRestartSession` to decide restart vs. resume |

---

## Slider Sync (Important)

`AudioController.Update()` polls `MusicPlayer.getPositionMs()` every second and sets `audioSlider.value` to show progress.

**Critical:** `audioSlider.value` assignments use the `_updatingSlider` guard flag to prevent `onValueChanged` from firing `OnProgressChanged → SeekMusic()`. Without this, every 1-second update would trigger an async `MediaPlayer.seekTo()`, causing audio to stutter and restart on screen.

Only user drag input (no flag set) should reach `OnProgressChanged` and trigger a real seek.

### AudioSlider (decoupled reference)

`AudioController` no longer holds an Inspector-assigned reference to the progress slider. Instead, `UIHelper/AudioSlider.cs` is attached directly to the slider GameObject in the scene:

- `AudioSlider.OnEnable()` calls `AudioController.Instance.RegisterAudioSlider(this)`, which stores the component, wires `onValueChanged → OnProgressChanged`, and syncs the slider to the current `_duration`/`_position`.
- `AudioSlider.OnDisable()` calls `AudioController.Instance.UnregisterAudioSlider(this)`, which removes the listener and clears the reference.

Because Unity calls `OnEnable`/`OnDisable` whenever `activeInHierarchy` changes (including via a parent being toggled), this reproduces the old `audioSlider.gameObject.activeInHierarchy` guard automatically — `AudioController`'s internal `audioSlider` property is simply `null` whenever no active slider is registered. Any scene/screen that wants to display playback progress just needs an `AudioSlider` component on its slider; no wiring in `AudioController`'s Inspector is required.

---

## Play Modes

`PlayMode` enum (defined in `MeditationTypes.cs`) controls what happens when a song ends or the user skips. Integer values are shared between C# and Kotlin — do not renumber.

| Mode | Value | C# behavior | Native behavior |
|---|---|---|---|
| `Shuffle` | 0 | Random song (≠ current) on next/auto-advance | Random `pendingNextPath`; sequential `pendingPrevPath`; both skip buttons shown |
| `NonRepeat` | 1 | Sequential; stops at last song; no wrap | Empty `pendingPrevPath` at first song, empty `pendingNextPath` at last song; buttons hidden at boundaries |
| `RepeatAll` | 2 | Sequential with wrap | Wrapping prev/next; both skip buttons always shown |
| `RepeatOne` | 3 | Same song; `PlayNext`/`PlayPrevious` are no-ops | `pendingNextPath` = same song (for auto-advance loop); `pendingPrevPath` = empty; both skip buttons hidden |

### Selection persistence

The user's chosen play mode (cycled via `MeditateController.OnChangeModeBtn`) is remembered across app
restarts. It's stored on `MeditationManager.lastSelectedPlayMode`, a property that writes through to
`MeditationSaveData.lastPlayMode` (the `PlayMode` enum as an int; `0` = Shuffle, the default). On entering
the meditate screen, `MeditateController` reads `lastSelectedPlayMode` and applies it via
`AudioController.SetPlayMode`. Note this is distinct from `MeditationSaveData.playMode` (a string used by
`MeditationAudioService` for the playlist mode).

### How each mode is enforced

**C# (`AudioController.cs`):**
- `PlayNext()` / `PlayPrevious()` return early for `RepeatOne`.
- `PlayNext()` / `PlayPrevious()` return early for `NonRepeat` at last/first song.
- `SetPlayMode(mode)` calls `PushAdjacentTracksToNative()` immediately so native reflects the new mode without waiting for a song change.

**Kotlin (`MediaControllerPlugin.kt`):**
- `onSkipToNext()` / `onSkipToPrevious()` return early if `playMode == 3` (RepeatOne).
- `refreshAdjacentFromPlaylist()` computes `pendingPrevPath`/`pendingNextPath` per mode:
  - RepeatOne: next = same track, prev = empty.
  - NonRepeat: empty strings at boundaries (no wrap).
  - RepeatAll: wrap at both ends.
  - Shuffle: random next (excludes current index), sequential prev.
- `updatePlaybackStateAt()` sets `PlaybackState` actions to hide lock-screen skip buttons:
  - RepeatOne: neither skip action enabled.
  - NonRepeat: skip action hidden when at the corresponding boundary.
  - Others: both skip actions always enabled.
- `setPlaylist()` calls `updatePlaybackStateAt()` at the end so the notification and lock-screen controls rebuild immediately when the mode changes.

---

## Init / Teardown

```
AudioController.Start()
  → Init() — loads song list from MeditationManager, loads settings
  → NativeMediaController.Init()
       → Plugin.init(Activity)         — creates MediaSession, requests audio focus
       → Plugin.startForegroundService — starts MusicForegroundService

AudioController.OnDestroy()
  → NativeMediaController.Release()
       → MusicPlayer.stop()
       → Plugin.stopForegroundService
       → Plugin.release()              — releases MediaSession, abandons audio focus
```

### Downloaded tracks in the song list at boot

`AudioController._songList` (built by `RefreshSongList()` from
`MeditationManager.GetTracksForCurrentMode`) only includes downloaded tracks once
`MeditationManager._downloadedSongs` is populated — which happens in
`AudioController.OnDownloadedTracksChanged()` → `AudioDownloadService.BuildSongConfigs()`. That in
turn needs `AudioDownloadService.Initialize()` to have run `ScanDownloadedFiles()`.

```
LoadingSceneManager.SetupAudioDownloadService()
  → AudioDownloadService.InitAsync()                 — sets Instance + audio directory only
  → InitializeAudioDownloadServiceAsync().Forget()
       → AudioDownloadService.Initialize()           — LoadAudioConfig() (API, falls back to cache),
                                                       ScanDownloadedFiles(), _isInitialized = true,
                                                       raises OnDownloadedTracksChanged
AudioController.InitHomeMusic()
  → subscribes OnDownloadedTracksChanged; if IsInitialized already → OnDownloadedTracksChanged() now
AudioController.OnDownloadedTracksChanged()
  → MeditationManager.RefreshDownloadedSongs(BuildSongConfigs()) → RefreshSongList()
```

Before this boot call existed, `Initialize()` only ran when `MusicPopup` opened, so on a fresh app
launch `_songList` held built-in tracks only (Next/Previous cycled through e.g. 4 tracks) until the
user opened the sound library. `Initialize()` is guarded by `_isInitialized`, so `MusicPopup`'s call
is a no-op afterwards. `RefreshConfig()` after login still re-fetches the config if the boot-time
fetch ran before credentials existed.
