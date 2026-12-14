# DecorSpawnService

Shared spawning logic for pedestals, fish, and landscapes in the aquarium/decor scenes. Extracted
from duplicated `SpawnPedestal`/`SpawnFish`/`SpawnLandscape` methods in `MeditateController`,
`Decor`, and `RandomFishTank`. Plain static class, no Inspector setup, no singleton lifecycle —
call it directly from anywhere: `DecorSpawnService.SpawnPedestal(...)`.

`FeedingScene` also calls it, reusing `Decor`'s exact spawn filters (`decorFishTankId`) since it
is a read-only view of the same active tank — see `docs/feeding_scene.md`.

`Assets/_Project/Scripts/Managers/DecorSpawnService.cs`

---

## Division of responsibility

- **Callers** (`MeditateController`, `Decor`, `RandomFishTank`) decide **WHAT** to spawn — they
  read from `MeditationManager` / `FishManager` / `FishTankManager` / `LandscapeManager`, filter/
  select the right list for their scene, and keep their own spawn *timing* (coroutine, `Invoke`,
  or a direct call).
- **`DecorSpawnService`** owns **HOW** — the actual `PedestalManager.SpawnPedestal` /
  `FishBoidManager.SpawnFish` calls, landscape prefab lookup + instantiation, and driving
  `LandscapeAnimation` (play/stop + creature overlay).

---

## API

```csharp
DecorSpawnService.SpawnPedestal(Rarity pedestalRarity, int pedestalId);

DecorSpawnService.SpawnFishes(
    IEnumerable<FishSpawnRequest> fishes,
    DecorSpawnService.FishClearMode clearMode = FishClearMode.RemoveOld,
    Action afterSpawn = null,
    bool warmUp = true);

DecorSpawnService.SpawnLandscapes(IEnumerable<LandscapeSpawnRequest> landscapes);

// FeedFish2 food-on-path mechanic — returns the pellet so the caller (FeedingScene) can track it.
DecorSpawnService.SpawnFood(
    GameObject prefab,       // Instantiated; keeps its own art/scale. Null → warns, returns null
    Vector2 simPosition);    // WorldLayer-local sim coordinate
```

### Request structs

- `FishSpawnRequest(FishName name, FishRendererData renderer)`
- `LandscapeSpawnRequest(int id, string name, int pedestalPos, bool useAnimation, Creature creature)`

Callers build these with LINQ `Select` over whatever list they already filtered.

### `SpawnFishes` knobs

| Knob | Values | Purpose |
|---|---|---|
| `clearMode` | `RemoveOld` (default) / `ClearAll` | Which `FishBoidManager` clear method runs first — `RemoveOldFishes()` for the two decor scenes, `ClearAllFish()` for the random tank. |
| `afterSpawn` | optional `Action` | Runs after all fish are spawned, before warm-up. Used by `MeditateController` to emit `EventKey.ResetFishToBeginState`. |
| `warmUp` | `true` (default) / `false` | Whether to call `FishBoidManager.WarmUpSimulation()` here. `RandomFishTank` passes `false` because it warms up once itself, after background/pedestal/landscape/fish have all spawned together. |

`SpawnLandscapes` fetches prefabs once via `MeditationManager.Instance.GetLandscapeSettings()`,
then per item: `PedestalManager.SetLandscapePedestalPos`, find the prefab by name (warns and skips
if missing), `Instantiate(prefab, GetPedestalDecorPosition(pos), false)`, name the instance after
its id, then `LandscapeAnimation.Play()/Stop()` and `EnableCreatures(...)` if a creature is present.

`SpawnFood` (FeedFish2) Instantiates `prefab` (warns and returns null if it's missing), parents it
under `WorldLayerProvider.Get()`, and sets `localPosition = simPosition` so it shares the fish sim
space. It does **not** touch the pellet's scale or renderer — those live on the prefab. It ensures a
`FishFood` component (reused if the prefab already carries one). Unlike the other spawners it
**returns** the `FishFood` because `FeedingScene` tracks the pellet itself for its per-frame
eat/expire loop — see `docs/feed_fish2.md`.

---

## Who uses what

| Scene | Pedestal source | Fish source | `clearMode` | `afterSpawn` | `warmUp` | Landscape source / pedestal pos |
|---|---|---|---|---|---|---|
| `MeditateController` | `activeFishTanks[0]` | `MeditationManager.listFishDecor` | RemoveOld | emits `ResetFishToBeginState` | true | `listLandscapeDecor`, uses stored `pedestalPos` |
| `Decor` | `decorFishTankId` tank | `listFishes` filtered by `decorFishTankId` | RemoveOld | — | true | `listLandscapes` filtered by `decorFishTankId`, uses stored `pedestalPos` |
| `FeedingScene` | `decorFishTankId` tank | `listFishes` filtered by `decorFishTankId` | RemoveOld | — | true | `listLandscapes` filtered by `decorFishTankId`, uses stored `pedestalPos` |
| `RandomFishTank` | random pedestal for rolled rarity | random sample of `listFishesRandom` | ClearAll | — | false (scene warms up once itself) | random sample of `listLandscapesRandom`, pedestal position = sample index |

`RandomFishTank`'s fish come straight from the `*Random` pool entries and carry their own
`renderer`, so it does **not** call `MeditationManager.GetFishRendererById` like the other two
scenes do.

---

## Notes

- The service does not call `AutoBugReporter` — it's scoped to `LoadingSceneManager`'s catch blocks
  only (see `docs/auto_bug_report.md`), and this code has no `try/catch` blocks anyway.
- Landscape z-index (`WorldLayerProvider.WorldToLocal` + `ZIndexConfig.GetZIndexLandscape`) was
  computed but never used in any of the three original copies — dropped during extraction.
