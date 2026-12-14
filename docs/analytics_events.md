# Analytics Events

How gameplay events reach Firebase, where each one is fired, and the rules for adding new ones.

Related: `docs/analytics_user_properties.md` (user properties), `docs/tutorial_analytics.md` (the
per-tap tutorial funnel).

---

## The pipeline

```
call site  →  AnalyticsManager.Instance.LogEvent(AnalyticEvent.X, params)
           →  IGameAnalytics impl  (EditorAnalytics in-editor / MobileGameAnalytics on device)
           →  AnalyticEvent.ToEventName()   ← enum → wire name, "t_" + snake_case
           →  MergeParams()                 ← injects `device` into every event
           →  Firebase
```

Key files:

| File | Role |
|---|---|
| `Shared/Analytics/AppEvent.cs` | The `AnalyticEvent` enum **and** its `ToEventName()` wire-name mapping |
| `Shared/AnalyticsManager.cs` | Public API: `LogEvent` / `LogScreen` / `LogPurchase` / `SetUserProperty` |
| `Shared/Analytics/MobileGameAnalytics.cs` | Device impl; `MergeParams` adds `device` to every event; dispatches to Firebase Analytics and AppsFlyer |
| `Shared/Analytics/EditorAnalytics.cs` | Editor impl — logs to console only |
| `Shared/Analytics/AppSessionAnalytics.cs` | Fires `t_app_closed`; auto-bootstrapped from `AnalyticsManager.InitAsync` |
| `Shared/Analytics/TutorialStepAnalytics.cs` | Fires `t_tutorial_legacy_step` on every onboarding tap |
| `Assets/_Project/Test/analytics_events.csv` | **Source of truth** — every event, every param, meaning in Vietnamese |

`AnalyticsManager.LogEvent` logs the event name + params to the console *before* dispatch, so you
can verify a code path reached analytics even when the underlying impl isn't ready yet.

On device, `MobileGameAnalytics` waits for `FirebaseBootstrap.EnsureInitializedAsync()` to resolve.
Rather than dropping calls made before that, `LogEvent` / `LogScreen` queue them (`_pendingEvents` /
`_pendingScreens`) and replay them once init succeeds, same pattern as `SetUserProperty`'s
`_pendingUserProperties`.

---

## ⚠️ The `ToEventName()` fallback

`ToEventName()` prepends `t_` to every wire name — `AnalyticEvent.AppOpen` ships as `t_app_open`,
not `app_open`. This only applies to events routed through `AnalyticEvent.ToEventName()`; the
Firebase-reserved `purchase` (`LogPurchase`) and `screen_view` (`LogScreen`) names are unaffected.
The per-enum mapping itself lives in a private `GetBaseEventName()` switch; `ToEventName()` is a
thin `"t_" + GetBaseEventName(...)` wrapper around it, so adding a new enum member still means
adding one `=> "snake_case"` line to `GetBaseEventName()` — the `t_` prefix is applied
automatically, don't bake it into the case string.

`GetBaseEventName()` ends with:

```csharp
_ => analyticsAnalyticEvent.ToString().ToLowerInvariant(),
```

An enum with no explicit mapping still ships — silently, under a mangled name (and still gets the
`t_` prefix). `BuyBoxFishTank` shipped as `buyboxfishtank` (i.e. `t_buyboxfishtank`) for exactly
this reason. **Always add the explicit `=> "snake_case"` line when you add an enum member.**

---

## Funnels worth knowing

**Session:** `t_app_open` → `screen`* → `t_app_closed`.
`t_app_closed` reports `duration`, `screens_visited`, `meditated`, `meditate_count` and fires once per
app launch, from `OnApplicationQuit` only — backgrounding the app (home button, app switcher) does
not end the session or fire the event.

**Onboarding:** `t_tutorial_legacy_step` (per tap) → `t_tutorial_complete` (once). `t_tutorial_complete` carries
`completed:false` when the user was fast-forwarded (dev skip, cheat, or old-account force-login)
rather than tapping through. It fires from the `UserService.TutorialMainState` setter on the
non-Done → Done transition only; `ApplyServerTutorialData` writes the backing field directly and so
never triggers it.

Every per-step onboarding event — `tutorial_legacy_step` (all
`TutorialStepAnalytics` fires, free + premium, plus the `FishBoidManager` JustWatch taps) — stamps `ftue_version` as
its first field (e.g. `ftue_v3`). The value comes from `AppConfig.FtueVersion` (AppConfig.json's
`"FtueVersion"`), so bumping onboarding to `ftue_v4` later is a config change, not a code change, and
funnels can be split by version.

**New ftue_v3 flow (shares `t_tutorial_legacy_step`):** the current `NewTutorialManager`-driven
onboarding fires the **same** `t_tutorial_legacy_step` event via
`FtueV3StepAnalytics.TrackInteraction(FtueV3SubState, step_name, extra)` (see
`Shared/Analytics/FtueV3Tutorial.cs`) — there is no separate `tutorial_step` event. `step_index` =
`(int)FtueV3SubState` (0–30); `step_name` is the `FtueV3SubState` enum name for a step-advance or an
`FtueV3Interaction` literal for a non-advance button. A **new step enum is added per ftue version**
(`FtueV3SubState` → future `FtueV4SubState`) while the wire event stays `tutorial_legacy_step`.
⚠ The ftue_v3 indices (0–30) and the legacy `TutorialSubState`/`TutorialV2SubState` indices share this
one event, so filter by source/`step_name` before mapping `step_index`→step. Wired so far: index 1
(`ToPremiumMediate`) and index 8 (`ToFinishMeditate`) — the meditation-session taps
(`MeditateJustWatch`/`ChooseModePause`/`Resume`/`Calm`/`Focus`/`Sleep`/`End`/`EndSessionCancel`/`EndSessionEnd`/`ChooseModeMinutePicker`),
fired via `FtueV3StepAnalytics.TrackMeditationSessionInteraction` which **branches on
`GamePlayIsTutorialV2`** (logs the ftue_v3 index and skips the legacy substate read in the premium
session, else falls through to the legacy substate); `FishBoidManager` splits `MeditateJustWatch` into index 1
(Module A) vs index 8 (Module BCD) by `NewTutorialManager.CurrentModule`. Indices 3–7 and 9
(`HomePanel`/`ToPlay`/`MeditatePanel`/`ToMeditate`/`ToWaitFinish`/`RewardPanel`) are the step-advances
of `TutorialPlaySessionPopup` (Module BCD), fired from `TrackFtueStep()` which maps the popup's
`CurrentStepIndex` → `FtueV3SubState` and sets `UserService.FtueV3SubState` as each panel shows (the
legacy dialogue path is dead here because `TutorialV2SubState` is already `Done`). For **dialogue**
panels (`HomePanel`/`MeditatePanel`/`RewardPanel`), `TrackFtueStep` only sets the substate and does
**not** fire — instead `TutorialDialogue.ReportLineShown` fires **one event per line** carrying that
line's `content` (localization key), when `GamePlayIsTutorialV2 && TutorialV2SubState >= Done`
identifies the ftue_v3 play session. Action panels (no dialogue) fire the single step event from
`TrackFtueStep`. The play-session **Skip** button (`TutorialPlaySessionPopup.SkipTutorial`) fires
`SkipTutorial` at the current `FtueV3SubState` — index 3 when skipping from `HomePanel`. During this
play session the legacy free methods (`RegisterTap`/`RegisterStepDone`/
`TrackInteraction`) are **suppressed** (`TutorialStepAnalytics.IsFtueV3PlaySession`) because
`TutorialSubState` is still `HomePanel1`(0) there — otherwise `TutorialObject`'s Play/Meditate-button
`RegisterTap` would log a bogus `step_index=0`. Indices 13–27 (`HomePanel1`…`ToHome`, the inventory `TutorialPopup`) are bridged in
`TutorialStepAnalytics`: when `CurrentModule == InventoryTutorial`, `RegisterTap`/`RegisterStepDone`/
`TrackInteraction` map `(int)TutorialSubState + 13` → `FtueV3SubState` and fire `tutorial_step` instead
of the legacy index (so `HomePanel1` logs 13, not 0); `HomePanel1`/`InventoryPanel1` keep their
per-line `content`, and the inventory's terminal `Done` is swallowed (ftue_v3 goes `ToHome`→`LoginPrompt`). index 10 (`Offer`)
`CloseOffer`/`BuyOffer`/`MoreBenefits` (`OfferPremiumPopup`); index 11 (`Subscription`)
`TermOfUse`/`PrivacyPolicy`/`BuyOffer`/`BackPremium` (`SubscriptionSceneManager`, only when
`source == "offer_premium_more_benefits"` so non-tutorial opens are excluded); index 12
(`NotificationPermission`) `NotNow`/`TurnOn` and index 28 (`LoginPrompt`) `NotNow`/`Login` (both from
`NewTutorialManager`'s two `ConfirmationPopup`s); index 29 (`ChooseLogin`) `Account`/`Guest`/`CloseLogin`
each followed by index 30 (`Done`). Both endings run through `NewTutorialManager.CompleteFtueFlow`
(sets `UserService.FtueV3SubState = Done`, logs 30, `MarkFlowCompleted`): the ChooseLogin choices call
it via `CompleteFtueChooseLogin` (after logging 29), and the index-28 `NotNow` decline calls it
directly (so NotNow emits 28 then 30, with no 29).

**ftue_v4 flow (current default, own event `t_tutorial_question_step`):** the `TutorialSystem`
`QuestionFTUE` flow (`flowId` `question_flow`: QuestionFTUE → PureMeditation → ShowOffer →
Notification → InventoryTutorial → LoginOffer) logs through `FtueV4StepAnalytics`
(`Shared/Analytics/FtueV4Tutorial.cs`) on the dedicated **`t_tutorial_question_step`** event
(`AnalyticEvent.TutorialQuestionStep`) — legacy and ftue_v3 stay on `t_tutorial_legacy_step` — with `ftue_version = "ftue_v4"` (AppConfig.json) and
`step_index = (int)FtueV4SubState` (0–29) — a **separate index table** from ftue_v3, so always filter
on `ftue_version` first. Every `FtueV4StepAnalytics` method no-ops unless `question_flow` is the
active flow (`IsActive`); shared code (offer/subscription popups, meditation-session taps, decorate
tutorial) attributes a tap to v4 with `IsCurrentModule<Action_X>()` and otherwise falls through to
the v3 / legacy tracking. Steps: 0 `Welcome` (from `Action_QuestionFTUE.Execute`) → 1–5 `Question1..5` (`QuestionFTUEPopup.ShowQuestion`, `question_id`/`data_category`;
`SelectOption`/`SkipQuestion`/`BackQuestion`/`GetMyExperience`) → 6 `RecommendMode`
(`recommended_mode`, `answered_count`, `skipped_count`, one `q01..q05` answer param per question;
`RecommendContinue`) → 7 `PureMeditate` (`Action_PureMeditation.Execute`; in-session taps from
`FtueV3StepAnalytics.TrackMeditationSessionInteraction` / `FishBoidManager` are re-routed here) → 8
`FinishMeditate` (`MeditateController`'s three end paths, `end_reason`/`elapsed`/`duration`) → 9
`Offer` / 10 `Subscription` (shown + taps + new `PurchaseSuccess`/`PurchaseFailed`) → 11
`NotificationPermission` (`TurnOn`/`NotNow` + new `PermissionResult{granted}`, from
`NotificationManager.RequestPermissionAsync`'s return value) → 12–26 `HomePanel1..ToHome`
(`TutorialStepAnalytics` maps `TutorialSubState + 12` while the current module is
`Action_InventoryTutorial`, and swallows every legacy free-tutorial fire outside it) → 27
`LoginPrompt` → 28 `ChooseLogin` (`pending_login` = re-shown at boot by `LoadingSceneManager`) → 29
`Done` (once — guarded by the persisted `UserService.FtueV4SubState`). Module-start steps (7/9/11/27)
carry `resumed` = true when `TutorialSystem` re-runs the module after an app restart. The premium
`TutorialStepAnalytics.RegisterPremium*`/`TrackPremiumInteraction` methods no-op under v4 (no V2
tutorial; `TutorialV2SubState` stays `Introduce`), and `TutorialDialogue.ReportLineShown` checks v4
before the (possibly stale) `GamePlayIsTutorialV2` premium branch.

**Meditation:** `t_start_meditate` (carries `mode`, `duration`, `music`) → `t_pause_meditate` /
`t_resume_meditate` → `t_complete_meditate` (timer ran out) **or** `t_user_end_meditate` (user
stopped early) → `t_receive_reward`. The two terminal events share one shape
(`MeditateController.LogSessionEndAnalytics`) so completion rate slices by mode / track /
`interrupted_count` in a single query. `interrupted_count` (backgrounding the app mid-session) is
tracked in-memory only (`MeditateController._backgroundExitCount`) and reported on the terminal
event — there's no standalone per-background event. `t_pause_meditate`/`t_resume_meditate`
both carry `source: "button"` (UI tap — `MeditateController.PauseMeditationByButton` /
`PopupChooseMode.OnResumeButtonClicked`) or `source: "earphone"` (OS media control —
`MeditateController.UpdateAudioByEarphone` / `PopupChooseMode.OnNativePlay`). While paused, changing
mode or duration on `ChooseModePopup` before resuming fires `t_change_meditate_settings`
(`PopupChooseMode.ApplyRestartCheck`) with `mode_changed`/`time_changed` plus the old/new values —
only when something was actually different from the pause-time snapshot.

**Monetization:** `t_iap_initiated` → `purchase` (success) **or** `t_iap_failed`. `purchase` fires only
on success, so without the bracketing events an abandoned or store-rejected purchase is invisible.

**AppsFlyer mirror (attribution):** `MobileGameAnalytics.AppsFlyerEvents` is the allow-list of events
copied to AppsFlyer (in addition to Firebase) — currently `t_register`,
`t_tutorial_first_premium_complete`, `t_iap_initiated`. `t_register` and
`t_tutorial_first_premium_complete` are also in `AppsFlyerOncePerInstall`: each is sent at most once
per install (PlayerPrefs flag `af_sent_<event>`, so a reinstall reports again). Clear app data /
reinstall to re-test them. `t_register` fires for every new account — guest
(`ChooseLoginPopup`), Google/Apple on the non-AlreadyLinked branch (`ChooseLoginPopup` and
`SettingSceneManager`) — with `method` = `guest`/`google`/`apple`. Ad revenue (`OnAdRevenuePaidEvent`)
is forwarded to AppsFlyer via `AnalyticsManager.Attribution`. AppsFlyer is a no-op in the Editor.

**Economy:** `t_earn_currency` (faucets) vs `t_spend_currency` (sinks), both with `currency`, `amount`,
`balance`, `source`. Compare the two to see whether the economy inflates.

**Ads:** `t_start_reward_ads` / `t_start_interstitial_ads` fire right before the full-screen ad actually
opens — i.e. after the load/cooldown/gate checks in `AdsManager.ShowRewarded`/`ShowInterstitial`
already passed, immediately before `ShowFullScreenAd`. Compare against the existing `t_reward_ads` /
`t_interstitial_ads` outcome event (same `placement` values) to see how many ads that actually opened
were not completed/closed successfully — the outcome event alone can't distinguish "never opened"
(`not_loaded`) from "opened but user bailed" once a start event exists alongside it.
`t_banner_click` fires on `MaxSdkCallbacks.Banner.OnAdClickedEvent` (filtered to the active banner ad
unit), no params — see `docs/ads.md`.

**Popups:** `t_popup_open` fires from `PopupManager.LogPopupOpen` every time any popup is shown, with
`popup_name` (the `PopupManager` constant, e.g. `NotificationPopup`) and `source` (a free-form
string for what triggered the open). Popups shown from exactly one call site have `source`
hardcoded inside `PopupManager`; popups shown from several different flows (`Notification`,
`Subscription`, `ChooseMode`, `ItemAnimation`, `BuySuccess`/`BuySummary`, `Information`,
`DailyTutorial`, `LoginAccount`, `MusicPopup`, `ChooseLogin`, `PreRegistrationReward`) take an
explicit `source` argument threaded from the caller. `LoadingOverlay` (spinner) and `Drop` (toast
host, shown once at boot) are deliberately excluded — see `AnalyticsExcludedPopups` in
`PopupManager.cs`. `ShowDeletionWarning` fires `t_view_delete_account_warning` (top of the
account-deletion funnel, closed by `t_delete_account`).

---

## Gap-fill batch (2026-08-24)

A round of coverage gaps was closed in one pass — call sites that performed a real user action but
never logged anything, or logged only a `LogManager.Log` line mislabeled `[Analytics]`:

- `t_set_background_fish_tank` — `AquariumInventoryPanel.HandleSetBackground` (Inventory "Set
  Background" button). Distinct from `t_active_fish_tank` (activating a tank slot) and from
  `t_change_meditate_fish_tank` (an in-session, non-persistent swap on the Meditate screen).
- `t_change_inventory_sort` — `AquariumInventoryPanel.CycleSortOrder` / `CycleSubSortOrder`, covers
  both the Equipped/Not-Equipped filter and the Newest/Oldest/Rarity sort cycles.
- `t_select_fusion_material` — `FusionSceneManager.OnMainInventorySelected` / `OnSubInventorySelected`,
  the material-selection step of the fusion flow (previously only the `t_fusion_success`/`t_fusion_fail`
  result was visible).
- `t_home_action_blocked` — `ButtonHandler.cs`, every `Navigate{Walking,Kcal,Feeding,StarCore}Scene`
  branch that returns early instead of navigating (subscription-locked or FTUE-locked). Successful
  navigation is still covered by `screen`, so this only fires the blocked case.
- `t_change_avatar` — `PopupAvatar.HandleClose`, only when the closing edit actually differs from the
  snapshot taken at `OnEnable`.
- `t_un_equip_fish`/`t_un_equip_landscape` in `AquariumInventoryPanel.HandleUnequip` were wired to a
  `LogManager.Log($"[Analytics] ...")` line that never reached `AnalyticsManager` — now call
  `LogEvent` for real. `t_equip_fish`/`t_un_equip_fish` (`DecorItemController.EmitDropIn`/`EmitUnequip`)
  only logged the multi-select branch; the single-item branch is now covered too.
- `t_download_music` — `MusicPopup.OnTrackDownloaded` (fires on completion, both single-track and
  "download all" batch downloads route through this one patch point).
- `t_choose_sport` — `SportPopup.PlayCore`.
- `t_change_filter` — `EffectManager.ApplySelectedPreset` (the color-tone/VFX preset picker,
  `EffectPopup`).
- `t_toggle_zen_view` — `ToggleMeditate.Toggle`.
- `t_navigate_track` / `t_change_play_mode` — `MeditateController.OnPreviousTrackBtn`/`OnNextTrackBtn`/
  `OnChangeModeBtn` (track skip and repeat/shuffle mode, both premium-only).
- `t_feed_fish` — `FeedGestureHandler` (live path, `FeedFish2`/`FeedAllFish2`) and `FeedButton` (older
  path, `FeedFish`/`FeedAllFish`) both log the same `AnalyticEvent.FeedFish` with `style`: `single`,
  `hold` (repeated feeds while the button is held), or `feed_all` (double-tap, premium).
- `t_equip_landscape` (`DropLandscape`) — the enum and its `ToEventName()` mapping already existed
  (fired by the legacy `DecorItemController.EmitDropIn`/`EventKey.DropIn` path), but the *current*
  inventory flow (`AquariumInventoryPanel.HandleDropInFishTank` → `GameNavigationService
  .GoToDecorLandscape` → pick a pedestal → `Decor.OnEquipPedestal`) never reaches that path, so
  equipping a landscape from the live UI logged nothing. Now logged directly from
  `Decor.OnEquipPedestal`, right after the equip is persisted (`LandscapeManager.AddFishTank` /
  `FishTankManager.SetLandscapeAtPedestal`). Un-equip (`t_un_equip_landscape`) was already covered on
  the current path (`AquariumInventoryPanel.HandleUnequip`).
- Fish gesture events (new `AnalyticEvent` members — the aquarium's core touch interactions had zero
  analytics coverage before this): `t_tap_fish_hello` (`FishBoidManager.TryHelloFishAtPoint` — tap-and-
  hold a fish to trigger its "hello" animation, premium), `t_swipe_boost_fish`
  (`FishBoidManager.BoostFishSwimmingToward` — swipe to speed-boost the fish groups swimming that
  way, premium, only fires when at least one layer is actually boosted), `t_tap_move_target`
  (`FishBoidManager.HandleTapRetarget` — tap open water to steer the school toward that point, free),
  and `t_move_fish_home` (`FishBoidManager.SetHome`, reached via `EventKey.MoveToHome` from
  `FishHomeBehavior.MoveToHome`/`PedestalController.OnMouseDown` — tap an equipped landscape to send
  nearby fish to "home" beside it, only fires when at least one fish group is selected).

---

## Currency events: use `Earn` / `Deduct`

`BalancesManager`'s `Token` / `StarCore` / `ZenPoint` setters are also used to apply server
snapshots, so they can't tell an earn from a restore and deliberately log nothing.

- **Granting** a balance: `BalancesManager.Instance.Earn(TokenType.Token, amount, "source_name")`
- **Spending** a balance: `BalancesManager.Instance.Deduct(TokenType.Token, amount, "source_name")`
- **Already applied elsewhere** (e.g. the meditation reward, where `MeditationManager` owns the
  running total and the balance is assigned rather than incremented):
  `BalancesManager.Instance.LogCurrencyDelta(AnalyticEvent.EarnCurrency, type, delta, "source")`

`source` is a free-form string and is the whole point of the event — keep it stable and specific
(`meditation_reward`, `achievement_reward`, `first_gift`, `fusion`, `shop_buy_boxfishtank`, …).

---

## Rate limiting

`t_server_error` is capped at `ServerApiCall.MaxServerErrorEventsPerSession` (20) per app run and
skips `NOT_AUTHENTICATED`. An offline device fails every push it attempts; without the cap one
subway ride would send thousands of identical rows. `NOT_AUTHENTICATED` is the normal steady state
before login completes, not an outage.

---

## Known gaps

- `purchase.price`/`purchase.currency` for real-money IAP call sites (subscription in
  `ShopManager.BuySubscriptionAsync`, diamond packs in `ShopManager.BuyDiamondIAPCoroutineAsync`,
  meditation pack in `ShopSceneManager.HandleBuyBundleSuccess`) now come from
  `PurchaseManager.GetPriceValue(productId)`, which reads the store's real localized price +
  ISO currency code (falls back to the hardcoded catalog placeholder in `PurchaseManager.Products`
  only when the store isn't connected yet, e.g. Editor builds). `purchase.price` for in-game-currency
  purchases (`ShopSceneManager.HandleBuySuccess`, diamond-currency spends in `ShopManager.cs`) is
  still the diamond/token amount, not real money — that's intentional, those aren't IAP.
- `t_iap_failed.reason` now carries the real failure cause via `PurchaseManager.GetLastFailureReason()`:
  `PurchaseManager.Purchase` subscribes its own handler to
  `UnityIAPServices.StoreController().OnPurchaseFailed` (a fresh `StoreController` wrapper, but it
  reads from the same underlying singleton purchase service the IAP library itself listens on, so
  it observes every real `FailedOrder` alongside the library's internal handler — no submodule
  edit needed). That handler records `FailedOrder.FailureReason.ToString()` (Unity IAP's
  `PurchaseFailureReason` enum — `UserCancelled`, `PaymentDeclined`, `ProductUnavailable`,
  `ExistingPurchasePending`, etc.) into a static field, cleared at the start of every `Purchase()`
  call so a stale reason can never leak into the next attempt. `Purchase()`'s own early-return
  guards also set a specific code when the failure never reaches the store at all:
  `"manager_not_built"`, `"not_initialized"`, `"session_invalid"`, `"exception:<Type>"`.
  `"purchase_returned_false"` remains the fallback for the one case with no more specific signal —
  the server rejects the receipt (`PurchaseControllerV5.Purchase` returns `valid: false`, not a
  `FailedOrder`).
- Feature-screen engagement (Fusion / Shop / Inventory / Setting) is covered by the `screen` event
  from `ScenePrefabNavigator.NavigateTo` — do **not** add per-screen open events, they'd duplicate it.
- Not every `screen_name` value is a `ScenePrefabNavigator` scene. Firebase Unity doesn't auto-track
  screens (unlike native Android/iOS), so any event fired before the first `screen_view` of a
  session — or while a full-screen popup covers the underlying scene — shows up as `(not set)` for
  "Page title and screen name" in GA4 explorations. Two synthetic screens close the biggest gaps:
  `WaitingLogin`, logged from `LoadingSceneManager.CheckAuthAndNavigateAsync` as soon as boot
  reaches the auth check (covers ChooseLoginPopup and auto-guest login, whatever the outcome), and
  `PremiumTutorialScreen`, logged from `TutorialV2Popup.OnEnable`/`OnDisable` (it fully covers
  MeditateScene while open; `OnDisable` restores `ScenePrefabNavigator.CurrentScene`). Follow this
  same pattern — log a screen on open/close — for any future full-screen popup or pre-navigation
  wait state, rather than leaving it screen-less.
- `ShopManager.BuyItemCoroutine`'s analytics switch only handles `ShopItemType.BoxFishTank` /
  `BoxFishLandscape` — direct single-item purchase (`Fish`/`FishTank`/`Landscape`) is currently
  disabled in `ShopSceneManager.cs` (`_fishCells`/`_fishTankCells`/`_landscapeCells` init calls are
  commented out), so `BuyFish`/`BuyFishTank`/`BuyLandscape` were removed as unreachable. If direct
  single-item purchase is ever re-enabled, re-add the enum members, `ToEventName()` mappings, and
  switch cases first.
- Three popup helpers in `PopupManager.cs` are dead code (no call site anywhere in the project,
  verified via grep): `ShowTrackMusic`/the `TrackMusic` popup, and `ShowFusionInventoryMain` /
  `ShowFusionInventorySub` (the real Fusion inventory popups are opened by `FusionRowRenderer` via
  `GetOrLoad` directly, not through these helpers). The `ConfirmLogout` popup constant is also dead
  — `ShowConfirmLogout` reuses the `Notification` popup instead of loading `ConfirmLogoutPopup`.
  `docs`/`CLAUDE.md`'s Popup Reference table listing "Logout confirm ← ConfirmLogoutPopup" is stale
  for this reason. None of these are wired for `t_popup_open` — wire them if a real call site appears.

---

## Adding a new event

1. Add the enum member to `AnalyticEvent` in `Shared/Analytics/AppEvent.cs`.
2. Add its explicit `GetBaseEventName()` mapping — snake_case, no `t_` prefix (see the fallback
   warning above; `ToEventName()` adds the `t_` automatically).
3. Fire it via `AnalyticsManager.Instance?.LogEvent(...)` — always null-conditional; analytics may
   not be initialized yet during boot.
4. **Update `Assets/_Project/Test/analytics_events.csv`** in the same task. This is a hard rule in
   `Assets/CLAUDE.md`: one row per parameter, columns
   `Feature name, Name, ParamsData, type, Param meaning, Meaning`. The `Name` column holds the
   *wire* name from `ToEventName()` — i.e. `t_` + the `GetBaseEventName()` case — not the enum
   name.
5. Prefer enriching an existing event over adding a near-duplicate — Firebase caps distinct event
   names per project, and one event with a discriminator param queries better than two events.
