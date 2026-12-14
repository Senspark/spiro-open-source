using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Spiro.Shared
{
    /// <summary>
    /// Diagnostic-only timer for investigating the splash-screen boot time: logs milliseconds
    /// elapsed since process start (t=0) at each major boot step, so a logcat/console pull shows
    /// exactly which step is slow before the first scene (Home) becomes visible.
    /// Safe to delete once the boot-time investigation is done.
    /// </summary>
    public static class StartupTimer
    {
        private static readonly Stopwatch _stopwatch = new Stopwatch();

        // AfterAssembliesLoaded is the earliest RuntimeInitializeOnLoadMethod stage Unity offers,
        // so this is as close to "app process start" as script code can observe.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void Begin()
        {
            _stopwatch.Restart();
            LogManager.Log("[STARTUP] 0 Assemblies loaded");
        }

        public static void Log(string step) =>
            LogManager.Log($"[STARTUP] {_stopwatch.ElapsedMilliseconds} {step}");
    }
}
