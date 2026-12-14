# Fish ↔ Fish Tank Assignment

How a fish becomes "equipped" in a tank, which manager owns that state, and how the two
representations are kept from drifting apart.

## The two representations

| Where | Field | Role |
|---|---|---|
| `FishManager` | `FishData.fishTankId` | **Source of truth.** `-1` = not equipped. |
| `FishTankManager` | `FishTankData.listFish` | Denormalised list of fish ids in a tank. Sent to the server; used for UI counts and by fusion. |

Both are persisted (`FishSaveData` / `FishTankSaveData`) and both are pushed to the server, so they
must agree. `listFish` exists because the server's `push_fish_tank` wire object carries it
(`FishTankManager.BuildWireObject`) and because fusion needs to know what a consumed tank contained.

`FishTankData.curDecorSlot` is the third piece of state: the summed weight of everything (fish **and**
landscapes) in the tank, checked against `decorSlot` before any drop-in.

## Writing the assignment — always through the managers

Every drop-in / unequip must call **both** managers and nothing else:

```csharp
FishTankManager.Instance.AddFish(fishId, tankId, weight);   // listFish + curDecorSlot + Save
FishManager.Instance.AddFishTank(fishId, tankId);           // fishTankId + Save
```

Call sites: `Decor.DropFish` / `Decor.DropFishMultiple` (decor scene) and
`AquariumInventoryPanel.HandleDropInFishTank` / `HandleUnequip` (inventory popup).

`AddFish` is idempotent (`Contains` guard) and `RemoveFish` uses `RemoveAll`, so re-running either
one cannot duplicate or strand an id.

### Never mutate `listFish` from UI code

`MeditationManager.allFishTanks` / `activeFishTanks` return **throwaway view objects** built by
`MiddleBridge.ToFishTank` on every access. Scalar edits to them are discarded; that is expected and
harmless. `MiddleBridge` now **copies** `listFish` / `listLandscape` into fresh lists so list edits
are discarded too.

> Historical bug: `MiddleBridge` used to hand out the `FishTankData` list *instance*, so
> `curFishTank.listFish.Add(id)` in `Decor.DropFish` wrote straight into persisted inventory — on top
> of the add `AddFish` had already done. Every drop-in after a tank's first one duplicated the id,
> the duplicate was written on the next `Save()` and pushed to the server. Because the old
> `RemoveFish` used `List.Remove` (first occurrence only), unequipping then left one id behind, and
> fusing that tank would call `FishManager.RemoveFishTank` on a fish that had since moved to another
> tank.

### Batching

`AddFish` / `AddFishTank` each `Save()`, and `Save()` pushes to the server. For multi-fish drop-ins
use the batched forms — one tank write, one fish write, two pushes total:

```csharp
FishTankManager.Instance.AddMultipleFish(tankId, fishWithWeights);   // all-or-nothing on capacity
foreach (var f in fish) FishManager.Instance.AddFishTank(f.id, tankId, save: false);
FishManager.Instance.Save();
```

`AddMultipleFish` rejects the whole batch if the total weight doesn't fit, so check
`FishTankManager.CanAddFish(tankId, totalWeight)` first and show `"your_fish_tank_is_full"` rather
than marking the fish equipped in `FishManager` for a tank that refused them.

## Self-repair: `FishTankManager.ReconcileFishAssignments()`

Rebuilds every tank's `listFish` from `FishManager` — drops duplicate and stale ids, adds back any
fish whose `fishTankId` points at the tank but is missing from the list, and preserves the existing
order of the ids that survive. Saves (and therefore pushes the corrected lists, healing the server
copy) only when something actually changed; each repaired tank logs a warning with the before/after
count.

It runs in two places:

1. **Boot** — `LoadingSceneManager.SetupInventoryManagers`, after `FishManager.InitAsync`.
   It cannot live in `FishTankManager.Load()`: `FishTankManager` is constructed *before*
   `FishManager`, so the source of truth isn't loaded yet.
2. **After a server restore** — the end of `FishTankManager.ApplyServerData`. `ServerBackup` restores
   fish before fish tanks, so `FishManager` is already current at that point.

Not repaired: `curDecorSlot` is left alone — it also covers landscapes, so recomputing it needs
`LandscapeManager` and a stricter definition of what contributes weight.

## Related

- `docs/save_system.md` — how `SaveManager` persists these categories.
- `_Project/Plan/delta_sync_server.md` — the signature-diffed `push_fish_tank` protocol
  (`FishTankManager.PushToServerAsync`) that carries `listFish` to the server.
- `docs/fish_system.md` — the boid simulation that spawns the equipped fish.
