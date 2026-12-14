package network.spiro

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.graphics.drawable.Icon
import android.os.Build
import android.os.IBinder
import android.os.PowerManager
import android.util.Log
import android.view.KeyEvent

class MusicForegroundService : Service() {

    companion object {
        const val CHANNEL_ID = "spiro_music_channel"
        const val NOTIFICATION_ID = 1001

        private const val ACTION_PLAY  = "network.spiro.ACTION_PLAY"
        private const val ACTION_PAUSE = "network.spiro.ACTION_PAUSE"
        private const val ACTION_NEXT  = "network.spiro.ACTION_NEXT"
        private const val ACTION_PREV  = "network.spiro.ACTION_PREV"

        // Set by MediaControllerPlugin.startForegroundService() on the Intent it hands to
        // Context.startForegroundService(). That is the ONLY start path the OS arms a
        // "must call startForeground() within ~5s" watchdog on. Every other way into
        // onStartCommand is a PendingIntent.getService() delivery — the notification action
        // buttons, and the media-button PendingIntent registered via setMediaButtonReceiver —
        // which is a plain Context.startService() with no watchdog. ensureForeground() uses this
        // to tell the two apart.
        const val EXTRA_FGS_START = "network.spiro.EXTRA_FGS_START"

        @Volatile private var instance: MusicForegroundService? = null
        private var currentTitle = "Music is playing"
        private var currentIsPlaying = false

        fun updateNotification(playing: Boolean) {
            currentIsPlaying = playing
            instance?.rebuildNotification()
        }

        fun updateTitle(title: String) {
            if (title.isNotEmpty()) currentTitle = title
            instance?.rebuildNotification()
        }

        // Synchronously detach + remove the foreground notification from the live service
        // instance. Called from MediaControllerPlugin.release() during teardown. A context
        // NotificationManager.cancel() cannot dismiss a notification the service still owns as
        // its foreground notification — only stopForeground() on the instance can.
        fun clearForeground() {
            instance?.let { svc ->
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N)
                    svc.stopForeground(Service.STOP_FOREGROUND_REMOVE)
                else
                    @Suppress("DEPRECATION") svc.stopForeground(true)
                svc.notificationManager?.cancel(NOTIFICATION_ID)
            }
        }
    }

    private var notificationManager: NotificationManager? = null
    private var wakeLock: PowerManager.WakeLock? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        Log.d("SpiroAudio", "[FGService] onStartCommand action=${intent?.action ?: "null"}")
        // Must run unconditionally, before branching on action: a start that came through
        // Context.startForegroundService() is required to call startForeground() within ~5s on
        // Android 8+, or the OS kills the process with RemoteServiceException("did not then call
        // Service.startForeground()"). Which starts actually carry that obligation — and which
        // ones are forbidden from calling startForeground() at all — is decided inside
        // ensureForeground(), from the Intent.
        ensureForeground(intent)
        when (intent?.action) {
            ACTION_PLAY  -> {
                Log.d("SpiroAudio", "[FGService] ACTION_PLAY → transportControls.play()")
                MediaControllerPlugin.mediaSession?.controller?.transportControls?.play()
            }
            ACTION_PAUSE -> {
                Log.d("SpiroAudio", "[FGService] ACTION_PAUSE → transportControls.pause()")
                MediaControllerPlugin.mediaSession?.controller?.transportControls?.pause()
            }
            ACTION_NEXT  -> {
                Log.d("SpiroAudio", "[FGService] ACTION_NEXT → transportControls.skipToNext()")
                MediaControllerPlugin.mediaSession?.controller?.transportControls?.skipToNext()
            }
            ACTION_PREV  -> {
                Log.d("SpiroAudio", "[FGService] ACTION_PREV → transportControls.skipToPrevious()")
                MediaControllerPlugin.mediaSession?.controller?.transportControls?.skipToPrevious()
            }
            Intent.ACTION_MEDIA_BUTTON -> {
                // Earphone / Bluetooth button pressed while app is in foreground. Android routes
                // the ACTION_MEDIA_BUTTON broadcast here (via setMediaButtonReceiver) so the key
                // event reaches our MediaSession.Callback even when Unity's activity has focus.
                val keyEvent: KeyEvent? = if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.TIRAMISU) {
                    intent.getParcelableExtra(Intent.EXTRA_KEY_EVENT, KeyEvent::class.java)
                } else {
                    @Suppress("DEPRECATION") intent.getParcelableExtra(Intent.EXTRA_KEY_EVENT)
                }
                Log.d("SpiroAudio", "[FGService] ACTION_MEDIA_BUTTON received: keyEvent=$keyEvent keyCode=${keyEvent?.keyCode} action=${keyEvent?.action} session=${MediaControllerPlugin.mediaSession}")
                // Only dispatch on key-down to avoid double-firing (Android sends down+up pairs).
                if (keyEvent?.action == KeyEvent.ACTION_DOWN) {
                    Log.d("SpiroAudio", "[FGService] dispatching KEY_DOWN to MediaSession controller")
                    MediaControllerPlugin.mediaSession?.controller?.dispatchMediaButtonEvent(keyEvent)
                } else {
                    Log.d("SpiroAudio", "[FGService] ignoring KEY_UP or null event")
                }
            }
            else -> {
                Log.d("SpiroAudio", "[FGService] initial start (no action)")
            }
        }
        return START_NOT_STICKY
    }

    // Idempotent: safe to call on every onStartCommand. One-time setup (notification channel,
    // wake lock) is guarded so it only runs once per live service instance; startForeground()
    // itself is called every time we are entitled to be a foreground service, since it's cheap
    // (just updates the existing notification) and must run before any 5s watchdog started by
    // this particular onStartCommand call can expire.
    private fun ensureForeground(intent: Intent?) {
        instance = this
        if (notificationManager == null) {
            notificationManager = getSystemService(NotificationManager::class.java)
            createNotificationChannel()
            // POST_NOTIFICATIONS (API 33+) is declared in the manifest but never requested
            // at runtime anywhere in this plugin — if denied, notify() below silently no-ops
            // at the OS level with no exception and no log of its own. This checkpoint is the
            // only way to see that from a log dump.
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) {
                Log.d("SpiroAudio", "[FGService][NotifDiag] areNotificationsEnabled=${notificationManager?.areNotificationsEnabled()}")
            }
        }

        // Android 12+ (API 31) forbids becoming a foreground service from the background unless
        // the app holds one of the OS's FGS-start exemptions, and a hardware/Bluetooth media-button
        // press is NOT one of them. MediaControllerPlugin.init() — shared by meditation's Init()
        // and Home's InitAudioSessionOnly(), see NativeMediaController.cs — registers this service
        // as the media-button receiver for every MediaSession it creates, so a headset button
        // pressed while the app sits in the background with no foreground service running lands
        // here with no entitlement, and startForeground() throws:
        //
        //   ForegroundServiceStartNotAllowedException: Service.startForeground() not allowed due
        //   to mAllowStartForeground false: service network.spiro/.MusicForegroundService
        //
        // (Crashlytics signature MusicForegroundService.ensureForeground.) That delivery is a
        // PendingIntent.getService() — a plain Context.startService(), which carries no
        // startForeground() watchdog — so when we also don't want a notification there is nothing
        // to gain by calling it: skip it and just let onStartCommand dispatch the key event.
        val startedAsForegroundService = intent?.getBooleanExtra(EXTRA_FGS_START, false) == true
        if (!startedAsForegroundService && !MediaControllerPlugin.notificationEnabled) {
            Log.d("SpiroAudio", "[FGService][NotifDiag] ensureForeground SKIPPED — plain startService() and notificationEnabled=false, nothing to promote")
            return
        }

        // Belt and braces for the paths that DO still call it: the OS can refuse this even when we
        // believe we are entitled (a notification action tapped after the FGS was already torn
        // down; Android 14+ foregroundServiceType/permission checks). Losing the notification and
        // the wake lock is a degraded state we already tolerate elsewhere — it must never be a
        // crash.
        val wentForeground = try {
            startForeground(NOTIFICATION_ID, buildNotification())
            true
        } catch (e: Exception) {
            Log.w("SpiroAudio", "[FGService][NotifDiag] startForeground() refused: ${e.javaClass.simpleName}: ${e.message}")
            false
        }

        if (!MediaControllerPlugin.notificationEnabled) {
            // Reached only when our own startForegroundService() raced a teardown that flipped
            // notificationEnabled to false. We went foreground purely to satisfy that call's
            // watchdog; Home music must never show a notification, so hide it again immediately —
            // startForeground() + stopForeground() back-to-back is legal and leaves nothing in the
            // notification shade.
            if (wentForeground) {
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) {
                    stopForeground(STOP_FOREGROUND_REMOVE)
                } else {
                    @Suppress("DEPRECATION") stopForeground(true)
                }
            }
            return
        }
        // No foreground service means nothing is holding the process up, so a wake lock would only
        // pin the CPU for a process the OS is free to kill anyway.
        if (!wentForeground) return
        if (wakeLock == null) {
            // Keep CPU alive so Unity's audio thread keeps running when screen turns off
            val pm = getSystemService(Context.POWER_SERVICE) as PowerManager
            wakeLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "SpiroTest::MusicWakeLock")
                .also { it.acquire() }
        }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onTaskRemoved(rootIntent: Intent?) {
        Log.d("SpiroAudio", "[FGService][NotifDiag] onTaskRemoved — app swiped from recents, tearing down")
        super.onTaskRemoved(rootIntent)
        try { MusicPlayer.stop() } catch (_: Exception) {}
        try { MediaControllerPlugin.release() } catch (_: Exception) {}
        stopForeground(true)
        wakeLock?.let { if (it.isHeld) it.release() }
        wakeLock = null
        stopSelf()
    }

    override fun onDestroy() {
        Log.d("SpiroAudio", "[FGService][NotifDiag] onDestroy — service being destroyed")
        super.onDestroy()
        // Explicitly remove the notification. Without stopForeground() here, Android 8+
        // may leave the notification visible after stopService() tears down the service.
        // cancel() is belt-and-suspenders for the case where rebuildNotification() re-posted
        // the notification via notificationManager.notify() just before destruction.
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) {
            stopForeground(STOP_FOREGROUND_REMOVE)
        } else {
            @Suppress("DEPRECATION") stopForeground(true)
        }
        notificationManager?.cancel(NOTIFICATION_ID)
        if (instance == this) instance = null
        wakeLock?.let { if (it.isHeld) it.release() }
        wakeLock = null
    }

    private fun rebuildNotification() {
        // notificationEnabled == false → we are outside meditation (e.g. Home music, which
        // creates its own MediaSession via InitAudioSessionOnly() but must never show a
        // notification). Without this check, a Home-music restart right after meditation
        // teardown would re-post the notification the teardown just removed, since Home's new
        // session makes sessionToken non-null again — see MediaControllerPlugin.notificationEnabled.
        // No active MediaSession → buildNotification() would omit MediaStyle and post a
        // degraded plain banner (buttons + title, no progress bar). Skip; teardown will
        // clear the banner instead.
        if (!MediaControllerPlugin.notificationEnabled || MediaControllerPlugin.sessionToken == null) {
            Log.d("SpiroAudio", "[FGService][NotifDiag] rebuildNotification SKIPPED — notificationEnabled=${MediaControllerPlugin.notificationEnabled}, sessionToken==null=${MediaControllerPlugin.sessionToken == null}")
            return
        }
        notificationManager?.notify(NOTIFICATION_ID, buildNotification())
        Log.d("SpiroAudio", "[FGService][NotifDiag] rebuildNotification — notify() called, id=$NOTIFICATION_ID isPlaying=$currentIsPlaying title='$currentTitle'")
    }

    private fun buildNotification(): Notification {
        val piFlags = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M)
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        else PendingIntent.FLAG_UPDATE_CURRENT

        val launchPi = PendingIntent.getActivity(
            this, 0, packageManager.getLaunchIntentForPackage(packageName), piFlags)

        val prevPi      = servicePi(ACTION_PREV,  1, piFlags)
        val playPausePi = servicePi(if (currentIsPlaying) ACTION_PAUSE else ACTION_PLAY, 2, piFlags)
        val nextPi      = servicePi(ACTION_NEXT,  3, piFlags)
        val mode = MediaControllerPlugin.playMode
        val isRepeatOne = mode == 3
        // skipEnabled == false → skipping is a premium feature the user hasn't unlocked; hide both buttons.
        val skipAllowed = MediaControllerPlugin.skipEnabled
        val showPrev = skipAllowed && !isRepeatOne && MediaControllerPlugin.pendingPrevPath.isNotEmpty()
        val showNext = skipAllowed && !isRepeatOne && MediaControllerPlugin.pendingNextPath.isNotEmpty()

        val appIcon = MediaControllerPlugin.getArtwork()
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            Notification.Builder(this, CHANNEL_ID)
                .setSmallIcon(applicationInfo.icon)
                .setContentTitle(MediaControllerPlugin.cachedArtist)
                .setContentText(currentTitle)
                .setContentIntent(launchPi)
                .setOngoing(currentIsPlaying)
                .setVisibility(Notification.VISIBILITY_PUBLIC)
                .apply {
                    appIcon?.let { setLargeIcon(it) }
                    if (showPrev) addAction(action(android.R.drawable.ic_media_previous, "Previous", prevPi))
                    addAction(action(
                        if (currentIsPlaying) android.R.drawable.ic_media_pause else android.R.drawable.ic_media_play,
                        if (currentIsPlaying) "Pause" else "Play", playPausePi))
                    if (showNext) addAction(action(android.R.drawable.ic_media_next, "Next", nextPi))
                    MediaControllerPlugin.sessionToken?.let { token ->
                        val playPauseIdx = if (showPrev) 1 else 0
                        val compactIndices = if (showPrev && showNext) intArrayOf(0, 1, 2)
                            else if (showPrev || showNext) intArrayOf(0, 1)
                            else intArrayOf(playPauseIdx)
                        setStyle(Notification.MediaStyle()
                            .setMediaSession(token)
                            .setShowActionsInCompactView(*compactIndices))
                    }
                }
                .build()
        } else {
            @Suppress("DEPRECATION")
            Notification.Builder(this)
                .setSmallIcon(applicationInfo.icon)
                .setContentTitle(MediaControllerPlugin.cachedArtist)
                .setContentText(currentTitle)
                .setContentIntent(launchPi)
                .setOngoing(currentIsPlaying)
                .apply { appIcon?.let { setLargeIcon(it) } }
                .build()
        }
    }

    private fun servicePi(action: String, req: Int, flags: Int): PendingIntent =
        PendingIntent.getService(this, req,
            Intent(this, MusicForegroundService::class.java).setAction(action), flags)

    private fun action(iconRes: Int, title: String, pi: PendingIntent): Notification.Action =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M)
            Notification.Action.Builder(Icon.createWithResource(this, iconRes), title, pi).build()
        else
            @Suppress("DEPRECATION") Notification.Action.Builder(iconRes, title, pi).build()

    private fun createNotificationChannel() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            NotificationChannel(CHANNEL_ID, "Music Playback", NotificationManager.IMPORTANCE_LOW)
                .apply {
                    description = "Keeps music playing in the background"
                    setShowBadge(false)
                    lockscreenVisibility = Notification.VISIBILITY_PUBLIC
                }
                .also { notificationManager?.createNotificationChannel(it) }
        }
    }
}
