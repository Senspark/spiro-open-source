using DateTime = System.DateTime;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using DG.Tweening;
using Spiro.Shared;
using Spiro.Shared.UI;
using Spiro.Localization;
using UnityEngine.Serialization;
using Utilities;

public class RewardPopupController : MonoBehaviour
{
    public static event System.Action<float, GameModeManager.GameMode> OnSessionCompleted;

    [SerializeField] private TextMeshProUGUI starCoreLabel;
    [SerializeField] private TextMeshProUGUI streakLabel;
    [SerializeField] private TextMeshProUGUI zenPointLabel;
    [SerializeField] private TextMeshProUGUI rewardStarCoreLabel;
    [SerializeField] private TextMeshProUGUI rewardStreakCount;
    [SerializeField] private TextMeshProUGUI rewardStreakLabel;
    [SerializeField] private TextMeshProUGUI rewardZenPointLabel;
    [SerializeField] private GameObject starCore;
    [SerializeField] private GameObject zenPoint;
    [SerializeField] private GameObject bonusRewardZenPointLabel;
    [SerializeField] private GameObject bonusRewardStarCoreLabel;
    [SerializeField] private RectTransform uiObjectBackground;
    [SerializeField] private TextMeshProUGUI rewardStepCountLabel;
    [SerializeField] private TextMeshProUGUI rewardCalorieCountLabel;
    [SerializeField] private GameObject noStreakLabel;

    // Streak popups this controller drives at session end (see PresentSessionResult). RewardPopupController
    // owns the end-of-session streak flow; MeditateController no longer references the streak popups.
    [SerializeField] private StreakPopupController streakPopupController;
    [SerializeField] private StreakFreezeController streakFreezeController;
    [SerializeField] private StreakRecoveryController streakRecoveryController;

    [Header("Zen Level Reward UI")]
    [SerializeField] private GameObject zenLevelContainer;
    [SerializeField] private TMP_Text zenLevelSubNameText;
    [SerializeField] private Image zenLevelProgressBarFill;
    [SerializeField] private Slider zenLevelSlider;
    [SerializeField] private TMP_Text zenLevelProgressText;
    [SerializeField] private TMP_Text zenLevelRemainingText;
    [SerializeField] private Image zenLevelGlowImage;

    // Session & Animation State Guards
    private bool _hasProcessedSessionRewards = false;
    private bool _hasPlayedZenLevelAnimation = false;
    private Sequence _zenLevelSequence;

    // Snapshotted Zen Level values for animation
    private long _prevCumulativeZP;
    private int _prevSubLevel = 1;
    private long _newCumulativeZP;
    private int _newSubLevel = 1;
    private int _sessionEarnedZenPoint;
    private int _sessionEarnedStarCore;

    private const float BASE = 0.025f;
    // ── TEMP (animation): timings/prefix for the disabled rolling-number effect ──────────
    // private const string RewardPrefix = "+";
    // private const float BonusRollDelay = 2.5f;
    // private const float BonusRollDuration = 2f;
    private float meditationTime;
    private float totalTime;
    // How this session's streak resolved (set in SetMeditationTimes, read by PresentSessionResult).
    // NoChange for sub-threshold sessions and same-day repeats — those fall through to the reward popup.
    private Spiro.Meditation.MeditationStreakOutcome _streakOutcome = Spiro.Meditation.MeditationStreakOutcome.NoChange;
    private bool _showFreezeReminderOnNoStreak = false;
    private float _recoveryBeforeAccumulated;
    private int _streakBeforeRecovery;
    private float completionPercentage = 100f;
    private const float MIN_TIME_TO_GET_REWARD = 60f;
    // Minimum actual meditated time (seconds) for a session to advance the daily streak.
    public const float MIN_TIME_FOR_STREAK = 300f; // 5 minutes
    // Minimum session length for the completion-based focus bonus to apply.
    private const float FOCUS_BONUS_MIN_TIME = 600f; // 10 minutes
    private int _stepCount;
    private float _calorieCount;

    private LocalizedText _rewardStepCountLocalized;
    private LocalizedText _rewardCalorieCountLocalized;
    private LocalizedText _rewardStreakLabelLocalized;

    private void Awake()
    {
        _rewardStepCountLocalized = rewardStepCountLabel != null ? rewardStepCountLabel.GetComponent<LocalizedText>() : null;
        _rewardCalorieCountLocalized = rewardCalorieCountLabel != null ? rewardCalorieCountLabel.GetComponent<LocalizedText>() : null;
        _rewardStreakLabelLocalized = rewardStreakLabel != null ? rewardStreakLabel.GetComponent<LocalizedText>() : null;
    }

    private void OnDisable()
    {
        KillZenLevelSequence();
    }

    private void OnDestroy()
    {
        KillZenLevelSequence();
    }

    private void KillZenLevelSequence()
    {
        if (_zenLevelSequence != null && _zenLevelSequence.IsActive())
        {
            _zenLevelSequence.Kill();
            _zenLevelSequence = null;
        }
    }

    public void SetStepCount(int steps)
    {
        _stepCount = steps;
    }

    public void SetCalorieCount(float kcal)
    {
        _calorieCount = kcal;
    }

    public void ShowRewardPopup()
    {
        FunnelTrackingService.Instance.SetFeatureName("reward");
        // Hide any meditation-flow popups that may still be open behind the reward popup.
        if (PopupManager.Instance != null)
        {
            PopupManager.Instance.HideSportPopup();
            PopupManager.Instance.HideManualPopup();
            PopupManager.Instance.HideMusicPopup();
            PopupManager.Instance.HideEffect();
        }

        // The daily streak is advanced in SetMeditationTimes (session end, gated on
        // MIN_TIME_FOR_STREAK) — which runs before this popup — so it isn't incremented here.
        SyncFromManagers();
        SetBannerStatus();

        if (rewardStepCountLabel)
        {
            rewardStepCountLabel.gameObject.SetActive(_stepCount > 0);
            if (_stepCount > 0)
            {
                var stepText = $"{_stepCount:N0} " +
                    LocalizationService.Resolve(_stepCount <= 1 ? "step_singular" : "step_plural");
                if (_rewardStepCountLocalized != null) _rewardStepCountLocalized.SetText(stepText);
                else rewardStepCountLabel.text = stepText;
            }
        }

        if (_stepCount > 0 && DailyManager.Instance != null)
        {
            DailyManager.Instance.Step += _stepCount;
            // Steps count toward the Walking feature unlock (step requirement).
            DailyManager.Instance.AddWalkingUnlock(_stepCount);
        }

        if (_calorieCount > 0 && DailyManager.Instance != null)
        {
            DailyManager.Instance.Kcal += Mathf.RoundToInt(_calorieCount);
            // Sport-mode kcal counts toward the Kcal feature unlock (kcal requirement).
            DailyManager.Instance.AddKcalUnlock(Mathf.RoundToInt(_calorieCount));
        }

        // Sport-mode playtime counts toward the Kcal feature unlock (time requirement).
        // meditationTime is in seconds; the accumulator is in minutes.
        if (GameModeManager.Instance?.UserIntent == GameModeManager.GameMode.Sport
            && DailyManager.Instance != null)
            DailyManager.Instance.AddKcalTimeUnlock(meditationTime / 60f);

        // Walk- and Sport-mode playtime counts toward the Walking feature unlock (time requirement).
        // meditationTime is in seconds; the accumulator is in minutes.
        if ((GameModeManager.Instance?.UserIntent == GameModeManager.GameMode.Move
             || GameModeManager.Instance?.UserIntent == GameModeManager.GameMode.Sport)
            && DailyManager.Instance != null)
            DailyManager.Instance.AddWalkingTimeUnlock(meditationTime / 60f);

        if (rewardCalorieCountLabel)
        {
            int roundedCalorieCount = Mathf.RoundToInt(_calorieCount);
            rewardCalorieCountLabel.gameObject.SetActive(roundedCalorieCount > 0);
            if (roundedCalorieCount > 0)
            {
                if (_rewardCalorieCountLocalized != null) _rewardCalorieCountLocalized.SetText("kcal_count", roundedCalorieCount);
                else rewardCalorieCountLabel.text = LocalizationService.Format("kcal_count", roundedCalorieCount);
            }
        }

        if (_stepCount > 0 || _calorieCount > 0)
        {
            LogManager.Log($"[Reward] Fitness values: stepCount={_stepCount}, actualCalorieCount={_calorieCount:F4}, roundedCalorieCount={Mathf.RoundToInt(_calorieCount)}");
        }

        var mgr = MeditationManager.Instance;
        int prevStarCore = mgr.starCore;
        int prevZenPoint = mgr.zenPoint;

        if (!_hasProcessedSessionRewards)
        {
            var spiritMgr = SpiritLevelManager.Instance;
            _prevCumulativeZP = spiritMgr != null ? spiritMgr.CumulativeZenPoint : 0;
            _prevSubLevel = spiritMgr != null ? spiritMgr.SubLevel : 1;

            ShowReward();
            _hasProcessedSessionRewards = true;

            _newCumulativeZP = spiritMgr != null ? spiritMgr.CumulativeZenPoint : _prevCumulativeZP;
            _newSubLevel = spiritMgr != null ? spiritMgr.SubLevel : _prevSubLevel;
            _sessionEarnedZenPoint = (int)(_newCumulativeZP - _prevCumulativeZP);

            _sessionEarnedStarCore = mgr.starCore - prevStarCore;
            if (_sessionEarnedStarCore > 0 && DailyManager.Instance != null)
                DailyManager.Instance.StarCore += _sessionEarnedStarCore;
            // Show Daily StarCore — only once the feature is actually unlocked
            // (StarCoreUnlockThresholdMinutes of playtime reached).
            if (_sessionEarnedStarCore > 0
                && UserService.Instance.StarCoreTutorialState == StarCoreTutorialState.NotShow
                && DailyManager.Instance != null && DailyManager.Instance.IsStarCoreUnlocked)
            {
                UserService.Instance.StarCoreTutorialState = StarCoreTutorialState.ReadyToShow;
            }

            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ReceiveReward, new Dictionary<string, object>
            {
                { "star_core_earned",    _sessionEarnedStarCore },
                { "spirit_point_earned", mgr.zenPoint - prevZenPoint },
                { "meditation_time",     Mathf.RoundToInt(meditationTime) },
                { "completion_pct",      Mathf.RoundToInt(completionPercentage) },
                { "focus_bonus_pct",     Mathf.RoundToInt(GetFocusBonusRate() * 100f) }
            });
        }

        ShowTotalStat();
        EnsureZenLevelUIRefs();
        gameObject.SetActive(true);

        if (!_hasPlayedZenLevelAnimation)
        {
            PlayZenLevelAnimationSequence();
        }
        else
        {
            ShowInstantZenLevelState();
        }
    }

    /// <summary>
    /// Show the right popup at session end based on how the streak advanced this session (captured in
    /// <see cref="SetMeditationTimes"/>):
    ///  • <c>Continued</c> / <c>Reset</c> → the streak popup (Reset shows the fresh streak of 1);
    ///  • <c>FreezeCovered</c> → the freeze popup (which hands off to the streak popup on continue);
    ///  • <c>NoChange</c> (same-day repeat or sub-threshold session) → the reward popup directly.
    /// The streak/freeze popups themselves chain to the reward popup on their Continue button, so the
    /// visual order is always Streak/Freeze → Reward. Call this after <see cref="SetMeditationTimes"/>.
    /// </summary>
    public void PresentSessionResult()
    {
        switch (_streakOutcome)
        {
            case Spiro.Meditation.MeditationStreakOutcome.Continued:
            case Spiro.Meditation.MeditationStreakOutcome.Reset:
                if (streakPopupController) { streakPopupController.ShowStreakPopup(); return; }
                break;
            case Spiro.Meditation.MeditationStreakOutcome.FreezeCovered:
                if (streakFreezeController) { streakFreezeController.ShowFreezePopup(); return; }
                break;
            case Spiro.Meditation.MeditationStreakOutcome.RecoverySucceeded:
                // Recovery is complete — count this successful streak recovery toward the StreakRecover
                // achievement (count-up, once per successful recovery). Done here at the outcome source
                // so it still counts on the fallback path when the recovery popup prefab is missing.
                AchievementManager.Instance?.UpdateReward(AchievementType.StreakRecover, 1);
                if (streakRecoveryController) { streakRecoveryController.ShowRecoveryPopup(true, _recoveryBeforeAccumulated, Spiro.Meditation.StreakManager.RecoveryTargetSeconds, _streakBeforeRecovery); return; }
                // Fall back to streak popup if recovery popup is missing
                if (streakPopupController) { streakPopupController.ShowStreakPopup(); return; }
                break;
            case Spiro.Meditation.MeditationStreakOutcome.RecoveryProgressed:
                if (streakRecoveryController) { streakRecoveryController.ShowRecoveryPopup(false, _recoveryBeforeAccumulated, Spiro.Meditation.StreakManager.Instance.GetRecoveryTimeAccumulated(), _streakBeforeRecovery); return; }
                LogManager.Log("[RewardPopupController] Recovery Progress: Đang tích lũy thời gian cứu chuỗi.");
                break;
        }

        // NoChange, or a missing popup reference → reward popup directly.
        ShowRewardPopup();
    }

    /// <summary>
    /// Hide the reward popup and the streak/freeze popups it drives. Used at meditation-session
    /// init/teardown so no end-of-session popup lingers into the next session.
    /// </summary>
    public void HideAll()
    {
        KillZenLevelSequence();
        _hasProcessedSessionRewards = false;
        _hasPlayedZenLevelAnimation = false;

        gameObject.SetActive(false);
        if (streakPopupController) streakPopupController.gameObject.SetActive(false);
        if (streakFreezeController) streakFreezeController.gameObject.SetActive(false);
        if (streakRecoveryController) streakRecoveryController.gameObject.SetActive(false);
    }

    private void SyncFromManagers()
    {
        var mgr = MeditationManager.Instance;

        var bal = BalancesManager.Instance;
        if (bal != null)
        {
            mgr.starCore = (int)bal.StarCore;
            mgr.zenPoint = (int)bal.ZenPoint;
        }

        var streakData = Spiro.Meditation.StreakManager.Instance?.GetStreak("meditation");
        if (streakData != null)
        {
            mgr.streak = streakData.streakCount;
            mgr.alreadyClaimedToday = streakData.alreadyClaimedToday;
        }

        var spiritLvl = SpiritLevelManager.Instance;
        if (spiritLvl != null)
            mgr.spiritLevel = spiritLvl.Level;
    }

    private void SetBannerStatus()
    {
        if (!uiObjectBackground) return;
        bool bannerStatus = MeditationManager.Instance.bannerStatus;
        float bannerSize = MeditationManager.Instance.bannerSize;
        // TODO: adjust uiObjectBackground bottom offset
    }

    public void SetMeditationTimes(float meditationTime, float totalTime)
    {
        _hasProcessedSessionRewards = false;
        _hasPlayedZenLevelAnimation = false;
        KillZenLevelSequence();

        this.meditationTime = meditationTime;
        this.totalTime = totalTime;
        // This session's minutes — added (never overwritten) into both the all-time and per-day
        // totals, and pushed to the server as a delta below.
        float playtimeDelta = this.meditationTime / 60f;
        MeditationManager.Instance.totalPlaytime += playtimeDelta;
        var playtimeData = SaveManager.Get<PlaytimeSaveData>();
        playtimeData.totalPlaytime = MeditationManager.Instance.totalPlaytime;
        // Accumulate this session's minutes into the per-day total (reset at day rollover by
        // DailyManager.ResetData). Fractions stay in this float source so sub-hour sessions add up
        // instead of flooring to 0 each session.
        playtimeData.dailyPlaytime += playtimeDelta;
        SaveManager.Save(playtimeData);
        SaveManager.Flush();
        // Playtime achievements store whole hours (int count) but keep their fractional accuracy in the
        // float playtime save above — so set them absolutely from Floor(minutes/60), never floored deltas.
        var totalHour = Mathf.FloorToInt(playtimeData.totalPlaytime / 60f);
        var dailyHour = Mathf.FloorToInt(playtimeData.dailyPlaytime / 60f);
        AchievementManager.Instance?.SetPersonalBest(AchievementType.PlaytimeRecord, totalHour);
        AchievementManager.Instance?.UpdatePerDayRecord(AchievementType.PlaytimeRecordDay, dailyHour, absolute: true);
        AchievementManager.Instance?.SetReward(AchievementType.MeditationAdept, totalHour);

        // Advance the daily meditation streak only for sessions of at least MIN_TIME_FOR_STREAK
        // (5 minutes). Done here at session end — before the streak/reward popup is shown — so the
        // popup reflects the updated count; shorter sessions don't count toward the streak. The
        // outcome decides which end-of-session popup PresentSessionResult shows.
        _streakOutcome = Spiro.Meditation.MeditationStreakOutcome.NoChange;
        _showFreezeReminderOnNoStreak = false;
        if (Spiro.Meditation.StreakManager.Instance != null)
        {
            var streakMgr = Spiro.Meditation.StreakManager.Instance;
            
            // First, process recovery time if streak is broken (it handles the broken check internally).
            // It will return RecoveryProgressed, RecoverySucceeded, or NoChange.
            _recoveryBeforeAccumulated = streakMgr.GetRecoveryTimeAccumulated();
            _streakBeforeRecovery = streakMgr.GetMeditationStreakCount();
            var recoveryOutcome = streakMgr.AddRecoveryTime(meditationTime);
            
            if (recoveryOutcome != Spiro.Meditation.MeditationStreakOutcome.NoChange)
            {
                _streakOutcome = recoveryOutcome;
            }
            else
            {
                // If it returned NoChange but streak is broken and we haven't meditated enough, 
                // it means we bypassed recovery because we had enough freezes but played < 5 mins.
                if (streakMgr.IsMeditationStreakBroken() && meditationTime < MIN_TIME_FOR_STREAK)
                {
                    _showFreezeReminderOnNoStreak = true;
                }

                // Streak is not broken (or no recovery needed), do normal streak increment if current session >= 5 mins
                if (meditationTime >= MIN_TIME_FOR_STREAK)
                {
                    _streakOutcome = streakMgr.IncreaseStreak("meditation");
                }
            }

            if (_streakOutcome == Spiro.Meditation.MeditationStreakOutcome.Continued ||
                _streakOutcome == Spiro.Meditation.MeditationStreakOutcome.FreezeCovered ||
                _streakOutcome == Spiro.Meditation.MeditationStreakOutcome.Reset)
            {
                int currentStreak = streakMgr.GetMeditationStreakCount();
                Spiro.NewsFeed.NewsFeedTriggerHandler.Instance?.OnStreakUpdated(currentStreak);
            }
        }

        // News Feed: Record completed session mode and quality session (>= 60 mins)
        string effectiveMode = GameModeManager.Instance != null ? GameModeManager.Instance.EffectiveMode.ToString() : "Meditation";
        Spiro.NewsFeed.NewsFeedTriggerHandler.Instance?.OnMeditationSessionCompleted(effectiveMode, meditationTime);

        var mgr = AchievementManager.Instance;
        if (mgr != null)
        {
            if (meditationTime >= 300f)
            {
                mgr.UpdatePersonalBest(AchievementType.MeditationRecord);
                mgr.UpdatePerDayRecord(AchievementType.MeditationRecordDay, 1);

                mgr.SetReward(AchievementType.FirstSplash, 1);

                var modeType = GameModeManager.Instance?.UserIntent switch
                {
                    GameModeManager.GameMode.Focus    => AchievementType.FocusChampion,
                    GameModeManager.GameMode.Relax    => AchievementType.RelaxGuru,
                    GameModeManager.GameMode.Calm     => AchievementType.CalmTitan,
                    GameModeManager.GameMode.Move     => AchievementType.WalkGuru,
                    GameModeManager.GameMode.Sleep    => AchievementType.SleepAngel,
                    GameModeManager.GameMode.AutoPlay => AchievementType.AutoplayTitan,
                    GameModeManager.GameMode.Manual   => AchievementType.ManualEngineer,
                    GameModeManager.GameMode.Sport    => AchievementType.SportChampion,
                    _                                 => (AchievementType?)null
                };
                if (modeType.HasValue)
                    mgr.UpdateReward(modeType.Value);

                // Time-of-day rewards, each keyed on TWO conditions: the LOCAL hour the session
                // STARTED (snapshotted in PopupChooseMode.OnMeditateButtonClicked) AND the mode the
                // session ENDED in (GameModeManager.UserIntent at session end):
                //   • DawnGuardian — start 05:00–09:59 AND Focus
                //   • MoonDreamer  — start 21:00–23:59 AND Sleep
                //   • EarlyBird    — start 04:00–06:59 AND Move (Walk)
                //   • NightOwl     — start 22:00–23:59 AND Sleep
                // The windows deliberately overlap and each is evaluated independently, so one session
                // can advance more than one — e.g. a 22:00 Sleep session counts for both MoonDreamer
                // and NightOwl. UpdateReward adds +1 and fires the debounced delta push (upsert-by-
                // type), so the server never sees a decrease. Guarded on HasValue so a session with no
                // captured start is skipped.
                if (MeditationManager.Instance.meditateStartTime.HasValue)
                {
                    int startHour = MeditationManager.Instance.meditateStartTime.Value.Hour;
                    var endMode   = GameModeManager.Instance?.UserIntent;
                    if (startHour >= 5  && startHour <= 9  && endMode == GameModeManager.GameMode.Focus) mgr.UpdateReward(AchievementType.DawnGuardian);
                    if (startHour >= 21 && startHour <= 23 && endMode == GameModeManager.GameMode.Sleep) mgr.UpdateReward(AchievementType.MoonDreamer);
                    // EarlyBird / NightOwl count DAYS, not sessions — capped to one increment per local
                    // day (synced marker, so it holds across same-day multi-account logins). See
                    // AchievementManager.UpdateRewardOncePerDay + docs/achievement.md.
                    if (startHour >= 4  && startHour <= 6  && endMode == GameModeManager.GameMode.Move)  mgr.UpdateRewardOncePerDay(AchievementType.EarlyBird);
                    if (startHour >= 22 && startHour <= 23 && endMode == GameModeManager.GameMode.Sleep) mgr.UpdateRewardOncePerDay(AchievementType.NightOwl);
                }
            }
            if (meditationTime >= 3600f)
            {
                mgr.UpdatePersonalBest(AchievementType.QualitySession);

                mgr.UpdateReward(AchievementType.QualityMeditator);
            }
        }
        completionPercentage = Mathf.Min(100f, (meditationTime / totalTime) * 100f);

        if (ServerApiCall.Instance != null)
            _ = ServerApiCall.Instance.PushPlaytimeDeltaAsync(playtimeDelta);

        try
        {
            if (AppConfig.EnableQuestSystem)
            {
                var completedMode = GameModeManager.Instance != null
                    ? GameModeManager.Instance.UserIntent
                    : GameModeManager.GameMode.AutoPlay;
                OnSessionCompleted?.Invoke(this.meditationTime, completedMode);
            }
        }
        catch (System.Exception ex)
        {
            LogManager.LogError($"[RewardPopupController] OnSessionCompleted error: {ex.Message}");
        }
    }

    private void ShowTotalStat()
    {
        var mgr = MeditationManager.Instance;
        if (zenPointLabel) zenPointLabel.text = mgr.zenPoint.ToString();
        if (starCoreLabel) starCoreLabel.text = mgr.starCore.ToString();
        if (streakLabel) streakLabel.text = mgr.streak.ToString();
        // TEMP (animation):
        // zenPointLabel.SetNumber(mgr.zenPoint, NumberTextAnimator.FormatPlain);
        // starCoreLabel.SetNumber(mgr.starCore, NumberTextAnimator.FormatPlain);
        // streakLabel.SetNumber(mgr.streak, NumberTextAnimator.FormatPlain);
    }

    private void ShowReward()
    {
        var mgr = MeditationManager.Instance;
        int starCoreClaim = 0;

        if (mgr.activeFishTanks.Count > 0)
            starCoreClaim = ReceiveStarCore();

        int zenPointClaim = ReceiveZenPoint(starCoreClaim > 0);

        // Show each currency section only when it actually rewarded something.
        if (starCore) starCore.SetActive(starCoreClaim > 0);
        if (zenPoint) zenPoint.SetActive(zenPointClaim > 0);

        // Queue the fly-out animation for each currency that actually rewarded something.
        // It's played by HomeSceneManager once the user returns Home, together with any
        // collectibles queued by StreakRewardController — not on this popup.
        RewardAnimationQueue.Enqueue(IconTab.StarCore, starCoreClaim);
        RewardAnimationQueue.Enqueue(IconTab.ZenPoint, zenPointClaim);

        if (streakLabel) streakLabel.text = mgr.streak.ToString();

        // When there's no streak, hide the streak count/label, show the "no streak" label instead,
        // and slide the mascot over to where the streak count normally sits so the layout doesn't
        // leave an empty gap.
        bool hasStreak = mgr.streak > 0;
        if (rewardStreakCount) rewardStreakCount.gameObject.SetActive(hasStreak);
        if (rewardStreakLabel) rewardStreakLabel.gameObject.SetActive(hasStreak);
        if (noStreakLabel) noStreakLabel.SetActive(!hasStreak);

        if (hasStreak)
        {
            if (rewardStreakCount) rewardStreakCount.text = mgr.streak.ToString();
            if (rewardStreakLabel)
            {
                var streakLabelText = "Day streak";
                if (_rewardStreakLabelLocalized != null) _rewardStreakLabelLocalized.SetText("day_streak");
                else rewardStreakLabel.text = streakLabelText;
            }
        }
        else if (noStreakLabel != null)
        {
            var title = noStreakLabel.transform.Find("NoStreakLabel1")?.GetComponent<LocalizedText>();
            var desc = noStreakLabel.transform.Find("NoStreakLabel2")?.GetComponent<LocalizedText>();
            
            if (_showFreezeReminderOnNoStreak)
            {
                if (title != null) title.SetText("streak_freeze_reminder_title");
                if (desc != null) 
                {
                    int freezeCount = Spiro.Meditation.StreakManager.Instance != null ? Spiro.Meditation.StreakManager.Instance.GetFreezeCount() : 0;
                    var template = LocalizationService.Resolve("streak_freeze_reminder_desc");
                    if (template != null)
                    {
                        var pluralized = Helpers.Pluralize(template, freezeCount);
                        // We pass the pluralized template as the key. Since it's not a real key, 
                        // LocalizationService will just return it as-is, and then format it with the args.
                        desc.SetText(pluralized, freezeCount, _streakBeforeRecovery);
                    }
                    else
                    {
                        desc.SetText("streak_freeze_reminder_desc", freezeCount, _streakBeforeRecovery);
                    }
                }
            }
            else
            {
                // Reset to default keys if not the freeze reminder flow.
                if (title != null) title.SetText("no_streak_label_1");
                if (desc != null) desc.SetText("no_streak_label_2");
            }
        }
    }

    // Completion-based bonus on the final reward: 50-69% -> 15%, 70-89% -> 20%,
    private float GetFocusBonusRate()
    {
        // Focus bonus only applies if the chosen target time was at least 10 minutes.
        if (MeditationManager.Instance.meditateTime < 10f) return 0f;
        
        if (completionPercentage >= 100f) return 0.50f;
        if (completionPercentage >= 90f) return 0.45f;
        if (completionPercentage >= 70f) return 0.40f;
        if (completionPercentage >= 50f) return 0.35f;
        return 0f;
    }

    private float GetStarCoreFocusBonusRate()
    {
        if (MeditationManager.Instance.meditateTime < 10f) return 0f;
        if (completionPercentage >= 100f) return 0.30f;
        if (completionPercentage >= 90f) return 0.25f;
        if (completionPercentage >= 70f) return 0.20f;
        if (completionPercentage >= 50f) return 0.15f;
        return 0f;
    }

    private float GetStreakBonusMultiplier(int streak)
    {
        if (streak >= 100) return 1.48f;
        if (streak >= 75) return 1.30f;
        if (streak >= 50) return 1.22f;
        if (streak >= 30) return 1.16f;
        if (streak >= 14) return 1.10f;
        if (streak >= 7) return 1.06f;
        if (streak >= 3) return 1.03f;
        return 1f;
    }

    private float GetStarCoreStreakBonusMultiplier(int streak)
    {
        if (streak >= 100) return 1.25f;
        if (streak >= 75) return 1.20f;
        if (streak >= 50) return 1.15f;
        if (streak >= 30) return 1.10f;
        if (streak >= 14) return 1.08f;
        if (streak >= 7) return 1.05f;
        if (streak >= 3) return 1.03f;
        return 1f;
    }

    private int ReceiveZenPoint(bool haveStarCore)
    {
        var mgr = MeditationManager.Instance;

        if (meditationTime < MIN_TIME_TO_GET_REWARD)
        {
            if (rewardZenPointLabel) rewardZenPointLabel.text = "+0";
            // TEMP (animation): rewardZenPointLabel.SetNumberInstant(0, NumberTextAnimator.FormatPlain, RewardPrefix);
            return 0;
        }

        // T: Actual time completed in minutes
        float actualTime = meditationTime / 60f;
        int L = SpiritLevelManager.Instance != null ? SpiritLevelManager.Instance.MainLevel : mgr.spiritLevel;
        L = Mathf.Clamp(L, ZenLevelConfig.MinMainLevel, ZenLevelConfig.MaxMainLevel);

        float baseAmount = Mathf.Sqrt(actualTime) * (1f + (7f - L) / 10f);
        float focusBonusMultiplier = 1f + GetFocusBonusRate();
        float streakBonusMultiplier = GetStreakBonusMultiplier(mgr.streak);
        float bzpRate = SpiritLevelManager.Instance != null ? SpiritLevelManager.Instance.ZenPointBonus : 0f;
        float bzpMultiplier = 1f + bzpRate;

        float totalAmount = baseAmount * focusBonusMultiplier * streakBonusMultiplier * bzpMultiplier;

        // Daily streak bonus only when this session actually advanced the streak (increase-streak
        // succeeded this session — ≥5 min, first today). NoChange = sub-threshold or same-day repeat.
        bool streakIncreased = _streakOutcome != Spiro.Meditation.MeditationStreakOutcome.NoChange && 
                               _streakOutcome != Spiro.Meditation.MeditationStreakOutcome.RecoveryProgressed;

        float dailyBonus = 1f;
        if (streakIncreased && haveStarCore && totalAmount > 0)
        {
            dailyBonus = 1f + BASE * (1f + Mathf.Pow(mgr.streak, 0.7f));
        }
        totalAmount *= dailyBonus;

        int totalReward = Mathf.RoundToInt(totalAmount);

        LogManager.Log($"[Reward] Zen Point calculation:\n" +
            $"  - Formula parameters: T={actualTime:F2}, L={L}, F={focusBonusMultiplier:F2}, S={streakBonusMultiplier:F2}, BZP={bzpRate:F4}, DailyBonus={dailyBonus:F2}\n" +
            $"  - Calculation steps: base={baseAmount:F4}, total={totalAmount:F4}\n" +
            $"  - Final reward: {totalReward}");

        // Claim streak reward only when the streak advanced this session.
        if (streakIncreased && haveStarCore)
        {
            mgr.alreadyClaimedToday = true;
            // The streak itself is advanced by SetMeditationTimes (gated on MIN_TIME_FOR_STREAK);
            // only mark today's streak reward claimed here — don't advance the streak again, or a
            // short (<5 min) session with star core would sneak past the streak time gate.
            Spiro.Meditation.StreakManager.Instance?.ClaimReward("meditation", increaseStreak: false);
        }

        mgr.zenPoint += totalReward;
        if (BalancesManager.Instance != null)
        {
            // The fly-out for this reward is queued (RewardAnimationQueue) and only plays once the
            // user is back on Home, so reserve the counter here — before the balance moves — and
            // give it the longer timeout that covers the scene swap and its interstitial ad.
            if (totalReward > 0)
                RewardFlowSequencer.Hold(IconTab.ZenPoint, BalancesManager.Instance.ZenPoint,
                    RewardFlowSequencer.QueuedHoldSeconds);

            // Assigned rather than incremented — MeditationManager owns the running total — so the
            // earn has to be reported explicitly instead of going through BalancesManager.Earn.
            BalancesManager.Instance.ZenPoint = mgr.zenPoint;
            BalancesManager.Instance.LogCurrencyDelta(
                AnalyticEvent.EarnCurrency, TokenType.ZenPoint, totalReward, "meditation_reward");

            if (totalReward > 0)
                Spiro.NewsFeed.NewsFeedTriggerHandler.Instance?.OnZenPointEarned(totalReward);
        }

        // Record meditation session for Zen Level (RP Earn & Cumulative Zen Point maintenance)
        float completionRate = Mathf.Clamp01(completionPercentage / 100f);
        SpiritLevelManager.Instance?.RecordMeditationSession(completionRate, totalReward, DateTime.UtcNow);

        int adjustReward = Mathf.RoundToInt(totalAmount / dailyBonus);
        int finalBonus = totalReward - adjustReward;

        if (dailyBonus <= 1f || finalBonus <= 0)
        {
            if (rewardZenPointLabel) rewardZenPointLabel.text = $"+{totalReward}";
            // TEMP (animation): rewardZenPointLabel.CountFrom(0, totalReward, prefix: RewardPrefix);
        }
        else
        {
            BonusAmountAnim(rewardZenPointLabel, bonusRewardZenPointLabel, adjustReward, finalBonus);
        }

        return totalReward;
    }

    public void ResetText()
    {
        if (rewardZenPointLabel) rewardZenPointLabel.text = "+ 0";
        if (rewardStarCoreLabel) rewardStarCoreLabel.text = "+ 0";
        if (rewardStreakCount) rewardStreakCount.text = "+ 0";
        // TEMP (animation):
        // rewardZenPointLabel.SetNumberInstant(0, NumberTextAnimator.FormatPlain, RewardPrefix);
        // rewardStarCoreLabel.SetNumberInstant(0, NumberTextAnimator.FormatPlain, RewardPrefix);
        _stepCount = 0;
        if (rewardStepCountLabel) rewardStepCountLabel.gameObject.SetActive(false);
        _calorieCount = 0f;
        if (rewardCalorieCountLabel) rewardCalorieCountLabel.gameObject.SetActive(false);
    }

    private int ReceiveStarCore()
    {
        var mgr = MeditationManager.Instance;

        if (meditationTime < MIN_TIME_TO_GET_REWARD)
        {
            if (rewardStarCoreLabel) rewardStarCoreLabel.text = "+ 0";
            // TEMP (animation): rewardStarCoreLabel.SetNumberInstant(0, NumberTextAnimator.FormatPlain, RewardPrefix);
            return 0;
        }

        float focusBonusMultiplier = 1f + GetStarCoreFocusBonusRate();
        float streakBonusMultiplier = GetStarCoreStreakBonusMultiplier(mgr.streak);

        // Scale the reward by the time actually meditated (in minutes), not the chosen target
        // duration. This makes the star core payout depend on meditationTime rather than the
        // completionPercentage of meditateTime.
        float actualTime = meditationTime / 60f;
        int L = SpiritLevelManager.Instance != null ? SpiritLevelManager.Instance.MainLevel : mgr.spiritLevel;
        L = Mathf.Clamp(L, ZenLevelConfig.MinMainLevel, ZenLevelConfig.MaxMainLevel);

        // Note from doc: Công thức chỉ áp dụng đối với hồ đang được đặt làm Background
        var fishTank = mgr.backgroundFishTank;
        if (fishTank == null)
        {
            if (rewardStarCoreLabel) rewardStarCoreLabel.text = "+ 0";
            return 0;
        }

        int rarityWeight = RarityHelper.GetNumber(fishTank.rarity);
        float bonusRateDecor = mgr.GetFishTankBonusRate(fishTank.id);

        // Minimum & Maximum Star Core = (RarityWeight × Base) × (1 + BonusRateDecor) × T × (1 + L × 0.02) × F × S
        float minAmount = rarityWeight * fishTank.minBase * actualTime *
            (1f + L * 0.02f) * (1f + bonusRateDecor / 100f) * focusBonusMultiplier * streakBonusMultiplier;
        float maxAmount = rarityWeight * fishTank.maxBase * actualTime *
            (1f + L * 0.02f) * (1f + bonusRateDecor / 100f) * focusBonusMultiplier * streakBonusMultiplier;

        // SC Base = Random(Minimum Star Core, Maximum Star Core)
        float scBase = UnityEngine.Random.Range(minAmount, maxAmount);

        // SC Final = SC Base × (1 + BSC)
        float bscRate = SpiritLevelManager.Instance != null ? SpiritLevelManager.Instance.StarCoreBonus : 0f;
        float totalRewardAmount = scBase * (1f + bscRate);

        float subscriptionMultiplier = Spiro.Shop.SubscriptionService.Current.StarCoreRewardMultiplier;
        totalRewardAmount *= subscriptionMultiplier;

        // Daily streak bonus only when this session actually advanced the streak (increase-streak
        // succeeded this session — ≥5 min, first today). NoChange = sub-threshold or same-day repeat.
        bool streakIncreased = _streakOutcome != Spiro.Meditation.MeditationStreakOutcome.NoChange && 
                               _streakOutcome != Spiro.Meditation.MeditationStreakOutcome.RecoveryProgressed;

        float dailyBonus = 1f;
        if (streakIncreased && totalRewardAmount > 0)
        {
            dailyBonus = 1f + BASE * (1f + Mathf.Pow(mgr.streak, 0.7f));
        }
        totalRewardAmount *= dailyBonus;

        int totalReward = Mathf.RoundToInt(totalRewardAmount);
        int maxRewardCanClaim = mgr.GetMaxStarCoreCanClaim();
        int finalReward = Mathf.Min(totalReward, maxRewardCanClaim);

        LogManager.Log($"[Reward] StarCore calculation (Background tank id={fishTank.id}):\n" +
            $"  - Formula parameters: minBase={fishTank.minBase}, maxBase={fishTank.maxBase}, rarityWeight={rarityWeight}, bonusRateDecor={bonusRateDecor}%, T={actualTime:F2}min, L={L}, F={focusBonusMultiplier:F2}, S={streakBonusMultiplier:F2}, BSC={bscRate:P1}, subMultiplier={subscriptionMultiplier}, maxClaimLimit={maxRewardCanClaim}, dailyBonus={dailyBonus:F2}\n" +
            $"  - Range=[{minAmount:F4}, {maxAmount:F4}], scBase={scBase:F4}, totalRewardAmount={totalRewardAmount:F4}\n" +
            $"  - Final reward: {finalReward}");

        if (ServerApiCall.Instance != null && finalReward > 0)
            _ = ServerApiCall.Instance.Push<bool>("push_ranking", new { starCore = (long)finalReward });
        mgr.starCore += finalReward;
        if (BalancesManager.Instance != null)
        {
            // Same queued fly-out as zen points — hold the counter until it lands back on Home.
            if (finalReward > 0)
                RewardFlowSequencer.Hold(IconTab.StarCore, BalancesManager.Instance.StarCore,
                    RewardFlowSequencer.QueuedHoldSeconds);

            BalancesManager.Instance.StarCore = mgr.starCore;
            BalancesManager.Instance.LogCurrencyDelta(
                AnalyticEvent.EarnCurrency, TokenType.StarCore, finalReward, "meditation_reward");

            if (finalReward > 0)
                Spiro.NewsFeed.NewsFeedTriggerHandler.Instance?.OnStarCoreEarned(finalReward);
        }

        // Credit the full reward to the active tanks. IncreaseStarCore fills the mainBackground
        // tank first, then the rest by descending capacity.
        Spiro.Inventory.FishTankManager.Instance?.IncreaseStarCore(finalReward);

        // Credit the star cores earned this event as the delta.
        AchievementManager.Instance?.SetPersonalBest(AchievementType.StarCoreRecord, mgr.starCore);
        AchievementManager.Instance?.UpdatePerDayRecord(AchievementType.StarCoreRecordDay, finalReward);
        AchievementManager.Instance?.SetReward(AchievementType.CoreHunter, mgr.starCore);

        bool hasBonus = dailyBonus > 1f;
        if (!hasBonus)
        {
            if (rewardStarCoreLabel) rewardStarCoreLabel.text = $"+{finalReward}";
            // TEMP (animation): rewardStarCoreLabel.CountFrom(0, finalReward, prefix: RewardPrefix);
        }
        else
        {
            // Split for display only: base amount vs the daily bonus shown in the fly-out.
            int baseStarCore = Mathf.RoundToInt(finalReward / dailyBonus);
            int bonusStarCore = Mathf.Max(finalReward - baseStarCore, 0);
            BonusAmountAnim(rewardStarCoreLabel, bonusRewardStarCoreLabel, baseStarCore, bonusStarCore);
        }

        return finalReward;
    }

    private void BonusAmountAnim(TextMeshProUGUI labelMain, GameObject labelBonus, int mainValue, int bonusValue)
    {
        if (bonusValue <= 0)
        {
            if (labelMain) labelMain.text = $"+{mainValue}";
            // TEMP (animation): labelMain.CountFrom(0, mainValue, prefix: RewardPrefix);
            return;
        }
        if (!labelMain || !labelBonus) return;

        int total = mainValue + bonusValue;
        var bonusLabel = labelBonus.GetComponentInChildren<TextMeshProUGUI>();

        labelMain.text = $"+{mainValue}";
        if (bonusLabel) bonusLabel.text = $"+{bonusValue}";
        // TEMP (animation):
        // labelMain.SetNumberInstant(mainValue, NumberTextAnimator.FormatPlain, RewardPrefix);
        // bonusLabel.SetNumberInstant(bonusValue, NumberTextAnimator.FormatPlain, RewardPrefix);

        var bonusCG = labelBonus.GetComponent<CanvasGroup>();
        if (!bonusCG) bonusCG = labelBonus.AddComponent<CanvasGroup>();
        labelBonus.SetActive(true);
        bonusCG.alpha = 0f;

        // labelBonus: fade in → hold → fade out
        DOTween.Sequence()
            .AppendInterval(0.5f)
            .Append(DOTween.To(() => bonusCG.alpha, x => bonusCG.alpha = x, 1f, 0.5f))
            .AppendInterval(1f)
            .Append(DOTween.To(() => bonusCG.alpha, x => bonusCG.alpha = x, 0f, 0.5f));

        // labelMain: count up from mainValue to total over same visible window
        float current = mainValue;
        DOTween.Sequence()
            .AppendInterval(2.5f)
            .Append(DOTween.To(() => current, x =>
            {
                current = x;
                labelMain.text = $"+{Mathf.RoundToInt(x)}";
            }, total, 2f).SetEase(Ease.OutCubic));
        // TEMP (animation):
        // NumberTextAnimator.Attach(labelMain)
        //     ?.Configure(NumberTextAnimator.FormatPlain, RewardPrefix)
        //     .SetValue(total, animate: true, delay: BonusRollDelay, rollDuration: BonusRollDuration);
    }

    #region Zen Level Reward UI & Animation

    private void EnsureZenLevelUIRefs()
    {
        if (zenLevelContainer == null)
        {
            var contentTr = transform.Find("Content") ?? transform;
            var existing = contentTr.Find("ZenLevelReward") ?? contentTr.Find("ZenLevelArea") ?? transform.Find("ZenLevelReward") ?? transform.Find("ZenLevelArea");
            if (existing != null) zenLevelContainer = existing.gameObject;
        }

        if (zenLevelContainer != null)
        {
            if (zenLevelSubNameText == null)
            {
                var t = zenLevelContainer.transform.Find("ZenLevelName") ?? zenLevelContainer.transform.Find("SubNameText");
                if (t != null) zenLevelSubNameText = t.GetComponent<TMP_Text>();
            }
            if (zenLevelRemainingText == null)
            {
                var t = zenLevelContainer.transform.Find("ZenLevelName (1)") ?? zenLevelContainer.transform.Find("RemainingText");
                if (t != null) zenLevelRemainingText = t.GetComponent<TMP_Text>();
            }
            if (zenLevelSlider == null)
            {
                zenLevelSlider = zenLevelContainer.GetComponentInChildren<Slider>(true);
            }
            if (zenLevelProgressBarFill == null)
            {
                var fillTr = zenLevelContainer.transform.Find("MonthlyProgressSlider/Fill Area/Fill")
                             ?? zenLevelContainer.transform.Find("ProgressBar/Fill");
                if (fillTr != null) zenLevelProgressBarFill = fillTr.GetComponent<Image>();
            }
            if (zenLevelProgressText == null)
            {
                var ptTr = zenLevelContainer.transform.Find("MonthlyProgressSlider/ProgressTxt")
                           ?? zenLevelContainer.transform.Find("ProgressBar/ProgressText");
                if (ptTr != null) zenLevelProgressText = ptTr.GetComponentInChildren<TMP_Text>(true);
            }
        }
    }

    private void ApplyZenLevelUI(int subLevel, long currentInTier, long tierTotal, float progress)
    {
        if (zenLevelContainer == null) return;
        var entry = ZenLevelConfig.GetEntry(subLevel);
        if (zenLevelSubNameText != null)
        {
            LocalizationService.ApplyFont(zenLevelSubNameText);
            zenLevelSubNameText.text = ZenLevelConfig.GetLocalizedSubName(subLevel);
        }

        if (subLevel >= ZenLevelConfig.MaxSubLevel)
        {
            if (zenLevelProgressBarFill != null)
            {
                zenLevelProgressBarFill.fillAmount = 1f;
                zenLevelProgressBarFill.gameObject.SetActive(true);
            }
            if (zenLevelSlider != null)
            {
                zenLevelSlider.minValue = 0f;
                zenLevelSlider.maxValue = tierTotal;
                zenLevelSlider.value = tierTotal;
                if (zenLevelSlider.fillRect != null)
                    zenLevelSlider.fillRect.gameObject.SetActive(true);
            }
            if (zenLevelProgressText != null)
            {
                LocalizationService.ApplyFont(zenLevelProgressText);
                zenLevelProgressText.text = LocalizationService.Resolve("zen_level_max_level", TextCaseOption.UpperFirst) ?? "Maximum Zen Level";
            }
            if (zenLevelRemainingText != null)
                zenLevelRemainingText.gameObject.SetActive(false);
        }
        else
        {
            float displayProgress = SliderHelper.GetDisplayProgress(progress);
            if (zenLevelProgressBarFill != null)
            {
                zenLevelProgressBarFill.fillAmount = Mathf.Clamp01(displayProgress);
                zenLevelProgressBarFill.gameObject.SetActive(currentInTier > 0);
            }
            if (zenLevelSlider != null)
            {
                zenLevelSlider.minValue = 0f;
                zenLevelSlider.maxValue = tierTotal;
                zenLevelSlider.value = displayProgress * tierTotal;
                if (zenLevelSlider.fillRect != null)
                    zenLevelSlider.fillRect.gameObject.SetActive(currentInTier > 0);
            }
            if (zenLevelProgressText != null)
            {
                LocalizationService.ApplyFont(zenLevelProgressText);
                zenLevelProgressText.text = $"{currentInTier} / {tierTotal}";
            }

            if (zenLevelRemainingText != null)
            {
                LocalizationService.ApplyFont(zenLevelRemainingText);
                zenLevelRemainingText.gameObject.SetActive(true);
                long remaining = Math.Max(0, tierTotal - currentInTier);
                string nextSub = ZenLevelConfig.GetLocalizedSubName(subLevel + 1);
                string template = LocalizationService.Resolve("zen_level_reward_remaining", TextCaseOption.UpperFirst) ?? "{0} Zen Point to <color=#5BEB7B>{1}</color>";
                zenLevelRemainingText.text = string.Format(template, remaining, nextSub);
            }
        }
    }

    private void UpdateZenLevelBar(float val, long total, int subLevel)
    {
        long cur = (long)Mathf.Round(val);
        float rawProgress = total > 0 ? Mathf.Clamp01(val / (float)total) : 0f;
        float displayProgress = SliderHelper.GetDisplayProgress(rawProgress);

        if (zenLevelSlider != null)
        {
            zenLevelSlider.minValue = 0f;
            zenLevelSlider.maxValue = total;
            zenLevelSlider.value = displayProgress * total;
            if (zenLevelSlider.fillRect != null)
                zenLevelSlider.fillRect.gameObject.SetActive(cur > 0);
        }

        if (zenLevelProgressBarFill != null)
        {
            zenLevelProgressBarFill.fillAmount = Mathf.Clamp01(displayProgress);
            zenLevelProgressBarFill.gameObject.SetActive(cur > 0);
        }

        if (zenLevelProgressText != null)
        {
            LocalizationService.ApplyFont(zenLevelProgressText);
            zenLevelProgressText.text = $"{cur} / {total}";
        }

        if (zenLevelRemainingText != null)
        {
            LocalizationService.ApplyFont(zenLevelRemainingText);
            long rem = Math.Max(0, total - cur);
            string nextSub = subLevel < ZenLevelConfig.MaxSubLevel ? ZenLevelConfig.GetLocalizedSubName(subLevel + 1) : "";
            string template = LocalizationService.Resolve("zen_level_reward_remaining", TextCaseOption.UpperFirst) ?? "{0} Zen Point to <color=#5BEB7B>{1}</color>";
            zenLevelRemainingText.text = string.Format(template, rem, nextSub);
        }
    }

    public void ShowInstantZenLevelState()
    {
        EnsureZenLevelUIRefs();
        if (zenLevelContainer == null) return;
        zenLevelContainer.SetActive(true);

        var mgr = SpiritLevelManager.Instance;
        int subLevel = mgr != null ? mgr.SubLevel : 1;
        long cumulativeZP = mgr != null ? mgr.CumulativeZenPoint : 0;

        float progress = ZenLevelConfig.GetTierProgress(cumulativeZP, subLevel, out long currentInTier, out long tierTotal);
        ApplyZenLevelUI(subLevel, currentInTier, tierTotal, progress);
    }

    public void PlayZenLevelAnimationSequence()
    {
        KillZenLevelSequence();
        EnsureZenLevelUIRefs();
        if (zenLevelContainer == null) return;
        zenLevelContainer.SetActive(true);

        int startLevel = _prevSubLevel;
        long startZP = _prevCumulativeZP;
        int targetLevel = _newSubLevel;
        long targetZP = _newCumulativeZP;

        // If no change or already max level
        if (targetZP <= startZP || startLevel >= ZenLevelConfig.MaxSubLevel)
        {
            ShowInstantZenLevelState();
            _hasPlayedZenLevelAnimation = true;
            return;
        }

        _zenLevelSequence = DOTween.Sequence();
        _zenLevelSequence.SetUpdate(true);

        // Case 1: No Level Up (same subLevel)
        if (startLevel == targetLevel)
        {
            float pStart = ZenLevelConfig.GetTierProgress(startZP, startLevel, out long inTierStart, out long tierTotal);
            ZenLevelConfig.GetTierProgress(targetZP, targetLevel, out long inTierEnd, out _);

            ApplyZenLevelUI(startLevel, inTierStart, tierTotal, pStart);

            float currentVal = inTierStart;

            _zenLevelSequence.AppendInterval(0.3f);
            _zenLevelSequence.Append(
                DOTween.To(() => currentVal, x =>
                {
                    currentVal = x;
                    UpdateZenLevelBar(x, tierTotal, startLevel);
                }, inTierEnd, 1.2f).SetEase(Ease.OutQuad)
            );

            if (zenLevelGlowImage != null)
            {
                zenLevelGlowImage.color = new Color(0.4f, 0.85f, 1f, 0f);
                _zenLevelSequence.Join(
                    zenLevelGlowImage.DOFade(0.5f, 0.6f).SetLoops(2, LoopType.Yoyo)
                );
            }

            _zenLevelSequence.OnComplete(() =>
            {
                _hasPlayedZenLevelAnimation = true;
                ShowInstantZenLevelState();
            });
        }
        // Case 2: Level Up (startLevel < targetLevel)
        else
        {
            for (int lvl = startLevel; lvl <= targetLevel; lvl++)
            {
                int currentLvl = lvl;
                var entry = ZenLevelConfig.GetEntry(currentLvl);

                if (currentLvl < targetLevel)
                {
                    long inTierCurrent = 0;
                    long tierTotal = entry.maxZenPoint - entry.minZenPoint + 1;
                    float pFrom = 0f;

                    if (currentLvl == startLevel)
                    {
                        pFrom = ZenLevelConfig.GetTierProgress(startZP, currentLvl, out inTierCurrent, out tierTotal);
                    }

                    float fFrom = pFrom;
                    float curVal = inTierCurrent;
                    long total = tierTotal;

                    // Animate to 100% of current level
                    _zenLevelSequence.AppendCallback(() =>
                    {
                        ApplyZenLevelUI(currentLvl, (long)curVal, total, fFrom);
                    });

                    float fillDuration = Mathf.Max(0.5f, 1.0f * (1f - fFrom));
                    _zenLevelSequence.Append(
                        DOTween.To(() => curVal, x =>
                        {
                            curVal = x;
                            UpdateZenLevelBar(x, total, currentLvl);
                        }, total, fillDuration).SetEase(Ease.OutQuad)
                    );

                    // Level Up visual feedback
                    _zenLevelSequence.AppendCallback(() =>
                    {
                        if (zenLevelGlowImage != null)
                        {
                            zenLevelGlowImage.color = new Color(0.4f, 0.85f, 1f, 0f);
                            zenLevelGlowImage.DOFade(0.85f, 0.2f).SetLoops(2, LoopType.Yoyo);
                        }
                        if (zenLevelContainer != null)
                        {
                            zenLevelContainer.transform.DOPunchScale(new Vector3(0.08f, 0.08f, 0f), 0.35f, 5, 0.5f);
                        }
                    });
                    _zenLevelSequence.AppendInterval(0.4f);

                    // Reset fill for next level
                    _zenLevelSequence.AppendCallback(() =>
                    {
                        int nextLvl = currentLvl + 1;
                        if (zenLevelSubNameText != null)
                        {
                            LocalizationService.ApplyFont(zenLevelSubNameText);
                            zenLevelSubNameText.text = ZenLevelConfig.GetLocalizedSubName(nextLvl);
                        }
                        if (zenLevelProgressBarFill != null)
                            zenLevelProgressBarFill.fillAmount = 0f;
                        if (zenLevelSlider != null)
                        {
                            var nextEntry = ZenLevelConfig.GetEntry(nextLvl);
                            long nextTotal = Math.Max(1, nextEntry.maxZenPoint - nextEntry.minZenPoint + 1);
                            zenLevelSlider.minValue = 0f;
                            zenLevelSlider.maxValue = nextTotal;
                            zenLevelSlider.value = 0f;
                            if (zenLevelSlider.fillRect != null)
                                zenLevelSlider.fillRect.gameObject.SetActive(false);
                        }
                    });
                }
                else // currentLvl == targetLevel
                {
                    if (targetLevel >= ZenLevelConfig.MaxSubLevel)
                    {
                        _zenLevelSequence.AppendCallback(() =>
                        {
                            ShowInstantZenLevelState();
                        });
                    }
                    else
                    {
                        float pFinal = ZenLevelConfig.GetTierProgress(targetZP, targetLevel, out long inTierFinal, out long tierTotalFinal);
                        float curVal = 0f;

                        _zenLevelSequence.AppendCallback(() =>
                        {
                            ApplyZenLevelUI(targetLevel, 0, tierTotalFinal, 0f);
                        });

                        float fillDuration = Mathf.Max(0.5f, 1.0f * pFinal);
                        _zenLevelSequence.Append(
                            DOTween.To(() => curVal, x =>
                            {
                                curVal = x;
                                UpdateZenLevelBar(x, tierTotalFinal, targetLevel);
                            }, inTierFinal, fillDuration).SetEase(Ease.OutQuad)
                        );
                    }
                }
            }

            _zenLevelSequence.OnComplete(() =>
            {
                _hasPlayedZenLevelAnimation = true;
                ShowInstantZenLevelState();
            });
        }
    }

    #endregion
}
