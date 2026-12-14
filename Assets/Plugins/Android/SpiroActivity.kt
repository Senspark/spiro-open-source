package network.spiro

import android.content.Intent
import android.os.Bundle
import android.util.Log
import android.view.KeyEvent
import androidx.activity.enableEdgeToEdge
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import com.unity3d.player.UnityPlayerGameActivity

class SpiroActivity : UnityPlayerGameActivity() {
    // Set once onDestroy has returned from Unity's teardown. The watchdog re-reads it after
    // waking, so a teardown that finishes just as the 4s elapses cannot be hard-killed by an
    // interrupt() that lands after Thread.sleep has already returned.
    @Volatile
    private var _teardownFinished = false

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        ViewCompat.setOnApplyWindowInsetsListener(window.decorView.rootView) { _, insets ->
            val imeInsets = insets.getInsets(WindowInsetsCompat.Type.ime())
            val isImeVisible = insets.isVisible(WindowInsetsCompat.Type.ime())
            keyboardHeightPx = if (isImeVisible) imeInsets.bottom else 0
            insets
        }
    }

    override fun onDestroy() {
        try { MusicPlayer.stop() } catch (_: Exception) {}
        try { MediaControllerPlugin.stopForegroundService(this) } catch (_: Exception) {}
        // Unity's teardown can block the main thread for >20s, causing every service in this
        // process (Firebase scheduler, etc.) to ANR. The watchdog force-kills the process
        // before Android's ANR timer fires if teardown stalls.
        //
        // The kill must be Runtime.halt(), NOT System.exit()/exitProcess(). exit() runs every
        // registered JVM shutdown hook on this thread before it halts, and Firebase, OkHttp and
        // kotlinx.coroutines each register one. A hook that touches anything the frozen main
        // thread still holds blocks the watchdog itself — and then nothing gets killed at all,
        // which is the one outcome a watchdog must never have. halt() skips hooks and finalizers
        // and cannot block. (Runtime.halt is API 24+; minSdk here is 26.)
        val watchdog = Thread {
            try { Thread.sleep(4_000) } catch (_: InterruptedException) { return@Thread }
            // interrupt() can land after sleep has already returned. Without this re-check a
            // teardown that completed at ~4s would still be hard-killed.
            if (_teardownFinished) return@Thread
            Log.w("SpiroActivity", "Unity teardown stalled >4s — halting process to avoid an ANR")
            Runtime.getRuntime().halt(0)
        }.also { it.isDaemon = true; it.start() }
        super.onDestroy()
        _teardownFinished = true
        watchdog.interrupt()
    }

    override fun onRequestPermissionsResult(
        requestCode: Int,
        permissions: Array<out String>,
        grantResults: IntArray
    ) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        StepBridge.onRequestPermissionsResult(requestCode, permissions, grantResults)
    }

    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        StepBridge.onActivityResult(requestCode, resultCode, data)
    }

    // Intercept media key events before Unity's input system consumes them.
    // When the Activity has focus (app in foreground, screen on), Android delivers
    // hardware media buttons here rather than broadcasting ACTION_MEDIA_BUTTON, so
    // setMediaButtonReceiver alone cannot reach the MediaSession callback. We catch
    // them here and dispatch directly to the session so onPlay/onPause always fire.
    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        Log.d("SpiroAudio", "[SpiroActivity] dispatchKeyEvent keyCode=${event.keyCode} action=${event.action}")
        if (event.action == KeyEvent.ACTION_DOWN) {
            val session = MediaControllerPlugin.mediaSession
            when (event.keyCode) {
                KeyEvent.KEYCODE_HEADSETHOOK,
                KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE,
                KeyEvent.KEYCODE_MEDIA_PLAY,
                KeyEvent.KEYCODE_MEDIA_PAUSE,
                KeyEvent.KEYCODE_MEDIA_NEXT,
                KeyEvent.KEYCODE_MEDIA_PREVIOUS -> {
                    Log.d("SpiroAudio", "[SpiroActivity] media key intercepted keyCode=${event.keyCode} session=$session")
                    if (session != null) {
                        session.controller.dispatchMediaButtonEvent(event)
                        return true
                    } else {
                        Log.d("SpiroAudio", "[SpiroActivity] session is null — cannot dispatch")
                    }
                }
            }
        }
        return super.dispatchKeyEvent(event)
    }

    companion object {
        @JvmStatic
        @Volatile
        var keyboardHeightPx: Int = 0

        @JvmStatic
        fun getKeyboardHeight(): Int = keyboardHeightPx
    }
}
