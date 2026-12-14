package network.spiro

import android.media.AudioAttributes
import android.media.MediaPlayer
import com.unity3d.player.UnityPlayer

// Native music playback so audio keeps running when the app is backgrounded or
// the screen is off. Unity AudioSource is tied to the activity's audio output
// stream and goes silent when Android closes that stream; MediaPlayer is not.
//
// The foreground service (mediaPlayback type) declared in the manifest is what
// gives this background playback permission — see MusicForegroundService.
object MusicPlayer {
    private const val CONTROLLER_OBJECT = "NativeMediaController"

    private var player: MediaPlayer? = null
    private var pendingVolume: Float = 1f

    @JvmStatic
    @Synchronized
    fun play(assetPath: String): Int {
        releaseInternal()
        return try {
            val ctx = UnityPlayer.currentActivity.applicationContext
            val afd = ctx.assets.openFd(assetPath)
            val mp = MediaPlayer().apply {
                setAudioAttributes(
                    AudioAttributes.Builder()
                        .setUsage(AudioAttributes.USAGE_MEDIA)
                        .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
                        .build()
                )
                setDataSource(afd.fileDescriptor, afd.startOffset, afd.length)
                afd.close()
                isLooping = false
                setVolume(pendingVolume, pendingVolume)
                setOnCompletionListener {
                    MediaControllerPlugin.onTrackCompleted()
                }
                setOnErrorListener { _, what, extra ->
                    UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativeError", "$what:$extra")
                    true
                }
                prepare()
                start()
            }
            player = mp
            mp.duration
        } catch (e: Exception) {
            e.printStackTrace()
            -1
        }
    }

    // Plays a track from an absolute file-system path (e.g. persistentDataPath downloads).
    @JvmStatic
    @Synchronized
    fun playFile(absolutePath: String): Int {
        releaseInternal()
        return try {
            val mp = MediaPlayer().apply {
                setAudioAttributes(
                    AudioAttributes.Builder()
                        .setUsage(AudioAttributes.USAGE_MEDIA)
                        .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
                        .build()
                )
                setDataSource(absolutePath)
                isLooping = false
                setVolume(pendingVolume, pendingVolume)
                setOnCompletionListener {
                    MediaControllerPlugin.onTrackCompleted()
                }
                setOnErrorListener { _, what, extra ->
                    UnityPlayer.UnitySendMessage(CONTROLLER_OBJECT, "OnNativeError", "$what:$extra")
                    true
                }
                prepare()
                start()
            }
            player = mp
            mp.duration
        } catch (e: Exception) {
            e.printStackTrace()
            -1
        }
    }

    @JvmStatic
    @Synchronized
    fun pause() {
        player?.let { if (it.isPlaying) it.pause() }
    }

    @JvmStatic
    @Synchronized
    fun resume() {
        player?.let { if (!it.isPlaying) it.start() }
    }

    @JvmStatic
    @Synchronized
    fun stop() {
        releaseInternal()
    }

    @JvmStatic
    @Synchronized
    fun seekTo(ms: Int) {
        player?.seekTo(ms)
    }

    @JvmStatic
    @Synchronized
    fun getPositionMs(): Int = try { player?.currentPosition ?: 0 } catch (_: Exception) { 0 }

    @JvmStatic
    @Synchronized
    fun setVolume(v: Float) {
        pendingVolume = v
        player?.setVolume(v, v)
    }

    @JvmStatic
    @Synchronized
    fun getDurationMs(): Int = try { player?.duration ?: 0 } catch (_: Exception) { 0 }

    @JvmStatic
    @Synchronized
    fun isPlaying(): Boolean = try { player?.isPlaying ?: false } catch (_: Exception) { false }

    private fun releaseInternal() {
        try { player?.stop() } catch (_: Exception) {}
        try { player?.release() } catch (_: Exception) {}
        player = null
    }
}
