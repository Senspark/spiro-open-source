using System;
using System.Threading.Tasks;
using Spiro.Shared;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Session-based step counter for Move mode meditation.
/// Foreground: Unity Input System StepCounter (Android) / CMPedometer callback (iOS).
/// Background: Android FG service + Health Connect reconciliation; iOS CMPedometer query.
/// Pause intervals are excluded from the total so steps during a paused meditation don't count.
/// </summary>
public class StepSessionManager : MonoBehaviour
{
    private static StepSessionManager _instance;
    public static StepSessionManager Instance
    {
        get
        {
            if (_instance == null)
            {
                var go = new GameObject("StepSessionManager");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<StepSessionManager>();
            }
            return _instance;
        }
    }

    public enum SessionState { Idle, Running, Paused }

    // Health Connect install prompt is shown at most this many times per device, ever —
    // count is persisted in PlayerPrefs so it survives app restarts. Within a single app
    // session it is also capped at once, regardless of how many times Move mode is re-entered.
    private const int MaxHcInstallPromptShown = 2;
    private static bool _hcInstallPromptShownThisSession;

    public SessionState State { get; private set; } = SessionState.Idle;
    public int TotalSteps { get; private set; }

    // Subscribe to receive live step count updates while a session is Running.
    public event Action<int> OnStepsUpdated;

    private IStepPlugin _plugin;
    private int _sensorBaseline;       // Input System reading (Android) or 0 (iOS uses plugin)
    private bool _baselineInitialized; // false until the first hardware sensor event arrives
    private int _backgroundSteps;      // accumulated steps from previous intervals / background
    private bool _wasRunningWhenBackgrounded;
    private DateTime _backgroundStartTime;

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            LogManager.Log("[StepManager] Awake: duplicate instance detected, destroying self");
            Destroy(gameObject);
            return;
        }
        _instance = this;
        DontDestroyOnLoad(gameObject);

#if UNITY_ANDROID && !UNITY_EDITOR
        _plugin = new AndroidStepPlugin();
        LogManager.Log("[StepManager] Awake: using AndroidStepPlugin");
#elif UNITY_IOS && !UNITY_EDITOR
        _plugin = new IOSStepPlugin();
        LogManager.Log("[StepManager] Awake: using IOSStepPlugin");
#else
        _plugin = new NullStepPlugin();
        LogManager.Log("[StepManager] Awake: using NullStepPlugin (editor/unsupported platform)");
#endif
    }

    // ─── Public API ──────────────────────────────────────────────────────────

    // Requests the sensor permission (ACTIVITY_RECOGNITION) and, immediately once granted,
    // also requests the optional Health Connect permission so both prompts happen together
    // the first time the user enters Move mode. The returned bool reflects only the sensor
    // permission — Health Connect is best-effort and never blocks the caller on denial.
    // skipHealthConnect: pass true in sport mode, where HC permissions are bundled with the
    // calorie request into a single combined dialog via FitnessManager.CheckAndRequestSportPermissions().
    public async System.Threading.Tasks.Task<bool> CheckAndRequestPermission(bool skipHealthConnect = false)
    {
        bool granted = await _plugin.CheckAndRequestPermission();
        LogManager.Log($"[StepManager] CheckAndRequestPermission: sensor permission granted={granted}");
        if (granted && !skipHealthConnect)
        {
            LogManager.Log("[StepManager] CheckAndRequestPermission: requesting Health Connect permission");
            HealthConnectStatus hcStatus = await _plugin.RequestHealthConnectPermission();
            LogManager.Log($"[StepManager] CheckAndRequestPermission: Health Connect status={hcStatus}");
            if (hcStatus == HealthConnectStatus.Unavailable)
                MaybeShowHealthConnectInstallPrompt();
        }
        return granted;
    }

    // Health Connect isn't installed (or needs an update) on this device — offer to send the
    // user to its Play Store listing instead of silently falling back to the sensor with no UI.
    // Shown at most MaxHcInstallPromptShown times ever per device (count persisted in PlayerPrefs),
    // and at most once per app session even if Move mode is re-entered multiple times.
    // Public so MeditateController can call it from the combined sport-mode HC permission path.
    public void MaybeShowHealthConnectInstallPrompt()
    {
        if (_hcInstallPromptShownThisSession) return;

        var d = SaveManager.Get<FitnessSaveData>();
        if (d.hcInstallPromptShownCount >= MaxHcInstallPromptShown) return;

        _hcInstallPromptShownThisSession = true;
        d.hcInstallPromptShownCount += 1;
        SaveManager.Save(d);
        SaveManager.Flush();
#if UNITY_ANDROID && !UNITY_EDITOR
        PopupManager.Instance.ShowConfirmNotification(
            title: "install_health_connect",
            message: "health_connect_isnt_available_on_this_device_install_it_from_google_play_for_more_accurate_background_step_tracking",
            source: "fitness_health_connect_prompt",
            onConfirm: () => Application.OpenURL("https://play.google.com/store/apps/details?id=com.google.android.apps.healthdata"),
            confirmLabel: "install");
#endif
    }

    public void OpenAppSettings()
    {
        LogManager.Log("[StepManager] OpenAppSettings: opening device app settings");
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            var activity    = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
            var intent      = new AndroidJavaObject("android.content.Intent",
                                  "android.settings.APPLICATION_DETAILS_SETTINGS");
            var uri         = new AndroidJavaClass("android.net.Uri")
                                  .CallStatic<AndroidJavaObject>("parse", "package:" + Application.identifier);
            intent.Call<AndroidJavaObject>("setData", uri);
            activity.Call("startActivity", intent);
        }
        catch (System.Exception e)
        {
            LogManager.LogError($"[StepManager] OpenAppSettings: failed to open settings — {e.Message}");
        }
#elif UNITY_IOS && !UNITY_EDITOR
        Application.OpenURL("app-settings:");
#else
        LogManager.Log("[StepManager] OpenAppSettings: no-op on this platform");
#endif
    }

    public void StartSession()
    {
        LogManager.Log($"[StepManager] StartSession called (currentState={State})");

        if (State != SessionState.Idle)
        {
            LogManager.Log("[StepManager] StartSession: session not idle, stopping previous session first");
            InternalStop();
        }

        _backgroundSteps = 0;
        _wasRunningWhenBackgrounded = false;
        TotalSteps = 0;

        LogManager.Log("[StepManager] StartSession: calling plugin.StartForeground");
        _plugin.StartForeground();

        LogManager.Log("[StepManager] StartSession: enabling step sensor");
        EnableSensor();

        // Don't read the baseline yet — the Android StepCounter sensor delivers its first
        // event one frame after EnableDevice(), so ReadSensorSteps() returns 0 here.
        // The real baseline is captured in Update() on the first non-zero reading.
        _baselineInitialized = false;
        _sensorBaseline = 0;
        LogManager.Log("[StepManager] StartSession: baseline pending first sensor event");

        State = SessionState.Running;
        LogManager.Log("[StepManager] StartSession: session is now Running");
    }

    public void PauseSession()
    {
        LogManager.Log($"[StepManager] PauseSession called (currentState={State})");

        if (State != SessionState.Running)
        {
            LogManager.Log($"[StepManager] PauseSession: ignored, not Running");
            return;
        }

        int rawSensor = ReadSensorSteps();
        int delta = Mathf.Max(0, rawSensor - _sensorBaseline);
        LogManager.Log($"[StepManager] PauseSession: rawSensor={rawSensor} baseline={_sensorBaseline} delta={delta} bgSteps={_backgroundSteps}");

        // Snapshot total before pausing so resume can accumulate on top of it.
        TotalSteps = _backgroundSteps + delta;
        _backgroundSteps = TotalSteps;

        State = SessionState.Paused;
        _plugin.NotifyPause();
        LogManager.Log($"[StepManager] PauseSession: session Paused, totalSteps={TotalSteps}");
    }

    public void ResumeSession()
    {
        LogManager.Log($"[StepManager] ResumeSession called (currentState={State})");

        if (State != SessionState.Paused)
        {
            LogManager.Log($"[StepManager] ResumeSession: ignored, not Paused");
            return;
        }

        // Reset the sensor baseline so only new steps from this moment are added.
        _sensorBaseline = ReadSensorSteps();
        LogManager.Log($"[StepManager] ResumeSession: new sensorBaseline={_sensorBaseline} bgSteps={_backgroundSteps}");

        State = SessionState.Running;
        _plugin.NotifyResume();
        LogManager.Log("[StepManager] ResumeSession: session is now Running");
    }

    /// <summary>Ends the session and returns the total step count.</summary>
    public int StopSession()
    {
        LogManager.Log($"[StepManager] StopSession called (currentState={State})");

        // Never started (or already stopped) — return without touching the plugin. On iOS every
        // plugin call reaches CMPedometer, and the very first one makes CoreMotion open its
        // step-count connection, which triggers the "Motion & Fitness" system prompt. Since
        // MeditateController.OnDisable() calls this unconditionally, and the meditate prefab is
        // instantiated (OnEnable → OnDisable) by ScenePrefabNavigator.PreloadScene during the
        // loading scene, without this guard a fresh install prompts for Motion & Fitness on the
        // very first launch — before the user has ever entered Walk/Sport mode.
        if (State == SessionState.Idle)
        {
            LogManager.Log("[StepManager] StopSession: already Idle, nothing to stop");
            return 0;
        }

        if (State == SessionState.Running)
        {
            int rawSensor = ReadSensorSteps();
            int delta = Mathf.Max(0, rawSensor - _sensorBaseline);
            LogManager.Log($"[StepManager] StopSession: rawSensor={rawSensor} baseline={_sensorBaseline} delta={delta} bgSteps={_backgroundSteps}");
            TotalSteps = _backgroundSteps + delta;
        }
        else
        {
            LogManager.Log($"[StepManager] StopSession: state was {State}, using existing TotalSteps={TotalSteps}");
        }

        int result = TotalSteps;
        InternalStop();
        LogManager.Log($"[StepManager] StopSession: final result={result}");
        return result;
    }

    // ─── Frame update ────────────────────────────────────────────────────────

    private void Update()
    {
        if (State != SessionState.Running) return;

        int rawSensor = ReadSensorSteps();

        if (!_baselineInitialized)
        {
            if (rawSensor == 0) return; // hardware hasn't fired its first event yet
            _sensorBaseline = rawSensor;
            _baselineInitialized = true;
            LogManager.Log($"[StepManager] Update: baseline initialized rawSensor={rawSensor}");
        }

        int newTotal = _backgroundSteps + Mathf.Max(0, rawSensor - _sensorBaseline);
        if (newTotal != TotalSteps)
        {
            LogManager.Log($"[StepManager] Update: step change detected rawSensor={rawSensor} baseline={_sensorBaseline} bgSteps={_backgroundSteps} newTotal={newTotal} (was {TotalSteps})");
            TotalSteps = newTotal;
            OnStepsUpdated?.Invoke(TotalSteps);
        }
    }

    // ─── Background handling ─────────────────────────────────────────────────

    private async void OnApplicationPause(bool paused)
    {
        LogManager.Log($"[StepManager] OnApplicationPause: paused={paused} sessionState={State}");

        if (State == SessionState.Idle)
        {
            LogManager.Log("[StepManager] OnApplicationPause: session Idle, ignoring");
            return;
        }

        if (paused)
        {
            if (State == SessionState.Running)
            {
                int rawSensor = ReadSensorSteps();
                int delta = Mathf.Max(0, rawSensor - _sensorBaseline);
                // Snapshot so we can add background steps on top when we return.
                TotalSteps = _backgroundSteps + delta;
                _backgroundStartTime = DateTime.UtcNow;
                _wasRunningWhenBackgrounded = true;
                _plugin.NotifyBackground();
                LogManager.Log($"[StepManager] OnBackground: rawSensor={rawSensor} baseline={_sensorBaseline} delta={delta} stepsAtBg={TotalSteps} bgStartTime={_backgroundStartTime:O}");
            }
            else
            {
                // If Paused: background service already received NotifyPause — nothing else to do.
                LogManager.Log("[StepManager] OnBackground: session is Paused, no action needed");
            }
        }
        else
        {
            LogManager.Log($"[StepManager] OnForeground: wasRunningWhenBackgrounded={_wasRunningWhenBackgrounded}");

            if (_wasRunningWhenBackgrounded)
            {
                _wasRunningWhenBackgrounded = false;

                long startMs = new DateTimeOffset(_backgroundStartTime, TimeSpan.Zero).ToUnixTimeMilliseconds();
                long endMs   = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                long durationMs = endMs - startMs;
                LogManager.Log($"[StepManager] OnForeground: querying background steps startMs={startMs} endMs={endMs} durationMs={durationMs} stepsSnapshotBeforeBg={TotalSteps}");

                int bgSteps = await _plugin.ReconcileBackgroundSteps(startMs, endMs);
                LogManager.Log($"[StepManager] OnForeground: ReconcileBackgroundSteps returned bgSteps={bgSteps}");

                _backgroundSteps = TotalSteps + bgSteps;  // TotalSteps = snapshot before BG
                _sensorBaseline  = ReadSensorSteps();      // new foreground baseline
                LogManager.Log($"[StepManager] OnForeground: new sensorBaseline={_sensorBaseline} new bgSteps={_backgroundSteps}");

                TotalSteps = _backgroundSteps;
                OnStepsUpdated?.Invoke(TotalSteps);
                LogManager.Log($"[StepManager] OnForeground: total={TotalSteps}");
            }
        }
    }

    // ─── UnitySendMessage receiver (Android background service) ──────────────

    // Called by StepCounterService.kt via UnitySendMessage for live BG updates.
    public void OnBackgroundStep(string countStr)
    {
        LogManager.Log($"[StepManager] OnBackgroundStep: raw='{countStr}'");
        if (int.TryParse(countStr, out int count))
            LogManager.Log($"[StepManager] OnBackgroundStep: parsed count={count} sessionState={State} currentTotal={TotalSteps}");
        else
            LogManager.Log($"[StepManager] OnBackgroundStep: failed to parse '{countStr}'");
    }

    // ─── Internals ───────────────────────────────────────────────────────────

    private void InternalStop()
    {
        LogManager.Log($"[StepManager] InternalStop: disabling sensor and stopping plugin (state={State})");
        DisableSensor();
        _plugin.StopForeground();
        _plugin.NotifyStop();
        State = SessionState.Idle;
        TotalSteps = 0;
        _backgroundSteps = 0;
        _sensorBaseline = 0;
        _wasRunningWhenBackgrounded = false;
        _baselineInitialized = false;
        LogManager.Log("[StepManager] InternalStop: all state reset, session is Idle");
    }

    private int ReadSensorSteps()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        var sc = StepCounter.current;
        return sc != null ? (int)sc.stepCounter.ReadValue() : 0;
#else
        // iOS uses CMPedometer callback; editor uses the mock plugin.
        return _plugin.GetForegroundSteps();
#endif
    }

    private static void EnableSensor()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (StepCounter.current != null)
        {
            InputSystem.EnableDevice(StepCounter.current);
            LogManager.Log("[StepManager] EnableSensor: StepCounter enabled");
        }
        else
        {
            LogManager.Log("[StepManager] EnableSensor: StepCounter.current is null, sensor not enabled");
        }
#else
        LogManager.Log("[StepManager] EnableSensor: no-op on this platform");
#endif
    }

    private static void DisableSensor()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (StepCounter.current != null)
        {
            InputSystem.DisableDevice(StepCounter.current);
            LogManager.Log("[StepManager] DisableSensor: StepCounter disabled");
        }
        else
        {
            LogManager.Log("[StepManager] DisableSensor: StepCounter.current is null, nothing to disable");
        }
#else
        LogManager.Log("[StepManager] DisableSensor: no-op on this platform");
#endif
    }

    private void OnDestroy()
    {
        LogManager.Log($"[StepManager] OnDestroy: state={State}");
        if (State != SessionState.Idle) InternalStop();
        if (_instance == this) _instance = null;
    }
}
