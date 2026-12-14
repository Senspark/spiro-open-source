using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Editor tool: Tools > Localization > Fetch Localization Data
///
/// Fetches a Google Sheet (exported as CSV) that has a "key" column plus one
/// column per language (e.g. "vi", "en"), and writes:
///   - Assets/_Project/Resources/Localization/{lang}.json   (flat key -> value)
///   - {Application.persistentDataPath}/localization_raw_cache.json (combined, for debugging)
///
/// Requires the sheet to be shared as "Anyone with the link can view".
/// </summary>
public class LocalizationFetcherWindow : EditorWindow
{
    private const string PrefKeySheetId = "Localization_SheetId";
    private const string PrefKeyGid = "Localization_Gid";
    private const string OutputFolder = "Assets/_Project/Resources/Localization";
    private const string DefaultSheetId = "";

    private string sheetId = "";
    private string gid = "0";

    private UnityWebRequest currentRequest;
    private bool isFetching;

    [MenuItem("Tools/Localization/Fetch Localization Data")]
    public static void ShowWindow()
    {
        var window = GetWindow<LocalizationFetcherWindow>("Localization Fetcher");
        window.minSize = new Vector2(440, 200);
    }

    private void OnEnable()
    {
        sheetId = EditorPrefs.GetString(PrefKeySheetId, DefaultSheetId);
        gid = EditorPrefs.GetString(PrefKeyGid, "0");
    }

    private void OnDisable()
    {
        if (currentRequest != null)
            EditorApplication.update -= EditorUpdate;
    }

    private void OnGUI()
    {
        GUILayout.Label("Google Sheet Localization Fetcher", EditorStyles.boldLabel);
        EditorGUILayout.Space();

        EditorGUI.BeginChangeCheck();
        sheetId = EditorGUILayout.TextField(
            new GUIContent("Sheet ID", "The long ID in the sheet URL between /d/ and /edit"), sheetId);
        gid = EditorGUILayout.TextField(
            new GUIContent("Sheet GID (tab)", "The gid= value in the URL when you have the right tab open. 0 = first tab"), gid);
        if (EditorGUI.EndChangeCheck())
        {
            EditorPrefs.SetString(PrefKeySheetId, sheetId);
            EditorPrefs.SetString(PrefKeyGid, gid);
        }

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "Sheet must be shared as 'Anyone with the link can view'.\n" +
            "First row must contain headers: 'key' + one column per language code (vi, en, ...).",
            MessageType.Info);
        EditorGUILayout.Space();

        GUI.enabled = !string.IsNullOrEmpty(sheetId) && !isFetching;
        if (GUILayout.Button(isFetching ? "Fetching..." : "Fetch & Generate Localization Files", GUILayout.Height(32)))
        {
            StartFetch();
        }
        GUI.enabled = true;
    }

    private void StartFetch()
    {
        string url = $"https://docs.google.com/spreadsheets/d/{sheetId}/gviz/tq?tqx=out:csv&gid={gid}";

        currentRequest = UnityWebRequest.Get(url);
        currentRequest.SendWebRequest();
        isFetching = true;

        EditorApplication.update += EditorUpdate;
    }

    private void EditorUpdate()
    {
        if (currentRequest == null || !currentRequest.isDone)
            return;

        EditorApplication.update -= EditorUpdate;
        isFetching = false;
        Repaint();

        if (currentRequest.result != UnityWebRequest.Result.Success)
        {
            Debug.LogError($"[Localization] Failed to fetch sheet: {currentRequest.error}");
            EditorUtility.DisplayDialog("Localization Fetcher",
                $"Failed to fetch sheet:\n{currentRequest.error}\n\n" +
                "Check that the Sheet ID / GID are correct and the sheet is shared as " +
                "'Anyone with the link can view'.", "OK");
            currentRequest.Dispose();
            currentRequest = null;
            return;
        }

        string csv = currentRequest.downloadHandler.text;
        currentRequest.Dispose();
        currentRequest = null;

        try
        {
            ProcessCsv(csv);
        }
        catch (Exception e)
        {
            Debug.LogError($"[Localization] Error processing sheet data: {e}");
            EditorUtility.DisplayDialog("Localization Fetcher", $"Error processing data:\n{e.Message}", "OK");
        }
    }

    private void ProcessCsv(string csv)
    {
        List<string[]> rows = ParseCsv(csv);
        if (rows.Count < 2)
        {
            EditorUtility.DisplayDialog("Localization Fetcher", "Sheet appears to be empty.", "OK");
            return;
        }

        string[] header = rows[0];
        int keyColIndex = Array.FindIndex(header, h => h.Trim().Equals("key", StringComparison.OrdinalIgnoreCase));
        if (keyColIndex < 0)
        {
            EditorUtility.DisplayDialog("Localization Fetcher", "Could not find a 'key' column in the header row.", "OK");
            return;
        }

        var languageColumns = new List<(int index, string lang)>();
        for (int c = 0; c < header.Length; c++)
        {
            if (c == keyColIndex) continue;
            string lang = header[c].Trim();
            if (string.IsNullOrEmpty(lang)) continue;
            languageColumns.Add((c, lang));
        }

        if (languageColumns.Count == 0)
        {
            EditorUtility.DisplayDialog("Localization Fetcher", "No language columns found next to 'key'.", "OK");
            return;
        }

        // Preserve the original row order from the sheet (first-appearance order),
        // instead of alphabetizing keys.
        var orderedKeys = new List<string>();
        var seenKeys = new HashSet<string>();
        var languageData = new Dictionary<string, Dictionary<string, string>>();
        foreach (var col in languageColumns)
            languageData[col.lang] = new Dictionary<string, string>();

        for (int r = 1; r < rows.Count; r++)
        {
            string[] row = rows[r];
            if (row.Length <= keyColIndex) continue;

            string key = row[keyColIndex].Trim();
            if (string.IsNullOrEmpty(key)) continue;

            if (seenKeys.Add(key))
                orderedKeys.Add(key);

            foreach (var col in languageColumns)
            {
                string value = col.index < row.Length ? row[col.index] : "";
                languageData[col.lang][key] = value;
            }
        }

        // Raw combined cache (handy for debugging / diffing what was last fetched)
        string rawCachePath = Path.Combine(Application.persistentDataPath, "localization_raw_cache.json");
        File.WriteAllText(rawCachePath, BuildCombinedJson(languageData, orderedKeys, languageColumns), Encoding.UTF8);
        Debug.Log($"[Localization] Raw cache saved to: {rawCachePath}");

        if (!Directory.Exists(OutputFolder))
            Directory.CreateDirectory(OutputFolder);

        int totalKeys = 0;
        foreach (var kvp in languageData)
        {
            string json = BuildLanguageJson(kvp.Value, orderedKeys);
            string path = Path.Combine(OutputFolder, $"{kvp.Key}.json");
            File.WriteAllText(path, json, Encoding.UTF8);
            Debug.Log($"[Localization] Wrote {kvp.Value.Count} entries to {path}");
            totalKeys = kvp.Value.Count;
        }

        AssetDatabase.Refresh();
        EditorUtility.DisplayDialog("Localization Fetcher",
            $"Done!\n\n{languageData.Count} language file(s), {totalKeys} key(s) each, written to:\n{OutputFolder}", "OK");
    }

    // ---------- JSON building ----------
    // Note: keys are written in original sheet row order, not alphabetized.

    private static string BuildLanguageJson(Dictionary<string, string> dict, List<string> orderedKeys)
    {
        var sb = new StringBuilder();
        sb.Append("{\n");
        for (int i = 0; i < orderedKeys.Count; i++)
        {
            string key = orderedKeys[i];
            string value = dict.TryGetValue(key, out var v) ? v : "";
            sb.Append("  \"").Append(EscapeJson(key)).Append("\": \"").Append(EscapeJson(value)).Append("\"");
            if (i < orderedKeys.Count - 1) sb.Append(",");
            sb.Append("\n");
        }
        sb.Append("}");
        return sb.ToString();
    }

    private static string BuildCombinedJson(
        Dictionary<string, Dictionary<string, string>> languageData,
        List<string> orderedKeys,
        List<(int index, string lang)> languageColumns)
    {
        var sb = new StringBuilder();
        sb.Append("{\n");
        for (int l = 0; l < languageColumns.Count; l++)
        {
            string lang = languageColumns[l].lang;
            var dict = languageData[lang];

            sb.Append("  \"").Append(EscapeJson(lang)).Append("\": {\n");
            for (int i = 0; i < orderedKeys.Count; i++)
            {
                string key = orderedKeys[i];
                string value = dict.TryGetValue(key, out var v) ? v : "";
                sb.Append("    \"").Append(EscapeJson(key)).Append("\": \"")
                  .Append(EscapeJson(value)).Append("\"");
                if (i < orderedKeys.Count - 1) sb.Append(",");
                sb.Append("\n");
            }
            sb.Append("  }");
            if (l < languageColumns.Count - 1) sb.Append(",");
            sb.Append("\n");
        }
        sb.Append("}");
        return sb.ToString();
    }

    private static string EscapeJson(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder();
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    // ---------- CSV parsing (handles quoted fields with commas / newlines) ----------

    private static List<string[]> ParseCsv(string csv)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;
        int i = 0;
        int len = csv.Length;

        while (i < len)
        {
            char c = csv[i];

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < len && csv[i + 1] == '"')
                    {
                        field.Append('"');
                        i += 2;
                        continue;
                    }
                    inQuotes = false;
                    i++;
                    continue;
                }
                field.Append(c);
                i++;
                continue;
            }

            if (c == '"')
            {
                inQuotes = true;
                i++;
                continue;
            }
            if (c == ',')
            {
                row.Add(field.ToString());
                field.Clear();
                i++;
                continue;
            }
            if (c == '\r')
            {
                i++;
                continue;
            }
            if (c == '\n')
            {
                row.Add(field.ToString());
                field.Clear();
                rows.Add(row.ToArray());
                row = new List<string>();
                i++;
                continue;
            }

            field.Append(c);
            i++;
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row.ToArray());
        }

        return rows;
    }
}