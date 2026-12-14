package network.spiro

import android.os.Bundle
import android.util.Log
import androidx.activity.ComponentActivity
import androidx.annotation.Keep
import androidx.health.connect.client.PermissionController

// Hosts the real Health Connect permission-request dialog. A dedicated Activity is required
// because PermissionController.createRequestPermissionResultContract() must be registered via
// registerForActivityResult() before onStart() — SpiroActivity is already long past that point
// by the time a Sport-mode session triggers this check. No UI of its own; launches the system
// dialog immediately and finishes once a result (or no result) comes back.
//
// Generalized to request whichever permission set the caller needs (read, for the normal
// Sport-mode flow; write, for the dev-only "write test calories" cheat) rather than a single
// hardcoded set, since FitnessBridge now has two independent permission flows that both need
// this same pre-onStart() registration trick.
@Keep
class HealthConnectPermissionActivity : ComponentActivity() {

    companion object {
        private const val TAG = "HCPermissionActivity"

        // Bridges FitnessBridge's AndroidJavaProxy callback across the Intent-launch boundary —
        // AndroidJavaProxy callback objects aren't Parcelable, so they can't be passed as Intent
        // extras. Single-pending-request model: FitnessManager is a singleton on the Unity side,
        // so only one request is ever in flight at a time.
        @Volatile
        var pendingCallback: FitnessBridge.PermissionCallback? = null

        @Volatile
        var pendingPermissions: Set<String> = emptySet()

        // Hands the pending callback to exactly one caller, so a result and a subsequent
        // onDestroy() bail-out can't both report to Unity.
        @Synchronized
        private fun consumePendingCallback(): FitnessBridge.PermissionCallback? {
            val callback = pendingCallback
            pendingCallback = null
            return callback
        }
    }

    // Snapshot of the request this instance is actually serving. The companion fields are
    // process-global mutable state; reading them once here keeps a later request (or a wipe by
    // process death) from changing what this instance reports.
    private var requestedPermissions: Set<String> = emptySet()

    private var resultDelivered = false

    private val requestPermissions =
        registerForActivityResult(PermissionController.createRequestPermissionResultContract()) { granted ->
            deliverResult(granted.containsAll(requestedPermissions))
            finish()
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        requestedPermissions = pendingPermissions

        // savedInstanceState != null means Android recreated us from the saved task rather than
        // FitnessBridge starting us. Two cases:
        //  - config change (rotation) with the process alive: the companion state is intact and
        //    ActivityResultRegistry replays the in-flight launch, so just wait — re-launching
        //    here would pop a second Health Connect dialog.
        //  - the process was killed while we sat in the task and the user relaunched: the
        //    companion fields are back to their empty/null defaults, so there is no request left
        //    to make and nobody to report to. Launching an empty permission set is what crashed
        //    here (Crashlytics: HealthConnectPermissionActivity.onCreate ->
        //    IllegalArgumentException "At least one permission is required!", thrown by
        //    HealthPermissionsRequestContract.createIntent). Just finish.
        if (savedInstanceState != null) {
            if (requestedPermissions.isEmpty()) {
                Log.w(TAG, "Recreated with no pending request (process death) — finishing")
                deliverResult(false)
                finish()
            }
            return
        }

        // Defensive: a normal start should always carry a non-empty set (every FitnessBridge call
        // site filters to a non-empty subset before starting us), but the contract throws on an
        // empty one, so never hand it one.
        if (requestedPermissions.isEmpty()) {
            Log.w(TAG, "Started with an empty permission set — nothing to request")
            deliverResult(false)
            finish()
            return
        }

        try {
            requestPermissions.launch(requestedPermissions)
        } catch (t: Throwable) {
            // e.g. no activity able to handle the Health Connect permission intent.
            Log.w(TAG, "Failed to launch Health Connect permission request", t)
            deliverResult(false)
            finish()
        }
    }

    override fun onDestroy() {
        super.onDestroy()
        // Going away for good without a result (user pressed Back, task was cleared, etc.).
        // Report a denial so the awaiting C# Task on the Unity side can't hang forever.
        // isFinishing filters out config-change recreations, which resume the flow instead.
        if (isFinishing) {
            deliverResult(false)
        }
    }

    private fun deliverResult(granted: Boolean) {
        if (resultDelivered) return
        resultDelivered = true
        try {
            consumePendingCallback()?.onResult(granted)
        } catch (t: Throwable) {
            // A dead AndroidJavaProxy (Unity player torn down) must not crash us.
            Log.w(TAG, "Permission callback threw", t)
        }
    }
}
