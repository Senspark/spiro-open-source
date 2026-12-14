using System;
using System.Threading;
using UnityEngine;
using Cysharp.Threading.Tasks;
// ChooseLoginPopup, KickedUserPopup
using Spiro.Home;       // AvatarManager
using Spiro.Inventory;
using Spiro.Shared; // FishManager, FishTankManager, LandscapeManager
using Spiro.Shop;       // ShopManager, ShopAdsManager, PurchaseManager
using Spiro.Meditation; // MeditationCommunicateService
using Spiro.Notification;
using Spiro.Localization;
using Spiro.Leaderboard;

namespace Spiro.Loading
{
    /// <summary>
    /// Handles the loading scene logic: animated loading text and auto-navigation to Home after delay.
    /// Attach to the root Canvas of the LoadingScene prefab.
    ///
    /// During the 3-second loading window:
    ///   1. All scene prefabs are pre-loaded (inactive) via ScenePrefabNavigator.
    ///   2. The persistent TabBar prefab is loaded and kept ACTIVE — it is never
    ///      deactivated and stays visible across all scene navigations.
    /// After 3 seconds the navigator switches to HomeScene.
    /// </summary>
    public class LoadingSceneManager : MonoBehaviour
    {
        public static LoadingSceneManager Instance { get; private set; }

        /// <summary>
        /// When true, the next auth check shows ChooseLoginPopup instead of auto-continuing
        /// as guest, then resets itself. Set by the "Test kick and login" cheat so the login
        /// popup (normally skipped — boot auto-guests) can be exercised once.
        /// </summary>
        public static bool ForceShowChooseLoginOnce;

        private bool isTest = true;
        
        public RectTransform safeZone;

        [SerializeField] private Canvas gamePlayCanvas;
        [SerializeField] private RectTransform bannerAdholder;

        private CancellationTokenSource _lifetimeCts = new CancellationTokenSource();
        private CancellationTokenSource _bannerOffsetCts;

        private void Awake()
        {
            StartupTimer.Log("LoadingSceneManager.Awake");
            Instance = this;
        }

        void Start()
        {
            StartupTimer.Log("LoadingSceneManager.Start");
            AdsManager.OnBannerVisibilityChanged += OnBannerVisibilityChanged;
            BootAsync().Forget();
        }

        private void OnEnable()
        {
            FunnelTrackingService.Instance.SetSceneName("loading_scene");
        }

        /// <summary>
        /// Lets Unity render the loading screen BEFORE any boot work starts.
        ///
        /// Everything below (MeditationManager preload, then the whole PreloadAndNavigateAsync
        /// chain) is effectively synchronous — none of the Setup*/InitAsync methods await
        /// anything, so `await` on them never ends the frame. Kicking that chain off directly
        /// from Start() meant ~2s of work ran inside the very first frame, and Unity can't draw
        /// until Update returns: the loading UI stayed invisible for 2-3s after the splash
        /// disappeared even though the logs showed boot progressing normally.
        ///
        /// Two frames: the first ends the frame Start() runs in (which draws the loading UI),
        /// the second guarantees that frame was actually presented before we block again.
        /// </summary>
        private async UniTaskVoid BootAsync()
        {
            try
            {
                // Funnel tracking must exist before every other service so no boot step is
                // missed — created first, before even the loading-UI frames are yielded.
                StartupTimer.Log("Init funnel tracking service");
                FunnelTrackingService.Init();

                await UniTask.Yield(PlayerLoopTiming.Update, _lifetimeCts.Token);
                await UniTask.Yield(PlayerLoopTiming.Update, _lifetimeCts.Token);
                StartupTimer.Log("Loading UI rendered — begin boot");

                // Create all service
                MeditationManager.Instance.SyncUserStats();
                PreloadAndNavigateAsync().Forget();
       
            }
            catch (Exception e)
            {
                LogManager.LogError($"BootAsync Error: {e.Message}" );
                AutoBugReporter.ReportError("BootAsync", e);

            }
        }

        /// <summary>
        /// Ends the current frame so Unity renders (and the loading animation advances) before
        /// the next boot step blocks the main thread again. See <see cref="BootAsync"/> for why
        /// the awaits inside the boot chain don't do this on their own.
        /// </summary>
        private UniTask BootYield() => UniTask.Yield(PlayerLoopTiming.Update, _lifetimeCts.Token);

        private void OnDestroy()
        {
            AdsManager.OnBannerVisibilityChanged -= OnBannerVisibilityChanged;
            _lifetimeCts?.Cancel();
            _bannerOffsetCts?.Cancel();
        }

        private void OnBannerVisibilityChanged(bool visible, float bannerHeightPx)
        {
            _bannerOffsetCts?.Cancel();
            _bannerOffsetCts = null;

            bannerAdholder.gameObject.SetActive(visible);
            LogManager.Log($"[BannerOffset] OnBannerVisibilityChanged visible={visible} bannerHeightPx={bannerHeightPx} Screen=({Screen.width}x{Screen.height})");

            if (!visible)
            {
                ApplyBannerCanvasHeight(0f);
                return;
            }

            var canvas = safeZone.GetComponentInParent<Canvas>();
            var scaleFactor = canvas != null ? canvas.scaleFactor : 1f;
            var density = MaxSdkUtils.GetScreenDensity();
            var screenWidthDp = Screen.width / density;
            var adaptiveHeightDp = MaxSdkUtils.GetAdaptiveBannerHeight(screenWidthDp);
            var resolvedHeightPx = (adaptiveHeightDp > 0f) ? adaptiveHeightDp * density : (bannerHeightPx > 0f ? bannerHeightPx : 100f);
            var safeAreaBottomPx = Screen.safeArea.y;
            var totalOffsetPx = resolvedHeightPx + safeAreaBottomPx;
            var initialCanvasHeight = totalOffsetPx / scaleFactor;
            LogManager.Log($"[BannerOffset] Initial estimate — scaleFactor={scaleFactor:F3} density={density:F3} screenWidthDp={screenWidthDp:F0} adaptiveHeightDp={adaptiveHeightDp:F1} resolvedHeightPx={resolvedHeightPx:F1} safeAreaBottomPx={safeAreaBottomPx:F0} => canvasHeight={initialCanvasHeight:F2}");
            ApplyBannerCanvasHeight(initialCanvasHeight);

            _bannerOffsetCts = new CancellationTokenSource();
            PollBannerPositionAsync(scaleFactor, _bannerOffsetCts.Token).Forget();
        }

        // Polls MaxSdk.GetBannerLayout() until the banner height stabilizes, then
        // applies the exact canvas offset: bannerHeight*density + safeArea.y.
        // Using layout.height directly avoids the Screen.height vs MaxSdk coordinate-origin
        // mismatch that caused under-offset on Android and over-offset on iOS.
        private async UniTaskVoid PollBannerPositionAsync(float scaleFactor, CancellationToken token)
        {
            var density = MaxSdkUtils.GetScreenDensity();
            LogManager.Log($"[BannerOffset] PollBannerPosition start — scaleFactor={scaleFactor:F3} density={density:F3} Screen.height={Screen.height}");
            float lastLayoutWidth = -1f;
            float elapsed = 0f;

            bool gotValidLayout = false;
            try
            {
                while (elapsed < 1.2f)
                {
                    await UniTask.Delay(50, cancellationToken: token);
                    elapsed += 0.05f;

                    if (AdsManager.Instance == null) continue;
                    var layout = AdsManager.Instance.GetBannerLayout();
                    if (layout.width <= 0f)
                    {
                        if (elapsed < 0.11f) // log first two attempts only to avoid spam
                            LogManager.Log($"[BannerOffset] t={elapsed:F2}s layout not ready (width={layout.width})");
                        continue;
                    }
                    gotValidLayout = true;
                    if (Mathf.Approximately(layout.width, lastLayoutWidth)) continue;

                    lastLayoutWidth = layout.width;
                    var adaptiveHeightDp = MaxSdkUtils.GetAdaptiveBannerHeight(layout.width);
                    var bannerHeightPx = adaptiveHeightDp * density;
                    var safeAreaBottomPx = Screen.safeArea.y;
                    var totalOffsetPx = bannerHeightPx + safeAreaBottomPx;
                    var canvasHeight = totalOffsetPx / scaleFactor;
                    LogManager.Log($"[BannerOffset] t={elapsed:F2}s layout=({layout.x},{layout.y} {layout.width}x{layout.height}pts) " +
                                   $"adaptiveHeightDp={adaptiveHeightDp:F1} bannerHeightPx={bannerHeightPx:F1}px safeAreaBottomPx={safeAreaBottomPx:F1}px => canvasHeight={canvasHeight:F2}");
                    ApplyBannerCanvasHeight(canvasHeight);
                }
            }
            catch (OperationCanceledException ex)
            {
                LogManager.LogError($"LoadingSceneManager.PollBannerPositionAsync Error: {ex.Message}");
                return; // superseded by a newer banner-visibility change or shutdown
            }

            if (!gotValidLayout)
                LogManager.LogWarning($"[BannerOffset] Poll ended without a valid layout — GetBannerLayout() always returned height<=0. Using initial estimate only.");
            LogManager.Log($"[BannerOffset] Poll done — final canvasHeight={safeZone.offsetMin.y:F2}");
        }

        private void ApplyBannerCanvasHeight(float canvasHeight)
        {
            LogManager.Log($"[BannerOffset] ApplyBannerCanvasHeight={canvasHeight:F2} (safeZone.offsetMin.y before={safeZone.offsetMin.y:F2} bannerAdholder.sizeDelta.y before={bannerAdholder.sizeDelta.y:F2})");
            var offsetMin = safeZone.offsetMin;
            offsetMin.y = canvasHeight;
            safeZone.offsetMin = offsetMin;
            var sizeDelta = bannerAdholder.sizeDelta;
            sizeDelta.y = canvasHeight;
            bannerAdholder.sizeDelta = sizeDelta;
        }

        /// <summary>
        /// Full sign-out reset: clears all PlayerPrefs, hides all scene prefabs and
        /// popups, then re-activates the LoadingScene so the login flow restarts.
        /// Called by AuthManager.Kick() — safe to call on an inactive GameObject.
        /// </summary>
        public void RestartLoginFlow()
        {
            LogManager.Log("[LoadingSceneManager] RestartLoginFlow – clearing state and restarting.");

            // Clear in-memory state of all persistent singletons BEFORE wiping saved data.
            // Without this, CreateGuestAccount() finds _guestName still set and returns
            // "Guest account already exists" even though PlayerPrefs are clean.
            UserService.Instance?.ClearUserData();
            UserService.Instance?.ResetTutorialState();
            BalancesManager.Instance?.ResetState();
            AvatarManager.Instance?.ResetState();
            AchievementManager.Instance?.ResetState();
            SpiritLevelManager.Instance?.ClearData();
            FishTankManager.Instance?.ClearData();
            FishManager.Instance?.ClearData();
            LandscapeManager.Instance?.ClearData();
            StreakManager.Instance?.ClearData();
            LeaderboardManager.Instance?.ResetState();
            DailyManager.Instance?.ClearData();
            Spiro.Quest.QuestManager.Instance?.ClearData();
            MeditationManager.Instance.ResetState();
            MeditationManager.Instance.PreloadAll();
            PopupChooseMode.ResetSessionState();
            HomeSceneManager.ClearPendingReopenChooseMode();
            DataManager.Instance.Initialize();
            CheatManager.SetCheatData(new CheatMeditation());
            
            MeditationManager.Instance.ApplyServerPlaytimeData(0f);
            UserService.Instance?.ApplyServerTutorialData(0, 0);
            SpiritLevelManager.Instance?.ClearData();

            // Clear all persisted data (credentials, settings, game state).
            // Subscription state is tied to the game account and must be cleared on sign-out.
            SaveManager.DeleteAll();
            SaveManager.Flush();

            // Reset Tutorial Progress for fresh onboarding flow on sign-out
            Spiro.Tutorial.NewFlow.TutorialSystem.ResetTutorialProgress();
            PlayerPrefs.DeleteKey("TutorialV2_Completed");
            PlayerPrefs.DeleteKey("NewTutorial_CurrentModule");
            PlayerPrefs.DeleteKey("NewTutorial_TankIndex");
            PlayerPrefs.Save();
            // Reset the pack-purchase cache (meditation_pack "bought today" state) too. It's a
            // session-long static that RestartLoginFlow otherwise leaves untouched (unlike the
            // managers reset above), and the boot init that reloads it (SetupShopServices) is not
            // re-run here. Must run AFTER DeleteAll so it reloads the cleared (not-bought) value —
            // otherwise the previous account's "bought" bool survives into the next login (guest or
            // account) and keeps the pack hidden. A returning account's real state is then pulled by
            // ServerBackup.LoadFromServerAsync; a fresh guest correctly starts not-bought.
            PackPurchaseService.ResetState();

            // DeleteAll() above wipes the persisted cheat server URL, but ServerApiCall.BaseUrl is
            // a live in-memory field that DeleteAll() can't reach (RestartLoginFlow reuses the
            // existing ServerApiCall singleton instead of re-running InitAsync). Without this, a
            // "Change Server" cheat followed by a normal logout would keep talking to the cheat
            // server until the app was fully restarted.
            ServerApiCall.ClearCheatServerUrl();

            // Stop music while on the loading/login screen; it resumes on next HomeScene visit
            AudioController.Instance?.StopHomeMusicForLoading();

            // Hide all popups and deactivate all scene prefabs
            PopupManager.Instance?.HideAll();
            ScenePrefabNavigator.Instance?.DeactivateAll();

            // DeactivateAll() clears CurrentScene without firing a screen_view — without this,
            // anything logged during the ~2s re-login delay (RestartLoginSequenceAsync) would stay
            // mislabeled under whatever scene the user was on when they logged out.
            AnalyticsManager.Instance?.LogScreen("WaitingLogin");

            // Hide the TabBar while the loading screen is shown
            if (TabBarController.Instance != null)
                TabBarController.Instance.SetVisible(false);

            // Hide the banner immediately on logout; it will only reappear after the
            // user logs in again and LoadTabBarAndNavigate calls SetReadyToShowBanner(true).
            AdsManager.Instance?.HideBannerOnLogout();

            // Re-activate this loading screen and restart the auth sequence
            gameObject.SetActive(true);
            _lifetimeCts?.Cancel();
            _bannerOffsetCts?.Cancel();
            _lifetimeCts = new CancellationTokenSource();
            RestartLoginSequenceAsync(_lifetimeCts.Token).Forget();
        }

        private async UniTask RestartLoginSequenceAsync(CancellationToken token)
        {
            try
            {
                if (Spiro.Shared.RemoteConfigService.Instance != null
                    && !Spiro.Shared.RemoteConfigService.Instance.IsInitialized)
                {
                    await Spiro.Shared.RemoteConfigService.Instance.InitAsync();
                    Spiro.Tutorial.NewFlow.TutorialSystem.Instance.ApplyRemoteFlow(
                        Spiro.Shared.RemoteConfigService.Instance.GetFtueFlowId());
                }
                await UniTask.Delay(2000, cancellationToken: token); // brief loading display before showing popup
                bool autoGuest = Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow && string.IsNullOrEmpty(SaveManager.Get<UserCredentialsSaveData>().guestName);
                await CheckAuthAndNavigateAsync(fromTutorialV2: autoGuest);
            }
            catch (OperationCanceledException ex)
            {
                LogManager.LogError($"LoadingSceneManager.RestartLoginSequenceAsync Error: {ex.Message}");
                // superseded by another RestartLoginFlow call
            }
        }

        /// <summary>
        /// Creates the AvatarManager singleton that stores and broadcasts avatar data.
        /// Must be created before any scene prefab is preloaded so that AvatarRenderer
        /// components can find Instance in their Start() method.
        /// </summary>
        private async UniTask SetupAvatarManager()
        {
            var avatarManager = new AvatarManager();
            await avatarManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] AvatarManager created.");
        }

        /// <summary>
        /// Creates GoogleLoginService (bypass-mode only) and AuthManager singletons.
        /// Must be called after SetupServerManagers().
        /// </summary>
        private async UniTask SetupAuthManagers()
        {
            var googleLoginService = new GoogleLoginService();
            await googleLoginService.InitAsync();
            LogManager.Log("[LoadingSceneManager] GoogleLoginService created.");

#if !UNITY_ANDROID || UNITY_EDITOR
            var appleLoginService = new AppleLoginService();
            await appleLoginService.InitAsync();
            LogManager.Log("[LoadingSceneManager] AppleLoginService created.");
#endif

            var authManager = new AuthManager();
            await authManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] AuthManager created.");
        }

        private async UniTask SetupRemoteConfigManager()
        {
            var remoteConfigService = new Spiro.Shared.RemoteConfigService();
            remoteConfigService.LoadDefaults();
            // Only brand-new installs without an assigned FTUE flow need to wait on Firebase
            // Remote Config before entering the first screen; returning users initialize and
            // fetch Remote Config for the next session in the background after Home is shown.
            if (Spiro.Tutorial.NewFlow.TutorialSystem.NeedsRemoteFlowAssignment())
            {
                await remoteConfigService.InitAsync();
            }
            LogManager.Log("[LoadingSceneManager] RemoteConfigService created.");
        }

        /// <summary>
        /// Create UserService, ServerApiCall, and ServerBackup singletons that must
        /// persist for the entire session.
        /// UserService is created first so ServerApiCall can reference it immediately.
        /// ServerBackup is created last so it can reference all other singletons.
        /// </summary>
        private async UniTask SetupServerManagers()
        {
            var userService = new UserService();
            await userService.InitAsync();
            LogManager.Log("[LoadingSceneManager] UserService created.");

            var serverApiCall = new ServerApiCall();
            // Fire-and-forget initialization (loads device-ID, triggers first login).
            // We do NOT await – the loading splash gives enough time.
            serverApiCall.InitAsync().Forget();
            LogManager.Log("[LoadingSceneManager] ServerApiCall created.");

            var serverBackup = new ServerBackup();
            await serverBackup.InitAsync();
            LogManager.Log("[LoadingSceneManager] ServerBackup created.");
        }

        /// <summary>
        /// Creates the BalancesManager singleton that tracks diamond / starcore / spiritpoint
        /// balances for the entire session. Must be created here (before any scene prefab
        /// is preloaded or activated) so that:
        ///   • TokenDisplay components on ANY scene immediately see the correct balance.
        ///   • ShopManager.AddTokens() and Deduct() work from the moment the app starts.
        ///   • Balance data is loaded from PlayerPrefs exactly once at boot.
        /// </summary>
        private async UniTask SetupBalancesManager()
        {
            var balancesManager = new BalancesManager();
            await balancesManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] BalancesManager created.");
        }

        private async UniTask SetupSpiritLevelManager()
        {
            var spiritLevelManager = new SpiritLevelManager();
            await spiritLevelManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] SpiritLevelManager created.");
        }

        private async UniTask SetupAchievementManager()
        {
            var achievementManager = new AchievementManager();
            await achievementManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] AchievementManager created.");
        }

        /// <summary>
        /// Creates the StreakManager singleton that brokers all
        /// communication between the UI layer and the gameplay scenes (Decor/Meditate/RandomFishTank).
        /// Must be created before any scene prefab is preloaded so the service is
        /// available the moment the first game screen activates.
        /// </summary>
        private async UniTask SetupMeditationService()
        {
            var streakManager = new StreakManager();
            await streakManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] StreakManager created.");
        }

        private async UniTask SetupDailyManager()
        {
            var dailyManager = new DailyManager();
            await dailyManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] DailyManager created.");
        }

        private async UniTask SetupQuestManager()
        {
            if (!AppConfig.EnableQuestSystem) return;
            var questManager = new Spiro.Quest.QuestManager();
            await questManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] QuestManager created.");
        }

        private void SetupNotificationManager()
        {
            var notificationManager = new NotificationManager();
            notificationManager.InitAsync().ContinueWith(() => notificationManager.Initialize()).Forget();
            LogManager.Log("[LoadingSceneManager] NotificationManager created.");
        }

        private void SetupAudioDownloadService()
        {
            var audioDownloadService = new AudioDownloadService();
            audioDownloadService.InitAsync().Forget();
            LogManager.Log("[LoadingSceneManager] AudioDownloadService created.");
            InitializeAudioDownloadServiceAsync(audioDownloadService).Forget();
        }

        // Scans already-downloaded tracks at boot so AudioController's song list includes them
        // from the first launch — otherwise they only appear after MusicPopup calls Initialize().
        // Fire-and-forget: Initialize() fetches the audio config from the API first; AudioController
        // picks up the result via OnDownloadedTracksChanged (or its IsInitialized check in
        // InitHomeMusic) whenever it finishes.
        private async UniTaskVoid InitializeAudioDownloadServiceAsync(AudioDownloadService service)
        {
            try
            {
                await service.Initialize();
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[LoadingSceneManager] AudioDownloadService.Initialize failed: {ex}");
                AutoBugReporter.ReportError("LoadingSceneManager.InitializeAudioDownloadServiceAsync", ex);
            }
        }

        private void SetupPedestalManager()
        {
            if (GameObject.Find("PedestalManager") != null) return; // already exists

            var prefab = ResourcesLoader.LoadPrefab(ResourcesPath.Prefab.PedestalManager);
            if (prefab == null)
            {
                LogManager.LogWarning(
                    $"[LoadingSceneManager] PedestalManager prefab not found at Resources/{ResourcesPath.Prefab.PedestalManager}.");
                return;
            }

            var go = Instantiate(prefab);
            go.name = "PedestalManager";
            LogManager.Log("[LoadingSceneManager] PedestalManager loaded and active.");
        }

        /// <summary>
        /// Creates a single persistent FishBoidManager shared by DecorScene, MeditateScene,
        /// and RandomFishTankScene, instead of each scene prefab embedding its own copy.
        /// It stays inactive (idle) between gameplay scenes — each scene's own manager
        /// (Decor/MeditateController/RandomFishTank/FeedingScene) drives it via
        /// EnterScene()/LeaveScene() from its OnEnable/OnDisable. Uses DontDestroyOnLoad in its
        /// own Awake(), so it survives scene transitions automatically.
        /// </summary>
        private void SetupFishBoidManager()
        {
            
            if (GameObject.Find("FishBoidManager") == null)
            {
                var go = new GameObject("FishBoidManager");
                go.AddComponent<FishBoidManager>();
                LogManager.Log("[LoadingSceneManager] FishBoidManager created.");
            }
        }

        /// <summary>
        /// Creates ShopManager, ShopAdsManager, and SubscriptionService before any scene
        /// prefab is pre-loaded, so downstream managers can rely on them immediately.
        /// </summary>
        private async UniTask SetupShopManagers()
        {
            var shopManager = new ShopManager();
            await shopManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] ShopManager created.");

            var shopAdsManager = new ShopAdsManager();
            await shopAdsManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] ShopAdsManager created.");

            var subscriptionService = new SubscriptionService();
            await subscriptionService.InitAsync();
            LogManager.Log("[LoadingSceneManager] SubscriptionService created.");

            // FishTankManager is created before SubscriptionService (SetupInventoryManagers runs
            // first), so it can only subscribe to subscription changes now. This lets it trim the
            // active fish tanks back down to the free limit the instant a subscription lapses.
            FishTankManager.Instance?.BindSubscriptionChanges();

            // Kick off real IAP init fully in the background (fire-and-forget, like AdsManager
            // below) – Home does NOT wait on this. Purchase calls safely return false until
            // ready, and prices/subscription perks already come from cached local save data,
            // not live IAP state, so blocking the splash on a slow store connection isn't
            // worth the multi-second hang it causes on some devices. SubscriptionService
            // listens for PurchaseManager.OnInitialized to trigger the first subscription
            // reconciliation, so it must exist before Initialize() is called.
            PurchaseManager.Initialize(10f).Forget();

            // Load pack-purchase state from prefs immediately (synchronous),
            // then pull the authoritative value from the server in the background.
            PackPurchaseService.LoadFromPrefs();
            _ = PackPurchaseService.SyncFromServer();

            // Load Manual meditation config from prefs (synchronous),
            // then pull the authoritative value from the server in the background.
            ManualConfigService.LoadFromPrefs();
            _ = ManualConfigService.SyncFromServer();
        }

        /// <summary>
        /// Creates all singleton inventory / service managers that need to survive
        /// for the entire session.
        ///
        /// Order matters:
        ///   1. FishTankManager  — referenced by FishManager and LandscapeManager sort logic
        ///   2. FishManager      — depends on FishTankManager.RarityOrder
        ///   3. LandscapeManager — depends on FishTankManager.RarityOrder
        ///   4. FirstGiftService — depends on FishTankManager
        /// </summary>
        private async UniTask SetupInventoryManagers()
        {
            var fishTankManager = new FishTankManager();
            await fishTankManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] FishTankManager created.");

            var fishManager = new FishManager();
            await fishManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] FishManager created.");

            var landscapeManager = new LandscapeManager();
            await landscapeManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] LandscapeManager created.");

            // FishManager owns the equipped state (FishData.fishTankId), so each tank's listFish is
            // only rebuildable once it has loaded — this repairs duplicate/stale ids left in
            // listFish by older builds and pushes the corrected lists to the server.
            fishTankManager.ReconcileFishAssignments();

            AchievementManager.Instance?.UpdatePersonalBestsInternal();

            var firstGiftService = new FirstGiftService();
            await firstGiftService.InitAsync();
            LogManager.Log("[LoadingSceneManager] FirstGiftService created.");

            if (UserService.Instance != null && UserService.Instance.PendingInventoryReset)
                ResetInventoryToDefault();
        }

        private void ResetInventoryToDefault()
        {
            var fishManager     = FishManager.Instance;
            var tankManager     = FishTankManager.Instance;
            var landscapeManager = LandscapeManager.Instance;

            if (fishManager != null)
            {
                foreach (var fish in fishManager.GetFishes())
                    if (fish.fishTankId != -1)
                        fishManager.RemoveFishTank(fish.id);
            }

            if (landscapeManager != null)
            {
                foreach (var landscape in landscapeManager.GetLandscapes())
                    if (landscape.fishTankId != -1)
                        landscapeManager.RemoveFishTank(landscape.id);
            }

            if (tankManager != null)
            {
                foreach (var tank in tankManager.GetFishTanks())
                {
                    tank.curDecorSlot = 0;
                    tank.listFish?.Clear();
                    if (tank.listLandscape != null)
                        for (int i = 0; i < tank.listLandscape.Count; i++)
                            tank.listLandscape[i] = -1;
                }
                tankManager.Save(emitEvent: false, isPushToServer: false);
            }

            LogManager.Log("[LoadingSceneManager] ResetInventoryToDefault: fish/landscape removed from tanks, all tanks deactivated.");
        }

        /// <summary>
        /// Check PlayerPrefs for stored credentials and route accordingly:
        ///   • Credentials OK              → load TabBar and navigate to HomeScene
        ///   • No credentials, post-tutorial (<paramref name="fromTutorialV2"/>) → auto-guest, skip popup
        ///   • No credentials, any other boot → show ChooseLoginPopup (callbacks navigate when done)
        /// Server bypass: no IsInitialized / kick checks needed.
        /// </summary>
        /// <param name="fromTutorialV2">True when invoked right after TutorialV2 completes
        /// (via <see cref="ContinueLoginFlow"/>). In that case a brand-new user is auto-guested
        /// instead of being shown ChooseLoginPopup.</param>
        private async UniTask CheckAuthAndNavigateAsync(bool fromTutorialV2 = false)
        {
            try
            {
                StartupTimer.Log("Check auth state");
                // "WaitingLogin" was already logged right after AppOpen (top of
                // PreloadAndNavigateAsync) — it's still the current screen at this point, covering
                // ChooseLoginPopup and auto-guest login too, whatever the outcome below.

                if (Spiro.Tutorial.NewFlow.TutorialSystem.IsPendingLogin)
                {
                    StartupTimer.Log("Pending login after tutorial — show ChooseLoginPopup");
                    PopupManager.Instance.ShowChooseLogin(
                        onAccountChosen: () =>
                        {
                            Spiro.Tutorial.NewFlow.TutorialSystem.IsPendingLogin = false;
                            FtueV4StepAnalytics.TrackChooseLoginChoice(FtueV3Interaction.Account);
                            StartupTimer.Log("User chose account login");
                            LoadTabBarAndNavigateAsync(forceLeaderboardFetch: true).Forget();
                        },
                        onGuestChosen: () =>
                        {
                            Spiro.Tutorial.NewFlow.TutorialSystem.IsPendingLogin = false;
                            FtueV4StepAnalytics.TrackChooseLoginChoice(FtueV3Interaction.Guest);
                            StartupTimer.Log("User chose guest login");
                            LoadTabBarAndNavigateAsync(forceLeaderboardFetch: true).Forget();
                        },
                        source: "ftue_pending_login",
                        showCloseButton: false,
                        onClose: () =>
                        {
                            Spiro.Tutorial.NewFlow.TutorialSystem.IsPendingLogin = false;
                            FtueV4StepAnalytics.TrackChooseLoginChoice(FtueV3Interaction.CloseLogin);
                            StartupTimer.Log("User closed login popup — continue as guest");
                            LoadTabBarAndNavigateAsync().Forget();
                        }
                    );
                    // ftue_v4 step 28 again: the user quit the app on ChooseLogin last time.
                    FtueV4StepAnalytics.TrackChooseLoginShown(pendingLogin: true);
                    return; // navigation deferred to popup callbacks
                }

                string guestName = SaveManager.Get<UserCredentialsSaveData>().guestName ?? "";

                if (string.IsNullOrEmpty(guestName))
                {
                    if (ForceShowChooseLoginOnce)
                    {
                        // "Test kick and login" cheat: show the popup once so the
                        // account-vs-guest choice can be exercised despite the auto-guest boot.
                        ForceShowChooseLoginOnce = false;
                        StartupTimer.Log("Show choose-login popup (forced once)");
                        PopupManager.Instance.ShowChooseLogin(
                            onAccountChosen: () =>
                            {
                                StartupTimer.Log("User chose account login");
                                LoadTabBarAndNavigateAsync(forceLeaderboardFetch: true).Forget();
                            },
                            onGuestChosen: () =>
                            {
                                StartupTimer.Log("User chose guest login");
                                LoadTabBarAndNavigateAsync(forceLeaderboardFetch: true).Forget();
                            },
                            source: "cheat_test_kick_and_login"
                        );
                        return; // navigation deferred to popup callbacks
                    }

                    if (fromTutorialV2)
                    {
                        StartupTimer.Log("Auto-guest after tutorial V2");
                        Spiro.Login.ChooseLoginPopup.PerformGuestLogin();
                        LoadTabBarAndNavigateAsync(forceLeaderboardFetch: true).Forget();
                        return;
                    }

                    // Any other no-credentials boot (e.g. after sign-out): let the user choose
                    // account vs guest. Either choice navigates to Home via the callbacks.
                    StartupTimer.Log("Show choose-login popup (no credentials)");
                    PopupManager.Instance.ShowChooseLogin(
                        onAccountChosen: () =>
                        {
                            StartupTimer.Log("User chose account login");
                            LoadTabBarAndNavigateAsync(forceLeaderboardFetch: true).Forget();
                        },
                        onGuestChosen: () =>
                        {
                            StartupTimer.Log("User chose guest login");
                            LoadTabBarAndNavigateAsync(forceLeaderboardFetch: true).Forget();
                        },
                        source: "no_credentials"
                    );
                    return; // navigation deferred to popup callbacks
                }

                StartupTimer.Log("Existing credentials found — skip login popup");
                await LoadTabBarAndNavigateAsync();
            }
            catch (Exception ex)
            {
                LogManager.LogError($"CheckAuthAndNavigateAsync Error: {ex.Message}");
                AutoBugReporter.ReportError("CheckAuthAndNavigateAsync", ex);
            }
        }

        /// <param name="forceLeaderboardFetch">True when the user just logged in by explicitly
        /// choosing guest or account — forces one leaderboard fetch that bypasses the 2-minute
        /// throttle so the freshly-signed-in account always gets live data. The cached-credentials
        /// boot path leaves it false so a quick app reopen stays throttled.</param>
        private async UniTask LoadTabBarAndNavigateAsync(bool forceLeaderboardFetch = false)
        {
            try
            {
                StartupTimer.Log("Load tab bar and navigate to home");

                // Give the first gift (1 common fish tank) to new users on their first login.
                FirstGiftService.Instance?.TryGiveFirstGift();

                // Login is confirmed at this point — check/claim the pre-registration
                // reward now if the tutorial is already done (returning users); if not,
                // PreRegistrationRewardService's TutorialTrigger listener catches it later.
                PreRegistrationRewardService.Instance?.TryCheckAndClaim();

                // FoundingFlow: once (after the first online session), decide the FoundingFlow reward.
                // For linked accounts (Google/Apple) this asks the server whether the account
                // qualifies and grants it locally if so; guests can't qualify and just latch the flag.
                // Self-gated so it runs at most once (see AchievementManager.CheckFoundingFlowAsync).
                _ = AchievementManager.Instance?.CheckFoundingFlowAsync();

                // Self-heal a lost/reset local achievement save: normal boot never pulls achievements,
                // so a device that seeded defaults from an empty save would otherwise push those
                // defaults over a populated server record on a later launch. This pulls + reconciles
                // once — but only when this session actually seeded from empty (self-gated inside);
                // for a fresh guest or an account that just restored, the flag is already cleared and
                // this is a no-op. Login is confirmed here, so ServerApiCall can authenticate.
                _ = AchievementManager.Instance?.ReconcileFromServerIfSeededEmptyAsync();

                // Re-fetch audio config if Initialize() ran before the user had credentials
                // (first-launch race: Initialize fires before login, MakeSureAuthenticate returns
                // NotAuthenticated, leaving _audioConfig empty for the whole session).
                AudioDownloadService.Instance?.RefreshConfig().Forget();

                // Clear any stale background cache / decor state so the home scene always
                // renders the correct background for whoever just logged in or registered.
                MeditationManager.Instance.RefreshBackgroundForNewUser();
                BackgroundAnimation.Instance?.PlayBackground();
                AdsManager.Instance?.RefreshBannerForNewLogin();

                // Re-verify subscription/premium against the server for whoever just logged in.
                // This path runs on every login (guest, Google, Apple, or a returning user's boot
                // with cached credentials) — not just the EventKey.UserLogin event some of those
                // paths already fire — so AdsManager (and every other SubscriptionService
                // consumer) always ends up reflecting the CURRENT account, even after an account
                // switch. Fire-and-forget: RefreshBannerForNewLogin above already set a correct
                // best-effort banner state from cache; this corrects it via
                // UpdateSubscription/UpdateIsPremium as soon as the server responds.
                SubscriptionService.Instance?.RefreshAllAsync().Forget();

                // Fetch the shared leaderboard data (also feeds the Achievements rank records) for
                // whoever just logged in. Runs on every login — boot AND account switch (this path
                // re-runs on re-login, while the boot-only preload block does not) — so a fresh
                // account never shows the previous one's cached rows. The LeaderboardManager's 120s
                // loop keeps it fresh afterwards. Fire-and-forget: the screen renders cached data and
                // repaints when this fetch fires its refresh events.
                _ = LeaderboardManager.Instance?.FetchSharedDataAsync(forceLeaderboardFetch);

                // Reuse the existing TabBar singleton if already instantiated (e.g. after sign-out restart)
                if (TabBarController.Instance != null)
                {
                    TabBarController.Instance.SetVisible(true);
                    LogManager.Log("[LoadingSceneManager] TabBar re-activated (already exists).");
                }
                else
                {
                    var tabBarPrefab = ResourcesLoader.LoadPrefab(ResourcesPath.Prefab.TabBar);
                    if (tabBarPrefab != null)
                    {
                        var tabBar = Instantiate(tabBarPrefab, safeZone);
                        tabBar.name = "TabBar";
                        if (tabBar.transform is RectTransform tabBarRt)
                        {
                            tabBarRt.localScale = Vector3.one;
                            tabBarRt.anchorMin = Vector2.zero;
                            tabBarRt.anchorMax = Vector2.one;
                            tabBarRt.offsetMin = Vector2.zero;
                            tabBarRt.offsetMax = Vector2.zero;
                        }
                        LogManager.Log("[LoadingSceneManager] TabBar loaded and active.");
                    }
                    else
                    {
                        LogManager.LogWarning($"[LoadingSceneManager] TabBar prefab not found at Resources/{ResourcesPath.Prefab.TabBar}.");
                    }
                }

                // Re-run notification setup in case this is a re-login (settings may have changed)
                NotificationManager.Instance?.SetupAll().Forget();

                if (NewTutorialManager.ShouldRunModuleA())
                {
                    StartupTimer.Log("Intercept login for New Tutorial Flow");
                    gameObject.SetActive(false);
                    if (GameNavigationService.Instance != null)
                    {
                        GameNavigationService.Instance.ShowMeditationScreenForTutorialV2();
                    }
                    else
                    {
                        ScenePrefabNavigator.Instance?.NavigateTo("MeditateScene");
                    }
                    PreloadRemainingScenesInBackgroundAsync(_lifetimeCts.Token).Forget();
                    return;
                }

                StartupTimer.Log("Navigate to HomeScene");
                ScenePrefabNavigator.Instance.NavigateTo("HomeScene", false);
                // Keep the banner hidden during onboarding; only reveal it once the main tutorial is
                // done. New users get it later, when TutorialMainState flips to Done (see the
                // UserService.TutorialMainState setter). Returning/skip users are already Done here.
                // The not-done branch actively hides too, because this runs on account switch as well
                // as boot: logging into a NEW account from Settings starts its tutorial while
                // _readyToShowBanner is still true (and the banner shown) from the previous account —
                // that path doesn't go through RestartLoginFlow/HideBannerOnLogout, so without this
                // the onboarding banner would stay visible. HideBannerForOnboarding hides now but,
                // unlike HideBannerOnLogout, keeps the queued reveal so the TutorialMainState setter
                // shows it on completion — matching the fresh-boot new-user flow.
                // An ftue_v3 user can reach TutorialMainState.Done at the inventory TutorialPopup step
                // yet still have the flow running (notification → login steps). On a resume in that
                // window keep the banner hidden — it's revealed only at the flow's real end
                // (step_index 30 Done) via NewTutorialManager.MarkFlowCompleted.
                if (UserService.Instance != null
                    && UserService.Instance.TutorialMainState == TutorialMainState.Done
                    && !NewTutorialManager.IsFlowActive())
                {
                    AdsManager.Instance?.SetReadyToShowBanner(true);
                }
                else
                {
                    AdsManager.Instance?.HideBannerForOnboarding();
                    // Onboarding is about to run: its decorate step guides dropping a Landscape, so
                    // force the decorate screen's remembered tab back to Landscape. This field survives
                    // an account switch from Settings (that path skips RestartLoginFlow/ResetState), so
                    // a previous session left on the Fish tab would otherwise open the tutorial there.
                    MeditationManager.Instance?.ResetDecorToggleToDefault();
                }
                gameObject.SetActive(false);

                // Resumes TesterHelper's push loop if a Tester Mode soak test was left running (it
                // survives logout/re-login by design — see docs/tester_mode.md). No-op when
                // Tester Mode was never started or has since been toggled off.
                Spiro.Cheat.TesterHelper.ResumeIfActive();

                StartupTimer.Log("Home ready — login success");
                PreloadRemainingScenesInBackgroundAsync(_lifetimeCts.Token).Forget();
            }
            catch (Exception ex)
            {
                LogManager.LogError($"LoadingSceneManager.LoadTabBarAndNavigateAsync Error: {ex.Message}");
                AutoBugReporter.ReportError("LoadTabBarAndNavigateAsync", ex);
            }
        }

        /// <summary>
        /// Loads language data/fonts from Resources and subscribes to TMP's global text-changed
        /// event. Synchronous and local-only (no server round trip) — see docs/localization.md.
        /// </summary>
        private void SetupLocalizationService()
        {
            LocalizationService.LoadFromPrefs();
            LogManager.Log("[LoadingSceneManager] LocalizationService loaded.");
        }

        private void CreateSceneInfrastructure()
        {
            var cam = Camera.main;
            if (cam)
            {
                cam.transform.position = new Vector3(0f, 0f, -10f);
                cam.orthographicSize = 9.6f;
                CameraBounds.Initialize(cam);
            }

            if (!gamePlayCanvas)
            {
                LogManager.LogError("[LoadingSceneManager] GamePlayCanvas is not assigned.");
                return;
            }

            var worldLayerGO = new GameObject("WorldLayer");
            var rt = worldLayerGO.AddComponent<RectTransform>();
            rt.SetParent(gamePlayCanvas.transform, false);
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0f, 0f);
            rt.sizeDelta = Vector2.zero;
            rt.anchoredPosition = Vector2.zero;

            WorldLayerProvider.Set(worldLayerGO.transform);
        }

        /// <summary>
        /// During the loading delay pre-instantiates every scene prefab (hidden),
        /// then calls CheckAuthAndNavigate to decide whether to show the login popup
        /// or proceed directly to HomeScene.
        /// </summary>
        private async UniTaskVoid PreloadAndNavigateAsync()
        {
            try
            {
                StartupTimer.Log("Boot start — PreloadAndNavigateAsync");
                CreateSceneInfrastructure();

                // ── Localization – local Resources-only, no server dependency, must be ready
                //    before any scene prefab (with LocalizedText components) preloads/activates ──
                StartupTimer.Log("Init localization service");
                SetupLocalizationService();

                // ── 0. Analytics – created first so events can fire during boot ────────
                StartupTimer.Log("Init analytics manager");
                await SetupAnalyticsManager();
                AnalyticsManager.Instance?.LogEvent(AnalyticEvent.AppOpen);

                // Everything from here until NavigateTo("HomeScene")/NavigateTo("MeditateScene")
                // fires (potentially ~20 manager setups away — SetupServerManagers, SetupAuthManagers,
                // SetupShopManagers, SetupAdsManager, the "app_boot" toast popup, etc.) has no screen
                // context yet. Log it immediately after AppOpen — not later in
                // CheckAuthAndNavigateAsync — so nothing fired during that whole boot chain shows up
                // as "(not set)" in GA4. It stays the "current" screen until the next LogScreen call
                // overwrites it (HomeScene, MeditateScene for the Tutorial V2 intercept, etc).
                AnalyticsManager.Instance?.LogScreen("WaitingLogin");
                await BootYield();

                // ── 0. Core account / server singletons (must exist before anything else) ──
                StartupTimer.Log("Init server managers (UserService, ServerApiCall, ServerBackup)");
                await SetupServerManagers();
                await BootYield();

                // ── 0★. Auth managers (GoogleLoginService, AuthManager) ──────────────
                StartupTimer.Log("Init auth managers (GoogleLoginService, AppleLoginService, AuthManager)");
                await SetupAuthManagers();
                await BootYield();

                StartupTimer.Log("Init remote config service (parallel)");
                var remoteConfigTask = SetupRemoteConfigManager();

                // ── 0a. AvatarManager – must exist before any AvatarRenderer.Start() runs ──
                StartupTimer.Log("Init avatar manager");
                await SetupAvatarManager();

                // ── 0b. BalancesManager – owns all token balances; created first so that
                //        every downstream manager and TokenDisplay can reference it immediately ──
                StartupTimer.Log("Init balances manager");
                await SetupBalancesManager();

                // ── 0b. SpiritLevelManager – must be before AchievementManager so Start() triggers SuperLevel sync ──
                StartupTimer.Log("Init spirit level manager");
                await SetupSpiritLevelManager();

                // ── 0b. AchievementManager – tracks personal bests and reward achievements ──
                StartupTimer.Log("Init achievement manager");
                await SetupAchievementManager();

                // ── 0b★. DailyManager – tracks per-day starCore and step totals, resets at UTC midnight ──
                StartupTimer.Log("Init daily manager");
                await SetupDailyManager();

                // ── 0b★★. QuestManager – tracks Daily & Monthly Quests, resets at UTC midnight/month ──
                StartupTimer.Log("Init quest manager");
                await SetupQuestManager();

                // ── 0b. Inventory / data managers (must exist before any scene accesses them) ──
                StartupTimer.Log("Init inventory managers (FishTank, Fish, Landscape, FirstGift)");
                await SetupInventoryManagers();
                await BootYield();

                // ── 0c. Shop managers (must exist before ShopScene prefab is preloaded) ──────
                // ShopManager and ShopAdsManager must exist here so that when the ShopScene
                // prefab is instantiated during preloading, its own scene logic can safely
                // reference the shared singletons from the moment it activates.
                StartupTimer.Log("Init shop managers (Shop, ShopAds, Subscription)");
                await SetupShopManagers();
                await BootYield();

                // ── AdsManager ────────────────────────────────────────────────────
                StartupTimer.Log("Init ads manager");
                SetupAdsManager();
                var isVisible = AdsManager.Instance?.IsBannerVisible ?? false;
                var heightPx = isVisible ? (AdsManager.Instance?.BannerHeightInPixels ?? 0f) : 0f;
                OnBannerVisibilityChanged(isVisible, heightPx);
                await BootYield();

                // ── ScenePrefabNavigator (low-level prefab switcher) ─────────────────
                StartupTimer.Log("Init scene prefab navigator");
                var scenePrefabNavigator = new ScenePrefabNavigator();
                await scenePrefabNavigator.InitAsync();
                ScenePrefabNavigator.Instance?.SetSceneRoot(safeZone);
                await BootYield();

                // ── GameNavigationService (high-level navigation facade) ──────────
                // Must be created AFTER ScenePrefabNavigator so its Instance is ready
                // when any game script calls GameNavigationService.Instance.GoHome() etc.
                StartupTimer.Log("Init game navigation service");
                var gameNavigationService = new GameNavigationService();
                await gameNavigationService.InitAsync();

                // ── PopupManager ─────────────────────────────────────────────────
                StartupTimer.Log("Init popup manager");
                var popupManager = new PopupManager();
                await popupManager.InitAsync();

                // A boot-time server kick (Login() 401) can fire before PopupManager exists, in
                // which case AuthManager.HandleKicked defers the warning instead of dropping it and
                // cancelling boot. Now that PopupManager is up, show any such deferred KickedUserPopup.
                AuthManager.Instance?.FlushPendingKick();
                await BootYield();

                // ── PreRegistrationRewardService ────────────────────────────────
                // Just registers its TutorialTrigger listener here; the actual
                // check/claim only runs once login is confirmed (below) or the
                // tutorial reaches Done during this session.
                StartupTimer.Log("Init pre-registration reward service");
                _ = new PreRegistrationRewardService();

                // ── ActivityManager ───────────────────────────────────────────────
                StartupTimer.Log("Init activity manager");
                var activityManager = new ActivityManager();
                await activityManager.InitAsync();
                await BootYield();

                // ── 0d. Meditation service ────────────────────────────────────────────
                StartupTimer.Log("Init meditation service (StreakManager)");
                await SetupMeditationService();

                // Re-derive the source-backed rewards now that every dependency exists. AchievementManager
                // is created (and runs UpdateRewardsInternal once) back at step 0b — before the inventory
                // (FishTank/Fish/Landscape) and meditation (Streak) managers above — so StreakGuru and the
                // three collection rewards can't be derived at that point. This second pass fills them in,
                // matching how SetupInventoryManagers re-runs UpdatePersonalBestsInternal for the PB side.
                AchievementManager.Instance?.RefreshDerivedRewards();

                // ── 0e. Notification manager ──────────────────────────────────────────
                StartupTimer.Log("Init notification manager");
                SetupNotificationManager();

                // ── 0f. Audio download service ────────────────────────────────────────
                StartupTimer.Log("Init audio download service");
                SetupAudioDownloadService();

                // ── 0g. Pedestal manager ─────────────────────────────────────────────
                StartupTimer.Log("Init pedestal manager");
                SetupPedestalManager();
                await BootYield();

                // ── 0h. Fish boid manager (shared by DecorScene/MeditateScene/RandomFishTankScene) ──
                StartupTimer.Log("Init fish boid manager");
                SetupFishBoidManager();

                // ── 0i. RemoteConfig (only needed before checking ShouldRunModuleA) ──
                StartupTimer.Log("Await remote config");
                await remoteConfigTask;

                // ── 1. Pre-load only the initial target scene before entering the game ──
                //        The remaining scenes in BackgroundPreloadScenes (and fish/landscape
                //        settings for gameplay scenes) are preloaded in the background after
                //        HomeScene is visible. If Module A intercepts directly to MeditateScene,
                //        preload meditation settings first.
                bool shouldRunModuleA = NewTutorialManager.ShouldRunModuleA();
                if (shouldRunModuleA)
                {
                    StartupTimer.Log("Await meditation preload for Module A");
                    await MeditationManager.Instance.PreloadAllAsync();
                }
                string initialScene = shouldRunModuleA ? "MeditateScene" : "HomeScene";
                StartupTimer.Log($"Preload initial scene prefab ({initialScene})");
                ScenePrefabNavigator.Instance?.PreloadScene(initialScene);
                await UniTask.Yield(PlayerLoopTiming.Update, _lifetimeCts.Token);

                // Bootstrap the shared leaderboard data layer. LeaderboardManager is a plain C#
                // singleton (self-creates on first Instance access), so this just subscribes it to
                // star-core balance changes and starts its always-on 120s refresh loop — so the data
                // (shared by the Leaderboard screen AND the Achievements rank records) stays fresh
                // whether or not either screen is open. The actual per-login fetch is kicked from
                // LoadTabBarAndNavigateAsync (after auth).
                LeaderboardManager.Instance.InitializeSharedData();

                // ── 0g★. Seed initial game data (MeditationManager.listSong etc.) — must be
                //        before Main music player, otherwise AudioController's first Home-music
                //        attempt finds an empty song list and silently stays quiet until the user
                //        visits a gameplay scene for the first time (which used to be the only
                //        place this ran, via GameplaySceneContext.EnterScene()).
                StartupTimer.Log("Seed initial game data");
                GameplaySceneContext.EnsureDataSeeded();
                // DataManager.Initialize() (inside EnsureDataSeeded) reseeds MeditationManager's mirror
                // stat fields to 0 — including totalPlaytime — clobbering what SyncUserStats loaded back
                // in BootAsync. Re-sync here (Balances/Streak managers are up by now too) so the in-memory
                // stats follow the persisted PlaytimeSaveData/Balances/Streak values instead of staying 0.
                MeditationManager.Instance.SyncUserStats();
                await BootYield();

                // ── 0g. Main music player ──
                StartupTimer.Log("Init home music");
                SetupMainMusic();
                await BootYield();

                // ── 1a. Show popup to display toast messages of the game
                PopupManager.Instance.Show(PopupManager.Drop, "app_boot");

                // ── 3. New Tutorial Intercept (Module A: 1-min Session before Login) ──────────
                if (shouldRunModuleA)
                {
                    StartupTimer.Log("Intercept boot for New Tutorial Flow");
                    
                    gameObject.SetActive(false);
                    
                    if (GameNavigationService.Instance != null)
                    {
                        GameNavigationService.Instance.ShowMeditationScreenForTutorialV2();
                    }
                    else
                    {
                        ScenePrefabNavigator.Instance?.NavigateTo("MeditateScene");
                    }
                    PreloadRemainingScenesInBackgroundAsync(_lifetimeCts.Token).Forget();
                    return; 
                }

                // ── 4. Check auth state and navigate (or show login popup) ──────────
                StartupTimer.Log("Boot complete — checking auth state");
                bool autoGuest = Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow && string.IsNullOrEmpty(SaveManager.Get<UserCredentialsSaveData>().guestName);
                CheckAuthAndNavigateAsync(fromTutorialV2: autoGuest).Forget();
            }
            catch (OperationCanceledException ex)
            {
                LogManager.LogError($"LoadingSceneManager.PreloadAndNavigateAsync Error: {ex.Message}");
                // shutdown / sign-out mid-boot — nothing left to do
            }
            catch (Exception ex)
            {
                LogManager.LogError($"LoadingSceneManager.PreloadAndNavigateAsync Error: {ex.Message}");
                AutoBugReporter.ReportError("PreloadAndNavigateAsync", ex);
            }
        }

        private static readonly string[] BackgroundPreloadScenes =
        {
            "HomeScene",
            "InventoryScene",
            "ShopScene",
            "LeaderboardScene",
            "CommunityScene",
            "DecorScene",
            "MeditateScene",
            "RandomFishTankScene",
        };

        private bool _backgroundPreloadStarted;

        private async UniTaskVoid PreloadRemainingScenesInBackgroundAsync(CancellationToken token)
        {
            if (_backgroundPreloadStarted) return;
            _backgroundPreloadStarted = true;

            try
            {
                // Yield a couple of frames first so the initial screen (HomeScene or MeditateScene)
                // renders and settles smoothly before background preloads run.
                await UniTask.Yield(PlayerLoopTiming.Update, token);
                await UniTask.Yield(PlayerLoopTiming.Update, token);

                // Kick off RemoteConfig background fetch and dev cheat panel now that Home is
                // visible, avoiding native SDK init stalls on the boot path.
                if (Spiro.Shared.RemoteConfigService.Instance != null
                    && !Spiro.Shared.RemoteConfigService.Instance.IsInitialized)
                {
                    Spiro.Shared.RemoteConfigService.Instance.InitAsync().Forget();
                }
                if (isTest)
                {
                    SetupCheatPanel();
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }

                // Preload fish/creature/landscape prefabs for gameplay scenes across frames.
                await MeditationManager.Instance.PreloadAllAsync();

                foreach (var scene in BackgroundPreloadScenes)
                {
                    if (token.IsCancellationRequested) return;
                    ScenePrefabNavigator.Instance?.PreloadScene(scene);
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
            }
            catch (OperationCanceledException)
            {
                // shutdown / sign-out mid-preload
            }
            catch (Exception ex)
            {
                LogManager.LogError($"LoadingSceneManager.PreloadRemainingScenesInBackgroundAsync Error: {ex.Message}");
                AutoBugReporter.ReportError("LoadingSceneManager.PreloadRemainingScenesInBackgroundAsync", ex);
            }
            finally
            {
                _backgroundPreloadStarted = false;
            }
        }

        public void ContinueLoginFlow()
        {
            gameObject.SetActive(true);
            // Called right after TutorialV2 completes — a brand-new user is auto-guested here rather
            // than shown ChooseLoginPopup (which is reserved for other no-credential boots).
            CheckAuthAndNavigateAsync(fromTutorialV2: true).Forget();
        }


        private async UniTask SetupAnalyticsManager()
        {
            var analyticsManager = new AnalyticsManager();
            await analyticsManager.InitAsync();
            LogManager.Log("[LoadingSceneManager] AnalyticsManager created.");
        }

        private void SetupAdsManager()
        {
            var adsManager = new AdsManager();
            adsManager.InitAsync().Forget();
            LogManager.Log("[LoadingSceneManager] AdsManager created.");
        }

        private void SetupMainMusic()
        {
            // MainMusic is replaced by AudioController home-music mode.
            AudioController.Instance?.InitHomeMusic();
            LogManager.Log("[LoadingSceneManager] AudioController home music initialized.");
        }

        private void SetupCheatPanel()
        {
            if (Spiro.Cheat.CheatManagerApp.Instance != null || GameObject.Find("CheatPanel") != null) return; // already exists

            var prefab = ResourcesLoader.LoadPrefab(ResourcesPath.Prefab.CheatPanel);
            if (prefab == null)
            {
                LogManager.LogWarning(
                    $"[LoadingSceneManager] CheatPanel prefab not found at " +
                    $"Resources/{ResourcesPath.Prefab.CheatPanel}.\n" +
                    "Run CheatPanelBuilder to create it, then save to that path.");
                return;
            }

            var go = Instantiate(prefab);
            go.name = "CheatPanel";
            LogManager.Log("[LoadingSceneManager] ✅ CheatPanel loaded and active.");
        }
    }
}
