using System;
using System.Threading.Tasks;
using Spiro.Shared;
using UnityEngine;

/// <summary>
/// Calories-burned tracking for Sport mode meditation sessions.
/// The live in-session number is a local formula-based estimate (see
/// FitnessEstimateConfig.EstimateKcal), fed by step counts from StepSessionManager, ticking
/// every FitnessEstimateConfig.EstimateTickIntervalSeconds with no native query at all. A tick
/// with zero new steps falls back to FitnessEstimateConfig.EstimateFallbackKcal for sensor-blind
/// sports (Cycling/Swim/Strength/Rowing/Skiing/Climbing/Golf) — but ONLY when calorie permission
/// is Granted; steps themselves are never faked, and a denied/unavailable permission never fakes
/// kcal either (see RunEstimateTick). Health Connect is only queried roughly once a minute
/// (ReconciliationIntervalSeconds) to reconcile the estimate (real or faked) against real data: if
/// HC's actual kcal for the window is higher, the difference is added to the displayed total; if
/// lower, the overage is banked and quietly deducted from future estimate increments — the
/// displayed total never visibly decreases.
/// Pause/resume excludes paused wall-clock time from both the estimate ticks and the
/// reconciliation window, the same outcome the old pure-HC-query design achieved.
/// Backgrounding (screen-off / app-backgrounded) has no native counterpart loop — it just
/// remembers the wall-clock time and step snapshot at the moment of backgrounding
/// (_backgroundCatchUpPending). On foreground return, a single catch-up pass
/// (ApplyBackgroundCatchUp) estimates kcal for the whole elapsed background window in one shot —
/// using the larger of the step-based estimate and the faked baseline for that window (steps may
/// be present but too sparse to trust alone) — then runs one Health Connect reconciliation for the
/// window, the same reconciliation every 60s foreground tick already does. See
/// docs/fitness_calories.md for the full design.
/// </summary>
public class FitnessManager : MonoBehaviour
{
    private static FitnessManager _instance;
    public static FitnessManager Instance
    {
        get
        {
            if (_instance == null)
            {
                var go = new GameObject("FitnessManager");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<FitnessManager>();
            }
            return _instance;
        }
    }

    public enum SessionState { Idle, Running, Paused }
    public enum PermissionState { Unknown, Granted, Denied, HealthConnectUnavailable }

    public SessionState State { get; private set; } = SessionState.Idle;
    public PermissionState LastPermissionState { get; private set; } = PermissionState.Unknown;

    /// <summary>Current running total shown in the UI — fires whenever it changes (estimate tick or reconciliation).</summary>
    public event Action<float> OnCaloriesUpdated;

    /// <summary>Synchronous read of the current running total, for an immediate UI refresh outside the tick cadence.</summary>
    public float CurrentDisplayedCalories => _displayedCalories;

    private IFitnessPlugin _plugin;
    private DateTime _sessionStartTimeUtc;
    private long? _lastTestCaloriesWriteEndMs;

    // ─── Local estimate state ───────────────────────────────────────────────────
    private float _displayedCalories;          // running total shown in the UI; only ever increases
    private int _lastStepSnapshot;              // StepSessionManager.TotalSteps at the last tick boundary
    private DateTime _lastEstimateTickUtc;       // wall-clock time of the last estimate tick boundary
    private float _overEstimateCarryBank;        // banked overage from past over-estimates

    // Reshapes the flat fallback-kcal baseline (see RunEstimateTick) into irregular integer
    // bursts so the UI counter doesn't advance on a predictable metronomic cadence — see
    // FakeKcalBurstScheduler and "Fake-kcal fallback for sensor-blind sports" in
    // docs/fitness_calories.md. Foreground ticks only; ApplyBackgroundCatchUp bypasses it.
    private readonly FakeKcalBurstScheduler _fakeBurster = new();

    // ─── Reconciliation state ───────────────────────────────────────────────────
    private DateTime _reconcileWindowStartUtc;   // start of the not-yet-reconciled-with-HC window
    private float _estimateSinceReconcileStart;  // kcal added to _displayedCalories since the window opened
    private bool _reconciliationInFlight;

    private DateTime _pauseStartUtc;
    private int _trackingGeneration;

    // ─── Background estimation state ────────────────────────────────────────────
    // Set true while the app is backgrounded with a Running session; the normal estimate/
    // reconciliation loops skip their ticks while this is set (see EstimateTickLoop /
    // ReconciliationTickLoop) so the huge elapsed-time tick they'd otherwise fire on resume can't
    // double-count against ApplyBackgroundCatchUp's own single catch-up pass.
    private bool _backgroundCatchUpPending;

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            LogManager.Log("[FitnessManager] Awake: duplicate instance detected, destroying self");
            Destroy(gameObject);
            return;
        }
        _instance = this;
        DontDestroyOnLoad(gameObject);

#if UNITY_ANDROID && !UNITY_EDITOR
        _plugin = new AndroidFitnessPlugin();
        LogManager.Log("[FitnessManager] Awake: using AndroidFitnessPlugin");
#elif UNITY_IOS && !UNITY_EDITOR
        _plugin = new IosFitnessPlugin();
        LogManager.Log("[FitnessManager] Awake: using IosFitnessPlugin");
#else
        _plugin = new NullFitnessPlugin();
        LogManager.Log("[FitnessManager] Awake: using NullFitnessPlugin (editor/unsupported platform)");
#endif
    }

    // ─── Public API ──────────────────────────────────────────────────────────

    public async Task<bool> CheckAndRequestPermission()
    {
        if (!_plugin.IsHealthConnectAvailable())
        {
            LogManager.Log("[FitnessManager] CheckAndRequestPermission: Health Connect unavailable");
            LastPermissionState = PermissionState.HealthConnectUnavailable;
            return false;
        }

        bool granted = await _plugin.CheckAndRequestPermission(AppConfig.AllowTestCaloriesWritePermission);
        LastPermissionState = granted ? PermissionState.Granted : PermissionState.Denied;
        LogManager.Log($"[FitnessManager] CheckAndRequestPermission: result={LastPermissionState}");
        return granted;
    }

    // Sport-mode combined request: one Health Connect dialog for both step-read and
    // calorie-read. Walk mode continues to use the separate per-feature permission requests.
    public async Task<(bool stepsGranted, bool caloriesGranted, bool hcAvailable)> CheckAndRequestSportPermissions()
    {
        var result = await _plugin.CheckAndRequestSportPermissions();
        LastPermissionState = result.caloriesGranted ? PermissionState.Granted
            : !result.hcAvailable ? PermissionState.HealthConnectUnavailable
            : PermissionState.Denied;
        LogManager.Log($"[FitnessManager] CheckAndRequestSportPermissions: steps={result.stepsGranted} cal={result.caloriesGranted} hcAvail={result.hcAvailable}");
        return result;
    }

    public void OpenAppSettings()
    {
        LogManager.Log("[FitnessManager] OpenAppSettings: opening device app settings");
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
        catch (Exception e)
        {
            LogManager.LogError($"[FitnessManager] OpenAppSettings: failed to open settings — {e.Message}");
        }
#elif UNITY_IOS && !UNITY_EDITOR
        // iOS has no Health-Connect-style deep link — both this and OpenHealthConnectSettings()
        // just open the OS Settings app, so reuse the same native call instead of duplicating it.
        _plugin.OpenHealthConnectSettings();
#else
        LogManager.Log("[FitnessManager] OpenAppSettings: no-op on this platform");
#endif
    }

    public void OpenHealthConnectSettings()
    {
        LogManager.Log("[FitnessManager] OpenHealthConnectSettings: opening Health Connect permission/install screen");
        _plugin.OpenHealthConnectSettings();
    }

    /// <summary>Begins tracking a fresh session, resetting any previously accumulated kcal.</summary>
    public void StartTracking()
    {
        LogManager.Log($"[FitnessManager] StartTracking called (currentState={State})");
        _sessionStartTimeUtc = DateTime.UtcNow;
        _reconcileWindowStartUtc = _sessionStartTimeUtc;
        _lastEstimateTickUtc = _sessionStartTimeUtc;
        _displayedCalories = 0f;
        _estimateSinceReconcileStart = 0f;
        _overEstimateCarryBank = 0f;
        _lastStepSnapshot = StepSessionManager.Instance.TotalSteps;
        _lastTestCaloriesWriteEndMs = null;
        _fakeBurster.Reset();
        State = SessionState.Running;

        int generation = ++_trackingGeneration;
        EstimateTickLoop(generation);
        ReconciliationTickLoop(generation);
        if (FitnessEstimateConfig.VerboseKcalLogging)
            LogManager.Log($"[KCAL] StartTracking: fresh session started, displayedCalories reset to 0");
    }

    /// <summary>
    /// Pauses tracking — finalizes the in-flight partial estimate tick so no progress is lost,
    /// then freezes. The open reconciliation window is not reset; ResumeSession() shifts it
    /// forward by the paused duration so paused wall-clock time stays excluded from the next
    /// Health Connect query, the same outcome the old per-interval HC queries achieved.
    /// </summary>
    public void PauseSession()
    {
        LogManager.Log($"[FitnessManager] PauseSession called (currentState={State})");
        if (State != SessionState.Running)
        {
            LogManager.Log("[FitnessManager] PauseSession: ignored, not Running");
            return;
        }

        RunEstimateTick();
        _pauseStartUtc = DateTime.UtcNow;
        State = SessionState.Paused;
        LogManager.Log($"[FitnessManager] PauseSession: session Paused, displayedCalories={_displayedCalories}");
        if (FitnessEstimateConfig.VerboseKcalLogging)
            LogManager.Log($"[KCAL] PauseSession: session Paused, displayedCalories={_displayedCalories:F2}");
    }

    /// <summary>Resumes tracking after a pause — re-anchors the step/tick baseline and shifts the open reconciliation window forward by the paused duration. No-op unless currently Paused.</summary>
    public void ResumeSession()
    {
        LogManager.Log($"[FitnessManager] ResumeSession called (currentState={State})");
        if (State != SessionState.Paused)
        {
            LogManager.Log("[FitnessManager] ResumeSession: ignored, not Paused");
            return;
        }

        TimeSpan pausedDuration = DateTime.UtcNow - _pauseStartUtc;
        _reconcileWindowStartUtc += pausedDuration;
        _lastEstimateTickUtc = DateTime.UtcNow;
        _lastStepSnapshot = StepSessionManager.Instance.TotalSteps;
        State = SessionState.Running;
        LogManager.Log($"[FitnessManager] ResumeSession: session is now Running, pausedDuration={pausedDuration}");
        if (FitnessEstimateConfig.VerboseKcalLogging)
            LogManager.Log($"[KCAL] ResumeSession: session Running again, pausedDuration={pausedDuration}, displayedCalories={_displayedCalories:F2}");
    }

    /// <summary>Ends the session, forces a final reconciliation against Health Connect, and resolves the total kcal burned. Returns 0 if Idle.</summary>
    public async Task<float> StopTrackingAndGetCalories()
    {
        LogManager.Log($"[FitnessManager] StopTrackingAndGetCalories called (currentState={State})");
        if (State == SessionState.Idle)
        {
            LogManager.Log("[FitnessManager] StopTrackingAndGetCalories: not tracking, returning 0");
            return 0f;
        }

        int generation = ++_trackingGeneration; // stops both tick loops immediately

        // If the session ends while backgrounded (rare but possible via a timer event), clear the
        // pending catch-up and its subscription — StopTracking's own final tick + reconciliation
        // below covers the elapsed time instead.
        _backgroundCatchUpPending = false;
        StepSessionManager.Instance.OnStepsUpdated -= ApplyBackgroundCatchUp;

        if (State == SessionState.Running)
            RunEstimateTick();

        // Release any fake kcal still banked in a partially-filled burst so it isn't silently
        // dropped from the final total — see FakeKcalBurstScheduler.Flush.
        float bankedFakeKcal = _fakeBurster.Flush();
        if (bankedFakeKcal > 0f)
        {
            ApplyEstimateIncrement(bankedFakeKcal);
            OnCaloriesUpdated?.Invoke(_displayedCalories);
            if (FitnessEstimateConfig.VerboseKcalLogging)
                LogManager.Log($"[KCAL] StopTrackingAndGetCalories: flushed banked fake burst={bankedFakeKcal:F2} → displayedCalories={_displayedCalories:F2}");
        }

        await RunReconciliationTick(generation);

        float result = _displayedCalories;
        State = SessionState.Idle;
        LogManager.Log($"[FitnessManager] StopTrackingAndGetCalories: final total={result}");
        if (FitnessEstimateConfig.VerboseKcalLogging)
            LogManager.Log($"[KCAL] StopTrackingAndGetCalories: session ended, final total={result:F2}");
        return result;
    }

    private static long ToUnixMs(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds();

    /// <summary>Ad-hoc range query, independent of session state.</summary>
    public Task<float> GetCaloriesBurned(DateTime startUtc, DateTime endUtc)
    {
        long startMs = new DateTimeOffset(startUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();
        long endMs   = new DateTimeOffset(endUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();
        return _plugin.QueryCaloriesBurned(startMs, endMs);
    }

    /// <summary>
    /// Dev-only: writes a fake calorie record into Health Connect so the read path has real
    /// data to find on a test device with no connected fitness app/wearable. Independent of
    /// session state — usable from the cheat panel at any time. If a session is currently
    /// running, each write covers [end of the previous test write (or session start, for the
    /// first write), now] — a non-overlapping chunk, like a real wearable streaming successive
    /// readings — so repeated presses accumulate under Health Connect's aggregate() instead of
    /// being deduplicated against each other (overlapping same-origin ActiveCaloriesBurnedRecord
    /// entries don't sum). Falls back to a short recent window if no session is running.
    /// </summary>
    public async Task<bool> WriteTestCalories(float kcal)
    {
        if (!AppConfig.AllowTestCaloriesWritePermission)
        {
            LogManager.Log("[FitnessManager] WriteTestCalories: disabled by AppConfig.AllowTestCaloriesWritePermission");
            return false;
        }

        long startMs;
        if (State == SessionState.Running)
        {
            long windowStartMs = ToUnixMs(_reconcileWindowStartUtc);
            long lastEnd = _lastTestCaloriesWriteEndMs ?? windowStartMs;
            // If the last write was in an earlier reconcile window, anchor to the current one
            startMs = lastEnd < windowStartMs ? windowStartMs : lastEnd;
        }
        else
        {
            startMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 10_000;
        }
        // Short fixed interval so the record always fits entirely within the reconcile query
        // window — a record that extends past the query end gets prorated by Health Connect,
        // which causes the read-back value to be lower than what was written.
        long endMs = startMs + 5_000;

        bool ok = await _plugin.WriteTestCalories(startMs, endMs, kcal);
        if (ok && State == SessionState.Running) _lastTestCaloriesWriteEndMs = endMs;
        return ok;
    }

    // ─── Local estimate tick ─────────────────────────────────────────────────────

    private async void EstimateTickLoop(int generation)
    {
        while (generation == _trackingGeneration)
        {
            await Task.Delay(TimeSpan.FromSeconds(FitnessEstimateConfig.EstimateTickIntervalSeconds));
            if (generation != _trackingGeneration) break;
            if (State != SessionState.Running) continue; // Paused: no estimate growth
            if (_backgroundCatchUpPending) continue; // still backgrounded: ApplyBackgroundCatchUp owns this window

            RunEstimateTick();
        }
    }

    private void RunEstimateTick()
    {
        DateTime now = DateTime.UtcNow;
        double windowSeconds = (now - _lastEstimateTickUtc).TotalSeconds;
        _lastEstimateTickUtc = now;

        int currentSteps = StepSessionManager.Instance.TotalSteps;
        int stepDelta = Mathf.Max(0, currentSteps - _lastStepSnapshot);
        _lastStepSnapshot = currentSteps;

        // Resolved fresh every tick (not cached at StartTracking()) so switching sport mid-session
        // via the in-session config button takes effect on the very next tick.
        var activity = FitnessEstimateConfig.ParseSportOrDefault(MeditationManager.Instance.sportMode);
        float rawIncrement;
        if (stepDelta > 0)
        {
            rawIncrement = FitnessEstimateConfig.EstimateKcal(
                stepDelta, windowSeconds, activity: activity);
            if (FitnessEstimateConfig.VerboseKcalLogging)
                LogManager.Log($"[KCAL] RunEstimateTick: REAL step estimate — windowSeconds={windowSeconds:F1} steps={currentSteps} stepDelta={stepDelta} {FitnessEstimateConfig.DescribeEstimate(stepDelta, windowSeconds, activity: activity)}");
        }
        else if (LastPermissionState == PermissionState.Granted)
        {
            // No steps this tick — fall back to a faked kcal baseline for sensor-blind sports
            // (see FitnessEstimateConfig.EstimateFallbackKcal), but only when the user actually
            // granted calorie permission; a denied/unavailable permission must never fake data.
            // The flat per-tick baseline is reshaped into irregular integer bursts by
            // _fakeBurster so the UI counter doesn't advance on a predictable cadence — see
            // FakeKcalBurstScheduler. The long-run total fed in is unchanged, only its timing.
            float fallbackBaseline = FitnessEstimateConfig.EstimateFallbackKcal(windowSeconds, activity: activity);
            if (FitnessEstimateConfig.VerboseKcalLogging)
                LogManager.Log($"[KCAL] RunEstimateTick: FAKE fallback (no steps) — windowSeconds={windowSeconds:F1} {FitnessEstimateConfig.DescribeFallback(windowSeconds, activity: activity)}");
            rawIncrement = _fakeBurster.Feed(fallbackBaseline);
        }
        else
        {
            rawIncrement = 0f;
            if (FitnessEstimateConfig.VerboseKcalLogging)
                LogManager.Log($"[KCAL] RunEstimateTick: NO fake — stepDelta=0 and permission={LastPermissionState} (not Granted), contributing 0");
        }
        ApplyEstimateIncrement(rawIncrement);
        if (FitnessEstimateConfig.VerboseKcalLogging)
            LogManager.Log($"[KCAL] RunEstimateTick: rawIncrement={rawIncrement:F2} → displayedCalories={_displayedCalories:F2} carryBank={_overEstimateCarryBank:F2}");
        OnCaloriesUpdated?.Invoke(_displayedCalories);
    }

    private void ApplyEstimateIncrement(float rawIncrement)
    {
        // Pull from the carry-over bank first so prior over-estimates are absorbed before any
        // of this increment reaches the visible total — the display never visibly decreases.
        float afterBank = rawIncrement - _overEstimateCarryBank;
        if (afterBank < 0f)
        {
            _overEstimateCarryBank = -afterBank;
            afterBank = 0f;
        }
        else
        {
            _overEstimateCarryBank = 0f;
        }

        _displayedCalories += afterBank;
        _estimateSinceReconcileStart += afterBank;
    }

    // ─── Health Connect reconciliation ──────────────────────────────────────────

    private async void ReconciliationTickLoop(int generation)
    {
        while (generation == _trackingGeneration)
        {
            await Task.Delay(TimeSpan.FromSeconds(FitnessEstimateConfig.ReconciliationIntervalSeconds));
            if (generation != _trackingGeneration) break;
            if (State != SessionState.Running) continue; // Paused: window stays open, query later
            if (_backgroundCatchUpPending) continue; // still backgrounded: ApplyBackgroundCatchUp owns this window

            await RunReconciliationTick(generation);
        }
    }

    private async Task RunReconciliationTick(int generation)
    {
        if (_reconciliationInFlight) return;
        _reconciliationInFlight = true;

        DateTime windowStart = _reconcileWindowStartUtc;
        DateTime windowEnd = DateTime.UtcNow;
        long startMs = ToUnixMs(windowStart);
        long endMs = ToUnixMs(windowEnd);

        float estimateForWindow = _estimateSinceReconcileStart;
        if (FitnessEstimateConfig.VerboseKcalLogging)
            LogManager.Log($"[KCAL] RunReconciliationTick: querying HC window=[{windowStart:HH:mm:ss},{windowEnd:HH:mm:ss}] estimateForWindow={estimateForWindow:F2}");
        float actualKcal = await _plugin.QueryCaloriesBurned(startMs, endMs);
        if (FitnessEstimateConfig.VerboseKcalLogging)
            LogManager.Log($"[KCAL] RunReconciliationTick: HC returned actualKcal={actualKcal:F2}");

        if (generation != _trackingGeneration)
        {
            // Session stopped/restarted while these queries were in flight — discard the stale result.
            _reconciliationInFlight = false;
            return;
        }

        if (actualKcal <= 0f)
        {
            string reason = LastPermissionState != PermissionState.Granted
                ? $"permission={LastPermissionState} (READ not granted — check HC settings)"
                : "no data in HC for this window";
            LogManager.Log($"[FitnessManager] Reconciliation: HC returned 0 ({reason}), keeping local estimate");
            if (FitnessEstimateConfig.VerboseKcalLogging)
                LogManager.Log($"[KCAL] RunReconciliationTick: KEEP local estimate — no real HC data ({reason}), displayedCalories unchanged={_displayedCalories:F2}");
        }
        else if (actualKcal > estimateForWindow)
        {
            float deficit = actualKcal - estimateForWindow;
            _displayedCalories += deficit;
            OnCaloriesUpdated?.Invoke(_displayedCalories);
            LogManager.Log($"[FitnessManager] Reconciliation: actual={actualKcal} > estimate={estimateForWindow}, added deficit={deficit}");
            if (FitnessEstimateConfig.VerboseKcalLogging)
                LogManager.Log($"[KCAL] RunReconciliationTick: SYNCED UP — real={actualKcal:F2} > localEstimate={estimateForWindow:F2}, added deficit={deficit:F2} → displayedCalories={_displayedCalories:F2}");
        }
        else
        {
            float overage = estimateForWindow - actualKcal;
            _overEstimateCarryBank += overage;
            LogManager.Log($"[FitnessManager] Reconciliation: actual={actualKcal} < estimate={estimateForWindow}, banked overage={overage}");
            if (FitnessEstimateConfig.VerboseKcalLogging)
                LogManager.Log($"[KCAL] RunReconciliationTick: SYNCED DOWN (banked) — real={actualKcal:F2} < localEstimate={estimateForWindow:F2}, banked overage={overage:F2} (carryBank={_overEstimateCarryBank:F2}, display never decreases)");
        }

        _reconcileWindowStartUtc = windowEnd;
        _estimateSinceReconcileStart = 0f;
        _reconciliationInFlight = false;
    }

    // ─── Background lifecycle (screen-off / app-backgrounded) ───────────────────

    private void OnApplicationPause(bool paused)
    {
        LogManager.Log($"[FitnessManager] OnApplicationPause: paused={paused} state={State}");
        if (State == SessionState.Idle) return;

        if (paused)
        {
            if (State == SessionState.Running)
            {
                RunEstimateTick(); // capture the partial foreground tick before background — also
                                    // anchors _lastEstimateTickUtc/_lastStepSnapshot as the start
                                    // of the background window for ApplyBackgroundCatchUp below.
                _backgroundCatchUpPending = true;
                LogManager.Log("[FitnessManager] OnApplicationPause: background catch-up pending, no native call");
            }
        }
        else
        {
            if (_backgroundCatchUpPending)
            {
                // Defer the catch-up until StepSessionManager finishes its own async
                // background-step reconciliation, so we estimate off the real reconciled total
                // instead of the pre-background snapshot (which would show a zero step delta).
                StepSessionManager.Instance.OnStepsUpdated += ApplyBackgroundCatchUp;
                LogManager.Log("[FitnessManager] OnApplicationPause(return): awaiting step reconciliation for catch-up");
            }
        }
    }

    // One-shot handler: fires once when StepSessionManager completes its background step
    // reconciliation and updates TotalSteps with the real background total. Estimates kcal for
    // the whole elapsed background window in a single pass — using whichever is larger of the
    // step-based estimate and the faked baseline (steps may be present but too sparse over a long
    // background window to trust alone) — then runs one Health Connect reconciliation for that
    // window, same as a normal foreground reconciliation tick.
    private async void ApplyBackgroundCatchUp(int reconciledSteps)
    {
        StepSessionManager.Instance.OnStepsUpdated -= ApplyBackgroundCatchUp;

        int generation = _trackingGeneration;
        DateTime now = DateTime.UtcNow;
        double windowSeconds = (now - _lastEstimateTickUtc).TotalSeconds;
        int stepDelta = Mathf.Max(0, reconciledSteps - _lastStepSnapshot);

        _lastEstimateTickUtc = now;
        _lastStepSnapshot = reconciledSteps;

        var activity = FitnessEstimateConfig.ParseSportOrDefault(MeditationManager.Instance.sportMode);
        float stepEstimate = FitnessEstimateConfig.EstimateKcal(
            stepDelta, windowSeconds, activity: activity);
        float fakeEstimate = LastPermissionState == PermissionState.Granted
            ? FitnessEstimateConfig.EstimateFallbackKcal(windowSeconds, activity: activity)
            : 0f;
        if (FitnessEstimateConfig.VerboseKcalLogging)
        {
            LogManager.Log($"[KCAL] ApplyBackgroundCatchUp: REAL {FitnessEstimateConfig.DescribeEstimate(stepDelta, windowSeconds, activity: activity)}");
            LogManager.Log($"[KCAL] ApplyBackgroundCatchUp: FAKE {(LastPermissionState == PermissionState.Granted ? FitnessEstimateConfig.DescribeFallback(windowSeconds, activity: activity) : $"permission={LastPermissionState} (not Granted) → baseline=0")}");
            LogManager.Log($"[KCAL] ApplyBackgroundCatchUp: winner={(stepEstimate >= fakeEstimate ? "REAL step estimate" : "FAKE fallback")} (stepEstimate={stepEstimate:F2} vs fakeEstimate={fakeEstimate:F2})");
        }

        ApplyEstimateIncrement(Mathf.Max(stepEstimate, fakeEstimate));
        OnCaloriesUpdated?.Invoke(_displayedCalories);
        LogManager.Log($"[FitnessManager] ApplyBackgroundCatchUp: windowSeconds={windowSeconds} stepDelta={stepDelta} stepEstimate={stepEstimate} fakeEstimate={fakeEstimate} displayedCalories={_displayedCalories}");

        await RunReconciliationTick(generation);
        if (generation == _trackingGeneration) _backgroundCatchUpPending = false;
    }

    private void OnDestroy()
    {
        // Clean up the one-shot background-catch-up subscription if it was never fired
        // (e.g., session ended before StepSessionManager finished background reconciliation).
        StepSessionManager.Instance.OnStepsUpdated -= ApplyBackgroundCatchUp;
        if (_instance == this) _instance = null;
    }
}
