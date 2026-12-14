using System.Collections;
using System.Collections.Generic;
using Spiro.Shared;
using UnityEngine;

/// <summary>
/// Periodic funnel tracker: once per minute reports which scene the user is on and which
/// feature they are using, under the key <c>t_funnel_{minute}</c>. The minute counter resets
/// whenever the scene changes, so <c>_currentMin</c> means "minutes spent on the current scene".
///
/// Accessible from anywhere via <see cref="Instance"/> — lazily creates its own persistent
/// GameObject on first access, no scene/prefab wiring needed.
/// </summary>
public class FunnelTrackingService : MonoBehaviour
{
    /// <summary>Production tick rate — one funnel event per minute, matching the t_funnel_{minute} keys.</summary>
    public const float DefaultTrackingIntervalSeconds = 60f;
    // Bounds for the cheat-driven override, so a typo can't spam Firebase (too low) or silently
    // disable tracking for the whole session (too high).
    public const float MinTrackingIntervalSeconds = 1f;
    public const float MaxTrackingIntervalSeconds = 3600f;
    // Minutes 1..MaxTrackedMinutes get their own key (t_funnel_1 … t_funnel_30); anything past
    // that is folded into OverflowKeyName so the event-name space stays bounded.
    private const int MaxTrackedMinutes = 30;
    private const string OverflowKeyName = "t_funnel_x";
    // Reported in place of an empty feature so every tick carries a readable feature_name and the
    // "no feature set" case is queryable in Firebase instead of showing up as a blank value.
    private const string NoFeatureName = "none";

    private static FunnelTrackingService _instance;

    public static FunnelTrackingService Instance
    {
        get
        {
            if (_instance != null) return _instance;

            var go = new GameObject("[FunnelTrackingService]");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<FunnelTrackingService>();
            return _instance;
        }
    }

    /// <summary>
    /// Creates the service (and starts the tracking loop via <see cref="Awake"/>). Called once
    /// from <c>LoadingSceneManager.BootAsync</c> so it exists before every other service; later
    /// callers just use <see cref="Instance"/>. Safe to call more than once.
    /// </summary>
    public static void Init()
    {
        if (_instance != null) return;
        _ = Instance;
    }

    private string _sceneName;
    private string _featureName;

    private int _currentMin;

    private float _trackingIntervalSeconds = DefaultTrackingIntervalSeconds;

    private Coroutine _trackingLoop;

    /// <summary>
    /// Seconds between funnel ticks. <see cref="DefaultTrackingIntervalSeconds"/> in normal play;
    /// the DEV cheat "Funnel Tracking Interval" lowers it so a tester doesn't wait a minute per event.
    /// </summary>
    public float TrackingIntervalSeconds => _trackingIntervalSeconds;

    /// <summary>
    /// Override the tick rate, clamped to [<see cref="MinTrackingIntervalSeconds"/>,
    /// <see cref="MaxTrackingIntervalSeconds"/>]. Restarts the loop so the new rate applies right
    /// away instead of after the in-flight wait; the minute counter and current scene are untouched.
    /// </summary>
    /// <returns>The clamped value actually applied.</returns>
    public float SetTrackingInterval(float seconds)
    {
        var clamped = Mathf.Clamp(seconds, MinTrackingIntervalSeconds, MaxTrackingIntervalSeconds);
        if (Mathf.Approximately(clamped, _trackingIntervalSeconds)) return clamped;

        _trackingIntervalSeconds = clamped;

        if (_trackingLoop != null)
        {
            StopTracking();
            TrackingEvent();
        }

        return clamped;
    }

    private string keyName => $"t_funnel_{_currentMin}";

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }

        _sceneName = "";
        _featureName = "";
        _instance = this;
        TrackingEvent();
    }

    private void OnDestroy()
    {
        if (_instance == this) _instance = null;
    }

    public void SetSceneName(string sceneName)
    {
        if (sceneName != null && _sceneName == sceneName)
        {
            return;
        }

        _sceneName = sceneName;
        _featureName = "";
    }

    public void SetFeatureName(string featureName)
    {
        if (UserService.Instance.TutorialMainState == TutorialMainState.Done)
        {
            _featureName = featureName;
        }
        else
        {
            if (featureName.Length == 0)
            {
                _featureName = UserService.Instance.TutorialV2SubState != TutorialV2SubState.Done ? "tutorial_premium" : "tutorial_free";
            }
            else
            {
                _featureName = UserService.Instance.TutorialV2SubState != TutorialV2SubState.Done  ? $"{featureName}_tutorial_premium" : $"{featureName}_tutorial_free";
            }
        }
    }

    /// <summary>Starts the periodic tracking loop. Safe to call more than once — only one loop runs.</summary>
    private void TrackingEvent()
    {
        if (_trackingLoop != null) return;
        _trackingLoop = StartCoroutine(TrackingLoop());
    }

    /// <summary>Stops the periodic tracking loop.</summary>
    private void StopTracking()
    {
        if (_trackingLoop == null) return;
        StopCoroutine(_trackingLoop);
        _trackingLoop = null;
    }

    private IEnumerator TrackingLoop()
    {
        // Realtime so a paused game (timeScale = 0) still counts toward the funnel. Built per
        // iteration rather than hoisted, so a mid-session interval change is picked up here too —
        // SetTrackingInterval also restarts the loop to drop the wait already in flight.
        while (true)
        {
            yield return new WaitForSecondsRealtime(_trackingIntervalSeconds);
            _currentMin++;
            Track();
        }
    }

    private void Track()
    {
        if (string.IsNullOrEmpty(_sceneName)) return;

        // LogManager.LogError(_currentMin <= 30
        //     ? $"[FunnelTrackingService] {keyName} scene_name={_sceneName} feature_name={_featureName}"
        //     : $"[FunnelTrackingService] t_funnel_x scene_name={_sceneName} feature_name={_featureName} duration{_currentMin}");

        bool isOverflow = _currentMin > MaxTrackedMinutes;
        string eventName = isOverflow ? OverflowKeyName : keyName;

        var parameters = new Dictionary<string, object>
        {
            { "scene_name",   _sceneName },
            { "feature_name", string.IsNullOrEmpty(_featureName) ? NoFeatureName : _featureName },
        };
        // Past the per-minute key range everything collapses into one key, so the minute count
        // rides along as a param instead of in the name.
        if (isOverflow) parameters["duration"] = _currentMin;

        AnalyticsManager.Instance?.LogEvent(eventName, parameters);
    }
}
