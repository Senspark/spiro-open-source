# Scene Navigation

`ScenePrefabNavigator.cs` (`Assets/_Project/Scripts/Shared/ScenePrefabNavigator.cs`) is the
single mechanism for switching screens — every screen, including the three gameplay modes,
is a prefab loaded from `Resources/Prefabs/Scene/<sceneName>` and toggled active/inactive.
There is only one Unity scene at runtime; nothing here loads a Unity scene.

## Gameplay modes are separate prefabs, not sub-nodes

Previously there was one `GamePlayScene` prefab, and a `SceneController` component toggled
`GameObject[]` arrays inside it to switch between four "sub-scenes": `Decor`, `Meditate`,
`RandomFishTank`, and `Home`. That `Home` sub-scene is gone — Home is (and always was) the
separate `HomeScene` prefab. The other three are now registered directly in
`ScenePrefabNavigator`'s `sceneRegistry` like any other screen:

| sceneName | resourcePath |
|---|---|
| `DecorScene` | `Prefabs/Scene/DecorScene` |
| `MeditateScene` | `Prefabs/Scene/MeditateScene` |
| `RandomFishTankScene` | `Prefabs/Scene/RandomFishTankScene` |

All three are registered with `hideTabBar = true` (same as the old `GamePlayScene` entry) and
are preloaded at boot in `LoadingSceneManager.PreloadAndNavigate()` alongside the other screens.

`ScenePrefabNavigator.GameplayScenes` / `IsGameplayScene(string)` is a small static helper for
code that used to check `CurrentScene == "GamePlayScene"` and now needs to check "is this any
of the three gameplay scenes" (e.g. `TabBarController.SetActiveBackground`,
`AudioController.OnSceneChanged`). A sibling `ScenePrefabNavigator.DailyScenes` /
`IsDailyScene(string)` covers the daily-feature scenes (`WalkingScene` / `StarCoreScene` /
`KcalScene`); `TabBarController.SetActiveBackground` shows the aquarium background Image on
HomeScene, any gameplay scene, **and** any daily scene — so navigating into a daily scene from the
daily tutorial/info popup keeps the background visible instead of emitting `ActiveBackground(false)`.
The leaving-gameplay interstitial
(`GameNavigationService.ShowInterstitialIfLeavingMeditateToHome`) does **not** use this helper —
it only fires for the specific `MeditateScene → HomeScene` transition (see "Returning to Home"
below), not for any gameplay scene.

## Meditation-exit interstitial — the only two trigger points

The interstitial ad shows in exactly two cases, both in `GameNavigationService` and both funneled
through the same `ShowExitInterstitialAsync()` (cooldown-guarded `AdsManager.ShowInterstitial()`,
`IsExitInterstitialInFlight` set while in flight):

1. **`MeditateController.OnMeditationEndedByUser()`** — the user manually ends the session early.
   Calls `GameNavigationService.ShowInterstitialForMeditationEndedByUser()` directly, ahead of any
   scene navigation (the reward/streak popup shown right after stays in `MeditateScene`; the user
   hasn't left yet).
2. **`GoBack()` / `GoHome()` leaving `MeditateScene` for `HomeScene`** — see "Returning to Home"
   below. `AdsManager.ShowInterstitial()`'s own cooldown prevents a double-show if the user
   triggers case 1 and then backs out to Home shortly after.

No other exit path (Decor, RandomFishTank, Feeding, or a Meditate exit that lands somewhere other
than Home) shows this interstitial.

## Entry points — `GameNavigationService`

`GameNavigationService.cs` (`Assets/_Project/Scripts/Shared/GameNavigationService.cs`) still
sets the same `GamePlayIsDecor` / `GamePlayIsRandom` / `GamePlayIsMeditate` launch-context
flags it always did (still read by `PedestalController` and `FishBoidManager`), but now
navigates straight to the concrete scene instead of a single `"GamePlayScene"`:

```csharp
ShowMeditationScreen()                     → NavigateTo("MeditateScene")
ShowMeditationScreen(isRandom: true)       → NavigateTo("RandomFishTankScene")
ShowMeditationScreenWithDecor(true, ...)   → NavigateTo("DecorScene")
GoToDecorLandscape(...)                    → NavigateTo("DecorScene")
```

## Per-mode lifecycle — scene managers + `GameplaySceneContext`

Each gameplay prefab's own scene-manager component (`Decor`, `MeditateController`,
`RandomFishTank`, `FeedingScene`) drives its own lifecycle directly via `OnEnable`/`OnDisable`,
replacing what `SceneController.OnEnable`/`OnDestroy` used to do centrally. This logic used to
live in separate per-scene `EnableOrder{Decor,Meditate,Random,Feeding}` components
(`Assets/_Project/Scripts/Shared/EnableOrder/`); that indirection was removed and the calls now
live directly on each scene manager:

- **`OnEnable`**: calls `GameplaySceneContext.EnterScene()` (see below), resets the game mode
  to `None` for Decor/Random/Feeding only (Meditate keeps the user's chosen mode), calls
  `FishBoidManager.Instance.EnterScene()`, then runs the existing `InitOnEnable()` ordering.
- **`OnDisable`**: calls `GameplaySceneContext.ExitScene()` and `FishBoidManager.Instance.LeaveScene()`.

`GameplaySceneContext.cs` (`Assets/_Project/Scripts/Shared/GameplaySceneContext.cs`) holds the
two pieces of lifecycle that used to live in `SceneController.Awake`/`OnDestroy`:

- `EnterScene()` — seeds `DataManager`'s test data (via `EnsureDataSeeded()`, see below) and
  finds/activates the shared `BackgroundAnimation` object. Guarded by a static flag so it only
  actually runs **once per app session**, even though `OnEnable` now fires on every scene entry
  (and during preload) across three different prefabs — this mirrors the old behavior, where
  `SceneController.Awake` only ever ran once because the single `GamePlayScene` prefab instance
  lived for the whole session.
- `EnsureDataSeeded()` — the `DataManager.Instance.Initialize()` call extracted behind its own
  static guard, separate from `_bootstrapped`. `LoadingSceneManager.PreloadAndNavigateAsync` calls
  this directly at boot (before `AudioController.InitHomeMusic()`), so `MeditationManager.listSong`
  is populated before the first Home-music playback attempt — previously `listSong` stayed empty
  until the user visited a gameplay scene for the first time (the only caller of `Initialize()`
  before this fix), so Home music was silently staying quiet on first app open. `EnterScene()` still calls
  `EnsureDataSeeded()` too; on a session where boot already seeded it, that call is just a no-op.
- `ExitScene()` — clears the per-entry fish/scene registries
  (`RepulsionAnchorRegistry`, `SceneElementRegistry`, `FishBandRerollManager`). This now runs on
  **every** exit from a gameplay scene (previously only on `SceneController.OnDestroy`, which
  effectively never fired). This is intentional: mode switching no longer happens inside a shared
  prefab — each mode is entered fresh from Home — so resetting these registries on every exit is
  the correct point.

  `ExitScene()` deliberately does **not** reset `WorldLayerProvider` or `CameraBounds`. Both are
  session-lifetime infrastructure set once at boot in
  `LoadingSceneManager.CreateSceneInfrastructure()` and tied to session-persistent objects (the
  gameplay canvas / `Camera.main`) — nothing re-creates them on scene re-entry. Resetting them on
  every exit used to null out `WorldLayerProvider` (and zero `CameraBounds`) after the first exit,
  causing `WorldLayerProvider: WorldLayer not available` errors and misplaced pedestals on every
  subsequent gameplay-scene entry.

## "Current scene" checks

Code that used to read `SceneController.CurrentScene` (a `SceneType` enum) or subscribe to
`SceneController.OnSceneChanged` now reads `ScenePrefabNavigator.Instance.CurrentScene` (the
scene-name string) or subscribes to `ScenePrefabNavigator.OnSceneChanged` directly — the same
event/property every other screen already uses. Affected files: `GameModeManager.cs`,
`PopupTrackMusic.cs`, `BackgroundAnimation.cs`.

## Returning to Home

Every gameplay mode's back/home button (`MeditateController.BackToMenu`, `Decor.BackToAquarium`,
`RandomFishTank.OnBackButton`, `PopupChooseMode.OnHomeButtonClicked`) still just emits
`EventKey.ExitGame`. The listener moved from `SceneController.ExitGame` to
`GameNavigationService`'s own subscription (set up in `Awake`): it clears
`FishTankItem.selectedItem` and calls `GoBack()`, which resolves the actual back-navigation
target (`ScenePrefabNavigator.PreviousScene`, falling back to `"HomeScene"`) before calling
`ScenePrefabNavigator.NavigateBack()`, and shows the exit interstitial only when that resolved
target is `"HomeScene"` **and** the scene being left is specifically `"MeditateScene"` — Decor,
RandomFishTank, and Feeding exits never show it, and neither does a Meditate exit that lands
somewhere other than Home. `GoHome()` applies the same Meditate-only check before navigating
straight to `"HomeScene"`.

While that leaving-gameplay interstitial is in flight, `GameNavigationService.IsExitInterstitialInFlight`
is `true` — it's set synchronously in `ShowInterstitialIfLeavingMeditateToHome` (before the scene
swap) and cleared when the ad flow finishes, whether an ad was shown or skipped (cooldown / not
loaded / ads disabled). Scenes activating on exit can poll it to defer work until the ad closes —
e.g. `HomeSceneManager` waits on it before playing the queued meditation-reward fly-out animations.

## What was removed

- `SceneController.cs` — deleted. Its responsibilities are now split across
  `GameNavigationService` (ExitGame/interstitial), each scene manager's own `OnEnable`/`OnDisable`
  (per-scene lifecycle), and `GameplaySceneContext` (bootstrap/cleanup).
- `Shared/EnableOrder/` (`EnableOrderDecor.cs`, `EnableOrderMeditate.cs`, `EnableOrderRandom.cs`,
  `IEnableOrder.cs`) — deleted. These were thin wrapper components whose only job was an
  `OnEnable`/`OnDisable` pair calling `GameplaySceneContext`/`FishBoidManager`/`InitOnEnable()`;
  that logic now lives directly on each scene's own manager (`Decor`, `MeditateController`,
  `RandomFishTank`, `FeedingScene`), so the extra component per prefab is no longer needed.
- `MainMenuController.cs` — deleted. It only existed to run the gameplay-scene `Home` sub-node
  (a lightweight in-game menu), which no longer exists — Home is exclusively the `HomeScene`
  prefab. `ChooseMode` (the mode/timer picker popup) is unaffected: it is a `PopupManager`
  overlay opened from Home's Play button (`ActivityManager.ExecuteSelected`) and from
  `MeditateController`'s pause state, neither of which depended on `MainMenuController`.
- `SceneType` enum and `EventKey.LoadScene` — both were only used by the sub-scene toggling
  this refactor replaced; removed after confirming no remaining references.

## Prefab-composition notes (for whoever builds the three new prefabs)

- Each prefab's root must carry the same GameObjects/components that used to live in the
  corresponding `decorScene[]` / `meditateScene[]` / `randomFishTankScene[]` array on the old
  `GamePlayScene` prefab. No separate `EnableOrder*` component is needed — the root's own
  `Decor`/`MeditateController`/`RandomFishTank`/`FeedingScene` component handles `OnEnable`/
  `OnDisable` itself.
- The shared `BackgroundAnimation` object must remain reachable by
  `GameplaySceneContext.CreateBackground()`'s `FindFirstObjectByType<BackgroundAnimation>`
  call — keep it on a persistent object outside the three prefabs (as before), not duplicated
  inside each one.
- **`AudioController` placement no longer matters.** It lives on a permanent, always-active root
  object in `MainScene.unity` (not inside any of the three gameplay prefabs), and the Android
  background-pause relay (`NativeMediaController.OnApplicationPause` → `HandleHomeBackgroundPause`)
  no longer depends on `activeInHierarchy` — see the "Gameplay-scene split (resolved)" section in
  `Assets/docs/audio_native.md`.
- If any prefab has a UI button wired (via the Inspector) to the old
  `SceneController.SceneTesting(int)` debug method, that wiring will show as a missing method
  in the editor now that the script is deleted — clear it or rewire it to
  `GameplayDebugController`'s scene buttons.

## Key files

| File | Role |
|---|---|
| `Shared/ScenePrefabNavigator.cs` | Scene registry, `NavigateTo`/`NavigateBack`, `IsGameplayScene` |
| `Shared/GameNavigationService.cs` | High-level entry points (`ShowMeditationScreen`, `GoToDecorLandscape`, ...), ExitGame handling, meditation-exit interstitial (2 trigger points, see above) |
| `Shared/GameplaySceneContext.cs` | One-time bootstrap + per-exit cleanup for gameplay scenes |
| `UI/Decor.cs`, `MeditateController.cs`, `RandomFishTank.cs`, `FeedingScene.cs` | Each scene's own `OnEnable`/`OnDisable` lifecycle (bootstrap + init/teardown) |
| `Loading/LoadingSceneManager.cs` | Preloads `DecorScene`/`MeditateScene`/`RandomFishTankScene` at boot |
