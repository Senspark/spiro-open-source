using System.Threading.Tasks;
using UnityEngine;

// Used in Unity Editor and unsupported platforms.
// Simulates ~1 step per second so the step UI is visible and testable in Play mode.
public class NullStepPlugin : IStepPlugin
{
    private float _startTime = -1f;

    public void StartForeground() => _startTime = Time.time;
    public void StopForeground()  => _startTime = -1f;

    // Returns simulated cumulative steps since StartForeground().
    public int GetForegroundSteps() =>
        _startTime >= 0 ? Mathf.FloorToInt(Time.time - _startTime) : 0;

    public void NotifyPause()   {}
    public void NotifyResume()  {}
    public void NotifyBackground() {}

    // Simulate 10 background steps for UI testing.
    public Task<int> ReconcileBackgroundSteps(long startMs, long endMs) =>
        Task.FromResult(10);

    public void NotifyStop() => _startTime = -1f;

    public Task<bool> CheckAndRequestPermission() => Task.FromResult(true);

    public Task<HealthConnectStatus> RequestHealthConnectPermission() => Task.FromResult(HealthConnectStatus.Granted);
}
