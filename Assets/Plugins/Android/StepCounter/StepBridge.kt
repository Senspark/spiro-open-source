package network.spiro

import android.app.Activity
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.util.Log
import androidx.annotation.Keep
import androidx.core.app.ActivityCompat
import androidx.health.connect.client.HealthConnectClient
import androidx.health.connect.client.PermissionController
import androidx.health.connect.client.permission.HealthPermission
import androidx.health.connect.client.records.StepsRecord
import androidx.health.connect.client.request.AggregateRequest
import androidx.health.connect.client.time.TimeRangeFilter
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.time.Instant

@Keep
object StepBridge {

    // Called by AndroidStepPlugin.cs via AndroidJavaProxy
    interface ReconcileCallback {
        fun onResult(steps: Int)
    }

    // Called by AndroidStepPlugin.cs via AndroidJavaProxy
    // reason is one of "GRANTED", "DENIED", "UNAVAILABLE" (HC not installed/needs update), "ERROR"
    interface PermissionCallback {
        fun onResult(granted: Boolean, reason: String)
    }

    private const val REQUEST_CODE_HEALTH_CONNECT_PERMISSION = 73210
    private const val REQUEST_CODE_HEALTH_CONNECT_RUNTIME_PERMISSION = 73211

    // Holds the in-flight callback while the Health Connect permission activity is on screen.
    private var _hcPermissionCallback: PermissionCallback? = null

    // ─── Unity → Native calls ─────────────────────────────────────────────────

    @JvmStatic
    fun startService(activity: Activity) {
        val intent = Intent(activity, StepCounterService::class.java)
        activity.startForegroundService(intent)
    }

    @JvmStatic
    fun stopService(activity: Activity) {
        val intent = Intent(activity, StepCounterService::class.java).apply {
            action = StepCounterService.ACTION_STOP
        }
        activity.startService(intent)
        StepCounterService.instance?.resetBackgroundSteps()
    }

    @JvmStatic
    fun setPaused(activity: Activity, paused: Boolean) {
        val action = if (paused) StepCounterService.ACTION_PAUSE else StepCounterService.ACTION_RESUME
        val intent = Intent(activity, StepCounterService::class.java).apply {
            this.action = action
        }
        // Service may not be running in foreground yet (user paused before backgrounding).
        // startService is safe to call even if the service isn't started; we rely on the
        // service checking ACTION_PAUSE/RESUME before registering the sensor.
        try { activity.startService(intent) } catch (_: Throwable) {}
    }

    // Queries HealthConnect for steps in [startMs, endMs].
    // Falls back to the background service count if HealthConnect has no data yet.
    @JvmStatic
    fun reconcile(activity: Activity, startMs: Long, endMs: Long, callback: ReconcileCallback) {
        CoroutineScope(Dispatchers.IO).launch {
            val hcSteps = queryHealthConnect(activity, startMs, endMs)
            val result = if (hcSteps > 0) {
                hcSteps
            } else {
                StepCounterService.instance?.getBackgroundSteps() ?: 0
            }
            StepCounterService.instance?.resetBackgroundSteps()

            withContext(Dispatchers.Main) {
                callback.onResult(result)
            }
        }
    }

    // ─── HealthConnect ────────────────────────────────────────────────────────

    // Explicitly prompts the user for the Health Connect "read steps" permission so
    // background reconciliation can use it instead of silently falling back to the
    // local sensor service. Safe to call repeatedly — resolves immediately if already
    // granted/denied-not-applicable, only launches the system UI when actually needed.
    @JvmStatic
    fun requestHealthConnectPermission(activity: Activity, callback: PermissionCallback) {
        CoroutineScope(Dispatchers.IO).launch {
            try {
                logProviderDiagnostics(activity)
                val sdkStatus = HealthConnectClient.getSdkStatus(activity)
                if (sdkStatus != HealthConnectClient.SDK_AVAILABLE) {
                    Log.d("StepBridge", "[StepBridge] requestHealthConnectPermission: SDK not available (status=$sdkStatus), skipping — falling back to sensor")
                    withContext(Dispatchers.Main) { callback.onResult(false, "UNAVAILABLE") }
                    return@launch
                }

                val client = HealthConnectClient.getOrCreate(activity)
                val required = setOf(HealthPermission.getReadPermission(StepsRecord::class))
                val granted = client.permissionController.getGrantedPermissions()
                if (granted.containsAll(required)) {
                    Log.d("StepBridge", "[StepBridge] requestHealthConnectPermission: already granted")
                    withContext(Dispatchers.Main) { callback.onResult(true, "GRANTED") }
                    return@launch
                }

                Log.d("StepBridge", "[StepBridge] requestHealthConnectPermission: not granted, launching permission UI")
                withContext(Dispatchers.Main) {
                    _hcPermissionCallback = callback
                    // On Android 14+ Health Connect permissions are platform runtime permissions, and
                    // PermissionController's contract.createIntent() produces a synthetic intent meant to be
                    // intercepted by ComponentActivity's registerForActivityResult — not a real activity, so
                    // startActivityForResult() throws ActivityNotFoundException. Request it as a normal
                    // runtime permission instead, resolved via onRequestPermissionsResult.
                    if (Build.VERSION.SDK_INT >= 34) {
                        ActivityCompat.requestPermissions(
                            activity,
                            required.toTypedArray(),
                            REQUEST_CODE_HEALTH_CONNECT_RUNTIME_PERMISSION
                        )
                    } else {
                        val contract = PermissionController.createRequestPermissionResultContract()
                        val intent = contract.createIntent(activity, required)
                        activity.startActivityForResult(intent, REQUEST_CODE_HEALTH_CONNECT_PERMISSION)
                    }
                }
            } catch (e: Throwable) {
                Log.w("StepBridge", "[StepBridge] requestHealthConnectPermission: failed — ${e.message}")
                withContext(Dispatchers.Main) { callback.onResult(false, "ERROR") }
            }
        }
    }

    // Called by SpiroActivity.onActivityResult once the Health Connect permission UI closes.
    @JvmStatic
    fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        if (requestCode != REQUEST_CODE_HEALTH_CONNECT_PERMISSION) return
        val callback = _hcPermissionCallback ?: return
        _hcPermissionCallback = null
        try {
            val contract = PermissionController.createRequestPermissionResultContract()
            val grantedSet = contract.parseResult(resultCode, data)
            val required = setOf(HealthPermission.getReadPermission(StepsRecord::class))
            val granted = grantedSet.containsAll(required)
            Log.d("StepBridge", "[StepBridge] onActivityResult: resultCode=$resultCode granted=$granted")
            callback.onResult(granted, if (granted) "GRANTED" else "DENIED")
        } catch (e: Throwable) {
            Log.w("StepBridge", "[StepBridge] onActivityResult: failed to parse — ${e.message}")
            callback.onResult(false, "ERROR")
        }
    }

    // Called by SpiroActivity.onRequestPermissionsResult once the Android 14+ runtime permission
    // dialog closes (see the SDK_INT >= 34 branch in requestHealthConnectPermission above).
    @JvmStatic
    fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        if (requestCode != REQUEST_CODE_HEALTH_CONNECT_RUNTIME_PERMISSION) return
        val callback = _hcPermissionCallback ?: return
        _hcPermissionCallback = null
        val granted = grantResults.isNotEmpty() && grantResults[0] == PackageManager.PERMISSION_GRANTED
        Log.d("StepBridge", "[StepBridge] onRequestPermissionsResult: granted=$granted")
        callback.onResult(granted, if (granted) "GRANTED" else "DENIED")
    }

    // One-off diagnostic to tell apart "provider truly outdated" from "provider not found
    // under the expected package name" when getSdkStatus() reports update-required.
    private fun logProviderDiagnostics(activity: Activity) {
        try {
            val pm = activity.packageManager
            val info = pm.getPackageInfo("com.google.android.apps.healthdata", 0)
            val versionCode = if (android.os.Build.VERSION.SDK_INT >= 28) info.longVersionCode else @Suppress("DEPRECATION") info.versionCode.toLong()
            Log.d("StepBridge", "[StepBridge] provider diagnostics: osSdkInt=${android.os.Build.VERSION.SDK_INT} providerVersionName=${info.versionName} providerVersionCode=$versionCode")
        } catch (e: Throwable) {
            Log.d("StepBridge", "[StepBridge] provider diagnostics: osSdkInt=${android.os.Build.VERSION.SDK_INT} provider package not found — ${e.message}")
        }
    }

    private suspend fun queryHealthConnect(activity: Activity, startMs: Long, endMs: Long): Int {
        return try {
            if (HealthConnectClient.getSdkStatus(activity) != HealthConnectClient.SDK_AVAILABLE) return 0

            val client = HealthConnectClient.getOrCreate(activity)
            val required = setOf(HealthPermission.getReadPermission(StepsRecord::class))
            val granted = client.permissionController.getGrantedPermissions()
            if (!granted.containsAll(required)) return 0

            val response = client.aggregate(
                AggregateRequest(
                    metrics = setOf(StepsRecord.COUNT_TOTAL),
                    timeRangeFilter = TimeRangeFilter.between(
                        Instant.ofEpochMilli(startMs),
                        Instant.ofEpochMilli(endMs)
                    )
                )
            )
            response[StepsRecord.COUNT_TOTAL]?.toInt() ?: 0
        } catch (_: Throwable) {
            0
        }
    }
}
