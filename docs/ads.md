# Ads (AppLovin MAX)

All ad logic lives in a single non-MonoBehaviour singleton: `Assets/_Project/Scripts/Shared/AdsManager.cs`
(`Spiro.Shared.AdsManager`), created by `LoadingSceneManager` at boot. It calls the MAX Unity
SDK in `Assets/ThirdParty/MaxSdk/` directly (`MaxSdk` / `MaxSdkCallbacks`), reading the SDK key
and ad unit IDs from `AppSecrets` (`Resources/AppSecrets.json`). When `AppLovinSdkKey` is empty,
`AdsManager` runs in no-op mode.

Nothing else in the project subscribes to MAX callbacks — `AdsManager` is the only entry point.

---

## Formats and ad units

Banner, Interstitial, and Rewarded ad unit IDs for Android and iOS are configured in
`Assets/_Project/Resources/AppSecrets.json` (`bannerAndroid`, `interstitialAndroid`,
`rewardedAndroid`, `bannerIos`, `interstitialIos`, `rewardedIos`).

Interstitials have a 3-minute cooldown (`InterstitialCooldown`), tracked with
`_lastInterstitialTime`.

## Analytics

`ShowRewarded`/`ShowInterstitial` fire `start_reward_ads`/`start_interstitial_ads` (via
`LogAdStart`) right before the full-screen ad opens — i.e. after the loaded/cooldown/gate checks
pass, immediately before `ShowFullScreenAd`. The existing `reward_ads`/`interstitial_ads` outcome
event (via `LogAdResult`) still fires once the ad closes, unchanged. Both share the `placement`
param so the two can be joined per placement. Skipped shows (`IsAdFree`, `RewardedEnable=false`,
meditate-count gate, interstitial cooldown) fire neither — only the `not_loaded` branch of
`LogAdResult` and the two `LogAdStart` calls exist today; see `docs/analytics_events.md` for the
full event catalog.

Banner clicks fire `banner_click` (no params) from `OnBannerClicked`, subscribed to
`MaxSdkCallbacks.Banner.OnAdClickedEvent`. The handler filters on `adUnitId ==
ActiveBannerAdUnitId` since the callback fires for any banner ad unit globally.

## Public API

```csharp
await AdsManager.Instance.ShowInterstitial();   // true = shown or intentionally skipped
await AdsManager.Instance.ShowRewarded();       // true ONLY when the user completed the ad
AdsManager.Instance.ToggleBanner(visible);
AdsManager.Instance.SetReadyToShowBanner(true); // gate: banner stays queued until Home is reached
AdsManager.Instance.HideBannerOnLogout();        // sign-out: hide + DROP the queued reveal
AdsManager.Instance.HideBannerForOnboarding();   // tutorial: hide but KEEP the queued reveal
AdsManager.Instance.RefreshBannerForNewLogin();
AdsManager.Instance.UpdateSubscription(hasActiveSubs);
AdsManager.Instance.UpdateIsPremium(isPremium);
```

## Gating

Banner and interstitial are controlled by exactly one thing:

- `IsAdFree` = `HasSubscription || IsPremium` — `HasSubscription` comes from
  `SubscriptionSaveData` / IAP, `IsPremium` from the server `/api/premium/is_premium` check.
  Ad-free users get no banner and no interstitial.
- **Both flags are restored from `SubscriptionSaveData` in `AdsManager.Init`** (`hasActiveSubs` →
  `HasSubscription`, `isPremium` → `IsPremium`), so a returning premium user is ad-free from boot
  without waiting on the login refresh or a live server check. A fresh server result still overrides
  via `UpdateIsPremium`/`UpdateSubscription`. (Previously only `HasSubscription` was restored, so a
  premium-via-server-flag user could briefly — or persistently, if the server check failed — show the
  banner and its canvas/popup offset with no ad. See `docs/subscription.md` → Premium Reconciliation.)

Rewarded ads have their own cheat-panel flag, `RewardedEnable` (restored from
`ShopAdsSaveData.adsRewardedEnabled` at init and on every login) and are **not gated by
`IsAdFree`**, since the user opts into them for a reward.

Skipped interstitials return `true` (so callers continue their flow); a rewarded ad that was not
completed returns `false`.

### Onboarding gate: banner hidden during the main tutorial

The banner stays hidden through the main tutorial and only appears once it completes. This is
driven by the `_readyToShowBanner` gate, not by `IsAdFree`:

- `LoadingSceneManager.LoadTabBarAndNavigateAsync` runs on **every** login (boot *and* account
  switch). After navigating to Home it checks `UserService.TutorialMainState`:
  - `Done` **and not** `NewTutorialManager.IsFlowActive()` → `SetReadyToShowBanner(true)`
    (returning/skip users) — reveals the queued banner.
  - otherwise → `HideBannerForOnboarding()` — hide now, keep the reveal queued.
- The reveal fires from the `UserService.TutorialMainState` setter: when it flips to `Done` it calls
  `SetReadyToShowBanner(true)` — **but only when `!NewTutorialManager.IsFlowActive()`**, which applies
  the pending `ToggleBanner`.
- **ftue_v3 exception — reveal deferred to the flow's real end:** in the ftue_v3 onboarding the main
  tutorial (the inventory `TutorialPopup`) finishes — flipping `TutorialMainState` to `Done` — while
  the ftue_v3 flow still has steps left (notification-permission → login popups). Revealing the banner
  at that point would show it mid-onboarding. So the `TutorialMainState` setter *and* the boot check
  above skip the reveal while `NewTutorialManager.IsFlowActive()` is true (`CurrentModule` started but
  `< Done`). The single reveal point for ftue_v3 users is `NewTutorialManager.MarkFlowCompleted()`
  (step_index 30 `Done`), which calls `SetReadyToShowBanner(true)` after setting `CurrentModule = Done`.
  Legacy/non-ftue_v3 users have `CurrentModule == None` (so `IsFlowActive()` is false) and keep the
  original behaviour: revealed the moment `TutorialMainState` hits `Done`.
- **Why a dedicated hide method:** the account-switch **login from Settings** does *not* go through
  `RestartLoginFlow`/`HideBannerOnLogout`, so `_readyToShowBanner` (and the visible banner) can still
  be `true` from the previous account when a **new** account's tutorial starts. `HideBannerForOnboarding`
  clears the gate and hides immediately but — unlike `HideBannerOnLogout` — sets
  `_pendingBannerToggle = !IsAdFree` instead of nulling it, so the tutorial-completion reveal still
  works. Using `HideBannerOnLogout` here would drop the pending reveal and the banner would never come
  back after onboarding.

## Interstitial gate: first N meditation sessions

New installs get no interstitials for their first `MeditateDoneCountBeforeInterstitial` (5)
completed meditation sessions; the 6th completed session onward shows them normally (still subject
to the cooldown/load checks above).

`MiscSaveData.meditateDoneCount` (category `Misc`, see
[save_system.md](save_system.md#category-list-30-total)) counts completed sessions. It is
incremented once per session by `MeditateController.IncrementMeditateDoneCount()`, called from each
of the three mutually-exclusive completion paths (`OnTimeEnded`, `OnBackgroundTimerExpired`,
`OnMeditationEndedByUser`) right after the shared `isCompleted` guard is set — so a session counts
exactly once regardless of whether it ended by the countdown reaching zero, the native background
timer, or the user tapping End.

`ShowInterstitial` reads the count at call time and skips (returning `true`, same as the `IsAdFree`
skip) while `meditateDoneCount <= MeditateDoneCountBeforeInterstitial`. Because the count is
incremented before the ad call for the same session (`OnMeditationEndedByUser` increments, then
calls `GameNavigationService.ShowInterstitialForMeditationEndedByUser`), the session that pushes the
count past the threshold is itself eligible to show an ad.

## Banner position & format

The banner is created with `MaxSdkBase.BannerPosition.BottomCenter`, with
`MaxSdk.SetBannerExtraParameter(bannerId, "adaptive_banner", "false")` and
`MaxSdk.SetBannerWidth(bannerId, 320)` so tablet/compatibility-mode devices still request a
standard 320x50 `BANNER` rather than `LEADER` (728x90).

**If NoFill persists**, check the dashboard/inventory side. Note that `adsTestMode`
(`SetTestDeviceAdvertisingIdentifiers`, see below) only registers the device as a test device; it
does not guarantee fill. To get guaranteed test ads, open the Mediation Debugger
(`MaxSdk.ShowMediationDebugger()`) and enable test mode for a network there.

## Banner offset

`SetBannerVisible` fires the static `AdsManager.OnBannerVisibilityChanged(visible, heightPx)` event.
`LoadingSceneManager` listens and resizes the banner holder / safe-zone canvas, then polls
`MaxSdk.GetBannerLayout()` for ~1.2s until the height stabilises (`PollBannerPositionAsync`).

---

## Threading contract (important)

MAX callbacks (`MaxSdkCallbacks`) and UniTask continuations can resume off the Unity main thread.
Without hopping back to the main thread, calls such as `Instantiate` or `TextMeshProUGUI.Awake()`
will fail in release builds with **`Graphics device is null`**.

The rule, therefore: **no ad callback may reach game code without first hopping back to the Unity
thread** via `await UniTask.SwitchToMainThread()`.

## Test ads

Enable `adsTestMode` in `ShopAdsSaveData` (cheat panel). `GetTestDeviceIdAsync` fetches the GAID on
Android (JNI call on a thread-pool thread, `currentActivity` grabbed on the main thread first) or
the IDFA on iOS, and registers it via `MaxSdk.SetTestDeviceAdvertisingIdentifiers` before init.

## Mediation Debugger (Android) — restore-after-kill crash

Reachable via the cheat panel's **Show Mediation Debugger** (Ads Control), which calls
`MaxSdk.ShowMediationDebugger()`. The `show_mediation_debugger` command in
`CheatManagerApp.RegisterAllCommands` is only registered when `AppConfig.IsProd == false`, so it
never ships in store-release builds — the rest of the cheat panel (including this Ads Control
group) still works normally in prod, gated by the existing password prompt
(`docs/cheat_password_gate.md`).

AppLovin's `MaxDebugger*`/`MaxCreativeDebugger*` activities (from the `applovin-sdk` AAR,
`13.6.3`) don't declare `noHistory`, so they persist in the app's Android task after being opened.
If Android then kills the process while one of them is on top and the user relaunches, Android
recreates that activity from the saved task — but its backing SDK state died with the process, so
it NPEs in `onCreate` before it can rebuild (Crashlytics: `Unable to start activity ...
MaxDebuggerAxonEventsListActivity` → `NullPointerException` on `List.isEmpty()`).

Why the state is always gone: none of these activities read their data from the launching `Intent`.
`com.applovin.impl.d.a(context, activityClass, lifecycleManager, callback)` registers a **one-shot
in-memory `Application.ActivityLifecycleCallbacks`** on the SDK's lifecycle manager and *then* calls
`startActivity`. The callback fires from `Activity.dispatchActivityCreated` (i.e. inside
`super.onCreate`) and calls `activity.initialize(model, sdk)` to populate the activity's fields. A
restored activity in a fresh process has no such pending callback, so every field stays `null` and
the first dereference after `super.onCreate` throws.

### Crashlytics signatures seen so far

`com.applovin.impl.*` is pre-obfuscated by AppLovin, so Crashlytics reports the *base* class that
implements `onCreate`, not the manifest activity name. Mapping for `applovin-sdk:13.6.3` (verified
by decompiling the AAR):

| Crashlytics frame | Real activity | Line that throws |
|---|---|---|
| `MaxDebuggerAxonEventsListActivity.onCreate` → NPE on `List.isEmpty()` | `MaxDebuggerAxonEventsListActivity` (`extends com.applovin.impl.g0`) | list field never initialized |
| `com.applovin.impl.p.onCreate` → NPE on `com.applovin.impl.n.d()` | `MaxDebuggerAdUnitWaterfallsListActivity` — the only subclass of `com.applovin.impl.p` | `setTitle(this.a.d())`, where `a` is the `com.applovin.impl.n` ad-unit model set by `initialize()` |

Both are the same bug with the same fix; a new frame in `com.applovin.impl.*` ending in `.onCreate`
almost certainly is too. To identify one, download
`https://repo1.maven.org/maven2/com/applovin/applovin-sdk/<version>/applovin-sdk-<version>.aar`,
unzip `classes.jar`, and `javap -p` the reported class to find its concrete `MaxDebugger*` subclass.

Note that `AppLovinFullscreenActivity` / `AppLovinFullscreenImmersiveActivity` are deliberately
**not** given `noHistory` — those are the real ad-display activities, and finishing them whenever
they stop being visible would kill ads the moment a click opens an external app. They guard their
own static `parentInterstitialWrapper` state instead.

Fixed by re-declaring all 17 debugger activities in `Assets/Plugins/Android/AndroidManifest.xml`
with `android:noHistory="true"` and `android:excludeFromRecents="true"` (`tools:node="merge"`, so
the AAR's own `theme`/`configChanges` are kept). `noHistory` finishes each debugger screen as soon
as it stops being visible, so none of them can ever be present for Android to restore. **Do not
remove these entries** — that's how the crash comes back.

Known trade-off: pressing Back inside the Mediation Debugger now exits straight to the game instead
of returning to the previous debugger screen. Acceptable for a diagnostic-only tool.
