# IAP & Subscription System

## Overview

There are **two independent, OR'd sources** of the same "subscription benefit" (ad-free + FishTank bonuses):

1. **IAP subscription** — bought via `PurchaseManager`, reconciled against the store and verified with the server (`KEY_HAS_ACTIVE_SUBS`).
2. **Premium** — a server-only flag from `POST /api/premium/is_premium` (`KEY_USER_IS_PREMIUM`).

`SubscriptionService` (MonoBehaviour singleton) is the single owner of the reconciliation/verification *logic* for both sources. It exposes one combined query — the static `SubscriptionService.HasBenefit()` — and one change event (`OnSubscriptionChanged`), so consumers never hand-combine the two flags themselves. Being static, `HasBenefit()` can be called from any class without holding a reference to the singleton (it safely returns `false` if the singleton hasn't been created yet).

### What the benefit actually grants (`SubscriptionBenefitConfig` / `SubscriptionBenefits`)

Benefit logic is split into two pieces, both in `Script/Shop/SubscriptionService.cs`:

- **`SubscriptionBenefitConfig`** — raw values only (constants/lists), no entitlement logic.
- **`SubscriptionBenefits`** (readonly struct) — resolves each raw value against one `hasBenefit` flag (`hasBenefit ? subscriberValue : freeValue`). This is the *only* place that ternary is written.

To add a new benefit: add the raw value to `SubscriptionBenefitConfig`, then add one resolved property/method to `SubscriptionBenefits`. Nothing else needs to change — `SubscriptionService` itself stays untouched.

| Constant (`SubscriptionBenefitConfig`) | Value | Meaning |
|---|---|---|
| `StarCoreRewardMultiplier` | `1.3f` | +30% star core reward per meditation session |
| `CooldownMultiplier` | `0f` | Fish tank cooldown eliminated entirely (0 = no cooldown at all) |
| `FreeModes` | `{ Calm, Focus }` | Meditation modes a free user can pick in PopupChooseMode |
| `FreeDefaultMode` | `Calm` | Mode PopupChooseMode defaults to for a free user |
| `SubscribedDefaultMode` | `AutoPlay` | Mode PopupChooseMode defaults to for a subscriber/premium user |
| `FreeMaxMeditateMinutes` | `15` | Max total meditation duration (minutes) a free user can select in PopupChooseMode's pickers |
| `FreeMaxActiveFishTanks` | `1` | Max fish tanks a free user can have active at the same time |
| `SubscribedMaxActiveFishTanks` | `10` | Max fish tanks a subscriber/premium user can have active at the same time |

Consumers never construct `SubscriptionBenefits` themselves — they read it off `SubscriptionService.Current`, which always resolves against the live `HasBenefit()` value:

```csharp
SubscriptionService.Current.StarCoreRewardMultiplier  // 1.3x if HasBenefit(), else 1x (normal)
SubscriptionService.Current.CooldownMultiplier        // 0x if HasBenefit() (no cooldown), else 1x (normal cooldown)
SubscriptionService.Current.IsModeAllowed(mode)       // true for any mode if HasBenefit(), else only FreeModes
SubscriptionService.Current.DefaultMode               // AutoPlay if HasBenefit(), else Calm
SubscriptionService.Current.CanUseDownloadMusic       // true (all music) if HasBenefit(), else built-in tracks only
SubscriptionService.Current.MaxMeditateMinutes        // 1439 (23h59m) if HasBenefit(), else FreeMaxMeditateMinutes (15)
SubscriptionService.Current.AllowPlayMusicOnBackground // true if HasBenefit(), else false (home-like: pauses on background, no media notification)
SubscriptionService.Current.AllowInteractLandscape    // true if HasBenefit(), else false (tapping an equipped landscape does not call MoveToHome)
SubscriptionService.Current.MaxActiveFishTanks        // 10 if HasBenefit(), else 1 (free users have a single active tank)
SubscriptionService.Current.AllowPremiumFeed          // true if HasBenefit(), else false (FeedButton only allows single-tap feed)
```

`AllowPlayMusicOnBackground`, `AllowInteractLandscape`, and `AllowPremiumFeed` are pure on/off toggles (like `CanUseDownloadMusic`) — they have no raw constant in `SubscriptionBenefitConfig` since there is no free-vs-paid *value*, just an on/off gate.

### Music gating (`CanUseDownloadMusic`)

`MeditationManager.listSong` is the built-in track list (bundled, always `isDownloaded = true`, populated in `DataManager.PopulateTestData()`); `_downloadedSongs` is the list of tracks the user has downloaded from the server (`AudioDownloadService.BuildSongConfigs()`, pushed in via `RefreshDownloadedSongs()`). A free user is restricted to `listSong` only; a subscriber/premium user gets both lists merged (unchanged prior behavior).

`MeditationManager.GetAvailableSongs()` (private) is the single choke point that applies this gate — `GetAllMusicList()`, `GetTracksForCurrentMode()`, and `GetCurrentSong()`'s random pick all read through it instead of calling `MergeSongLists` directly:

```csharp
private List<SongConfig> GetAvailableSongs() =>
    SubscriptionService.Current.CanUseDownloadMusic ? MergeSongLists(listSong, _downloadedSongs) : listSong;
```

Since `AudioController.RefreshSongList()` already rebuilds `_songList` from `GetTracksForCurrentMode()` and clears `_song`/`MeditationManager.currentSong` if they're no longer in the rebuilt list (e.g. after a downloaded track's file is deleted), the same self-healing covers a lapsed subscription for free: `AudioController` also subscribes to `SubscriptionService.OnSubscriptionChanged` (in `Start()`'s fallback branch via `SubscribeToSubscriptionService()` coroutine, and directly in `InitHomeMusic()` since `SubscriptionService` is already created by that point in the boot sequence) and calls `RefreshSongList()` + `PushAdjacentTracksToNative()` on every change — so a user whose subscription lapses mid-session immediately drops any currently-playing/queued downloaded track and falls back to the built-in list.

`RewardPopupController.ReceiveStarCore()` multiplies the rolled star core amount by `SubscriptionService.Current.StarCoreRewardMultiplier` before applying the streak bonus and the daily claim cap — this is the actual +30% star core benefit applied to the reward popup. The full reward is credited to the active tanks via `FishTankManager.IncreaseStarCore()`, which fills the mainBackground (`isBackground`) tank first and then the rest by descending `starCoreCapacity` (overflowing until absorbed or every active tank is full). The base/streak-bonus split (`adjustReward` vs `finalReward - adjustReward`) is computed only for the reward fly-out animation, not for tank routing.

`FishTankManager.IncreaseStarCore()` multiplies the tank's configured `claimTimeMinutes` by `SubscriptionService.Current.CooldownMultiplier` when a tank becomes full: subscribers/premium users get `cooldownMs = 0` (the tank clears on the very next cooldown check, i.e. no waiting), everyone else gets the normal, unmodified cooldown duration.

### Meditation mode gating (PopupChooseMode / ModeButton)

`GameModeManager.GameMode` has 8 selectable modes (`Calm`, `Relax`, `Focus`, `Sleep`, `Move`, `AutoPlay`, `Sport`, `Manual`). A free user may only pick `SubscriptionBenefitConfig.FreeModes` (`Calm`, `Focus`); a subscriber/premium user may pick any of the 8.

- `ModeButton` (`Script/UI/ModeButton.cs`) checks `SubscriptionService.Current.IsModeAllowed(mode)` on `OnEnable` and whenever `SubscriptionService.OnSubscriptionChanged` fires, setting `button.interactable = allowed` and toggling a `lockIcon` GameObject (shown when the mode is not allowed).
- `PopupChooseMode.RestoreFromManager()` (`Script/UI/PopupChooseMode.cs`), called on `OnEnable`, only restores the saved `GameModeManager.Instance.UserIntent` if it is both a valid mode and currently allowed (`SubscriptionService.Current.IsModeAllowed`); otherwise it falls back to `SubscriptionService.Current.DefaultMode` — `Calm` for free users, `AutoPlay` for subscribers/premium (unchanged prior behavior). This covers the case where a mode was picked while subscribed and the subscription has since lapsed.

### Meditation duration gating (PopupChooseMode / ScrollPicker)

Free users are capped at `SubscriptionBenefitConfig.FreeMaxMeditateMinutes` (15 minutes) total; subscribers/premium users keep the full 23h59m (1439 minute) range.

`PopupChooseMode.ApplyBenefitLimits()` derives the hour/minute picker value limits from `SubscriptionService.Current.MaxMeditateMinutes` and re-applies them on `Awake`/`Init`, on every `OnEnable`, and whenever `SubscriptionService.OnSubscriptionChanged` fires while the popup is open (same pattern as `ModeButton.RefreshInteractable()`). The hour wheel always keeps its full label content (still shows/scrolls through 0-23 even while locked) — only the *reachable value* is restricted, via `ScrollPicker.SetLimit`. The minute wheel's actual label content is rebuilt to match the limit (`SetLimit(..., restrictVisibleRange: true)`), so a free user's minute wheel only ever contains 0-15 — nothing renders past 15, and nothing wraps around to show 15 below 0:

- **Free**: hour picker's value is limited to `[0, 0]` and it's set non-interactable (`ScrollPicker.SetInteractable(false)`) — the wheel still shows all 24 hour numbers, but scrolling is blocked entirely and the value stays pinned at 0. Minute picker's labels are rebuilt to `[0, 15]` with looping disabled (`ScrollPicker.SetLimit(0, 15, loop: false, restrictVisibleRange: true)`) — the wheel only contains 0-15, drag/fling clamps at both ends, and (since it's non-looping) only a single copy of the label set is built so nothing appears past 15 or below 0. `hourPickerLockIcon` (assigned in the Unity editor on `PopupChooseMode`) is shown.
- **Subscriber/premium**: hour picker's value limit is `[0, 23]` — unrestricted, matching the wheel's full content, looping and interactable (unchanged prior behavior). Minute picker's labels are rebuilt back to `[0, 59]` (a no-op if already built at that range) with looping enabled — full range, wraps normally. `hourPickerLockIcon` is hidden.

`ScrollPicker` (`Script/UI/ScrollPicker.cs`) supports this via two runtime methods added for this feature. `_min`/`_max` (the wheel's built label content, e.g. 0-23) default to the full range passed at construction but are mutable; a separate `_limitMin`/`_limitMax` pair (defaults to the full `_min`/`_max`) constrains the value:

- `SetLimit(int min, int max, bool loop, bool restrictVisibleRange = false)` — clamps `_limitMin`/`_limitMax` into the wheel's `_min`/`_max`, sets loop mode, and re-clamps the current value into the new limit if needed. By default this is cheap to call repeatedly (e.g. every `OnEnable`) — no label rebuild. When `restrictVisibleRange` is `true` and `[min, max]` differs from the wheel's current `_min`/`_max`, it instead rebuilds the wheel's actual label content to exactly `[min, max]` (destroys/recreates the `Content` children) and repositions the current value into it — used by the minute picker so free users never see/scroll to 16-59. `BuildLabels()` builds 3 stacked copies of the label set when `_loop` is `true` (seamless wraparound) but only 1 copy when `_loop` is `false` (nothing renders past either end) — so non-looping wheels rebuilt via `restrictVisibleRange` show nothing beyond their limit, while the hour picker (never rebuilt, always built with `loop: true` at construction) keeps its full wraparound-capable label set even while locked. When `loop` is `false`, drag/fling clamp at `[limitMin, limitMax]` instead of wrapping (`ScrollPickerOptions.loop`, default `true`, preserves prior unconditional-looping behavior for any other future picker).
- `SetInteractable(bool interactable)` — blocks/unblocks drag-to-scroll input (`OnPointerDown` no-ops while `false`) without changing the current value.

If a user's saved `MeditationManager.meditateTime` exceeds their current tier's cap when the popup restores it (e.g. downgraded from subscriber to free), `PopupChooseMode.RestoreFromManager()` reads the actual (clamped) value back off the pickers via `UpdateMeditateTime()` rather than trusting the pre-clamp local — so `MeditationManager.meditateTime` always matches what's shown on screen.

### Active fish tank gating (FishTankManager)

A free user may have **1** fish tank active at a time; a subscriber/premium user may have up to **10** active at the same time (`SubscriptionService.Current.MaxActiveFishTanks` → `FreeMaxActiveFishTanks` / `SubscribedMaxActiveFishTanks`). Active tanks are the ones that accumulate star cores (`IncreaseStarCore` fills the mainBackground tank first, then the rest by descending `starCoreCapacity`, overflowing until every active tank is full) and are shown during meditation (`GetActiveFishTanks()`); exactly one active tank is also the `isBackground` tank rendered behind the meditation scene.

- `FishTankManager.ActiveFishTank(int id)` enforces the cap. With cap `1` (free) it deactivates every other tank and makes the target both active and the background — a single-active switch (unchanged prior behavior). With cap `> 1` (subscriber) it *adds* the target to the active set without deactivating the others, up to the cap, and keeps exactly one background among the active tanks. It returns `false` (no change) when the tank is already active or the cap is already reached.
- `FishTankManager.DeactivateFishTank(int id)` lets a **subscriber** turn an active tank back off. It only succeeds for a subscriber (cap `> 1`) whose target tank is active and is **not** the background (`isBackground`) — the background tank always stays active, so there is always at least one active tank. Deactivating everything else therefore bottoms out at a single active tank: the background one. Returns `false` (no change) otherwise. Free users never reach this (their single active tank is always the background). `AquariumInventoryPanel.HandleDeactivate()` drives it and re-syncs the popup on rejection.
- Only **one** tank is ever the background. Selecting a new one (`onSetBackground` → `AquariumInventoryPanel.HandleSetBackground` → `FishTankManager.SetActiveBackground`) sets `isBackground` on the target and clears it on every other tank (exclusive single-select, same shape as free-user active selection); the previously-background tank stays active (and becomes deactivatable). The `mainBg` toggle is only reachable for an active tank, so the background is always one of the active tanks. `HandleSetBackground` shows **no toast** — neither on a successful switch nor when the tank is already the background (it just no-ops); the former `selected_successfully` / `already_set_as_background` toast strings and localization keys were removed.
- `AquariumInventoryPanel.HandleActivate()` no-ops (returns silently) when `ActiveFishTank` returns `false` because the cap is reached — but first calls `RefreshFishTankPopupIfOpen()` so the popup's optimistically-flipped active toggle snaps back to the real (still-inactive) state instead of staying visually ON. `HandleDeactivate()` does the same snap-back when a deactivation is rejected (e.g. trying to turn off the background tank).
- `PopupInventory.OnActiveToggleChanged()` turns an inactive tank on (activation request → `onActivate`) or an active **non-background** tank off (deactivation request → `onDeactivate`); toggling the background tank off snaps back. `RefreshActivateButton()` gates the "set as background" control's container GameObject (`mainBg`) on `SubscriptionService.HasBenefit() && tank.active`: shown only for a subscriber whose selected tank is currently active. A free user (single active tank, always the background) never sees it, and an inactive tank never shows it — the control appears the moment a subscriber activates a tank. It also tints `activeStateTxt` amber (`#F5AC05`) when actionable and grey (`#707070`) while the tank is on cooldown.
- **Active-dot status sprite.** The fish-tank status dot now has three states backed by three icons cached once (static `_spriteActive` / `_spriteInactive` / `_spriteMainBg`, loaded from `ResourcesPath.Icon.StatusActive` / `StatusInactive` / `StatusMainBg` = `icon_status_active` / `icon_status_inactive` / `icon_status_mainBg`). Both `InventoryItemCell.SetActiveDotFishTank(tank)` (grid cell) and `PopupInventory.SetActiveDotFishTank(tank)` (detail popup) pick the sprite by entitlement:
  - **Free user:** `active` → `_spriteActive`, else `_spriteInactive`.
  - **Subscriber (benefit):** `active && mainBackground` → `_spriteMainBg`; `active` (not background) → `_spriteActive`; else `_spriteInactive`.

  The dot is now **always visible** and only the sprite changes — a behavior change from the old fish-tank rule (which showed the active icon only and hid the dot entirely when inactive). Fish/Landscape dots are unaffected: they stay a simple equipped→`_spriteActive` / unequipped→`_spriteInactive`.
- The `mainBg` toggle/switch (`mainBgToggle` / `mainBgSwitchCtrl`) reflects `FishTankData.mainBackground`, a computed (non-serialized) property: `SubscriptionService.HasBenefit() ? isBackground : active`. Free users only have one active tank, so `mainBackground` simply follows `active`; subscribers pick one of their several active tanks as the background, so it follows `isBackground` (set via `onSetBackground` → `FishTankManager.SetActiveBackground`).
- **Background rendering with multiple active tanks.** `BackgroundAnimation` keeps a list of the active tanks' full background paths (`BackgroundPaths`), rebuilt on every `PlayBackground()` from `MeditationManager.GetActiveBackgroundPaths()`. The list is ordered with the mainBackground (`isBackground`) tank at **index 0**, and `PlayBackground()` loads index 0 by default (except in decor-preview mode, which still overrides). Activating a tank adds its path, deactivating removes it, and choosing a new background (`FishTankManager.SetActiveBackground`, which now calls `PlayBackground()`) moves the chosen path to index 0 and updates the rendered background. `MeditationManager.GetActiveBackgroundPath()` (single-path callers) likewise now returns index 0 — the `isBackground` tank — instead of the first active tank found.
- **Swapping backgrounds during meditation.** `MeditateController`'s `swapBgLeft` / `swapBgRight` buttons (whose `swapBg` container is only shown to subscribers, gated in `RefreshLockIcons`) call `BackgroundAnimation.SwapBackground(-1 / +1)`, which advances `_backgroundIndex` (wrapping) through `BackgroundPaths` and loads that entry. It **no-ops when there are 0 or 1 active tanks** (nothing to swap to). `PlayBackground()` always renders index 0 (the mainBackground) but does **not** touch `_backgroundIndex`. `BackgroundAnimation.ResetBackgroundIndex()` sets `_backgroundIndex = 0` **and re-renders index 0**, so a swapped-to background visibly reverts to the mainBackground. It is called on: leaving the meditate screen (`MeditateController.OnDisable`), and whenever the active-tank set or the chosen background changes — `FishTankManager.ActiveFishTank`, `DeactivateFishTank`, and `SetActiveBackground` (i.e. toggling `mainBgToggle` or activating/deactivating a tank) each reset it, then call `PlayBackground()` to rebuild the path list.
- `FishTankManager.EnforceActiveTankLimit()` handles a lapsed subscription: it trims the active tank count down to the current cap, keeping the background tank plus the highest-priority tanks (rarity → starCoreCapacity → id). It runs on two triggers:
  - **Immediately on expiry** — `FishTankManager.BindSubscriptionChanges()` subscribes to `SubscriptionService.OnSubscriptionChanged`; when the benefit is lost the cap drops from 10 to 1, so `HandleSubscriptionChanged()` forces the trim (and saves) right away rather than waiting for the next read. Because `FishTankManager` is created *before* `SubscriptionService` in the boot sequence (`SetupInventoryManagers` runs before `SetupShopManagers`), it can't subscribe from its own `InitAsync()`; instead `LoadingSceneManager.SetupShopManagers()` calls `FishTankManager.Instance?.BindSubscriptionChanges()` right after creating `SubscriptionService`.
  - **Lazily on read** — the same trim also runs inside `GetFishTanks()` / `GetActiveFishTanks()` (which save if anything changed), a safety net covering any change event missed during boot (e.g. the reconciliation that runs before the bind). Either way a user downgraded from 10 active tanks to the free tier ends up with a single active tank.
  - **Guard against the unknown-benefit window** — `EnforceActiveTankLimit()` first checks `SubscriptionService.Instance == null` and no-ops (returns `false`, nothing trimmed or saved) if so. This matters because `FishTankManager` exists for two full boot steps (`SetupInventoryManagers` → `SetupShopManagers`) before `SubscriptionService` is constructed at all, and during that window `AchievementManager.Instance?.UpdatePersonalBestsInternal()` (called from `SetupInventoryManagers`, `LoadingSceneManager.cs:494`) calls `GetAboveCommonInventoryCount()` → `FishTankManager.GetFishTanks()`, i.e. a lazy-read trim fires before subscription state is known. Without the guard, `SubscriptionService.Current` silently defaults to the free-tier cap (`HasBenefit()` returns `false` when `Instance == null`) — so a returning *subscriber's* multiple active tanks would be trimmed to 1 and that trim immediately persisted via `Save()`, permanently losing the correct state even though `UserService`'s own persisted subscription flags (loaded synchronously and correctly, earlier in boot via `SetupServerManagers`) said the user still had the benefit. The fix is deliberately in `EnforceActiveTankLimit()` rather than reordering boot steps, so it also covers any other early/timing-dependent caller (e.g. `MeditationManager`'s background-sprite preload) that might read fish tanks before `SubscriptionService` exists.
- `HandleSubscriptionChanged()` also fixes the mirror-image case, **benefit gained mid-cooldown**: `IncreaseStarCore()`/`AddStarCoreToTank()` only resolves `CooldownMultiplier` once, at the moment a tank becomes full, and bakes the resulting duration into `cooldownEnd` — so a tank that filled up (and started a normal-length cooldown) while the user was still free would otherwise keep counting down at that original duration even after the user subscribes, instead of reflecting the "0 = no cooldown at all" benefit they just bought. When `OnSubscriptionChanged` fires with `hasBenefit == true`, `HandleSubscriptionChanged()` scans every tank and clears `cooldownEnd`/`curStarCore` (same reset `CheckCooldown()`/`PassCooldown()` perform on a normal expiry) for any tank whose `cooldownEnd > 0`, then saves once if anything changed. A benefit *lost* mid-cooldown is left alone — the cooldown that's already running keeps its originally-rolled (free-tier) duration; only new cooldowns started after the lapse are affected.

### Background playback & media notification gating (`AllowPlayMusicOnBackground`)

Entering meditation used to unconditionally start background playback (Android foreground service + wake lock; iOS `_musicKeepAliveInBackground`) and show the OS media control panel (Android `Notification.MediaStyle`, iOS lock-screen `MPNowPlayingInfoCenter`/`MPRemoteCommandCenter`). This is now gated behind `SubscriptionService.Current.AllowPlayMusicOnBackground`:

- **Subscriber/premium (`AllowPlayMusicOnBackground == true`)**: unchanged prior behavior — music keeps playing when the app is backgrounded and the OS media control panel is shown.
- **Free (`AllowPlayMusicOnBackground == false`)**: meditation music behaves exactly like home music — it pauses when the app is backgrounded (via the existing `AudioController.HandleHomeBackgroundPause`/`OnNativeBackgroundChange` home-mode paths) and no media notification/lock-screen panel ever appears (native is brought up via `NativeMediaController.InitAudioSessionOnly()` instead of `Init()`, so on Android the foreground service — the only thing capable of posting the notification — is never started).

`AudioController` captures the benefit once per session, in `EnterMeditationMode()`:

```csharp
_meditationBgAllowed = SubscriptionService.Current.AllowPlayMusicOnBackground;
private bool MeditationNativeUIActive => _isMeditationMode && _meditationBgAllowed;
```

`MeditationNativeUIActive` (not the raw `_isMeditationMode` flag) is what every OS-media-UI decision point now branches on: `EnterMeditationMode`, `PlayMusicNative`'s re-init and now-playing branches, `OnApplicationPause` (native resume-sync), `HandleHomeBackgroundPause`/`OnNativeBackgroundChange` (background pause), and `ExitMeditationMode` (which also resets `_meditationBgAllowed = false`). The benefit is snapshotted at session entry (matching how mode/duration limits are captured) rather than reacting live to `OnSubscriptionChanged` mid-session — a benefit change takes effect on the next session. See `docs/audio_native.md` for the native-plugin-level detail.

### Landscape interaction gating (`AllowInteractLandscape`)

`PedestalController.OnMouseDown()` — when the pedestal has an equipped landscape (`decorPosition.childCount > 0`) — looks up `FishHomeBehavior` on the equipped landscape and calls `MoveToHome()` (draws nearby fish to the landscape), in addition to the existing double-tap-to-unequip handling. This interaction is now gated behind `SubscriptionService.Current.AllowInteractLandscape`:

- **Subscriber/premium**: unchanged prior behavior — tapping an equipped landscape calls `MoveToHome()`.
- **Free**: `MoveToHome()` is never called. Equip/unequip (single tap to equip, double tap to unequip) is unaffected — free users can still equip and remove landscapes, they just can't trigger the fish-attracting tap interaction.

```csharp
if (SubscriptionService.Current.AllowInteractLandscape)
{
    var fishHomeBehavior = decorPosition.GetComponentInChildren<FishHomeBehavior>();
    if (fishHomeBehavior) fishHomeBehavior.MoveToHome();
}
```

### Feed gesture gating (`AllowPremiumFeed`)

`FeedButton` (`Script/Fish/FeedButton.cs`) supports three feed gestures: single tap (feed one random fish), double tap (feed all fish), and hold (repeat-feed one random fish every second while held). Double tap and hold are now gated behind `SubscriptionService.Current.AllowPremiumFeed`:

- **Subscriber/premium**: unchanged prior behavior — all three gestures work.
- **Free**: `OnPointerDown` skips starting `DetectHold` entirely, and `OnPointerUp` resolves every tap immediately as a single click (`OnSingleClick()`) instead of accumulating into `RegisterTap()`'s double-tap window. Free users can still feed via a plain single tap; they just never see a hold-repeat or a double-tap-triggers-feed-all response.

```csharp
private static bool HasPremiumFeed => SubscriptionService.Current.AllowPremiumFeed;
```

`isHolding` can never become `true` for a free user since `DetectHold` is never started, so the existing hold-release branch in `OnPointerUp` is unreachable for them — the free-tier check is placed after it only for symmetry with the rest of the method.

`PurchaseManager` (static class) is a thin wrapper around Unity IAP v5 (`UnityIAPServices.StoreController()`) — it only knows about the store (init, purchase, restore, prices, raw store-subscribed query, purchase-token extraction). It has no knowledge of the server or of "premium", aside from gating `Purchase()` on `ServerApiCall.CheckSession()` (see below).

---

## Products

| ID constant | Type | Default price |
|---|---|---|
| `ShopIAPManager.DiamondPack1–4` | Consumable | $1.99 – $19.99 |
| `ShopIAPManager.MeditationPack` | Consumable | $2.99 |
| `ShopIAPManager.MonthlySubsPack` (`sub_monthly`) | Subscription | $9.99/month (placeholder) |
| `ShopIAPManager.YearlySubsPack` (`sub_yearly`) | Subscription | $59.99/year (placeholder) |

`PurchaseManager.GetPrice()` / `GetDiamondPrice()` return the live store price or a hardcoded fallback from `ShopIAPManager` if the store is not yet initialized. The two subscription fallback prices above are placeholders — update `ShopIAPManager.GetPriceFallback` to match whatever price is actually configured in the App Store / Play Console. `GetPriceFallback`'s `MonthlySubsPack`/`YearlySubsPack` cases return the **bare price only** (e.g. `"$1.99"`, no `"/ month"`/`"/ year"` suffix) — the period text is composed separately via the localized `price_per_month`/`price_per_year` templates (see `SubscriptionSceneManager` below and `docs/localization.md`), so it stays translatable instead of being baked into the fallback string.

`MonthlySubsPack` and `YearlySubsPack` replace the old single `WeeklySubsPack` (`sub_weekly`), which has been removed. The two new plans are **interchangeable** — a user can buy either one and gets the exact same benefit; nothing in the app distinguishes "monthly subscriber" from "yearly subscriber" other than price/duration. Anywhere the old code checked "is the one subscription product purchased", it now checks "is *either* of the two products purchased" (see `PurchaseManager.IsStoreSubscribed()` below).

---

## Initialization Flow

```
LoadingSceneManager (app entry point)
  ├─ creates SubscriptionService singleton      – before PurchaseManager.Initialize()
  ├─ PurchaseManager.Initialize(timeout).Forget()   – fire-and-forget, like AdsManager
  │    ├─ UnityPurchaseManagerBuilder.Build()  – creates _manager
  │    ├─ _manager.Initialize(timeout)         – connects to store
  │    └─ if ok: fires PurchaseManager.OnInitialized
  │
  │  (rest of boot: inventory managers, ads, scene preloading, etc. run concurrently)
  │
  └─ await 3s splash delay only  – navigates to HomeScene regardless of IAP init state.
       IAP init used to gate Home behind a UniTask.WhenAll(3s delay, purchase-init-task),
       but on devices with slow/flaky store connectivity that could stretch the splash to
       Initialize()'s own 10s timeout. Home no longer waits: PurchaseManager.Purchase()
       already returns false gracefully until ready, and prices/subscription perks read
       from cached local save data (not live IAP state), so it's safe to let Home open
       immediately and let PurchaseManager.OnInitialized self-correct the UI in the
       background once init actually completes (see SubscriptionSceneManager.RefreshPriceUI).

SubscriptionService.Awake()
  ├─ subscribes PurchaseManager.OnInitialized  → RefreshSubscriptionAsync()
  │    (also fires immediately if PurchaseManager.IsInitialized is already true,
  │     covering the race where Initialize() finished before this singleton existed)
  └─ subscribes EventManager EventKey.UserLogin → RefreshAllAsync()
```

`PurchaseManager.Initialize()` is idempotent once it actually succeeds — a call returns immediately if `IsInitialized` is already true. Until then it's a **retry**, not a no-op: `_manager` (built once) is reused, but `_manager.Initialize(timeout)` is called again each time, which is what lets a shop screen that opens with no internet correct itself once connectivity returns (see `ShopSceneManager` below). A `_initializing` guard prevents overlapping retries if `Initialize()` is called again while a previous attempt is still connecting.

---

## Subscription Reconciliation Flow (`SubscriptionService.RefreshSubscriptionAsync`)

Called once at startup (via `PurchaseManager.OnInitialized`) and again on user login (`RefreshAllAsync`).

`PurchaseManager.IsStoreSubscribed()` (no args) now returns true if the on-device IAP library considers **either** `MonthlySubsPack` or `YearlySubsPack` purchased (`IsStoreSubscribed(ShopIAPManager.MonthlySubsPack) || IsStoreSubscribed(ShopIAPManager.YearlySubsPack)`). An overload `IsStoreSubscribed(string productId)` is also available for checking one specific plan.

### When store reports **active** (`PurchaseManager.IsStoreSubscribed()`)

```
storeSubscribed = true
  └─ ServerApiCall.Instance available?
       ├─ YES → POST /api/iap/subscription_status
       │         ├─ Success + isSubscribed=true  → SetHasActiveSubs(true)
       │         ├─ Success + isSubscribed=false → SetHasActiveSubs(false)
       │         └─ Error / timeout              → SetHasActiveSubs(true)  ← trust store
       └─ NO  → SetHasActiveSubs(true)   ← trust store
```

The server result always wins when reachable. This allows Google Play Webhook revocations to propagate even when the device store cache still shows the subscription as active.

### When store reports **inactive**

```
storeSubscribed = false
  └─ ServerApiCall.Instance available?
       ├─ YES → POST /api/iap/subscription_status
       │         ├─ Success → SetHasActiveSubs(resp.Data.IsSubscribed)
       │         └─ Error   → fall through to cache
       └─ NO  → fall through to cache
  └─ CACHE: SubscriptionSaveData.hasActiveSubs
             → SetHasActiveSubs(cached value)
```

---

## Premium Reconciliation Flow (`SubscriptionService.RefreshPremiumAsync`)

```
await ServerApiCall.Instance.CheckIsPremium()   – POST /api/premium/is_premium
  ├─ HasValue → SetIsPremium(value)
  └─ server unavailable/null/throws → SetIsPremium(SubscriptionSaveData.isPremium)   // cached fallback
```

The fallback is important: `SetIsPremium` is **always** called, even when the server check fails, so
`AdsManager.IsPremium` gets re-synced to the persisted account state rather than left at whatever it
was. Earlier this method no-op'd on failure ("keep local value"), which could leave `AdsManager`
thinking a premium user was *not* ad-free — the banner (and its canvas/popup offset) would then show
with no ad while the rest of the app still showed premium benefits (those read `UserService`/
`SubscriptionService`, which restore `isPremium` from `SubscriptionSaveData`). Mirrors
`RefreshSubscriptionAsync`'s PlayerPrefs fallback.

Called from one place:

- `LoadingSceneManager.LoadTabBarAndNavigateAsync()`, via `SubscriptionService.Instance?.RefreshAllAsync()` (see below) — this path re-runs on **every** login, including an account switch within the same app session, since `LoadTabBarAndNavigateAsync` is re-entered every time (guest continuation, Google/Apple login, or a returning user's cached-credentials boot). This is what keeps `AdsManager` (and every other `SubscriptionService` consumer) correct after logout → login-to-a-different-account.

`HomeSceneManager` used to *also* call `SubscriptionService.RefreshPremiumAsync()` (fire-and-forget) once per app session, the first time Home's `Start()` ran — mirroring React `Home.tsx`'s `useEffect checkPremium()`. That was removed: since `LoadTabBarAndNavigateAsync()` always runs immediately before the first navigation to Home in the same session, the two calls fired back to back and the server saw two `is_premium_v2` requests in a row for the same login with no benefit — `LoadingSceneManager`'s call already covers every login, including the first.

---

## Ads Sync On Login (`AdsManager.RefreshBannerForNewLogin` / `LoadingSceneManager`)

`LoadingSceneManager.LoadTabBarAndNavigateAsync()` — run on every login pass through the Loading
scene (guest, Google, Apple, or a returning user's cached-credentials boot) — does two things back
to back to keep `AdsManager` correct for whichever account just logged in:

```
AdsManager.Instance?.RefreshBannerForNewLogin()        – best-effort sync, from cache, synchronous
SubscriptionService.Instance?.RefreshAllAsync().Forget() – authoritative sync, from server, async
```

`RefreshBannerForNewLogin()` re-reads `RewardedEnable`/`HasSubscription`/`IsPremium` from
`SaveManager` (`ShopAdsSaveData` / `SubscriptionSaveData`) rather than hardcoding `IsPremium` to
`false` — those save categories are wiped by `SaveManager.DeleteAll()` on sign-out and re-populated
by `UserService.SetHasActiveSubs`/`SetIsPremium` as soon as either is known for the current
account, so this always reflects the current account's last-reconciled state, never a stale value
left over from the previous one.

That cached read can still be stale (e.g. the server hasn't confirmed premium for this account
yet), so `RefreshAllAsync()` runs right alongside it — fire-and-forget, so it never blocks
navigation to Home — and its `SetHasActiveSubs`/`SetIsPremium` mutation funnel (below) corrects
`AdsManager` for real via `UpdateSubscription`/`UpdateIsPremium` as soon as the server responds.

Previously `RefreshBannerForNewLogin()` unconditionally reset `IsPremium = false` on every login and
relied entirely on `HomeSceneManager.Start()`'s one-time `CheckPremiumAsync()` (or the
`EventKey.UserLogin` → `SubscriptionService.HandleUserLogin()` listener, if it happened to still be
in flight) to correct it afterward. Since `HomeSceneManager.Start()` only fires once per app
session, an account switch after the first login had no guaranteed path to re-check premium status
at all — `AdsManager.IsPremium` could get stuck at `false` (ads showing) for a premium account, or
at a stale `true` (ads hidden) for a downgraded one, until the next app relaunch.

---

## Mutation Funnel (`SetHasActiveSubs` / `SetIsPremium`)

Every reconciliation and purchase path ends in one of these two **private** methods on `SubscriptionService`. Each:

1. Persists via `UserService.Instance.SetHasActiveSubs(...)` / `SetIsPremium(...)` — writes the corresponding PlayerPrefs key, applies FishTank premium benefits if `IsSubscribed()` becomes true.
2. Updates ad gating via `AdsManager.Instance.UpdateSubscription(...)` / `UpdateIsPremium(...)`.
3. Calls `NotifyIfChanged()` — compares the combined `HasBenefit` value against the last known value and, if it changed, fires `SubscriptionService.OnSubscriptionChanged(bool)`.

This is the only place either flag is written — consumers never need to remember to update both `UserService` and `AdsManager` themselves.

---

## Cheat-Only Session Override (`SubscriptionService.CheatSetBenefitSessionOnly`)

The Admin category of the cheat panel (`CheatManagerApp.cs`, cheat ids `cheat_become_premium` /
`cheat_become_free`) has "Become Premium User" / "Become Free User" buttons (each a one-shot
action, not a toggle) for local testing of premium-gated benefits.

```
Button tap → SubscriptionService.CheatSetBenefitSessionOnly(enabled)
               ├─ _cheatBenefitOverride = enabled                – in-memory only, wins over both real sources
               ├─ AdsManager.UpdateSubscription(enabled)
               ├─ AdsManager.UpdateIsPremium(enabled)
               └─ NotifyIfChanged()                              – fires OnSubscriptionChanged like a real update
```

The override is applied at the **combined** result (`CurrentHasBenefit = _cheatBenefitOverride ??
(HasActiveSubs || IsPremium)`), not at either individual flag. This matters because the two real
sources are OR'd: an earlier version of this cheat only overrode `IsPremium`, so a device with a
genuinely active IAP subscription (`HasActiveSubs == true`) still evaluated as premium after
tapping "Become Free User" — the real purchase flag won the OR. Overriding the OR's result instead
means the cheat always wins regardless of what either underlying source says, and neither
`UserService`'s persisted flags nor `SubscriptionSaveData` are ever touched — the fake value only
lives in `SubscriptionService`'s in-memory `_cheatBenefitOverride` field for the current app
session. `CheatClearBenefitOverride()` sets it back to `null` (real OR resumes) and resyncs
`AdsManager` from the real `HasActiveSubs`/`IsPremium` values; it's called by
`CheatManagerApp.ResetAllCheatState()` (fired on `OnUserKicked`) so the override can't leak across
an account switch within the same session. On the next app launch the override doesn't exist at
all, so the real persisted/server value is used as normal.

---

## Post-Purchase Verification Flow

After a successful `ShopManager.BuySubscriptionAsync(productId)` (`productId` is whichever of `MonthlySubsPack` / `YearlySubsPack` the user tapped):

```
ShopManager.BuySubscriptionAsync
  ├─ PurchaseManager.Purchase(productId)          – runs the store purchase
  └─ on success → SubscriptionService.HandleSubscriptionPurchased(productId)
       ├─ SetHasActiveSubs(true)                  – applied immediately, synchronously
       └─ _ = VerifyPurchaseAsync(productId)       – fire-and-forget
            ├─ PurchaseManager.GetPurchaseToken(productId)
            │    ├─ Android → GetGooglePurchaseToken()       – scans confirmed orders or product receipt
            │    └─ iOS     → GetIosOriginalTransactionId()  – scans confirmed orders' Apple order info
            └─ ServerApiCall.VerifySubscription(token, productId)
                 └─ POST /api/iap/verify_subscription   (body includes platform: "android" | "ios")
```

This registers the purchase token (Android: Google Play purchase token, iOS: Apple original transaction ID, sent in the same `purchase_token` field) with the backend so store webhooks can update subscription status going forward. It runs after the entitlement is already applied locally, so a slow/failed verify never blocks the UI.

### Verification retry (`VerifyPurchaseAsync` pending queue)

Success is defined strictly as `resp.Success == true` from `ServerApiCall.VerifySubscription`. Any other outcome — no `ServerApiCall.Instance`, no purchase token yet, the call throwing, or `resp.Success == false` — is treated as "not verified yet", not a permanent failure:

```
VerifyPurchaseAsync(productId)
  ├─ resp.Success == true  → ClearPendingVerify(productId), done
  └─ anything else         → SavePendingVerify(productId)
                                └─ SubscriptionSaveData.pendingVerifyProductId = productId (persisted)
```

The pending product ID is retried from two places, both of which just call `VerifyPurchaseAsync(pendingProductId)` again (which re-fetches a fresh purchase token via `PurchaseManager.GetPurchaseToken` rather than reusing a cached one):

- **Every minute, but only while something is actually pending** — `SubscriptionService.PendingVerifyRetryLoopAsync()`. Unlike a perpetual loop, this is started on demand by `StartPendingVerifyLoopIfNeeded()` (guarded by `_pendingVerifyLoopRunning` so a second one is never started on top of a running loop) and stops itself the moment there's nothing left to retry:
  - Started from `InitAsync()` (checks once at boot: if `pendingVerifyProductId` is already set from a previous session, start the loop; otherwise don't start anything) and from `SavePendingVerify()` (called every time a verify attempt fails, whether that's a fresh purchase or a retry) — so the loop always turns on exactly when a product first becomes pending.
  - Each tick waits a minute, then re-reads `pendingVerifyProductId`; if it's empty the loop breaks (nothing to do — covers the case where verification succeeded via some other path, e.g. the app-open retry below). Otherwise it calls `VerifyPurchaseAsync`, then immediately re-checks `pendingVerifyProductId` again and breaks right away if that succeeded — the loop doesn't wait for a further idle tick after success. There is never an idle loop ticking once a minute with nothing to verify.
- **On next app open** — `HandlePurchaseManagerInitialized()` (the same `PurchaseManager.OnInitialized` hook that drives `RefreshSubscriptionAsync()`) also calls `RetryPendingVerifyAsync()`, and `InitAsync()` does the same immediately if `PurchaseManager.IsInitialized` is already `true` when the singleton is constructed (covers the same boot race `RefreshSubscriptionAsync()` covers). Retrying here rather than at the very start of `InitAsync()` matters because `GetPurchaseToken` needs the store controller, which isn't ready until `PurchaseManager` finishes initializing. If this app-open retry fails again, `VerifyPurchaseAsync` re-saves the pending product via `SavePendingVerify()`, which is what actually starts the minute-loop for this path (rather than `RetryPendingVerifyAsync` itself).

Only one product ID is tracked at a time — a second purchase's `VerifyPurchaseAsync` call simply overwrites `pendingVerifyProductId` if the first one is still unresolved. `ClearPendingVerify` guards on the product ID matching before clearing, so a stale success response for an old pending entry can't wipe out a newer one.

---

## Session Check Before Purchase (`PurchaseManager.Purchase`)

Before handing off to the store (`_manager.Purchase(productId)`), `PurchaseManager.Purchase` gates on a session check when `ServerApiCall.Instance` exists:

```
ServerApiCall.Instance.CheckSession()   – POST /api/check_session
  ├─ 401                    → Kick() fires, Purchase() returns false  (blocked)
  └─ anything else / error  → treated as OK, Purchase() proceeds      (allowed)
```

This mirrors `CheckSession`'s own contract (see `Script/Shared/ServerApiCall.cs`): a session is only ever rejected on an explicit 401 from the server. Success responses, non-401 errors, timeouts, and no-internet are all treated as "still logged in" so users aren't blocked from buying due to transient network issues — only an explicitly revoked/invalid session blocks the purchase.

---

## Editor Auto-Success (`PurchaseManager.Purchase`)

Under `UNITY_EDITOR`, `Purchase(productId)` short-circuits at the very top and returns `true`
immediately — it never touches `_manager`, the session check, or the store. This lets the whole
shop/subscription/meditation-pack purchase flow be exercised in-editor without a real IAP setup.
`GetPurchaseToken` already returns `null` in the editor, so `SubscriptionService.VerifyPurchaseAsync`
still runs but simply has no token to send to the server — entitlement is still granted locally via
`SetHasActiveSubs(true)` / `AddTokens` / item creation, same as a real purchase.

---

## Already-Owned / Stuck Purchase Handling (`PurchaseControllerV5`)

On iOS, tapping "Buy" for a subscription the user already owns shows Apple's native "You're already
subscribed" alert. Unity IAP never raises `OnPurchasePending`/`OnPurchaseFailed` for this case, so a
naive `await` on the purchase task would hang forever and the shop's loading overlay would never
hide.

`PurchaseControllerV5.Purchase()` handles this in two layers:

1. **Pre-check** — before calling `PurchaseProduct`, if the product is a subscription and its
   cached entitlement (`_entitlementResults`, populated via `CheckEntitlement` during init/restore)
   is already `true`, the purchase is skipped entirely and a success result with `AlreadyOwned = true`
   is returned immediately.
2. **Timeout + re-check** — the `await _purchaseTask.Task` is bounded by `PurchaseTimeoutSeconds`
   (60s). If it times out (e.g. entitlement cache wasn't warm yet and the native alert silently
   dropped the flow), it performs one fresh `CheckEntitlement` round-trip
   (`EntitlementRecheckTimeoutSeconds`, 5s). If that comes back entitled, it returns the same
   `AlreadyOwned` success result; otherwise it returns `PurchaseResult.Fail`. Either way
   `_purchaseTask` is reset to `null` so the next purchase attempt isn't blocked by "Purchasing
   service is busy".

`UnityIapManagerV5.Purchase` skips `TrackBuyInApp` analytics when `result.AlreadyOwned` is `true`
(no real transaction occurred), but still returns `IsSuccess = true` so
`ShopManager.BuySubscriptionAsync` hides the loading panel, shows "Purchase successfully!", and
calls `SubscriptionService.HandleSubscriptionPurchased` (useful if the server's record was stale).

---

## Server API

Both endpoints require authentication headers (`x-device`, `x-timestamp`, `x-signature` computed from `guestName` + `clientSecret`). `MakeSureAuthenticate<T>()` in `ServerApiCall` ensures credentials exist before any call.

| Method | Endpoint | When called |
|---|---|---|
| `CheckSubscriptionStatus()` | `POST /api/iap/subscription_status` | Every subscription reconciliation. Body now includes `product_ids: ["sub_monthly", "sub_yearly"]` (both plans) alongside `platform`, so the server knows which of the user's plans to check. |
| `VerifySubscription(token, id)` | `POST /api/iap/verify_subscription` | After purchase. `token` is the Google Play purchase token on Android, or the Apple original transaction ID on iOS — both sent in the `purchase_token` field, with `platform` indicating which. `subscription_id` is whichever single plan (`sub_monthly` or `sub_yearly`) was just bought. |
| `CheckIsPremium()` | `POST /api/premium/is_premium` | Every premium reconciliation (`LoadingSceneManager`, every login) |

**Subscription response type:** `ApiResponse<SubscriptionStatusResult>`

```csharp
class SubscriptionStatusResult {
    bool   IsSubscribed     // "isSubscribed"     — true if EITHER plan (monthly or yearly) is active
    string Status           // "status"
    string ExpiryTime       // "expiry_time"
    string ActiveProductId  // "active_product_id" — "sub_monthly" / "sub_yearly" / null if none
}
```

`resp.Success` is false on HTTP errors, network failures, or auth failures. Treat any non-success as "server unreachable" for reconciliation purposes.

See `docs/subscription_server_migration.md` for the backend changes required to support the two-plan model end to end (schema, webhook handling, both endpoints' request/response contracts).

---

## Data Persistence

| Key | Storage | Type | Meaning |
|---|---|---|---|
| `SubscriptionSaveData.hasActiveSubs` | SaveManager (category `Subscription`) | bool | Last reconciled IAP subscription state |
| `SubscriptionSaveData.isPremium` | SaveManager (category `Subscription`) | bool | Last reconciled server premium flag |
| `SubscriptionSaveData.pendingVerifyProductId` | SaveManager (category `Subscription`) | string | Product ID of a purchase whose `VerifySubscription` call hasn't returned `Success == true` yet; null/empty = nothing pending. See [Verification retry](#verification-retry-verifypurchaseasync-pending-queue) |
| `UserService.GetHasActiveSubs()` / `GetIsPremium()` | In-memory | bool | Runtime mirrors of the two saved fields |

`SubscriptionService.HasActiveSubs` / `IsPremium` (instance) and the static `HasBenefit()` read through `UserService` — they never re-query the store or server directly. Call `RefreshSubscriptionAsync()` / `RefreshPremiumAsync()` / `RefreshAllAsync()` to get a fresh reconciled value.

---

## Consumers

| Consumer | What it does |
|---|---|
| `SubscriptionSceneManager` | Attached to the `SubscriptionScene` child GameObject inside `Resources/Prefabs/Popups/SubscriptionPopup.prefab`, registered in `PopupManager` under the `PopupManager.Subscription` (`"SubscriptionPopup"`) name. Reached via `PopupManager.Instance.ShowSubscription()`, called from `ButtonHandler`'s `NavigateToSubscriptionScene` action, `ModeButton`/`PopupChooseMode`'s locked-mode taps, `ShopSceneManager`'s subscribe button, and `ButtonHandler`'s `NavigateToWalkingScene` gate — replacing the old `GameNavigationService.LoadScene("SubscriptionScene")` navigation to the standalone `SubscriptionScene.prefab` (no longer registered in `ScenePrefabNavigator`), and the older `PopupSubscription` popup trigger before that. Its back button calls `PopupManager.Instance.HideSubscription()`. Exposes two public purchase entry points, `BuySubscriptionMonthly(GameObject buyPanel)` and `BuySubscriptionYearly(GameObject buyPanel)`, both wired to the **same single shared panel** (`BuyUI` — the parent of the `BuyMonth`/`BuyYear` buttons) bound as a static Inspector argument on each button's `OnClick()`; that panel is set inactive as soon as either plan is purchased successfully. `BuySubscription(productId)` (private, `async UniTask`) drives the purchase itself: it calls `PopupManager.Instance.ShowLoading(true)` before awaiting `ShopManager.Instance.BuySubscriptionAsync(productId)`, wraps the await in try/catch/finally, always calls `PopupManager.Instance.ShowLoading(false)` in the `finally` block, shows `PopupManager.Instance.ShowNotification("notification", "Purchase successfully!")` on success and `ShowNotification("error", "Purchase failed\nPlease try again")` on a `false` result or a caught exception. This is on top of (not a replacement for) `ShopManager.BuySubscriptionAsync`'s own `OnLoadingChanged`/`OnNotification` events, which only reach a listener when `ShopSceneManager` happens to be enabled — `SubscriptionSceneManager` can't rely on that since it's a separate scene, so it drives `PopupManager` directly instead. Separately, `buyPanel`/`subscribedText` inspector fields are kept in sync on `OnEnable` and on every `SubscriptionService.OnSubscriptionChanged`: `buyPanel` is shown only while `SubscriptionService.HasBenefit()` is false, `subscribedText` only while it's true. `monthlyPriceText`/`yearlyPriceText` (Inspector-assigned `TMP_Text`) are refreshed independently of purchase/benefit state — via `RefreshPriceUI()`, set from `PurchaseManager.GetPrice(ShopIAPManager.MonthlySubsPack)` / `GetPrice(ShopIAPManager.YearlySubsPack)`, routed through each text's sibling `LocalizedText` (`_monthlyPriceLocalized`/`_yearlyPriceLocalized`, cached in `Awake`) via `SetText("price_per_month", price)` / `SetText("price_per_year", price)` — the `en.json`/`vi.json` templates (`"{0} / month"` / `"{0} / year"`) supply the translatable period suffix around the raw price. `RefreshPriceUI()` runs on every `OnEnable` and again whenever `PurchaseManager.OnInitialized` fires, so a fallback price shown before the store connection finishes gets corrected to the real store price as soon as it's available, regardless of whether the user already owns a plan. `layoutRect` (Inspector-assigned `RectTransform`) has its `sizeDelta.y` set to `4900` while the user has no benefit, or `4780` once `SubscriptionService.HasBenefit()` is true — kept in sync alongside `buyPanel`/`subscribedText` in `RefreshBenefitUI()`. Every time the scene is enabled, `ResetLayoutPosition()` (called from `OnEnable`) also checks `layoutRect.anchoredPosition.y`: if it's over `1200`, it's reset to `0`; otherwise it's left as-is. Also exposes `OpenTermsOfUse()` / `OpenPolicy()`, wired to their respective link buttons, which call `Application.OpenURL` on `AppSecrets.TermsOfUseUrl` / `AppSecrets.PrivacyPolicyUrl` (same URLs as `SettingSceneManager.OnTerms()`/`OnPrivacy()`). |
| `PopupSubscription` | Subscribe VIP modal (legacy, single button). Reads `SubscriptionService.HasBenefit()` on enable; subscribes to `OnSubscriptionChanged` to flip the Subscribe/Subscribed UI live. Purchases `ShopIAPManager.MonthlySubsPack` via `ShopManager.BuySubscriptionAsync`. Still registered in `PopupManager` but no longer the default entry point from `ButtonHandler` (superseded by `SubscriptionSceneManager`, which offers both plans). |
| `ShopSceneManager` | `subscriptionItem` (Inspector-assigned `GameObject` for the subscribe-item row) is shown only while `SubscriptionService.HasBenefit()` is false — hidden for a user who already has the benefit, since there's nothing left to sell them. `RefreshSubscriptionItem()` runs once in `Start()` and again on every `SubscriptionService.OnSubscriptionChanged` (subscribed/unsubscribed alongside the existing `ShopManager` events in `Start()`/`OnDestroy()`). Diamond-pack and meditation-pack prices are re-queried via `RefreshPricesAsync()` (awaits `PurchaseManager.Initialize()` if not yet initialized, then re-runs `InitializeMeditationRow()`/`InitializeDiamondPackCells()`) on every `OnEnable` — not just once in `Start()` — since the shop prefab is only `Start()`-ed the first time and later opens just `SetActive(true)` it again (`ScenePrefabNavigator`). This is what lets prices recover from a permanent `"--"` if the store wasn't reachable when the app booted: each shop re-open retries the store connection instead of relying on the one boot-time attempt. `OnEnable` skips itself on the very first activation (`_diamondCells == null`) since `Start()` (same frame) already triggers the initial fetch and the grid/cell lists aren't built yet. |
| `AdsManager` | `IsAdFree = HasSubscription \|\| IsPremium`, updated imperatively by `SubscriptionService`'s mutation funnel (`UpdateSubscription` / `UpdateIsPremium`). Gates interstitials and the banner. `RefreshBannerForNewLogin()` (called by `LoadingSceneManager` on every login) re-reads both flags from `SaveManager` for a synchronous best-effort sync — see [Ads Sync On Login](#ads-sync-on-login-adsmanagerrefreshbannerfornewlogin--loadingscenemanager). |
| `UserService` | Persists both flags; `ApplyPremiumBenefits()` sets FishTank star-core/cooldown multipliers (from `SubscriptionBenefitConfig`) when either flag makes `IsSubscribed()` true. |
| `LoadingSceneManager` | `LoadTabBarAndNavigateAsync()` calls `AdsManager.RefreshBannerForNewLogin()` then `SubscriptionService.RefreshAllAsync()` (fire-and-forget) on **every** login — the guaranteed-to-rerun path that keeps subscription/premium (and therefore `AdsManager`) correct after an account switch. |
| `ShopManager` | Runs the IAP purchase (`PurchaseManager.Purchase`) then hands off to `SubscriptionService.HandleSubscriptionPurchased` to apply + verify. |
| `RewardPopupController` | `ReceiveStarCore()` multiplies the star core reward by `SubscriptionService.Current.StarCoreRewardMultiplier` (+30% for subscribers/premium), then credits the full amount via `IncreaseStarCore` (mainBackground tank first, then by descending capacity). |
| `FishTankManager` | `IncreaseStarCore()` multiplies a full tank's cooldown duration by `SubscriptionService.Current.CooldownMultiplier` (0x = no cooldown for subscribers/premium, 1x = normal otherwise). `ActiveFishTank()` caps the active tank count at `SubscriptionService.Current.MaxActiveFishTanks` (1 free / 10 subscriber); `DeactivateFishTank()` lets a subscriber turn off any active non-background tank (background stays active). `EnforceActiveTankLimit()` trims a lapsed subscriber back down to their allowed count — driven both immediately by `SubscriptionService.OnSubscriptionChanged` (subscribed via `BindSubscriptionChanges()`, wired from `LoadingSceneManager` since this manager is created before `SubscriptionService`) and lazily from `GetFishTanks()`/`GetActiveFishTanks()`. |
| `ModeButton` | Locks (not interactable + shows `lockIcon`) any of the 8 meditation mode buttons in PopupChooseMode not covered by `SubscriptionService.Current.IsModeAllowed()` for the current user. |
| `PopupChooseMode` | `RestoreFromManager()` applies `SubscriptionService.Current.DefaultMode` when the saved mode isn't allowed for the current user's tier. |
| `MeditationManager` | `GetAvailableSongs()` (used by `GetAllMusicList`, `GetTracksForCurrentMode`, `GetCurrentSong`) restricts the track list to built-in songs only unless `SubscriptionService.Current.CanUseDownloadMusic` is true. |
| `AudioController` | Subscribes to `SubscriptionService.OnSubscriptionChanged` (`OnSubscriptionBenefitChanged`) and calls `RefreshSongList()` so a lapsed subscription immediately drops any downloaded track from `_songList`/`currentSong`. Separately, `EnterMeditationMode()` snapshots `SubscriptionService.Current.AllowPlayMusicOnBackground` into `_meditationBgAllowed` for the session: only with the benefit does meditation music keep playing in the background and show the OS media control panel — a free user's meditation music pauses on background and shows no notification, same as home. See [Background playback & media notification gating](#background-playback--media-notification-gating-allowplaymusiconbackground) above and `docs/audio_native.md`. |
| `PedestalController` | `OnMouseDown()` only calls `FishHomeBehavior.MoveToHome()` on an equipped landscape if `SubscriptionService.Current.AllowInteractLandscape` is true; free users can still equip/unequip. See [Landscape interaction gating](#landscape-interaction-gating-allowinteractlandscape) above. |
| `FeedButton` | Gates double-tap (feed all) and hold (repeat feed) behind `SubscriptionService.Current.AllowPremiumFeed`; free users get single-tap feed only. See [Feed gesture gating](#feed-gesture-gating-allowpremiumfeed) above. |

> Note (pre-existing, not addressed by the `SubscriptionService` refactor): `FishTankManager.SetStarCoreMultiplier`/`SetCooldownMultiplier` (the *cached instance fields* `StarCoreMultiplier`/`CooldownMultiplier`, written by `UserService.ApplyPremiumBenefits`) still have no live reader in the active Unity code — only the legacy Cocos code reads them. Both real benefits (star core reward bonus and cooldown removal) are applied independently via `SubscriptionService.Current.StarCoreRewardMultiplier` / `SubscriptionService.Current.CooldownMultiplier`, not through those cached `FishTankManager` fields.

---

## Key Classes

| Class | File | Role |
|---|---|---|
| `SubscriptionService` | `Script/Shop/SubscriptionService.cs` | Owns subscription+premium reconciliation logic, verification, and the unified static `HasBenefit()`/`OnSubscriptionChanged` API, plus `Current` (hands out a resolved `SubscriptionBenefits`) |
| `SubscriptionBenefits` | `Script/Shop/SubscriptionService.cs` | Readonly struct resolving `SubscriptionBenefitConfig`'s raw values against one `hasBenefit` flag (`StarCoreRewardMultiplier`, `CooldownMultiplier`, `IsModeAllowed`, `DefaultMode`, `CanUseDownloadMusic`, `AllowPlayMusicOnBackground`, `AllowInteractLandscape`, `AllowPremiumFeed`, ...). Get an instance via `SubscriptionService.Current` — add new benefits here, nowhere else |
| `SubscriptionBenefitConfig` | `Script/Shop/SubscriptionService.cs` | Raw benefit values only, no entitlement logic (star core multiplier, cooldown multiplier, ...) — add new benefit constants here |
| `MeditationManager` | `Script/Managers/MeditationManager.cs` | Owns `listSong` (built-in) / `_downloadedSongs`; `GetAvailableSongs()` gates the merge behind `SubscriptionService.Current.CanUseDownloadMusic` |
| `AudioController` | `Script/Audio/AudioController.cs` | Playback; `RefreshSongList()` rebuilds `_songList` from `GetTracksForCurrentMode()` and reacts to `SubscriptionService.OnSubscriptionChanged` |
| `PedestalController` | `Script/UI/PedestalController.cs` | Gates `FishHomeBehavior.MoveToHome()` behind `SubscriptionService.Current.AllowInteractLandscape` |
| `FeedButton` | `Script/Fish/FeedButton.cs` | Gates double-tap/hold feed gestures behind `SubscriptionService.Current.AllowPremiumFeed` |
| `PurchaseManager` | `Script/Shop/PurchaseManager.cs` | Raw IAP wrapper: init, purchase, restore, prices, `IsStoreSubscribed()`, `GetPurchaseToken()` |
| `ShopIAPManager` | `Script/Shop/ShopIAPManager.cs` | Product ID constants, price fallbacks |
| `ServerApiCall` | `Script/Shared/ServerApiCall.cs` | `CheckSubscriptionStatus`, `VerifySubscription`, `CheckIsPremium` |
| `PopupSubscription` | `Script/Shop/PopupSubscription.cs` | Subscription VIP modal; listens to `SubscriptionService.OnSubscriptionChanged` |
| `SubscriptionSceneManager` | `Script/Shop/SubscriptionSceneManager.cs` | UI logic for the `SubscriptionScene` child inside `SubscriptionPopup.prefab`, shown via `PopupManager.ShowSubscription()`; wires the back button to `PopupManager.HideSubscription()` |
| `SaveManager` | `Script/Shared/SaveManager.cs` | Typed save gateway; see `SubscriptionSaveData` (`docs/save_system.md`) |
| `UserService` | `Script/Shared/UserService.cs` | In-memory + persisted user state; `SetHasActiveSubs()`, `SetIsPremium()`, `IsSubscribed()` |

---

## Play Billing `ProxyBillingActivity` NPE (Android)

Crashlytics signature:

```
com.android.billingclient.api.ProxyBillingActivity.onCreate
java.lang.NullPointerException - Attempt to invoke virtual method
'android.content.IntentSender android.app.PendingIntent.getIntentSender()'
on a null object reference
```

**Where the billing dependency comes from.** The app uses Unity IAP (`com.unity.purchasing`
5.3.0), which injects `com.android.billingclient:billing:8.3.0` directly into the generated
`unityLibrary/build.gradle` via its own `IAPAndroidDependencies.cs` resolver at build time — not
through EDM4U/`Assets/Plugins/Android/mainTemplate.gradle`, which has no billing entry at all.
8.3.0 is the newest release on Google Maven, so there is no library upgrade that avoids this.

**Exact trigger condition (verified against the 8.3.0 bytecode).** `ProxyBillingActivity.onCreate`,
when `savedInstanceState == null`, picks a `PendingIntent` off the launch `Intent`:

```java
PendingIntent pi;
if (getIntent().hasExtra("BUY_INTENT"))                pi = getParcelableExtra("BUY_INTENT");
else if (getIntent().hasExtra("IN_APP_MESSAGE_INTENT")) pi = getParcelableExtra("IN_APP_MESSAGE_INTENT");
else                                                    pi = null;   // falls through, does not finish()

startIntentSenderForResult(pi.getIntentSender(), activityCode, new Intent(), 0, 0, 0); // NPE when pi == null
```

The `else` branch assigns `null` and falls through into the same call instead of finishing the
activity; the surrounding try/catch only covers `IntentSender.SendIntentException`, so the NPE
escapes and kills the process. This is a real bug in Google's library — the open question is what
actually delivers an Intent with neither extra and a null `savedInstanceState` in practice, since
that determines whether a fix is even possible.

**Two candidate causes — this signature has more than one:**

1. **Widely reported as a benign artifact of automated testing, not a real user path.** This exact
   stack trace is reported across a large number of unrelated apps/IAP stacks (RevenueCat, Cordova,
   Flutter, KMP, raw Billing Library — see the GitHub issues cross-referenced below). A RevenueCat
   engineer tracked it across many of them and found: crashes clustering on device/OS combinations
   that are physically impossible for real hardware (e.g. a Nexus 5X reporting Android 13 — that
   device topped out at 8.1, a signature of an emulator/device-farm build), timing correlated with
   Play Console app-review/pre-launch-report submissions, and in at least one case confirmed no
   in-app navigation or purchase event preceded the crash at all. The working theory is Google's
   automated review/pre-launch tooling starts every manifest-declared Activity directly (bypassing
   `BillingClient` entirely, and `exported="false"` if the tooling runs with elevated/system
   privileges or on a modified test image) — which is exactly the "no BUY_INTENT extra, no saved
   state" shape that trips the bug. RevenueCat's official conclusion: no code or manifest fix
   addresses this; recommendation is to silence it in the crash tool since there's no evidence real
   users are affected. See https://www.revenuecat.com/docs/known-store-issues/play-billing-library/proxy-billing-activity-crash
   and https://github.com/RevenueCat/purchases-android/issues/2025.

   *Caveat:* Play's pre-launch report also runs on **real physical device-farm hardware**, not only
   emulators — so seeing real, recognizable device models in your own Crashlytics data does not by
   itself rule this out. Timing vs. Play Console submissions and whether a purchase-analytics event
   (`TrackBuyInApp` / `LogPurchase`, see `docs/analytics_events.md`) precedes the crashed session are
   better discriminators than device model alone.

2. **A genuine in-app scenario this project can actually cause:** the user backgrounds the app
   mid-purchase, Android kills the process, and they return via the launcher icon while
   `ProxyBillingActivity` is still sitting in the task from the interrupted purchase. Whether
   Android's task-restore path actually reproduces the same null-extras condition here is unproven
   (unlike cause 1, no cross-project evidence points to this specifically) — but it is a real,
   reachable state in this app's control, unlike cause 1.

**Fix applied — `Assets/Plugins/Android/AndroidManifest.xml`:** both `ProxyBillingActivity` and
`ProxyBillingActivityV2` (same `hasExtra`-guarded, unchecked-dereference shape) are re-declared with
`android:finishOnTaskLaunch="true"` (`tools:node="merge"`, keeping the AAR's own `theme` /
`configChanges` / `exported`). This only ever discards a stale instance when the task is
re-launched from the launcher — it addresses cause 2 above. **It does not address cause 1** (an
externally-started Activity crashes on its first and only `onCreate`, before any later relaunch
event could apply) — if that's what's actually in Crashlytics, this change will not reduce the
occurrence count, and the residual should be muted in the crash tool rather than chased further.
The change is kept anyway because it's free: it never touches a real purchase in progress, and it
does close a real (if unproven) gap.

**Do not use `noHistory` here** (unlike the AppLovin entries in the same manifest) and do not
"upgrade" these entries to it. `ProxyBillingActivity` launches Play's purchase sheet with
`startIntentSenderForResult` and must stay alive underneath it to receive the result; `noHistory`
finishes it the moment the sheet covers it, and its `onDestroy` immediately broadcasts
`RESPONSE_CODE = USER_CANCELED` ("Billing dialog closed.") — every purchase would report as
cancelled.

**Trade-off.** If the user backgrounds the app mid-purchase and the process is killed before they
return via the launcher icon, the purchase flow reports cancelled rather than resuming. No purchase
is lost: Unity IAP re-queries owned purchases on the next `PurchaseManager.Initialize()`, and the
pending-verify queue (see [Verification retry](#verification-retry-verifypurchaseasync-pending-queue))
already covers a late server-side verification if the charge actually went through.

**Before spending more time on this signature:** check Crashlytics for occurrence count, device/OS
plausibility, timing vs. Play Console submissions, and whether a purchase-analytics event precedes
the crashed session. If it fits cause 1, mute it — there is no further fix to chase.

**Do not test this with `adb shell am force-stop`** — it also clears the package's task records
from Recents, so there is no stale activity left to restore and cause 2 cannot reproduce either
way. Use a task-preserving kill (`adb shell am stop-app` on Android 14+, or `am kill` once no
foreground service like `MusicForegroundService`/`StepCounterService` is keeping the process
perceptible) instead, or just inspect `adb shell dumpsys activity activities` for the
`ProxyBillingActivity` record before/after a launcher relaunch.
