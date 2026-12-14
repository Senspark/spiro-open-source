#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;

public static class TmpTextContentCsvExporter
{
    private static readonly string[] Header =
    {
        "AssetPath", "SourceType", "HierarchyPath", "ObjectName", "ComponentType",
        "Text", "IsNestedPrefabInstance", "Notes"
    };

    public static void ExportWithSavePanel(List<TmpTextContentEntry> entries)
    {
        if (entries == null || entries.Count == 0)
        {
            EditorUtility.DisplayDialog("TMP Text Content Export", "No results to export — run a scan first.", "OK");
            return;
        }

        var path = EditorUtility.SaveFilePanel("Export TMP Text Content", "", "tmp_text_content.csv", "csv");
        if (string.IsNullOrEmpty(path)) return;

        Export(entries, path);
        EditorUtility.RevealInFinder(path);
    }

    public static void Export(List<TmpTextContentEntry> entries, string filePath)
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
                TmpProjectScanUtility.EscapeCsv(e.objectName),
                TmpProjectScanUtility.EscapeCsv(e.componentType),
                TmpProjectScanUtility.EscapeCsv(e.text),
                e.isNestedPrefabInstance.ToString(),
                TmpProjectScanUtility.EscapeCsv(e.notes)
            }));
        }

        File.WriteAllText(filePath, sb.ToString());
    }
}
#endif
