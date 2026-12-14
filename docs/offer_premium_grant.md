# Offer Premium Grant

How the FTUE "offer" step grants the premium fish tank (and its contents) after a successful
subscription purchase.

## Where

`Assets/_Project/Scripts/Script/OfferPremiumPopup.cs` — shown during the new-user tutorial (FTUE
`FtueV3SubState.Offer`). The user has just meditated inside a richly decorated premium tank
(spawned visually by `MeditateController` from a `TutorialV2PremiumSetup`). The popup offers the
yearly subscription; on success it grants that exact tank so the home scene keeps showing what the
tutorial previewed.

## Flow

1. `OnBuyClicked` → `ShopManager.BuySubscriptionAsync(ShopIAPManager.YearlySubsPack)`.
2. On success, a "purchase_successfully" notification is shown; its `onClose` calls
   `GrantPremiumItemsAndContinue`.
3. `GrantPremiumItemsAndContinue`:
   - Resolves the `TutorialV2PremiumSetup` (from `GameNavigationService.TutorialV2Setup`, else from
     `TutorialV2Config` indexed by `NewTutorialManager.PremiumTankIndex`).
   - Creates the tank via `FishTankManager.CreateFishTankWithRarity(1, rarity)`, then overrides
     `pedestalId` / `backgroundPath` from the setup and marks it `active = false`,
     `isBackground = false`.
   - **`GrantTankContents(setup, tankData.id)`** populates the tank with its fish and landscapes
     (see below).
   - Saves the tank once, then equips it as the active background (`ActiveFishTank` +
     `SetActiveBackground`), and sets `NewTutorialManager.BoughtPremiumInOffer = true` so the FTUE
     skips the now-redundant inventory tutorial popup.
   - Marks the inventory tutorial complete (see below).

## Marking the inventory tutorial done

The inventory `TutorialPopup` (Module E) is shown two ways: as a step in the FTUE flow
(`NewTutorialManager.InventoryTutorial`) and **contextually** when the Inventory tab is opened —
`InventorySceneManager.Start` shows it whenever `UserService.TutorialMainState < Done` and
`TutorialSubState < ToInventory`.

Setting `BoughtPremiumInOffer` only handles the FTUE-flow path
(`ModuleAfterNotificationPermission` routes straight to `LoginOffer`), so the contextual TabBar path
would still fire. Rather than special-casing `BoughtPremiumInOffer` in the TabBar / InventoryScene
trigger, the grant brings the tutorial state itself to completion — exactly what the new-FTUE skip
in `Fusion/TutorialPopup.cs` does:

```csharp
UserService.Instance.TutorialMainState = TutorialMainState.Done;
UserService.Instance.TutorialSubState  = TutorialSubState.Done;
```

The `TutorialMainState` setter persists the state and pushes it to the server. Every gate keyed off
`TutorialMainState` now reads "done", so opening Inventory from the TabBar no longer shows the
tutorial. `NewTutorialManager.IsFlowActive()` is keyed on `CurrentModule` (not `TutorialMainState`),
so the remaining notification-permission → login steps — and the deferred FTUE banner reveal — are
unaffected.

### New-flow (QuestionFTUE) skip must still advance to LoginOffer

In the new flow (`TutorialSystem` / QuestionFTUE), modules run as a fixed linear list
(… ShowOffer → Notification → **InventoryTutorial** → **LoginOffer**). The premium grant sets
`TutorialSubState = Done`, so when the `InventoryTutorial` module shows `Fusion/TutorialPopup`, its
`ShowCurrentPanel` finds no panel for the `Done` index and takes the "missing panel, auto-complete"
branch — which hides the popup **without** calling `TutorialSystem.CompleteCurrentModule`. That would
stall the flow at `InventoryTutorial` and the final login `ConfirmationPopup` (`LoginOffer`) would
never show.

`Action_InventoryTutorial.Execute` guards against this: when `NewTutorialManager.BoughtPremiumInOffer`
is set (or `TutorialSubState` is already `Done`), it skips showing the popup and calls
`TutorialSystem.Instance.CompleteCurrentModule()` directly, so the flow always advances to
`LoginOffer`. This guarantees the login prompt appears at the end of the tutorial on **both** the
skip-offer and purchase-success paths.

## GrantTankContents (fish + landscape grant)

The `TutorialV2PremiumSetup` carries a `List<FishName> fishNames` and a
`List<MockLandscapeConfig> landscapes` — the same data `MeditateController` used to spawn the
preview. `GrantTankContents` turns those into owned inventory items placed inside the granted tank:

- **Fish** — for each `FishName`, builds a `FishCreationData { fishTankId, rarity, name }` and calls
  `FishManager.CreateFishFromTestData(data, save: false)`. The name comes from
  `FishNameHelper.GetFishNameString`. Rarity is derived by `GetFishRarity`: Epic / Legend /
  Super-Legend fish carry their tier in the enum prefix (`E_` / `L_` / `SL_`); the generic
  `Fish1`–`Fish6` sprites have no intrinsic tier and are granted as **Super Rare** (they come from
  the common/rare/super_rare name pool, not the tank's tier).
- **Landscapes** — for each `MockLandscapeConfig` (index `i`), builds a `LandscapeCreationData`
  with the config's `rarity`, `name`, the chosen `pedestalPos` (see below), and a `Creature` when
  `creatureName` is set and not `"none"`, then calls
  `LandscapeManager.CreateLandscapeFromTestData(data, save: false)`. That call assigns the landscape
  to the tank's pedestal slot (`FishTankData.listLandscape[pedestalPos] = id`) and stores the same
  `pedestalPos` on the `LandscapeData`, which is what every render path (`Decor`, `FeedingScene`,
  `MeditateController`) reads to position it.

### Matching the preview's pedestal arrangement

The config's `landscapes` list has no explicit pedestal indices — `MeditateController.SpawnLandscape`
assigns them at preview time by sorting the pedestal group's slots into reading order (Y descending,
then X ascending) and placing `landscapes[i]` on the i-th reading-order slot. That physical slot
index is **not** necessarily `i`.

Because the meditation scene (and its pedestal group) is torn down by `GoBack()` → `OnDisable` →
`PedestalManager.ClearPedestal()` **before** the offer popup is shown in Home, the sort cannot be
recomputed at grant time. So `SpawnLandscape` records the chosen slot per landscape into
`GameNavigationService.TutorialV2LandscapeSlots` (index `i` ↔ `landscapes[i]`), and `GrantTankContents`
reuses those slots as `pedestalPos`. If the capture is missing or shorter than the list (e.g. the
preview never ran), it falls back to `pedestalPos = i`. The list is cleared alongside
`TutorialV2Setup` when the FTUE tutorial state is torn down (both the grant and decline paths).

### Fusion tutorial check

Creating 16+ of any single inventory type earns the fusion tutorial
(`UserService.MaybeReadyFusionTutorial`, threshold 16 — see `docs/fusion_tutorial.md`).
`CreateFishTankWithRarity` already runs that check for the granted tank, but the
`CreateXFromTestData` paths used for the fish/landscapes do not. So after the grant,
`GrantTankContents` calls `MaybeReadyFusionTutorial` once per type (fish, landscape, fish tank) with
their final counts. The helper is idempotent (no-op once the tutorial is already earned/done), so if
the grant pushes any one type to 16 the fusion tutorial surfaces on the next Home/Inventory visit,
exactly as a normal shop buy would.

### Batched save (no per-item server push)

Both create calls take a `save` flag. `GrantTankContents` passes `save: false` so neither manager
writes/pushes on every iteration, then calls `FishManager.Save()` / `LandscapeManager.Save()` once
each at the end (only if any item was actually created). The tank's own slot mutations
(`AddFish` / `AddLandscape` / `SetLandscapeAtPedestal`, all threaded with the same `save` flag) are
persisted by the single `tankManager.Save()` that follows. This follows the project's
"never push to the server per-item in a loop" rule — see `Assets/CLAUDE.md`.

The `save` parameter on `CreateFishFromTestData`, `CreateLandscapeFromTestData`, `AddFish`,
`AddLandscape`, and `SetLandscapeAtPedestal` all default to `true`, so every other caller
(single-item grants in `Decor`, `StreakRewardController`, `TutorialPopup`) is unchanged.

## Decline path

`OnCloseClicked` grants nothing, reverts the background to the common tank
(`BackgroundAnimation.PlayBackground`), clears the tutorial state, and continues the FTUE.