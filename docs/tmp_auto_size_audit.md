# TMP Auto-Size Audit Tool

An **Editor-only** tool that scans every Scene and Prefab under `Assets/` for `TMP_Text`
components (`TextMeshProUGUI` / `TextMeshPro`) and reports (and optionally fixes) ones that
have **Auto Size** turned off. It also has a sibling read-only feature that exports the text
*content* of every TMP component in the project to CSV (see "Text Content Export" below).

Not a runtime system — it never ships in a build and isn't reachable from any player code path.

## What it does

For every `TMP_Text` component found:

- **Auto Size ON** (`enableAutoSizing == true`) → left alone, reported as OK.
- **Auto Size OFF** → when a fix is applied:
  - `fontSizeMax = fontSize` (the component's current size becomes the ceiling)
  - `fontSizeMin = 1`
  - `enableAutoSizing = true` (togglable — see below)

`enableAutoSizing` ("Auto Size" checkbox next to Font Size) is the only auto-related property
touched. `autoSizeTextContainer` ("Auto Size Text Container", resizes the RectTransform to fit
the text) is a different, unrelated feature and is never read or written.

## Where it lives

```
Assets/_Project/Scripts/Editor/TmpAutoSizeAudit/
├── TmpProjectScanUtility.cs   // shared helpers: dirty-scene check, hierarchy path, CSV escaping
├── TmpAuditEntry.cs           // plain data record for one TMP auto-size result
├── TmpAutoSizeScanner.cs      // core scan/fix logic + ScanOptions (no UI dependency)
├── TmpAutoSizeAuditWindow.cs  // EditorWindow UI + MenuItems (both features)
├── TmpAuditCsvExporter.cs     // writes auto-size results to CSV
├── TmpTextContentEntry.cs     // plain data record for one TMP text-content result
├── TmpTextContentScanner.cs   // read-only scan for text content (no UI dependency)
└── TmpTextContentCsvExporter.cs // writes text-content results to CSV
```

Scanner logic is separate from the UI so it can be invoked headlessly from a `MenuItem`
without opening the window. Both scanners share the scene/prefab traversal primitives
(`TmpProjectScanUtility.HasUnsavedDirtyScenes`, `.GetHierarchyPath`, `.EscapeCsv`) since they
walk the same asset tree looking for `TMP_Text` components — only what they record per
component differs.

## How to run it

Menu: **Tools → TMP Audit**

- **Open Window** — full UI: scan, apply fix, export CSV, filter by source type / search /
  "only problems", double-click a row to select+ping that asset in the Project window.
- **Scan (Dry Run, log + CSV)** — headless scan, logs a summary to the Console, opens the
  window with results, and prompts to save a CSV.
- **Export All Text Content (CSV)** — headless read-only scan of every `TMP_Text` in the
  project, exporting `assetPath`, `sourceType`, `hierarchyPath`, `objectName`, `componentType`,
  and the current `text` content to CSV via a save panel. See "Text Content Export" below.
- **Scan And Fix** — headless dry run first, shows a confirmation dialog with the exact count
  of components that would be changed, then applies the fix only after confirming.

Always run a **Dry Run** first. **Apply Fix** rewrites `.unity`/`.prefab` files across the
whole project, so treat it like any project-wide find/replace.

## Text Content Export

`TmpTextContentScanner.Run(out abortReason)` walks the same Prefab/Scene set as the auto-size
scanner (`AssetDatabase.FindAssets("t:Prefab"/"t:Scene", new[] { "Assets" })`,
`PrefabUtility.LoadPrefabContents` / `EditorSceneManager.OpenScene(..., Single)`), but is purely
read-only — it never calls `SetDirty`, `SaveAsPrefabAsset`, or `SaveScene`, so there's no
git-clean requirement, only the shared unsaved-open-scene guard (still needed because opening
scenes in `Single` mode to scan them would otherwise silently discard unsaved edits in the
scene you currently have open).

Each `TmpTextContentEntry` row records:

| Field | Meaning |
|---|---|
| `assetPath` | The `.prefab`/`.unity` file the component was found in |
| `sourceType` | `Scene` or `Prefab` |
| `hierarchyPath` | `Grandparent/Parent/Self` transform path within that asset |
| `objectName` | The GameObject's name |
| `componentType` | `TextMeshProUGUI` or `TextMeshPro` |
| `text` | The component's current `text` content at scan time |
| `isNestedPrefabInstance` | True if this component actually lives inside a nested prefab instance (see "Nested prefab instances" below) — same component will also appear in the row for its true source prefab |
| `notes` | Populated only on a per-asset scan error (e.g. scene failed to open) |

Run via **Tools → TMP Audit → Export All Text Content (CSV)**. No confirmation dialog is
needed since nothing is written back to the project — it goes straight to a scan + save-panel
CSV export, same UX as "Scan (Dry Run, log + CSV)".

## Safety checks

`TmpAutoSizeScanner.Run` refuses to proceed (returns an `abortReason` string instead of
scanning) in two cases:

1. **Any open scene has unsaved changes.** Scanning swaps scenes in `Single` mode, which would
   silently discard unsaved edits.
2. **(Apply Fix only) The git working tree isn't clean.** Best-effort check via `git status
   --porcelain`; if git isn't available or the check itself fails, it logs a warning and lets
   the scan proceed rather than hard-blocking on tooling issues. A clean tree means the tool's
   changes are reviewable as their own diff and revertable with one command.

Beyond that: `Undo.RecordObject` is called per-component for in-session sanity, but the real
rollback mechanism is git — Unity's undo stack doesn't meaningfully cover "save hundreds of
scene/prefab files in a loop." The original set of open scenes is always restored via
`EditorSceneManager.GetSceneManagerSetup()` / `RestoreSceneManagerSetup()`, even if the scan
throws partway through (wrapped in `try/finally`).

### Known pitfall: `AutoEnableWhenFixing` silently reverting to off

Early versions of `TmpAutoSizeAuditWindow` held `ScanOptions` in a plain
`private readonly ScanOptions _options = new();` field. `EditorWindow` does **not** re-run field
initializers when it's recreated after a script recompile/domain reload, so that field could
silently reset instead of keeping the user's chosen value — result: Apply Fix kept updating
`fontSizeMin`/`fontSizeMax` but stopped flipping `enableAutoSizing` on, with no error anywhere.
This produced exactly the confusing "min/max changed, checkbox still off" state on ~98 real
prefabs in one run.

Fixed two ways, both belt-and-suspenders:
- `ScanOptions` is now `[Serializable]` and the field is `[SerializeField]`, so Unity's window
  serialization actually preserves it across a reload.
- `TmpAutoSizeAuditWindow.OnEnable()` does `_options ??= new ScanOptions();` — `OnEnable` *is*
  called again after a reload (unlike a constructor/field initializer), so this guarantees a
  valid default even if serialization doesn't round-trip it.

The toggle was also moved out of the toolbar (where it was styled identically to plain
display/filter toggles like "Only problems") into its own explicitly-labelled row, since it
changes fix *behavior*, not just what's displayed. When `AutoEnableWhenFixing` is off,
`TmpAuditEntry.notes` is now populated ("Min/Max updated only — Auto Size left OFF...") so it's
visible in the report/CSV rather than a silent partial fix.

If you have prefabs from before this fix where Min/Max got set but Auto Size is still off,
just re-run **Apply Fix** — it's idempotent and picks up any component still reporting
`enableAutoSizing == false`.

## Nested prefab instances

If Prefab A contains an instance of Prefab B, and Prefab B has a `TMP_Text` with Auto Size
off, scanning Prefab A will find and *report* that component, but **will not fix it** —
fixing it while Prefab A is loaded would create a per-instance property override on A instead
of editing B, the true source. It gets fixed once, cleanly, when B is scanned directly as its
own asset. `TmpAuditEntry.isNestedPrefabInstance` flags these rows so nothing is silently
skipped from the report.

## The Auto Size toggle

Setting `fontSizeMin`/`fontSizeMax` on a component that doesn't have Auto Size enabled has no
visible effect (those fields are inert until the checkbox is on). The default assumption is
that fixing a component means turning Auto Size on *and* setting the range at the same time.
This is exposed as `ScanOptions.AutoEnableWhenFixing` (also a checkbox in the window toolbar,
default on) — turn it off to only pre-load Min/Max without flipping the checkbox.

## Scope

Applies to both the auto-size audit and the text content export:

- Scans every `.unity` and `.prefab` asset under `Assets/` (via `AssetDatabase`, so scenes not
  in Build Settings are still included). `Packages/` is excluded, so TextMeshPro's own
  example/resource prefabs aren't touched.
- Uses `GetComponentsInChildren<TMP_Text>(includeInactive: true)`, so disabled objects and
  inactive children are included (covers `TMP_Dropdown`/`TMP_InputField` internal text objects
  automatically, since they're children).
- Out of scope: legacy UI `Text`, runtime-instantiated text, TMP Style/Preset assets.

## AutoBugReporter

Not wired up — `AutoBugReporter` (see `docs/auto_bug_report.md`) is scoped to
`LoadingSceneManager`'s catch blocks only. Neither the auto-size audit nor the text
content export has a runtime/user-facing code path at all — both are Editor-only batch
utilities invoked manually by a developer — so there's nothing here for it to report. Errors
here surface as `TmpAuditEntry.notes` / `TmpTextContentEntry.notes` in the
report table/CSV and as `Debug.LogWarning` for the best-effort git check, which is sufficient
for an Editor tool's own author to see immediately in the Console.
