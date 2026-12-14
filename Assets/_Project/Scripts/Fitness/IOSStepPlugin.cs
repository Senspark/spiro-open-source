#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using AOT;

public class IOSStepPlugin : IStepPlugin
{
    [DllImport("__Internal")] static extern void _spiro_step_start_realtime();
    [DllImport("__Internal")] static extern void _spiro_step_stop_realtime();
    [DllImport("__Internal")] static extern int  _spiro_step_get_realtime_steps();
    [DllImport("__Internal")] static extern void _spiro_step_pause();
    [DllImport("__Internal")] static extern void _spiro_step_resume();
    [DllImport("__Internal")] static extern void _spiro_step_stop();
    [DllImport("__Internal")] static extern void _spiro_step_on_background();
    [DllImport("__Internal")] static extern void _spiro_step_reconcile(long startMs, long endMs, ReconcileCallback callback);
    [DllImport("__Internal")] static extern void _spiro_step_request_permission(PermissionCallback cb);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ReconcileCallback(int steps);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PermissionCallback(bool granted);

    // Static TCS because MonoPInvokeCallback can only call static methods.
    private static TaskCompletionSource<int> _reconcileTcs;
    private static TaskCompletionSource<bool> _permissionTcs;

    [MonoPInvokeCallback(typeof(ReconcileCallback))]
    private static void OnReconcileResult(int steps)
    {
        _reconcileTcs?.TrySetResult(steps);
        _reconcileTcs = null;
    }

    [MonoPInvokeCallback(typeof(PermissionCallback))]
    private static void OnPermissionResult(bool granted)
    {
        _permissionTcs?.TrySetResult(granted);
        _permissionTcs = null;
    }

    public void StartForeground() => _spiro_step_start_realtime();
    public void StopForeground()  => _spiro_step_stop_realtime();
    public int GetForegroundSteps() => _spiro_step_get_realtime_steps();

    public void NotifyPause()      => _spiro_step_pause();
    public void NotifyResume()     => _spiro_step_resume();
    public void NotifyBackground() => _spiro_step_on_background();

    public Task<int> ReconcileBackgroundSteps(long startMs, long endMs)
    {
        _reconcileTcs = new TaskCompletionSource<int>();
        _spiro_step_reconcile(startMs, endMs, OnReconcileResult);
        return _reconcileTcs.Task;
    }

    public void NotifyStop() => _spiro_step_stop();

    public Task<bool> CheckAndRequestPermission()
    {
        _permissionTcs = new TaskCompletionSource<bool>();
        _spiro_step_request_permission(OnPermissionResult);
        return _permissionTcs.Task;
    }

    // Not applicable on iOS — CMPedometer already returns authoritative HealthKit data.
    public Task<HealthConnectStatus> RequestHealthConnectPermission() => Task.FromResult(HealthConnectStatus.Granted);
}
#endif
