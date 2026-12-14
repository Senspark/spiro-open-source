#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using AOT;

// Real HealthKit-backed calorie tracking for Sport mode. Mirrors AndroidFitnessPlugin's
// contract and talks to FitnessPlugin.mm (project-owned native bridge) via DllImport("__Internal"),
// following the same P/Invoke + AOT-callback pattern as IOSStepPlugin.cs.
public class IosFitnessPlugin : IFitnessPlugin
{
    [DllImport("__Internal")] private static extern bool _spiro_fitness_is_available();
    [DllImport("__Internal")] private static extern void _spiro_fitness_request_permission(bool allowWrite, PermissionCallback cb);
    // Sport-mode combined permission request (energy read, no share/write) — separate native entry
    // point from _spiro_fitness_request_permission above, which Walk mode uses for its calorie-only
    // (± write) request.
    [DllImport("__Internal")] private static extern void _spiro_fitness_request_sport_permission(PermissionCallback cb);
    [DllImport("__Internal")] private static extern void _spiro_fitness_query_calories(long startMs, long endMs, CaloriesCallback cb);
    [DllImport("__Internal")] private static extern void _spiro_fitness_write_test_calories(long startMs, long endMs, float kcal, WriteCallback cb);
    [DllImport("__Internal")] private static extern void _spiro_fitness_open_settings();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PermissionCallback(bool ok);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void CaloriesCallback(float kcal);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void WriteCallback(bool success);

    // Static TCS because MonoPInvokeCallback can only call static methods.
    private static TaskCompletionSource<bool> _permissionTcs;
    private static TaskCompletionSource<bool> _sportPermissionTcs;
    private static TaskCompletionSource<float> _caloriesTcs;
    private static TaskCompletionSource<bool> _writeTcs;

    [MonoPInvokeCallback(typeof(PermissionCallback))]
    private static void OnPermissionResult(bool ok)
    {
        _permissionTcs?.TrySetResult(ok);
        _permissionTcs = null;
    }

    [MonoPInvokeCallback(typeof(PermissionCallback))]
    private static void OnSportPermissionResult(bool ok)
    {
        _sportPermissionTcs?.TrySetResult(ok);
        _sportPermissionTcs = null;
    }

    [MonoPInvokeCallback(typeof(CaloriesCallback))]
    private static void OnCaloriesResult(float kcal)
    {
        _caloriesTcs?.TrySetResult(kcal);
        _caloriesTcs = null;
    }

    [MonoPInvokeCallback(typeof(WriteCallback))]
    private static void OnWriteResult(bool success)
    {
        _writeTcs?.TrySetResult(success);
        _writeTcs = null;
    }

    public bool IsHealthConnectAvailable() => _spiro_fitness_is_available();

    // HealthKit never discloses actual grant/deny for read-only types — the native completion
    // only reports whether the authorization request itself completed without a system error.
    // Resolving true here (rather than guessing a real grant) is intentional: ActivateSportMode()
    // gates all tracking on this result, and a real denial still surfaces correctly downstream
    // as QueryCaloriesBurned always returning 0.
    public Task<bool> CheckAndRequestPermission(bool allowWrite)
    {
        _permissionTcs = new TaskCompletionSource<bool>();
        _spiro_fitness_request_permission(allowWrite, OnPermissionResult);
        return _permissionTcs.Task;
    }

    public Task<float> QueryCaloriesBurned(long startMs, long endMs)
    {
        _caloriesTcs = new TaskCompletionSource<float>();
        _spiro_fitness_query_calories(startMs, endMs, OnCaloriesResult);
        return _caloriesTcs.Task;
    }

    public Task<bool> WriteTestCalories(long startMs, long endMs, float kcal)
    {
        _writeTcs = new TaskCompletionSource<bool>();
        _spiro_fitness_write_test_calories(startMs, endMs, kcal, OnWriteResult);
        return _writeTcs.Task;
    }

    // iOS has no combined Health Connect dialog — step HC is always granted (CMPedometer).
    // Calorie (energy) read authorization is requested via a dedicated native entry point
    // (_spiro_fitness_request_sport_permission), kept separate from
    // CheckAndRequestPermission/_spiro_fitness_request_permission above for Walk mode's
    // calorie-only (± write) request.
    public async System.Threading.Tasks.Task<(bool stepsGranted, bool caloriesGranted, bool hcAvailable)> CheckAndRequestSportPermissions()
    {
        _sportPermissionTcs = new TaskCompletionSource<bool>();
        _spiro_fitness_request_sport_permission(OnSportPermissionResult);
        bool cal = await _sportPermissionTcs.Task;
        return (true, cal, true);
    }

    // No Health-Connect-equivalent deep link exists on iOS — this and FitnessManager's
    // own OpenAppSettings() both just open the OS Settings app.
    public void OpenHealthConnectSettings() => _spiro_fitness_open_settings();
}
#endif
