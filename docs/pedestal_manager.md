# Pedestal Manager

## What it does

`PedestalManager` (`Assets/_Project/Scripts/Managers/PedestalManager.cs`) owns the pedestal shown
during a meditation session: it spawns the correct pedestal prefab for the fish tank's
rarity/id, tracks which landscape decorations are attached to which pedestal slot, and exposes
helpers used by `Decor.cs`, `MeditateController.cs`, `DecorLandscapeController.cs`, and
`RandomFishTank.cs` to read/mutate that state (`SpawnPedestal`, `ClearPedestal`,
`SetLandscapePedestalPos`, `GetPedestalDecorPosition`, `EnableHandAnimation`,
`EnableUnequipButton`, `FindLargestGroup`, etc.).

## How it works

- It's a singleton (`PedestalManager.Instance`) set in `Awake()`.
- The prefab lives at `Assets/_Project/Resources/meditation/PedestalManager.prefab` and is loaded
  from `Resources` and instantiated once at boot by `LoadingSceneManager.SetupPedestalManager()`
  (resource path constant `PedestalManagerResourcePath = "meditation/PedestalManager"`), the same
  way `LoadingSceneManager` bootstraps its other persistent singletons (`SetupBalancesManager`,
  `SetupAvatarManager`, etc.). It is skipped if a `PedestalManager` GameObject already exists in
  the scene.
- `SpawnPedestal(rarity, pedestalId)` looks up the prefab for the given rarity/id from the
  `common` / `rare` / `superRare` / `epic` / `legend` / `superLegend` prefab arrays, destroys the
  previous pedestal group (`ClearPedestal`), instantiates the new one under the shared world
  layer (`WorldLayerProvider`), and caches its `PedestalGroup` component.
- `currentLandscapes` tracks which landscape id occupies each decor slot on the current
  `PedestalGroup`; `AddBeforeClearListener` / `RemoveBeforeClearListener` let other systems run
  cleanup logic right before a pedestal group is destroyed.

## Key implementation details

- Previously implemented `IObjectNeedInit` and required an explicit `Init()` call (wired through
  `FirstInit` on a scene prefab). It no longer implements that interface — initialization now
  happens in `Awake()`, since the manager is its own top-level prefab loaded directly from
  `Resources` rather than a child object nested in a scene prefab that needed deferred init.
- `FindLargestGroup()` probes every pedestal prefab variant to find the one with the most decor
  slots, mirroring the Cocos `PedestalManager.findLargestGroup()` behavior.
