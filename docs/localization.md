# Localization

A runtime localization system: one static service tracks the active language/font and resolves a
real snake_case localization key to the correct display text, and a per-GameObject component
(`LocalizedText`) applies it to each `TMP_Text`. Text is only translated when explicitly written
through `LocalizedText.SetText(...)` — there is no passive/global interception of TMP text
changes. Every call site that displays localizable copy holds a cached reference to the sibling
`LocalizedText` and calls `SetText(...)` instead of assigning `.text` directly.

**Key-only resolution (current design)**: `LocalizedText`/`LocalizationService` no longer try to
guess whether an input string is a key or raw English content. Every key `LocalizedText` resolves —
on `OnEnable`, on a language switch, or via `SetText(string)` — is always treated as a real
snake_case key. The key itself is authored once, directly in the Inspector, via the new
`localizationKey` serialized field — `OnEnable` no longer reads the sibling `TMP_Text.text` to
infer a key. If a key doesn't exist in the active language's map (or the English fallback), nothing
is guessed or converted: whatever is currently displayed is left exactly as it is. See "Key
resolution algorithm" and "`LocalizedText` component" below for the full contract, and
"Editor tooling" for `LocalizedTextKeyBackfill`, the one-time migration tool that derives
`localizationKey` for existing components from their current (pre-refactor) design-time text.

**Why not passive interception**: an earlier version of this system subscribed once, globally, to
TMP's `TMPro_EventManager.TEXT_CHANGED_EVENT` and re-translated whatever any script wrote to
`.text` on a TMP_Text with a `LocalizedText` sibling — no call-site changes needed. That design
caused a real production Android crash: `GenerateTextMesh()` fires `TEXT_CHANGED_EVENT`
unconditionally, even from `ForceMeshUpdate()` itself, font/material swaps, and layout rebuilds —
so the resolve → `ForceMeshUpdate()` cycle could recursively re-enter the dispatch until the native
call stack overflowed (confirmed via a symbolicated stack chaining back into `GenerateTextMesh`
~185 times). A reentrancy guard patched the crash, but the design could still silently miss a
dispatch (the guard drops it with only a "picked up on the next Canvas rebuild" hope, which isn't
always true for a one-shot update). The explicit `SetText(...)` model has no passive observation to
guard against — this whole problem class doesn't exist anymore.

## What it does

- `LocalizationService` (static class) loads every language's JSON from `Resources/Localization/`,
  tracks the active language + font, and resolves a real key to the active language's text.
- `LocalizedText` (MonoBehaviour) sits next to a `TMP_Text` component.
  - `[SerializeField] private string localizationKey` — the Inspector-authored source-of-truth key.
    Type it directly, or run `Tools/Localization/Backfill LocalizedText Keys` to derive it in bulk
    from a component's current design-time text (see "Editor tooling").
  - `SetText(string key)` — `key` is always a real localization key now. Resolves it (mirroring
    `LocalizationService.Resolve`) and writes the result. If `key` doesn't resolve to anything:
    - `localizationKey` is set (this instance has a real authored/backfilled key) — the
      currently-displayed text is left untouched rather than overwritten with the raw, unresolved key.
    - `localizationKey` is still empty (this instance hasn't been migrated yet) — `key` is written to
      the display as-is, same as pre-refactor behavior, so un-migrated call sites keep working.
  - `SetText(string key, params object[] args)` / `SetText(string key, TextCaseOption textCase, params object[] args)`
    — resolves `key` as an exact-match template and substitutes `args`, mirroring
    `LocalizationService.Format`. The 3-arg overload takes a one-off case override without changing
    the instance's persistent `textCase` field. A templated set remembers its args in `_lastArgs`
    (see next bullet).
  - On the first `OnEnable`, it resolves from `localizationKey` (falling back to whatever key
    `SetText` was last called with, if any — see `_currentKey`) and re-applies on every
    `LocalizationService.OnLanguageChanged`, via `ReapplyText()`. `ReapplyText` re-runs
    `LocalizationService.Format(_currentKey, _lastArgs)` when the last set was templated (`_lastArgs`
    is non-null) so a formatted string like `"Free (4/5)"` **re-translates in place** in the new
    language; otherwise it re-resolves the plain `_currentKey`. This both keeps templated labels
    correct across language switches **and** avoids a bug where such a label reverted to a stale
    earlier plain key on re-enable — e.g. a diamond shop cell showing `"Free (4/5)"` via
    `free_ads_remaining` reverting to `"Free"` (from an earlier `SetText("free")`) when the shop was
    reopened. A subsequent plain `SetText(string)` clears `_lastArgs`.
    Caveat: `_lastArgs` only tracks what was passed to `SetText`; writing `.text` directly on a
    templated label will be overwritten by the remembered args on the next language switch — always
    drive localized labels through `SetText`, never `.text`.
  - `SetText` lazily resolves the sibling `TMP_Text` (`_target ??= GetComponent<TMP_Text>()`, the
    same fallback `OnEnable` uses), so **`SetText` works even before the GameObject has ever been
    enabled** — e.g. writing a shadow/overlay label that starts inactive.
- `LocalizationService.Format(key, args)` is the underlying service call for templated strings
  (e.g. `"Select {0} Materials"`) — call sites that have a `LocalizedText` sibling should go through
  `LocalizedText.SetText(key, args)` instead so the component's stored state stays in sync (see
  below); `Format` is called directly only as a defensive fallback when no `LocalizedText` is found.
- `LocalizationService.FormatPlural(key, count)` / `LocalizedText.SetTextPlural(key, count)` are the
  count-aware variants for templates that carry a **parenthesized plural suffix**, e.g.
  `"streak_overview": "{0} day(s)"`. The suffix is resolved by `Helpers.Pluralize(text, count)`:
  each `(x)` run is dropped when `count <= 1` (singular — also 0/negative) and kept as its inner
  text `x` otherwise (plural) — `"{0} day(s)"` → `"1 day"` / `"3 days"`, `"{0} Tag(e)"` → `"1 Tag"` /
  `"3 Tage"`, likewise `fr "{0} jour(s)"`, `es "{0} día(s)"`, `pt "{0} dia(s)"`. Languages with no
  number-based inflection just carry no marker and pass through unchanged (`zh "{0}天"`, `ja "{0}日"`,
  `ko "{0}일"`, `vi "{0} ngày"`, `tr "{0} gün"`, `hi "{0} दिन"`); Russian's 3-form plural can't be
  expressed as a single suffix, so `ru` uses the neutral marker-less `"{0} дн."`. Pluralize runs on
  the resolved template **before** `string.Format` substitutes the count, and `LocalizedText`
  remembers `_isPlural`/`_pluralCount` so a language switch re-Formats the plural in the newly active
  language (same reasoning as `_lastArgs` for templated `SetText`) rather than freezing the marker on
  screen. `Helpers.Pluralize` is a pure string transform (no localization state), so it's reusable
  for any parenthesized-suffix plural, not just `streak_overview`.

> **Follow-up migration still open — read before touching call sites**: roughly 90 existing
> `LocalizedText.SetText(...)` call sites across ~35 files (predating this key-only refactor) pass
> either hardcoded literal English strings (e.g. `SetText("Delete Account")`) or genuinely dynamic
> runtime data (prices, item display names, stat values — e.g. `SetText(priceString)`,
> `SetText(upperFishName)`) instead of a real key. `ResolveInto`'s fallback (see "Key resolution
> algorithm" below) means these call sites **keep working as before by default**: as long as the
> `LocalizedText` instance's `localizationKey` field is empty, an unresolved `SetText` input is
> written to the TMP text as-is, exactly like pre-refactor. The risk is `LocalizedTextKeyBackfill`
> (or a manually-typed key) populating `localizationKey` on one of these instances by matching
> whatever *placeholder* design-time text happened to be baked into the prefab — once `localizationKey`
> is non-empty, that instance switches to the strict contract and a later dynamic/literal `SetText`
> call that fails to resolve will freeze on stale text instead of updating. Each site still needs a
> per-site decision, not a mechanical fix: literal English copy should be migrated to pass its real
> key instead (mirroring what `LocalizedTextKeyBackfill` does for prefab/scene content, but for
> C# string-literal call sites); genuinely non-localizable dynamic data should have `translate`
> unchecked in the Inspector on that specific `LocalizedText` instance so `SetText` takes the
> raw-passthrough path instead of key resolution (see "`translate`" below) — don't rely on the
> empty-`localizationKey` fallback as a permanent solution, since a stray backfill match can silently
> flip that instance to the strict contract. This audit/migration was deliberately left out of the
> initial key-only refactor and is still open.

> **Naming note**: `LocalizedText.SetText` is this project's own API, unrelated to TMP_Text's own
> `SetText(string, params object[])` method (which just assembles a formatted string into `.text`
> without any translation). Don't confuse the two when reading call sites — `tmpText.SetText(...)`
> is TMP's, `localizedText.SetText(...)` is this system's.

## Architecture

```
LoadingSceneManager.PreloadAndNavigateAsync()
  └─ CreateSceneInfrastructure()
  └─ SetupLocalizationService()                     [Loading/LoadingSceneManager.cs]
        LocalizationService.LoadFromPrefs()
          - loads en.json (always, as the fuzzy-match reference)
          - loads the saved/active language's JSON + TMP_FontAsset

Each TMP GameObject in scenes/prefabs
  └─ LocalizedText (sibling of TMP_Text)
        [SerializeField] localizationKey — Inspector-authored key, source of truth
        OnEnable: applies current font, resolves from localizationKey (seeds `_currentKey`)
        SetText(key): resolves `key` and writes it; on a miss, leaves text untouched if
          localizationKey is set, else writes `key` as-is (see "Key resolution algorithm")
        SetText(key, args): resolves + substitutes args via Format, writes the result directly
        Reacts to LocalizationService.OnLanguageChanged (re-font + re-resolve from `_currentKey`)

Calling code
  └─ caches the sibling LocalizedText (GetComponent, once, e.g. in Awake) and calls
     localizedText.SetText(...) at every point that used to assign `.text` directly
```

### Persistence

The chosen language code lives in `SaveManager.Get<LocalizationSaveData>().language`
(`Shared/SaveData/LocalizationSaveData.cs`), written by `LocalizationService.SetLanguage()` via
`SaveManager.Save()` + `Flush()` — one AES-encrypted file, `localization.sav`, under
`Application.persistentDataPath/save/` (see `docs/save_system.md`). It's a device/app preference,
not session data, so `LocalizationSaveData` overrides `PersistThroughLogout => true`: it is the one
exception (alongside `TesterSaveData`) that `SaveManager.DeleteAll()` (logout, kick, account
deletion, "Clear All Local Data" cheat) does **not** wipe — the user's chosen language survives all
of those.

### Why `LocalizedText` re-resolves from `_currentKey`, not `_target.text`

Earlier versions of this system re-derived the key to resolve from whatever was currently sitting
in `_target.text` — either by slugifying design-time text on first `OnEnable`, or by re-running
`Resolve`'s exact/fuzzy content-matching directly against `_target.text` on every resolve. Both were
guessing: the slug wasn't necessarily a real key, and content-matching depended on the displayed
text still resembling real English copy closely enough to match.

`LocalizedText` now holds `_currentKey` — the actual key in effect — as an explicit field, never
inferred from displayed text. It's seeded from the Inspector-authored `localizationKey` on first use
and updated whenever `SetText(key)` is called at runtime with a different key, so a later language
switch (`HandleLanguageChanged`) always re-resolves from `LocalizationService.Resolve(_currentKey)`
— the real key, not a guess.

## Key resolution algorithm

Keys are snake_case English (e.g. `delete_account`). `LocalizationService.Resolve(key, textCase)` is
a pure key lookup — no guessing, no content-matching:

1. Look up `key` in the active language's map (`_currentLanguageMap`). If found, return its content
   (with `textCase` applied).
2. Else look up `key` in the English map (`_englishMap`) as a fallback, logging a warning (the
   active language's JSON is missing an entry `en.json` has). If found, return that content.
3. Else — `key` isn't a known key at all. Return `null` (logged once per unique key via
   `LogManager.Log`, tag `[Localize]`). **`Resolve` itself never blanks or corrupts text and never
   falls back to echoing the input** — a `null` return just means "not a known key," full stop. What
   the caller does with that `null` is up to it: `LocalizedText.ResolveInto` treats it differently
   depending on whether the instance has been migrated —
   - `localizationKey` is set (a real authored/backfilled key) — don't touch `_target.text` at all,
     since echoing a raw key string onto screen would be worse than leaving the previous text in place.
   - `localizationKey` is still empty (not yet migrated — see the follow-up migration note above) —
     write the unresolved input to `_target.text` as-is, reproducing pre-refactor behavior for call
     sites that haven't been given a real key yet.

**Error handling**: `Resolve` wraps its whole body in try/catch — any unexpected exception is
logged and `null` is returned (same "leave text alone" contract as an unknown key), so a
localization bug can never take down a screen.

### Content matching moved to editor-time only

The old exact/fuzzy English-content matching (turning raw display text like `"Delete Account"`
back into its key `delete_account`) is **no longer part of the runtime `Resolve` path**. It still
exists, as `LocalizationService.TryFindKeyForEnglishContent(content, out key)` — a public
editor-migration helper used only by the `LocalizedTextKeyBackfill` tool (see "Editor tooling")
to populate `localizationKey` in bulk from a component's current design-time text. The algorithm
itself is unchanged:

1. **Numbers/symbols are never translated.** Any leading/trailing run of non-letter characters
   (digits, punctuation, symbols, whitespace — e.g. the `"3 "` in `"3 Fish"`, or the `"!"` in
   `"Fish!"`) is split off before matching; if nothing but non-letters remain, there's no key to find.
2. **Exact normalized English-content match** — the letter-only core, normalized (lowercase,
   trimmed, whitespace runs collapsed to one space; punctuation is kept, since it distinguishes
   e.g. "Delete Account" from "Delete Account?") and looked up against a reverse map built from
   `en.json`.
3. **Fuzzy match** (only attempted when the normalized string is at least 4 characters — shorter
   strings make a 90% threshold meaningless) — normalized Levenshtein ratio
   (`1 - editDistance / max(len(a), len(b))`) against every English content entry; the best match
   is used if it scores `>= 0.90`.
4. Otherwise returns `false`/`key = null` — no match found, needs a manually-typed key.

## `LocalizedText` component

`Assets/_Project/Scripts/Localization/LocalizedText.cs`. The sibling `TMP_Text` is fetched via
`GetComponent` in `Awake`. `[DisallowMultipleComponent]` so the bulk-attach Editor tool is
idempotent on re-runs. Four serialized fields:

- `localizationKey` (`string`, defaults to empty) — the key resolved on `OnEnable`/language change.
  Type it directly in the Inspector, or run `Tools/Localization/Backfill LocalizedText Keys` to
  derive it in bulk from this component's current design-time text (see "Editor tooling"). If left
  empty and no key is ever passed to `SetText`, the component simply shows whatever design-time text
  is already baked into the TMP component — nothing is resolved. Also gates `ResolveInto`'s
  behavior on an unresolved `SetText`/`OnEnable` key: empty means "not yet migrated," so the raw
  input is written as-is instead of being left alone (see "Key resolution algorithm").
- `textCase` (`TextCaseOption`, defaults to `Normal`) — see "Controlling casing for on-screen
  `LocalizedText`" below.
- `translate` (`bool`, defaults to `true`) — when unchecked in the Inspector, `LocalizationService.
  Resolve`/`Format` is skipped entirely for that instance: `SetText` writes its raw input (args-
  substituted via a plain `string.Format` if `SetText(key, args)` was used) straight to `.text`, and
  `ResolveInto` no-ops on every later call, so it's unaffected by language switches. Use for content
  that must always stay exactly as authored regardless of the active language (e.g. a brand name, a
  raw code/SKU label) — **and, under the current key-only contract, for any `SetText` call site that
  passes non-key dynamic data** (see the follow-up migration note above).
- `changeFont` (`bool`, defaults to `true`) — when unchecked, `ApplyFont()` no-ops for that instance,
  leaving whatever font/material the TMP component shipped with; language switches never re-font it.
  Use for text that must keep a specific custom font even when the active language's font differs.

`textCase`/`translate`/`changeFont` default to values that keep every existing `LocalizedText` in
every prefab behaving as before until someone opts a specific instance out; `localizationKey`
defaults to empty, which is why `LocalizedTextKeyBackfill` exists — to populate it in bulk on
components that predate this field.

**No `ForceMeshUpdate()`**: the old design needed it because a write from `HandleObservedTextChanged`
happened *inside* `GenerateTextMesh()`'s own event dispatch, leaving the mesh for the old text
already uploaded that pass. An explicit `SetText(...)` call is a normal top-level assignment — like
any other `tmp.text = ...` in the codebase — so TMP's own `CanvasUpdateRegistry` rebuild pass is
sufficient; there is no stale-frame problem to work around.

**Authoring pattern for new `LocalizedText` components** — attach the component (directly, or via
`Tools/Localization/Attach LocalizedText`), type the real key into `localizationKey` in the
Inspector, and cache the sibling `LocalizedText` once (typically `Awake`) for any call site that
needs to update it at runtime — passing the same key (or a different one) to `SetText`:

```csharp
[SerializeField] public TMP_Text titleText;
private LocalizedText _titleLocalized;

private void Awake()
{
    _titleLocalized = titleText != null ? titleText.GetComponent<LocalizedText>() : null;
}

public void Configure(...)
{
    // "delete_account" must already exist as a key in en.json/vi.json.
    if (_titleLocalized != null) _titleLocalized.SetText("delete_account");
}
```

For a GameObject built procedurally in code (no design-time prefab, so `LocalizedTextAttacher`
never had a chance to attach one), add the component at creation time instead:

```csharp
var localized = go.AddComponent<LocalizedText>();
localized.SetText(key);
```

For a prefab label that is filled from code but was never given a `LocalizedText` in the prefab,
use `LocalizedText.GetOrAdd(tmp)` — it returns the existing component or adds one at runtime (null
only when `tmp` is null). Writing `tmp.text = LocalizationService.FormatPlural(...)` / `Format(...)`
directly translates the string but **never swaps the font**, so JA/ZH/KO/HI glyphs render as
missing boxes; going through the component runs `ApplyFont()` on enable and on every language
switch, and re-formats the stored key/args/count in the new language. Used by the community rows'
mutual-friends label (`FriendItem`, `FriendSeeAllItem`, `FollowerItem`), ProfileScene's follower
preview line (`PopupProfile.nameOfFollowList`) and FollowScene's title (`FollowerScene.titleText`):

```csharp
var mutualLocalized = LocalizedText.GetOrAdd(mutualText);
if (mutualLocalized != null) mutualLocalized.SetTextPlural("mutual_friends_count", count);
```

## Output casing (`TextCaseOption`)

`LocalizationService.Resolve(input, textCase = TextCaseOption.Normal)` and
`LocalizationService.Format(key, textCase, args)` both accept an optional `TextCaseOption` that
transforms the **already-resolved** output before it's returned:

| Value | Effect |
|---|---|
| `Normal` (default) | Content exactly as stored in the language JSON — same behavior as before this option existed. |
| `UpperAll` | `ToUpperInvariant()` on the resolved string. |
| `UpperFirst` | First character uppercased, rest untouched. |
| `LowerAll` | `ToLowerInvariant()` on the resolved string. |
| `UpperEach` | First character of *each word* (start of string or after whitespace) uppercased, rest untouched — e.g. `"star core fusion"` → `"Star Core Fusion"`. |

Casing is applied as the very last step, after the key lookup — it never affects which key resolves
(the key is looked up verbatim; casing only transforms the *content* that comes back).

`Format(key, args)` (no case argument) still works unchanged — it forwards to
`Format(key, TextCaseOption.Normal, args)`. Callers that want a cased template pass the enum
explicitly: `LocalizationService.Format("select_x_materials", TextCaseOption.UpperAll, itemType)`.

### Controlling casing for on-screen `LocalizedText` — the service param alone isn't enough

`LocalizationService.Resolve`'s `textCase` parameter only matters if *something* passes a
non-default value on every resolve. But `LocalizedText`'s internal `ResolveInto` — the only call
site that actually drives what's on screen — re-resolves automatically from two places with no
caller present each time: `OnEnable` (first show) and `HandleLanguageChanged` (language switch).
There's no place in that flow for a one-off caller to say "make this uppercase" every time.

So the case choice lives on the **`LocalizedText` component itself**:

- `[SerializeField] private TextCaseOption textCase` — set per-instance in the Inspector (defaults
  to `Normal`, so every existing `LocalizedText` in every prefab is unaffected until someone opts a
  specific instance in).
- `SetText(key, TextCaseOption, args)` — a one-off case override for a single templated call,
  stored in `_lastCaseOverride` and replayed on the next language switch same as everything else,
  without touching the persistent `textCase` field.

Every internal resolve (`OnEnable`, `HandleLanguageChanged`) goes through the same `ResolveInto`,
which calls `LocalizationService.Resolve(_currentKey, effectiveCase)` using
`_lastCaseOverride ?? textCase` — so the casing choice survives language switches without needing
to be re-specified each time. Since resolution is now a pure key lookup, casing can never affect
*which* key resolves — there's no content-matching step left for casing to interfere with.

## Data files

- `Assets/_Project/Resources/Localization/<lang>.json` — flat `{ "key": "content", ... }` map,
  loaded via `ResourcesLoader.LoadText` + `Newtonsoft.Json` (`JsonConvert.DeserializeObject
  <Dictionary<string,string>>`; Unity's `JsonUtility` can't deserialize a flat dictionary).
- `Assets/_Project/Resources/Localization/FontMap.json` — flat `{ "langCode": "fontAssetName", ... }`
  map, same loading mechanism as the language JSONs. Maps a language code to the **name of a font
  asset** (not the language code itself) — see "Font mapping" below.
- `Assets/_Project/Resources/Localization/Fonts/<fontAssetName>.asset` — a `TMP_FontAsset`, loaded
  via `ResourcesLoader.Load<TMP_FontAsset>` once `FontMap.json` has resolved the language code to
  this file's name.
- **Adding a new language**: drop `<lang>.json` into the folder above, add a `"<lang>": "<fontAssetName>"`
  entry to `FontMap.json` (reusing an existing font asset name if one already covers this language's
  character set, or pointing at a new one you generate — see "Font Asset Creator" below), then call
  `LocalizationService.SetLanguage("<lang>")`. No code changes needed.
- Supported languages (12 total): `en` (English, reference language), `vi` (Vietnamese), `zh` (Chinese
  Simplified), `ja` (Japanese), `ko` (Korean), `de` (German), `fr` (French), `es` (Spanish), `pt`
  (Portuguese-Brazil — this already covers the "Brazil" market, no separate `pt-BR` file needed), `ru`
  (Russian), `tr` (Turkish/Türkiye), `hi` (Hindi/India) — each `<lang>.json` has the same key set as
  `en.json` (values translated, `{0}`/`{1}` format placeholders and inline `<sprite>`/`<color>` markup
  preserved as-is). The `zh`/`ja`/`ko`/`de`/`fr`/`es`/`pt`/`ru`/`tr`/`hi` translations were
  machine-drafted and still need native-speaker review before shipping, especially the subscription
  auto-renew and account-deletion copy.

### Font mapping (`FontMap.json`)

Font assets keep their **own original file name** (e.g. `LiberationSans SDF.asset`) instead of being
renamed to match a language code — `FontMap.json` is the single place that maps each language code
to the font asset it should use, so multiple languages can point at the same font asset without any
renaming or duplication:

```json
{
    "en": "LiberationSans SDF",
    "vi": "BeVietnamPro-Regular SDF",
    "de": "NotoSans-Regular SDF",
    "fr": "NotoSans-Regular SDF",
    "es": "NotoSans-Regular SDF",
    "pt": "NotoSans-Regular SDF",
    "ru": "NotoSans-Regular SDF",
    "tr": "NotoSans-Regular SDF",
    "zh": "NotoSansSC-Regular SDF",
    "ja": "NotoSansJP-Regular SDF",
    "ko": "NotoSansKR-Regular SDF",
    "hi": "NotoSansDevanagari-Regular SDF"
}
```

`de`/`fr`/`es`/`pt`/`ru`/`tr` deliberately share one `NotoSans-Regular SDF` asset — [Noto Sans](https://fonts.google.com/noto/specimen/Noto+Sans)
covers Latin Extended (all Western-European accents, including Turkish's `ı`/`İ`/`ğ`/`ş`/`ç`/`ö`/`ü`)
**and** Cyrillic in a single font file, so one atlas serves all six languages instead of generating
near-identical ones per language. This asset's `m_AtlasPopulationMode` is `Dynamic` (glyphs are
rasterized from the source `.ttf` on demand at runtime, not pre-baked into a fixed set), so `tr`
needed **no new font asset at all** — it was reused as-is. `zh`/`ja`/`ko` each need their own font
([Noto Sans SC](https://fonts.google.com/noto/specimen/Noto+Sans+SC), [Noto Sans JP](https://fonts.google.com/noto/specimen/Noto+Sans+JP),
[Noto Sans KR](https://fonts.google.com/noto/specimen/Noto+Sans+KR)) since CJK character sets don't overlap, and `hi` needs its own
Devanagari font ([Noto Sans Devanagari](https://fonts.google.com/noto/specimen/Noto+Sans+Devanagari))
since Devanagari is a wholly different Unicode block Noto Sans (Latin/Cyrillic) doesn't cover. As of
this writing these `.asset` files (`NotoSansSC-Regular SDF`, `NotoSansJP-Regular SDF`,
`NotoSansKR-Regular SDF`, `NotoSansDevanagari-Regular SDF`) still need to be generated manually — see
"Font Asset Creator" below — until then `LocalizedText.ApplyFont()` no-ops for `zh`/`ja`/`ko`/`hi`
and those languages render with whatever font the TMP component shipped with (same safe fallback as
any other unresolved `FontMap.json` entry).

`LocalizationService.LoadFontMap()` loads this file once (alongside `en.json`) during
`LoadFromPrefs()`. `LoadFontForLanguage(languageCode)` looks up the font asset name for a language
and loads it from `Resources/Localization/Fonts/<fontAssetName>.asset`; this runs both at boot
(`LoadFromPrefs`) and on every `SetLanguage(...)` call, so `CurrentFont` always matches the active
language. To add a language, add/reuse a `"code": "fontAssetName"` line here — no need to touch
`LocalizationService.cs`. If a language code has no entry (or the named asset can't be found),
`CurrentFont` is `null` and `LogManager.LogWarning` explains why — `LocalizedText.ApplyFont()`
simply no-ops in that case, leaving whatever font the TMP component shipped with.

### Material presets across a font swap

Reassigning `TMP_Text.font` (which `LocalizedText.ApplyFont()` does on every `OnEnable` and language
switch) also resets `fontSharedMaterial` to the new font's plain default material — TMP does this
internally, not something this project's code triggers directly. Left alone, that means any TMP text
using a styled material preset (outline, drop shadow, stroke, etc.) would silently lose that styling
the moment the active language's font asset differs from the one the material was authored against.

Rather than hand-duplicating a `"<FontAssetName> - <Suffix>"` material per font (which would mean
redoing this for every future language), styled variants are **generated once at runtime** from a
single shared style catalog:

- **Style catalog**: the existing 10 sibling materials under
  `Assets/ThirdParty/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF - <Suffix>.mat`
  (`BlackShadow`, `OutlineBlack`, `OutlineBrown`, `OutlineBrownLight`, `OutlineCyan`, `OutlineGreen`,
  `OutlineGreenHeavy`, `OutlineStep`, `OutlineTime`, `StrokeBlue`) are the only style assets that
  need to exist, ever — `ResourcesPath.Localization.StyleMaterial(suffix)` always resolves against
  this one catalog regardless of which font is being localized.
- **`LocalizedText.ApplyFont()`** extracts the style suffix **once**, from the TMP_Text's
  design-time material relative to its design-time font's name (`ExtractMaterialSuffix`, matching
  TMP's own `"<font> - <suffix>"` material-preset naming) — `null` if that material is already the
  font's plain default, nothing to preserve. The captured value (`_materialSuffix`,
  `_materialSuffixCaptured`) is cached on the component and reused on every later call; it is never
  re-derived from whatever material happens to be assigned at that point. This matters because a
  later call's *current* material is either a runtime-generated variant (named
  `"<font> - <suffix> (Generated)"`, which would re-parse as a corrupted suffix — see
  `ResolveMaterialVariant` below) or Unity's own auto-reset default material for the previous font
  (assigned automatically when `.font` is reassigned; its name doesn't follow the
  `"<font> - <suffix>"` convention at all, so it parses to `null`). Re-deriving from either would
  silently drop the style on the very next font swap, leaving the text with whichever font's plain
  default material happens to render like — which differs per font (e.g. `LiberationSans SDF`'s own
  default material has a non-zero outline width, `BeVietnamPro-Regular SDF`'s has `0`), producing an
  inconsistent-looking outline across repeated language switches. Capturing once, from the
  untouched design-time material, avoids this entirely — unlike text content (which now
  deliberately *does* re-derive from `_target.text`, see above), the material suffix has no
  self-describing source to re-derive from once it's been swapped, so it must be captured once
  and never touched again.
- **`LocalizationService.ResolveMaterialVariant(font, suffix)`** — if a suffix was captured, this
  loads the style-source material (`Fonts & Materials/LiberationSans SDF - <suffix>`), clones
  `font.material` (the *target* font's own default material — already correctly bound to that font's
  atlas texture and glyph metrics), and copies over only the style-relevant shader properties
  (`CopyStyleProperties`: colors, floats, vectors, ints, shader keywords, render queue) from the
  style source onto the clone. Atlas-specific properties (`_TextureWidth`, `_TextureHeight`,
  `_GradientScale`, `_WeightNormal`, `_WeightBold`, `_ScaleRatioA/B/C`, `_PerspectiveFilter`) and the
  face texture itself are deliberately **not** copied — the clone keeps the target font's own values
  for those, since they describe the atlas, not the visual style. Results are cached per
  `(font, suffix)` in `_materialVariantCache` so each combination is only generated once for the
  life of the app.
- If the style-source material for a suffix doesn't exist, this is a safe no-op — the text keeps the
  new font's plain default material and a `[Localize]` warning is logged.

**Adding a new language never requires new material assets** — only a new `TMP_FontAsset` (via the
manual Font Asset Creator step below) and a `FontMap.json` entry. The 10-material style catalog is
shared by every font automatically.

**Adding a new style** (an 11th suffix beyond the current 10) does still require one manual asset —
add the new `LiberationSans SDF - <Suffix>.mat` to the style catalog folder (same manual-only rule as
the Font Asset Creator step below, since this project's rules don't allow scripting edits to
non-script Unity assets) — after that it works for every font with no further per-font duplication.

## Switching language at runtime

- **`LocalizationService.GetAvailableLanguages()`** — returns every language code that has a JSON
  file under `Resources/Localization/` (e.g. `["en", "vi"]`), discovered by scanning the folder via
  `ResourcesLoader.LoadAll<TextAsset>("Localization")` rather than a hardcoded list (`FontMap.json`
  is excluded since it isn't a language file). Dropping a new `<lang>.json` into that folder is
  enough for it to appear here — no code change needed.
- **Cheat panel** — `CheatManagerApp.cs`'s "Localization" group registers a `change_language` cheat
  (`CheatInputType.Language`) whose dropdown is populated from `GetAvailableLanguages()` at build
  time and calls `LocalizationService.SetLanguage(langCode)` on Run. `CheatPanelUI.CreateCommandRow`
  renders it (`case CheatInputType.Language`), preselecting whichever code `LocalizationService.
  CurrentLanguage` currently is. This is a dev-only cheat and applies immediately on Run — unlike the
  real Settings-screen picker below, there's no separate select/apply step.
- **Real Settings-screen language picker** — see "Language picker (`LanguagePopupController`)" below.

### Language picker (`LanguagePopupController`)

The player-facing language picker, opened from a "Language" button in `SettingScene.prefab`
(`SettingSceneManager.languageButton` → `OnLanguage()` → `PopupManager.Instance.ShowLanguagePopup()`).

- **Prefab**: `Assets/_Project/Resources/Prefabs/Popups/LanguagePopup.prefab`, registered as
  `PopupManager.Language` ("LanguagePopup"). Follows the same dim-background + `Card` structure as
  every other popup (see `docs/popup_manager.md`).
- **Controller**: `Assets/_Project/Scripts/Setting/LanguagePopupController.cs`. On `OnEnable`, it
  builds one row per code returned by `LocalizationService.GetAvailableLanguages()` (instantiated
  from an inactive `optionRowTemplate`, cached after the first build) and seeds `_pendingLanguage`
  from `LocalizationService.CurrentLanguage`.
- **Display names**: `LocalizationService` only exposes raw codes (`"en"`, `"vi"`, …) — there is no
  code → human-readable-name mapping in the service, by design (see "Switching language at runtime"
  above: languages are discovered dynamically, not from a hardcoded list). `LanguagePopupController`
  keeps its own small `LanguageDisplayNames` dictionary (each language's name written in its own
  script, e.g. `"Tiếng Việt"`, `"日本語"`) purely for this UI's row labels — these names are
  intentionally **not** run through `LocalizedText`/`LocalizationService.Resolve`, since a language's
  own name in a language picker is conventionally shown in that language's own script regardless of
  the currently-active UI language. Add an entry here (not to any `<lang>.json`) when a new language
  is added to `Resources/Localization/`.
- **Per-row font, independent of the active language**: because each row shows a language's own name
  in its own script regardless of which language is currently active (e.g. the row for `zh` must
  render `"中文"` correctly even while the UI is in English), `BuildOptionsIfNeeded` resolves each
  row's font directly via `LocalizationService.LoadFontForLanguage(code)` (now `public`, previously
  private — only `LoadFromPrefs`/`SetLanguage` called it, for `CurrentFont`) and assigns it straight
  to that row's `TMP_Text.font`. This label has no `LocalizedText` sibling, so it never gets re-fonted
  by a language switch elsewhere — the font is set once, per row, at build time. If a language's font
  asset isn't found (e.g. the CJK/Cyrillic fonts noted as not-yet-generated in "Font mapping" above),
  `LoadFontForLanguage` returns `null` and the row keeps whatever font `optionRowTemplate`'s label
  shipped with, same safe-fallback contract as `LocalizedText.ApplyFont()`.
- **Per-row outline material survives the font swap too**: reassigning `TMP_Text.font` resets
  `fontSharedMaterial` to the new font's plain default (see "Material presets across a font swap"
  above) — since this row label has no `LocalizedText` sibling to handle that, `BuildOptionsIfNeeded`
  does it inline instead of skipping it: it captures the template row's design-time material's style
  suffix via its own private `ExtractMaterialSuffix` (same logic as `LocalizedText.ExtractMaterialSuffix`,
  duplicated rather than shared since the two classes have no common base), reassigns `.font`, then
  reapplies the equivalent styled variant via `LocalizationService.ResolveMaterialVariant(font, suffix)`.
  Without this step every row's outline silently reverted to the new font's plain default the moment
  its font was swapped, even though `LocalizedText`-driven labels elsewhere never showed the problem.
- **Two-step select/apply, one shared function**: every row's `Button.onClick` calls the same
  `SetLanguage(string languageCode)` — it only updates `_pendingLanguage`/`_hasUserSelected` and
  refreshes the Check + row-background highlight, it does **not** call
  `LocalizationService.SetLanguage`.
- **`Apply()` / `Close()` — no inspector button fields, wired manually in the Editor**: both are
  public parameterless methods meant to be hooked up directly to a button's `OnClick()` in the
  Inspector (there's no `applyButton`/`closeButton` field on the controller). `Apply()` commits
  `_pendingLanguage` via `LocalizationService.SetLanguage(...)`, then hides the popup
  (`PopupManager.HideLanguagePopup()`). Pressing Apply without tapping any row re-applies the
  language the popup opened with (a no-op, since `_pendingLanguage` was seeded from
  `LocalizationService.CurrentLanguage` in `OnEnable`). `Close()` just hides the popup without
  touching `_pendingLanguage` or calling `LocalizationService.SetLanguage` — for a cancel/close
  button.
- **Check icon marks the actually-applied language, not whatever is tapped**: `RefreshHighlight()`
  sets `Check.SetActive(true)` on whichever row's code equals `LocalizationService.CurrentLanguage`,
  unconditionally — so on a fresh open, the currently-applied language already shows a checkmark,
  and tapping other rows around does not move it. It only moves once `Apply()` actually changes
  `CurrentLanguage`.
- **Two row-background sprites — one resting, one for the tapped row**: the row's own background
  `Image` (the row root's `Image` component, cached per-row as `OptionRow.RowImage`, its original
  sprite cached as `OptionRow.DefaultRowSprite`) carries two Editor-assigned `Sprite` fields:
  `pendingRowSprite` (resting background — shown on every row that isn't the one just tapped,
  including the applied row, whose state is carried by `Check` instead) and `selectedRowSprite`
  (shown only on the row the user just tapped this session, before `Apply`). `_hasUserSelected` (a
  bool, separate from `_pendingLanguage`) starts `false` every time the popup opens (`OnEnable`) and
  flips to `true` the first time `SetLanguage` runs. In `RefreshHighlight()`, a row shows
  `selectedRowSprite` only when it's the one the user just tapped (`_hasUserSelected && row.Code ==
  _pendingLanguage`) **and** it isn't already the current language — tapping the already-applied
  row is not a pending change, so it stays on the resting background too. Every other row shows
  `pendingRowSprite` (falling back to its own `DefaultRowSprite` if `pendingRowSprite` is
  unassigned). `Apply()` resets `_hasUserSelected` back to `false` right after committing, so the
  tapped row's highlighted background reverts to resting the instant a language is applied (before
  the popup hides) and the checkmark moves to the newly-applied row instead. If `selectedRowSprite`
  is left unassigned in the Inspector, that swap is skipped and the row falls through to
  `pendingRowSprite` — a safe no-op, same fallback pattern as the font resolution above.

## Startup language (`AppConfig.DefaultLanguage`)

`LocalizationService.LoadFromPrefs()` always loads `en.json` as the fuzzy-match reference
(`ReferenceLanguage` — hardcoded "en", never configurable, since untouched call sites keep passing
raw English literals regardless of active language). Separately, the language a **fresh install**
starts on (i.e. before `LocalizationSaveData.language` has ever been written) comes from
`AppConfig.DefaultLanguage`, sourced from `"Default_language"` in
`Assets/_Project/Resources/AppConfig.json` (defaults to `"en"` if the key is missing/empty). Edit
that JSON value (e.g. to `"vi"`) to test a different startup language without touching code — once
a language has actually been set (via `SetLanguage`, e.g. from a language-picker UI), the saved
preference always wins over `AppConfig.DefaultLanguage` on subsequent boots. If `TryLoadLanguageMap`
fails for the resolved language (saved or default), `LoadFromPrefs` falls back to `en`/`_englishMap`
regardless of what `AppConfig.DefaultLanguage` was set to.

### Font Asset Creator — manual step, not scripted

Generating a `TMP_FontAsset` from a `.ttf` requires Unity's Font Asset Creator UI — this project's
rules don't allow scripting edits to non-script Unity assets, and creating a font atlas is exactly
that kind of asset. To generate the English font asset:

1. Window → TextMeshPro → Font Asset Creator.
2. Source Font File: `Assets/_Project/Resources/assets/fonts/SpaceMono-Regular.ttf`.
3. Sampling Point Size: Auto Sizing (or a fixed size like 90 — not load-bearing for correctness,
   only atlas sharpness).
4. Padding 5, Packing Method Optimum, Atlas Resolution 1024×1024 (increase for a future language
   that needs a larger/non-Latin character set).
5. Character Set: ASCII is sufficient for English.
6. Generate Font Atlas → Save as `Assets/_Project/Resources/Localization/Fonts/<fontAssetName>.asset`
   (name it after the font itself, e.g. `LiberationSans.asset` — not after a language code, since one
   asset can serve several languages via `FontMap.json`).
7. Add (or reuse) a `"<lang>": "<fontAssetName>"` entry in `FontMap.json` so
   `LocalizationService` picks it up for that language.

Until a language's `FontMap.json` entry resolves to an asset that actually exists,
`ResourcesLoader.Load<TMP_FontAsset>(...)` returns `null` and `LocalizedText.ApplyFont()` is a
deliberate no-op — TMP components keep whatever font they shipped with; nothing breaks.

**Generating the fonts for `de`/`fr`/`es`/`pt`/`ru`/`zh`/`ja`/`ko`/`hi`** (already wired into
`FontMap.json` above; `tr` needs no new asset — see below):

1. **`NotoSans-Regular SDF`** (shared by `de`, `fr`, `es`, `pt`, `ru`, and now `tr`) — download
   [Noto Sans](https://fonts.google.com/noto/specimen/Noto+Sans) Regular. Character Set: Latin
   Extended + Cyrillic (Custom Range, or Custom Characters pasted from the language JSONs) — the
   existing asset in this repo already uses **Dynamic** atlas population mode (confirmed via
   `m_AtlasPopulationMode: 1` in the `.asset` file), so it rasterizes glyphs from the source `.ttf`
   on demand rather than a fixed pre-baked set — that's why `tr` (Turkish, added for the Türkiye
   market) needed **zero new font work**: it just got a `FontMap.json` entry pointing at this
   already-existing asset, since Turkish's special Latin letters (`ı`/`İ`/`ğ`/`ş`) are already inside
   Noto Sans's Latin Extended range and the Dynamic atlas fetches them from `NotoSans-Regular.ttf`
   (already present in this folder) automatically at runtime. Save as `Fonts/NotoSans-Regular SDF.asset`.
2. **`NotoSansSC-Regular SDF`** (`zh`), **`NotoSansJP-Regular SDF`** (`ja`),
   **`NotoSansKR-Regular SDF`** (`ko`) — download [Noto Sans SC](https://fonts.google.com/noto/specimen/Noto+Sans+SC),
   [Noto Sans JP](https://fonts.google.com/noto/specimen/Noto+Sans+JP), [Noto Sans KR](https://fonts.google.com/noto/specimen/Noto+Sans+KR)
   respectively. Use **Dynamic** atlas population mode (not Static) for all three — CJK character
   sets run into the thousands, so pre-baking every glyph is impractical; Dynamic populates glyphs
   from the source font on demand at runtime instead. Keep the source `.ttf`/`.otf` reachable (e.g.
   alongside the other font sources in this folder) since Dynamic mode needs it at runtime, not just
   at atlas-creation time.
3. **`NotoSansDevanagari-Regular SDF`** (`hi`, added for the India market) — download
   [Noto Sans Devanagari](https://fonts.google.com/noto/specimen/Noto+Sans+Devanagari) Regular. This
   is a genuinely new font, not a reuse: Devanagari (the script Hindi is written in) is a completely
   separate Unicode block from Latin/Cyrillic, so none of the existing font assets in this project
   cover it. Use **Dynamic** atlas population mode (Devanagari also has a large glyph count with
   conjunct/ligature forms, same reasoning as the CJK fonts above). Keep the source `.ttf` reachable
   in this folder for the same runtime-lookup reason.
4. For all of the above, follow steps 1–2 and 4 from the English steps at the top of this section
   (Font Asset Creator window, Padding 5 / Packing Method Optimum), then save into
   `Assets/_Project/Resources/Localization/Fonts/` with the exact asset name already listed in
   `FontMap.json` — no further code or JSON changes needed once the `.asset` exists at that path.

## Editor tooling

`Assets/_Project/Scripts/Editor/Localization/`, following the same dry-run/apply/git-clean-check
safety pattern as the sibling `TmpAutoSizeAudit` tool (`GetGitDirtyReason()` was hoisted from
`TmpAutoSizeScanner.cs` into the shared `TmpProjectScanUtility.cs` so both tool families use one
implementation):

- `LocalizationKeyGenerator.cs` — `Slugify(text)` (strip leading/trailing runs of non-letters —
  digits, punctuation, whitespace — → lowercase → keep only letters/digits → collapse
  punctuation/whitespace runs to `_`) and `GenerateKeys(...)` (dedupes collisions with a numeric
  suffix). Editor-only, never runs at runtime. Used only when baking brand-new keys for `en.json`
  from scratch (`LocalizationBakeTool`, below) — unrelated to matching existing content back to an
  existing key, which is `LocalizationService.TryFindKeyForEnglishContent` (see "Content matching
  moved to editor-time only" above).
- `LocalizationBakeTool.cs` — runs the existing `TmpTextContentScanner` (already built, read-only,
  walks every scene/prefab for `TMP_Text` content), dedupes identical text, skips anything that
  already looks like a key or is nested-prefab-instance duplicate, slugifies the rest, and writes
  `en.json`. **Merges into any existing `en.json` rather than overwriting it** — this preserves keys
  the scanner can never discover, like every `Format(...)` template key (see below), which only
  exist as runtime call-site data, never as static scene/prefab text.
- `LocalizedTextAttacher.cs` — mirrors `TmpAutoSizeScanner`'s scan/apply structure to bulk-add
  `LocalizedText` to every discovered `TMP_Text` that doesn't already have it. Skips (reports only)
  TMP components living inside a nested prefab instance, for the same reason `TmpAutoSizeScanner`
  does — attaching there would create a per-instance override on the wrong asset. Only reaches
  design-time scene/prefab content — GameObjects built procedurally in code (no prefab asset for
  the tool to scan) still need `gameObject.AddComponent<LocalizedText>()` at the point they're
  instantiated (see the `LocalizedText` component section above).
- `LocalizedTextKeyBackfill.cs` — the migration tool for the key-only refactor. Scans every
  already-attached `LocalizedText` component (`GetComponentsInChildren<LocalizedText>(true)`, not
  raw `TMP_Text`), and for each one whose `localizationKey` is still empty, reads the sibling
  `TMP_Text.text` (the pre-refactor design-time English content) and calls
  `LocalizationService.TryFindKeyForEnglishContent` to find its key, writing the result into
  `localizationKey` via `SerializedObject`/`SerializedProperty` (so it works uniformly on live
  GameObjects and `PrefabUtility.LoadPrefabContents` roots). Components that already have a key are
  left untouched (never overwritten); components with no content match are reported as needing a
  manually-typed key. Mirrors `LocalizedTextAttacher`'s dry-run/apply/git-clean-check structure, but
  its nested-prefab-instance handling differs: a nested instance is only skipped when its
  `TMP_Text.m_text` is untouched from the source prefab (`SerializedProperty.prefabOverride ==
  false`) — that content gets backfilled once the source prefab itself is scanned. If the instance's
  text *is* overridden (e.g. a shared header prefab like `BGLine` reused per-screen with a different
  title each time — `TitleText` shows "PROFILE" in `ProfileScene`, "SETTINGS" in `SettingScene`,
  etc.), the source prefab's own text is just a placeholder and will never match that content, so the
  tool matches against the overridden text and writes `localizationKey` as a per-instance property
  override on that instance too, the same way the text itself is already overridden — it never
  touches the shared source prefab.
- `LocalizationEditorWindow.cs` — menu items, all user-invoked only:
  - `Tools/Localization/Generate en.json (Dry Run)` / `(Write File)`
  - `Tools/Localization/Attach LocalizedText (Dry Run)` / `(Apply)`
  - `Tools/Localization/Backfill LocalizedText Keys (Dry Run)` / `(Apply)`
  - `Tools/Localization/Run Self-Test` — runs `LocalizationService.RunSelfTest()` (see Testing below)

These tools are the **only** way scene/prefab files get modified for this feature (adding
`LocalizedText` components, or backfilling `localizationKey`) — never a direct asset-file edit.
`Apply` refuses to run on a dirty git tree so every change is reviewable as its own diff, same as
the auto-size audit tool.

## `Format(key, args)` — templated strings

### Why templated strings need `Format`

The global-event interception makes "no call-site changes" work for **plain literal/whole-string**
assignments (`tmp.text = "Delete Account";`) — the event fires with the *exact* string that was
assigned, and that string can be looked up or fuzzy-matched as-is.

It does **not** work for interpolated strings that fuse English scaffolding with runtime data
(`tmp.text = $"Select {itemType} Materials";`). By the time the event fires, the string already has
data substituted in (e.g. `"Select Fish Materials"`) — there is no stable template left to
fuzzy-match against, and matching a growing space of data-varying strings against static English
content risks matching the wrong key (or never matching at all as the data varies). These call
sites were migrated to `LocalizationService.Format(key, args)` during implementation, where the
`en.json` content is itself a `string.Format`-style template (`"Select {0} Materials"`).

### Migration inventory

79 call sites across 32 files were migrated from `tmp.text = $"..."` (or an equivalent interpolated
local variable feeding a TMP field) to `LocalizationService.Format(...)`. Representative examples:

| Call site | Before | After |
|---|---|---|
| `Fusion/FusionInventoryPopup.cs` | `mainTitleText.text = $"Select {itemType} Materials – {materialRarityName}";` | `LocalizationService.Format("select_x_materials", itemType, materialRarityName)` |
| `Leaderboard/LeaderboardSceneManager.cs` | `seasonCountdownText.text = $"{label} {days}D {hours}H {minutes}M";` | `Format("countdown_dhm", label, days, hours, minutes)` |
| `Setting/SettingSceneManager.cs` | `versionText.text = $"Version {Application.version}";` | `Format("version_label", Application.version)` |

`UI/RewardPopupController.cs`'s step-count label (`"STEP"`/`"STEPS"` pluralization) and the
`fraction_progress` (`"{0}/{1}"`) key formerly shared by `Inventory/InventoryItemCell.cs`,
`Fusion/PopupFusionInventoryMain.cs`, and 6 other files were both part of the 18 pure
placeholder/symbol keys reverted back to raw interpolation — see "Update — pure placeholder/symbol
templates were reverted back to raw interpolation" above. The inner
`LocalizationService.Resolve(_stepCount <= 1 ? "step_singular" : "step_plural")` call for
"STEP"/"STEPS" is unaffected (see Known Limitations re: pluralization) — only the outer
`step_count_unit` `Format()` wrapper was removed.

**Streak reward string (`UI/StreakRewardController.cs` `GetDisplayRewardString`).** The reward label
(e.g. en "2 Common Fish Tanks") has three variables — count, rarity, and item type — and its word
order differs by language (rarity precedes the noun in en/de/zh, follows it in vi/fr/es/pt). It was
previously a hardcoded English `$"{count} {rarity} {type}"` with a manual singular/plural ternary.
It's now composed from keys: rarity resolves via the existing `common`/`rare`/`super_rare`/`epic`/
`legend` keys, and each item type has a per-type template — `reward_fishtank`, `reward_fish`,
`reward_landscape` — carrying `{0}`=count, `{1}`=rarity and a parenthesized plural marker on the
noun. The controller calls `LocalizationService.Format(typeKey)` with **no args** (which returns the
raw template unsubstituted), runs `Helpers.Pluralize(template, count)` to resolve the `(s)`-style
plural marker, then `string.Format(template, count, rarityString)`. (en "Fish" is uncountable —
`reward_fish` carries no marker, so it stays "Fish" for any count.) Each language decides word order and
plural independently in its JSON, so translators reorder `{0}`/`{1}` freely (e.g. vi
`"{0} Hồ Cá {1}"` puts rarity last). Notes/limitations:
- **Fishtanks are always count 1** (`GetReward`), so `reward_fishtank` never needs a plural form.
- **Irregular plurals** that aren't a clean suffix append are written with a `{0}×` count prefix on
  the singular noun instead of a marker — es `reward_fish` (`"{0}× Pez {1}"`, avoids Pez→Peces) and
  pt `reward_landscape` (`"{0}× Paisagem {1}"`, avoids Paisagem→Paisagens). Turkish keeps the noun
  singular after a number (grammatically correct), and zh/ja/ko/vi/hi/ru carry no marker.
- **Adjective agreement/gender** (fr/es/de/ru) isn't inflected — rarity is substituted as a fixed
  token. Perfect agreement would need per-(rarity×type) phrases; the placeholder approach is the
  consistent, lower-cost choice used elsewhere.
- The label is written via `LocalizedText.SetText(composedString)`, so like the old code it won't
  live-re-translate if the language changes while the popup is open (the popup is rebuilt on each
  show, so this only matters for an in-place switch).

**Exception — leaderboard title moved off `Format` entirely.** `Leaderboard/LeaderboardSceneManager.cs`'s
`UpdateLeagueDisplay()` originally built the season title via
`Format("league_leaderboard_title", manager.CurrentLeague.ToString().ToUpper())` (template
`"{0} LEADERBOARD"`) and hardcoded the lifetime title as a raw `"LIFETIME LEADERBOARD"` literal
(which never localized — no `en.json` entry existed for it). Each league name needs independent,
non-mechanical translation (e.g. Vietnamese "Bronze" → "Đồng", not a transliteration), so this was
switched to one full-phrase key per league plus lifetime — `bronze_leaderboard_title`,
`silver_leaderboard_title`, `gold_leaderboard_title`, `platinum_leaderboard_title`,
`diamond_leaderboard_title`, `mega_leaderboard_title`, `lifetime_leaderboard_title` — each resolved
directly via `LocalizationService.Resolve(key)` (a `LeagueTitleKeys` dict maps `League` → key). The
old `league_leaderboard_title` template key was removed from `en.json`/`vi.json` since nothing else
referenced it.

**Exception — leaderboard league description also keyed per-league (and why the `<sprite>` tag lives
inside the value).** The same `UpdateLeagueDisplay()` shows a per-league star-core range under the
crown. It originally built `$"<sprite name=\"Icon_Star_Core_0\"> {manager.GetDesc(league)}"` and
passed that whole string to `LocalizedText.SetText`. Because the string *starts with* the non-letter
`<`, `Resolve`'s edge-strip (step 2) split the leading `<` off as the prefix, fuzzy-matched the
remaining core to the range key, resolved to a value that itself begins with `<`, then re-prepended
the stripped `<` — producing a visible **`<<sprite …>`** (and breaking the icon). Fixed by moving to
one full-phrase key per league — `star_core_range_1`…`star_core_range_6` (a `LeagueDescKeys` dict
maps `League` → key, Bronze→1 … Mega→6) — **with the `<sprite …>` tag stored *inside* each
`en.json`/`vi.json` value**. Passing the bare key to `SetText` hits the exact-key path (step 1),
which skips edge-stripping entirely, so the value is returned verbatim (single `<`, icon renders) and
re-resolves correctly on language switch. General rule this illustrates: **a localizable string that
must begin with a rich-text tag or other leading symbol has to be resolved via its key, never by
passing the already-assembled `"<tag> …"` literal through `Resolve`/`SetText`.**

Format specifiers (`:N0`, `:F2`) stay in the `en.json` template itself (e.g. `"{0:N0} KCAL"`) — the
raw value is passed as the arg and `string.Format` applies the specifier, so behavior matches the
original interpolation exactly.

**Update — pure placeholder/symbol templates were reverted back to raw interpolation.** Templates
whose *entire* value is nothing but `{0}`/`{1}` placeholders, numeric format specifiers, and symbols
(`+`, `%`, `/`, `x` as a multiplier, `:`, parens, rich-text tags like `<sprite>`/`<color>`) — e.g.
`"plus_value": "+{0}"`, `"fraction_progress": "{0}/{1}"`, `"count_n0": "{0:N0}"` — have **no real
words in them at all**, so their `en.json`/`vi.json` values were always byte-identical and routing
them through a JSON lookup added no localization value. 18 such keys (`fusion_quantity_x`,
`fusion_success_rate_percent`, `fusion_extra_count`, `fraction_progress`,
`bonus_rate_percent_signed`, `value_only`, `step_count_unit`, `plus_value`, `time_hms`, `count_n0`,
`quantity_x_spaced`, `quantity_x`, `page_indicator`, `percent_value`, `league_desc_with_icon`,
`daily_step_with_label`, `cheat_command_count`, `cooldown_s`) were removed from both language files
and their call sites reverted to direct `$"..."` interpolation / `.ToString(...)`, matching how the
codebase already treats other non-localizable data (see "Pure dynamic data" in the category table
below). Any template that mixes in an actual word — even one shared as-is across languages, like
`kcal_count: "{0:N0} KCAL"` — keeps its `Format()` key, since a future language could still need to
translate that word. Debug/cheat-only labels (`fishtank_debug_label`, `fish_debug_label`,
`landscape_debug_label`, `fish_scale_debug`) were deliberately left as `Format()` keys even though
they're symbol-heavy, since they contain letters (abbreviations) and aren't in scope for this
cleanup.

### `.text=` call-site categories

| Category | Requires `LocalizedText.SetText`? | What happened |
|---|---|---|
| Pure hardcoded literal (`tmp.text = "Delete Account";`) | Yes | Migrated to `localizedText.SetText("Delete Account")` |
| Trivial non-translatable placeholders (`"--"`, `"?"`, `"+0"`) | No | Left as direct `.text =` — below the fuzzy-match length floor or simply unmatched, `Resolve` would leave them unchanged anyway, so routing them through `SetText` adds nothing |
| Interpolated/templated (`$"Select {x} Materials"`) via `LocalizationService.Format(key, args)` | Yes | Migrated to `localizedText.SetText(key, args)` |
| Pure dynamic data (`.ToString()` of scores/balances/IDs, timers, pagination) | No | Left as direct `.text =` — not localizable content, per this doc's long-standing guidance |
| Same `TMP_Text` alternates between localizable and dynamic content across branches (e.g. a price button showing "Free" / a Format-templated string / a raw price string depending on state) | Yes, for all branches | All branches route through the same `LocalizedText.SetText` call — even the dynamic branch — so `translate`/casing stay configured consistently regardless of which branch last ran (re-resolution itself now reads `_target.text` directly either way, see above) |
| Dev-only cheat/debug tooling (`Cheat/CheatPanelUI.cs`, `Cheat/CheatChangeBackground.cs`, `Script/ScaleFishCheat.cs`, `Shared/TutorialDevSkipButton.cs` `#if UNITY_EDITOR`, `Shared/ColorToneFilterUI.cs`) | No | Explicitly out of scope — not user-facing content |

### Migration inventory — passive observation → explicit `SetText`

Roughly 90 call sites across 35 files were migrated from `tmp.text = "literal"` /
`tmp.text = LocalizationService.Format(...)` to `LocalizedText.SetText(...)`, following the pattern
above. Representative examples:

| Call site | Before | After |
|---|---|---|
| `Setting/ConfirmDeletionPopup.cs` | `titleText.text = "Delete Account";` | `_titleLocalized.SetText("Delete Account");` (cached in `Awake`) |
| `Setting/SettingSceneManager.cs` | `versionText.text = LocalizationService.Format("version_label", Application.version);` | `_versionLocalized.SetText("version_label", Application.version);` |
| `Inventory/Popups/PopupInventory.cs` | `titleText.GetComponent<LocalizedText>()?.SetTextCase(TextCaseOption.UpperAll); titleText.text = data.name;` | `_titleLocalized?.SetTextCase(TextCaseOption.UpperAll); _titleLocalized.SetText(data.name);` |
| `Fusion/FusionInventoryPopup.cs` (`CreateFallbackCell`, procedurally built GameObject) | `tmp.text = label;` | `var localized = lbl.AddComponent<LocalizedText>(); localized.SetText(label);` |
| `Shop/DiamondPackCell.cs` (price button alternating Free/Format/raw-price across branches) | `priceButtonText.text = "Free";` / `= Format(...)` / `= priceOverride` per branch | All three branches call `_priceButtonLocalized.SetText(...)`, keeping the component's stored state consistent regardless of which branch last ran |
| `Shop/SubscriptionSceneManager.cs` (`monthlyPriceText`/`yearlyPriceText`) | `monthlyPriceText.text = PurchaseManager.GetPrice(...);` | `_monthlyPriceLocalized.SetText("price_per_month", price);` / `_yearlyPriceLocalized.SetText("price_per_year", price);` — new `"{0} / month"`/`"{0} / year"` templates keep the period suffix translatable instead of it being baked into `ShopIAPManager.GetPriceFallback`'s fallback string |

Excluded from this migration: pure dynamic/numeric `.text=` sites (timers, scores, counts, ranks,
pagination — unchanged, not localizable) and dev-only cheat/debug tooling (see table above).

### `SubscriptionScene.prefab` / `BenefitContent.prefab` — manual `LocalizedText` attach

`LocalizedTextAttacher` only runs inside the Unity Editor (menu-invoked), so it couldn't be run for
this pass — `LocalizedText` was instead attached directly to the 8 `TMP_Text` GameObjects in
`SubscriptionScene.prefab` (`Subscribe now` ×2, `Title`, `Description`, `PriceMonthText`,
`PriceYearText`, `OrText`, `SubcribedText`) and the 2 in `BenefitContent.prefab` (`Title`,
`Description` — the nested-prefab source behind the scene's benefit-list rows: Expanded Avatar,
Audio Control, Bonus Starcore, Zen View, Soundscapes, Longer Sessions, Fish & Landscape Interaction,
Fish Feeding, Fish Tank Filter, Background Play Audio), mirroring the tool's serialized-field
format exactly (`textCase: 0`, `translate: 1`, `changeFont: 1`) so a later `Attach LocalizedText`
run stays idempotent on both files. 22 new keys were added to `en.json`/`vi.json`/`localization.csv`
for this screen's previously-unlocalized static copy and the two price templates.

## AutoBugReporter wiring

`AutoBugReporter` is scoped to `LoadingSceneManager.cs` only (see `docs/auto_bug_report.md`) —
`LocalizationService` does not call it. Errors here (`LoadFromPrefs`, `SetLanguage`, `Resolve`,
`Format`, etc.) are caught and logged locally via `LogManager`/`Debug`; they degrade safely
(e.g. `Resolve`'s catch returns the original input unchanged) rather than being reported.

## Content catalog bake (manual, from a full TMP text scan)

`en.json` was bulk-updated from a full-project TMP text content export (all distinct static
strings across scenes/prefabs, similar to what `TmpTextContentScanner`/`LocalizationBakeTool`
would produce). The merge followed the same rules as `LocalizationKeyGenerator`/
`LocalizationBakeTool` (dedupe identical text, skip anything already matching the snake_case key
pattern *and* already present as a key, slugify the rest, keep dynamic `Format` templates and raw
literal content in two separate blocks), plus manual judgment calls the mechanical tool can't make:

- Design-time-only default/placeholder values that are always overwritten by code at runtime
  (`"Lorem Ipsum"`, `"Label Id"`, `"Item Name"`, `"Stat1"`/`"Stat2"`, `"Common Tank"`,
  `"Jan 1, 1990"`, tutorial flow-state node names like `"ToInventory"`/`"HomePanel1"`, the raw
  IAP price string `"$4.99 / week"`) were **not** added — they're not real shown content.
- Design-time strings that are clearly a static instance of an *existing* `Format` template
  (e.g. `"9999 of 9999"` for `count_of_condition`, `"FI Common 10"` for `fish_debug_label`,
  `"500 KCAL"` for `kcal_count`) were skipped rather than re-added as raw literals.
- Two new instances didn't match any existing template and were added as new `Format` templates
  rather than raw literals: `slot_capacity` (`"Slot: {0}/{1}"`, from the decoration slot-count
  label) and `discount_percent_off` (`"{0}%\nOFF"`, from a shop discount badge). **These are
  data-only additions** — no call site has been migrated to
  `LocalizationService.Format("slot_capacity", ...)` / `Format("discount_percent_off", ...)` yet;
  until that migration happens, those two screens still assign the interpolated string directly
  and won't auto-localize (see "Why templated strings need `Format`" above).

## Intro-tutorial "just watch" prompt keys

`FishBoidManager.JustWatchMessages` (`Scripts/Fish/FishBoidManager.cs`) is a 3-key array cycled
(wrapping, via `_justWatchMessageIndex`) on each tap while the intro tutorial is active in the
Meditate scene — a tap there has nothing to interact with yet, so instead of sending a fish chasing
a target it emits `EventKey.ShowPopupFull` with the next key, which `PopupDrop.ShowPopupFull`
resolves through its label's `LocalizedText.SetText(...)`. The keys are plain localization keys
(resolved via the exact-key path), so all three exist in every `<lang>.json` and in
`Test/localization.csv`:

- `nothing_to_do_just_watch` — "Nothing to do. Just watch."
- `nothing_to_do_next_few_minutes` — "For the next few minutes,\nthere's nothing you need to do."
  (was `nothing_to_do_next_5_minutes`, then briefly `nothing_to_do_next_3_minutes`; renamed to
  `_few_minutes` so the copy no longer hardcodes a specific duration).
- `watch_fish_listen_breathe` — "Watch the fish.\nListen to the sound.\nBreathe naturally."

When editing any of these, keep the array in `FishBoidManager.cs`, all 12 language JSONs, and
`Test/localization.csv` in sync (the key string is referenced by name in the array).

## Runtime text→key normalization (data-driven labels)

A few screens hold their copy as **English display text in a data asset / serialized array**, not as a
pre-authored `localizationKey`, and derive the key at runtime by normalizing that text with
`source.ToLowerInvariant().Replace(" ", "_")` before passing it to `LocalizedText.SetText(...)`:

- `Script/TutorialDialogue.cs` — cycles through a `string[] dialogues` inspector array; each line is
  normalized and routed through the cached `LocalizedText` on `tutorialText`.
- `Inventory/Popups/PopupInventoryInformation.cs` — the FishTank/Fish/Landscape info popup. Its
  `label`/`desc` come from `IconConfig.asset` (English), so `SetLocalized(...)` normalizes each and
  calls `SetText(key)`. It **get-or-adds** the `LocalizedText` sibling at runtime
  (`GetOrAddLocalized`) since the TMP objects on the prefab may not already have one.

For this to resolve, every key the normalization can produce must exist in the JSONs under exactly
that simple transform. Watch out for punctuation: **"Fish & Landscape capacity"** normalizes to
`fish_&_landscape_capacity` (ampersand kept, spaces→`_`), so that key was renamed from the
bake-tool's slug `fish_landscape_capacity` to match — the simple runtime transform does **not** strip
`&` the way `LocalizationKeyGenerator.Slugify` does. When adding a new data-asset label, verify its
normalized key is present in `en.json` (and translated in the other JSONs + `Test/localization.csv`),
or it will fail to resolve.

## Known limitations

- **Literal → key migration for the ~90 pre-key-only-refactor `SetText(...)` call sites is done.**
  Of the ~90 call sites flagged by the note under "What it does" above (across ~35 files), roughly
  30 passed a hardcoded English literal (or a small helper/array that only ever returned one) and
  have been migrated to pass the real `en.json`/`vi.json` key instead — including cases reached
  through a shared helper (e.g. `MeditateController.SetUnitLabelText`, `ConfirmDeletionPopup.SetLabel`,
  `StatSingle`/`StatDouble`/`SummaryItemCard`'s `SetLocalized`) whose *literal* branches were fixed
  while any dynamic branch through the same helper was left alone. 9 new keys were added to
  `en.json`/`vi.json`/`Test/localization.csv` for copy that had no existing key (`delete_account`,
  `proceed`, `days_streak`, `free`, `season_info_not_available`, `season_ended`,
  `enable_motion_fitness_so_zen_fish_can_record_your_daily_steps`, `congratulations`, and the
  account-deletion warning message) — the Vietnamese translations for these are machine-drafted and
  still need native-speaker review. About 22 call sites already passed a real key (via `Format(...)`
  or a plain key) and needed no change. The remaining **~38 call sites are genuinely dynamic**
  (prices, item display names, formatted counts/timers, achievement copy sourced from data files,
  Inspector-authored arrays) and still need `translate` unchecked in the Inspector on their specific
  `LocalizedText` instance per the guidance above — that Inspector toggle is a prefab/scene edit and
  was intentionally left for a human to apply; script-only changes cannot do it. Until that toggle is
  applied, those instances keep working via the same empty-`localizationKey` passthrough fallback
  described below — the risk described in the previous version of this note (a stray
  `LocalizedTextKeyBackfill` match silently flipping one of them to the strict contract) is still
  live for those ~38 sites specifically, so flipping `translate` off on them remains the recommended
  follow-up.
- **Edge-stripping (in `TryFindKeyForEnglishContent`, editor-only) is punctuation-agnostic.** The
  leading/trailing non-letter strip removes *any* run of non-letters at the very start/end,
  including sentence-ending punctuation like `"?"`/`"!"`/`"."` — not just numbers. For a string like
  `"Delete Account?"`, the `"?"` is stripped, `"Delete Account"` is matched, then `"?"` is discarded
  (only the core is used to find a key) — the backfill tool reports "no match" if `en.json` stores
  the punctuated and unpunctuated forms as genuinely different keys and the wrong one wins the exact
  match. Revisit if a target language needs different edge punctuation than English (e.g. Spanish's
  leading `¿`/`¡`).
- **No pluralization mechanism.** `"1 STEP"` vs `"5 STEPS"` uses a manual `step_singular`/
  `step_plural` two-key workaround (see `RewardPopupController.cs`). Fine for English-only v1; a
  real strategy is needed before adding a language with different plural rules.
- **Rich-text tags aren't stripped before matching** (in `TryFindKeyForEnglishContent`). If scanned
  static text contains inline markup mixed with real content in a way that doesn't exactly match
  `en.json`, the backfill tool reports "no match" and the key needs to be typed in manually.
  `Format` templates that mix markup with real translatable words deliberately keep the markup
  *inside* the template (e.g. `capacity_label_rich`) since the tags are structural, not translatable
  content.
- **The bake tool only sees design-time text already present in scenes/prefabs.** Literal strings
  that only ever appear via code need a one-time manual addition to `en.json` (call sites don't
  change either way).
- **Fuzzy-match tuning (`MinFuzzyMatchLength = 4`, keeping punctuation in normalization) are
  defaults, not requirements-mandated values** — worth revisiting if `LocalizedTextKeyBackfill`
  reports a lot of "no match" components that a human can tell should have matched.

## Testing

1. **Bake + attach + backfill** (Editor tools only):
   - `Tools/Localization/Generate en.json (Dry Run)` → inspect Console output/warnings.
   - `Tools/Localization/Generate en.json (Write File)` → `git diff` should show only new/changed
     keys in `en.json` (the `Format` template keys added during implementation are preserved by the
     merge behavior, not wiped out).
   - `Tools/Localization/Attach LocalizedText (Dry Run)` then `(Apply)` → `git diff` on touched
     `.prefab`/`.unity` files should show only `LocalizedText` component additions.
   - `Tools/Localization/Backfill LocalizedText Keys (Dry Run)` → review the report for sane counts
     (backfilled / already-had-key / no-match / skipped-nested); spot-check a few known
     scenes/prefabs. Then `(Apply)` with a clean git tree → `git diff` on touched `.prefab`/`.unity`
     files should show only `localizationKey` field additions. Components reported as "no match
     found" need a manually-typed key in the Inspector.
   - Generate `Resources/Localization/Fonts/en.asset` per the Font Asset Creator steps above (one
     time, manual).
2. **Boot sanity**: enter Play mode from Loading. Console should show
   `[Localize] Loaded. language=en ...` and no localization error logs.
3. **Inspector key resolution**: navigate to a screen with backfilled `LocalizedText` components and
   confirm each shows the same `en.json` content it did before the refactor (proves
   `OnEnable` → `ResolveInto(localizationKey)` reproduces the prior displayed text).
4. **Unknown-key contract, migrated instance**: temporarily set an already-backfilled
   `LocalizedText`'s `localizationKey` to a bogus non-existent key, enter Play mode, and confirm the
   TMP shows whatever design-time text it already had — not blank, not the raw key string. Revert
   after.
4b. **Unknown-key contract, un-migrated instance**: find a `LocalizedText` with `localizationKey`
   still empty, call `SetText("some_nonexistent_key")` on it, and confirm the TMP now shows the raw
   string `"some_nonexistent_key"` (the empty-`localizationKey` passthrough fallback) rather than
   being left unchanged.
5. **Explicit `SetText` call site**: for a call site already using a real key (e.g.
   `RewardPopupController`'s `"step_singular"`/`"step_plural"`), temporarily edit that key's
   `en.json` value to an obviously different test string, re-enter Play mode, trigger the flow, and
   confirm the TMP shows the edited value. Revert after. (Call sites still passing literal/dynamic
   content instead of a key are a known open item — see "Known limitations" — they should still show
   correctly via the empty-`localizationKey` passthrough as long as they haven't been backfilled.)
6. **Language-switch re-resolution**: switch language via the cheat panel's `change_language`
   command while a `LocalizedText` label is on screen, and confirm it re-resolves in the new
   language — this verifies `HandleLanguageChanged` re-resolves from `_currentKey` correctly.
7. **Fixed direct-`Resolve` call sites**: exercise `FusionSceneManager`'s fusion-result summary
   (all 3 reachable `ShopItemType` values), `ShopSceneManager`'s purchase summary (a few of the 6
   `ShopItemType` values, including a box type and Diamond), and `LeaderboardSceneManager`'s
   Season/Lifetime tabs — confirm identical text to pre-refactor behavior.
8. **`Tools/Localization/Run Self-Test`** — runs `LocalizationService.RunSelfTest()` directly in the
   Editor (no Play mode needed, since `Resources.Load` works outside Play mode too). Asserts: `Resolve`
   on a real key matches `ResolveKeyOnly`; `TryFindKeyForEnglishContent` finds the right key for
   exact English content and for a one-character typo via the ≥90% fuzzy path, and finds nothing for
   a wholly unrelated sentence; `Resolve` on an unknown key returns `null`; `Format` on a missing key
   falls back to the key itself without throwing. Logs pass/fail per assertion via `LogManager`.
