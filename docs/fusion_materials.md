# Fusion Material Selection & Consumption

How the fusion material pickers source their items and what happens to those
items when a fusion runs. Covers `FishTank`, `Fish`, and `Landscape` tabs.

Key files:
- `Assets/_Project/Scripts/Fusion/PopupFusionInventoryMain.cs` — main material
  picker + the `InventoryBridge` that reads live inventory managers.
- `Assets/_Project/Scripts/Fusion/PopupFusionInventorySub.cs` — sub (rate-boost)
  material picker; sources items through the same `InventoryBridge`.
- `Assets/_Project/Scripts/Fusion/FusionItemManagers.cs` — per-type fusion
  execution (`FishTankFusionManager`, `FishFusionManager`, `LandscapeFusionManager`).
- `Assets/_Project/Scripts/Fusion/FusionSceneManager.cs` — orchestrates the
  fusion tap (`HandleFusion` / `HandleFusionExtend`) and batched saving.

## What items each picker shows

Both popups build their lists from `InventoryBridge.GetAll(itemType)`, then
filter by rarity (`GetByRarity` for the main popup, `GetUnderRarity` for the sub
popup).

- **FishTank** — the currently **active** tank is excluded (`t.active == true`
  is skipped). You cannot fuse away the active tank.
- **Fish / Landscape** — items are shown **whether equipped or not** (both active
  and inactive state). Equipped items still render with the "active" status dot
  (`fishTankId > 0`). This lets the player pick an equipped fish/landscape as
  fusion material without unequipping it manually first.

## What happens to an equipped item at fusion time

When a fusion consumes a Fish/Landscape that is currently equipped in a tank
(`fishTankId != -1`), `FusionAsync` **unequips it first**, then removes it:

- Fish: `FishTankManager.RemoveFish(id, fishTankId, weight, save: false)` cleans
  the tank's `listFish` / `curDecorSlot`, then `FishManager.RemoveFishById(...)`
  deletes the fish.
- Landscape: `FishTankManager.RemoveLandscape(id, fishTankId, weight, save: false)`
  clears the tank's `listLandscape` slot / `curDecorSlot`, then
  `LandscapeManager.RemoveLandscapeById(...)` deletes the landscape.

This keeps the owning tank's decor state consistent — without the unequip step,
the tank would keep referencing a fish/landscape id that no longer exists.

FishTank fusion is unaffected: fusing away a whole tank already unequips its
contained fish/landscape (setting their `fishTankId` to -1) before the tank is
removed, and the active tank can never be selected in the first place.

## Batched saving (no per-item server pushes)

`FusionAsync` defers all saves (`save: false`) while mutating items in the loop,
mirroring the project-wide "never push to the server per-item in a loop" rule.
`FishTankManager.RemoveFish` / `RemoveLandscape` therefore take a `save` param
(default `true` for existing single-item call sites like the inventory unequip
button).

When any consumed item was equipped, the fusion manager sets a `_fishTankDirty`
flag and flushes `FishTankManager.Save()` **once** in `SaveAsync()`, alongside
its own manager's save — so one fusion tap results in a single push per touched
manager.