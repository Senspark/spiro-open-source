# Pre-registration Reward

## Overview

Accounts created before the game's release are eligible for a one-time "pre-registration
reward". The client checks/claims this with the server exactly once (per device), only after
both of the following are true in the same session:

1. Login has succeeded — `UserService.Instance.IsAuthenticated()` (client secret present).
2. The tutorial is done — `UserService.Instance.TutorialSubState == TutorialSubState.Done`.

If either condition isn't met yet, nothing is called and nothing is saved locally — the check
simply runs again next time (next app open, or when the tutorial finishes later in the same
session). This mirrors the one-shot pattern used by `FirstGiftService`.

The reward itself is a fixed bundle of box items, granted and saved to the account
**before** the popup is even shown — see "Reward composition" below.

## Flow

```
LoadingSceneManager.LoadTabBarAndNavigateAsync()   (login confirmed)
        │
        ▼
PreRegistrationRewardService.TryCheckAndClaim()
        │  already claimed locally? ──yes──▶ stop
        │  not authenticated?       ──yes──▶ stop (no call, no save)
        │  tutorial not Done yet?   ──yes──▶ stop (wait for TutorialTrigger==Done)
        ▼
ServerApiCall.ClaimPreRegistrationReward()   POST /api/pre_register/claim
        │
        ├─ call failed / unparseable response → do nothing, local data untouched
        │                                        (retries next trigger/app open)
        ├─ Data.Success == true  → ShopManager.CreateItems() grants the box items,
        │                          claimed = true is saved, THEN
        │                          PopupManager.ShowPreRegistrationReward(boxFishTankItems, boxFishLandscapeItems)
        └─ Data.Success == false → save claimed = true locally (ineligible account,
                                     or already claimed by a previous call — treated
                                     the same; stops the client from asking again)
```

## Reward composition

`PreRegistrationRewardService` grants a fixed bundle via `ShopManager.CreateItems` (same helper
the shop and meditation-pack bundle use), no balance/slot check beforehand (this is a free grant,
not a purchase — `ShopManager.CreateItems`'s underlying managers still internally clamp to
available inventory slots):

- `RewardBoxFishTankCount` = 50 → `ShopManager.CreateItems(ShopItemType.BoxFishTank, 50)`
- `RewardBoxFishLandscapeCount` = 75 → `ShopManager.CreateItems(ShopItemType.BoxFishLandscape, 75)`

Both calls happen, and `claimed = true` is saved + flushed, **before** `PopupManager.ShowPreRegistrationReward`
is invoked — so the items are in the user's inventory and the local flag is set regardless of
whether/when the user actually taps Claim in the popup.

`PreRegistrationRewardService` also listens for `EventKey.TutorialTrigger`
(`UserService.TutorialSubState` setter) so a user who is still going through the tutorial when
the app opens gets checked the moment they finish it, in the same session — not just on next
app launch.

## Server contract

`POST /api/pre_register/claim` — signed like every other authenticated game endpoint
(`ServerApiCall.GetHeaders`: `x-username`, `x-device`, `x-timestamp`, `x-secret`, `x-signature`).
Body is always `{}`.

```json
{ "data": { "success": true } }
```
`success: true` only the *first* time the call grants the reward for that account (server-side
side effect). `success: false` covers both "account created on/after release" and "already
claimed by a previous call" — the client treats these identically (no popup, no save).

## Local state

`PreRegistrationRewardSaveData` (`SaveManager`, `pre_registration_reward.sav`) — a single
`claimed` bool, written in `PreRegistrationRewardService.RunCheckAsync` in both branches:

- `Data.Success == true` — right after granting the box items via `ShopManager.CreateItems`,
  before the popup is shown (see "Reward composition" above). This branch also unlocks the
  `FoundingFlow` achievement (`SetReward(FoundingFlow, 1)`; see `docs/achievement.md`) at grant
  time, so it's awarded to every eligible user regardless of whether/when they tap Claim. Claiming
  in the popup no longer touches save data — it only shows the summary popups.
- `Data.Success == false` — nothing to grant: ineligible account, or already claimed by a
  previous call/device. This stops the client from calling the endpoint again on every app
  open once the server has settled the account's state.

Because `claimed = true` is saved at grant time (not at Claim-tap time), if the user dismisses
the app before ever tapping Claim, the items are still in their inventory and the popup simply
won't be shown again — there's no re-grant risk since the server itself only grants once
(`success: true` the first time only) and the local flag mirrors that immediately.

Local data is deliberately **not** touched when the call itself fails or the response can't be
parsed (`resp.Success == false` or `resp.Data == null` at the `ApiResponse` level — network
error, timeout, bad JSON) — only an explicit server answer (`true` or `false`) writes local
state, so a flaky connection can't falsely mark the reward as claimed.

## UI

`PreRegistrationRewardPopup.prefab` (`Resources/Prefabs/Popups/`) — built off `NotificationPopup`'s
visual style (dim background, `Card` panel, title). Structure:

- `TitleText` — "Pre-registration Reward" (`pre_registration_reward` localization key)
- `ItemsRow` — `HorizontalLayoutGroup` with 3 placeholder item slots (`ItemSlot1/2/3`, wired to
  `itemIcon1/2/3` on the script). **Still visual-only** — they render a generic frame sprite and
  are not bound to the actual granted items (those are shown afterwards via the BuySummaryPopup
  chain below, which does render real item cards).
- `ButtonRow` → single **Claim** button (`claim` localization key), reusing `NotificationPopup`'s
  green button styling. Tapping it hides this popup, then shows
  `PopupBuySummary` (the same popup
  the shop's buy flow uses — `PopupManager.BuySummary`) once for the granted `BoxFishTank` items
  and once for the granted `BoxFishLandscape` items, back-to-back (second one opens when the user
  closes the first). Each summary's title reuses the shop's `"all_minted_x"` format with the
  `box_fish_tank` / `box_fish_landscape` localization keys. A group with zero items (e.g. slots
  were full so nothing of that type was actually granted) is skipped, not shown as an empty popup.

`PopupManager.ShowPreRegistrationReward(boxFishTankItems, boxFishLandscapeItems)` (constant
`PopupManager.PreRegistrationReward`) is the semantic helper that loads/shows the popup, called
by `PreRegistrationRewardService` after the items have already been granted.

## Current limitations (by design, for now)

- The 3 item slots in the popup itself are static placeholders — they don't reflect the actual
  granted items (the BuySummaryPopup chain shown after Claim does). If that's ever needed,
  `PreRegistrationRewardPopup.Configure` would need to also populate `itemIcon1/2/3` from the
  granted item lists it already receives.
- `PreRegistrationRewardService.RunCheckAsync` does not retry within the same session on network
  failure (matches `FirstGiftService`'s one-shot-per-session pattern) — it will retry on the next
  app open since the local `claimed` flag is never set without an explicit server response
  (`true` or `false`).

## Key files

- `Scripts/Shared/ServerApiCall.cs` — `ClaimPreRegistrationReward()`, `PreRegistrationClaimResult`
- `Scripts/Shared/SaveData/PreRegistrationRewardSaveData.cs`
- `Scripts/Shared/PreRegistrationRewardService.cs` — reward composition constants, grants items
  via `ShopManager.CreateItems`
- `Scripts/Shared/PreRegistrationRewardPopup.cs` — Claim → `PopupBuySummary` chain
- `Scripts/Shared/PopupManager.cs` — `PreRegistrationReward` constant, `ShowPreRegistrationReward`
- `Scripts/Shop/ShopManager.cs` — `CreateItems(ShopItemType.BoxFishTank/BoxFishLandscape, ...)`
- `Scripts/Shop/PopupBuySummary.cs` — reused as-is for the claim summary popups
- `Scripts/Loading/LoadingSceneManager.cs` — singleton creation + `TryCheckAndClaim()` call site
- `Resources/Prefabs/Popups/PreRegistrationRewardPopup.prefab`
