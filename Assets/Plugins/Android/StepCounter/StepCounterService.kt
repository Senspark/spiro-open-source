package network.spiro

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.Service
import android.content.Context
import android.content.Intent
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.os.IBinder
import androidx.annotation.Keep
import com.unity3d.player.UnityPlayer

@Keep
class StepCounterService : Service(), SensorEventListener {

    companion object {
        const val ACTION_PAUSE  = "network.spiro.STEP_PAUSE"
        const val ACTION_RESUME = "network.spiro.STEP_RESUME"
        const val ACTION_STOP   = "network.spiro.STEP_STOP"

        private const val CHANNEL_ID       = "spiro_step_channel"
        private const val NOTIFICATION_ID  = 2001

        @Volatile var instance: StepCounterService? = null
    }

    private var isPaused = false
    private var backgroundStepCount = 0
    private var sensorManager: SensorManager? = null

    // ─── Lifecycle ────────────────────────────────────────────────────────────

    override fun onCreate() {
        super.onCreate()
        instance = this
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_PAUSE  -> isPaused = true
            ACTION_RESUME -> isPaused = false
            ACTION_STOP   -> {
                stopSelf()
                return START_NOT_STICKY
            }
            else -> {
                createNotificationChannel()
                startForeground(NOTIFICATION_ID, buildNotification(0))
                registerStepDetector()
            }
        }
        return START_STICKY
    }

    override fun onDestroy() {
        super.onDestroy()
        sensorManager?.unregisterListener(this)
        instance = null
    }

    override fun onBind(intent: Intent?): IBinder? = null

    // ─── Sensor ───────────────────────────────────────────────────────────────

    override fun onSensorChanged(event: SensorEvent?) {
        if (event?.sensor?.type == Sensor.TYPE_STEP_DETECTOR && !isPaused) {
            backgroundStepCount++
            updateNotification(backgroundStepCount)
            // Notify Unity for optional live display while backgrounded.
            try {
                UnityPlayer.UnitySendMessage(
                    "StepSessionManager", "OnBackgroundStep", backgroundStepCount.toString()
                )
            } catch (_: Throwable) {}
        }
    }

    override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) {}

    // ─── Public API (called via StepBridge) ───────────────────────────────────

    fun getBackgroundSteps(): Int = backgroundStepCount

    fun resetBackgroundSteps() {
        backgroundStepCount = 0
    }

    // ─── Private helpers ──────────────────────────────────────────────────────

    private fun registerStepDetector() {
        sensorManager = getSystemService(Context.SENSOR_SERVICE) as SensorManager
        val detector = sensorManager?.getDefaultSensor(Sensor.TYPE_STEP_DETECTOR)
        if (detector != null) {
            sensorManager?.registerListener(this, detector, SensorManager.SENSOR_DELAY_FASTEST)
        }
    }

    private fun createNotificationChannel() {
        val manager = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
        if (manager.getNotificationChannel(CHANNEL_ID) == null) {
            manager.createNotificationChannel(
                NotificationChannel(CHANNEL_ID, "Step Counter", NotificationManager.IMPORTANCE_LOW)
            )
        }
    }

    private fun buildNotification(steps: Int): Notification =
        Notification.Builder(this, CHANNEL_ID)
            .setContentTitle("Walk session active")
            .setContentText("$steps steps")
            .setSmallIcon(android.R.drawable.ic_menu_compass)
            .build()

    private fun updateNotification(steps: Int) {
        val manager = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
        manager.notify(NOTIFICATION_ID, buildNotification(steps))
    }
}
