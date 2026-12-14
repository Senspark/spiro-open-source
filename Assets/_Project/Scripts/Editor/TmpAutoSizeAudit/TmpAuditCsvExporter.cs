#if UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;

public static class TmpAuditCsvExporter
{
    private static readonly string[] Header =
    {
        "AssetPath", "SourceType", "HierarchyPath", "ComponentType",
        "AutoSizeWasEnabled", "FontSizeAtScanTime", "FontSizeMin", "FontSizeMax",
        "WasFixed", "IsNestedPrefabInstance", "Notes"
    };

    public static void ExportWithSavePanel(List<TmpAuditEntry> entries)
    {
        if (entries == null || entries.Count == 0)
        {
            EditorUtility.DisplayDialog("TMP Auto-Size Audit", "No results to export — run a scan first.", "OK");
            return;
        }

        var path = EditorUtility.SaveFilePanel("Export TMP Auto-Size Audit", "", "tmp_auto_size_audit.csv", "csv");
        if (string.IsNullOrEmpty(path)) return;

        Export(entries, path);
        EditorUtility.RevealInFinder(path);
    }

    public static void Export(List<TmpAuditEntry> entries, string filePath)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", Header));

        foreach (var e in entries)
        {
            sb.AppendLine(string.Join(",", new[]
            {
                TmpProjectScanUtility.EscapeCsv(e.assetPath),
                e.sourceType.ToString(),
                TmpProjectScanUtility.EscapeCsv(e.hierarchyPath),
                TmpProjectScanUtility.EscapeCsv(e.componentType),
                e.autoSizeWasEnabled.ToString(),
                e.fontSizeAtScanTime.ToString(CultureInfo.InvariantCulture),
                e.fontSizeMin.ToString(CultureInfo.InvariantCulture),
                e.fontSizeMax.ToString(CultureInfo.InvariantCulture),
                e.wasFixed.ToString(),
                e.isNestedPrefabInstance.ToString(),
                TmpProjectScanUtility.EscapeCsv(e.notes)
            }));
        }

        File.WriteAllText(filePath, sb.ToString());
    }
}
#endif
