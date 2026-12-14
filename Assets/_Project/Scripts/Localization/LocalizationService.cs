using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using Spiro.Shared;

namespace Spiro.Localization
{
    /// <summary>Output casing applied to a resolved string. Default is <see cref="Normal"/> — the content exactly as stored in the language JSON.</summary>
    public enum TextCaseOption
    {
        Normal,
        UpperAll,
        UpperFirst,
        LowerAll,
        UpperEach,
    }

    /// <summary>
    /// Central static localization service — tracks the active language and font, loads all
    /// language data from Resources, and resolves a real localization key to the correct display
    /// text for the active language. Exact/fuzzy English-content matching
    /// (<see cref="TryFindKeyForEnglishContent"/>) is editor-migration-only now, not part of the
    /// runtime resolve path — see docs/localization.md.
    ///
    /// Text is only translated when explicitly written through LocalizedText.SetText(...) — see
    /// LocalizedText and docs/localization.md for the full design.
    /// </summary>
    public static class LocalizationService
    {
        // Always loaded as the fuzzy-match reference language (see LoadEnglishReferenceMap) —
        // untouched call sites keep passing raw English literals no matter which language is
        // active, so this must stay "en" regardless of AppConfig.DefaultLanguage.
        private const string ReferenceLanguage = "en";

        /// <summary>Fired after SetLanguage completes — every enabled LocalizedText re-resolves + re-fonts.</summary>
        public static event Action OnLanguageChanged;

        public static string CurrentLanguage { get; private set; } = ReferenceLanguage;
        public static TMP_FontAsset CurrentFont { get; private set; }

        private const int MinFuzzyMatchLength = 4;
        private const float FuzzyMatchThreshold = 0.90f;

        // Any run of non-letters (digits, punctuation, symbols, whitespace) at the very start/end
        // of a runtime string — numbers/symbols are never translated, so these are split off,
        // the letter-only core is resolved on its own, then the edges are merged back untouched.
        private static readonly Regex LeadingNonLetterPattern = new Regex(@"^[^a-zA-Z]+", RegexOptions.Compiled);
        private static readonly Regex TrailingNonLetterPattern = new Regex(@"[^a-zA-Z]+$", RegexOptions.Compiled);

        private static bool _loaded;

        // language code -> font asset name, from Resources/Localization/FontMap.json. Lets several
        // languages share one physical TMP_FontAsset (kept under its own original file name in
        // Resources/Localization/Fonts/) instead of forcing a font asset to be renamed per language
        // code. Edit FontMap.json to add a language or repoint it at a different font — no code change.
        private static Dictionary<string, string> _fontMap = new Dictionary<string, string>();

        // key -> content, for the ACTIVE language.
        private static Dictionary<string, string> _currentLanguageMap = new Dictionary<string, string>();

        // key -> content, ALWAYS English — the fuzzy-match reference regardless of active language,
        // since untouched call sites keep passing English literals no matter what's active.
        private static Dictionary<string, string> _englishMap = new Dictionary<string, string>();

        // normalized(English content) -> key, O(1) exact-match reverse lookup.
        private static Dictionary<string, string> _englishContentToKeyExact = new Dictionary<string, string>();

        // (key, normalized English content) pairs, scanned only on a fuzzy-match fallback. Used
        // only by TryFindKeyForEnglishContent (editor-migration helper) — Resolve is a pure key
        // lookup and never needs to scan this.
        private static List<(string Key, string Normalized)> _englishContentList = new List<(string, string)>();

        // De-dupes log spam for a key that doesn't resolve to anything.
        private static readonly HashSet<string> _loggedUnmatchedOnce = new HashSet<string>();

        // (font, style suffix) -> generated runtime material, built once per combo and reused by
        // every LocalizedText that needs it — see ResolveMaterialVariant.
        private static readonly Dictionary<(TMP_FontAsset Font, string Suffix), Material> _materialVariantCache =
            new Dictionary<(TMP_FontAsset, string), Material>();

        // Shader properties that describe the font atlas itself (resolution, glyph metrics) rather
        // than a visual style — these must stay whatever the target font's own default material has
        // them set to, never copied in from the style-source material. See ResolveMaterialVariant.
        private static readonly HashSet<string> _atlasSpecificShaderProperties = new HashSet<string>
        {
            "_TextureWidth", "_TextureHeight", "_GradientScale",
            "_WeightNormal", "_WeightBold",
            "_ScaleRatioA", "_ScaleRatioB", "_ScaleRatioC",
            "_PerspectiveFilter",
        };

        /// <summary>Boot entry point — called once from LoadingSceneManager. Safe to call again (no-ops via _loaded guard, except SetLanguage-driven reloads).</summary>
        public static void LoadFromPrefs()
        {
            if (_loaded) return;

            try
            {
                LoadEnglishReferenceMap();
                LoadFontMap();

                // AppConfig.DefaultLanguage ("Default_language" in AppConfig.json) picks which
                // language a fresh install starts on — change it there to test a language without
                // touching code. Only used when there's no saved preference yet.
                var storedLanguage = SaveManager.Get<LocalizationSaveData>().language;
                var savedLanguage = string.IsNullOrEmpty(storedLanguage) ? AppConfig.DefaultLanguage : storedLanguage;
                if (!TryLoadLanguageMap(savedLanguage, out _currentLanguageMap))
                {
                    LogManager.LogWarning($"[Localize] Language '{savedLanguage}' not found — falling back to '{ReferenceLanguage}'.");
                    savedLanguage = ReferenceLanguage;
                    _currentLanguageMap = _englishMap;
                }

                CurrentLanguage = savedLanguage;
                CurrentFont = LoadFontForLanguage(savedLanguage);

                _loaded = true;
                LogManager.Log($"[Localize] Loaded. language={CurrentLanguage} englishKeys={_englishMap.Count} font={(CurrentFont != null ? CurrentFont.name : "none")}");
            }
            catch (Exception ex)
            {
                _loaded = true; // still mark loaded so Resolve() doesn't retry every call; maps stay whatever they got to, Resolve degrades safely.
            }
        }

        /// <summary>
        /// Enumerates every language code with a JSON file under Resources/Localization/ (e.g.
        /// "en", "vi") by scanning the folder rather than a hardcoded list — dropping a new
        /// `&lt;code&gt;.json` in that folder is enough for it to show up here, no code change needed.
        /// FontMap.json lives in the same folder and is excluded since it isn't a language.
        /// </summary>
        public static string[] GetAvailableLanguages()
        {
            var assets = ResourcesLoader.LoadAll<TextAsset>("Localization");
            var codes = new List<string>();
            foreach (var asset in assets)
            {
                if (asset.name == "FontMap") continue;
                codes.Add(asset.name);
            }
            codes.Sort(StringComparer.Ordinal);
            return codes.ToArray();
        }

        /// <summary>Switches the active language, persists the choice, and notifies every registered LocalizedText.</summary>
        public static void SetLanguage(string languageCode)
        {
            if (!_loaded) LoadFromPrefs();
            if (string.IsNullOrEmpty(languageCode)) return;

            try
            {
                if (!TryLoadLanguageMap(languageCode, out var map))
                {
                    LogManager.LogWarning($"[Localize] SetLanguage: '{languageCode}' not found, ignoring.");
                    return;
                }

                _currentLanguageMap = map;
                CurrentLanguage = languageCode;
                CurrentFont = LoadFontForLanguage(languageCode);

                var d = SaveManager.Get<LocalizationSaveData>();
                d.language = languageCode;
                SaveManager.Save(d);
                SaveManager.Flush();

                OnLanguageChanged?.Invoke();
                LogManager.Log($"[Localize] Language set to '{languageCode}'.");
            }
            catch (Exception ex)
            {
            }
        }

        /// <summary>
        /// Resolves <paramref name="key"/> — always a real localization key, never raw content —
        /// to the active language's display text. Returns <c>null</c> if <paramref name="key"/>
        /// isn't a known key (logged once with tag "[Localize]") or if resolving throws; callers
        /// must treat <c>null</c> as "leave whatever's currently displayed alone," never as blank
        /// text. <paramref name="textCase"/> is applied to the resolved output only. Defaults to
        /// <see cref="TextCaseOption.Normal"/> (unchanged).
        /// </summary>
        public static string Resolve(string key, TextCaseOption textCase = TextCaseOption.Normal)
        {
            try
            {
                if (!_loaded) LoadFromPrefs();
                if (string.IsNullOrEmpty(key)) return null;

                if (TryLookupKey(key, out var content)) return ApplyTextCase(content, textCase);

                if (_loggedUnmatchedOnce.Add(key))
                    LogManager.Log($"[Localize] '{key}' is not a known localization key — leaving text unchanged.");
                return null;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[Localize] Error resolving key \"{key}\" — leaving text unchanged.");
                return null;
            }
        }

        // Shared two-map lookup for a real key: active language first, English fallback second
        // (with a warning, since that means the active language's JSON is missing an entry en.json
        // has). Used by both Resolve (returns null on a total miss) and ResolveKeyOnly (falls back
        // to the bare key string on a total miss) so the lookup itself isn't duplicated.
        private static bool TryLookupKey(string key, out string content)
        {
            if (_currentLanguageMap.TryGetValue(key, out content)) return true;
            if (_englishMap.TryGetValue(key, out content))
            {
                LogManager.LogWarning($"[Localize] Key '{key}' missing in '{CurrentLanguage}' — using English fallback.");
                return true;
            }
            return false;
        }

        // Applies the requested output casing to an already-resolved string.
        private static string ApplyTextCase(string text, TextCaseOption textCase)
        {
            if (string.IsNullOrEmpty(text)) return text;
            switch (textCase)
            {
                case TextCaseOption.UpperAll:
                    return text.ToUpperInvariant();
                case TextCaseOption.LowerAll:
                    return text.ToLowerInvariant();
                case TextCaseOption.UpperFirst:
                    return char.ToUpperInvariant(text[0]) + text.Substring(1);
                case TextCaseOption.UpperEach:
                    return ToUpperFirstOfEachWord(text);
                default:
                    return text;
            }
        }

        // Upper-cases the first character of each word (a char at the start of the string or following
        // whitespace) and leaves every other character untouched — mirroring UpperFirst's "rest as-is"
        // behavior, just applied per word. Not a true camelCase; it's word-initial capitalization
        // (e.g. "star core fusion" -> "Star Core Fusion").
        private static string ToUpperFirstOfEachWord(string text)
        {
            var chars = text.ToCharArray();
            bool atWordStart = true;
            for (int i = 0; i < chars.Length; i++)
            {
                if (char.IsWhiteSpace(chars[i]))
                {
                    atWordStart = true;
                    continue;
                }
                if (atWordStart) chars[i] = char.ToUpperInvariant(chars[i]);
                atWordStart = false;
            }
            return new string(chars);
        }

        /// <summary>
        /// Editor-migration helper: given raw English content (e.g. whatever a TMP_Text currently
        /// displays in a scene/prefab authored before this system switched to key-only SetText),
        /// finds the matching key via the same exact/fuzzy matching Resolve used to do at runtime.
        /// Never called at runtime — only by the LocalizedTextKeyBackfill editor tool (see
        /// Assets/_Project/Scripts/Editor/Localization/) to populate LocalizedText.localizationKey
        /// in bulk. Returns <c>false</c>/<c>key = null</c> if nothing matches.
        /// </summary>
        public static bool TryFindKeyForEnglishContent(string content, out string key)
        {
            key = null;
            if (!_loaded) LoadFromPrefs();
            if (string.IsNullOrEmpty(content)) return false;

            // Numbers/symbols are never translated — strip any leading/trailing run of non-letter
            // characters and match only the letter-containing core.
            SplitEdges(content, out _, out var core, out _);
            if (string.IsNullOrEmpty(core)) return false;

            var normalized = NormalizeForMatch(core);

            // Exact normalized English-content match.
            if (_englishContentToKeyExact.TryGetValue(normalized, out var exactKey))
            {
                key = exactKey;
                return true;
            }

            // Fuzzy match — only worth the O(n) scan for strings long enough that a 90%
            // threshold is meaningful.
            if (normalized.Length >= MinFuzzyMatchLength)
            {
                string bestKey = null;
                var bestScore = 0f;
                foreach (var (candidateKey, candidateNormalized) in _englishContentList)
                {
                    var score = ComputeSimilarity(normalized, candidateNormalized);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestKey = candidateKey;
                    }
                }

                if (bestKey != null && bestScore >= FuzzyMatchThreshold)
                {
                    key = bestKey;
                    return true;
                }
            }

            return false;
        }

        // Splits off any leading/trailing run of non-letter characters (numbers, punctuation,
        // symbols, whitespace) so they can be merged back untouched after the core is resolved.
        private static void SplitEdges(string input, out string prefix, out string core, out string suffix)
        {
            var leadingMatch = LeadingNonLetterPattern.Match(input);
            prefix = leadingMatch.Success ? leadingMatch.Value : string.Empty;

            var remainder = input.Substring(prefix.Length);
            var trailingMatch = TrailingNonLetterPattern.Match(remainder);
            suffix = trailingMatch.Success ? trailingMatch.Value : string.Empty;

            core = suffix.Length > 0 ? remainder.Substring(0, remainder.Length - suffix.Length) : remainder;
        }

        /// <summary>
        /// Explicit-key templated lookup for strings that mix static English scaffolding with
        /// runtime data (e.g. "Select {0} Materials"). No fuzzy matching — the key must be exact.
        /// </summary>
        public static string Format(string key, params object[] args) => Format(key, TextCaseOption.Normal, args);

        /// <summary>
        /// Same as <see cref="Format(string, object[])"/>, with <paramref name="textCase"/> applied
        /// to the resolved template before the args are substituted in.
        /// </summary>
        public static string Format(string key, TextCaseOption textCase, params object[] args)
        {
            if (!_loaded) LoadFromPrefs();
            try
            {
                var template = ApplyTextCase(ResolveKeyOnly(key), textCase);
                return args is { Length: > 0 } ? string.Format(template, args) : template;
            }
            catch (Exception ex)
            {
                return key;
            }
        }

        /// <summary>
        /// Count-aware variant of <see cref="Format(string, object[])"/> for templates that carry a
        /// parenthesized plural suffix (e.g. "{0} day(s)"). Resolves the key, strips/keeps each
        /// "(x)" marker via <see cref="Helpers.Pluralize"/> based on <paramref name="count"/>
        /// (singular when count &lt;= 1, plural otherwise), then substitutes <paramref name="count"/>
        /// as the sole "{0}" arg. <paramref name="textCase"/> is applied to the resolved template
        /// first, matching <see cref="Format(string, TextCaseOption, object[])"/>.
        /// </summary>
        public static string FormatPlural(string key, long count, TextCaseOption textCase = TextCaseOption.Normal)
        {
            if (!_loaded) LoadFromPrefs();
            try
            {
                var template = ApplyTextCase(ResolveKeyOnly(key), textCase);
                return string.Format(Helpers.Pluralize(template, count), count);
            }
            catch (Exception ex)
            {
                return key;
            }
        }

        private static string ResolveKeyOnly(string key)
        {
            if (TryLookupKey(key, out var content)) return content;
            LogManager.LogWarning($"[Localize] Key '{key}' not found in any language map.");
            return key; // last resort, never blank
        }

        private static void LoadEnglishReferenceMap()
        {
            if (!TryLoadLanguageMap(ReferenceLanguage, out _englishMap))
            {
                LogManager.LogWarning($"[Localize] Resources/{ResourcesPath.Localization.Language(ReferenceLanguage)}.json not found — no keys/content loaded yet. Run Tools/Localization/Generate en.json.");
                _englishMap = new Dictionary<string, string>();
            }

            _englishContentToKeyExact = new Dictionary<string, string>();
            _englishContentList = new List<(string, string)>();
            foreach (var pair in _englishMap)
            {
                var normalized = NormalizeForMatch(pair.Value);
                if (string.IsNullOrEmpty(normalized)) continue;
                _englishContentToKeyExact[normalized] = pair.Key; // last writer wins on duplicate content
                _englishContentList.Add((pair.Key, normalized));
            }
        }

        // Loads Resources/Localization/FontMap.json (language code -> font asset name). Missing or
        // malformed file just means no fonts get applied (LoadFontForLanguage logs per-language) —
        // never a fatal load error.
        private static void LoadFontMap()
        {
            var json = ResourcesLoader.LoadText(ResourcesPath.Localization.FontMap);
            if (json == null)
            {
                LogManager.LogWarning($"[Localize] Resources/{ResourcesPath.Localization.FontMap}.json not found — no fonts will be applied. Add it to map language codes to a font asset name.");
                _fontMap = new Dictionary<string, string>();
                return;
            }

            try
            {
                _fontMap = JsonConvert.DeserializeObject<Dictionary<string, string>>(json.text) ?? new Dictionary<string, string>();
            }
            catch (Exception ex)
            {
                _fontMap = new Dictionary<string, string>();
            }
        }

        // Resolves languageCode -> font asset name via FontMap.json, then loads that asset from
        // Resources/Localization/Fonts/<fontAssetName>.asset. The font asset keeps its own original
        // file name — several languages can point at the same entry in FontMap.json to share one font.
        // Public so callers that need a *specific* language's font (not necessarily the active one —
        // e.g. LanguagePopupController rendering every language's own name in its own script) can
        // resolve it directly instead of only having access to CurrentFont.
        public static TMP_FontAsset LoadFontForLanguage(string languageCode)
        {
            if (!_fontMap.TryGetValue(languageCode, out var fontAssetName) || string.IsNullOrEmpty(fontAssetName))
            {
                LogManager.LogWarning($"[Localize] No FontMap.json entry for language '{languageCode}' — text keeps whatever font it shipped with.");
                return null;
            }

            var font = ResourcesLoader.Load<TMP_FontAsset>(ResourcesPath.Localization.Font(fontAssetName));
            if (font == null)
                LogManager.LogWarning($"[Localize] FontMap.json maps '{languageCode}' -> '{fontAssetName}', but Resources/Localization/Fonts/{fontAssetName}.asset was not found.");
            return font;
        }

        /// <summary>
        /// Resolves the equivalent styled material for <paramref name="font"/>, given the style
        /// suffix of whatever material a TMP_Text was using before its font was swapped (see
        /// LocalizedText.ApplyFont). Rather than requiring a hand-duplicated "&lt;font&gt; -
        /// &lt;suffix&gt;" material per font, this generates one at runtime: it clones
        /// <paramref name="font"/>'s own default material (already correctly bound to that font's
        /// atlas texture and glyph metrics) and copies over the style-only shader properties
        /// (outline/shadow/stroke color, width, softness, etc.) from a single shared style-source
        /// material — see <see cref="ResourcesPath.Localization.StyleMaterial"/>. Result is cached
        /// per (font, suffix) so it's only built once. Returns null (safe no-op — caller keeps the
        /// font's plain default material) if the style-source material doesn't exist.
        /// </summary>
        public static Material ResolveMaterialVariant(TMP_FontAsset font, string materialSuffix)
        {
            if (font == null || string.IsNullOrEmpty(materialSuffix)) return null;

            var key = (font, materialSuffix);
            if (_materialVariantCache.TryGetValue(key, out var cached)) return cached;

            var styleSource = ResourcesLoader.Load<Material>(ResourcesPath.Localization.StyleMaterial(materialSuffix));
            if (styleSource == null)
            {
                LogManager.LogWarning($"[Localize] No '{materialSuffix}' style material found — using the default material for font '{font.name}' instead.");
                return null;
            }

            var variant = new Material(font.material) { name = $"{font.name} - {materialSuffix} (Generated)" };
            CopyStyleProperties(styleSource, variant);
            _materialVariantCache[key] = variant;
            return variant;
        }

        /// <summary>
        /// Applies the active language font (and material preset variant if applicable) to <paramref name="target"/>.
        /// Safe to call on dynamic text components updated from scripts without LocalizedText.
        /// </summary>
        public static void ApplyFont(TMP_Text target)
        {
            if (target == null) return;
            var font = CurrentFont;
            if (font == null || target.font == font) return;

            string suffix = ExtractMaterialSuffix(target.fontSharedMaterial, target.font);
            target.font = font;
            if (!string.IsNullOrEmpty(suffix))
            {
                var variant = ResolveMaterialVariant(font, suffix);
                if (variant != null) target.fontSharedMaterial = variant;
            }
        }

        public static string ExtractMaterialSuffix(Material material, TMP_FontAsset font)
        {
            if (material == null) return null;
            string matName = material.name;
            if (matName.EndsWith(" (Generated)"))
                matName = matName.Substring(0, matName.Length - " (Generated)".Length);

            if (font != null && matName.StartsWith(font.name + " - "))
                return matName.Substring(font.name.Length + 3);

            int dashIdx = matName.IndexOf(" - ", StringComparison.Ordinal);
            if (dashIdx >= 0)
                return matName.Substring(dashIdx + 3);

            return null;
        }

        // Copies every style-relevant shader property (color/float/vector/int) from `source` onto
        // `target`, skipping textures (target keeps its own font atlas) and anything in
        // _atlasSpecificShaderProperties (target keeps its own atlas-matched metrics). Also copies
        // shader keywords (e.g. the outline/underlay/glow ON/OFF toggles TMP's SDF shader uses) and
        // render queue, since those aren't reachable through Shader.GetProperty* but are still part
        // of "what a style looks like".
        private static void CopyStyleProperties(Material source, Material target)
        {
            var shader = source.shader;
            var propertyCount = shader.GetPropertyCount();
            for (var i = 0; i < propertyCount; i++)
            {
                var propertyName = shader.GetPropertyName(i);
                if (_atlasSpecificShaderProperties.Contains(propertyName)) continue;
                if (!target.HasProperty(propertyName)) continue;

                switch (shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Color:
                        target.SetColor(propertyName, source.GetColor(propertyName));
                        break;
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range:
                        target.SetFloat(propertyName, source.GetFloat(propertyName));
                        break;
                    case ShaderPropertyType.Vector:
                        target.SetVector(propertyName, source.GetVector(propertyName));
                        break;
                    case ShaderPropertyType.Int:
                        target.SetInt(propertyName, source.GetInt(propertyName));
                        break;
                    // Texture deliberately excluded — target keeps its own font's atlas/face texture.
                }
            }

            target.shaderKeywords = source.shaderKeywords;
            target.renderQueue = source.renderQueue;
        }

        private static bool TryLoadLanguageMap(string languageCode, out Dictionary<string, string> map)
        {
            map = null;
            var json = ResourcesLoader.LoadText(ResourcesPath.Localization.Language(languageCode));
            if (json == null) return false;

            try
            {
                map = JsonConvert.DeserializeObject<Dictionary<string, string>>(json.text) ?? new Dictionary<string, string>();
                return true;
            }
            catch (Exception ex)
            {
                map = null;
                return false;
            }
        }

        // Lowercase + trim + collapse internal whitespace runs to a single space. Punctuation is
        // deliberately kept — it distinguishes e.g. "Delete Account" from "Delete Account?".
        private static string NormalizeForMatch(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var trimmed = text.Trim().ToLowerInvariant();
            return Regex.Replace(trimmed, @"\s+", " ");
        }

        // Normalized Levenshtein ratio: 1 - editDistance / max(len(a), len(b)).
        private static float ComputeSimilarity(string a, string b)
        {
            if (a.Length == 0 && b.Length == 0) return 1f;
            var maxLen = Mathf.Max(a.Length, b.Length);
            if (maxLen == 0) return 1f;

            var distance = LevenshteinDistance(a, b);
            return 1f - (float)distance / maxLen;
        }

        private static int LevenshteinDistance(string a, string b)
        {
            var lenA = a.Length;
            var lenB = b.Length;
            var dist = new int[lenA + 1, lenB + 1];

            for (var i = 0; i <= lenA; i++) dist[i, 0] = i;
            for (var j = 0; j <= lenB; j++) dist[0, j] = j;

            for (var i = 1; i <= lenA; i++)
            {
                for (var j = 1; j <= lenB; j++)
                {
                    var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    dist[i, j] = Mathf.Min(
                        dist[i - 1, j] + 1,      // deletion
                        Mathf.Min(
                            dist[i, j - 1] + 1,  // insertion
                            dist[i - 1, j - 1] + cost)); // substitution
                }
            }

            return dist[lenA, lenB];
        }

        /// <summary>
        /// Developer-triggered sanity check (see Tools/Localization/Run Self-Test menu item) —
        /// asserts the priority order and fallback behavior of Resolve/Format without needing
        /// Play mode or any prefab/scene changes. Logs pass/fail via LogManager; never throws.
        /// Public (not internal) because the Editor menu item that calls this lives in a separate
        /// assembly (Assembly-CSharp-Editor) — this project has no asmdef/InternalsVisibleTo setup.
        /// </summary>
        public static bool RunSelfTest()
        {
            if (!_loaded) LoadFromPrefs();
            var allPassed = true;

            allPassed &= SelfTestAssert(_englishMap.Count > 0,
                $"en.json has entries (count={_englishMap.Count}) — run Tools/Localization/Generate en.json first if this fails.");

            foreach (var pair in _englishMap)
            {
                // Resolve is a pure key lookup now — must return exactly what ResolveKeyOnly does.
                allPassed &= SelfTestAssert(Resolve(pair.Key) == ResolveKeyOnly(pair.Key),
                    $"Resolve('{pair.Key}') returns the key's content directly.");

                // Content -> key matching now lives entirely in TryFindKeyForEnglishContent
                // (editor-migration-only) — exact English content must still map back to its key.
                allPassed &= SelfTestAssert(
                    TryFindKeyForEnglishContent(pair.Value, out var foundKey) && foundKey == pair.Key,
                    $"TryFindKeyForEnglishContent('{Truncate(pair.Value)}') finds key '{pair.Key}' via exact content match.");

                // One-character typo on a long enough string should still resolve via the fuzzy path.
                // A single-char edit needs length >= 10 to keep the similarity ratio (1 - 1/len) at
                // or above the 90% threshold — shorter strings would legitimately fail this check.
                if (pair.Value.Length >= 10)
                {
                    var typo = pair.Value.Remove(pair.Value.Length - 1) + "x";
                    allPassed &= SelfTestAssert(
                        TryFindKeyForEnglishContent(typo, out var typoKey) && typoKey == pair.Key,
                        $"TryFindKeyForEnglishContent('{Truncate(typo)}') (typo) still finds '{pair.Key}' via fuzzy match >= {FuzzyMatchThreshold:P0}.");
                }

                break; // one representative entry is enough for a smoke test; avoid O(n^2) log spam
            }

            const string unrelated = "Completely unrelated sentence that matches nothing in en.json at all";
            allPassed &= SelfTestAssert(!TryFindKeyForEnglishContent(unrelated, out _),
                "TryFindKeyForEnglishContent() on a wholly unrelated sentence finds no key.");

            allPassed &= SelfTestAssert(Resolve("__self_test_missing_key__") == null,
                "Resolve() on an unknown key returns null (caller leaves the current text unchanged).");

            allPassed &= SelfTestAssert(Format("__self_test_missing_key__", "x") == "__self_test_missing_key__",
                "Format() on a missing key falls back to the key itself, never throws.");

            LogManager.Log($"[Localize] RunSelfTest {(allPassed ? "PASSED" : "FAILED")}.");
            return allPassed;
        }

        private static bool SelfTestAssert(bool condition, string description)
        {
            if (condition)
            {
                LogManager.Log($"[Localize.SelfTest] PASS — {description}");
            }
            else
            {
                LogManager.LogWarning($"[Localize.SelfTest] FAIL — {description}");
            }
            return condition;
        }

        private static string Truncate(string s) => s.Length <= 40 ? s : s.Substring(0, 40) + "...";
    }
}
