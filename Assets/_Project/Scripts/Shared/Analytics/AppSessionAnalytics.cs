using System.Collections.Generic;
using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Fires the <c>app_closed</c> event that closes the <c>app_open</c> funnel.
    ///
    /// A "session" here is the app's full foreground lifetime: it starts when the app is opened
    /// and ends only when the app is quit — backgrounding (home button, app switcher) does not end
    /// it. Without this event there is no way to tell an open that led to a meditation from an open
    /// the user immediately abandoned — the single most useful retention split for this app.
    ///
    /// Bootstrapped automatically from <see cref="AnalyticsManager"/> — no scene/prefab wiring
    /// needed, mirroring how SaveManagerLifecycle attaches itself.
    /// </summary>
    internal sealed class AppSessionAnalytics : MonoBehaviour
    {
        private static AppSessionAnalytics _instance;

        private float _sessionStart;
        private int   _screensVisited;
        private int   _meditationsCompleted;
        private bool  _ended;

        /// <summary>Called by MeditateController whenever a session finishes (timer or user-ended),
        /// so app_closed can report whether this app open actually produced a meditation.</summary>
        public static void NotifyMeditationCompleted()
        {
            if (_instance != null) _instance._meditationsCompleted++;
        }

        public static void Bootstrap()
        {
            if (_instance != null) return;
            var go = new GameObject("[AppSessionAnalytics]");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideInHierarchy;
            _instance = go.AddComponent<AppSessionAnalytics>();
        }

        private void Awake()
        {
            _instance              = this;
            _sessionStart          = Time.realtimeSinceStartup;
            _screensVisited        = 0;
            _meditationsCompleted  = 0;
            _ended                 = false;
            ScenePrefabNavigator.OnSceneChanged += HandleSceneChanged;
        }

        private void OnDestroy()
        {
            ScenePrefabNavigator.OnSceneChanged -= HandleSceneChanged;
            if (_instance == this) _instance = null;
        }

        private void HandleSceneChanged(string sceneName) => _screensVisited++;

        private void OnApplicationQuit()
        {
            // Some platforms can invoke OnApplicationQuit more than once — only log the first.
            if (_ended) return;
            _ended = true;

            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.AppClosed, new Dictionary<string, object>
            {
                { "duration",        Mathf.RoundToInt(Time.realtimeSinceStartup - _sessionStart) },
                { "screens_visited", _screensVisited },
                { "meditated",       _meditationsCompleted > 0 },
                { "meditate_count",  _meditationsCompleted },
            });
        }
    }
}
