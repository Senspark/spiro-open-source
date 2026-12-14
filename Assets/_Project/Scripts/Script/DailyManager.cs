using System;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using Spiro.Shop; // ShopItemType used for reward types
using Spiro.Inventory; // FishManager used for the Feeding unlock check

[Serializable]
public class DailyCheckpoint
{
    public int threshold;
    public bool isClaimed;
}

public class DailyManager
{
    public static DailyManager Instance { get; private set; }
    
    public event System.Action OnProgressChanged;

    /// <summary>
    /// Fired when the day rolls over and the per-day progress is wiped (<see cref="ResetData"/>) —
    /// i.e. the exact moment the daily countdown reaches 0 at UTC midnight (or SimulateNewDay). Open
    /// daily screens (Kcal / Star Core / Walking) subscribe to rebuild their UI so they don't keep
    /// showing the previous day's stale progress.
    /// </summary>
    public event System.Action OnDailyReset;

    private static readonly int[] StarCoreThresholds = { 100, 300, 500, 700, 1000 };
    private static readonly int[] StepThresholds    = { 1000, 3000, 5000, 7000, 10000 };
    private static readonly int[] KcalThresholds    = { 100, 300, 500, 1000, 2000 };

    public DailyCheckpoint[] StarCoreCheckpoints { get; private set; }
    public DailyCheckpoint[] StepCheckpoints     { get; private set; }
    public DailyCheckpoint[] KcalCheckpoints      { get; private set; }

    // Playtime (minutes) the user must accumulate across Zen Fish modes before the Star Core
    // feature unlocks for the first time.
    public const float StarCoreUnlockThresholdMinutes = 50f;

    // Fish equipped in a single Fish Tank the user must reach before the Feeding feature unlocks.
    public const int FeedingUnlockThresholdCount = 10;

    // Kcal feature unlock requires BOTH: 100 kcal burned in Sport mode AND 30 minutes of playtime
    // in Sport mode.
    public const int KcalUnlockThresholdCount = 100;
    public const float KcalTimeUnlockThresholdMinutes = 30f;

    // Walking feature unlock requires BOTH: 1000 steps AND 30 minutes of playtime, accumulated
    // across Walk and Sport modes.
    public const int WalkingUnlockThresholdCount = 1000;
    public const float WalkingTimeUnlockThresholdMinutes = 30f;

    private int _starCore;
    private int _step;
    private int _kcal;
    private int _feedingUnlock;
    private int _kcalUnlock;
    private float _kcalTimeUnlock;
    private int _walkingUnlock;
    private float _walkingTimeUnlock;

    public int StarCore
    {
        get => _starCore;
        set { _starCore = value; Save(); }
    }

    public int Step
    {
        get => _step;
        set { _step = value; Save(); }
    }

    public int Kcal
    {
        get => _kcal;
        set { _kcal = value; Save(); }
    }

    /// <summary>
    /// All-time meditation playtime (minutes, fractional) the one-time Star Core unlock is measured
    /// against. Read directly from the user's saved playtime (PlaytimeSaveData.totalPlaytime) — there
    /// is no separate accumulator to keep in sync.
    /// </summary>
    public float StarCoreUnlock => SaveManager.Get<PlaytimeSaveData>().totalPlaytime;

    /// <summary>True once the user has accumulated enough playtime to unlock the Star Core feature.</summary>
    public bool IsStarCoreUnlocked => StarCoreUnlock >= StarCoreUnlockThresholdMinutes;

    /// <summary>
    /// Fish-Tank equip progress toward the one-time Feeding unlock: the highest number of fish
    /// equipped in any single tank. Recomputed from FishManager via RefreshFeedingUnlock; frozen
    /// once the threshold is reached. All-time — persists across day rollover, cleared on sign-out.
    /// </summary>
    public int FeedingUnlock => _feedingUnlock;

    /// <summary>True once the user has equipped enough fish in one tank to unlock the Feeding feature.</summary>
    public bool IsFeedingUnlocked => _feedingUnlock >= FeedingUnlockThresholdCount;

    /// <summary>
    /// Recomputes the Feeding unlock progress from the current fish distribution — the most fish
    /// equipped in any single Fish Tank. Once the threshold has been reached the value is frozen
    /// (never decreases), so removing fish afterwards can't re-lock the feature.
    /// </summary>
    public void RefreshFeedingUnlock()
    {
        if (_feedingUnlock >= FeedingUnlockThresholdCount) return; // already unlocked — frozen

        int max = FishManager.Instance?.GetMaxFishInSingleTank() ?? 0;
        if (max != _feedingUnlock)
        {
            _feedingUnlock = max;
            Save();
        }
    }

    /// <summary>Cumulative kcal burned in Sport mode, counted toward the Kcal feature unlock.</summary>
    public int KcalUnlock => _kcalUnlock;

    /// <summary>Cumulative minutes in Sport mode, counted toward the Kcal feature unlock.</summary>
    public float KcalTimeUnlock => _kcalTimeUnlock;

    /// <summary>
    /// True once BOTH Kcal unlock requirements are met: enough kcal burned in Sport AND enough
    /// playtime in Sport.
    /// </summary>
    public bool IsKcalUnlocked =>
        _kcalUnlock >= KcalUnlockThresholdCount && _kcalTimeUnlock >= KcalTimeUnlockThresholdMinutes;

    /// <summary>
    /// Adds burned kcal to the Kcal unlock accumulator (no-op for `<= 0`). Frozen once it reaches
    /// the threshold, so it never decreases and the requirement can't be lost.
    /// </summary>
    public void AddKcalUnlock(int kcal)
    {
        if (kcal <= 0) return;
        if (_kcalUnlock >= KcalUnlockThresholdCount) return; // frozen once reached
        _kcalUnlock += kcal;
        Save();
    }

    /// <summary>
    /// Adds a session's minutes to the Kcal time accumulator (no-op for `<= 0`). Frozen once it
    /// reaches the threshold, so it never decreases and the requirement can't be lost.
    /// </summary>
    public void AddKcalTimeUnlock(float minutes)
    {
        if (minutes <= 0f) return;
        if (_kcalTimeUnlock >= KcalTimeUnlockThresholdMinutes) return; // frozen once reached
        _kcalTimeUnlock += minutes;
        Save();
    }

    /// <summary>Cumulative steps across Walk and Sport modes, counted toward the Walking feature unlock.</summary>
    public int WalkingUnlock => _walkingUnlock;

    /// <summary>Cumulative minutes across Walk and Sport modes, counted toward the Walking feature unlock.</summary>
    public float WalkingTimeUnlock => _walkingTimeUnlock;

    /// <summary>
    /// True once BOTH Walking unlock requirements are met: enough steps AND enough playtime,
    /// accumulated across Walk and Sport modes.
    /// </summary>
    public bool IsWalkingUnlocked =>
        _walkingUnlock >= WalkingUnlockThresholdCount && _walkingTimeUnlock >= WalkingTimeUnlockThresholdMinutes;

    /// <summary>
    /// Adds steps to the Walking unlock accumulator (no-op for `<= 0`). Frozen once it reaches the
    /// threshold, so it never decreases and the requirement can't be lost.
    /// </summary>
    public void AddWalkingUnlock(int steps)
    {
        if (steps <= 0) return;
        if (_walkingUnlock >= WalkingUnlockThresholdCount) return; // frozen once reached
        _walkingUnlock += steps;
        Save();
    }

    /// <summary>
    /// Adds a session's minutes to the Walking time accumulator (no-op for `<= 0`). Frozen once it
    /// reaches the threshold, so it never decreases and the requirement can't be lost.
    /// </summary>
    public void AddWalkingTimeUnlock(float minutes)
    {
        if (minutes <= 0f) return;
        if (_walkingTimeUnlock >= WalkingTimeUnlockThresholdMinutes) return; // frozen once reached
        _walkingTimeUnlock += minutes;
        Save();
    }

    /// <summary>
    /// Forces every first-time feature unlock (Star Core, Feeding, Kcal, Walking) to its threshold so
    /// all gates read unlocked. Debug/cheat helper only — persists once. The accumulators are frozen
    /// at/above their thresholds elsewhere, so this leaves them permanently unlocked.
    /// </summary>
    public void MarkAllFtueUnlocked()
    {
        _feedingUnlock    = FeedingUnlockThresholdCount;
        _kcalUnlock       = KcalUnlockThresholdCount;
        _kcalTimeUnlock   = KcalTimeUnlockThresholdMinutes;
        _walkingUnlock    = WalkingUnlockThresholdCount;
        _walkingTimeUnlock = WalkingTimeUnlockThresholdMinutes;
        Save();
    }

    public DailyManager()
    {
        Instance = this;
        // Retry a previously-failed push once the network/auth path is proven healthy again
        // (a successful push anywhere in the app triggers this). Gated on _hasPendingPush so a
        // manager with nothing owed costs one field check — see PendingSyncCoordinator.
        PendingSyncCoordinator.Register(() => _hasPendingPush ? PushToServerAsync() : Task.CompletedTask);
    }

    public async UniTask InitAsync()
    {
        InitCheckpoints();
        Load();
        // A push that failed in a previous run left this set. PendingSyncCoordinator retries it once
        // login succeeds; nothing is pushed here since we may not be authenticated yet at boot.
        _hasPendingPush = SaveManager.Get<DailySaveData>().hasPendingPush;
        ScheduleMidnightResetAsync().Forget();
    }

    private void InitCheckpoints()
    {
        StarCoreCheckpoints = new DailyCheckpoint[StarCoreThresholds.Length];
        for (int i = 0; i < StarCoreThresholds.Length; i++)
            StarCoreCheckpoints[i] = new DailyCheckpoint { threshold = StarCoreThresholds[i] };

        StepCheckpoints = new DailyCheckpoint[StepThresholds.Length];
        for (int i = 0; i < StepThresholds.Length; i++)
            StepCheckpoints[i] = new DailyCheckpoint { threshold = StepThresholds[i] };

        KcalCheckpoints = new DailyCheckpoint[KcalThresholds.Length];
        for (int i = 0; i < KcalThresholds.Length; i++)
            KcalCheckpoints[i] = new DailyCheckpoint { threshold = KcalThresholds[i] };
    }

    private void Load()
    {
        var d = SaveManager.Get<DailySaveData>();
        string today = GetTodayUtcString();

        // All-time — loaded regardless of the day so the unlocks survive day rollover.
        _feedingUnlock = d.feedingUnlock;
        _kcalUnlock = d.kcalUnlock;
        _kcalTimeUnlock = d.kcalTimeUnlock;
        _walkingUnlock = d.walkingUnlock;
        _walkingTimeUnlock = d.walkingTimeUnlock;

        if (d.date == today)
        {
            _starCore = d.starCore;
            _step = d.step;
            _kcal = d.kcal;
            LoadCheckpoints();
        }
        else
        {
            ResetData();
        }
    }

    private void LoadCheckpoints()
    {
        var d = SaveManager.Get<DailySaveData>();
        int starCoreMask = d.starCoreClaimedMask;
        for (int i = 0; i < StarCoreCheckpoints.Length; i++)
            StarCoreCheckpoints[i].isClaimed = (starCoreMask & (1 << i)) != 0;

        int stepMask = d.stepClaimedMask;
        for (int i = 0; i < StepCheckpoints.Length; i++)
            StepCheckpoints[i].isClaimed = (stepMask & (1 << i)) != 0;

        int kcalMask = d.kcalClaimedMask;
        for (int i = 0; i < KcalCheckpoints.Length; i++)
            KcalCheckpoints[i].isClaimed = (kcalMask & (1 << i)) != 0;
    }

    private void Save(bool push = true)
    {
        var d = SaveManager.Get<DailySaveData>();
        d.date = GetTodayUtcString();
        d.starCore = _starCore;
        d.step = _step;
        d.kcal = _kcal;
        d.feedingUnlock = _feedingUnlock;
        d.kcalUnlock = _kcalUnlock;
        d.kcalTimeUnlock = _kcalTimeUnlock;
        d.walkingUnlock = _walkingUnlock;
        d.walkingTimeUnlock = _walkingTimeUnlock;
        SaveCheckpoints(d);
        SaveManager.Save(d);
        SaveManager.Flush();
        
        OnProgressChanged?.Invoke();

        // Mirror the change up to the server so daily progress follows the account. Debounced so a
        // burst of Save()s (checkpoint claims, rapid counter updates) collapses into one push.
        // push:false is used for writes that must NOT touch the server — the sign-out ClearData()
        // (would clobber the outgoing account) and ApplyServerData() (data just came from server).
        if (push) SchedulePush();
    }

    // ─── Server sync ─────────────────────────────────────────────────────────

    private bool _hasPendingPush;
    private CancellationTokenSource _pushCts;

    /// <summary>Set the pending flag and persist it, so a failed push is still known about after a
    /// restart. Skips the write when the value hasn't changed (the common false → false case).</summary>
    private void SetPendingPush(bool pending)
    {
        _hasPendingPush = pending;
        var d = SaveManager.Get<DailySaveData>();
        if (d.hasPendingPush == pending) return;
        d.hasPendingPush = pending;
        SaveManager.Save(d);
        SaveManager.Flush();
    }

    /// <summary>Cancel any in-flight debounce and start a fresh 2-second window (mirrors
    /// BalancesManager). Only the last write in a burst actually reaches the server.</summary>
    private void SchedulePush()
    {
        _pushCts?.Cancel();
        _pushCts = new CancellationTokenSource();
        DebouncedPushAsync(_pushCts.Token).Forget();
    }

    private async UniTaskVoid DebouncedPushAsync(CancellationToken token)
    {
        try
        {
            await UniTask.Delay(2000, cancellationToken: token);
            _ = PushToServerAsync();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer Save() within the debounce window.
        }
    }

    /// <summary>
    /// Push the full current daily state to the server. Safe to call when unauthenticated — skips
    /// silently. Always sends the complete snapshot (not a delta), so a retry can resend as-is.
    /// </summary>
    public async Task PushToServerAsync()
    {
        if (ServerApiCall.Instance == null) return;
        if (UserService.Instance == null || !UserService.Instance.IsAuthenticated()) return;

        var d = SaveManager.Get<DailySaveData>();
        var payload = new ServerDailyData
        {
            Date                = d.date,
            StarCore            = d.starCore,
            Step                = d.step,
            Kcal                = d.kcal,
            StarCoreClaimedMask = d.starCoreClaimedMask,
            StepClaimedMask     = d.stepClaimedMask,
            KcalClaimedMask     = d.kcalClaimedMask,
            FeedingUnlock       = d.feedingUnlock,
            KcalUnlock          = d.kcalUnlock,
            KcalTimeUnlock      = d.kcalTimeUnlock,
            WalkingUnlock       = d.walkingUnlock,
            WalkingTimeUnlock   = d.walkingTimeUnlock,
            LastUpdate          = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };

        try
        {
            var resp = await ServerApiCall.Instance.Push<object>("push_user_daily", payload);
            SetPendingPush(!resp.Success);
            if (!resp.Success)
                LogManager.LogWarning($"[DailyManager] PushToServer failed: {resp.Error?.Message}");
        }
        catch (Exception ex)
        {
            SetPendingPush(true);
            LogManager.LogError($"[DailyManager] PushToServerAsync failed: {ex}");
        }
    }

    /// <summary>
    /// Apply a daily snapshot pulled from the server after a login restore. All-time unlock
    /// accumulators always apply; the per-day counters and claimed checkpoints apply only when the
    /// server snapshot is from the current UTC day, otherwise they reset to a fresh day (mirrors
    /// ShopAdsManager.ApplyServerData's same-day rule). Nothing is owed to the server afterwards.
    /// </summary>
    public void ApplyServerData(ServerDailyData data)
    {
        bool sameDay = data.Date == GetTodayUtcString();

        // All-time — always apply.
        _feedingUnlock     = data.FeedingUnlock;
        _kcalUnlock        = data.KcalUnlock;
        _kcalTimeUnlock    = data.KcalTimeUnlock;
        _walkingUnlock     = data.WalkingUnlock;
        _walkingTimeUnlock = data.WalkingTimeUnlock;

        if (sameDay)
        {
            _starCore = data.StarCore;
            _step     = data.Step;
            _kcal     = data.Kcal;
            ApplyClaimedMasks(data.StarCoreClaimedMask, data.StepClaimedMask, data.KcalClaimedMask);
        }
        else
        {
            _starCore = 0;
            _step     = 0;
            _kcal     = 0;
            ApplyClaimedMasks(0, 0, 0);
        }

        // Persist locally but don't echo straight back to the server, and drop any pending retry
        // inherited from the previous account — this state just came *from* the server.
        Save(push: false);
        SetPendingPush(false);
        LogManager.Log($"[DailyManager] ApplyServerData – sameDay={sameDay} starCore={_starCore} step={_step} kcal={_kcal}");
    }

    private void ApplyClaimedMasks(int starCoreMask, int stepMask, int kcalMask)
    {
        if (StarCoreCheckpoints != null)
            for (int i = 0; i < StarCoreCheckpoints.Length; i++)
                StarCoreCheckpoints[i].isClaimed = (starCoreMask & (1 << i)) != 0;
        if (StepCheckpoints != null)
            for (int i = 0; i < StepCheckpoints.Length; i++)
                StepCheckpoints[i].isClaimed = (stepMask & (1 << i)) != 0;
        if (KcalCheckpoints != null)
            for (int i = 0; i < KcalCheckpoints.Length; i++)
                KcalCheckpoints[i].isClaimed = (kcalMask & (1 << i)) != 0;
    }

    private void SaveCheckpoints(DailySaveData d)
    {
        int starCoreMask = 0;
        for (int i = 0; i < StarCoreCheckpoints.Length; i++)
            if (StarCoreCheckpoints[i].isClaimed) starCoreMask |= (1 << i);

        int stepMask = 0;
        for (int i = 0; i < StepCheckpoints.Length; i++)
            if (StepCheckpoints[i].isClaimed) stepMask |= (1 << i);

        int kcalMask = 0;
        for (int i = 0; i < KcalCheckpoints.Length; i++)
            if (KcalCheckpoints[i].isClaimed) kcalMask |= (1 << i);

        d.starCoreClaimedMask = starCoreMask;
        d.stepClaimedMask = stepMask;
        d.kcalClaimedMask = kcalMask;
    }

    public void ClaimStarCoreCheckpoint(int index)
    {
        if (index < 0 || index >= StarCoreCheckpoints.Length) return;
        StarCoreCheckpoints[index].isClaimed = true;
        Save();
    }

    public void ClaimStepCheckpoint(int index)
    {
        if (index < 0 || index >= StepCheckpoints.Length) return;
        StepCheckpoints[index].isClaimed = true;
        Save();
    }

    public void ClaimKcalCheckpoint(int index)
    {
        if (index < 0 || index >= KcalCheckpoints.Length) return;
        KcalCheckpoints[index].isClaimed = true;
        Save();
    }

    // Last step threshold (10000) rewards a BoxFishTank; all others reward a BoxFishLandscape.
    public static ShopItemType GetStepRewardType(int index) =>
        index == StepThresholds.Length - 1 ? ShopItemType.BoxFishTank : ShopItemType.BoxFishLandscape;

    // Last star-core threshold (1000) rewards a BoxFishTank; all others reward a BoxFishLandscape.
    public static ShopItemType GetStarCoreRewardType(int index) =>
        index == StarCoreThresholds.Length - 1 ? ShopItemType.BoxFishTank : ShopItemType.BoxFishLandscape;

    // Last kcal threshold (2000) rewards a BoxFishTank; all others reward a BoxFishLandscape.
    public static ShopItemType GetKcalRewardType(int index) =>
        index == KcalThresholds.Length - 1 ? ShopItemType.BoxFishTank : ShopItemType.BoxFishLandscape;

    /// <summary>
    /// Count of eligible (reached but unclaimed) step checkpoints. Used for red-dot/notification
    /// gating — the actual claim is per-checkpoint via <see cref="ClaimStepCheckpoint"/>.
    /// </summary>
    public int GetEligibleStepRewardCount()
    {
        int count = 0;
        foreach (var cp in StepCheckpoints)
            if (!cp.isClaimed && _step >= cp.threshold) count++;
        return count;
    }

    public int GetEligibleStarCoreRewardCount()
    {
        int count = 0;
        foreach (var cp in StarCoreCheckpoints)
            if (!cp.isClaimed && _starCore >= cp.threshold) count++;
        return count;
    }

    public int GetEligibleKcalRewardCount()
    {
        int count = 0;
        foreach (var cp in KcalCheckpoints)
            if (!cp.isClaimed && _kcal >= cp.threshold) count++;
        return count;
    }

    public void ResetData()
    {
        _starCore = 0;
        _step = 0;
        _kcal = 0;
        for (int i = 0; i < StarCoreCheckpoints.Length; i++)
            StarCoreCheckpoints[i].isClaimed = false;
        for (int i = 0; i < StepCheckpoints.Length; i++)
            StepCheckpoints[i].isClaimed = false;
        for (int i = 0; i < KcalCheckpoints.Length; i++)
            KcalCheckpoints[i].isClaimed = false;
        Save();

        // Reset the per-day meditation playtime accumulator (float source for the PlaytimeRecordDay
        // achievement) so the new day counts from 0. The all-time totalPlaytime is left intact.
        var playtimeData = SaveManager.Get<PlaytimeSaveData>();
        if (playtimeData.dailyPlaytime != 0f)
        {
            playtimeData.dailyPlaytime = 0f;
            SaveManager.Save(playtimeData);
            SaveManager.Flush();
        }

        // Let any open daily screen rebuild itself now that the counters/checkpoints are cleared.
        OnDailyReset?.Invoke();
    }

    /// <summary>
    /// Clears the user's daily progress (step / star-core counts + claimed checkpoints) in memory
    /// and persists the cleared state. Called on sign-out (RestartLoginFlow) so a freshly logged-in
    /// account doesn't inherit the previous user's daily progress.
    /// </summary>
    public void ClearData()
    {
        _starCore = 0;
        _step = 0;
        _kcal = 0;
        _feedingUnlock = 0;
        _kcalUnlock = 0;
        _kcalTimeUnlock = 0f;
        _walkingUnlock = 0;
        _walkingTimeUnlock = 0f;
        if (StarCoreCheckpoints != null)
            for (int i = 0; i < StarCoreCheckpoints.Length; i++)
                StarCoreCheckpoints[i].isClaimed = false;
        if (StepCheckpoints != null)
            for (int i = 0; i < StepCheckpoints.Length; i++)
                StepCheckpoints[i].isClaimed = false;
        if (KcalCheckpoints != null)
            for (int i = 0; i < KcalCheckpoints.Length; i++)
                KcalCheckpoints[i].isClaimed = false;
        // Sign-out: cancel any scheduled push and save WITHOUT pushing — pushing zeros here would
        // clobber the daily progress of the account being signed out. Drop any pending retry so the
        // next account doesn't inherit it.
        _pushCts?.Cancel();
        Save(push: false);
        SetPendingPush(false);
        LogManager.Log("[DailyManager] ClearData – daily progress reset.");
    }

    /// <summary>
    /// Debug/cheat helper: fires <see cref="SimulateNewDay"/> after a short delay instead of
    /// immediately, so you can open a daily screen (Kcal / Star Core / Walking) and watch it
    /// live-refresh via <see cref="OnDailyReset"/> when the "day" rolls over.
    /// </summary>
    public void SimulateResetAfter(float seconds)
    {
        SimulateResetAfterAsync(seconds < 0f ? 0f : seconds).Forget();
    }

    private async UniTaskVoid SimulateResetAfterAsync(float seconds)
    {
        await UniTask.Delay(TimeSpan.FromSeconds(seconds));
        SimulateNewDay();
    }

    /// <summary>
    /// Simulates a new day: clears the saved date so Load() sees a mismatch,
    /// then calls ResetData() — identical to what happens at real UTC midnight.
    /// </summary>
    public void SimulateNewDay()
    {
        var d = SaveManager.Get<DailySaveData>();
        d.date = "";
        SaveManager.Save(d);
        SaveManager.Flush();
        ResetData();
    }

    private static string GetTodayUtcString() => DateTime.UtcNow.ToString("yyyy-MM-dd");

    /// Time left until the daily reset (next UTC midnight) — matches ScheduleMidnightResetAsync.
    public TimeSpan TimeUntilNextDay
    {
        get
        {
            var now = DateTime.UtcNow;
            return now.Date.AddDays(1) - now;
        }
    }

    private async UniTaskVoid ScheduleMidnightResetAsync()
    {
        while (true)
        {
            var now = DateTime.UtcNow;
            var nextMidnight = now.Date.AddDays(1);
            var secondsUntilMidnight = (nextMidnight - now).TotalSeconds;
            await UniTask.Delay(TimeSpan.FromSeconds(secondsUntilMidnight));
            ResetData();
        }
    }
}