using System.IO;
using UnityEngine;

/// <summary>
/// Writes all LogManager.Log/Warning/Error output to a file for external monitoring.
/// Attach to any persistent GameObject or use [RuntimeInitializeOnLoadMethod].
/// </summary>
public class FileLogger : MonoBehaviour
{
    // private static readonly string LogPath = Path.Combine(Application.persistentDataPath, "unity_runtime.log");
    // private static StreamWriter writer;
    //
    // [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    // static void Init()
    // {
    //     AutoBugReporter.Track("API FileLogger.Init");
    //     try
    //     {
    //         writer = new StreamWriter(LogPath, false) { AutoFlush = true };
    //         writer.WriteLine($"=== Unity Runtime Log — {System.DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");
    //         Application.logMessageReceived += OnLog;
    //         Application.quitting += () =>
    //         {
    //             Application.logMessageReceived -= OnLog;
    //             writer?.Close();
    //             writer = null;
    //         };
    //     }
    //     catch (System.Exception ex)
    //     {
    //         AutoBugReporter.ReportError("FileLogger.Init", ex);
    //     }
    // }
    //
    // static void OnLog(string message, string stackTrace, LogType type)
    // {
    //     if (writer == null) return;
    //     string prefix = type switch
    //     {
    //         LogType.Error => "ERROR",
    //         LogType.Warning => "WARN",
    //         LogType.Exception => "EXCEPTION",
    //         _ => "INFO"
    //     };
    //     writer.WriteLine($"[{prefix}] {message}");
    //     if (type == LogType.Exception)
    //         writer.WriteLine(stackTrace);
    // }
}
