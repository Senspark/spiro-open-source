# Fish Layering (Order in Layer / sortingOrder)

Covers how a fish's rendering `sortingOrder` ("Order in Layer" in the Inspector, shown on
its `MeshRenderer` — added automatically by Spine's `SkeletonRenderer`
via `[RequireComponent(typeof(MeshRenderer))]`, not by `SkeletonAnimation` itself) is picked
and kept unique **scene-wide**. For fish movement/boid logic, see `fish_system.md` — this
doc is rendering-depth only.

## Bands

`ZIndexConfig.cs` defines three depth bands a fish can be drawn in. The ranges are deliberately
**wide** so every fish in the scene can get its own unique slot; each band never overlaps
`PEDESTAL` / `LANDSCAPE` / `CREATURE` (a fish can't steal a decor element's layer). The whole layout
sits **below the popup canvas (`sortingOrder = 99`, set in `PopupManager`)** so fish never draw over
an open popup — `BAND_FG` tops out at 90, and everything else grows downward from there.

| Band | Range | Slots | Meaning |
|---|---|---|---|
| `BAND_BG` | -10000..-8200 | ~1800 | background |
| `BAND_MG` | -6000..-3100 | ~2900 | midground |
| `BAND_FG` | -1900..90 | ~1990 | foreground |

Full back→front order (all strictly below 99):
`BACKGROUND_IMAGE (-11000)` < BG fish < `PEDESTAL (-8100..-7100)` < `LANDSCAPE (-7000..-6100)` <
MG fish < `CREATURE (-3000..-2000)` < FG fish (≤ 90) < popup canvas (99). (`sortingOrder` is a
16-bit `short`, down to −32768 — the layout has plenty of negative room.)

`FishBandController.SampleBandFromDistribution()` rolls which band a fish belongs to based
on `BandProbabilities` (`bg`/`mg`/`fg` weights), on `Init()` and again whenever
`RollNewBand()` fires. `FishBandRerollManager.Tick()` calls `RollNewBand()` once per second
for any fish that just went off-screen — this is why a fish's layer can visibly change
mid-game, not a bug. Reroll goes through the same `ApplyBand` → `Reserve` path as the first
spawn, so it can't produce a duplicate either.

## Guaranteeing a unique sortingOrder scene-wide (`FishLayerRegistry`)

Picking a value with plain `Random.Range` independently per fish (the oldest approach) allows
collisions; an earlier fix made them unique only *per school* and separated cross-school
collisions with a tiny per-fish z nudge — but fish in different schools could still look like
they shared a layer. `FishLayerRegistry.cs` now reserves a slot that is unique **across the
entire scene**, and there is **no z nudge anymore** — draw order is governed purely by
`sortingOrder` (all fish stay coplanar at `z = 0`).

- One global `HashSet<int> used` tracks every `sortingOrder` taken by any fish. Because the three
  bands are disjoint integer ranges, this single set enforces uniqueness across all bands *and*
  all schools — there is no `groupId`/per-school scoping anymore.
- `FishBandController.ApplyBand()` calls `FishLayerRegistry.Reserve(band, transform, rendererCount)`.
  `rendererCount` is `GetComponentsInChildren<Renderer>().Length`; `Reserve` finds a free block of
  that many consecutive values and `ZIndexConfig.ApplySortingOrder` writes them (one per renderer),
  so the whole block a fish occupies is reserved, not just its base value.
- `Reserve` first `Release`s the fish's previous block (so a reroll never blocks its own
  re-reservation), then `PickFreeBlock` probes from a random offset within the band's range and
  returns the first free block (no big candidate-list allocation per spawn/reroll).
- **Band spill:** if the requested band is fully booked, `Reserve` tries the other bands in turn and
  takes a free block from the first one with room. The returned `LayerSlot.band` reflects where the
  slot actually came from, and `ApplyBand` adopts it as `currentBand` so visibility / band-based
  logic match where the fish really draws. Only if *every* band is exhausted (unreachable with the
  wide ranges) does `FallbackBlock` log an error and reuse a slot.
- On `OnDisable`, `FishLayerRegistry.Release(transform)` frees the fish's reservation (looked up
  from the `Reservation` recorded at `Reserve` time) so it can be reused by another fish.
- `FishLayerRegistry.Clear()` resets all reservations and must be called anywhere the tank is torn
  down — currently `GameplaySceneContext.ExitScene()`, `VisualTestScene`, and `RepulsionTestScene`,
  alongside the existing `FishBandRerollManager.Clear()` calls.

## Key files

- `ZIndexConfig.cs` — band range constants and `ApplySortingOrder`
- `FishBandController.cs` — band selection + reservation on spawn/reroll
- `FishBandRerollManager.cs` — periodic off-screen reroll trigger
- `FishLayerRegistry.cs` — uniqueness guarantee (this doc's main subject)
