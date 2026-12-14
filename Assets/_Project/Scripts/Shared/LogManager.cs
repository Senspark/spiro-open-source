using System.Runtime.CompilerServices;
using System.IO;
using UnityEngine;

/// <summary>
/// Centralized logger. Set IsEnabled = false to silence all output.
/// Format: [LOG | File.cs:42 MethodName] message
/// </summary>
public static class LogManager
{
    public static bool IsEnabled = true;

    public static void Log(string message,
        [CallerFilePath] string file = "", [CallerMemberName] string member = "", [CallerLineNumber] int line = 0)
    {
        if (!IsEnabled) return;
        Debug.Log(Format("LOG", message, file, member, line));
    }

    public static void LogWarning(string message,
        [CallerFilePath] string file = "", [CallerMemberName] string member = "", [CallerLineNumber] int line = 0)
    {
        if (!IsEnabled) return;
        Debug.LogWarning(Format("WRN", message, file, member, line));
    }

    public static void LogError(string message,
        [CallerFilePath] string file = "", [CallerMemberName] string member = "", [CallerLineNumber] int line = 0)
    {
        if (!IsEnabled) return;
        Debug.LogError(Format("ERR", message, file, member, line));
    }

    private static string Format(string level, string message, string file, string member, int line)
    {
        string fileName = Path.GetFileName(file);
        return $"[{level} | {fileName}:{line} {member}] {message}";
    }
}
