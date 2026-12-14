#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

// Editor-only key generation — never runs at runtime. Turns scanned English UI copy into
// stable snake_case keys for en.json. See docs/localization.md.
public static class LocalizationKeyGenerator
{
    // text -> key, for every distinct English text handed in. Collisions (two different texts
    // slugifying to the same base key) get a numeric suffix; anything that slugifies to nothing
    // (e.g. pure punctuation, or a string that's only digits/symbols with no letters at all) is
    // skipped and reported in warnings.
    public static Dictionary<string, string> GenerateKeys(IEnumerable<string> distinctEnglishTexts, out List<string> warnings)
    {
        warnings = new List<string>();
        var result = new Dictionary<string, string>();
        var usedKeys = new HashSet<string>();

        foreach (var text in distinctEnglishTexts)
        {
            var baseKey = Slugify(text);
            if (string.IsNullOrEmpty(baseKey))
            {
                warnings.Add($"Could not derive a key from: \"{text}\" — skipped.");
                continue;
            }

            var key = baseKey;
            var suffix = 2;
            while (!usedKeys.Add(key))
                key = $"{baseKey}_{suffix++}";

            if (key != baseKey)
                warnings.Add($"Key collision: \"{text}\" -> '{key}' (base '{baseKey}' already used by different text).");

            result[text] = key;
        }

        return result;
    }

    // Strip any leading/trailing run of non-letters (digits, punctuation, symbols, whitespace) —
    // same pattern LocalizationService uses at runtime — so a key never starts or ends on a
    // number/symbol.
    private static readonly Regex LeadingNonLetterPattern = new Regex(@"^[^a-zA-Z]+", RegexOptions.Compiled);
    private static readonly Regex TrailingNonLetterPattern = new Regex(@"[^a-zA-Z]+$", RegexOptions.Compiled);

    // strip leading/trailing non-letters -> lowercase -> keep only letters/digits -> collapse
    // punctuation/whitespace runs to a single '_'. The edge-strip guarantees the result always
    // starts with a letter, so no "k_" prefix hack is needed for runtime's SnakeCaseKeyPattern.
    public static string Slugify(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        var stripped = LeadingNonLetterPattern.Replace(text, string.Empty);
        stripped = TrailingNonLetterPattern.Replace(stripped, string.Empty);
        if (string.IsNullOrEmpty(stripped)) return string.Empty;

        var lower = stripped.ToLowerInvariant();
        var sb = new StringBuilder(lower.Length);
        var lastWasUnderscore = false;

        foreach (var c in lower)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
                lastWasUnderscore = false;
            }
            else if (!lastWasUnderscore && sb.Length > 0)
            {
                sb.Append('_');
                lastWasUnderscore = true;
            }
        }

        while (sb.Length > 0 && sb[sb.Length - 1] == '_')
            sb.Length--;

        return sb.ToString();
    }
}
#endif
