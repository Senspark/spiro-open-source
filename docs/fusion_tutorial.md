# Fusion Tutorial Flow

A one-time guided tutorial that teaches the player to fuse items once their collection gets
crowded. It walks the user Home → Inventory → Fusion, then never shows again.

All state lives on `UserService` (two enums), is persisted through `SaveManager`
(`TutorialSaveData`), and is mirrored to the server via `PushTutorialAsync` /
`ApplyServerTutorialData`. It is **not** a `PopupManager` popup by itself — the main state gates a
`FusionTutorialPopup` popup on Home/Inventory and an in-scene panel on the Fusion screen.

---

## State model

Two independent enums on `UserService` (`Assets/_Project/Scripts/Shared/UserService.cs`):

**`FusionTutorialMainState`** — has the tutorial been earned / finished:

| Value | Int | Meaning |
|---|---|---|
| `NotShow`     | 0 | Not earned yet (initial state). |
| `ReadyToShow` | 1 | Earned — the guided flow is active and will surface on the relevant screens. |
| `Done`        | 2 | Fully completed — never shows again. |

**`FusionTutorialSubState`** — where the user is within the guided flow (only meaningful while main
state is `ReadyToShow`):

| Value | Int | Meaning |
|---|---|---|
| `ReadyToShowHome`      | 0 | Show the intro panel on Home. |
| `ReadyToShowInventory` | 1 | Show the panel on Inventory + reveal the fusion button there. |
| `ReadyToShowFusion`    | 2 | Show the in-scene tutorial panel on the Fusion screen. |
| `Done`                 | 3 | Sub-flow finished. |

Both enums use the same ordinal ordering across the codebase, so comparisons like
`>= ReadyToShow` are used deliberately (e.g. `AquariumInventoryPanel`).

> `FusionTutorialMainState` / `FusionTutorialSubState` getters return `Done` when
> `AppConfig.SkipTutorial` is set, so every check below short-circuits to "already finished" in that
> build.

---

## 1. Earning the tutorial: `NotShow → ReadyToShow`

Triggered on **item creation** in the three inventory managers — a crowded collection is the cue
to teach fusing. Each manager, after creating new items, calls the shared helper:

```csharp
UserService.MaybeReadyFusionTutorial(<thisManager>.Count);
```

`UserService.MaybeReadyFusionTutorial(int itemCountOfType)`:

- No-op if the main state is already `>= ReadyToShow` (the tutorial is one-time — once earned or
  done, item creation never checks or touches it again).
- Otherwise flips `NotShow → ReadyToShow` when that single item type's count reaches
  `UserService.FusionTutorialItemThreshold` (**16**).
- Because the setter persists + pushes to the server, the guard guarantees it fires **at most
  once**, even if called repeatedly inside a create loop.

Call sites (both create methods per manager — covers shop buys, ad rewards, and fusion output,
since fusion routes through `CreateXWithRarity`):

| Manager | Methods | Count checked |
|---|---|---|
| `FishTankManager`  | `CreateFishTankWithRarity`, `CreateFishTanks`   | `_fishTanks.Count` |
| `FishManager`      | `CreateFishWithRarity`, `CreateFishes`          | `_fishes.Count` |
| `LandscapeManager` | `CreateLandscapeWithRarity`, `CreateLandscapes` | `_landscapes.Count` |

The condition is **per type** (16 tanks OR 16 fish OR 16 landscapes), not a combined total.

`OfferPremiumPopup.GrantTankContents` grants its fish/landscapes through the `CreateXFromTestData`
paths (which do **not** self-check), so after granting it re-runs `MaybeReadyFusionTutorial` once per
type with the final counts — so a premium-tank grant that pushes a type to 16 earns the fusion
tutorial exactly as a normal buy would. See `docs/offer_premium_grant.md`.

> **History:** this used to be evaluated once in `ShopSceneManager.OnDisable()` (on leaving the
> Shop, threshold `> 16`). It was moved into the managers so it triggers the moment the 16th item
> of any type is created, regardless of where the creation happened.

---

## 2. The guided flow (`ReadyToShow`, advancing sub-state)

Once `ReadyToShow`, the sub-state drives a three-stop tour. Each screen shows its step and, on the
user's action, advances the sub-state and navigates to the next screen.

1. **Home** — `HomeSceneManager.RefreshScene()` shows `PopupManager.FusionTutorial` when
   `Main == ReadyToShow && Sub == ReadyToShowHome`. `FusionTutorialPopup` displays its **home
   panel**. "Continue"/close → `Sub = ReadyToShowInventory`, hides the popup, loads
   `InventoryScene`.
   - **Follow-up tutorials are mutually exclusive on Home:** fusion, star core, and walking share a
     single priority chain in `RefreshScene()` — **fusion → star core → walking**, at most one per
     Home visit — so they can never stack overlapping popups. (Star core / walking are additionally
     gated on `TutorialMainState == Done`; fusion is not.)

2. **Inventory** — `AquariumInventoryPanel.ShowTutorialPanel()`:
   - Reveals the fusion button once `Main >= ReadyToShow && Sub > ReadyToShowInventory`.
   - Shows `PopupManager.FusionTutorial` when `Main == ReadyToShow && Sub == ReadyToShowInventory`;
     `FusionTutorialPopup` displays its **inventory panel**. "Fusion" button →
     `Sub = ReadyToShowFusion`, hides the popup, loads `FusionScene`.

3. **Fusion** — `FusionSceneManager` (OnEnable) opens the in-scene `fusionTutorialPanel` when
   `Main == ReadyToShow && Sub == ReadyToShowFusion`.

### Banner ad during the tutorial

The banner ad is **hidden while the fusion tutorial is on screen** and **restored when it
completes**, so it never overlaps the tutorial UI:

- `FusionTutorialPopup.OnEnable` calls `AdsManager.Instance?.ToggleBanner(false)` (Home + Inventory
  steps). The popup only enables during the tutorial, so this is unconditional.
- `FusionSceneManager.ShowTutorialPanel()` hides it too and sets a `_bannerHiddenForTutorial` guard,
  so only the banner *we* hid is ever restored — normal fusion-scene use never touches it.
- `FusionSceneManager.HideTutorialPanel()` (completion) and `FusionSceneManager.OnDisable()` (leaving
  the scene with the panel still open) call `AdsManager.Instance?.ToggleBanner(true)` via
  `RestoreBannerAfterTutorial()`.

(While the banner is hidden, the auto-attached `PopupBannerOffset` simply resets to baseline — see
`docs/popup_banner_offset.md`.)

---

## 3. Completing: `→ Done`

`FusionSceneManager.HideTutorialPanel()` (closing the Fusion tutorial panel) sets both:

```csharp
UserService.Instance.FusionTutorialMainState = FusionTutorialMainState.Done; // + server push
UserService.Instance.FusionTutorialSubState  = FusionTutorialSubState.Done;
```

After this, every gate above evaluates false and the tutorial never reappears.

The main onboarding (V1) tutorial does **not** complete the fusion tutorial: `TutorialPopup`'s
skip/complete path (`SkipTutorialV1`) sets only `TutorialMainState` / `TutorialSubState` to `Done`
and leaves `FusionTutorialMainState` untouched (its server push forwards the current fusion value,
not `Done`). Skipping onboarding therefore still lets the fusion tutorial surface later once the
collection reaches 16 items. `ChooseLoginPopup` applies `Done` on the relevant login paths.

---

## 4. Persistence & server sync

- **Local:** each public setter on `UserService` writes `TutorialSaveData` (`fusionMainState` /
  `fusionSubState`) via `SaveManager.Save` + `Flush`. See `docs/save_system.md`.
- **Server push:** the `FusionTutorialMainState` (and `TutorialMainState` / walking / star-core)
  setters fire `ServerApiCall.PushTutorialAsync(...)`. The `FusionTutorialSubState` setter is
  **local-only** (no push) — sub-state is a within-session UI cursor.
- **Restore:** `UserService.ApplyServerTutorialData(...)` (called from `ServerBackup` after Google
  login) and the initial load both assign the **private backing fields directly** (not the public
  setters) to avoid an unwanted write/push on every boot. When loading `ReadyToShow` they reset the
  sub-state to `ReadyToShowHome`; when loading `Done` they set sub-state to `Done`.

---

## 5. Reset / skip / dev

- **Cheat reset:** `CheatManagerApp` resets `FusionTutorialMainState = NotShow` (and the save data),
  so the flow can be re-earned by creating 16 of a type again.
- **Skip:** `AppConfig.SkipTutorial` makes the getters report `Done`;
  `UserService.SkipAllTutorials()` (editor) marks everything done. `FusionTutorialPopup` has an
  editor-only "skip all" dev button.

---

## Key files

| File | Role |
|---|---|
| `Shared/UserService.cs` | State enums, setters (persist + push), `MaybeReadyFusionTutorial`, `FusionTutorialItemThreshold`, load/restore |
| `Inventory/FishTankManager.cs`, `FishManager.cs`, `LandscapeManager.cs` | Call `MaybeReadyFusionTutorial(Count)` on item creation |
| `Home/HomeSceneManager.cs` | Shows the Home step of the popup |
| `Fusion/FusionTutorialPopup.cs` | Home + Inventory panels; advances sub-state, navigates |
| `Inventory/AquariumInventoryPanel.cs` | Inventory step + fusion-button reveal |
| `Fusion/FusionSceneManager.cs` | Fusion-screen panel; sets `Done` on completion |
| `Shared/SaveData/TutorialSaveData.cs` | Persisted fields |
| `Shared/ServerBackup.cs` | Pulls server tutorial state on login |