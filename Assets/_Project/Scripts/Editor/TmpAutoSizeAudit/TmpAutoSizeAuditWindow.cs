#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

public class TmpAutoSizeAuditWindow : EditorWindow
{
    private enum SourceFilter { All, ScenesOnly, PrefabsOnly }

    private static readonly float[] ColumnWidths = { 260, 260, 120, 90, 70, 55, 55, 55, 55 };

    private List<TmpAuditEntry> _results = new();
    private List<TmpAuditEntry> _filtered = new();
    private Vector2 _scroll;
    private string _search = "";
    private SourceFilter _sourceFilter = SourceFilter.All;
    private bool _onlyProblems;

    // [SerializeField] so Unity actually persists this across a script recompile/domain reload —
    // EditorWindow does not re-run field initializers on reload, so a plain `= new()` field would
    // silently reset (this caused a real bug: AutoEnableWhenFixing reverted to false after a
    // recompile, so Apply Fix kept updating fontSizeMin/Max but stopped flipping the checkbox on,
    // with no error). OnEnable() below is a belt-and-suspenders null guard for the same reason.
    [SerializeField] private ScanOptions _options;

    private void OnEnable()
    {
        _options ??= new ScanOptions();
    }

    [MenuItem("Tools/TMP Audit/Open Window")]
    public static void ShowWindow()
    {
        var window = GetWindow<TmpAutoSizeAuditWindow>("TMP Auto-Size Audit");
        window.minSize = new Vector2(820, 400);
    }

    [MenuItem("Tools/TMP Audit/Scan (Dry Run, log + CSV)")]
    public static void MenuScanDryRun()
    {
        RunHeadless(applyFix: false);
    }

    [MenuItem("Tools/TMP Audit/Export All Text Content (CSV)")]
    public static void MenuExportTextContent()
    {
        var results = TmpTextContentScanner.Run(out var abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("TMP Text Content Export", abortReason, "OK");
            return;
        }

        Debug.Log($"[TmpTextContentExport] Scanned {results.Count} TMP component(s) with text content.");
        TmpTextContentCsvExporter.ExportWithSavePanel(results);
    }

    [MenuItem("Tools/TMP Audit/Scan And Fix")]
    public static void MenuScanAndFix()
    {
        var options = new ScanOptions();
        var dryRun = TmpAutoSizeScanner.Run(false, options, out var abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("TMP Auto-Size Audit", abortReason, "OK");
            return;
        }

        int toFix = dryRun.Count(e => !e.autoSizeWasEnabled && !e.isNestedPrefabInstance);
        if (toFix == 0)
        {
            EditorUtility.DisplayDialog("TMP Auto-Size Audit", "No components need fixing. Everything already has Auto Size enabled.", "OK");
            return;
        }

        bool confirmed = EditorUtility.DisplayDialog(
            "TMP Auto-Size Audit",
            $"{toFix} TMP component(s) will have Auto Size enabled (fontSizeMax = current size, fontSizeMin = 1).\n\n" +
            "This rewrites .unity/.prefab files across the project. Continue?",
            "Apply Fix", "Cancel");
        if (!confirmed) return;

        RunHeadless(applyFix: true);
    }

    private static void RunHeadless(bool applyFix)
    {
        var options = new ScanOptions();
        var results = TmpAutoSizeScanner.Run(applyFix, options, out var abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("TMP Auto-Size Audit", abortReason, "OK");
            return;
        }

        int problems = results.Count(e => !e.autoSizeWasEnabled);
        int fixedCount = results.Count(e => e.wasFixed);
        Debug.Log($"[TmpAutoSizeAudit] Scanned {results.Count} TMP component(s). " +
                  $"{problems} had Auto Size off. {fixedCount} were fixed.");

        var window = GetWindow<TmpAutoSizeAuditWindow>("TMP Auto-Size Audit");
        window.SetResults(results);

        TmpAuditCsvExporter.ExportWithSavePanel(results);
    }

    private void SetResults(List<TmpAuditEntry> results)
    {
        _results = results;
        ApplyFilter();
        Repaint();
    }

    private void OnGUI()
    {
        DrawToolbar();
        DrawResultTable();
    }

    private void DrawToolbar()
    {
        using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
        {
            if (GUILayout.Button("Scan (Dry Run)", EditorStyles.toolbarButton, GUILayout.Width(110)))
                DoScan(applyFix: false);

            if (GUILayout.Button("Apply Fix", EditorStyles.toolbarButton, GUILayout.Width(80)))
                DoApplyFix();

            if (GUILayout.Button("Export CSV", EditorStyles.toolbarButton, GUILayout.Width(90)))
                TmpAuditCsvExporter.ExportWithSavePanel(_results);

            GUILayout.FlexibleSpace();

            EditorGUI.BeginChangeCheck();
            _sourceFilter = (SourceFilter)EditorGUILayout.EnumPopup(_sourceFilter, EditorStyles.toolbarPopup, GUILayout.Width(100));
            _onlyProblems = GUILayout.Toggle(_onlyProblems, "Only problems", EditorStyles.toolbarButton, GUILayout.Width(100));
            _search = EditorGUILayout.TextField(_search, EditorStyles.toolbarSearchField, GUILayout.Width(200));
            if (EditorGUI.EndChangeCheck())
                ApplyFilter();
        }

        // Deliberately NOT in the toolbar row above: this changes what Apply Fix actually does
        // (whether it flips the Auto Size checkbox on, or only pre-loads Min/Max), so it gets its
        // own clearly-labelled row instead of blending in with the display-only filter toggles.
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(4);
            _options.AutoEnableWhenFixing = EditorGUILayout.ToggleLeft(
                "Enable Auto Size when fixing (unchecked = only set Min/Max, leave the checkbox off)",
                _options.AutoEnableWhenFixing, GUILayout.Width(480));
        }

        EditorGUILayout.LabelField($"{_filtered.Count} / {_results.Count} entries", EditorStyles.miniLabel);
    }

    private void DoScan(bool applyFix)
    {
        var results = TmpAutoSizeScanner.Run(applyFix, _options, out var abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("TMP Auto-Size Audit", abortReason, "OK");
            return;
        }
        SetResults(results);
    }

    private void DoApplyFix()
    {
        var dryRun = TmpAutoSizeScanner.Run(false, _options, out var abortReason);
        if (abortReason != null)
        {
            EditorUtility.DisplayDialog("TMP Auto-Size Audit", abortReason, "OK");
            return;
        }

        int toFix = dryRun.Count(e => !e.autoSizeWasEnabled && !e.isNestedPrefabInstance);
        if (toFix == 0)
        {
            EditorUtility.DisplayDialog("TMP Auto-Size Audit", "No components need fixing.", "OK");
            SetResults(dryRun);
            return;
        }

        bool confirmed = EditorUtility.DisplayDialog(
            "TMP Auto-Size Audit",
            $"{toFix} TMP component(s) will have Auto Size enabled (fontSizeMax = current size, fontSizeMin = 1).\n\n" +
            "This rewrites .unity/.prefab files across the project. Continue?",
            "Apply Fix", "Cancel");
        if (!confirmed) return;

        DoScan(applyFix: true);
    }

    private void ApplyFilter()
    {
        IEnumerable<TmpAuditEntry> query = _results;

        if (_sourceFilter == SourceFilter.ScenesOnly)
            query = query.Where(e => e.sourceType == TmpAssetSourceType.Scene);
        else if (_sourceFilter == SourceFilter.PrefabsOnly)
            query = query.Where(e => e.sourceType == TmpAssetSourceType.Prefab);

        if (_onlyProblems)
            query = query.Where(e => !e.autoSizeWasEnabled);

        if (!string.IsNullOrEmpty(_search))
        {
            var s = _search.ToLowerInvariant();
            query = query.Where(e =>
                (e.assetPath?.ToLowerInvariant().Contains(s) ?? false) ||
                (e.hierarchyPath?.ToLowerInvariant().Contains(s) ?? false));
        }

        _filtered = query.ToList();
    }

    private void DrawResultTable()
    {
        using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
        {
            DrawHeaderCell("Asset Path", 0);
            DrawHeaderCell("Hierarchy Path", 1);
            DrawHeaderCell("Component", 2);
            DrawHeaderCell("Auto (before)", 3);
            DrawHeaderCell("Font Size", 4);
            DrawHeaderCell("Min", 5);
            DrawHeaderCell("Max", 6);
            DrawHeaderCell("Fixed?", 7);
            DrawHeaderCell("Nested", 8);
        }

        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        foreach (var e in _filtered)
        {
            var rowRect = EditorGUILayout.BeginHorizontal();
            if (!e.autoSizeWasEnabled)
            {
                var tint = e.wasFixed ? new Color(0.2f, 0.55f, 0.2f, 0.15f) : new Color(0.6f, 0.2f, 0.2f, 0.15f);
                EditorGUI.DrawRect(rowRect, tint);
            }

            DrawCell(e.assetPath, 0);
            DrawCell(e.hierarchyPath, 1);
            DrawCell(e.componentType, 2);
            DrawCell(e.autoSizeWasEnabled.ToString(), 3);
            DrawCell(e.fontSizeAtScanTime.ToString("0.#"), 4);
            DrawCell(e.fontSizeMin.ToString("0.#"), 5);
            DrawCell(e.fontSizeMax.ToString("0.#"), 6);
            DrawCell(e.wasFixed.ToString(), 7);
            DrawCell(e.isNestedPrefabInstance.ToString(), 8);
            EditorGUILayout.EndHorizontal();

            if (Event.current.type == EventType.MouseDown && Event.current.clickCount == 2 && rowRect.Contains(Event.current.mousePosition))
            {
                var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(e.assetPath);
                if (asset != null)
                {
                    Selection.activeObject = asset;
                    EditorGUIUtility.PingObject(asset);
                }
                Event.current.Use();
            }

            if (!string.IsNullOrEmpty(e.notes))
                EditorGUILayout.HelpBox(e.notes, MessageType.Warning);
        }
        EditorGUILayout.EndScrollView();
    }

    private void DrawHeaderCell(string label, int col) =>
        GUILayout.Label(label, EditorStyles.toolbarButton, GUILayout.Width(ColumnWidths[col]));

    private void DrawCell(string text, int col) =>
        GUILayout.Label(text, GUILayout.Width(ColumnWidths[col]));
}
#endif
