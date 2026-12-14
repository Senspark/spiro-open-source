package network.spiro

import android.media.AudioAttributes
import android.media.MediaPlayer
import com.unity3d.player.UnityPlayer

// Short one-shot SFX (session-complete chime, etc.). Each call spins up a
// MediaPlayer that auto-releases on completion — keeps the API simple and
// avoids any preloading state. Uses native playback so Unity audio can stay
// disabled (which it must be, to prevent the music MediaPlayer from stuttering
// due to dual audio output streams).
object SfxPlayer {

    @JvmStatic
    fun play(assetPath: String, volume: Float) {
        play(assetPath, volume, null)
    }

    // onDone (if supplied) is invoked exactly once when the clip finishes or errors out.
    // The meditation-timer completion chime uses it to defer tearing down the audio
    // session/foreground service until the chime has actually been heard.
    @JvmStatic
    fun play(assetPath: String, volume: Float, onDone: Runnable?) {
        var done = false
        fun finish() {
            if (done) return
            done = true
            onDone?.run()
        }
        try {
            val ctx = UnityPlayer.currentActivity.applicationContext
            val afd = ctx.assets.openFd(assetPath)
            MediaPlayer().apply {
                setAudioAttributes(
                    AudioAttributes.Builder()
                        .setUsage(AudioAttributes.USAGE_MEDIA)
                        .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                        .build()
                )
                setDataSource(afd.fileDescriptor, afd.startOffset, afd.length)
                afd.close()
                isLooping = false
                setVolume(volume, volume)
                setOnCompletionListener {
                    try { it.release() } catch (_: Exception) {}
                    finish()
                }
                setOnErrorListener { p, _, _ ->
                    try { p.release() } catch (_: Exception) {}
                    finish()
                    true
                }
                prepare()
                start()
            }
        } catch (e: Exception) {
            e.printStackTrace()
            finish()
        }
    }
}
