using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using DG.Tweening;
using Spiro.Localization;
using Spiro.Shared;
using Spiro.Shop;
using Utilities;

public class MeditateController : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI timeLabel;
    [SerializeField] private RewardPopupController rewardPopup;
    [SerializeField] private Sprite pauseSprite;
    [SerializeField] private Sprite playSprite;
    [SerializeField] private GameObject pauseBtn;
    [SerializeField] private TextMeshProUGUI soundName;
    [SerializeField] private GameObject fishTankDecor;
    // Now a persistent global service (created by LoadingSceneManager) rather than a
    // scene-embedded Inspector reference.
    private static FishBoidManager fishBoidManager => FishBoidManager.Instance;
    [SerializeField] private TextMeshProUGUI cheatTimeLabel;
    [SerializeField] private TextMeshProUGUI modeNameText;
    [SerializeField] private GameObject cheatNode;
    [SerializeField] private GameObject cheatBackground;
    [SerializeField] private GameObject cheatPedestal;
    [SerializeField] private GameObject loading;
    [SerializeField] private Image changeModeButton;
    [SerializeField] private Sprite[] playModeSprites;
    [SerializeField] private RectTransform uiObject;
    [SerializeField] private GameObject bannerAds;
    
    [SerializeField] private Image meditateModeIcon;
    [SerializeField] private MeditateModeConfig config;

    [SerializeField] private Button trackMusicBtn;

    /// <summary>
    /// Mode config button, shared by Manual and Sport modes — shown only when UserIntent is
    /// one of those two. Assign in the Inspector. Its active state is toggled in code
    /// (UpdateConfigButtonVisibility); its onClick (OnConfigButtonClicked) dispatches to
    /// OpenManualPopup() or OpenSportPopup() depending on the current mode.
    /// </summary>
    [SerializeField] private Button manualConfigButton;

    [SerializeField] private TextMeshProUGUI stepCountLabel;
    [SerializeField] private TextMeshProUGUI stepUnitLabel;
    [SerializeField] private GameObject stepCountNode;
    [SerializeField] private GameObject stepPermissionWarningNode;
    [SerializeField] private TextMeshProUGUI stepPermissionWarningText;
    [SerializeField] private GameObject caloriePermissionWarningNode;

    [SerializeField] private GameObject kcalCountNode;
    [SerializeField] private TextMeshProUGUI kcalCountLabel;
    [SerializeField] private TextMeshProUGUI kcalUnitLabel;
    [SerializeField] private GameObject stepSportCountNode;
    [SerializeField] private TextMeshProUGUI stepSportCountLabel;
    [SerializeField] private TextMeshProUGUI stepSportUnitLabel;

    [SerializeField] private GameObject swapBg;
    [SerializeField] private Button swapBgLeft;
    [SerializeField] private Button swapBgRight;

    [SerializeField] private GameObject[] lockIcons;

    [SerializeField] private GameObject bottom;
    [SerializeField] private ToggleMeditate toggle;

    private LocalizedText _stepPermissionWarningLocalized;
    private LocalizedText _stepUnitLabelLocalized;
    private LocalizedText _stepSportUnitLabelLocalized;
    private LocalizedText _kcalUnitLabelLocalized;
    private LocalizedText _modeNameLocalized;

    // Localization keys for modeNameText — same keys MusicPopup uses for its section headers
    // (Move is labelled "walk").
    private static readonly Dictionary<GameModeManager.GameMode, string> ModeNameKeys = new()
    {
        { GameModeManager.GameMode.Calm,     "calm" },
        { GameModeManager.GameMode.Relax,    "relax" },
        { GameModeManager.GameMode.Focus,    "focus" },
        { GameModeManager.GameMode.Sleep,    "sleep" },
        { GameModeManager.GameMode.Move,     "walk" },
        { GameModeManager.GameMode.AutoPlay, "autoplay" },
        { GameModeManager.GameMode.Sport,    "sport" },
        { GameModeManager.GameMode.Manual,   "manual" },
    };

    private float meditateTime;
    private double endTimestamp;
    private float totalTime;
    // Sum of actually-meditated seconds from segments that were abandoned by a restart
    // (pause → pick a new mode/duration in PopupChooseMode). The credited meditation time
    // at session end is this plus the current segment's elapsed time, so time is never lost
    // across mode changes.
    private float accumulatedMeditateTime;
    private bool isCompleted;
    public bool IsCompleted => isCompleted;
    private bool isPaused;
    private double pauseStartTime;
    private double totalPausedTime;

    // Cheat system
    private double lastCheatTime;
    private const double CHEAT_COOLDOWN = 0.5;
    private Vector3 cheatLabelInitialPosition;
    private float cheatTime;
    private Vector3 defaultPosition;
    private PlayMode currentPlayMode = PlayMode.Shuffle;

    // How many times the user backgrounded the app during the current session. Reported on
    // complete_meditate / user_end_meditate as `interrupted_count`.
    private int _backgroundExitCount;

    // Timer
    private float countdownTimer;
    private bool countdownRunning;
    private bool _isInBackground;
    private bool _backgroundTimerActive;
    private bool _isRestarting;
    // Suppresses the choose-mode popup while entering Manual mode (see Init()).
    private bool _isEnteringManualMode;
    private bool _stepPermissionDenied;
    private bool _caloriePermissionDenied;
    // Set when the user taps the warning node's "grant permission" button (sends them to OS
    // Settings / Health Connect). Consumed on the next foreground return (OnApplicationPause(false)):
    // we don't re-query the OS, we just optimistically treat it as granted, hide the warning, and
    // start the real tracking session — which naturally displays 0 if permission is still denied.
    // Reset every new session (Init()) and on restart, so a fresh open re-checks normally.
    private bool _stepPermissionSettingsOpened;
    private bool _caloriePermissionSettingsOpened;
    // True from Init()'s Sport-mode branch until the auto-opened SportPopup is confirmed
    // (Play or Close) — defers ActivateSportMode() so kcal/step tracking's elapsed-time
    // window doesn't start counting before the user has actually picked a sport.
    private bool _pendingSportActivation;

    private void Awake()
    {
        if (trackMusicBtn) trackMusicBtn.onClick.AddListener(OnTrackMusicButtonClicked);
        if (manualConfigButton) manualConfigButton.onClick.AddListener(OnConfigButtonClicked);
        if (swapBgLeft) swapBgLeft.onClick.AddListener(OnSwapBgLeftClicked);
        if (swapBgRight) swapBgRight.onClick.AddListener(OnSwapBgRightClicked);

        _stepPermissionWarningLocalized = stepPermissionWarningText != null ? stepPermissionWarningText.GetComponent<LocalizedText>() : null;
        _stepUnitLabelLocalized = stepUnitLabel != null ? stepUnitLabel.GetComponent<LocalizedText>() : null;
        _stepSportUnitLabelLocalized = stepSportUnitLabel != null ? stepSportUnitLabel.GetComponent<LocalizedText>() : null;
        _kcalUnitLabelLocalized = kcalUnitLabel != null ? kcalUnitLabel.GetComponent<LocalizedText>() : null;
        _modeNameLocalized = GetOrAddLocalizedText(modeNameText);

        UpdateStepPermissionWarningText();
    }

    // Ensures the label gets LocalizedText's font swap on language change — without it, a raw
    // `.text` write of a JA/ZH/KO string renders missing glyphs in the design-time Latin font.
    private static LocalizedText GetOrAddLocalizedText(TMP_Text tmp)
    {
        if (tmp == null) return null;
        var localized = tmp.GetComponent<LocalizedText>();
        return localized != null ? localized : tmp.gameObject.AddComponent<LocalizedText>();
    }

    private void UpdateStepPermissionWarningText()
    {
        if (!stepPermissionWarningText) return;
#if UNITY_IOS
        var warningKey = "enable_motion_fitness_so_zen_fish_can_record_your_daily_steps";
#else
        var warningKey = "enable_physical_activity_so_zen_fish_can_record_your_daily_steps";
#endif
        if (_stepPermissionWarningLocalized != null) _stepPermissionWarningLocalized.SetText(warningKey);
        else stepPermissionWarningText.text = LocalizationService.Resolve(warningKey) ?? warningKey;
    }

    private void SetUnitLabelText(TextMeshProUGUI label, LocalizedText localized, string key)
    {
        if (label == null) return;
        if (localized != null) localized.SetText(key, TextCaseOption.UpperAll);
        else label.text = LocalizationService.Resolve(key, TextCaseOption.UpperAll) ?? key;
    }

    private void OnDestroy()
    {
        if (trackMusicBtn) trackMusicBtn.onClick.RemoveListener(OnTrackMusicButtonClicked);
        if (manualConfigButton) manualConfigButton.onClick.RemoveListener(OnConfigButtonClicked);
        if (swapBgLeft) swapBgLeft.onClick.RemoveListener(OnSwapBgLeftClicked);
        if (swapBgRight) swapBgRight.onClick.RemoveListener(OnSwapBgRightClicked);
    }

    // Swap buttons cycle through the active tanks (subscribers only; the swapBg container is hidden
    // for free users). Swapping cycles the whole fish tank — not just the background, but also the
    // pedestal, landscapes, and fishes — so everything on screen belongs to the tank now shown.
    private void OnSwapBgLeftClicked()  => SwapFishTank(-1);
    private void OnSwapBgRightClicked() => SwapFishTank(1);

    /// <summary>
    /// Advance the meditate-screen swap to the previous (direction = -1) or next (+1) active fish
    /// tank, wrapping around. Delegates the background sprite + swap-index bookkeeping to
    /// BackgroundAnimation.SwapBackground, then respawns the pedestal, landscapes, and fishes for the
    /// tank now at that index so the entire tank swaps together. No-op when the user has 0-1 active
    /// tanks (nothing to swap to).
    ///
    /// This is a purely in-session cycle: it does NOT persist the swapped tank as the background
    /// (that path — SetFishTankToDecor/SetActiveBackground — writes isBackground, pushes to the
    /// server, and resets the swap index, which would fight this cycle). Leaving the meditate screen
    /// reverts the background to the mainBackground via BackgroundAnimation.ResetBackgroundIndex.
    /// </summary>
    private void SwapFishTank(int direction)
    {
        var bg = BackgroundAnimation.Instance;
        if (bg == null) return;

        // Same ordering BackgroundAnimation cycles through, so BackgroundIndex maps to tanks[index].
        var tanks = MeditationManager.Instance.GetActiveBackgroundTanks();
        if (tanks.Count <= 1) return; // only the mainBackground – nothing to swap

        // Play the ocean-wave reveal and do the swap while the snapshot still covers the screen, so the
        // background-sprite swap + pedestal/landscape/fish respawn is never seen; the wave then reveals
        // the new tank. Falls back to an instant swap when no transition is in the scene. The overlay +
        // component live in the persistent MainScene, so resolve it through the singleton. Mirrors
        // Decor.PlayTankTransition.
        var owt = OceanWaveTransition.Instance;
        if (owt == null)
        {
            PerformFishTankSwap(bg, tanks, direction);   // no transition in scene → swap immediately
            return;
        }
        if (owt.IsPlaying) return;                       // ignore taps mid-transition

        // onSwitchScene fires once while the snapshot covers the screen. Clear only previously
        // code-added listeners first (Inspector-wired persistent ones survive) so the callback doesn't
        // stack across swaps. The dir arg is ignored — we already captured the direction.
        owt.onSwitchScene.RemoveAllListeners();
        owt.onSwitchScene.AddListener(_ => PerformFishTankSwap(bg, tanks, direction));

        // Right = next tank (wave left → right); left = previous (wave right → left).
        if (direction > 0) owt.Next();
        else               owt.Back();
    }

    // Advances the background one step in <paramref name="direction"/>, logs the change, and respawns
    // the tank's pedestal/landscapes/fishes. Called directly when no transition is present, or from the
    // ocean-wave switch callback while the frozen snapshot still covers the screen.
    private void PerformFishTankSwap(BackgroundAnimation bg, List<FishTank> tanks, int direction)
    {
        bg.SwapBackground(direction); // advances the swap index and swaps the background sprite

        int index = bg.BackgroundIndex;
        if (index < 0 || index >= tanks.Count) return;

        var swappedTank = tanks[index];
        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ChangeMeditateFishTank, new Dictionary<string, object>
        {
            { "direction", direction > 0 ? "right" : "left" },
            { "tank_id",   swappedTank.id },
            { "rarity",    swappedTank.rarity.ToString() }
        });

        StartCoroutine(RespawnFishTankDecor(swappedTank));
    }

    public void CheatSetFishTankIndex(int targetIndex)
    {
        StartCoroutine(CheatSetFishTankIndexRoutine(targetIndex));
    }

    private IEnumerator CheatSetFishTankIndexRoutine(int targetIndex)
    {
        var bg = BackgroundAnimation.Instance;
        if (bg == null) yield break;
        
        if (GameNavigationService.Instance != null && GameNavigationService.Instance.GamePlayIsTutorialV2)
        {
            var config = UnityEngine.Resources.Load<Spiro.Config.TutorialV2Config>("TutorialV2Config");
            if (config != null && config.options != null && config.options.Count > 0)
            {
                if (targetIndex < 0 || targetIndex >= config.options.Count) yield break;
                
                GameNavigationService.Instance.TutorialV2Setup = config.options[targetIndex];
                
                // Directly change background sprite
                if (!string.IsNullOrEmpty(config.options[targetIndex].backgroundPath))
                {
                    bg.ChangeBackgroundByPath(config.options[targetIndex].backgroundPath);
                }
                
                yield return StartCoroutine(SpawnPedestal());
                // Small delay to ensure the new pedestal group is fully instantiated and registered
                yield return null; 
                yield return StartCoroutine(SpawnLandscape());
                yield return StartCoroutine(SpawnFish());
            }
            yield break;
        }

        var tanks = MeditationManager.Instance.GetActiveBackgroundTanks();
        if (tanks.Count <= 1) yield break;
        if (targetIndex < 0 || targetIndex >= tanks.Count) yield break;

        int currentIndex = bg.BackgroundIndex;
        int dir = targetIndex - currentIndex;
        if (dir == 0) yield break;

        bg.SwapBackground(dir);
        yield return StartCoroutine(RespawnFishTankDecor(tanks[targetIndex]));
    }

    // Respawns the pedestal + landscapes + fishes for <paramref name="tank"/>. Mirrors the
    // SpawnPedestal/SpawnLandscape/SpawnFish coroutines used at Init, but reads the tank's decor
    // directly (filtering listFishes/listLandscapes by tank id) instead of MeditationManager's
    // decorFishTank state, so a swap doesn't mutate or persist which tank is the background.
    private IEnumerator RespawnFishTankDecor(FishTank tank)
    {
        if (tank == null) yield break;
        yield return new WaitUntil(() => PedestalManager.Instance != null);

        var mgr = MeditationManager.Instance;
        LogManager.Log($"[MeditateController] SwapFishTank respawn: tankId={tank.id} rarity={tank.rarity} pedestalId={tank.pedestalId}");

        // Pedestal (SpawnPedestal internally clears the previous group first).
        DecorSpawnService.SpawnPedestal(tank.rarity, tank.pedestalId);

        // Landscapes belonging to this tank.
        var landscapeRequests = mgr.listLandscapes
            .Where(l => l.fishTankId == tank.id)
            .Select(l => new LandscapeSpawnRequest(
                l.id, l.name, l.pedestalPos, l.useAnimation,
                l.creature != null ? new Creature { useAnimation = l.creature.useAnimation, name = l.creature.name } : null));
        DecorSpawnService.SpawnLandscapes(landscapeRequests);

        // Fishes belonging to this tank.
        var fishRequests = mgr.listFishes
            .Where(f => f.fishTankId == tank.id)
            .Select(f => new FishSpawnRequest(
                FishNameHelper.GetFishName(f.name), mgr.GetFishRendererById(f.id)));
        DecorSpawnService.SpawnFishes(fishRequests,
            afterSpawn: () => EventManager.Instance.Emit(EventKey.ResetFishToBeginState));
    }
    
    /// <summary>
    /// The MeditateScene's controller while that scene is active, null otherwise. Lets persistent
    /// global services (e.g. FishBoidManager's tutorial tap handling) ask about the running session
    /// without holding a scene reference. Set/cleared by OnEnable/OnDisable, so it tracks the
    /// screen's lifetime exactly.
    /// </summary>
    public static MeditateController Current { get; private set; }

    // Fires when MeditateScene's root is activated by ScenePrefabNavigator (or during preload).
    // Replaces SceneController.OnEnable's Meditate branch: bootstrap + ordered init.
    // Unlike Decor/Random/Feeding, the game mode is intentionally NOT reset here — meditation
    // keeps whatever mode the user picked in ChooseMode.
    private void OnEnable()
    {
        // Skip initialization if we are just being preloaded and not actually the current scene
        if (ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene != "MeditateScene")
        {
            return;
        }

        FunnelTrackingService.Instance.SetSceneName("meditate_scene");
        var mode = GameModeManager.Instance.UserIntent;
        FunnelTrackingService.Instance.SetFeatureName($"meditate_{mode}");
        
        Current = this;
        GameplaySceneContext.EnterScene();
        FishBoidManager.Instance?.EnterScene();
        InitOnEnable();
    }

    private void InitOnEnable()
    {
        EventManager.Instance.On(EventKey.ReturnForeground, OnReturnForeground);
        EventManager.Instance.On<string>(EventKey.UpdateSongName, UpdateSongName);
        EventManager.Instance.On<bool>(EventKey.LoadingStatus, UpdateLoadingStatus);
        EventManager.Instance.On<bool>(EventKey.ToggleMeditateChanged, UpdateToggleMeditateChanged);
        EventManager.Instance.On<bool>(EventKey.AudioPlayStateChanged, OnAudioPlayStateChanged);
        EventManager.Instance.On(EventKey.MeditationEndByUser, OnMeditationEndedByUser);
        GameModeManager.Instance.OnEffectiveModeChanged += OnEffectiveModeChanged;
        GameModeManager.Instance.OnUserIntentChanged += OnUserIntentChanged;
        EventManager.Instance.On(EventKey.MeditationBackgroundExpired, OnBackgroundTimerExpired);
        StepSessionManager.Instance.OnStepsUpdated += OnStepsUpdated;
        FitnessManager.Instance.OnCaloriesUpdated += OnCaloriesUpdatedHandler;
        PopupManager.Instance.OnPopupHidden += OnSportPopupHidden;
        UpdateIconMode();
        UpdateConfigButtonVisibility();

        UpdateLoadingStatus(false);
        // Cheat UI visibility skipped (CheatManager not converted yet)

        currentPlayMode = MeditationManager.Instance.lastSelectedPlayMode;
        UpdatePlayMode();
        AudioController.Instance.SetPlayMode(currentPlayMode);
        
        Init();
        SetBannerStatus();
        SetCheats();
    }

    private void OnDisable()
    {
        if (Current != this) return;

        LogManager.Log($"[Audio][NotifDiag] MeditateController.OnDisable — entry: isCompleted={isCompleted} _isInBackground={_isInBackground}");
        EventManager.Instance.Off(EventKey.ReturnForeground, OnReturnForeground);
        EventManager.Instance.Off<string>(EventKey.UpdateSongName, UpdateSongName);
        EventManager.Instance.Off<bool>(EventKey.LoadingStatus, UpdateLoadingStatus);
        EventManager.Instance.Off<bool>(EventKey.ToggleMeditateChanged, UpdateToggleMeditateChanged);
        EventManager.Instance.Off<bool>(EventKey.AudioPlayStateChanged, OnAudioPlayStateChanged);
        EventManager.Instance.Off(EventKey.MeditationEndByUser, OnMeditationEndedByUser);
        GameModeManager.Instance.OnEffectiveModeChanged -= OnEffectiveModeChanged;
        GameModeManager.Instance.OnUserIntentChanged -= OnUserIntentChanged;
        EventManager.Instance.Off(EventKey.MeditationBackgroundExpired, OnBackgroundTimerExpired);
        StepSessionManager.Instance.OnStepsUpdated -= OnStepsUpdated;
        FitnessManager.Instance.OnCaloriesUpdated -= OnCaloriesUpdatedHandler;
        PopupManager.Instance.OnPopupHidden -= OnSportPopupHidden;
        StepSessionManager.Instance.StopSession();
        _ = FitnessManager.Instance.StopTrackingAndGetCalories();

        NativeMediaController.Instance?.CancelMeditationTimer();
        countdownRunning = false;
        MeditationManager.Instance.ClearCurrentSong();
        // Stop music when scene is hidden (e.g. tab-bar navigation). AudioController.Stop()
        // only stops musicSource — soundSource (finish chime) continues unaffected.
        AudioController.Instance?.Stop();
        AudioController.Instance?.ExitMeditationMode();
        LogManager.Log("[Audio][NotifDiag] MeditateController.OnDisable — reached past ExitMeditationMode() call");
        PedestalManager.Instance?.ClearPedestal();
        EffectManager.SetMeditationSessionActive(false);

        // Clear any temporary mode unlock from FTUE questionnaire and re-lock if needed
        SubscriptionService.ClearTemporaryUnlockedMode();

        if (Current == this) Current = null;

        GameplaySceneContext.ExitScene();
        FishBoidManager.Instance?.LeaveScene();
        // Leaving the meditate screen → drop any swapped background back to the mainBackground.
        BackgroundAnimation.Instance?.ResetBackgroundIndex();
    }

    private bool _isTutorialV2IntroducePaused = false;
    private double _tutorialV2IntroducePauseStartTime = 0;

    private void Update()
    {
        if (!countdownRunning) return;

        if (GameNavigationService.Instance != null && GameNavigationService.Instance.GamePlayIsTutorialV2)
        {
            bool isIntroFinished = true;
            if (NewTutorialManager.ShouldRunModuleA())
            {
                var popupGO = PopupManager.Instance?.GetOrLoad(PopupManager.TutorialV2);
                var tutorialPopup = popupGO?.GetComponent<TutorialV2Popup>();
                isIntroFinished = tutorialPopup == null || tutorialPopup.IsIntroduceFinished;
            }
            else
            {
                var popupGO = PopupManager.Instance?.GetOrLoad("TutorialPlaySessionPopup");
                var premiumPopup = popupGO?.GetComponent<TutorialPlaySessionPopup>();
                isIntroFinished = premiumPopup == null || premiumPopup.IsIntroduceFinished;
            }

            if (!isIntroFinished)
            {
                if (!_isTutorialV2IntroducePaused)
                {
                    _isTutorialV2IntroducePaused = true;
                    _tutorialV2IntroducePauseStartTime = CurrentTimeMs();
                }
                return;
            }
            else if (_isTutorialV2IntroducePaused)
            {
                _isTutorialV2IntroducePaused = false;
                totalPausedTime += (CurrentTimeMs() - _tutorialV2IntroducePauseStartTime);
                SyncRemainingTime();
            }
        }

        countdownTimer -= Time.deltaTime;
        if (countdownTimer <= 0f)
        {
            countdownTimer = 1f;
            SyncRemainingTime();
        }
    }

    // Shows/hides the premium-feature lock badges based on the current user's subscription
    // benefit: badges are shown when the user has NO active subscription/premium benefit and
    // hidden once they do. All lockIcons share the same gate (mirrors how ModeButton reads
    // entitlement via SubscriptionService).
    private void RefreshLockIcons()
    {
        bool unlocked = SubscriptionService.HasBenefit();
        // swapBg is a subscriber-only feature, but it only does anything with more than one active
        // background tank to cycle through (SwapFishTank no-ops at Count <= 1). So even for premium
        // users, hide it when there's a single active tank and only show it once there's >1.
        int activeTankCount = MeditationManager.Instance != null
            ? MeditationManager.Instance.GetActiveBackgroundTanks().Count
            : 0;
        if (swapBg != null) swapBg.SetActive(unlocked && activeTankCount > 1);
        
        if (lockIcons != null)
        {
            foreach (var icon in lockIcons)
            {
                if (icon != null) icon.SetActive(!unlocked);
            }
        }
        
        if (trackMusicBtn != null)
        {
            bool isModuleBCD = GameNavigationService.Instance != null && GameNavigationService.Instance.GamePlayIsTutorialV2;
            var lockTransform = trackMusicBtn.transform.Find("Lock");
            if (lockTransform != null)
            {
                lockTransform.gameObject.SetActive(isModuleBCD);
            }
            trackMusicBtn.interactable = !isModuleBCD;
        }
    }

    private void Init()
    {
        if (uiObject) uiObject.gameObject.SetActive(true);
        
        isCompleted = false;
        Spiro.Home.HomeSceneManager.ClearPendingReopenChooseMode();
        RefreshLockIcons();
        GetCorrectBackgroundFishTank();
        StartCoroutine(SpawnPedestal());
        StartCoroutine(SpawnLandscape());
        StartCoroutine(SpawnFish());

        if (rewardPopup) rewardPopup.HideAll();

        if (cheatTimeLabel)
        {
            cheatLabelInitialPosition = cheatTimeLabel.transform.localPosition;
            cheatTimeLabel.gameObject.SetActive(false);
        }

        isPaused = false;
        pauseStartTime = 0;
        totalPausedTime = 0;
        cheatTime = 0;
        accumulatedMeditateTime = 0f;
        meditateTime = MeditationManager.Instance.meditateTime * 60f;
        _isTutorialV2IntroducePaused = false;
        _tutorialV2IntroducePauseStartTime = 0;
        totalTime = meditateTime;
        AudioController.Instance.SetMeditateDuration(meditateTime * 1000f);
        endTimestamp = CurrentTimeMs() + meditateTime * 1000.0;
        UpdateTimeLabel();

        EffectManager.SetMeditationSessionActive(true);

        // Tracking AI (Bắt đầu đếm mode được chọn khi phiên thiền khởi chạy)
        Spiro.Meditation.AiMeditationService.Instance.TrackSessionStarted(GameModeManager.Instance.EffectiveMode.ToString());
        
        // Nếu mode là Sport, tracking thêm môn thể thao cụ thể
        if (GameModeManager.Instance.EffectiveMode == GameModeManager.GameMode.Sport)
        {
            Spiro.Meditation.AiMeditationService.Instance.TrackSportSelected(MeditationManager.Instance.sportMode);
        }

        // Play music: if we're in AutoPlay mode with no explicit song chosen and something
        // is already playing from home mode, keep it running uninterrupted.
        // Manual mode is special: music does NOT auto-play on entry — the user picks a
        // BGM from the BPM-filtered track list after opening ManualPopup.
        var currentSong = MeditationManager.Instance.currentSong;

        // A song picked in Home's MusicPopup only carries over into the session if it's still
        // suitable for the mode we're actually starting in — UserIntent may have changed after
        // the pick (e.g. picked a Calm song, then switched PopupChooseMode's mode to Focus
        // before tapping Meditate). If it no longer matches, drop it and fall through to the
        // normal random-pick-for-this-mode path below, same as if nothing had been picked.
        // In AutoPlay this is always already true — GameModeManager.SetMusicMode (called by
        // MusicPopup.SelectTrack) sets EffectiveMode to the song's own primaryType.
        if (currentSong != null && !IsSongSuitableForEffectiveMode(currentSong))
        {
            MeditationManager.Instance.ClearCurrentSong();
            currentSong = null;
        }

        bool isManual  = GameModeManager.Instance.UserIntent == GameModeManager.GameMode.Manual;
        bool isAutoPlay = GameModeManager.Instance.UserIntent == GameModeManager.GameMode.AutoPlay;
        bool shouldContinue = isAutoPlay && currentSong == null && AudioController.Instance.IsPlayingAudio();

        if (isManual)
        {
            // Stop any home music so it doesn't bleed into the Manual session,
            // then set up native media controls without starting playback.
            // Stop() synchronously emits AudioPlayStateChanged(false), which would
            // otherwise make OnAudioPlayStateChanged reopen ChooseMode(Pause) right as
            // we're about to show ManualPopup — guard it out for this call only.
            _isEnteringManualMode = true;
            AudioController.Instance.Stop();
            _isEnteringManualMode = false;
            AudioController.Instance.EnterMeditationMode(keepCurrentSong: false);
            UpdateSongName("");
            // WaitForEndOfFrame ensures this fires after ALL Update/event processing
            // in the current frame — including HideChooseMode() in OnMeditateButtonClicked —
            // so the two popups never overlap.
            StartCoroutine(ShowManualPopupAfterFrame());
        }
        else
        {
            AudioController.Instance.EnterMeditationMode(keepCurrentSong: shouldContinue);

            if (!shouldContinue)
            {
                // Clear stale song name before new playback starts.
                UpdateSongName("");
                if (currentSong != null)
                    AudioController.Instance.PlayMusicByName(currentSong.key);
                else
                    AudioController.Instance.PlayRandomMusic();
            }
            // If shouldContinue: EnterMeditationMode already enabled native controls, emitted
            // UpdateSongName, and synced the slider — no need to restart playback.
        }

        var pauseBtnImage = pauseBtn.GetComponent<Image>();
        if (pauseBtnImage) pauseBtnImage.sprite = playSprite;

        // Start countdown
        countdownTimer = 1f;
        countdownRunning = true;
        _backgroundExitCount = 0;

        // The streak is no longer advanced here at session start. RewardPopupController owns the whole
        // streak flow now — it advances the streak at session end (gated on actual meditated time) and
        // picks which end-of-session popup to show. See RewardPopupController.SetMeditationTimes /
        // PresentSessionResult.

        defaultPosition = cheatLabelInitialPosition;

        bool isMoveMode = GameModeManager.Instance.UserIntent == GameModeManager.GameMode.Move;
        bool isSportMode = GameModeManager.Instance.UserIntent == GameModeManager.GameMode.Sport;
        if (stepCountNode) stepCountNode.SetActive(false);
        if (stepSportCountNode) stepSportCountNode.SetActive(false);
        if (kcalCountNode) kcalCountNode.SetActive(false);
        if (stepPermissionWarningNode) stepPermissionWarningNode.SetActive(false);
        if (caloriePermissionWarningNode) caloriePermissionWarningNode.SetActive(false);
        _stepPermissionDenied = false;
        _caloriePermissionDenied = false;
        _stepPermissionSettingsOpened = false;
        _caloriePermissionSettingsOpened = false;
        bool isTutorialV2 = GameNavigationService.Instance != null && GameNavigationService.Instance.GamePlayIsTutorialV2;
        
        if (isMoveMode) ActivateMoveMode();
        if (isSportMode)
        {
            if (isTutorialV2)
            {
                if (MeditationManager.Instance != null)
                    MeditationManager.Instance.sportMode = "Running";
                ActivateSportMode();
            }
            else
            {
                // Deferred until the user confirms a sport in SportPopup — see OnSportPopupHidden().
                _pendingSportActivation = true;
                StartCoroutine(ShowSportPopupAfterFrame());
            }
        }
        // AnalyticEvent.StartMeditate is fired from PopupChooseMode.OnMeditateButtonClicked
        // (the Play button tap), not here — Init() also runs for scene re-enables that aren't
        // a fresh user-initiated session start.
        
        bool isModuleA = isTutorialV2 && NewTutorialManager.ShouldRunModuleA();
        // Hide the bottom bar and force zen view off only for Module A (First Premium) so it looks cinematic.
        // For Module BCD, we want the normal UI to show so the user can interact (e.g. press Play).
        if (bottom) bottom.SetActive(!isModuleA);
        if (isModuleA && toggle) toggle.SetState(false);
        
        if (isTutorialV2)
        {
            if (NewTutorialManager.ShouldRunModuleA())
            {
                var popupGO = PopupManager.Instance?.GetOrLoad(PopupManager.TutorialV2);
                var tutorialPopup = popupGO?.GetComponent<TutorialV2Popup>();
                if (tutorialPopup == null && popupGO != null)
                    tutorialPopup = popupGO.AddComponent<TutorialV2Popup>();

                PopupManager.Instance?.Show(PopupManager.TutorialV2, "meditate_session_start");
            }
            else
            {
                // Module BCD: Show the MeditatePanel and ToMeditate steps
                var popupGO = PopupManager.Instance?.GetOrLoad("TutorialPlaySessionPopup");
                var premiumPopup = popupGO?.GetComponent<TutorialPlaySessionPopup>();
                if (premiumPopup == null && popupGO != null)
                    premiumPopup = popupGO.AddComponent<TutorialPlaySessionPopup>();

                // Disable the popup at the start of the session to allow pure meditation
                // PopupManager.Instance?.Show("TutorialPlaySessionPopup", "meditate_session_start");
            }
        }
    }

    private void OnTrackMusicButtonClicked()
    {
        if (GameNavigationService.Instance != null && GameNavigationService.Instance.GamePlayIsTutorialV2) return;

        if (UserService.Instance.TutorialMainState != TutorialMainState.Done)
        {
            FunnelTrackingService.Instance.SetFeatureName("sound_library_tutorial_free");
        }
        else
        {
            FunnelTrackingService.Instance.SetFeatureName("sound_library");
        }
        
        TutorialStepAnalytics.TrackInteraction("MeditateTrackMusic"); // no-op outside the tutorial
        VibrationHelper.Vibrate();
        PopupManager.Instance?.ShowMusicPopup(MusicPopupState.Meditate, "meditate_music_button");
    }

    public void OnEffectButtonClicked()
    {
        FunnelTrackingService.Instance.SetFeatureName("fish_tank_filter");
        // Filter is a premium feature — block it for users without an active subscription benefit.
        if (!SubscriptionService.HasBenefit()) return;
        VibrationHelper.Vibrate();
        PopupManager.Instance?.ShowEffect();
    }

    /// <summary>
    /// Dispatches the shared manualConfigButton click to the popup for the current mode.
    /// </summary>
    private void OnConfigButtonClicked()
    {
        VibrationHelper.Vibrate();
        var mode = GameModeManager.Instance.UserIntent;
        if (mode == GameModeManager.GameMode.Manual) OpenManualPopup();
        else if (mode == GameModeManager.GameMode.Sport) OpenSportPopup();
    }

    /// <summary>
    /// Opens the Manual mode configuration popup.
    /// Public so it can be called from the manualConfigButton (wired in code) and
    /// from external UI buttons assigned in the editor.
    /// </summary>
    public void OpenManualPopup() => OpenManualPopup(openedFromInit: false);

    private void OpenManualPopup(bool openedFromInit)
    {
        VibrationHelper.Vibrate();
        PopupManager.Instance?.ShowManualPopup(openedFromInit);
    }

    private IEnumerator ShowManualPopupAfterFrame()
    {
        yield return new WaitForEndOfFrame();
        if (GameModeManager.Instance.UserIntent == GameModeManager.GameMode.Manual)
            OpenManualPopup(openedFromInit: true);
    }

    /// <summary>
    /// Opens the Sport mode picker popup.
    /// Public so it can be called from the manualConfigButton (wired in code) and
    /// from external UI buttons assigned in the editor.
    /// </summary>
    public void OpenSportPopup()
    {
        VibrationHelper.Vibrate();
         OpenSportPopup(openedFromInit: false);
    }

    private void OpenSportPopup(bool openedFromInit)
    {
        PopupManager.Instance?.ShowSportPopup(openedFromInit);
    }

    private IEnumerator ShowSportPopupAfterFrame()
    {
        yield return new WaitForEndOfFrame();
        if (GameModeManager.Instance.UserIntent == GameModeManager.GameMode.Sport)
            OpenSportPopup(openedFromInit: true);
        else
            // UserIntent flipped away from Sport before this frame ran — the popup was never
            // shown, so clear the flag rather than leaving it to fire on some unrelated
            // later SportPopup close.
            _pendingSportActivation = false;
    }

    /// <summary>
    /// Fires whenever any popup is hidden (see PopupManager.OnPopupHidden). Only acts on
    /// SportPopup, and only while _pendingSportActivation is set — i.e. the very first close
    /// after Init() auto-opened it for Sport mode. Later in-session closes (e.g. via the
    /// config button, to change sport mid-session) must NOT re-trigger ActivateSportMode(),
    /// since tracking is already running.
    /// </summary>
    private void OnSportPopupHidden(string popupName)
    {
        if (popupName != PopupManager.SportPopup) return;
        if (!_pendingSportActivation) return;
        _pendingSportActivation = false;
        ActivateSportMode();
    }

    /// <summary>
    /// Shows manualConfigButton only while UserIntent is Manual or Sport.
    /// Called on init and whenever UserIntent changes.
    /// </summary>
    private void UpdateConfigButtonVisibility()
    {
        if (!manualConfigButton) return;
        var mode = GameModeManager.Instance.UserIntent;
        bool show = mode == GameModeManager.GameMode.Manual || mode == GameModeManager.GameMode.Sport;
        manualConfigButton.gameObject.SetActive(show);
    }

    private void SetCheats()
    {
        cheatNode.SetActive(SaveManager.Get<CheatSaveData>().fabVisible && CheatManager.CheatTimeMeditation);
        cheatBackground.SetActive(CheatManager.CheatBackground);
        cheatPedestal.SetActive(CheatManager.CheatPedestal);
    }

    // Live-toggles the cheat node while the screen is already open. SetCheats() only runs on
    // scene enable, so without this the "Cheat Meditation Time On/Off" / toggle_fab (Hide This
    // Cheat Button) cheats wouldn't show/hide cheatNode until the next open. Called from CheatManagerApp.
    public void SetCheatNodeActive(bool on)
    {
        if (cheatNode) cheatNode.SetActive(on);
    }

    private void SetBannerStatus()
    {
        if (!uiObject || !bannerAds) return;
        bool bannerStatus = MeditationManager.Instance.bannerStatus;
        float bannerSize = MeditationManager.Instance.bannerSize;

        // TODO: adjust uiObject bottom offset based on banner
        bannerAds.SetActive(bannerStatus);
        var rt = bannerAds.GetComponent<RectTransform>();
        if (rt) rt.sizeDelta = new Vector2(rt.sizeDelta.x, bannerSize);
    }

    private void OnReturnForeground()
    {
        if (isPaused) {
            totalPausedTime += CurrentTimeMs() - pauseStartTime;
            pauseStartTime = CurrentTimeMs();
        }
        SyncRemainingTime();
    }

    private void OnApplicationPause(bool paused)
    {
        _isInBackground = paused;
        if (paused)
        {
            // Leaving the app mid-session is a core quality signal for a meditation app — a
            // session the user walked away from is not the same as one they sat through.
            if (!isCompleted && countdownRunning)
            {
                _backgroundExitCount++;
            }

            // Start a native timer so the music stops and the native UI is dismissed even
            // while Unity's main thread is suspended (Android) or as a safety net (iOS).
            // Only when the session is actively counting down — skip if paused or done.
            if (!isCompleted && !isPaused && countdownRunning)
            {
                float remaining = RemainingSecondsRaw();
                if (remaining > 0)
                {
                    // Pass the completion chime so native plays it when the timer fires
                    // while backgrounded / locked (Unity's main thread is suspended then).
                    NativeMediaController.Instance.SetMeditationTimer(remaining, "sound_session_complete");
                    _backgroundTimerActive = true;
                }
            }
            else
            {
                LogManager.Log($"[Audio][NotifDiag] MeditateController.OnApplicationPause(true) — background timer NOT armed: isCompleted={isCompleted} isPaused={isPaused} countdownRunning={countdownRunning}");
            }
        }
        else
        {
            HandlePermissionSettingsReturn();

            bool wasBackgroundTimer = _backgroundTimerActive;
            _backgroundTimerActive = false;
            NativeMediaController.Instance.CancelMeditationTimer();
            if (isPaused) {
                totalPausedTime += CurrentTimeMs() - pauseStartTime;
                pauseStartTime = CurrentTimeMs();
            }

            if (wasBackgroundTimer && !isCompleted)
            {
                // Check if the native timer already fired while we were away.
                float remaining = Mathf.Round(RemainingSecondsRaw());
                meditateTime = remaining;
                UpdateTimeLabel();
                if (remaining <= 0)
                {
                    LogManager.Log("[Audio][NotifDiag] OnBackgroundTimerExpired invoked from OnApplicationPause(false) path");
                    OnBackgroundTimerExpired(); // timer fired; UnitySendMessage may also arrive shortly
                }
                // else: user returned early, countdown resumes via Update() naturally
            }
            else
            {
                SyncRemainingTime();
            }
        }
    }

    private async void OnBackgroundTimerExpired()
    {
        if (isCompleted)
        {
            LogManager.Log("[Audio][NotifDiag] OnBackgroundTimerExpired — guard BLOCKED (isCompleted already true)");
            return;
        }
        LogManager.Log("[Audio][NotifDiag] OnBackgroundTimerExpired — guard passed, proceeding to DismissNativeUI");
        isCompleted = true;
        countdownRunning = false;
        meditateTime = 0;
        IncrementMeditateDoneCount();

        EffectManager.SetMeditationSessionActive(false);
        PopupManager.Instance?.HideMusicPopup();

        // Stop music & clear lock-screen controls. On both platforms the native meditation
        // timer already stopped playback AND played the session-complete chime natively (so
        // it is heard while locked); these calls are safe no-ops / cleanup. Do NOT play the
        // chime here — that would double up with the native one.
        AudioController.Instance.Stop();
        AudioController.Instance.DismissNativeUI();

        if (!rewardPopup) return;
        float userMeditateTime = accumulatedMeditateTime + totalTime;
        if (CurrentTimeMs() < MeditationManager.Instance.lastCompleteMeditationTime)
            userMeditateTime = 0;
        if (stepCountNode) stepCountNode.SetActive(false);
        if (stepSportCountNode) stepSportCountNode.SetActive(false);
        if (kcalCountNode) kcalCountNode.SetActive(false);
        if (stepPermissionWarningNode) stepPermissionWarningNode.SetActive(false);
        if (caloriePermissionWarningNode) caloriePermissionWarningNode.SetActive(false);

        int _steps = StepSessionManager.Instance.StopSession();
        rewardPopup.SetStepCount(!_stepPermissionDenied ? _steps : 0);

        float _kcal = await FitnessManager.Instance.StopTrackingAndGetCalories();
        rewardPopup.SetCalorieCount(!_caloriePermissionDenied ? _kcal : 0f);

        rewardPopup.SetMeditationTimes(userMeditateTime, totalTime);
        bool skipRewardPopup = false;
        if (GameNavigationService.Instance != null && GameNavigationService.Instance.GamePlayIsTutorialV2)
        {
            if (NewTutorialManager.ShouldRunModuleA())
            {
                var popupGO = PopupManager.Instance?.GetOrLoad(PopupManager.TutorialV2);
                var tutorialPopup = popupGO?.GetComponent<TutorialV2Popup>();
                if (tutorialPopup == null && popupGO != null)
                    tutorialPopup = popupGO.AddComponent<TutorialV2Popup>();
                    
                if (tutorialPopup != null)
                    tutorialPopup.ShowEndSession();
            }
            else
            {
                if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
                {
                    var currentAction = Spiro.Tutorial.NewFlow.TutorialSystem.Instance.GetCurrentAction();
                    if (currentAction != null && currentAction.name.Contains("PlaySessionPremium"))
                    {
                        Spiro.Tutorial.NewFlow.TutorialSystem.Instance.CompleteCurrentModule(autoContinue: false);
                    }
                    else if (currentAction != null && currentAction.name.Contains("PureMeditation"))
                    {
                        Spiro.Shared.FtueV4StepAnalytics.TrackPureMeditationEnd("background_completed", userMeditateTime, totalTime);
                        Spiro.Tutorial.NewFlow.TutorialSystem.Instance.CompleteCurrentModule(autoContinue: false);
                        skipRewardPopup = true;
                        Spiro.Shared.GameNavigationService.Instance?.GoHome();
                    }
                }
                else
                {
                    Spiro.Shared.NewTutorialManager.CurrentModule = Spiro.Shared.NewTutorialModule.ShowOffer;
                }
                
                if (rewardPopup != null && !skipRewardPopup)
                    rewardPopup.PresentSessionResult();
            }
        }
        else
        {
            if (rewardPopup != null)
                rewardPopup.PresentSessionResult();
        }
        MeditationManager.Instance.lastCompleteMeditationTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        GameModeManager.Instance.ClearMusicOverride();
        LogSessionEndAnalytics(Spiro.Shared.AnalyticEvent.CompleteMeditate, totalTime);
    }

    private void SyncRemainingTime()
    {
        if (isPaused) return;

        float remaining = Mathf.Round(RemainingSecondsRaw());
        meditateTime = remaining;
        UpdateTimeLabel();

        if (remaining <= 0)
        {
            countdownRunning = false;
            OnTimeEnded();
        }
    }

    // Seconds left in the current session, unrounded and floored at 0. Callers that display it
    // round to whole seconds; callers that decide on it (background timer, IsEndingWithin) use it raw.
    private float RemainingSecondsRaw()
    {
        double adjustedEndTimestamp = endTimestamp + totalPausedTime - (cheatTime * 1000.0);
        return Mathf.Max(0f, (float)(adjustedEndTimestamp - CurrentTimeMs()) / 1000f);
    }

    /// <summary>
    /// True when the session is within <paramref name="seconds"/> of finishing, or has already
    /// finished. False before a session starts, and false whenever the clock is held (user pause,
    /// Tutorial V2 introduce hold) — nothing is running out in those states, and totalPausedTime is
    /// stale until the hold is released so the raw remaining would under-report. Lets callers
    /// suppress interactions that would otherwise land after the session-end handoff.
    /// </summary>
    public bool IsEndingWithin(float seconds)
    {
        if (endTimestamp <= 0.0) return false;                       // no session started yet
        if (isCompleted) return true;                                // already handed off to the reward flow
        if (isPaused || _isTutorialV2IntroducePaused) return false;   // clock is held

        return RemainingSecondsRaw() < seconds;
    }

    private void UpdateTimeLabel()
    {
        int hours = Mathf.FloorToInt(meditateTime / 3600f);
        int minutes = Mathf.FloorToInt((meditateTime % 3600f) / 60f);
        int seconds = Mathf.FloorToInt(meditateTime % 60f);
        if (timeLabel) timeLabel.text = $"{PadZero(hours)}:{PadZero(minutes)}:{PadZero(seconds)}";
    }

    private string PadZero(int value) => value < 10 ? $"0{value}" : $"{value}";

    /// <summary>
    /// Shared tail for both session-end events (<c>complete_meditate</c> = ran to the end,
    /// <c>user_end_meditate</c> = user stopped early). Both carry the same shape so completion
    /// rate can be sliced by mode / track / interruptions in one query.
    /// </summary>
    private void LogSessionEndAnalytics(Spiro.Shared.AnalyticEvent analyticEvent, float elapsedSeconds)
    {
        int doneCount = SaveManager.Get<MiscSaveData>().meditateDoneCount;

        AnalyticsManager.Instance?.LogEvent(analyticEvent, new Dictionary<string, object>
        {
            // `duration` = the session length the user signed up for; `elapsed` = what they
            // actually sat through. Both are on both events so the two are directly comparable.
            { "duration",          Mathf.RoundToInt(totalTime) },
            { "elapsed",           Mathf.RoundToInt(elapsedSeconds) },
            { "mode",              GameModeManager.Instance?.UserIntent.ToString() ?? "unknown" },
            { "music",             MeditationManager.Instance?.currentSong?.key ?? "random" },
            { "interrupted_count", _backgroundExitCount },
            { "session_index",     doneCount },
        });

        AppSessionAnalytics.NotifyMeditationCompleted();
    }

    // Counts a completed meditation session (time-ended, background-ended, or user-ended)
    // toward AdsManager's meditate-count interstitial gate. Called once per session from each
    // of the three mutually-exclusive completion paths, guarded by the shared isCompleted flag.
    private void IncrementMeditateDoneCount()
    {
        var d = SaveManager.Get<MiscSaveData>();
        d.meditateDoneCount++;
        SaveManager.Save(d);

        // Session's over — close any DropPopup toast still showing (e.g. the tutorial "just watch"
        // prompt) so it doesn't linger over the reward/streak popup or the next screen.
        EventManager.Instance.Emit(EventKey.HidePopupFull);
    }

    private async void OnTimeEnded()
    {
        if (isCompleted)
        {
            LogManager.Log("[Audio][NotifDiag] OnTimeEnded — guard BLOCKED (isCompleted already true)");
            return;
        }

        // While backgrounded / screen-locked, the native meditation timer is the source of
        // truth: it stops the music, plays the completion chime, and drives
        // OnBackgroundTimerExpired. On iOS Unity's Update loop keeps running in background
        // (audio active) and can reach here too — bail out so we neither cancel that native
        // timer (which would kill the chime) nor double-handle completion.
        if (_isInBackground)
        {
            LogManager.Log("[Audio][NotifDiag] OnTimeEnded — guard BLOCKED (_isInBackground=true), deferring to native background timer path");
            return;
        }

        LogManager.Log("[Audio][NotifDiag] OnTimeEnded — guards passed, proceeding to DismissNativeUI");
        isCompleted = true;
        IncrementMeditateDoneCount();
        EffectManager.SetMeditationSessionActive(false);
        PopupManager.Instance?.HideMusicPopup();

        // Cancel any pending native background timer — session ended via Unity countdown.
        NativeMediaController.Instance.CancelMeditationTimer();

        if (!rewardPopup)
        {
            LogManager.LogError("RewardPopup is not assigned!");
            return;
        }

        float userMeditateTime = accumulatedMeditateTime + totalTime;
        if (CurrentTimeMs() < MeditationManager.Instance.lastCompleteMeditationTime)
        {
            userMeditateTime = 0;
            // TODO: GameCommunication — meditation.sendIncreaseStarCore(0)
        }

        if (stepCountNode) stepCountNode.SetActive(false);
        if (stepSportCountNode) stepSportCountNode.SetActive(false);
        if (kcalCountNode) kcalCountNode.SetActive(false);
        if (stepPermissionWarningNode) stepPermissionWarningNode.SetActive(false);
        if (caloriePermissionWarningNode) caloriePermissionWarningNode.SetActive(false);

        int _steps = StepSessionManager.Instance.StopSession();
        rewardPopup.SetStepCount(!_stepPermissionDenied ? _steps : 0);

        float _kcal = await FitnessManager.Instance.StopTrackingAndGetCalories();
        rewardPopup.SetCalorieCount(!_caloriePermissionDenied ? _kcal : 0f);

        rewardPopup.SetMeditationTimes(userMeditateTime, totalTime);
        bool skipRewardPopup = false;
        
        if (GameNavigationService.Instance != null && GameNavigationService.Instance.GamePlayIsTutorialV2)
        {
            if (NewTutorialManager.ShouldRunModuleA())
            {
                var popupGO = PopupManager.Instance?.GetOrLoad(PopupManager.TutorialV2);
                var tutorialPopup = popupGO?.GetComponent<TutorialV2Popup>();
                if (tutorialPopup == null && popupGO != null)
                    tutorialPopup = popupGO.AddComponent<TutorialV2Popup>();
                    
                if (tutorialPopup != null)
                {
                    tutorialPopup.ShowEndSession();
                    skipRewardPopup = true;
                }
            }
        }
        
        if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
        {
            var currentAction = Spiro.Tutorial.NewFlow.TutorialSystem.Instance.GetCurrentAction();
            if (currentAction != null && currentAction.name.Contains("PlaySessionPremium"))
            {
                var popupGO = PopupManager.Instance?.GetOrLoad(PopupManager.TutorialPlaySession);
                var tutorialPopup = popupGO?.GetComponent<TutorialPlaySessionPopup>();
                if (tutorialPopup != null)
                {
                    tutorialPopup.ShowEndSession();
                    skipRewardPopup = true;
                }
            }
            else if (currentAction != null && currentAction.name.Contains("PureMeditation"))
            {
                Spiro.Shared.FtueV4StepAnalytics.TrackPureMeditationEnd("completed", userMeditateTime, totalTime);
                Spiro.Tutorial.NewFlow.TutorialSystem.Instance.CompleteCurrentModule(autoContinue: false);
                skipRewardPopup = true;
                Spiro.Shared.GameNavigationService.Instance?.GoHome();
            }
        }
        else if (!NewTutorialManager.ShouldRunModuleA() && (GameNavigationService.Instance == null || !GameNavigationService.Instance.GamePlayIsTutorialV2))
        {
            Spiro.Shared.NewTutorialManager.CurrentModule = Spiro.Shared.NewTutorialModule.ShowOffer;
        }

        if (rewardPopup != null && !skipRewardPopup)
            rewardPopup.PresentSessionResult();

        // meditate.SetActive(false);
        AudioBridge.Instance.Stop();
        AudioController.Instance.Stop();
        AudioController.Instance.DismissNativeUI();
        // Reached only in the foreground (background completion goes through the native timer
        // + OnBackgroundTimerExpired), so playing the chime here is always safe.
        AudioController.Instance.PlaySoundByName("sound_session_complete");
        MeditationManager.Instance.lastCompleteMeditationTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        GameModeManager.Instance.ClearMusicOverride();

        LogSessionEndAnalytics(Spiro.Shared.AnalyticEvent.CompleteMeditate, totalTime);
    }

    public async void OnMeditationEndedByUser()
    {
        if (isCompleted)
        {
            LogManager.Log("[Audio][NotifDiag] OnMeditationEndedByUser — guard BLOCKED (isCompleted already true)");
            return;
        }
        LogManager.Log("[Audio][NotifDiag] OnMeditationEndedByUser — guard passed, proceeding to DismissNativeUI");
        isCompleted = true;
        countdownRunning = false;
        IncrementMeditateDoneCount();

        GameNavigationService.Instance?.ShowInterstitialForMeditationEndedByUser();

        NativeMediaController.Instance.CancelMeditationTimer();
        EffectManager.SetMeditationSessionActive(false);

        if (!rewardPopup)
        {
            LogManager.LogError("RewardPopup is not assigned!");
            return;
        }

        float userMeditateTime = accumulatedMeditateTime + (totalTime - meditateTime);
        if (CurrentTimeMs() < MeditationManager.Instance.lastCompleteMeditationTime)
            userMeditateTime = 0;

        // Tracking AI (Thời gian thiền hoàn thành)
        Spiro.Meditation.AiMeditationService.Instance.TrackMeditationTime(totalTime, userMeditateTime);

        if (stepCountNode) stepCountNode.SetActive(false);
        if (stepSportCountNode) stepSportCountNode.SetActive(false);
        if (kcalCountNode) kcalCountNode.SetActive(false);
        if (stepPermissionWarningNode) stepPermissionWarningNode.SetActive(false);
        if (caloriePermissionWarningNode) caloriePermissionWarningNode.SetActive(false);

        int _steps = StepSessionManager.Instance.StopSession();
        rewardPopup.SetStepCount(!_stepPermissionDenied ? _steps : 0);

        float _kcal = await FitnessManager.Instance.StopTrackingAndGetCalories();
        rewardPopup.SetCalorieCount(!_caloriePermissionDenied ? _kcal : 0f);

        rewardPopup.SetMeditationTimes(userMeditateTime, totalTime);
        bool skipRewardPopup = false;
        
        if (GameNavigationService.Instance != null && GameNavigationService.Instance.GamePlayIsTutorialV2)
        {
            if (NewTutorialManager.ShouldRunModuleA())
            {
                var popupGO = PopupManager.Instance?.GetOrLoad(PopupManager.TutorialV2);
                var tutorialPopup = popupGO?.GetComponent<TutorialV2Popup>();
                if (tutorialPopup == null && popupGO != null)
                    tutorialPopup = popupGO.AddComponent<TutorialV2Popup>();
                    
                if (tutorialPopup != null)
                {
                    tutorialPopup.ShowEndSession();
                    skipRewardPopup = true;
                }
            }
        }
        
        if (Spiro.Tutorial.NewFlow.TutorialSystem.IsUsingNewFlow)
        {
            var currentAction = Spiro.Tutorial.NewFlow.TutorialSystem.Instance.GetCurrentAction();
            if (currentAction != null && currentAction.name.Contains("PlaySessionPremium"))
            {
                var popupGO = PopupManager.Instance?.GetOrLoad(PopupManager.TutorialPlaySession);
                var tutorialPopup = popupGO?.GetComponent<TutorialPlaySessionPopup>();
                if (tutorialPopup != null)
                {
                    tutorialPopup.ShowEndSession();
                    skipRewardPopup = true;
                }
            }
            else if (currentAction != null && currentAction.name.Contains("PureMeditation"))
            {
                Spiro.Shared.FtueV4StepAnalytics.TrackPureMeditationEnd("ended_by_user", userMeditateTime, totalTime);
                Spiro.Tutorial.NewFlow.TutorialSystem.Instance.CompleteCurrentModule(autoContinue: false);
                skipRewardPopup = true;
                Spiro.Shared.GameNavigationService.Instance?.GoHome();
            }
        }
        else
        {
            if (!NewTutorialManager.ShouldRunModuleA())
            {
                Spiro.Shared.NewTutorialManager.CurrentModule = Spiro.Shared.NewTutorialModule.ShowOffer;
            }
        }

        if (rewardPopup != null && !skipRewardPopup)
            rewardPopup.PresentSessionResult();

        // meditate.SetActive(false);
        AudioBridge.Instance.Stop();
        AudioController.Instance.Stop();
        AudioController.Instance.DismissNativeUI();
        AudioController.Instance.PlaySoundByName("sound_session_complete");
        MeditationManager.Instance.lastCompleteMeditationTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        GameModeManager.Instance.ClearMusicOverride();

        LogSessionEndAnalytics(Spiro.Shared.AnalyticEvent.UserEndMeditate, accumulatedMeditateTime + (totalTime - meditateTime));
    }
    
    private void OnUserIntentChanged(GameModeManager.GameMode newIntent)
    {
        UpdateIconMode();
        UpdateConfigButtonVisibility();
    }

    private void OnEffectiveModeChanged(GameModeManager.GameMode newMode)
    {
        // In AutoPlay, update the fish speed/state settings for the new resolved mode.
        // We intentionally do NOT emit ResetFishToBeginState here: resetting mid-swim
        // causes the path to be rebuilt from whatever position the fish are currently at,
        // which can be right at the SafeBounds edge — making the group appear to
        // immediately re-path at the boundary instead of swimming out cleanly.
        // NormalPathState.Update() reads speedMul live from GameModeManager.CurrentFish.speed
        // each frame, so the speed change takes effect without any path disruption.
        if (GameModeManager.Instance.UserIntent == GameModeManager.GameMode.AutoPlay)
        {
            GameModeManager.Instance.SetFishState(newMode);
        }
    }

    private void UpdateIconMode()
    {
        LogManager.Log($"[MeditateController] Meditate mode — UserIntent={GameModeManager.Instance.UserIntent}, EffectiveMode={GameModeManager.Instance.EffectiveMode}");
        meditateModeIcon.sprite = config.GetModeIcon(GameModeManager.Instance.UserIntent);
        UpdateModeNameText();
    }

    private void UpdateModeNameText()
    {
        if (!modeNameText) return;
        if (!ModeNameKeys.TryGetValue(GameModeManager.Instance.UserIntent, out var key))
        {
            modeNameText.text = string.Empty;
            return;
        }
        if (_modeNameLocalized != null) _modeNameLocalized.SetText(key);
        else modeNameText.text = LocalizationService.Resolve(key) ?? key;
    }

    // True if `song` matches the current EffectiveMode by primary or secondary type — same
    // condition MeditationManager.GetTracksForCurrentMode uses to build the pool a random pick
    // is drawn from. Manual mode (EffectiveMode → AudioMode.Manual) still matches on type here;
    // BPM-range filtering only applies to picking a *new* track, not to validating one already held.
    // Returns true (no restriction) if EffectiveMode has no AudioMode mapping (shouldn't happen
    // for a concrete mode, but fail open rather than dropping a valid song).
    private static bool IsSongSuitableForEffectiveMode(SongConfig song)
    {
        var audioMode = GameModeManager.ToAudioMode(GameModeManager.Instance.EffectiveMode);
        if (audioMode == null) return true;
        return song.primaryType == audioMode.Value || song.secondaryType == audioMode.Value;
    }

    public void PauseMeditationByButton()
    {
        FunnelTrackingService.Instance.SetFeatureName("play_mode");
        FtueV3StepAnalytics.TrackMeditationSessionInteraction(FtueV3Interaction.ChooseModePause, legacyStepName: "MeditatePlaySound");
        VibrationHelper.Vibrate();

        // When the Settings music toggle is off, nothing is playing during the session, so
        // AudioController.Pause() no-ops and never emits AudioPlayStateChanged(false) — the event
        // that pauses the countdown and shows the ChooseMode popup. Capture whether audio was
        // actually playing BEFORE calling Pause(), and if it wasn't, drive the pause handler
        // directly so the pause button behaves the same whether music is on or off.
        bool wasPlaying = AudioController.Instance.IsPlayingAudio();
        AudioController.Instance.Pause();
        if (!wasPlaying && !isPaused)
            OnAudioPlayStateChanged(false);

        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.PauseMeditate, new Dictionary<string, object> { { "source", "button" } });
    }

    public void BackToMenu()
    {
        TutorialStepAnalytics.TrackInteraction("RewardPanelContinue", new Dictionary<string, object>
        {
            { "Star_core", MeditationManager.Instance.starCore },
            { "Zen_point", MeditationManager.Instance.zenPoint },
        }); // no-op outside the tutorial
        LogManager.Log("[Audio][NotifDiag] BackToMenu — relying on OnDisable() for native UI teardown (no direct DismissNativeUI/ExitMeditationMode call here)");
        //MeditationManager.Instance.meditateTime = 0;
        AudioController.Instance.Stop();
        if (rewardPopup) rewardPopup.HideAll();
        rewardPopup.ResetText();
        PopupManager.Instance?.HideChooseMode();
        Spiro.Home.HomeSceneManager.RequestReopenChooseModeOnReturn();
        EventManager.Instance.Emit(EventKey.ExitGame);
    }

    private void UpdateSongName(string name)
    {
        if (soundName) soundName.text = FormatSongName(name);
    }

    private string FormatSongName(string name)
    {
        string separator = name.Contains("_") ? "_" : " ";
        var parts = name.Split(separator[0]);
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length > 0)
                parts[i] = char.ToUpper(parts[i][0]) + parts[i].Substring(1).ToLower();
        }
        return string.Join(" ", parts);
    }

    private void GetCorrectBackgroundFishTank()
    {
        var mgr = MeditationManager.Instance;
        var fishTank = mgr.allFishTanks.Find(ft => ft.isBackground);

        if (fishTank == null)
        {
            var listFishTank = mgr.activeFishTanks;
            if (listFishTank.Count > 0)
                fishTank = listFishTank[0];
            else
                fishTank = mgr.bestFishTank;

            mgr.SetFishTankToDecor(fishTank);
        }

        if (fishTank == null && mgr.allFishTanks.Count > 0)
            fishTank = mgr.allFishTanks[0];

        if (fishTank == null)
        {
            LogManager.LogError("No fish tank found");
            return;
        }

        mgr.SetFishTankToDecor(fishTank);
    }

    private IEnumerator SpawnPedestal()
    {
        yield return new WaitUntil(() => PedestalManager.Instance != null);

        var mgr = MeditationManager.Instance;
        
        if (GameNavigationService.Instance != null && GameNavigationService.Instance.GamePlayIsTutorialV2)
        {
            var setup = GameNavigationService.Instance.TutorialV2Setup;
            if (setup.HasValue)
            {
                DecorSpawnService.SpawnPedestal(setup.Value.rarity, setup.Value.pedestalId);
                yield break;
            }
        }
        
        // Spawn the pedestal from the main background tank (the one flagged isBackground and set as
        // decor in GetCorrectBackgroundFishTank), NOT activeFishTanks[0]. For free users these are
        // the same tank, but a subscriber can have several active tanks where activeFishTanks[0] is
        // not the chosen background — using it would mismatch the pedestal (and therefore the
        // landscape decor slots) against the fish/landscape that follow the background tank.
        var fishTank = mgr.backgroundFishTank;
        LogManager.Log($"[MeditateController] spawnPedestal: backgroundFishTankId={fishTank?.id}");
        if (fishTank == null) yield break;
        LogManager.Log($"[MeditateController] spawning pedestal: rarity={fishTank.rarity}, id={fishTank.pedestalId}");
        DecorSpawnService.SpawnPedestal(fishTank.rarity, fishTank.pedestalId);
    }

    private IEnumerator SpawnLandscape()
    {
        yield return new WaitUntil(() => PedestalManager.Instance != null);

        var mgr = MeditationManager.Instance;
        
        if (GameNavigationService.Instance != null && GameNavigationService.Instance.GamePlayIsTutorialV2)
        {
            var setup = GameNavigationService.Instance.TutorialV2Setup;
            if (setup.HasValue && setup.Value.landscapes != null && setup.Value.landscapes.Count > 0)
            {
                yield return new WaitUntil(() => PedestalManager.Instance != null && PedestalManager.Instance.GetCurrentGroup() != null);
                
                var group = PedestalManager.Instance.GetCurrentGroup();
                int count = group.GetPedestalCount();
                
                var sortedSlots = new System.Collections.Generic.List<(int index, UnityEngine.Vector3 position)>();
                for(int i = 0; i < count; i++) {
                    sortedSlots.Add((i, group.GetDecorPosition(i).position));
                }
                
                // Sort by Y descending (top to bottom), then X ascending (left to right)
                sortedSlots.Sort((a, b) => {
                    float yDiff = b.position.y - a.position.y;
                    if (UnityEngine.Mathf.Abs(yDiff) > 0.1f) return yDiff.CompareTo(0);
                    return a.position.x.CompareTo(b.position.x);
                });

                // Remember which physical pedestal slot each config landscape landed on so
                // OfferPremiumPopup can grant the bought tank with the identical arrangement — by
                // then the pedestal group is cleared, so the sort can't be recomputed there.
                var assignedSlots = new List<int>(setup.Value.landscapes.Count);

                var mockLandscapes = new List<LandscapeSpawnRequest>();
                for (int i = 0; i < setup.Value.landscapes.Count; i++)
                {
                    if (i >= sortedSlots.Count) break;
                    int assignedSlotIndex = sortedSlots[i].index;
                    assignedSlots.Add(assignedSlotIndex);

                    var mockCfg = setup.Value.landscapes[i];
                    
                    string rarityStr = mockCfg.rarity switch {
                        Rarity.Common => "common",
                        Rarity.Rare => "rare",
                        Rarity.SuperRare => "super_rare",
                        Rarity.Epic => "epic",
                        Rarity.Legend => "legend",
                        Rarity.SuperLegend => "super_legend",
                        _ => "common"
                    };
                    
                    var rarityConfig = Spiro.Inventory.LandscapeManager.GetConfig(rarityStr);
                    bool useAnimation = rarityConfig != null && rarityConfig.useAnimation;
                    bool creatureAnim = rarityConfig != null && rarityConfig.creatureAnimated;
                    
                    bool wantCreature = !string.IsNullOrEmpty(mockCfg.creatureName) && mockCfg.creatureName != "none";

                    mockLandscapes.Add(new LandscapeSpawnRequest(
                        -999 - i, 
                        mockCfg.name, 
                        assignedSlotIndex, 
                        useAnimation, 
                        wantCreature ? new Creature { useAnimation = creatureAnim, name = mockCfg.creatureName } : null
                    ));
                }
                DecorSpawnService.SpawnLandscapes(mockLandscapes);
                GameNavigationService.Instance.TutorialV2LandscapeSlots = assignedSlots;
                yield break;
            }
        }
        
        LogManager.Log($"[MeditateController] spawnLandscape: listLandscapeDecor={mgr.listLandscapeDecor.Count}");

        var requests = mgr.listLandscapeDecor.Select(decor => new LandscapeSpawnRequest(
            decor.id, decor.name, decor.pedestalPos, decor.useAnimation, decor.creature));
        DecorSpawnService.SpawnLandscapes(requests);
    }

    private IEnumerator SpawnFish()
    {
        yield return new WaitUntil(() => PedestalManager.Instance != null);

        var mgr = MeditationManager.Instance;
        
        if (GameNavigationService.Instance != null && GameNavigationService.Instance.GamePlayIsTutorialV2)
        {
            var setup = GameNavigationService.Instance.TutorialV2Setup;
            if (setup.HasValue && setup.Value.fishNames != null && setup.Value.fishNames.Count > 0)
            {
                var mockFishes = new List<FishSpawnRequest>();
                foreach (var fishName in setup.Value.fishNames)
                {
                    // Provide a basic mock renderer so FishBoidManager doesn't default it to Fish1
                    var mockRenderer = new FishRendererData
                    {
                        type = (int)fishName + 1,
                        fin = 1,
                        tail = 1,
                        rarity = 1
                    };
                    mockFishes.Add(new FishSpawnRequest(fishName, mockRenderer));
                }
                DecorSpawnService.SpawnFishes(mockFishes,
                    afterSpawn: () => EventManager.Instance.Emit(EventKey.ResetFishToBeginState));
                yield break;
            }
        }
        var requests = mgr.listFishDecor.Select(fishItem => new FishSpawnRequest(
            FishNameHelper.GetFishName(fishItem.name), mgr.GetFishRendererById(fishItem.id)));

        DecorSpawnService.SpawnFishes(requests,
            afterSpawn: () => EventManager.Instance.Emit(EventKey.ResetFishToBeginState));
    }

    private void UpdateAudioByEarphone(bool pause)
    {
        if (!AudioController.Instance) return;

        if (pause)
        {
            AudioController.Instance.Pause(); // fires AudioPlayStateChanged(false) → OnAudioPlayStateChanged
            AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.PauseMeditate, new Dictionary<string, object> { { "source", "earphone" } });
        }
        // Resume is handled by PopupChooseMode.OnEarPhoneStatus → OnResumeButtonClicked,
        // which checks for time/mode changes before resuming.
    }

    // Called by AudioController whenever play/pause changes — including from OS controls.
    // Syncs button sprite, countdown, and pause-time tracking to match actual audio state.
    private void OnAudioPlayStateChanged(bool isPlaying)
    {
        var pauseBtnImage = pauseBtn?.GetComponent<Image>();
        if (isPlaying)
        {
            if (pauseBtnImage) pauseBtnImage.sprite = playSprite;
            countdownTimer = 1f;
            countdownRunning = true;
            
            // Hide choose mode popup
            PopupManager.Instance?.HideChooseMode();

            LogManager.Log($"[Audio] MeditateController.OnAudioPlayStateChanged(play) isRestartSession={MeditationManager.Instance.isRestartSession} isInBackground={_isInBackground}");
            if (MeditationManager.Instance.isRestartSession)
            {
                EventManager.Instance.Emit(EventKey.ResetFishToBeginState);

                MeditationManager.Instance.isRestartSession = false;
                _isRestarting = true;
                // Bank the time already meditated in the segment being abandoned before the
                // timer is reset below, so restarting via PopupChooseMode never loses it.
                accumulatedMeditateTime += Mathf.Max(0f, totalTime - meditateTime);
                isPaused = false; // prevent wrong pauseDuration calculation below
                pauseStartTime = 0;
                totalPausedTime = 0;
                cheatTime = 0;
                meditateTime = MeditationManager.Instance.meditateTime * 60f;
                totalTime = meditateTime;
                AudioController.Instance.SetMeditateDuration(meditateTime * 1000f);
                endTimestamp = CurrentTimeMs() + meditateTime * 1000.0;
                UpdateTimeLabel();

                // Restart step/fitness session for the new run.
                bool isMoveMode = GameModeManager.Instance.UserIntent == GameModeManager.GameMode.Move;
                bool isSportMode = GameModeManager.Instance.UserIntent == GameModeManager.GameMode.Sport;
                if (stepCountNode) stepCountNode.SetActive(false);
                if (stepSportCountNode) stepSportCountNode.SetActive(false);
                if (kcalCountNode) kcalCountNode.SetActive(false);
                if (stepPermissionWarningNode) stepPermissionWarningNode.SetActive(false);
                if (caloriePermissionWarningNode) caloriePermissionWarningNode.SetActive(false);
                _stepPermissionDenied = false;
                _caloriePermissionDenied = false;
                _stepPermissionSettingsOpened = false;
                _caloriePermissionSettingsOpened = false;
                if (isMoveMode) ActivateMoveMode();
                if (isSportMode) ActivateSportMode();

                // Start a fresh song for the current mode.
                MeditationManager.Instance.ClearCurrentSong();
                AudioController.Instance.PlayRandomMusic();

                // _isRestarting is normally cleared by the follow-up AudioPlayStateChanged(true)
                // the new track fires once it starts (the `else if (_isRestarting)` branch below).
                // With the Settings music toggle off, PlayRandomMusic skips playback and never
                // emits that event, so the guard would stay stuck true — suppressing the ChooseMode
                // popup and isPaused on the next pause. Clear it now since no second event is coming.
                if (!AudioController.Instance.MusicEnabled)
                    _isRestarting = false;
            }
            else if (_isRestarting)
            {
                // New song started after restart — timer already set; clear guard.
                _isRestarting = false;
            }
            else
            {
                // Resume
            }
            UpdateIconMode();

            if (isPaused)
            {
                double pauseDuration = CurrentTimeMs() - pauseStartTime;
                totalPausedTime += pauseDuration;
                isPaused = false;
                SyncRemainingTime();
            }

            // Resume step tracking for either mode that tracks steps (Move or Sport — they
            // share the same StepSessionManager session). Resume calorie tracking only for
            // Sport. If the user switched to a non-tracking mode, the relevant session stays
            // Paused until they return.
            bool resumeMoveMode = GameModeManager.Instance.UserIntent == GameModeManager.GameMode.Move;
            bool resumeSportMode = GameModeManager.Instance.UserIntent == GameModeManager.GameMode.Sport;
            if (resumeMoveMode || resumeSportMode)
                StepSessionManager.Instance.ResumeSession();
            if (resumeSportMode)
                FitnessManager.Instance.ResumeSession();
        }
        else
        {
            if (pauseBtnImage) pauseBtnImage.sprite = pauseSprite;
            countdownRunning = false;
            StepSessionManager.Instance.PauseSession();
            FitnessManager.Instance.PauseSession();

            // Suppress popup during the brief stop/start while restarting the song, and
            // while entering Manual mode (where Stop() fires this before ManualPopup shows).
            if (!isCompleted && !_isRestarting && !_isEnteringManualMode)
                PopupManager.Instance?.ShowChooseMode(ChooseModeState.Pause, meditateTime, "meditate_pause");

            if (!_isRestarting && !isPaused)
            {
                isPaused = true;
                pauseStartTime = CurrentTimeMs();
            }
        }
    }

    private void OnStepsUpdated(int steps)
    {
        bool isSportMode = GameModeManager.Instance.UserIntent == GameModeManager.GameMode.Sport;
        var countLabel = isSportMode ? stepSportCountLabel : stepCountLabel;
        var unitLabel = isSportMode ? stepSportUnitLabel : stepUnitLabel;
        var unitLabelLocalized = isSportMode ? _stepSportUnitLabelLocalized : _stepUnitLabelLocalized;
        if (countLabel) countLabel.text = steps.ToString("N0");
        SetUnitLabelText(unitLabel, unitLabelLocalized, steps <= 1 ? "step_singular" : "step_plural");
    }

    // Sport-mode calorie display has its own dedicated UI fields, pushed by FitnessManager's
    // OnCaloriesUpdated event (local estimate ticks + Health Connect reconciliation), the
    // same event-driven shape as OnStepsUpdated above.
    private void OnCaloriesUpdatedHandler(float kcal)
    {
        if (kcalCountLabel) kcalCountLabel.text = kcal.ToString("N0");
        SetUnitLabelText(kcalUnitLabel, _kcalUnitLabelLocalized, "kcal");
    }

    private void UpdateLoadingStatus(bool isLoading)
    {
        if (!loading) return;

        if (isLoading)
        {
            loading.SetActive(true);
        }
        else
        {
            Invoke(nameof(HideLoading), 1f);
        }
    }

    private void UpdateToggleMeditateChanged(bool isOn)
    {
        if (SaveManager.Get<CheatSaveData>().fabVisible && CheatManager.CheatTimeMeditation)
            cheatNode.SetActive(isOn);
        if (CheatManager.CheatBackground)
            cheatBackground.SetActive(isOn);
        if (CheatManager.CheatPedestal)
            cheatPedestal.SetActive(isOn);
    }

    private void HideLoading()
    {
        if (loading) loading.SetActive(false);
    }

    public void OnPreviousTrackBtn()
    {
        // Premium feature — blocked for users without an active subscription benefit.
        if (!SubscriptionService.HasBenefit()) return;
        VibrationHelper.Vibrate();
        AudioController.Instance.PlayPrevious();
        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.NavigateTrack, new Dictionary<string, object> { { "direction", "previous" } });
    }

    public void OnNextTrackBtn()
    {
        // Premium feature — blocked for users without an active subscription benefit.
        if (!SubscriptionService.HasBenefit()) return;
        VibrationHelper.Vibrate();
        AudioController.Instance.PlayNext();
        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.NavigateTrack, new Dictionary<string, object> { { "direction", "next" } });
    }

    public void OnChangeModeBtn()
    {
        // Premium feature — blocked for users without an active subscription benefit.
        if (!SubscriptionService.HasBenefit()) return;
        VibrationHelper.Vibrate();
        currentPlayMode = (PlayMode)(((int)currentPlayMode + 1) % playModeSprites.Length);
        MeditationManager.Instance.lastSelectedPlayMode = currentPlayMode;
        UpdatePlayMode();
        AudioController.Instance.SetPlayMode(currentPlayMode);
        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ChangePlayMode, new Dictionary<string, object> { { "mode", currentPlayMode.ToString() } });
    }

    private void UpdatePlayMode()
    {
        if (changeModeButton && playModeSprites.Length > (int)currentPlayMode)
            changeModeButton.sprite = playModeSprites[(int)currentPlayMode];
    }

    public void CheatAddTime(string customData)
    {
        if (isCompleted)
        {
            LogManager.LogWarning("Cannot cheat time after meditation is completed");
            return;
        }

        // Parse with InvariantCulture so "0.5" is read as half a minute on every device — the
        // default TryParse uses the device locale, where a comma-decimal culture would treat the
        // '.' as a group separator and turn "0.5" into 5 (i.e. +5m instead of +30s).
        if (!float.TryParse(customData, NumberStyles.Float, CultureInfo.InvariantCulture, out float cheatValue) || cheatValue <= 0)
        {
            LogManager.LogWarning($"Invalid cheat value: {customData}");
            return;
        }
        
        double currentTime = CurrentTimeMs();
        if (currentTime - lastCheatTime < CHEAT_COOLDOWN * 1000.0) return;
        lastCheatTime = currentTime;

        float secondsToAdd = cheatValue * 60f;
        cheatTime += secondsToAdd;
        UpdateTimeLabel();

        ShowCheatText($"+{FormatCheatDuration(secondsToAdd)}");
    }

    // Formats a duration (in seconds) using its largest natural unit — seconds under a minute,
    // minutes under an hour, hours otherwise — showing a fractional part only when the value
    // isn't whole (e.g. 90s -> "1.5m", 300s -> "5m", 18000s -> "5h").
    private static string FormatCheatDuration(float seconds)
    {
        if (seconds < 60f)
            return $"{Mathf.RoundToInt(seconds)}s";
        if (seconds < 3600f)
            return $"{(seconds / 60f).ToString("0.#", CultureInfo.InvariantCulture)}m";
        return $"{(seconds / 3600f).ToString("0.#", CultureInfo.InvariantCulture)}h";
    }

    private void ShowCheatText(string text)
    {
        if (!cheatTimeLabel) return;

        cheatTimeLabel.text = text;
        cheatTimeLabel.gameObject.SetActive(true);

        var cg = cheatTimeLabel.GetComponent<CanvasGroup>();
        if (!cg) cg = cheatTimeLabel.gameObject.AddComponent<CanvasGroup>();
        cg.alpha = 1f;

        DOTween.Kill(cheatTimeLabel.transform);
        DOTween.Sequence()
            .AppendInterval(0.5f)
            .Append(DOTween.To(() => cg.alpha, x => cg.alpha = x, 0f, 1f))
            .OnComplete(() => cheatTimeLabel.gameObject.SetActive(false));
    }

    public void OnOpenPermissionSettingsBtn()
    {
        VibrationHelper.Vibrate();
        // Don't wait to find out whether the user actually grants it in Settings — the next
        // foreground return (OnApplicationPause(false)) treats this as granted unconditionally.
        _stepPermissionSettingsOpened = true;
        StepSessionManager.Instance.OpenAppSettings();
    }

    public void OnOpenCaloriePermissionSettingsBtn()
    {
        VibrationHelper.Vibrate();
        _caloriePermissionSettingsOpened = true;
        FitnessManager.Instance.OpenAppSettings();
    }

    public void OnOpenHealthConnectSetting()
    {
        VibrationHelper.Vibrate();
        // Additive escape hatch alongside OnOpenCaloriePermissionSettingsBtn (see
        // fitness_calories.md) — also treated as "granted" on the next foreground return.
        _caloriePermissionSettingsOpened = true;
        FitnessManager.Instance.OpenHealthConnectSettings();
    }

    // Consumes _stepPermissionSettingsOpened / _caloriePermissionSettingsOpened after a foreground
    // return following a settings-button tap (see OnOpenPermissionSettingsBtn/
    // OnOpenCaloriePermissionSettingsBtn/OnOpenHealthConnectSetting). We deliberately do NOT re-run
    // CheckAndRequestPermission/CheckAndRequestSportPermissions here — that could re-show a native
    // permission dialog. Instead we optimistically treat the permission as granted, hide the
    // warning, and start the real tracking session directly; if the user didn't actually grant it,
    // the sensor/API simply never reports data and the count stays at 0.
    private void HandlePermissionSettingsReturn()
    {
        if (!_stepPermissionSettingsOpened && !_caloriePermissionSettingsOpened) return;

        var intent = GameModeManager.Instance.UserIntent;
        bool isMoveMode = intent == GameModeManager.GameMode.Move;
        bool isSportMode = intent == GameModeManager.GameMode.Sport;

        if (_stepPermissionSettingsOpened)
        {
            _stepPermissionSettingsOpened = false;
            if (isMoveMode || isSportMode) TreatStepPermissionAsGranted(isSportMode);
        }

        if (_caloriePermissionSettingsOpened)
        {
            _caloriePermissionSettingsOpened = false;
            if (isSportMode) TreatCaloriePermissionAsGranted();
        }
    }

    private void TreatStepPermissionAsGranted(bool isSportMode)
    {
        _stepPermissionDenied = false;
        if (stepPermissionWarningNode) stepPermissionWarningNode.SetActive(false);

        var countNode = isSportMode ? stepSportCountNode : stepCountNode;
        var countLabel = isSportMode ? stepSportCountLabel : stepCountLabel;
        var unitLabel = isSportMode ? stepSportUnitLabel : stepUnitLabel;
        var unitLabelLocalized = isSportMode ? _stepSportUnitLabelLocalized : _stepUnitLabelLocalized;

        if (StepSessionManager.Instance.State == StepSessionManager.SessionState.Idle)
        {
            if (countLabel) countLabel.text = "0";
            SetUnitLabelText(unitLabel, unitLabelLocalized, "step_singular");
            StepSessionManager.Instance.StartSession();
        }
        if (countNode) countNode.SetActive(true);
    }

    private void TreatCaloriePermissionAsGranted()
    {
        _caloriePermissionDenied = false;
        if (caloriePermissionWarningNode) caloriePermissionWarningNode.SetActive(false);

        if (FitnessManager.Instance.State == FitnessManager.SessionState.Idle)
        {
            if (kcalCountLabel) kcalCountLabel.text = "0";
            FitnessManager.Instance.StartTracking();
        }
        SetUnitLabelText(kcalUnitLabel, _kcalUnitLabelLocalized, "kcal");
        if (kcalCountNode) kcalCountNode.SetActive(true);
    }

    private async void ActivateSportMode()
    {
        // Step 1: sensor permission only (ACTIVITY_RECOGNITION). The Health Connect step
        // permission is skipped here because it is bundled with the calorie permission below
        // into a single combined Health Connect dialog, reducing the number of system prompts.
        bool stepGranted = await StepSessionManager.Instance.CheckAndRequestPermission(skipHealthConnect: true);
        if (!stepGranted)
        {
            _stepPermissionDenied = true;
            if (stepPermissionWarningNode) stepPermissionWarningNode.SetActive(true);
        }
        else if (StepSessionManager.Instance.State == StepSessionManager.SessionState.Idle)
        {
            if (stepSportCountLabel) stepSportCountLabel.text = "0";
            SetUnitLabelText(stepSportUnitLabel, _stepSportUnitLabelLocalized, "step_singular");
            if (stepSportCountNode) stepSportCountNode.SetActive(true);
            StepSessionManager.Instance.StartSession();
        }
        else
        {
            // ResumeSession() may run before this async method completes (it fires while we
            // await the permission check). If the session is already Running, the user
            // switched back to Sport mode from another mode — preserve the accumulated steps
            // instead of resetting (mirrors ActivateMoveMode()'s Idle check).
            int steps = StepSessionManager.Instance.TotalSteps;
            if (stepSportCountLabel) stepSportCountLabel.text = steps.ToString("N0");
            SetUnitLabelText(stepSportUnitLabel, _stepSportUnitLabelLocalized, steps <= 1 ? "step_singular" : "step_plural");
            if (stepSportCountNode) stepSportCountNode.SetActive(true);
        }

        // Step 2: one combined Health Connect dialog for both step-read and calorie-read.
        // Skipped entirely when physical activity permission was denied — Sport mode can't
        // track anything without it, so there's no reason to prompt for (or warn about)
        // Health Connect permissions on top of the step warning already shown above.
        if (!stepGranted) return;

        var (_, caloriesGranted, hcAvailable) = await FitnessManager.Instance.CheckAndRequestSportPermissions();

        if (!hcAvailable)
            StepSessionManager.Instance.MaybeShowHealthConnectInstallPrompt();

        if (!caloriesGranted)
        {
            _caloriePermissionDenied = true;
            if (kcalCountNode) kcalCountNode.SetActive(false);
            if (caloriePermissionWarningNode) caloriePermissionWarningNode.SetActive(true);
        }
        else
        {
            _caloriePermissionDenied = false;
            if (caloriePermissionWarningNode) caloriePermissionWarningNode.SetActive(false);
            // If the session is already Running/Paused, the user switched back to Sport mode from
            // another mode — preserve the accumulated kcal instead of resetting.
            if (FitnessManager.Instance.State == FitnessManager.SessionState.Idle)
            {
                if (kcalCountLabel) kcalCountLabel.text = "0";
                FitnessManager.Instance.StartTracking();
            }
            else
            {
                // Loops were never stopped while switched away — refresh the label immediately
                // instead of waiting for the next estimate tick to fire OnCaloriesUpdated.
                if (kcalCountLabel) kcalCountLabel.text = FitnessManager.Instance.CurrentDisplayedCalories.ToString("N0");
            }
            SetUnitLabelText(kcalUnitLabel, _kcalUnitLabelLocalized, "kcal");
            if (kcalCountNode) kcalCountNode.SetActive(true);
        }
    }

    private async void ActivateMoveMode()
    {
        bool granted = await StepSessionManager.Instance.CheckAndRequestPermission();
        if (!granted)
        {
            _stepPermissionDenied = true;
            if (stepPermissionWarningNode) stepPermissionWarningNode.SetActive(true);
            return;
        }

        // ResumeSession() runs before this async method completes (it fires while we await
        // the permission check). If the session is already Running, the user switched back to
        // Walk mode from another mode — preserve their accumulated count instead of resetting.
        if (StepSessionManager.Instance.State == StepSessionManager.SessionState.Idle)
        {
            if (stepCountLabel) stepCountLabel.text = "0";
            SetUnitLabelText(stepUnitLabel, _stepUnitLabelLocalized, "step_singular");
            if (stepCountNode) stepCountNode.SetActive(true);
            StepSessionManager.Instance.StartSession();
        }
        else
        {
            int steps = StepSessionManager.Instance.TotalSteps;
            if (stepCountLabel) stepCountLabel.text = steps.ToString("N0");
            SetUnitLabelText(stepUnitLabel, _stepUnitLabelLocalized, steps <= 1 ? "step_singular" : "step_plural");
            if (stepCountNode) stepCountNode.SetActive(true);
        }
    }

    private static double CurrentTimeMs()
    {
        return System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
    
}
