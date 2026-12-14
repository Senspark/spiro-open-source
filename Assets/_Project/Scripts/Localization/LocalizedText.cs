using System;
using TMPro;
using UnityEngine;

namespace Spiro.Localization
{
    /// <summary>
    /// Attach to any GameObject that has a TMP_Text component showing user-facing copy.
    ///   - <see cref="localizationKey"/> (Inspector-authored) is the source-of-truth key resolved
    ///     the first time this component is enabled. Use
    ///     Tools/Localization/Backfill LocalizedText Keys to populate it in bulk on existing
    ///     scenes/prefabs from their current design-time text.
    ///   - Callers set/update text explicitly via <see cref="SetText(string)"/> (always a key now)
    ///     or <see cref="SetText(string, object[])"/> — there is no passive interception of
    ///     `tmp.text = ...` writes (see docs/localization.md for why).
    ///   - If <see cref="SetText(string)"/>'s key doesn't resolve: with <see cref="localizationKey"/>
    ///     set (this instance has a real authored/backfilled key), the current display is left
    ///     untouched; with <see cref="localizationKey"/> still empty (not yet migrated), the raw
    ///     input is written as-is instead — see <see cref="ResolveInto"/>.
    ///   - Switching the active language re-fonts and re-resolves automatically by re-running
    ///     LocalizationService.Resolve against <c>_currentKey</c> — the real key, not whatever
    ///     display text happens to be on screen — so repeated language switches (including back to
    ///     English) always re-translate correctly.
    ///   - Two Inspector toggles opt a specific instance out of the defaults (both true): `translate`
    ///     — skip LocalizationService entirely and show the raw SetText input as-is; `changeFont` —
    ///     keep the design-time font/material instead of swapping it on language change.
    ///
    /// AutoBugReporter is not used here — it is scoped to LoadingSceneManager only (see
    /// docs/auto_bug_report.md); errors in this hot path are just logged locally.
    /// </summary>
    [DisallowMultipleComponent]
    public class LocalizedText : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("The localization key resolved on enable / language change. Type it directly, or run Tools/Localization/Backfill LocalizedText Keys to derive it from this object's current text.")]
        private string localizationKey;

        [SerializeField]
        [Tooltip("Casing applied to this text's resolved content. Normal = unchanged (default).")]
        private TextCaseOption textCase = TextCaseOption.Normal;

        [SerializeField]
        [Tooltip("If false, this text is never run through LocalizationService — whatever was passed to SetText (or args-formatted) is shown as-is, unaffected by language switches.")]
        private bool translate = true;

        [SerializeField]
        [Tooltip("If false, this text keeps its design-time font/material — language switches never re-font it.")]
        private bool changeFont = true;

        public bool isDebug = false;
        
        

        private TMP_Text _target;

        // The style suffix (e.g. "OutlineBlack") of this instance's DESIGN-TIME material, captured
        // once in ApplyFont's first call and reused forever after — never re-derived from whatever
        // material happens to be assigned on a later call. A later material is either a runtime-
        // generated variant (named "<font> - <suffix> (Generated)", which would re-parse as a
        // corrupted suffix) or Unity's own auto-reset default for the previous font (whose name
        // doesn't follow the "<font> - <suffix>" convention at all, parsing to null) — re-deriving
        // from either silently loses the style on every subsequent font swap. See
        // docs/localization.md "Material presets across a font swap".
        private string _materialSuffix;
        private bool _materialSuffixCaptured;

        // A one-off case override from SetText(key, textCase, args), replayed on the next
        // language switch / enable without touching the persistent `textCase` field.
        private TextCaseOption? _lastCaseOverride;

        // The key actually in effect right now. Seeded from `localizationKey` on first use, and
        // updated whenever SetText(key) is called at runtime with a different key — so a later
        // language switch re-resolves from whichever key was last actually used, not the stale
        // Inspector value, while still defaulting to the Inspector-authored key for labels no
        // script ever calls SetText on.
        private string _currentKey;

        // Args of the last templated SetText(key, args), or null if the last set was a plain key.
        // Remembered so OnEnable / language change can re-run Format(_currentKey, _lastArgs) and
        // reproduce the formatted string in the (possibly new) language — instead of re-resolving the
        // bare key (which drops the args) or, worse, a stale earlier plain key (e.g. "free") that would
        // clobber the formatted text. Cleared by the plain SetText(key) path.
        // Caveat: like _currentKey, this only knows what was passed to SetText — code that writes
        // `.text` directly (bypassing SetText) on a templated label will be overwritten by these args
        // on the next language switch. Always drive localized labels through SetText, never `.text`.
        private object[] _lastArgs;
        private bool HasFormattedText => _lastArgs != null;

        // Set by SetTextPlural: remembers this label was last set as a count-aware plural so a later
        // enable / language switch re-runs LocalizationService.FormatPlural(_currentKey, _pluralCount)
        // — re-resolving the plural suffix ("(s)"/"(e)"/…) in the newly active language rather than
        // re-formatting a bare template that would leave the marker literally on screen. Cleared by
        // the plain SetText paths so a label can be switched back off plural.
        private bool _isPlural;
        private long _pluralCount;

        private void Awake()
        {
            _target = GetComponent<TMP_Text>();
        }

        private void OnEnable()
        {
            if (_target == null) _target = GetComponent<TMP_Text>();
            if (_target == null)
            {
                LogManager.LogWarning($"[LocalizedText] No TMP_Text component on '{name}'.");
                return;
            }


            Log($"OnEnable: current key {localizationKey}");

            if (_currentKey == null) _currentKey = localizationKey;

            LocalizationService.OnLanguageChanged += HandleLanguageChanged;

            ApplyFont();
            ReapplyText();
        }

        private void OnDisable()
        {
            LocalizationService.OnLanguageChanged -= HandleLanguageChanged;
        }

        private void HandleLanguageChanged()
        {
            ApplyFont();
            ReapplyText();
        }

        // Re-render _currentKey into the target for the active language. Uses the remembered args when
        // the last set was templated (so a formatted string like "Free (4/5)" re-translates in place on
        // a language switch), otherwise re-resolves the plain key. Called on enable and language change.
        private void ReapplyText()
        {
            if (_target == null || !translate) return;
            if (_isPlural)
            {
                _target.text = LocalizationService.FormatPlural(_currentKey, _pluralCount, _lastCaseOverride ?? textCase);
                return;
            }
            if (HasFormattedText)
            {
                _target.text = LocalizationService.Format(_currentKey, _lastCaseOverride ?? textCase, _lastArgs);
                return;
            }
            ResolveInto(_currentKey);
        }

        /// <summary>
        /// Resolves <paramref name="key"/> (always a real localization key — see
        /// LocalizationService.Resolve) and displays it, applying this instance's current
        /// <see cref="textCase"/>. This is the plain (non-templated) counterpart to
        /// <see cref="SetText(string, object[])"/>. If <paramref name="key"/> doesn't resolve to
        /// anything: with <see cref="localizationKey"/> set, the currently-displayed text is left
        /// untouched; with <see cref="localizationKey"/> still empty (not yet migrated), `key` is
        /// written to the display as-is — see <see cref="ResolveInto"/>.
        /// </summary>
        public void SetText(string key, TextCaseOption textCase)
        {
            _lastCaseOverride = textCase;
            _lastArgs = null;
            _isPlural = false;
            if (_target == null) _target = GetComponent<TMP_Text>();
            if (_target == null) return;

            if (!translate)
            {
                _target.text = key;
                return;
            }

            _currentKey = key;
            ResolveInto(key);
        }

        public void SetText(string key)
        {
            _lastCaseOverride = null;
            _lastArgs = null; // a plain key is re-resolvable on enable / language change
            _isPlural = false; // switching off any previous plural set
            // Lazily resolve the target (mirrors OnEnable) so SetText also works when called before
            // this GameObject has ever been enabled — e.g. writing a shadow label that's still
            // inactive. Without this the write is silently dropped and OnEnable later resolves the
            // stale design-time text instead.
            if (_target == null) _target = GetComponent<TMP_Text>();
            if (_target == null) return;

            if (!translate)
            {
                _target.text = key;
                return;
            }

            _currentKey = key;
            ResolveInto(key);
        }

        /// <summary>
        /// Resolves <paramref name="key"/> as an exact-key template (see
        /// LocalizationService.Format) with <paramref name="args"/> substituted in, applying this
        /// instance's current <see cref="textCase"/>. Use for strings that mix static localizable
        /// scaffolding with runtime data, e.g. SetText("select_x_materials", itemType).
        /// </summary>
        public void SetText(string key, params object[] args) => SetText(key, textCase, args);

        /// <summary>
        /// Same as <see cref="SetText(string, object[])"/>, with a one-off <paramref name="textCase"/>
        /// override that does not change this instance's persistent case setting.
        /// </summary>
        public void SetText(string key, TextCaseOption textCase, params object[] args)
        {
            _lastCaseOverride = textCase;
            _isPlural = false; // switching off any previous plural set
            // Lazily resolve the target (see SetText(string)) so args-formatted writes to a
            // still-inactive label (e.g. a shadow overlay) aren't silently dropped.
            if (_target == null) _target = GetComponent<TMP_Text>();
            if (_target == null) return;

            // Format resolves + substitutes args in one shot, so the result is written directly
            // rather than routed through ResolveInto — re-running Resolve() over an
            // already-substituted string (e.g. "Select Fish Materials") is not a real key anyway and
            // would lose the substitution. The key + args are remembered below so a later enable /
            // language switch re-Formats them correctly (see docs/localization.md).
            _target.text = !translate
                ? (args is { Length: > 0 } ? string.Format(key, args) : key)
                : LocalizationService.Format(key, textCase, args ?? Array.Empty<object>());

            // Remember the key + args so OnEnable / language change can re-Format them (re-translating
            // "Free (4/5)" in place) instead of re-resolving a bare or stale key and clobbering it.
            _currentKey = key;
            _lastArgs = args is { Length: > 0 } ? args : null;
        }

        /// <summary>
        /// The LocalizedText on <paramref name="label"/>'s GameObject, added at runtime when the prefab
        /// has none — for labels filled from code (e.g. pooled list rows) so they still get the active
        /// language's font and re-render on a language switch. Returns null when <paramref name="label"/> is null.
        /// </summary>
        public static LocalizedText GetOrAdd(TMP_Text label)
        {
            if (label == null) return null;
            return label.TryGetComponent(out LocalizedText localized)
                ? localized
                : label.gameObject.AddComponent<LocalizedText>();
        }

        /// <summary>
        /// Count-aware plural counterpart to <see cref="SetText(string, object[])"/> for templates
        /// carrying a parenthesized plural suffix (e.g. "streak_overview" = "{0} day(s)"). Resolves
        /// the marker for <paramref name="count"/> and substitutes it as "{0}" via
        /// LocalizationService.FormatPlural. The key + count are remembered so a later enable /
        /// language switch re-Formats the plural in the newly active language instead of clobbering
        /// it with a stale template. Use for pluralizable counts, e.g.
        /// SetTextPlural("streak_overview", streak).
        /// </summary>
        public void SetTextPlural(string key, long count)
        {
            _lastCaseOverride = null;
            _lastArgs = null;
            // Lazily resolve the target (see SetText(string)) so a write to a still-inactive label
            // isn't silently dropped.
            if (_target == null) _target = GetComponent<TMP_Text>();
            if (_target == null) return;

            _isPlural = true;
            _pluralCount = count;
            _currentKey = key;

            _target.text = !translate
                ? string.Format(Helpers.Pluralize(key, count), count)
                : LocalizationService.FormatPlural(key, count, textCase);
        }

        // Resolves `key` and writes the result to `_target.text`. `key` is always a real
        // localization key now — there is nothing left to guess or convert. If it doesn't resolve
        // to anything (LocalizationService.Resolve returns null):
        //   - localizationKey is set (this instance was authored/backfilled with a real key) ->
        //     leave the currently-displayed text untouched, since `key` is presumably a bad/typo'd
        //     key and clobbering the display with it would be worse than leaving the old text.
        //   - localizationKey is still empty (this instance hasn't been migrated yet — one of the
        //     ~90 pre-refactor call sites passing literal English content or dynamic runtime data,
        //     see docs/localization.md) -> write `key` straight to _target.text as-is, same
        //     as pre-refactor behavior, so those call sites keep working until migrated.
        private void ResolveInto(string key)
        {
            if (_target == null || !translate) return;
            if (string.IsNullOrEmpty(key)) return; // nothing to resolve — leave the current text untouched

            var effectiveCase = _lastCaseOverride ?? textCase;

            Log($"Before resolve: key {key}");
            var resolved = LocalizationService.Resolve(key, effectiveCase);
            if (resolved == null)
            {
                if (string.IsNullOrEmpty(localizationKey)) _target.text = key;
                return;
            }
            _target.text = resolved;
            Log($"After resolve: current text {_target.text}");
        }

        private void ApplyFont()
        {
            if (!changeFont) return;

            var font = LocalizationService.CurrentFont;
            if (font == null || _target == null) return;

            // Capture the style suffix ONCE, from the untouched design-time material — this first
            // ApplyFont call always runs before anything else has touched .font/.fontSharedMaterial
            // (called from OnEnable, ahead of ResolveInto), so it's the only point where the
            // material reliably still matches TMP's "<font> - <suffix>" preset naming.
            if (!_materialSuffixCaptured)
            {
                _materialSuffix = ExtractMaterialSuffix(_target.fontSharedMaterial, _target.font);
                _materialSuffixCaptured = true;
            }

            // Reassigning .font also resets fontSharedMaterial to the new font's plain default —
            // re-apply the captured style suffix (Outline/Shadow/Stroke/etc.) for the new font below.
            _target.font = font;

            if (_materialSuffix != null)
            {
                var variant = LocalizationService.ResolveMaterialVariant(font, _materialSuffix);
                if (variant != null) _target.fontSharedMaterial = variant;
            }
        }

        // The style suffix of `material` relative to `font`'s TMP preset naming convention
        // ("<font> - <suffix>", e.g. "LiberationSans SDF - OutlineBlack"), or null if `material` is
        // already that font's plain default — nothing to preserve across a font swap in that case.
        private static string ExtractMaterialSuffix(Material material, TMP_FontAsset font)
        {
            if (material == null || font == null) return null;
            var prefix = font.name + " - ";
            return material.name.StartsWith(prefix) ? material.name.Substring(prefix.Length) : null;
        }

        private void Log(string message)
        {
            if (isDebug)
            {
                LogManager.Log($"[LocalizedText] {message}");
            }
        }
    }
}
