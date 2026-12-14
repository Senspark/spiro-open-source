#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

// Builds Assets/_Project/Resources/Localization/en.json from every static TMP text string
// already found in scenes/prefabs by the existing TmpTextContentScanner (read-only). Never
// touches any scene/prefab asset itself — only writes the one JSON text file. See
// docs/localization.md and Tools/Localization/... menu items in LocalizationEditorWindow.
public static class LocalizationBakeTool
{
    public const string DefaultOutputPath = "Assets/_Project/Resources/Localization/en.json";

    private static readonly Regex SnakeCaseKeyPattern =
        new Regex(@"^[a-z][a-z0-9]*(_[a-z0-9]+)*$", RegexOptions.Compiled);

    // Scans, dedupes, and slugifies. Does not write anything — callers decide whether to log
    // (dry run) or also call WriteJson (write run).
    public static Dictionary<string, string> BuildEnglishMap(out List<string> warnings, out string abortReason)
    {
        warnings = new List<string>();
        var keyToContent = new Dictionary<string, string>();

        var entries = TmpTextContentScanner.Run(out abortReason);
        if (abortReason != null) return keyToContent;

        var distinctTexts = new List<string>();
        var seen = new HashSet<string>();

        foreach (var entry in entries)
        {
            if (entry.isNestedPrefabInstance) continue; // true source gets scanned directly elsewhere
            var text = entry.text;
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (SnakeCaseKeyPattern.IsMatch(text)) continue; // already looks like a key/dev placeholder, not real copy
            if (!seen.Add(text)) continue; // duplicate content across components -> one key

            distinctTexts.Add(text);
        }

        var textToKey = LocalizationKeyGenerator.GenerateKeys(distinctTexts, out warnings);
        foreach (var pair in textToKey)
            keyToContent[pair.Value] = pair.Key; // key -> content (content IS the scanned English text)

        return keyToContent;
    }

    // Merges into any existing file at filePath rather than overwriting it — scanned keys win
    // for their own entries, but keys the scanner can never discover (e.g. LocalizationService.
    // Format(...) templates, which only exist as runtime call-site data, never as static
    // scene/prefab text) are preserved rather than being wiped out on every re-bake.
    public static void WriteJson(Dictionary<string, string> keyToContent, string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            Directory.CreateDirectory(directory);

        var merged = new Dictionary<string, string>();
        if (File.Exists(filePath))
        {
            try
            {
                var existing = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(filePath));
                if (existing != null)
                    foreach (var pair in existing)
                        merged[pair.Key] = pair.Value;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[LocalizationBakeTool] Could not parse existing {filePath} as JSON ({e.Message}) — it will be replaced, not merged.");
            }
        }

        foreach (var pair in keyToContent)
            merged[pair.Key] = pair.Value;

        var json = JsonConvert.SerializeObject(merged, Formatting.Indented);
        File.WriteAllText(filePath, json);
        AssetDatabase.Refresh();
    }
}
#endif
