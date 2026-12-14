package network.spiro

import android.app.Activity
import android.content.Intent
import android.net.Uri
import android.util.Log
import androidx.annotation.Keep
import androidx.health.connect.client.HealthConnectClient
import androidx.health.connect.client.permission.HealthPermission
import androidx.health.connect.client.records.ActiveCaloriesBurnedRecord
import androidx.health.connect.client.records.StepsRecord
import androidx.health.connect.client.records.metadata.Metadata
import androidx.health.connect.client.request.AggregateRequest
import androidx.health.connect.client.time.TimeRangeFilter
import androidx.health.connect.client.units.Energy
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import java.time.Instant
import java.time.ZoneId

// Unlike StepBridge, there is no foreground sensor / background service here — Android has no
// system-level passive "active calories" sensor, so Health Connect is the only data source and
// there is no fallback when permission isn't granted or no app has written calorie data.
@Keep
object FitnessBridge {

    // Called by AndroidFitnessPlugin.cs via AndroidJavaProxy
    interface CaloriesCallback {
        fun onResult(kcal: Float)
    }

    interface PermissionCallback {
        fun onResult(granted: Boolean)
    }

    // Called by AndroidFitnessPlugin.cs via AndroidJavaProxy, for the dev-only cheat that writes
    // a fake calorie record so the read path above has real Health Connect data to find.
    interface WriteCallback {
        fun onResult(success: Boolean)
    }

    // Called by AndroidFitnessPlugin.cs for the sport-mode combined permission request that
    // bundles step-read + calorie-read into a single Health Connect dialog.
    interface CombinedPermissionCallback {
        fun onResult(stepsGranted: Boolean, caloriesGranted: Boolean, hcAvailable: Boolean)
    }

    private val STEP_READ = HealthPermission.getReadPermission(StepsRecord::class)
    private val CAL_READ  = HealthPermission.getReadPermission(ActiveCaloriesBurnedRecord::class)

    private val READ_PERMISSIONS = setOf(CAL_READ)

    // Requested independently from READ_PERMISSIONS — granting read must not require write,
    // and vice versa, so the normal Sport-mode flow and the dev-cheat write flow stay decoupled.
    private val WRITE_PERMISSIONS = setOf(
        HealthPermission.getWritePermission(ActiveCaloriesBurnedRecord::class)
    )

    // ─── Unity → Native calls ─────────────────────────────────────────────────

    @JvmStatic
    fun isHealthConnectAvailable(activity: Activity): Boolean = try {
        HealthConnectClient.getSdkStatus(activity) == HealthConnectClient.SDK_AVAILABLE
    } catch (_: Throwable) {
        false
    }

    // Checks granted permissions; if already granted, resolves immediately. Otherwise launches
    // HealthConnectPermissionActivity to run the real Health Connect grant-request flow and
    // reports the final result back via callback once that activity finishes.
    @JvmStatic
    fun checkAndRequestPermission(activity: Activity, callback: PermissionCallback) {
        CoroutineScope(Dispatchers.Main).launch {
            if (!isHealthConnectAvailable(activity)) {
                callback.onResult(false)
                return@launch
            }
            val granted = withContext(Dispatchers.IO) { hasGrantedPermission(activity) }
            if (granted) {
                callback.onResult(true)
                return@launch
            }

            HealthConnectPermissionActivity.pendingPermissions = READ_PERMISSIONS
            HealthConnectPermissionActivity.pendingCallback = callback
            activity.startActivity(Intent(activity, HealthConnectPermissionActivity::class.java))
        }
    }

    // Sport-mode variant: requests step-read AND calorie-read permissions in a single
    // Health Connect dialog. The callback reports individual results so the caller can
    // handle step tracking and calorie tracking independently. Re-queries granted permissions
    // after the dialog closes to support partial-grant cases (e.g., steps granted, calories
    // denied). Walk mode still uses checkAndRequestPermission (calorie-only).
    @JvmStatic
    fun checkAndRequestSportPermissions(activity: Activity, callback: CombinedPermissionCallback) {
        CoroutineScope(Dispatchers.Main).launch {
            if (!isHealthConnectAvailable(activity)) {
                callback.onResult(false, false, false)
                return@launch
            }

            val alreadyGranted = withContext(Dispatchers.IO) {
                try {
                    val client = HealthConnectClient.getOrCreate(activity)
                    client.permissionController.getGrantedPermissions()
                } catch (_: Throwable) { emptySet() }
            }

            val stepsAlready = alreadyGranted.contains(STEP_READ)
            val calAlready   = alreadyGranted.contains(CAL_READ)
            if (stepsAlready && calAlready) {
                callback.onResult(true, true, true)
                return@launch
            }

            val toRequest = setOf(STEP_READ, CAL_READ).filter { it !in alreadyGranted }.toSet()

            // Adapter: when the HealthConnectPermissionActivity reports back, re-query
            // individual permissions rather than relying on the single bool, so a
            // partial grant (steps yes, calories no) is reported correctly.
            HealthConnectPermissionActivity.pendingPermissions = toRequest
            HealthConnectPermissionActivity.pendingCallback = object : PermissionCallback {
                override fun onResult(allGranted: Boolean) {
                    CoroutineScope(Dispatchers.IO).launch {
                        val nowGranted = try {
                            val client = HealthConnectClient.getOrCreate(activity)
                            client.permissionController.getGrantedPermissions()
                        } catch (_: Throwable) { emptySet<String>() }
                        withContext(Dispatchers.Main) {
                            callback.onResult(
                                nowGranted.contains(STEP_READ),
                                nowGranted.contains(CAL_READ),
                                true
                            )
                        }
                    }
                }
            }
            activity.startActivity(Intent(activity, HealthConnectPermissionActivity::class.java))
        }
    }

    // Opens Health Connect's own permission screen for this app (if Health Connect is
    // installed), or the Play Store listing to install it (if not). Use this when the in-app
    // grant dialog (checkAndRequestPermission) can no longer be shown — Android stops
    // presenting that dialog after the user has denied it a couple of times.
    @JvmStatic
    fun openHealthConnectSettings(activity: Activity) {
        try {
            when (HealthConnectClient.getSdkStatus(activity)) {
                HealthConnectClient.SDK_AVAILABLE -> openHealthConnectPermissionScreen(activity)
                HealthConnectClient.SDK_UNAVAILABLE_PROVIDER_UPDATE_REQUIRED -> openPlayStoreForHealthConnect(activity)
                // SDK_UNAVAILABLE: device can't support Health Connect at all — nothing to open.
            }
        } catch (_: Throwable) {
            // Never throw back to Unity.
        }
    }

    // Deep-links straight to this app's permission toggle inside Health Connect (Android 14+
    // system action). Falls back to Health Connect's own home screen on older OS/Health
    // Connect versions that don't handle that action.
    private fun openHealthConnectPermissionScreen(activity: Activity) {
        try {
            val intent = Intent("android.health.connect.action.MANAGE_HEALTH_PERMISSIONS")
                .putExtra(Intent.EXTRA_PACKAGE_NAME, activity.packageName)
            activity.startActivity(intent)
        } catch (_: Throwable) {
            try {
                activity.startActivity(Intent(HealthConnectClient.ACTION_HEALTH_CONNECT_SETTINGS))
            } catch (_: Throwable) {
                // No reachable Health Connect settings UI — give up quietly.
            }
        }
    }

    private fun openPlayStoreForHealthConnect(activity: Activity) {
        val marketUri = Uri.parse("market://details")
            .buildUpon()
            .appendQueryParameter("id", "com.google.android.apps.healthdata")
            .appendQueryParameter("url", "healthconnect://onboarding")
            .build()
        try {
            activity.startActivity(Intent(Intent.ACTION_VIEW, marketUri))
        } catch (_: Throwable) {
            try {
                val webUri = Uri.parse("https://play.google.com/store/apps/details?id=com.google.android.apps.healthdata")
                activity.startActivity(Intent(Intent.ACTION_VIEW, webUri))
            } catch (_: Throwable) {
                // No browser/Play Store reachable — give up quietly.
            }
        }
    }

    // Dev-only: writes a single manual-entry ActiveCaloriesBurnedRecord into Health Connect so
    // the read path above has real data to find on a test device with no connected fitness app.
    // Requests Health Connect's write permission on first use (separately from READ_PERMISSIONS).
    @JvmStatic
    fun writeTestCalories(activity: Activity, startMs: Long, endMs: Long, kcal: Float, callback: WriteCallback) {
        CoroutineScope(Dispatchers.Main).launch {
            if (!isHealthConnectAvailable(activity)) {
                callback.onResult(false)
                return@launch
            }

            val hasWrite = withContext(Dispatchers.IO) { hasGrantedWritePermission(activity) }
            if (!hasWrite) {
                val granted = requestWritePermission(activity)
                if (!granted) {
                    callback.onResult(false)
                    return@launch
                }
            }

            val success = withContext(Dispatchers.IO) { insertTestCalories(activity, startMs, endMs, kcal) }
            callback.onResult(success)
        }
    }

    private suspend fun requestWritePermission(activity: Activity): Boolean =
        suspendCancellableCoroutine { continuation ->
            HealthConnectPermissionActivity.pendingPermissions = WRITE_PERMISSIONS
            HealthConnectPermissionActivity.pendingCallback = object : PermissionCallback {
                override fun onResult(granted: Boolean) {
                    if (continuation.isActive) continuation.resumeWith(Result.success(granted))
                }
            }
            activity.startActivity(Intent(activity, HealthConnectPermissionActivity::class.java))
        }

    private suspend fun insertTestCalories(activity: Activity, startMs: Long, endMs: Long, kcal: Float): Boolean = try {
        val client = HealthConnectClient.getOrCreate(activity)
        val zoneOffset = ZoneId.systemDefault().rules.getOffset(Instant.now())
        val record = ActiveCaloriesBurnedRecord(
            startTime = Instant.ofEpochMilli(startMs),
            startZoneOffset = zoneOffset,
            endTime = Instant.ofEpochMilli(endMs),
            endZoneOffset = zoneOffset,
            energy = Energy.kilocalories(kcal.toDouble()),
            metadata = Metadata.manualEntry()
        )
        client.insertRecords(listOf(record))
        true
    } catch (_: Throwable) {
        false
    }

    // Queries Health Connect for active calories burned (kcal) in [startMs, endMs].
    // Returns 0 if Health Connect is unavailable, permission isn't granted, or no data exists —
    // there is no hardware fallback for calories.
    @JvmStatic
    fun queryCaloriesBurned(activity: Activity, startMs: Long, endMs: Long, callback: CaloriesCallback) {
        CoroutineScope(Dispatchers.IO).launch {
            val kcal = try {
                if (!isHealthConnectAvailable(activity)) {
                    Log.w("FitnessBridge", "queryCaloriesBurned: Health Connect not available")
                    0f
                } else if (!hasGrantedPermission(activity)) {
                    Log.w("FitnessBridge", "queryCaloriesBurned: READ permission not granted — data may exist in HC but app cannot read it")
                    0f
                } else {
                    val client = HealthConnectClient.getOrCreate(activity)
                    val response = client.aggregate(
                        AggregateRequest(
                            metrics = setOf(ActiveCaloriesBurnedRecord.ACTIVE_CALORIES_TOTAL),
                            timeRangeFilter = TimeRangeFilter.between(
                                Instant.ofEpochMilli(startMs),
                                Instant.ofEpochMilli(endMs)
                            )
                        )
                    )
                    val energy: Energy? = response[ActiveCaloriesBurnedRecord.ACTIVE_CALORIES_TOTAL]
                    energy?.inKilocalories?.toFloat() ?: 0f
                }
            } catch (_: Throwable) {
                0f
            }

            withContext(Dispatchers.Main) { callback.onResult(kcal) }
        }
    }

    // ─── HealthConnect ────────────────────────────────────────────────────────

    private suspend fun hasGrantedPermission(activity: Activity): Boolean = try {
        val client = HealthConnectClient.getOrCreate(activity)
        client.permissionController.getGrantedPermissions().containsAll(READ_PERMISSIONS)
    } catch (_: Throwable) {
        false
    }

    private suspend fun hasGrantedWritePermission(activity: Activity): Boolean = try {
        val client = HealthConnectClient.getOrCreate(activity)
        client.permissionController.getGrantedPermissions().containsAll(WRITE_PERMISSIONS)
    } catch (_: Throwable) {
        false
    }
}
