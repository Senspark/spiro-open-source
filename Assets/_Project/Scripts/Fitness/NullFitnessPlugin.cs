using System.Threading.Tasks;

// Used in Unity Editor only — Android and iOS each have a real plugin (AndroidFitnessPlugin,
// IosFitnessPlugin). Simulates ~4.5 kcal/min so the reward popup is visible and testable in Play mode.
public class NullFitnessPlugin : IFitnessPlugin
{
    public bool IsHealthConnectAvailable() => true;

    public Task<bool> CheckAndRequestPermission(bool allowWrite) => Task.FromResult(true);

    public Task<(bool stepsGranted, bool caloriesGranted, bool hcAvailable)> CheckAndRequestSportPermissions()
        => Task.FromResult((true, true, true));

    public Task<float> QueryCaloriesBurned(long startMs, long endMs)
    {
        float minutes = (endMs - startMs) / 1000f / 60f;
        return Task.FromResult(UnityEngine.Mathf.Max(0f, minutes * 4.5f));
    }

    public Task<bool> WriteTestCalories(long startMs, long endMs, float kcal) => Task.FromResult(true);

    public void OpenHealthConnectSettings() { }
}
