#if UNITY_EDITOR
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

// Shared helpers for TMP project-wide scan tools (TmpAutoSizeScanner, TmpTextContentScanner,
// Localization's LocalizedTextAttacher). Kept dependency-free from any single tool's data model
// so all of them can use it.
public static class TmpProjectScanUtility
{
    public static bool HasUnsavedDirtyScenes()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            if (SceneManager.GetSceneAt(i).isDirty)
                return true;
        }
        return false;
    }

    // Best-effort clean-tree check for any tool that rewrites .unity/.prefab files across the
    // project (originally TmpAutoSizeScanner-only — plan §9.1 — hoisted here so LocalizedTextAttacher
    // shares the same implementation). If git isn't available or the check fails for any reason,
    // we warn and let the caller proceed rather than hard-blocking on tooling issues.
    public static string GetGitDirtyReason()
    {
        try
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            var psi = new ProcessStartInfo("git", "status --porcelain")
            {
                WorkingDirectory = projectRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null)
            {
                Debug.LogWarning("[TmpProjectScanUtility] Could not start git, proceeding without the clean-tree check.");
                return null;
            }

            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);

            if (process.ExitCode != 0)
            {
                Debug.LogWarning("[TmpProjectScanUtility] git status returned a non-zero exit code, proceeding without the clean-tree check.");
                return null;
            }

            if (!string.IsNullOrWhiteSpace(output))
            {
                return "Working tree is not clean. Commit or stash your changes before running Apply, " +
                       "so the changes this tool makes to .unity/.prefab files are reviewable as their own diff.";
            }

            return null;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[TmpProjectScanUtility] git status check failed ({e.Message}), proceeding without the clean-tree check.");
            return null;
        }
    }

    public static string GetHierarchyPath(Transform t)
    {
        var sb = new StringBuilder(t.name);
        for (var p = t.parent; p != null; p = p.parent)
            sb.Insert(0, p.name + "/");
        return sb.ToString();
    }

    public static string EscapeCsv(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains(",") || value.Contains("\"") || value.Contains("\n"))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }
}
#endif
