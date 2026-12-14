using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor tool: Tools > Localization > Create Localization Data
///
/// You type one or more line numbers (e.g. "410, 123"). For each line number the
/// tool reads the key defined on that physical line of en.json, then collects that
/// key's value from all 12 language files (en, vi, de, es, fr, hi, ja, ko, pt, ru,
/// tr, zh) and writes a CSV into Assets/_Project/Resources/PushLocalization/ in the
/// same format as ZFLocalization.csv:
///
///   key,en,vi,de,es,fr,hi,ja,ko,pt,ru,tr,zh
///   first_splash,First Splash,tiếng vỗ đầu tiên,...,第一波
///
/// Example: entering 410 (the line of "first_splash" in en.json) reproduces
/// ZFLocalization.csv.
/// </summary>
public class LocalizationCreatorWindow : EditorWindow
{
    private const string LocalizationFolder = "Assets/_Project/Resources/Localization";
    private const string OutputFolder = "Assets/_Project/Resources/PushLocalization";

    // Column order must match PushLocalization/ZFLocalization.csv exactly.
    // Header[0] is the key; the rest are language codes / file names ({lang}.json).
    private static readonly string[] Header =
        { "key", "en", "vi", "de", "es", "fr", "hi", "ja", "ko", "pt", "ru", "tr", "zh" };

    private string input = "";
    private string fileName = "NewLocalization";
    private Vector2 scroll;

    [MenuItem("Tools/Localization/Create Localization Data")]
    public static void ShowWindow()
    {
        var window = GetWindow<LocalizationCreatorWindow>("Localization Creator");
        window.minSize = new Vector2(460, 300);
    }

    private void OnGUI()
    {
        GUILayout.Label("Create Localization CSV", EditorStyles.boldLabel);
        EditorGUILayout.Space();

        EditorGUILayout.HelpBox(
            "Enter line number(s) from en.json (separated by commas, spaces or new lines).\n" +
            "For each line the key on that line is read, then its value is collected from all\n" +
            "12 language files and written as one CSV row:\n" +
            string.Join(",", Header) + "\n\n" +
            "Example: 410  →  the 'first_splash' row (matches ZFLocalization.csv).",
            MessageType.Info);

        fileName = EditorGUILayout.TextField(
            new GUIContent("Output file name", "File name (without extension) written to " + OutputFolder),
            fileName);

        GUILayout.Label("Line numbers");
        scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MinHeight(120));
        input = EditorGUILayout.TextArea(input, GUILayout.ExpandHeight(true));
        EditorGUILayout.EndScrollView();

        EditorGUILayout.Space();
        GUI.enabled = !string.IsNullOrWhiteSpace(input) && !string.IsNullOrWhiteSpace(fileName);
        if (GUILayout.Button("Create CSV", GUILayout.Height(32)))
        {
            CreateCsv();
        }
        GUI.enabled = true;
    }

    private void CreateCsv()
    {
        try
        {
            // Collect the line numbers to look up, in order, ignoring duplicates.
            var lineNumbers = new List<int>();
            var seenNumbers = new HashSet<int>();
            foreach (Match m in Regex.Matches(input, @"\d+"))
            {
                if (int.TryParse(m.Value, out int n) && seenNumbers.Add(n))
                    lineNumbers.Add(n);
            }

            if (lineNumbers.Count == 0)
            {
                EditorUtility.DisplayDialog("Create Localization Data", "No line numbers found in the input.", "OK");
                return;
            }

            // Read en.json (the source of truth for which key lives on which line).
            string enPath = Path.Combine(LocalizationFolder, "en.json");
            if (!File.Exists(enPath))
            {
                EditorUtility.DisplayDialog("Create Localization Data", $"Cannot find {enPath}.", "OK");
                return;
            }
            string[] enLines = File.ReadAllLines(enPath); // strips BOM on the first line

            // Load every language file as a flat key -> value dictionary (values un-escaped).
            var langDicts = new Dictionary<string, Dictionary<string, string>>();
            for (int c = 1; c < Header.Length; c++)
            {
                string lang = Header[c];
                string path = Path.Combine(LocalizationFolder, $"{lang}.json");
                if (!File.Exists(path))
                {
                    EditorUtility.DisplayDialog("Create Localization Data", $"Cannot find {path}.", "OK");
                    return;
                }
                langDicts[lang] = LoadFlatJson(path);
            }

            // Resolve each line number to its key and build a row.
            var errors = new List<string>();
            var warnings = new List<string>();
            var rows = new List<string[]>();
            var seenKeys = new HashSet<string>();

            foreach (int lineNo in lineNumbers)
            {
                if (lineNo < 1 || lineNo > enLines.Length)
                {
                    errors.Add($"Line {lineNo}: out of range (en.json has {enLines.Length} lines).");
                    continue;
                }

                string key = ExtractFirstStringLiteral(enLines[lineNo - 1]);
                if (string.IsNullOrEmpty(key))
                {
                    errors.Add($"Line {lineNo}: no key found on that line.");
                    continue;
                }
                if (!seenKeys.Add(key))
                    continue; // same key already added via another line number

                var row = new string[Header.Length];
                row[0] = key;
                for (int c = 1; c < Header.Length; c++)
                {
                    string lang = Header[c];
                    if (langDicts[lang].TryGetValue(key, out string value))
                    {
                        row[c] = value;
                    }
                    else
                    {
                        row[c] = "";
                        warnings.Add($"'{key}' missing in {lang}.json (left blank).");
                    }
                }
                rows.Add(row);
            }

            if (errors.Count > 0)
            {
                Debug.LogError("[CreateLocalization] Validation failed:\n" + string.Join("\n", errors));
                EditorUtility.DisplayDialog("Create Localization Data",
                    "Cannot create — fix these lines:\n\n" + string.Join("\n", errors.Take(15)) +
                    (errors.Count > 15 ? $"\n… and {errors.Count - 15} more (see Console)." : ""), "OK");
                return;
            }

            if (rows.Count == 0)
            {
                EditorUtility.DisplayDialog("Create Localization Data", "No rows to write.", "OK");
                return;
            }

            if (!Directory.Exists(OutputFolder))
                Directory.CreateDirectory(OutputFolder);

            var sb = new StringBuilder();
            sb.Append(string.Join(",", Header)).Append("\n");
            foreach (string[] row in rows)
            {
                for (int c = 0; c < row.Length; c++)
                {
                    if (c > 0) sb.Append(",");
                    sb.Append(EscapeCsv(row[c]));
                }
                sb.Append("\n");
            }

            string outName = fileName.Trim();
            if (!outName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) outName += ".csv";
            string outPath = Path.Combine(OutputFolder, outName);
            File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);

            AssetDatabase.Refresh();

            if (warnings.Count > 0)
                Debug.LogWarning("[CreateLocalization] Missing values:\n" + string.Join("\n", warnings));
            Debug.Log($"[CreateLocalization] Wrote {rows.Count} row(s) to {outPath}");

            string message = $"Done!\n\n{rows.Count} row(s) written to:\n{outPath}";
            if (warnings.Count > 0)
                message += $"\n\n{warnings.Count} value(s) were missing and left blank (see Console).";
            EditorUtility.DisplayDialog("Create Localization Data", message, "OK");
        }
        catch (Exception e)
        {
            Debug.LogError($"[CreateLocalization] Error creating CSV: {e}");
            EditorUtility.DisplayDialog("Create Localization Data", $"Error:\n{e.Message}", "OK");
        }
    }

    /// <summary>Loads a flat {"key":"value", ...} JSON file into a dictionary, un-escaping values.</summary>
    private static Dictionary<string, string> LoadFlatJson(string path)
    {
        string text = File.ReadAllText(path); // ReadAllText auto-detects and strips the BOM
        List<string> literals = ExtractStringLiterals(text);
        var dict = new Dictionary<string, string>();
        for (int i = 0; i + 1 < literals.Count; i += 2)
            dict[literals[i]] = literals[i + 1];
        return dict;
    }

    /// <summary>Returns the first JSON string literal on a line (the key), or null if there is none.</summary>
    private static string ExtractFirstStringLiteral(string line)
    {
        List<string> literals = ExtractStringLiterals(line);
        return literals.Count > 0 ? literals[0] : null;
    }

    /// <summary>Extracts every JSON string literal in order, resolving escape sequences.</summary>
    private static List<string> ExtractStringLiterals(string text)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        bool inStr = false;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            if (!inStr)
            {
                if (c == '"') { inStr = true; sb.Clear(); }
                continue;
            }

            if (c == '\\' && i + 1 < text.Length)
            {
                char n = text[i + 1];
                switch (n)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 5 < text.Length && int.TryParse(
                                text.Substring(i + 2, 4), NumberStyles.HexNumber,
                                CultureInfo.InvariantCulture, out int code))
                        {
                            sb.Append((char)code);
                            i += 4;
                        }
                        break;
                    default: sb.Append(n); break;
                }
                i++; // skip the escaped character
                continue;
            }

            if (c == '"') { inStr = false; result.Add(sb.ToString()); continue; }
            sb.Append(c);
        }

        return result;
    }

    private static string EscapeCsv(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        bool needQuotes = s.IndexOf(',') >= 0 || s.IndexOf('"') >= 0 || s.IndexOf('\n') >= 0 || s.IndexOf('\r') >= 0;
        return needQuotes ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}