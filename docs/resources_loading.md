# Resource Loading (ResourcesLoader + ResourcesPath)

`Assets/_Project/Scripts/Shared/ResourcesLoader.cs`
`Assets/_Project/Scripts/Shared/ResourcesPath.cs`

Two small static classes that together are the **only** way anything in the project should touch Unity's `Resources.Load*` API.

- **`ResourcesPath`** — *where*. Every path string used to load something from a `Resources/` folder, grouped into nested static classes by asset domain (`Icon`, `Button`, `Frame`, `Fish`, `Landscape`, `Creature`, `Fusion`, `Prefab`, `Audio`, `Meditation`, `Setting`, `Config`, `SoundThumbnail`).
- **`ResourcesLoader`** — *how*. A thin proxy over `Resources.Load` / `Resources.LoadAll`, plus a few typed helpers (`LoadSprite`, `LoadPrefab`, `LoadAudio`, `LoadText`) that add fallback behavior on top of the raw call.

**Rule: never call `Resources.*` directly.** If you need to load something new, add a constant or builder method to `ResourcesPath`, then load it through `ResourcesLoader`. This keeps every asset location reviewable from one file (`ResourcesPath.cs`) and keeps the actual loading mechanism (caching, fallback, generic vs typed) in one file (`ResourcesLoader.cs`).

`ResourcesLoader` replaces an earlier `AssetLoader` class that has been removed; all callers now go through `ResourcesLoader`.

---

## ResourcesLoader API

```csharp
// Generic pass-throughs
public static T Load<T>(string path) where T : Object;
public static T[] LoadAll<T>(string path) where T : Object;
public static TextAsset LoadText(string path);

// Typed helpers with extra behavior
public static Sprite LoadSprite(string path);                      // Sprite, falling back to building one from a Texture2D at the same path
public static Sprite LoadFishSprite(string name, string rarity);   // rarity-aware fallback chain ending at the generic fish icon
public static Sprite LoadLandscapeSprite(string name, string rarity);
public static Sprite LoadDecorSprite(string name, string rarity, bool isFish); // dispatches to the two above
public static GameObject LoadPrefab(string path);
public static AudioClip LoadAudio(string path);
```

Use a typed helper when one fits (most sprite/prefab/audio loads do); fall back to the generic `Load<T>` / `LoadAll<T>` / `LoadText` for everything else (e.g. `LoadAll<FishBoidSetting2>`, `LoadAll<Sprite>`, `Load<TextAsset>`).

## ResourcesPath layout

Each nested class corresponds to one asset domain and holds either a `const string` (fixed path) or a small builder method (parameterized path):

```csharp
ResourcesPath.Icon.Fish                          // "assets/export/icon/icon_fish"
ResourcesPath.Icon.FishTankId(3)                  // "assets/export/icon/icon_fishTank3"
ResourcesPath.Button.OrangeMedium
ResourcesPath.Fish.Full(2)                        // "assets/export/fish/Type_2_full"
ResourcesPath.Fish.Rarity("epic", "golden_arowana")
ResourcesPath.Prefab.InventoryItemCell
ResourcesPath.Fusion.FrameLegend
ResourcesPath.Audio.Meditation("calm_rain")       // "meditation/Audio/calm_rain"
```

## Two coexisting fish/landscape conventions — do not merge

The project has **two different folder layouts** for fish/landscape sprites that both exist in the shipped `Resources/` tree, used by different screens:

| Convention | Prefix | Used by |
|---|---|---|
| "export" | `assets/export/fish/...`, `assets/export/landscapes/...` | Shop, Fusion, `PopupInventoryFish`/`PopupInventoryLandscape` |
| non-"export" | `assets/fish/...`, `assets/landscapes/...` | `InventoryItemCell`, `MeditationLoader` (full-body fish sprite only) |

`ResourcesPath.Fish` / `ResourcesPath.Landscape` expose **both** as separate members (`Full`/`Rarity`/`Named` for export, `CellFull`/`CellRarity`/`CellNamed` for non-export). They are kept deliberately separate — the two prefixes point at genuinely different files on disk, and merging them would silently break whichever screen used the folder that got dropped.

Similarly, `assets/landscapes/normal/{name}` (non-export) has an explicit `normal` subfolder that the export convention (`assets/export/landscapes/{name}`, no subfolder for common rarity) does not.

## Other things to know

- **`ResourcesPath.Setting`** (`Resource/button`, `Resource/frame`, `Resource/icon`) uses a singular `Resource/` root, not `Resources/`, for historical reasons — see the comment on `DynamicSettingsUI` (`Script/SettingUI.cs`). If that folder is ever renamed to match the standard `Resources/` convention, update the three constants there (and only there).
- **`ResourcesPath.Fusion`** rarity/frame icons use fixed abbreviations that don't derive from `rarityKey` mechanically (`super_rare` → `sprare`, `super_legend` → `splegend`), so they're named constants (`RaritySuperRare`, `FrameSuperLegend`, ...) rather than a formula-based builder. `FusionData.RarityList` assigns these directly per tier.
- **`ScenePrefabNavigator`**'s scene-prefab paths and **`PopupManager`**'s per-popup names are intentionally left out of `ResourcesPath` — they're routing/config tables (`SceneEntry.resourcePath`, popup name constants), not asset-domain paths, and stay where the rest of that routing logic lives. `PopupManager.PopupsResourcePath` (the shared `"Prefabs/Popups/"` prefix all popups load under) does source from `ResourcesPath.Prefab.PopupsRoot`.
- **`NativeMediaController.AudioArg`** builds a similarly-shaped `meditation/Audio/{key}.m4a` string, but it's a **native asset-manager/StreamingAssets path** for Android/iOS native playback, not a Unity `Resources.Load` path — it does not go through `ResourcesLoader`/`ResourcesPath`.
- **`TestBuildHomeScene.cs`** is an editor-only scratch/test scene builder with its own local path prefixes; it routes its single load through `ResourcesLoader.LoadSprite` but isn't otherwise migrated into `ResourcesPath` since it's dev-only scaffolding, not shipped UI.
