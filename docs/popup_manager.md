# Popup Manager

`PopupManager.cs` (`Assets/_Project/Scripts/Shared/PopupManager.cs`) is the singleton that lazy-loads, shows, hides, and animates every modal popup in the app.

## How it works

- The first time `Show()` (or a semantic helper like `ShowChooseMode`) is called for a popup, `PopupManager` loads the prefab from `Resources/Prefabs/Popups/<popupName>`, instantiates it once into a persistent overlay `Canvas` (`sortingOrder = 99`), and caches the instance.
- Every subsequent call just does `SetActive(true)` — no repeated `Resources.Load`.
- `Hide()` calls `SetActive(false)`. `HideAll()` hides every cached popup.
- Popup name constants (e.g. `PopupManager.Notification`) must match the prefab file name under `Resources/Prefabs/Popups/`.
- `Register()` exists for popups built/placed at runtime instead of loaded from disk.

## Preloading heavy popups (`PreloadHeavyPopups`)

`GetOrLoad` always instantiates a popup, force-cycles it through `Awake`/`OnEnable` once (so prefabs saved inactive still run their init logic), then hides it before caching — this happens on whichever call touches the popup first, whether that's `Show()` or something else. For popups whose first `OnEnable` does real work (building rows at runtime, loading per-item fonts, etc.), it's worth triggering that cost proactively during boot instead of paying it on the user's first tap.

The list of which popups count as "heavy" lives entirely inside `PopupManager`, in the private `HeavyPopups` array:

```csharp
private static readonly string[] HeavyPopups =
{
    Language,
};

public void PreloadHeavyPopups()
{
    foreach (var popupName in HeavyPopups)
        PreOpenHeavyPopup(popupName); // GetOrLoad under the hood
}
```

- `LoadingSceneManager.PreloadAndNavigateAsync()` calls `popupManager.PreloadHeavyPopups()` right after `PopupManager.InitAsync()` (and after `SetupLocalizationService()`, since the first popup preloaded depends on it), well before `HomeScene` is navigated to. `LoadingSceneManager` does not know or care which popups get preloaded — it just triggers the pass.
- Currently `HeavyPopups` contains only `PopupManager.Language` (`LanguagePopupController`), whose `BuildOptionsIfNeeded()` instantiates one row per available language and resolves each row's font via `LocalizationService.LoadFontForLanguage` — normally paid the first time the user opens Settings → Language.
- Safe to call more than once and cheap after the first call: `GetOrLoad` returns the cached instance without re-running any of this.
- **To preload another heavy popup, only touch `PopupManager`**: add its name constant to the `HeavyPopups` array. No change needed in `LoadingSceneManager` or the popup's own controller, as long as the popup's heavy work already lives in `Awake`/`OnEnable` guarded by a `_built`-style flag (as `LanguagePopupController` does) so repeat `OnEnable` calls from later real `Show()`s don't redo the work.

## Popup show animation (`PopupAnimator`)

`PopupAnimator` is a private nested class inside `PopupManager` that gets auto-attached (`AddComponent<PopupAnimator>()`) to every freshly instantiated popup in `GetOrLoad`.

On `OnEnable`, it picks a "panel" transform to scale up from `0 → 1` over 0.25s (ease-out cubic):

- It first picks `transform.GetChild(0)` of the popup root as the candidate panel.
- If that first child is named `"Dim"` (the dim/overlay background), it skips it and uses `transform.GetChild(1)` instead, provided a second child exists. This prevents the dim overlay from being the thing that scales — the actual content panel should animate instead.
- If the popup has no children at all, the popup's own root transform is used.
- For specific popups that must appear instantly without the scale animation (`LoadingOverlay`, `ChooseMode`, `FusionTutorial`, `Tutorial`, `Subscription`), the panel's scale is set to `Vector3.one` directly and no coroutine runs.

This means: if a popup prefab's structure is `Root > Dim, ContentPanel`, the dim background is correctly skipped and `ContentPanel` is what animates. If a prefab has no `"Dim"` child, behavior is unchanged from before — child index 0 animates.

## Key file

- `Assets/Unity/Script/Shared/PopupManager.cs` — both `PopupManager` and the nested `PopupAnimator` class live here.
