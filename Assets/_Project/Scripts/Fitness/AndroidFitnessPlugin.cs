#if UNITY_ANDROID && !UNITY_EDITOR
using System.Threading.Tasks;
using UnityEngine;

public class AndroidFitnessPlugin : IFitnessPlugin
{
    private static AndroidJavaObject _activity;
    private static AndroidJavaObject Activity =>
        _activity ??= new AndroidJavaClass("com.unity3d.player.UnityPlayer")
            .GetStatic<AndroidJavaObject>("currentActivity");

    private static AndroidJavaClass _bridge;
    private static AndroidJavaClass Bridge =>
        _bridge ??= new AndroidJavaClass("network.spiro.FitnessBridge");

    public bool IsHealthConnectAvailable()
    {
        try { return Bridge.CallStatic<bool>("isHealthConnectAvailable", Activity); }
        catch (System.Exception e)
        {
            LogManager.LogWarning($"[FitnessPlugin] IsHealthConnectAvailable: {e.Message}");
            return false;
        }
    }

    public Task<bool> CheckAndRequestPermission(bool allowWrite)
    {
        // allowWrite is unused here — write permission is already requested independently
        // and lazily from inside WriteTestCalories/FitnessBridge.writeTestCalories.
        var tcs = new TaskCompletionSource<bool>();
        try
        {
            var callback = new PermissionResultProxy(tcs);
            Bridge.CallStatic("checkAndRequestPermission", Activity, callback);
        }
        catch (System.Exception e)
        {
            LogManager.LogWarning($"[FitnessPlugin] CheckAndRequestPermission: {e.Message}");
            tcs.TrySetResult(false);
        }
        return tcs.Task;
    }

    public Task<(bool stepsGranted, bool caloriesGranted, bool hcAvailable)> CheckAndRequestSportPermissions()
    {
        var tcs = new TaskCompletionSource<(bool, bool, bool)>();
        try
        {
            var callback = new CombinedPermissionProxy(tcs);
            Bridge.CallStatic("checkAndRequestSportPermissions", Activity, callback);
        }
        catch (System.Exception e)
        {
            LogManager.LogWarning($"[FitnessPlugin] CheckAndRequestSportPermissions: {e.Message}");
            tcs.TrySetResult((false, false, false));
        }
        return tcs.Task;
    }

    public Task<float> QueryCaloriesBurned(long startMs, long endMs)
    {
        var tcs = new TaskCompletionSource<float>();
        try
        {
            var callback = new CaloriesResultProxy(tcs);
            Bridge.CallStatic("queryCaloriesBurned", Activity, startMs, endMs, callback);
        }
        catch (System.Exception e)
        {
            LogManager.LogWarning($"[FitnessPlugin] QueryCaloriesBurned: {e.Message}");
            tcs.TrySetResult(0f);
        }
        return tcs.Task;
    }

    public Task<bool> WriteTestCalories(long startMs, long endMs, float kcal)
    {
        var tcs = new TaskCompletionSource<bool>();
        try
        {
            var callback = new WriteResultProxy(tcs);
            Bridge.CallStatic("writeTestCalories", Activity, startMs, endMs, kcal, callback);
        }
        catch (System.Exception e)
        {
            LogManager.LogWarning($"[FitnessPlugin] WriteTestCalories: {e.Message}");
            tcs.TrySetResult(false);
        }
        return tcs.Task;
    }

    public void OpenHealthConnectSettings()
    {
        try { Bridge.CallStatic("openHealthConnectSettings", Activity); }
        catch (System.Exception e)
        {
            LogManager.LogWarning($"[FitnessPlugin] OpenHealthConnectSettings: {e.Message}");
        }
    }

    // Proxy that lets Kotlin call back into C# once the aggregate query coroutine completes.
    private class CaloriesResultProxy : AndroidJavaProxy
    {
        private readonly TaskCompletionSource<float> _tcs;

        public CaloriesResultProxy(TaskCompletionSource<float> tcs)
            : base("network.spiro.FitnessBridge$CaloriesCallback")
        {
            _tcs = tcs;
        }

        public void onResult(float kcal) => _tcs.TrySetResult(kcal);
    }

    // Proxy that lets Kotlin call back into C# once the Health Connect permission
    // request (real grant dialog, see HealthConnectPermissionActivity) resolves.
    private class PermissionResultProxy : AndroidJavaProxy
    {
        private readonly TaskCompletionSource<bool> _tcs;

        public PermissionResultProxy(TaskCompletionSource<bool> tcs)
            : base("network.spiro.FitnessBridge$PermissionCallback")
        {
            _tcs = tcs;
        }

        public void onResult(bool granted) => _tcs.TrySetResult(granted);
    }

    private class CombinedPermissionProxy : AndroidJavaProxy
    {
        private readonly TaskCompletionSource<(bool, bool, bool)> _tcs;

        public CombinedPermissionProxy(TaskCompletionSource<(bool, bool, bool)> tcs)
            : base("network.spiro.FitnessBridge$CombinedPermissionCallback")
        {
            _tcs = tcs;
        }

        public void onResult(bool stepsGranted, bool caloriesGranted, bool hcAvailable)
        {
            LogManager.Log($"[FitnessPlugin] CheckAndRequestSportPermissions: steps={stepsGranted} cal={caloriesGranted} hcAvail={hcAvailable}");
            _tcs.TrySetResult((stepsGranted, caloriesGranted, hcAvailable));
        }
    }

    // Proxy that lets Kotlin call back into C# once the dev-only test-calorie write
    // (and its own write-permission request, if needed) finishes.
    private class WriteResultProxy : AndroidJavaProxy
    {
        private readonly TaskCompletionSource<bool> _tcs;

        public WriteResultProxy(TaskCompletionSource<bool> tcs)
            : base("network.spiro.FitnessBridge$WriteCallback")
        {
            _tcs = tcs;
        }

        public void onResult(bool success) => _tcs.TrySetResult(success);
    }
}
#endif
