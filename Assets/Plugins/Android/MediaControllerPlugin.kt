package network.spiro

import android.app.Activity
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.media.MediaMetadata
import android.media.session.MediaSession
import android.media.session.PlaybackState
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.util.Log
import com.unity3d.player.UnityPlayer

object MediaControllerPlugin {

    private const val CONTROLLER_OBJECT = "NativeMediaController"
    internal var mediaSession: MediaSession? = null
    val sessionToken: MediaSession.Token? get() = mediaSession?.sessionToken

    // True only while the meditation media notification is supposed to exist. Gates
    // MusicForegroundService.rebuildNotification() independently of whether a MediaSession
    // exists — Home music legitimately creates its own MediaSession (for InitAudioSessionOnly),
    // so `sessionToken == null` alone is not a safe proxy for "notification must stay hidden".
    // Set true in startForegroundService() (meditation-only entry point), false in
    // stopForegroundService() / release() / the meditation-timer teardown.
    @Volatile @JvmField var notificationEnabled = false

    @Volatile var mediaIsPlaying = false

    @Volatile internal var cachedArtist: String = "SpiroTest"
    @Volatile private var customArtwork: Bitmap? = null
    private var appIconFallback: Bitmap? = null

    // Returns custom artwork if set by Unity, otherwise the app launcher icon.
    internal fun getArtwork(): Bitmap? {
        customArtwork?.let { return it }
        if (appIconFallback == null) {
            try {
                val ctx = UnityPlayer.currentActivity
                appIconFallback = BitmapFactory.decodeResource(ctx.resources, ctx.applicationInfo.icon)
            } catch (_: Exception) {}
        }
        return appIconFallback
    }

    @JvmStatic
    fun setArtwork(pngBytes: ByteArray) {
        customArtwork = BitmapFactory.decodeByteArray(pngBytes, 0, pngBytes.size)
    }

    // Full ordered playlist pushed by Unity so native can resolve next/prev for any number of
    // consecutive background skips. Paths and titles are pipe-delimited strings.
    // playMode matches C# PlayMode: Shuffle=0, NonRepeat=1, RepeatAll=2, RepeatOne=3.
    private var playlist: Array<String> = emptyArray()
    private var playlistTitles: Array<String> = emptyArray()
    @Volatile private var currentIndex: Int = 0
    @Volatile internal var playMode: Int = 0
    // When false, next/previous track skipping is a premium feature the current user hasn't
    // unlocked: the notification/lock-screen skip buttons are hidden and the transport skip
    // callbacks no-op. Driven from Unity via setSkipEnabled (SubscriptionService.HasBenefit()).
    @Volatile internal var skipEnabled: Boolean = true

    @Volatile private var currentPath: String = ""
    @Volatile private var currentTitle: String = ""
    @Volatile internal var pendingPrevPath: String = ""
    @Volatile private var pendingPrevTitle: String = ""
    @Volatile internal var pendingNextPath: String = ""
    @Volatile private var pendingNextTitle: String = ""

    // Routes to playFile() for absolute paths (downloaded tracks) or play() for bundled assets.
    private fun playTrack(path: String): Int =
        if (path.startsWith("/")) MusicPlayer.playFile(path) else MusicPlayer.play(path)

    @JvmStatic
    fun setPlaylist(pathsCsv: String, titlesCsv: String, index: Int, mode: Int) {
        playlist      = if (pathsCsv.isEmpty())  emptyArray() else pathsCsv.split("|").toTypedArray()
        playlistTitles = if (titlesCsv.isEmpty()) emptyArray() else titlesCsv.split("|").toTypedArray()
        currentIndex  = index
        playMode      = mode
        refreshAdjacentFromPlaylist()
        // Rebuild notification immediately so button visibility reflects the new mode.
        // Use actual MediaPlayer position so we don't reset the slider to POSITION_UNKNOWN.
        updatePlaybackState(mediaIsPlaying)
    }

    // Toggles whether next/previous track skipping is available (premium feature). Rebuilds
    // the PlaybackState (skip actions) and notification so the skip buttons appear/disappear.
    @JvmStatic
    fun setSkipEnabled(enabled: Boolean) {
        if (skipEnabled == enabled) return
        skipEnabled = enabled
        // Rebuilds PlaybackState skip actions and re-posts the notification (via
        // updatePlaybackStateAt) so the skip buttons appear/disappear immediately.
        updatePlaybackState(mediaIsPlaying)
    }

    // Called by MusicPlayer when a track finishes naturally. Advances to the next track
    // natively so playback continues even when Unity's main thread is suspended (backgrounded).
    @JvmStatic
    fun onTrackCompleted() {
        val size = playlist.size
        if (size == 0) {
            // Playlist not yet pushed from Unity — let Unity handle it
            UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativeCompletion", "")
            return
        }
        // NonRepeat: stop after the last track
        if (playMode == 1 && currentIndex >= size - 1) {
            updatePlaybackState(false)
            UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativeCompletion", "")
            return
        }
        val path = pendingNextPath
        val title = pendingNextTitle
        if (path.isEmpty()) {
            // Safety fallback — treat as end of playlist
            updatePlaybackState(false)
            UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativeCompletion", "")
            return
        }
        val durationMs = playTrack(path).toLong()
        if (durationMs < 0) {
            UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativeError", "completion-advance-failed")
            return
        }
        applyNewTrackMetadata(title, durationMs)
        updatePlaybackStateAt(true, 0L)
        val newIdx = playlist.indexOf(path)
        if (newIdx >= 0) currentIndex = newIdx
        currentPath = path; currentTitle = title
        refreshAdjacentFromPlaylist()
        UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativeSkippedTo", path)
    }

    private val mainHandler = Handler(Looper.getMainLooper())
    private var audioManager: AudioManager? = null
    private var audioFocusRequest: AudioFocusRequest? = null

    @JvmStatic
    fun init(activity: Activity) {
        mainHandler.post {
            Log.d("SpiroAudio", "[MediaCtrl] init called, existing session=${mediaSession != null}")
            if (mediaSession != null) return@post

            // Request audio focus so the OS keeps our audio alive
            val am = activity.getSystemService(AudioManager::class.java)
            audioManager = am
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
                val req = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
                    .setAudioAttributes(
                        AudioAttributes.Builder()
                            .setUsage(AudioAttributes.USAGE_MEDIA)
                            .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
                            .build()
                    )
                    .setWillPauseWhenDucked(false)
                    .build()
                val focusResult = am.requestAudioFocus(req)
                Log.d("SpiroAudio", "[MediaCtrl] requestAudioFocus result=$focusResult (1=GRANTED)")
                audioFocusRequest = req
            } else {
                @Suppress("DEPRECATION")
                am.requestAudioFocus(null, AudioManager.STREAM_MUSIC, AudioManager.AUDIOFOCUS_GAIN)
            }

            mediaSession = MediaSession(activity, "SpiroMusicSession").apply {
                @Suppress("DEPRECATION")
                setFlags(MediaSession.FLAG_HANDLES_MEDIA_BUTTONS or MediaSession.FLAG_HANDLES_TRANSPORT_CONTROLS)
                setCallback(object : MediaSession.Callback() {
                    // Handle play/pause directly so audio responds immediately when backgrounded.
                    // UnitySendMessage is deferred when Unity's main thread is suspended; calling
                    // MusicPlayer here ensures the action takes effect without waiting for foreground.
                    override fun onPlay() {
                        Log.d("SpiroAudio", "[MediaCtrl] Callback.onPlay triggered")
                        MusicPlayer.resume()
                        updatePlaybackState(true)
                        UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativePlay", "")
                    }
                    override fun onPause() {
                        Log.d("SpiroAudio", "[MediaCtrl] Callback.onPause triggered")
                        MusicPlayer.pause()
                        updatePlaybackState(false)
                        UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativePause", "")
                    }
                    override fun onMediaButtonEvent(mediaButtonEvent: Intent): Boolean {
                        val keyEvent = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                            mediaButtonEvent.getParcelableExtra(Intent.EXTRA_KEY_EVENT, android.view.KeyEvent::class.java)
                        } else {
                            @Suppress("DEPRECATION") mediaButtonEvent.getParcelableExtra(Intent.EXTRA_KEY_EVENT)
                        }
                        Log.d("SpiroAudio", "[MediaCtrl] Callback.onMediaButtonEvent keyCode=${keyEvent?.keyCode} action=${keyEvent?.action}")
                        return super.onMediaButtonEvent(mediaButtonEvent)
                    }
                    override fun onSeekTo(positionMs: Long) {
                        MusicPlayer.seekTo(positionMs.toInt())
                        updatePlaybackStateAt(mediaIsPlaying, positionMs)
                        // Game slider syncs on foreground via GetMusicPosition()
                    }
                    override fun onSkipToNext() {
                        Log.d("SpiroAudio", "[MediaCtrl] Callback.onSkipToNext triggered")
                        if (!skipEnabled) return // premium feature — skip blocked
                        if (playMode == 3) return // RepeatOne — user skip disabled
                        val path = pendingNextPath
                        val title = pendingNextTitle
                        if (path.isNotEmpty()) {
                            val durationMs = playTrack(path).toLong()
                            applyNewTrackMetadata(title, durationMs)
                            updatePlaybackStateAt(true, 0L)
                            val newIdx = playlist.indexOf(path)
                            if (newIdx >= 0) currentIndex = newIdx
                            currentPath = path; currentTitle = title
                            refreshAdjacentFromPlaylist()
                            UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativeSkippedTo", path)
                        } else {
                            UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativeNext", "")
                        }
                    }
                    override fun onSkipToPrevious() {
                        Log.d("SpiroAudio", "[MediaCtrl] Callback.onSkipToPrevious triggered")
                        if (!skipEnabled) return // premium feature — skip blocked
                        if (playMode == 3) return // RepeatOne — user skip disabled
                        val path = pendingPrevPath
                        val title = pendingPrevTitle
                        if (path.isNotEmpty()) {
                            val durationMs = playTrack(path).toLong()
                            applyNewTrackMetadata(title, durationMs)
                            updatePlaybackStateAt(true, 0L)
                            val newIdx = playlist.indexOf(path)
                            if (newIdx >= 0) currentIndex = newIdx
                            currentPath = path; currentTitle = title
                            refreshAdjacentFromPlaylist()
                            UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativeSkippedTo", path)
                        } else {
                            UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativePrev", "")
                        }
                    }
                })
                // Start inactive — an active MediaSession is what makes Android's OS-level media
                // controls (lock screen / notification-shade "media" card, independent of our own
                // MusicForegroundService notification) surface for this app. Home music
                // (InitAudioSessionOnly) needs a session to avoid no-oping SetPlaybackState etc.,
                // but must never trigger that OS UI. Meditation explicitly calls setSessionActive(true)
                // right after arming the session (see AudioController.PlayMusicNative /
                // EnterMeditationMode), so leaving this false here is a no-op for meditation and
                // closes the window where Home's fresh session was briefly active=true before the
                // async setSessionActive(false) call caught up.
                isActive = false
                Log.d("SpiroAudio", "[MediaCtrl] MediaSession created, active=false, token=$sessionToken")
            }

            // Route media button broadcasts to MusicForegroundService so earphone controls
            // work when the app is in the foreground. When an Activity has focus, Android
            // delivers headset key events to the Activity (Unity consumes them) rather than
            // the MediaSession. setMediaButtonReceiver makes Android additionally send an
            // ACTION_MEDIA_BUTTON broadcast to the service, bypassing that limitation.
            val mbIntent = Intent(activity, MusicForegroundService::class.java).apply {
                action = Intent.ACTION_MEDIA_BUTTON
            }
            val piFlags = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M)
                PendingIntent.FLAG_IMMUTABLE else 0
            val mbPendingIntent = PendingIntent.getService(activity, 99, mbIntent, piFlags)
            mediaSession?.setMediaButtonReceiver(mbPendingIntent)
            Log.d("SpiroAudio", "[MediaCtrl] setMediaButtonReceiver set: intent=$mbIntent, pi=$mbPendingIntent, SDK=${Build.VERSION.SDK_INT}")

            updatePlaybackState(false)
        }
    }

    @JvmStatic
    fun setMetadata(title: String, artist: String, durationMs: Long) {
        cachedArtist = artist
        mainHandler.post {
            val bmp = getArtwork()
            mediaSession?.setMetadata(
                MediaMetadata.Builder()
                    .putString(MediaMetadata.METADATA_KEY_TITLE, title)
                    .putString(MediaMetadata.METADATA_KEY_ARTIST, artist)
                    .putLong(MediaMetadata.METADATA_KEY_DURATION, durationMs)
                    .apply { bmp?.let { putBitmap(MediaMetadata.METADATA_KEY_ART, it) } }
                    .build()
            )
            MusicForegroundService.updateTitle(title)
        }
    }

    // Recomputes pendingPrev/Next from the stored playlist and play mode.
    // Called whenever currentIndex changes (new song started or background skip).
    private fun refreshAdjacentFromPlaylist() {
        val size = playlist.size
        if (size == 0) {
            pendingPrevPath = ""; pendingPrevTitle = ""
            pendingNextPath = ""; pendingNextTitle = ""
            currentPath = ""; currentTitle = ""
            return
        }
        val idx = currentIndex.coerceIn(0, size - 1)
        currentPath  = playlist[idx]
        currentTitle = playlistTitles[idx]

        when (playMode) {
            3 -> { // RepeatOne: auto-advance loops same track; user-initiated skip is blocked
                pendingNextPath  = playlist[idx]
                pendingNextTitle = playlistTitles[idx]
                pendingPrevPath  = ""
                pendingPrevTitle = ""
            }
            1 -> { // NonRepeat: no wrap at either end
                pendingPrevPath  = if (idx > 0) playlist[idx - 1] else ""
                pendingPrevTitle = if (idx > 0) playlistTitles[idx - 1] else ""
                pendingNextPath  = if (idx < size - 1) playlist[idx + 1] else ""
                pendingNextTitle = if (idx < size - 1) playlistTitles[idx + 1] else ""
            }
            2 -> { // RepeatAll: wrap around
                val prevIdx = if (idx <= 0) size - 1 else idx - 1
                pendingPrevPath  = playlist[prevIdx]
                pendingPrevTitle = playlistTitles[prevIdx]
                val nextIdx = (idx + 1) % size
                pendingNextPath  = playlist[nextIdx]
                pendingNextTitle = playlistTitles[nextIdx]
            }
            else -> { // Shuffle (0): random next, sequential prev
                val prevIdx = if (idx <= 0) size - 1 else idx - 1
                pendingPrevPath  = playlist[prevIdx]
                pendingPrevTitle = playlistTitles[prevIdx]
                if (size > 1) {
                    var r: Int; do { r = (Math.random() * size).toInt() } while (r == idx)
                    pendingNextPath  = playlist[r]
                    pendingNextTitle = playlistTitles[r]
                } else {
                    pendingNextPath  = playlist[0]
                    pendingNextTitle = playlistTitles[0]
                }
            }
        }
    }

    // Updates metadata on the MediaSession and notification immediately.
    // Called in the background after a skip so the lock screen title updates without
    // waiting for Unity's main thread to resume.
    private fun applyNewTrackMetadata(title: String, durationMs: Long) {
        if (title.isEmpty()) return
        mainHandler.post {
            val bmp = getArtwork()
            mediaSession?.setMetadata(
                MediaMetadata.Builder()
                    .putString(MediaMetadata.METADATA_KEY_TITLE, title)
                    .putString(MediaMetadata.METADATA_KEY_ARTIST, cachedArtist)
                    .putLong(MediaMetadata.METADATA_KEY_DURATION, durationMs)
                    .apply { bmp?.let { putBitmap(MediaMetadata.METADATA_KEY_ART, it) } }
                    .build()
            )
            MusicForegroundService.updateTitle(title)
        }
    }

    // Internal overload used when we know the exact playback position (e.g. new track starts at 0).
    // Passing a real position lets the OS slider animate forward from that point.
    private fun updatePlaybackStateAt(isPlaying: Boolean, positionMs: Long) {
        mediaIsPlaying = isPlaying
        val state = if (isPlaying) PlaybackState.STATE_PLAYING else PlaybackState.STATE_PAUSED
        val skipActions = when {
            !skipEnabled -> 0L // premium feature not unlocked — hide both skip buttons
            playMode == 3 -> 0L // RepeatOne — hide both skip buttons
            playMode == 1 -> { // NonRepeat — hide at boundaries
                val size = playlist.size
                val idx = currentIndex
                (if (idx < size - 1) PlaybackState.ACTION_SKIP_TO_NEXT else 0L) or
                (if (idx > 0)        PlaybackState.ACTION_SKIP_TO_PREVIOUS else 0L)
            }
            else -> PlaybackState.ACTION_SKIP_TO_NEXT or PlaybackState.ACTION_SKIP_TO_PREVIOUS
        }
        val actions =
            PlaybackState.ACTION_PLAY or
            PlaybackState.ACTION_PAUSE or
            skipActions
        val speed = if (isPlaying) 1f else 0f
        mainHandler.post {
            mediaSession?.setPlaybackState(
                PlaybackState.Builder()
                    .setActions(actions)
                    .setState(state, positionMs, speed)
                    .build()
            )
            MusicForegroundService.updateNotification(isPlaying)
        }
    }

    @JvmStatic
    fun updatePlaybackState(isPlaying: Boolean) {
        val pos = try { MusicPlayer.getPositionMs().toLong() } catch (_: Exception) { 0L }
        updatePlaybackStateAt(isPlaying, pos)
    }

    @JvmStatic
    fun updatePlaybackPosition(positionMs: Long) {
        updatePlaybackStateAt(mediaIsPlaying, positionMs)
    }

    // — Meditation background timer —
    // Fires after durationMs even with Unity's main thread suspended.
    // Stops the music, plays the session-complete chime natively (so it is heard while the
    // screen is locked), then dismisses the lock screen / notification controls and notifies
    // Unity via UnitySendMessage so the completion popup shows on next foreground.
    @Volatile private var meditationTimerRunnable: Runnable? = null

    @JvmStatic
    fun setMeditationTimer(durationMs: Long, sfxAssetPath: String) {
        cancelMeditationTimer()
        val r = Runnable {
            Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] meditationTimer fired, stopping music")
            meditationTimerRunnable = null
            MusicPlayer.stop()

            // Tear down the media session / foreground service. Deferred until the chime
            // finishes so the process and audio focus stay alive long enough for it to play.
            val teardown = Runnable {
                Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] meditationTimer teardown running")
                notificationEnabled = false
                markSessionStopped()
                mediaSession?.isActive = false
                mediaSession?.release()
                mediaSession = null
                try {
                    MusicForegroundService.clearForeground()
                    UnityPlayer.currentActivity?.stopService(
                        Intent(UnityPlayer.currentActivity, MusicForegroundService::class.java))
                    Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] meditationTimer teardown completed OK")
                } catch (e: Exception) {
                    Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] meditationTimer teardown EXCEPTION: ${e.message}")
                }
            }

            if (sfxAssetPath.isNotEmpty()) {
                Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] meditationTimer — playing SFX chime, teardown deferred to completion callback")
                SfxPlayer.play(sfxAssetPath, 1f, teardown)
            } else {
                Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] meditationTimer — no SFX, running teardown immediately")
                teardown.run()
            }
            UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnMeditationTimerExpired", "")
            Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] meditationTimer — UnitySendMessage(OnMeditationTimerExpired) sent")
        }
        meditationTimerRunnable = r
        mainHandler.postDelayed(r, durationMs)
    }

    @JvmStatic
    fun cancelMeditationTimer() {
        meditationTimerRunnable?.let { mainHandler.removeCallbacks(it) }
        meditationTimerRunnable = null
    }

    @JvmStatic
    fun setSessionActive(active: Boolean) {
        mainHandler.post { mediaSession?.isActive = active }
    }

    @JvmStatic
    fun startForegroundService(activity: Activity) {
        notificationEnabled = true
        Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] startForegroundService — notificationEnabled=true, SDK=${Build.VERSION.SDK_INT}")
        // EXTRA_FGS_START marks this as the one start path that goes through
        // Context.startForegroundService(), i.e. the only one obliged (and permitted) to call
        // Service.startForeground(). Without it the service cannot tell us apart from a
        // media-button / notification-action PendingIntent.getService() delivery — see
        // MusicForegroundService.ensureForeground().
        val intent = Intent(activity, MusicForegroundService::class.java)
            .putExtra(MusicForegroundService.EXTRA_FGS_START, true)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            activity.startForegroundService(intent)
            Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] startForegroundService — called activity.startForegroundService()")
        } else {
            activity.startService(intent)
            Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] startForegroundService — called activity.startService()")
        }
    }

    @JvmStatic
    fun stopForegroundService(activity: Activity) {
        notificationEnabled = false
        Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] stopForegroundService — notificationEnabled=false, stopping service")
        activity.stopService(Intent(activity, MusicForegroundService::class.java))
    }

    // Marks the session STOPPED (not just PAUSED) right before release(). Android's system-level
    // media resumption card (the "Media" control in the notification shade / lock screen on
    // Android 11+) treats STATE_PAUSED as "still resumable" and deliberately keeps showing a
    // control for it even after the notification is cancelled and the session released — that is
    // by design, for apps that want quick-resume. STATE_STOPPED is the documented signal that
    // playback has actually ended, not merely paused, and tells the system not to keep offering
    // resumption for this session. Every teardown path up to this point (Stop()/Pause() during the
    // session) only ever sends STATE_PAUSED, so without this the resumption card lingers even
    // though our own notification and MediaSession are provably torn down correctly.
    private fun markSessionStopped() {
        mediaSession?.setPlaybackState(
            PlaybackState.Builder()
                .setState(PlaybackState.STATE_STOPPED, 0L, 0f)
                .build()
        )
    }

    @JvmStatic
    fun release() {
        // Set synchronously (not inside the post below) so it is already false before any
        // notify() enqueued by a subsequent Home-music restart runs on the main-looper queue.
        notificationEnabled = false
        Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] release() — notificationEnabled=false (sync), posting teardown to main handler")
        mainHandler.post {
            markSessionStopped()
            mediaSession?.isActive = false
            mediaSession?.release()
            mediaSession = null

            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
                audioFocusRequest?.let { audioManager?.abandonAudioFocusRequest(it) }
            } else {
                @Suppress("DEPRECATION")
                audioManager?.abandonAudioFocus(null)
            }
            audioFocusRequest = null
            audioManager = null

            // Remove the notification deterministically, LAST on this queue (runs after any
            // notify() that Stop()'s SetPlaybackState(false) enqueued earlier, since Stop() always
            // runs before DismissNativeUI/release()). clearForeground() detaches the FOREGROUND
            // notification via the live service instance — a context NotificationManager.cancel()
            // alone cannot dismiss a notification the service still owns as its foreground
            // notification, which is why relying on the async stopService()->onDestroy() teardown
            // alone was intermittent (a race, independent of backgrounding). The context cancel()
            // below then catches a stray re-post if the service was already destroyed.
            try {
                Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] release() — calling MusicForegroundService.clearForeground()")
                MusicForegroundService.clearForeground()
                UnityPlayer.currentActivity?.let { ctx ->
                    Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] release() — calling ctx.stopService()")
                    ctx.stopService(Intent(ctx, MusicForegroundService::class.java))
                    Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] release() — calling NotificationManager.cancel(${MusicForegroundService.NOTIFICATION_ID})")
                    ctx.getSystemService(NotificationManager::class.java)
                        ?.cancel(MusicForegroundService.NOTIFICATION_ID)
                    Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] release() — teardown block completed OK")
                } ?: Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] release() — UnityPlayer.currentActivity was null, cancel()/stopService() SKIPPED")
            } catch (e: Exception) {
                Log.d("SpiroAudio", "[MediaCtrl][NotifDiag] release() teardown EXCEPTION: ${e.message}")
            }
        }
    }
}
