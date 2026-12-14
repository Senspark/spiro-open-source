#if UNITY_ANDROID && !UNITY_EDITOR
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Android;

public class AndroidStepPlugin : IStepPlugin
{
    private static AndroidJavaObject _activity;
    private static AndroidJavaObject Activity =>
        _activity ??= new AndroidJavaClass("com.unity3d.player.UnityPlayer")
            .GetStatic<AndroidJavaObject>("currentActivity");

    private static AndroidJavaClass _bridge;
    private static AndroidJavaClass Bridge =>
        _bridge ??= new AndroidJavaClass("network.spiro.StepBridge");

    // Android foreground counting uses Unity Input System directly — no native call needed.
    public void StartForeground() {}
    public void StopForeground() {}
    public int GetForegroundSteps() => 0;

    public void NotifyPause()
    {
        try { Bridge.CallStatic("setPaused", Activity, true); }
        catch (System.Exception e) { LogManager.LogWarning($"[StepPlugin] NotifyPause: {e.Message}"); }
    }

    public void NotifyResume()
    {
        try { Bridge.CallStatic("setPaused", Activity, false); }
        catch (System.Exception e) { LogManager.LogWarning($"[StepPlugin] NotifyResume: {e.Message}"); }
    }

    public void NotifyBackground()
    {
        try { Bridge.CallStatic("startService", Activity); }
        catch (System.Exception e) { LogManager.LogWarning($"[StepPlugin] NotifyBackground: {e.Message}"); }
    }

    public Task<int> ReconcileBackgroundSteps(long startMs, long endMs)
    {
        var tcs = new TaskCompletionSource<int>();
        try
        {
            var callback = new ReconcileProxy(tcs);
            Bridge.CallStatic("reconcile", Activity, startMs, endMs, callback);
        }
        catch (System.Exception e)
        {
            LogManager.LogWarning($"[StepPlugin] ReconcileBackgroundSteps: {e.Message}");
            tcs.TrySetResult(0);
        }
        return tcs.Task;
    }

    public void NotifyStop()
    {
        try { Bridge.CallStatic("stopService", Activity); }
        catch (System.Exception e) { LogManager.LogWarning($"[StepPlugin] NotifyStop: {e.Message}"); }
    }

    public Task<bool> CheckAndRequestPermission()
    {
        var tcs = new TaskCompletionSource<bool>();
        if (Permission.HasUserAuthorizedPermission("android.permission.ACTIVITY_RECOGNITION"))
        {
            tcs.SetResult(true);
            return tcs.Task;
        }
        var callbacks = new PermissionCallbacks();
        callbacks.PermissionGranted += _ => tcs.TrySetResult(true);
        callbacks.PermissionDenied += _ => tcs.TrySetResult(false);
        callbacks.PermissionDeniedAndDontAskAgain += _ => tcs.TrySetResult(false);
        Permission.RequestUserPermission("android.permission.ACTIVITY_RECOGNITION", callbacks);
        return tcs.Task;
    }

    public Task<HealthConnectStatus> RequestHealthConnectPermission()
    {
        LogManager.Log("[StepPlugin] RequestHealthConnectPermission: calling StepBridge.requestHealthConnectPermission");
        var tcs = new TaskCompletionSource<HealthConnectStatus>();
        try
        {
            var callback = new PermissionProxy(tcs);
            Bridge.CallStatic("requestHealthConnectPermission", Activity, callback);
        }
        catch (System.Exception e)
        {
            LogManager.LogWarning($"[StepPlugin] RequestHealthConnectPermission: {e.Message}");
            tcs.TrySetResult(HealthConnectStatus.Unavailable);
        }
        return tcs.Task;
    }

    // Proxy that lets Kotlin call back into C# once the reconcile coroutine completes.
    private class ReconcileProxy : AndroidJavaProxy
    {
        private readonly TaskCompletionSource<int> _tcs;

        public ReconcileProxy(TaskCompletionSource<int> tcs)
            : base("network.spiro.StepBridge$ReconcileCallback")
        {
            _tcs = tcs;
        }

        // Called by Kotlin on the main thread when reconciliation is done.
        public void onResult(int steps) => _tcs.TrySetResult(steps);
    }

    // Proxy that lets Kotlin call back into C# once the Health Connect permission UI closes.
    private class PermissionProxy : AndroidJavaProxy
    {
        private readonly TaskCompletionSource<HealthConnectStatus> _tcs;

        public PermissionProxy(TaskCompletionSource<HealthConnectStatus> tcs)
            : base("network.spiro.StepBridge$PermissionCallback")
        {
            _tcs = tcs;
        }

        // reason is one of "GRANTED", "DENIED", "UNAVAILABLE", "ERROR" — see StepBridge.kt.
        public void onResult(bool granted, string reason)
        {
            LogManager.Log($"[StepPlugin] RequestHealthConnectPermission: native callback granted={granted} reason={reason}");
            var status = granted ? HealthConnectStatus.Granted
                : reason == "UNAVAILABLE" || reason == "ERROR" ? HealthConnectStatus.Unavailable
                : HealthConnectStatus.Denied;
            _tcs.TrySetResult(status);
        }
    }
}
#endif
