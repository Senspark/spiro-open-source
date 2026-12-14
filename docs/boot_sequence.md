# Boot Sequence & First-Frame Rendering

Owner file: `Assets/_Project/Scripts/Loading/LoadingSceneManager.cs`

## What happens at startup

`MainScene` is the only Unity scene. It already contains the loading UI (background image,
loading text, `safeZone`, `gamePlayCanvas`). `LoadingSceneManager` sits on that canvas and is the
app entry point:

```
Awake()   → set Instance
Start()   → BootAsync().Forget()
BootAsync()
  ├─ 2× await UniTask.Yield(Update)        ← lets Unity DRAW the loading UI first
  ├─ MeditationManager.PreloadAllAsync()   (kept as a UniTask, awaited later)
  ├─ MeditationManager.SyncUserStats()
  └─ PreloadAndNavigateAsync().Forget()
        ├─ ~20 Setup*/InitAsync singleton constructions, with `await BootYield()`
        │  between the heavy groups
        ├─ await _meditationPreloadTask
        ├─ preload scene prefabs (one per frame)
        ├─ seed game data, start home music, show Drop popup, cheat panel
        ├─ await UniTask.Delay(3000)       ← fixed splash window
        └─ CheckAuthAndNavigateAsync()     → LoadTabBarAndNavigateAsync() → HomeScene
```

`StartupTimer.Log(...)` emits `[STARTUP] <ms-since-process-start> <step>` at each step. Pull it
with `adb logcat | grep STARTUP` to profile a real device boot.

## Auth routing (`CheckAuthAndNavigateAsync`)

Before auth is checked, boot has a **TutorialV2 intercept**: a brand-new user (no `guestName` and
`PlayerPrefs "TutorialV2_Completed" != 1`) is sent into the TutorialV2 meditation flow first and
boot returns early. When that tutorial finishes, `TutorialV2Popup` calls
`LoadingSceneManager.ContinueLoginFlow()`, which re-enters `CheckAuthAndNavigateAsync`.

`CheckAuthAndNavigateAsync(bool fromTutorialV2 = false)` then routes on credentials:

| Situation | Result |
|---|---|
| Credentials present (`guestName` set) | Skip popup → `LoadTabBarAndNavigateAsync()` → HomeScene |
| No credentials, `fromTutorialV2 == true` (just finished TutorialV2 via `ContinueLoginFlow`) | **Auto-guest** (`ChooseLoginPopup.PerformGuestLogin()`), skip the popup → Home |
| No credentials, any other boot (e.g. after sign-out / `RestartLoginFlow`, or a completed-tutorial boot with no guest) | **Show `ChooseLoginPopup`** — account vs guest; both callbacks navigate to Home |
| `ForceShowChooseLoginOnce` cheat | Show `ChooseLoginPopup` once (unchanged) |

So the login popup is shown for every no-credential case **except** the one right after TutorialV2,
where the brand-new user is silently made a guest (they can still link Google/Apple later from
Settings). `ContinueLoginFlow` always passes `fromTutorialV2: true`; its post-account-login caller
(`SettingSceneManager.FinishAccountLoginSuccess`) already has credentials, so the flag is moot there.

## Why the explicit frame yields exist — do not remove them

**None of the `InitAsync()` methods actually contain an `await`.** `UserService`, `PopupManager`,
`ShopManager`, `ScenePrefabNavigator`, `FishTankManager`, `BalancesManager`, `AnalyticsManager`
… are all declared `async UniTask` but run to completion synchronously. UniTask (like `Task`) runs
an async method synchronously until it hits an actual suspension point, so `await SetupShopManagers()`
**does not end the frame**.

Consequence before the fix: `Start()` kicked off the whole chain, and everything from `Start()` down
to the first genuine suspension (`await _meditationPreloadTask`) executed inside a **single frame** —
about 2 seconds of blocked main thread on a mid-range Android device. Unity cannot present a frame
until that `Update` returns, so the loading image stayed invisible for 2–3 seconds after the platform
splash disappeared, even though logcat showed boot progressing normally. Symptom logs looked like:

```
[STARTUP] 2434 LoadingSceneManager.Awake
[STARTUP] 2871 LoadingSceneManager.Start
[STARTUP] 4913 Await meditation preload    ← first real yield; nothing drawn before this
```

Two mechanisms keep this from coming back:

- `BootAsync()` yields **2 frames before any boot work**, so the frame `Start()` runs in completes
  and the loading UI is on screen before the main thread gets blocked again.
- `BootYield()` (`UniTask.Yield(PlayerLoopTiming.Update, _lifetimeCts.Token)`) is awaited between
  the expensive groups inside `PreloadAndNavigateAsync`, so the loading animation keeps advancing
  instead of freezing.

**If you add a new `Setup*`/`InitAsync` step to the boot chain, add an `await BootYield()` after it
unless it is trivially cheap.** Extra frames cost nothing overall — the boot is gated by the fixed
3000 ms splash delay at the end, not by these yields.

## Why the spinner can still stutter

`SpinnerEffect` (`Shared/SpinnerEffect.cs`) derives its angle from `Time.time`, and both its
`Update()` and the actual rendering run on the Unity main thread. **A long main-thread frame means
no frame is presented at all** — the pixels on screen are frozen, then the spinner snaps to its
new time-correct angle when the frame finally lands. There is no threading trick that avoids this:
Unity UI cannot be drawn while the main thread is blocked.

Nor can the expensive work be moved off-thread. `Resources.Load*`, `Instantiate`, and all
`GameObject`/`Component` access throw if called from a worker thread, so `UniTask.SwitchToThreadPool()`
only helps for pure C# work (JSON parsing, decryption, LINQ) — which is not where boot time goes here.

**The only real lever is making each frame shorter.** That means slicing a call into smaller units
that each fit in a frame, which is why `GetAllFishSettingsAsync` / `GetAllLandscapeSettingsAsync`
exist: one `Resources.LoadAll` folder per frame instead of all four at once (~1000 ms → ~4×250 ms).

## Known remaining single-frame spikes

Measured on device (deltas between consecutive `[STARTUP]` lines). These are each a single atomic
Unity call, so no C#-level yield can split them:

| Step | ~cost | Notes |
|---|---|---|
| `PopupManager.PreloadHeavyPopups()` | ~430 ms | one `Instantiate` of `LanguagePopup` — atomic |
| `SetupPedestalManager()` | ~170 ms | `Resources.Load` + `Instantiate` |
| `SetupShopManagers()` | ~130 ms | |
| scene `Awake`/`Start` before `LoadingSceneManager.Start` | ~440 ms | other components on `MainScene` |

To shorten these you need Unity's own async loaders (the project is on Unity 6000.4, so both are
available):

- `Resources.LoadAsync<T>(path)` — does the file read + deserialize on a worker thread and
  integrates over frames.
- `Object.InstantiateAsync(prefab)` — spreads the clone/awake work across frames.

Adopting them for `PopupManager.GetOrLoad` would make that path async and ripples into every
`Show()` call site, so it is a deliberate refactor rather than a drop-in change.

Note also that `LoadingSceneManager.isTest` is hard-coded `true`, so `SetupCheatPanel()` (another
`Resources.Load` + `Instantiate`) runs on the boot path in device builds too, despite the comment
above it claiming the block is compiled out in production.

## Cancellation

`_lifetimeCts` is cancelled by `OnDestroy()` and by `RestartLoginFlow()` (sign-out). Every yield in
the boot chain passes that token, and both `BootAsync` and `PreloadAndNavigateAsync` swallow
`OperationCanceledException` — a sign-out mid-boot stops the chain instead of racing the restarted
login sequence.
