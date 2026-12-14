using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Utilities;
using Spiro.Shared;
using Spiro.Shop;

public enum ChooseModeState
{
    Start,
    Pause
}

public class PopupChooseMode : MonoBehaviour
{
    [SerializeField] private GameObject bannerAds;
    [SerializeField] private Button homeButton;
    [SerializeField] private Button meditateButton;
    [SerializeField] private Button openTrackMusicButton;

    [SerializeField] private GameObject bottomStart;
    [SerializeField] private GameObject bottomPause;
    [SerializeField] private Button resumeBtn;
    [SerializeField] private Button endBtn;
    
    [SerializeField] private Button lockBtn;
    
// ── Picker root nodes – assign in Unity editor
    [SerializeField] private GameObject hourPickerNode;
    [SerializeField] private GameObject minutePickerNode;

// ── Hour picker lock icon – assign in Unity editor. Shown when the user has no
// subscription benefit (hour picker is locked at 0 and blocked from scrolling),
// hidden when they do. See ApplyBenefitLimits().
    [SerializeField] private GameObject hourPickerLockIcon;

// ── Picker font size (highlighted/center item)
    [SerializeField, Tooltip("Font size for highlighted (center) picker item. Default 50.")]
    private int highlightFontSize = 50;

// ── Picker instances
    private ScrollPicker _hourPicker   = null;
    private ScrollPicker _minutePicker = null;

// ── Auto-zero-minute on first hour change (session-scoped)
    // True once the user has made their first picker interaction, disabling the auto-zero.
    // Static so it survives popup close/reopen within the same app session.
    private static bool _sessionAutoMinuteHandled = false;
    // Guard that suppresses auto-zero during programmatic SetValue calls.
    private bool _suppressAutoMinute = false;
    
    // Needed because the popup prefab + its pickers survive RestartLoginFlow, and OnEnable's
    // ApplyBenefitLimits() writes the stale picker value back into meditateTime before RestoreFromManager
    // runs — so clearing meditateTime alone isn't enough.
    private static bool _resetTimeToDefault = false;

// ── Lifecycle ────────────────────────────────────────────────
    private bool _initialized = false;
    
    public static ChooseModeState CurrentState { get; private set; } = ChooseModeState.Start;
    
    public static void ResetSessionState()
    {
        _sessionAutoMinuteHandled = false;
        CurrentState = ChooseModeState.Start;
        _resetTimeToDefault = true;
    }

    // The mode and time (in minutes) that were active when the session was paused.
    // Captured by SetState(Pause) and SetMeditateTime(). Used by ApplyRestartCheck to
    // detect whether the user actually changed anything before resuming.
    private GameModeManager.GameMode _finalMode;
    private int _finalTime; // minutes

    // --- Background earphone resume detection ---
    // On Android, pressing the earphone play button while the app is backgrounded causes
    // Android to bring the app to the foreground (~8 ms) BEFORE the media button event
    // arrives via UnitySendMessage. Both happen in the same Unity frame, so a plain
    // "_isInBackground" flag is already false by the time OnNativePlay fires.
    //
    // Fix: set this flag true on OnApplicationPause(false) and auto-clear it after 2 frames
    // via a coroutine. Since OnNativePlay from an earphone wakeup always fires in the same
    // frame as OnApplicationPause(false), it will still see the flag as true.
    // If no OnNativePlay arrives (user just returned to foreground normally), the coroutine
    // clears the flag so the next manual earphone press applies changes correctly.
    private bool _resumedFromBackground = false;
    private Coroutine _clearResumedFlagCoroutine = null;

    private void Awake()
    {
        if (homeButton) homeButton.onClick.AddListener(OnHomeButtonClicked);
        if (meditateButton) meditateButton.onClick.AddListener(OnMeditateButtonClicked);
        if (openTrackMusicButton) openTrackMusicButton.onClick.AddListener(OnOpenTrackMusicButtonClicked);
        
        if (resumeBtn) resumeBtn.onClick.AddListener(OnResumeButtonClicked);
        if (endBtn) endBtn.onClick.AddListener(OnEndButtonClicked);
        if (lockBtn) lockBtn.onClick.AddListener(OnLockButtonClicked);

        Init();
    }

    private void OnDestroy()
    {
        if (homeButton) homeButton.onClick.RemoveListener(OnHomeButtonClicked);
        if (meditateButton) meditateButton.onClick.RemoveListener(OnMeditateButtonClicked);
        if (openTrackMusicButton) openTrackMusicButton.onClick.RemoveListener(OnOpenTrackMusicButtonClicked);
        
        if (resumeBtn) resumeBtn.onClick.RemoveListener(OnResumeButtonClicked);
        if (endBtn) endBtn.onClick.RemoveListener(OnEndButtonClicked);
        if (lockBtn) lockBtn.onClick.RemoveListener(OnLockButtonClicked);
    }

    private void OnEnable()
    {
        EventManager.Instance.On(EventKey.NativePlay, OnNativePlay);
        EventManager.Instance.On<GameModeManager.GameMode>(EventKey.PlayModeButtonSelected, OnPlayModeButtonSelected);
        if (SubscriptionService.Instance != null)
            SubscriptionService.Instance.OnSubscriptionChanged += OnSubscriptionChanged;
        ApplyBenefitLimits();
        RestoreFromManager();
    }

    private void OnDisable()
    {
        EventManager.Instance.Off(EventKey.NativePlay, OnNativePlay);
        EventManager.Instance.Off<GameModeManager.GameMode>(EventKey.PlayModeButtonSelected, OnPlayModeButtonSelected);
        if (SubscriptionService.Instance != null)
            SubscriptionService.Instance.OnSubscriptionChanged -= OnSubscriptionChanged;
    }

    // Re-applies picker limits if the subscription/premium benefit changes while the
    // popup is open (mirrors ModeButton.OnSubscriptionChanged).
    private void OnSubscriptionChanged(bool hasBenefit)
    {
        ApplyBenefitLimits();
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused)
        {
            // App going to background. Cancel any pending coroutine and clear the flag so
            // the next resume starts from a clean state.
            if (_clearResumedFlagCoroutine != null) { StopCoroutine(_clearResumedFlagCoroutine); _clearResumedFlagCoroutine = null; }
            _resumedFromBackground = false;
            LogManager.Log("[Audio] PopupChooseMode.OnApplicationPause → background, _resumedFromBackground=false");
        }
        else
        {
            // App returning to foreground. Raise the flag so OnNativePlay (if it arrives in
            // this same frame via earphone wakeup) knows it is a background resume.
            // The coroutine clears the flag after 2 frames so normal foreground usage is unaffected.
            _resumedFromBackground = true;
            if (_clearResumedFlagCoroutine != null) StopCoroutine(_clearResumedFlagCoroutine);
            _clearResumedFlagCoroutine = StartCoroutine(ClearResumedFlagAfterDelay());
            LogManager.Log("[Audio] PopupChooseMode.OnApplicationPause → foreground, _resumedFromBackground=true (will auto-clear in 2 frames)");
        }
    }

    // Clears _resumedFromBackground after 2 frames.
    // 2 frames is enough because the earphone UnitySendMessage always arrives within the
    // same frame as OnApplicationPause(false). If no OnNativePlay fires by then, the user
    // returned to foreground manually — clear the flag so the next earphone press is treated
    // as a normal foreground resume and applies any mode/time changes correctly.
    private IEnumerator ClearResumedFlagAfterDelay()
    {
        yield return null;
        yield return null;
        _resumedFromBackground = false;
        _clearResumedFlagCoroutine = null;
        LogManager.Log("[Audio] PopupChooseMode: _resumedFromBackground auto-cleared after 2 frames");
    }

    private void Update()
    {
        _hourPicker?.Update(Time.deltaTime);
        _minutePicker?.Update(Time.deltaTime);
    }
    
    private void Init()
    {
        if (_initialized) return;
        _initialized = true;

        _hourPicker   = MakePicker(hourPickerNode,   0, 23, 0);
        _minutePicker = MakePicker(minutePickerNode, 0, 59, 0);

        // Rewire callbacks now that both pickers exist so the hour callback can reference _minutePicker.
        _hourPicker.onValueChanged = (value) =>
        {
            if (!_suppressAutoMinute && !_sessionAutoMinuteHandled)
            {
                // User changed hour before touching minute — zero out minute automatically.
                _suppressAutoMinute = true;
                _minutePicker?.SetValue(0);
                _suppressAutoMinute = false;
                _sessionAutoMinuteHandled = true;
            }
            UpdateMeditateTime();
        };

        _minutePicker.onValueChanged = (value) =>
        {
            // Fires only on a real user-settled scroll (ScrollPicker.SetValue doesn't invoke this),
            // so it's safe to track here; no-op outside the tutorial. `minutes` = the picked minute
            // value the wheel just settled on.
            FtueV3StepAnalytics.TrackMeditationSessionInteraction(FtueV3Interaction.ChooseModeMinutePicker,
                new Dictionary<string, object> { { "minutes", value } });
            if (!_suppressAutoMinute && !_sessionAutoMinuteHandled)
            {
                // User changed minute first — disable auto-zero for the rest of the session.
                _sessionAutoMinuteHandled = true;
            }
            UpdateMeditateTime();
        };

        // Apply the current subscription tier's picker limits (also sets meditateTime initially).
        ApplyBenefitLimits();
    }

    // Locks the hour picker's value at 0 and blocks it from scrolling, and limits the
    // minute picker's value to [0, 15] with looping disabled, for free (non-subscribed/
    // non-premium) users. The hour wheel still shows/scrolls through its full 0-23 label
    // range while locked (see ScrollPicker.SetLimit) — the lock icon is the visual cue there.
    // The minute wheel is rebuilt (restrictVisibleRange: true) so free users only ever
    // see/scroll through 0-15, never 16-59.
    // Subscribers/premium users get the full 23h59m range with looping, same as before
    // this feature existed. Re-applied on every OnEnable and whenever
    // SubscriptionService.OnSubscriptionChanged fires while the popup is open (mirrors
    // ModeButton.RefreshInteractable()).
    private void ApplyBenefitLimits()
    {
        bool hasBenefit = SubscriptionService.HasBenefit();
        int maxTotalMinutes = SubscriptionService.Current.MaxMeditateMinutes;
        int hourLimitMax = maxTotalMinutes / 60;
        int minuteLimitMax = hourLimitMax > 0 ? 59 : maxTotalMinutes;

        _hourPicker?.SetLimit(0, hourLimitMax, hasBenefit);
        _hourPicker?.SetInteractable(hasBenefit);
        _minutePicker?.SetLimit(0, minuteLimitMax, hasBenefit, restrictVisibleRange: true);

        if (hourPickerLockIcon != null) hourPickerLockIcon.SetActive(!hasBenefit);

        UpdateMeditateTime();
    }

// ── Picker factory ───────────────────────────────────────────
    
    private ScrollPicker MakePicker(GameObject rootNode, int min, int max, int initial)
    {
        if (rootNode == null)
        {
            LogManager.LogWarning("PopupChooseMode: picker node not assigned in inspector.");
            return null;
        }

        Transform contentTransform = rootNode.transform.Find("Content");
        if (contentTransform == null)
        {
            LogManager.LogError($"PopupChooseMode: \"{rootNode.name}\" needs a child node named \"Content\".");
            return null;
        }

        var picker = new ScrollPicker(rootNode, contentTransform.gameObject, new ScrollPickerOptions
        {
            min               = min,
            max               = max,
            initial           = initial,
            itemHeight        = 60,
            visibleCount      = 5,
            edgeAlpha         = 80,
            centerScale       = 1.15f,
            edgeScale         = 0.75f,
            highlightFontSize = highlightFontSize > 0 ? highlightFontSize : 50,
        });

        // Wire up Unity event system via proxy
        var proxy = rootNode.AddComponent<ScrollPicker.EventSystemProxy>();
        proxy.Init(picker);

        picker.onValueChanged = (value) =>
        {
            UpdateMeditateTime();
        };

        picker.onScroll = () =>
        {
            VibrationHelper.Vibrate();
        };

        return picker;
    }
    
    private void UpdateMeditateTime()
    {
        if (MeditationManager.Instance != null)
        {
            MeditationManager.Instance.meditateTime = GetSelectedTotalMinutes();
        }
    }
    
// ── Public value getters ─────────────────────────────────────

    public int GetSelectedHour()         => _hourPicker   != null ? _hourPicker.GetValue()   : 0;
    public int GetSelectedMinute()       => _minutePicker != null ? _minutePicker.GetValue() : 0;
    public int GetSelectedTotalMinutes() => GetSelectedHour() * 60 + GetSelectedMinute();

    // Sets both pickers programmatically without triggering auto-zero-minute logic.
    private void SetPickerValues(int hours, int minutes)
    {
        _suppressAutoMinute = true;
        _hourPicker?.SetValue(hours);
        _minutePicker?.SetValue(minutes);
        _suppressAutoMinute = false;
    }
    

    private void OnHomeButtonClicked()
    {
        VibrationHelper.Vibrate();
        if (CurrentState == ChooseModeState.Start)
        {
            FunnelTrackingService.Instance.SetFeatureName("");
            PopupManager.Instance?.HideChooseMode();
        }
        else
        {
            EventManager.Instance.Emit(EventKey.ExitGame);
        }
    }

    private float _lastMeditateClickTime = 0f;

    private void OnMeditateButtonClicked()
    {
        if (Time.time - _lastMeditateClickTime < 0.25f) return;
        _lastMeditateClickTime = Time.time;

        if (GetSelectedTotalMinutes() < 1) return;
        VibrationHelper.Vibrate();
        // Snapshot the local start time so the time-of-day rewards (DawnGuardian / MoonDreamer /
        // EarlyBird / NightOwl) can be evaluated against it at session end in RewardPopupController.
        if (MeditationManager.Instance != null)
            MeditationManager.Instance.meditateStartTime = DateTime.Now;
        TryTriggerDailyTutorial();
        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.StartMeditate, new Dictionary<string, object>
        {
            { "duration", GetSelectedTotalMinutes() * 60 },
            { "mode",     GameModeManager.Instance?.UserIntent.ToString() ?? "unknown" },
            { "music",    MeditationManager.Instance?.currentSong?.key ?? "random" }
        });
        EventManager.Instance.Emit(EventKey.GoMeditate);
        PopupManager.Instance?.HideChooseMode();
        GameNavigationService.Instance?.ShowMeditationScreen(false);
    }

    private void OnOpenTrackMusicButtonClicked()
    {
        FunnelTrackingService.Instance.SetFeatureName("library_sound");
        VibrationHelper.Vibrate();
        PopupManager.Instance?.ShowMusicPopup(MusicPopupState.Home, "choose_mode_music_button");
    }

    // Locked benefit (e.g. the hour picker lock): close this popup and send the user to
    // the subscription screen to upgrade.
    private void OnLockButtonClicked()
    {
        // Opened mid-session (Pause): locked icons are inert — don't leave the running
        // session to go to the subscription scene.
        if (CurrentState == ChooseModeState.Pause)
            return;

        // Block mode selection until the main onboarding tutorial is finished.
        if (UserService.Instance != null && UserService.Instance.TutorialMainState != TutorialMainState.Done)
            return;

        VibrationHelper.Vibrate();
        PopupManager.Instance?.HideChooseMode();
        PopupManager.Instance?.ShowSubscription("choose_mode_subscribe_button");
    }
    
    // Compares the current picker values and selected mode against _finalMode/_finalTime
    // (the state at pause time). If anything changed, sets isRestartSession = true so
    // MeditateController will start a fresh song for the new mode/time when audio resumes.
    // If nothing changed, sets isRestartSession = false so the current song just continues.
    // Called by the Resume button (foreground) and by OnNativePlay when screen is on.
    private void ApplyRestartCheck()
    {
        var selectedMinutes = GetSelectedTotalMinutes();
        var currentMode = GameModeManager.Instance.UserIntent;
        var changeTime = _finalTime != selectedMinutes;
        var changeMode = _finalMode != currentMode;
        LogManager.Log($"[Audio] PopupChooseMode.ApplyRestartCheck finalMode={_finalMode} currentMode={currentMode} changeMode={changeMode} | finalTime={_finalTime} selectedTime={selectedMinutes} changeTime={changeTime}");
        if (changeTime || changeMode)
        {
            MeditationManager.Instance.meditateTime = selectedMinutes;
            MeditationManager.Instance.isRestartSession = true;
            LogManager.Log("[Audio] PopupChooseMode.ApplyRestartCheck → isRestartSession=TRUE");

            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ChangeMeditateSettings, new Dictionary<string, object>
            {
                { "mode_changed", changeMode },
                { "time_changed", changeTime },
                { "old_mode",     _finalMode.ToString() },
                { "new_mode",     currentMode.ToString() },
                { "old_duration", _finalTime * 60 },
                { "new_duration", selectedMinutes * 60 }
            });
        }
        else
        {
            MeditationManager.Instance.isRestartSession = false;
            LogManager.Log("[Audio] PopupChooseMode.ApplyRestartCheck → isRestartSession=false");
        }
    }

    // Called by NativeMediaController via EventKey.NativePlay when the user presses
    // earphone play or the lock-screen play button.
    // NativeMediaController already calls AudioController.Resume() before emitting the event,
    // so audio is already playing by the time we get here — we only decide whether to restart.
    //
    // Two cases:
    //   _resumedFromBackground = true  → earphone wakeup while screen was off.
    //       Discard any mode/time changes the user made in the popup before locking the screen.
    //       Restore everything to _finalMode/_finalTime so the session continues unchanged.
    //   _resumedFromBackground = false → earphone press while app is already in the foreground.
    //       Apply changes normally via ApplyRestartCheck (restart if mode/time changed).
    private void OnNativePlay()
    {
        LogManager.Log($"[Audio] PopupChooseMode.OnNativePlay _resumedFromBackground={_resumedFromBackground}");
        // Earphone / lock-screen play — the counterpart of pause_meditate's source='earphone'.
        AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.ResumeMeditate,
            new Dictionary<string, object> { { "source", "earphone" } });
        if (_resumedFromBackground)
        {
            // Consume the flag immediately so the auto-clear coroutine doesn't also fire.
            _resumedFromBackground = false;
            if (_clearResumedFlagCoroutine != null) { StopCoroutine(_clearResumedFlagCoroutine); _clearResumedFlagCoroutine = null; }

            // Tell MeditateController not to restart the session.
            MeditationManager.Instance.isRestartSession = false;

            // Roll back mode: emitting PlayModeButtonSelected drives GameModeManager.SetMode
            // (via OnPlayModeButtonSelected below), which fires OnEffectiveModeChanged →
            // UpdateIconMode() in MeditateController so the mode icon on the meditate screen
            // reverts too, and also tells each ModeButton to show/hide its own frame.
            EventManager.Instance.Emit(EventKey.PlayModeButtonSelected, _finalMode);
            // Roll back the time pickers to the original session time.
            SetPickerValues(_finalTime / 60, _finalTime % 60);
            // Keep MeditationManager in sync with the restored time.
            MeditationManager.Instance.meditateTime = _finalTime;

            LogManager.Log($"[Audio] PopupChooseMode.OnNativePlay → background earphone resume, restored mode={_finalMode} time={_finalTime}min, isRestartSession=false");
            return;
        }

        // Foreground earphone press: apply mode/time changes normally.
        ApplyRestartCheck();
    }

    private void OnResumeButtonClicked()
    {
        var mode = GameModeManager.Instance.UserIntent.ToString();
       
        FunnelTrackingService.Instance.SetFeatureName($"meditate_{mode.ToLower()}");
        // The "Play"/Resume button shown in the ChooseMode popup's Pause state (what the user taps at
        // tutorial step 19). Only reached via the resume button tap, so tracking here is the tap;
        // no-op outside the tutorial.
        FtueV3StepAnalytics.TrackMeditationSessionInteraction(FtueV3Interaction.ChooseModeResume);
        if (GetSelectedTotalMinutes() < 1) return;
        VibrationHelper.Vibrate();
        TryTriggerDailyTutorial();
        ApplyRestartCheck();
        AudioController.Instance.Resume();
        // Closes the pause_meditate/resume_meditate pair so resume rate is measurable.
        // `source` mirrors pause_meditate's; the earphone/lock-screen resume goes through
        // OnNativePlay instead and logs its own event.
        AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.ResumeMeditate,
            new Dictionary<string, object> { { "source", "button" } });
    }

    private void TryTriggerDailyTutorial()
    {
        var intent = GameModeManager.Instance?.UserIntent;
        
        // Show Daily Walking — only once the feature is actually unlocked
        // (step + playtime thresholds reached).
        if (intent == GameModeManager.GameMode.Move || intent == GameModeManager.GameMode.Sport)
        {
            if (UserService.Instance?.WalkingTutorialState == WalkingTutorialState.NotShow
                && DailyManager.Instance != null && DailyManager.Instance.IsWalkingUnlocked)
            {
                UserService.Instance.WalkingTutorialState = WalkingTutorialState.ReadyToShow;
            }
        };

        // Show Kcal Collecting — only once the feature is actually unlocked
        // (kcal + playtime thresholds reached).
        if (intent == GameModeManager.GameMode.Sport)
        {
            if (UserService.Instance?.KcalTutorialState == KcalTutorialState.NotShow
                && DailyManager.Instance != null && DailyManager.Instance.IsKcalUnlocked)
            {
                UserService.Instance.KcalTutorialState = KcalTutorialState.ReadyToShow;
            }
        };
    }

    private void OnEndButtonClicked()
    {
        FtueV3StepAnalytics.TrackMeditationSessionInteraction(FtueV3Interaction.ChooseModeEnd);
        VibrationHelper.Vibrate();

        // Don't end immediately — hide this popup and ask for confirmation. The actual end is
        // deferred to the confirm dialog's End button (EndSession); Cancel re-shows this popup
        // in its Pause state with the same remaining time.
        int remainingMinutes = GetSelectedTotalMinutes();
        PopupManager.Instance?.HideChooseMode();
        PopupManager.Instance?.ShowConfirmEndSession(
            onEnd: EndSession,
            onCancel: () => PopupManager.Instance?.ShowChooseMode(ChooseModeState.Pause, remainingMinutes * 60f, "end_session_cancel"));
    }

    // Actually end the session — same effect as the old End button: notify listeners and make sure
    // the choose-mode popup is closed. Invoked by ConfirmEndSessionPopup's End button.
    private void EndSession()
    {
        EventManager.Instance.Emit(EventKey.MeditationEndByUser);
        PopupManager.Instance?.HideChooseMode();
    }

    // Raised by any ModeButton (see ModeButton.cs) when the user taps it. Each ModeButton
    // already shows/hides its own frame in response to this same event, so PopupChooseMode
    // only needs to apply the actual mode change — no button/frame references required here.
    private void OnPlayModeButtonSelected(GameModeManager.GameMode mode)
    {
        GameModeManager.Instance.SetMode(mode);
    }

    // Called by PopupManager.ShowChooseMode when the popup opens.
    // In Pause state, captures _finalMode so we can detect mode changes and roll back on
    // background earphone resume.
    public void SetState(ChooseModeState state)
    {
        CurrentState = state;
        _lastMeditateClickTime = Time.time; // Prevent accidental click-through from the Home screen's Play button
        
        bottomStart.SetActive(state == ChooseModeState.Start);
        bottomPause.SetActive(state == ChooseModeState.Pause);
        homeButton.gameObject.SetActive(state == ChooseModeState.Start);

        if (state == ChooseModeState.Pause)
        {
            // Snapshot the mode at pause time. Any user change after this is a "pending" change.
            _finalMode = GameModeManager.Instance.UserIntent;
        }
    }

    // Called by PopupManager.ShowChooseMode with the remaining session time in seconds.
    // Converts to minutes, stores in _finalTime (used for change detection and rollback),
    // then positions the hour/minute pickers to match.
    public void SetMeditateTime(float meditateTime)
    {
        if (meditateTime <= 0) return;

        // _finalTime is in minutes — snapshot the session time at pause so we can detect
        // whether the user scrolled the picker before resuming.
        _finalTime = Mathf.CeilToInt(meditateTime / 60f);
        var hours   = _finalTime / 60;
        var minutes = _finalTime % 60;

        SetPickerValues(hours, minutes);
    }
    
    private void RestoreFromManager()
    {
        if (MeditationManager.Instance == null) return;
 
        // Restore time pickers – if meditateTime is 0 or unset, default to 1 minute during the
        // onboarding tutorial flow, otherwise 5 minutes.
        bool inTutorialFlow = UserService.Instance != null &&
                              UserService.Instance.TutorialMainState != TutorialMainState.Done;
        
        int defaultMinutes = inTutorialFlow ? 1 : 5;
        
        // --- TỐI ƯU NEW FTUE: Nếu đang ở luồng Tutorial Mới (Module BCD), thời gian phải là 1 phút ---
        if (Spiro.Shared.NewTutorialManager.ShouldRunModuleBCD())
        {
            defaultMinutes = 1;
        }

        // After a sign-out, force the default and ignore any leftover time from the previous account
        // (consumed here so only the first open after login resets — later opens keep the session value).
        int totalMinutes = (!_resetTimeToDefault && MeditationManager.Instance.meditateTime > 0)
            ? (int)MeditationManager.Instance.meditateTime
            : defaultMinutes;
        _resetTimeToDefault = false;
        
        
        int hours   = totalMinutes / 60;
        int minutes = totalMinutes % 60;

        SetPickerValues(hours, minutes);
        // Read back from the pickers (not hours/minutes above) since SetPickerValues clamps
        // into whatever range ApplyBenefitLimits set (e.g. a free user whose saved time
        // exceeds the free cap gets clamped on restore).
        UpdateMeditateTime();

        // Restore mode – default to SubscriptionService.Current.DefaultMode (AutoPlay for
        // subscribers/premium, Calm for free users) if there's no valid saved mode, or the
        // saved mode is no longer allowed for this user's current subscription tier
        // (e.g. it was picked while subscribed and the subscription has since lapsed).
        GameModeManager.GameMode[] validModes = { GameModeManager.GameMode.Calm, GameModeManager.GameMode.Relax, GameModeManager.GameMode.Focus, GameModeManager.GameMode.Sleep, GameModeManager.GameMode.Move, GameModeManager.GameMode.AutoPlay, GameModeManager.GameMode.Sport, GameModeManager.GameMode.Manual };
        GameModeManager.GameMode savedMode = GameModeManager.Instance.UserIntent;
        SubscriptionBenefits benefits = SubscriptionService.Current;
        bool savedModeUsable = Array.IndexOf(validModes, savedMode) >= 0 && benefits.IsModeAllowed(savedMode);
        GameModeManager.GameMode mode = savedModeUsable ? savedMode : benefits.DefaultMode;

        // Emitting PlayModeButtonSelected applies the mode via OnPlayModeButtonSelected above
        // and lets each ModeButton show/hide its own frame to match.
        EventManager.Instance.Emit(EventKey.PlayModeButtonSelected, mode);
    }
}
