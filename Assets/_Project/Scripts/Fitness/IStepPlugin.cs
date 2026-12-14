using System.Threading.Tasks;

// Result of the Health Connect "read steps" permission request.
// Unavailable means the Health Connect provider isn't installed (or needs an update) on
// this device — distinct from Denied (HC is available, user said no to the permission).
public enum HealthConnectStatus { Granted, Denied, Unavailable }

public interface IStepPlugin
{
    // Foreground sensor control (iOS only — Android uses Input System directly)
    void StartForeground();
    void StopForeground();
    int GetForegroundSteps();

    // Pause/resume meditation intent
    void NotifyPause();
    void NotifyResume();

    // Background lifecycle
    void NotifyBackground();  // app going BG while session is Running — start native service/record time
    Task<int> ReconcileBackgroundSteps(long startMs, long endMs);  // query steps taken while in BG
    void NotifyStop();  // session ended — stop service, cleanup

    // Permission — checks (and requests if needed) the required motion/activity permission.
    // Returns true if granted, false if denied. Always resolves; never throws.
    Task<bool> CheckAndRequestPermission();

    // Health Connect read-steps permission (Android only) — improves background reconciliation
    // accuracy. Optional: denial does not block a session, ReconcileBackgroundSteps already
    // falls back to the local sensor when this isn't granted. Other platforms no-op true.
    Task<HealthConnectStatus> RequestHealthConnectPermission();
}
