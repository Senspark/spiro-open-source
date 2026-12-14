#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Spiro.Localization;

// Menu-item entry points for the localization Editor tooling. User-invoked only — nothing here
// runs automatically. See docs/localization.md.
public static class LocalizationEditorWindow
{
    [MenuItem("Tools/Localization/Generate en.json (Dry Run)")]
    public static void MenuGenerateEnJsonDryRun()
    {
        var map = LocalizationBakeTool.BuildEnglishMap(out var warnings, out var abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("Localization — Generate en.json", abortReason, "OK");
            return;
        }

        Debug.Log($"[LocalizationBakeTool] Dry run: {map.Count} unique key(s) would be written to en.json.");
        foreach (var warning in warnings)
            Debug.LogWarning($"[LocalizationBakeTool] {warning}");

        EditorUtility.DisplayDialog("Localization — Generate en.json",
            $"{map.Count} unique key(s) found.\n{warnings.Count} warning(s) (see Console).\n\nNo file written yet — use \"Generate en.json (Write File)\" to save.",
            "OK");
    }

    [MenuItem("Tools/Localization/Generate en.json (Write File)")]
    public static void MenuGenerateEnJsonWriteFile()
    {
        var map = LocalizationBakeTool.BuildEnglishMap(out var warnings, out var abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("Localization — Generate en.json", abortReason, "OK");
            return;
        }

        foreach (var warning in warnings)
            Debug.LogWarning($"[LocalizationBakeTool] {warning}");

        var defaultDir = Path.GetDirectoryName(LocalizationBakeTool.DefaultOutputPath);
        if (!string.IsNullOrEmpty(defaultDir) && !Directory.Exists(defaultDir))
            Directory.CreateDirectory(defaultDir);

        var path = EditorUtility.SaveFilePanel("Save en.json", defaultDir, "en.json", "json");
        if (string.IsNullOrEmpty(path)) return;

        LocalizationBakeTool.WriteJson(map, path);
        Debug.Log($"[LocalizationBakeTool] Wrote {map.Count} key(s) to {path}.");
        EditorUtility.RevealInFinder(path);
    }

    [MenuItem("Tools/Localization/Attach LocalizedText (Dry Run)")]
    public static void MenuAttachDryRun()
    {
        var results = LocalizedTextAttacher.Run(applyFix: false, out var abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("Localization — Attach LocalizedText", abortReason, "OK");
            return;
        }

        ReportAttachCounts(results, applied: false);
    }

    [MenuItem("Tools/Localization/Attach LocalizedText (Apply)")]
    public static void MenuAttachApply()
    {
        var dryRun = LocalizedTextAttacher.Run(applyFix: false, out var abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("Localization — Attach LocalizedText", abortReason, "OK");
            return;
        }

        int toAttach = dryRun.Count(e => e.notes == "Would attach LocalizedText.");
        if (toAttach == 0)
        {
            EditorUtility.DisplayDialog("Localization — Attach LocalizedText", "No components need LocalizedText attached — everything is already covered.", "OK");
            return;
        }

        bool confirmed = EditorUtility.DisplayDialog(
            "Localization — Attach LocalizedText",
            $"{toAttach} TMP component(s) will get a LocalizedText component added.\n\n" +
            "This rewrites .unity/.prefab files across the project. Continue?",
            "Apply", "Cancel");
        if (!confirmed) return;

        var appliedResults = LocalizedTextAttacher.Run(applyFix: true, out abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("Localization — Attach LocalizedText", abortReason, "OK");
            return;
        }

        ReportAttachCounts(appliedResults, applied: true);
    }

    [MenuItem("Tools/Localization/Backfill LocalizedText Keys (Dry Run)")]
    public static void MenuBackfillKeysDryRun()
    {
        var results = LocalizedTextKeyBackfill.Run(applyFix: false, out var abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("Localization — Backfill LocalizedText Keys", abortReason, "OK");
            return;
        }

        ReportBackfillCounts(results, applied: false);
    }

    [MenuItem("Tools/Localization/Backfill LocalizedText Keys (Apply)")]
    public static void MenuBackfillKeysApply()
    {
        var dryRun = LocalizedTextKeyBackfill.Run(applyFix: false, out var abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("Localization — Backfill LocalizedText Keys", abortReason, "OK");
            return;
        }

        int toBackfill = dryRun.Count(e => e.notes != null && e.notes.StartsWith("Would backfill"));
        if (toBackfill == 0)
        {
            EditorUtility.DisplayDialog("Localization — Backfill LocalizedText Keys", "No components need a key backfilled — everything is already covered or has no match.", "OK");
            return;
        }

        bool confirmed = EditorUtility.DisplayDialog(
            "Localization — Backfill LocalizedText Keys",
            $"{toBackfill} LocalizedText component(s) will get their localizationKey field filled in.\n\n" +
            "This rewrites .unity/.prefab files across the project. Continue?",
            "Apply", "Cancel");
        if (!confirmed) return;

        var appliedResults = LocalizedTextKeyBackfill.Run(applyFix: true, out abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("Localization — Backfill LocalizedText Keys", abortReason, "OK");
            return;
        }

        ReportBackfillCounts(appliedResults, applied: true);
    }

    [MenuItem("Tools/Localization/Run Self-Test")]
    public static void MenuRunSelfTest()
    {
        var passed = LocalizationService.RunSelfTest();
        EditorUtility.DisplayDialog("Localization — Self-Test",
            passed ? "All checks passed — see Console for detail." : "One or more checks FAILED — see Console for detail.",
            "OK");
    }

    private static void ReportAttachCounts(System.Collections.Generic.List<TmpTextContentEntry> results, bool applied)
    {
        int already = results.Count(e => e.notes == "Already has LocalizedText.");
        int attachedOrWould = results.Count(e => e.notes == "Attached LocalizedText." || e.notes == "Would attach LocalizedText.");
        int skippedNested = results.Count(e => e.isNestedPrefabInstance);

        var verb = applied ? "Attached" : "Would attach";
        var message = $"{verb} to {attachedOrWould} component(s). {already} already had it. {skippedNested} skipped (nested prefab instance).";
        Debug.Log($"[LocalizedTextAttacher] {message}");
        EditorUtility.DisplayDialog("Localization — Attach LocalizedText", message, "OK");
    }

    private static void ReportBackfillCounts(System.Collections.Generic.List<LocalizedTextKeyBackfillEntry> results, bool applied)
    {
        int backfilledOrWould = results.Count(e => e.notes != null && (e.notes.StartsWith("Backfilled") || e.notes.StartsWith("Would backfill")));
        int alreadyHadKey = results.Count(e => e.notes != null && e.notes.StartsWith("Already has key"));
        int noMatch = results.Count(e => e.notes != null && e.notes.StartsWith("No key match"));
        int skippedNested = results.Count(e => e.isNestedPrefabInstance);

        var verb = applied ? "Backfilled" : "Would backfill";
        var message = $"{verb} {backfilledOrWould} component(s). {alreadyHadKey} already had a key. " +
                       $"{noMatch} had no match (need a manually-typed key). {skippedNested} skipped (nested prefab instance).";
        Debug.Log($"[LocalizedTextKeyBackfill] {message}");

        if (noMatch > 0)
        {
            foreach (var entry in results)
            {
                if (entry.notes != null && entry.notes.StartsWith("No key match"))
                    Debug.LogWarning($"[LocalizedTextKeyBackfill] {entry.assetPath} :: {entry.hierarchyPath} — {entry.notes}");
            }
        }

        EditorUtility.DisplayDialog("Localization — Backfill LocalizedText Keys", message, "OK");
    }
}
#endif
