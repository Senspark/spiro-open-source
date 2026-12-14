using System.Threading.Tasks;

public interface IFitnessPlugin
{
    // Whether Health Connect itself is installed/available on this device.
    bool IsHealthConnectAvailable();

    // Checks (and requests if needed) Health Connect's read-active-calories
    // permission. Returns true only if actually granted. Always resolves; never throws.
    // allowWrite: iOS only — whether to also request write/share authorization in the same
    // call (needed only by the dev-only WriteTestCalories cheat). Android ignores it, since
    // it already requests write independently and lazily, from inside WriteTestCalories itself.
    Task<bool> CheckAndRequestPermission(bool allowWrite);

    // Sport-mode combined request: asks for step-read AND calorie-read in a single
    // Health Connect dialog (Android) or sequential HealthKit calls (iOS).
    // Returns (stepsGranted, caloriesGranted, hcAvailable) so the caller can handle
    // each feature independently. Always resolves; never throws.
    Task<(bool stepsGranted, bool caloriesGranted, bool hcAvailable)> CheckAndRequestSportPermissions();

    // Queries active calories burned (kcal) in [startMs, endMs] (Unix epoch ms, UTC).
    // Returns 0 on any failure, missing permission, or no recorded data — unlike
    // steps there is no hardware-sensor fallback, since Android has no system-level
    // passive calorie sensor.
    Task<float> QueryCaloriesBurned(long startMs, long endMs);

    // Dev-only: writes a fake active-calories record into Health Connect covering
    // [startMs, endMs], requesting write permission if needed. Used by the cheat panel
    // to test the read path on devices with no real fitness app/wearable writing data.
    Task<bool> WriteTestCalories(long startMs, long endMs, float kcal);

    // Opens Health Connect's own permission screen for this app (if Health Connect
    // is installed), or the Play Store listing to install it (if not). Use this when
    // the in-app grant dialog (CheckAndRequestPermission) can no longer be shown —
    // Android stops presenting it after the user has denied it a couple of times.
    void OpenHealthConnectSettings();
}
