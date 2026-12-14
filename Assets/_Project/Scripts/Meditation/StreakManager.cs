using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Meditation
{
    /// <summary>
    /// Status of a single day in the latest-7-days streak history. Serialized as its int value in
    /// <see cref="StreakSaveData.daysStatus"/> and the server payload (e.g. [1,1,2,1,0,0,0]).
    /// </summary>
    public enum StreakDayStatus
    {
        UnChecked = 0,
        Checked   = 1,
        Freeze    = 2,
        Recovery  = 3,
    }

    /// <summary>
    /// How a meditation <see cref="StreakManager.IncreaseStreak"/> resolved this session. The reward
    /// flow uses it to pick which end-of-session popup to show (see <c>RewardPopupController</c>).
    /// </summary>
    public enum MeditationStreakOutcome
    {
        /// <summary>Already counted today (or a non-meditation activity) — nothing advanced.</summary>
        NoChange,
        /// <summary>+1 with no gap (last active = yesterday).</summary>
        Continued,
        /// <summary>A missed-day gap was bridged by spending streak-freeze(s).</summary>
        FreezeCovered,
        /// <summary>Gap couldn't be covered (or first-ever) — reset to streak 1, history cleared.</summary>
        Reset,
        /// <summary>Accumulating time in Recovery Window, target not yet met.</summary>
        RecoveryProgressed,
        /// <summary>Accumulated 30 mins in Recovery Window, streak restored.</summary>
        RecoverySucceeded,
    }

    /// <summary>
    /// Tracks daily meditation / walk streaks and persists via SaveManager.
    ///
    /// Mirrors the business logic of StreakManager.ts (src/Services/StreakManager.ts).
    ///
    /// Attach to a persistent GameObject (e.g. "Managers") in the Loading scene.
    /// DontDestroyOnLoad is applied in Awake.
    /// </summary>
    public class StreakManager
    {
        public static StreakManager Instance { get; private set; }

        /// <summary>Max streak-freeze items an account can hold. Defaults to 0 owned; once the count
        /// reaches this cap the shop hides the streak-freeze item so no more can be bought.</summary>
        public const int MaxFreeze = 2;

        // ── Internal state ────────────────────────────────────────────────────
        public static TimeSpan DebugTimeOffset = TimeSpan.Zero;

        private static DateTime NowUtc => DateTime.UtcNow + DebugTimeOffset;

        private int    _meditationStreakCount;
        private string _meditationLastDate;
        private bool   _meditationClaimed;
        private string _tutorialStreakDate = "";

        private int    _walkStreakCount;
        private string _walkLastDate;
        private bool   _walkClaimed;

        // Streak-freeze items the user owns (bought in the shop). Global, not per-activity.
        private int    _freezeCount;

        // Recovery Window state
        private string _recoveryWindowStartDate = "";
        private float  _recoveryTimeAccumulated;
        
        public const float RecoveryTargetSeconds = 1800f; // 30 minutes
        public const int RecoveryWindowDays = 7;

        /// <summary>Number of days tracked in the latest-days status history.</summary>
        public const int DaysHistoryLength = 7;

        // Status of the latest 7 days (oldest → newest), each a StreakDayStatus value.
        // Defaults to all-UnChecked ([0,0,0,0,0,0,0]).
        private int[]  _daysStatus = new int[DaysHistoryLength];

        // First day ("yyyy-MM-dd") of the current unbroken Checked run — the anchor for the weekly
        // "perfect week" MasterOfConsistency reward. Set when a Checked day starts a fresh run (after a
        // reset, a Freeze/Recovery gap-fill, or the previous week's award), then the reward is granted
        // once the run reaches DaysHistoryLength consecutive Checked days. "" = no active run.
        // Persisted + server-synced alongside the day history.
        private string _firstDayChecked = "";

        /// <summary>True only when the last push attempt failed and the current streak state is
        /// still unsynced. Gates the PendingSyncCoordinator flush so it only retries a real,
        /// known-failed push (safe to resend as-is here since PushToServer always sends the full
        /// current state, not a delta). Mirrored to <see cref="StreakSaveData.hasPendingPush"/> so
        /// the retry survives the app being killed.</summary>
        private bool _hasPendingPush;

        /// <summary>Set the pending flag and persist it, so a failed push is still known about after
        /// a restart. Skips the write when the value hasn't changed — this runs on every successful
        /// push, and the common case is false → false.</summary>
        private void SetPendingPush(bool pending)
        {
            _hasPendingPush = pending;
            var d = SaveManager.Get<StreakSaveData>();
            if (d.hasPendingPush == pending) return;
            d.hasPendingPush = pending;
            SaveManager.Save(d);
        }

        // ── Lifecycle ─────────────────────────────────────────────────────────

        public UniTask InitAsync()
        {
            Instance = this;
            Load();
            PendingSyncCoordinator.Register(() => _hasPendingPush ? PushToServerAsync() : Task.CompletedTask);
            // Boot order: this manager is created after AchievementManager, so re-sync the
            // streak-backed personal best (StreakRecord) now that both exist.
            AchievementManager.Instance?.UpdatePersonalBestsInternal();
            return UniTask.CompletedTask;
        }

        // ── Persistence ───────────────────────────────────────────────────────

        private void Load()
        {
            var d = SaveManager.Get<StreakSaveData>();
            _meditationStreakCount = d.meditationCount;
            _meditationLastDate    = d.meditationDate;
            _meditationClaimed     = d.meditationClaimed;
            _tutorialStreakDate    = d.tutorialStreakDate ?? "";

            _walkStreakCount = d.walkCount;
            _walkLastDate    = d.walkDate;
            _walkClaimed     = d.walkClaimed;

            _freezeCount     = d.freezeCount;
            _recoveryWindowStartDate = d.recoveryWindowStartDate ?? "";
            _recoveryTimeAccumulated = d.recoveryTimeAccumulated;
            _daysStatus      = NormalizeDays(d.daysStatus);
            _firstDayChecked = d.firstDayChecked ?? "";

            // First-time seed: the day history has never been populated (all-UnChecked), so derive it
            // from the current streak — the most recent `streak` days are Checked (all 7 when the
            // streak is already >= 7). Persisted locally (no push at boot) so it becomes owned data;
            // a later server pull still overwrites it via ApplyServerData.
            if (IsAllUnchecked(_daysStatus))
            {
                _daysStatus  = BuildDaysFromStreak(_meditationStreakCount);
                d.daysStatus = (int[])_daysStatus.Clone();
                SaveManager.Save(d);
            }
            // A push that failed in a previous run left this set. PendingSyncCoordinator retries it
            // once login succeeds (ServerApiCall.RunLogin notifies it), so no push is fired here —
            // at this point in boot we may not be authenticated yet.
            _hasPendingPush = d.hasPendingPush;

            // Sync into MeditationManager so PopupProfile reads the correct value. A broken streak
            // (a full day missed) shows 0 from game start — the real count is kept in
            // _meditationStreakCount so the next session can still restore it with freezes.
            if (MeditationManager.Instance != null)
                MeditationManager.Instance.streak = DisplayMeditationStreak();
        }

        // PushToServer() always sends both meditation and walk state together, so callers
        // that touch both in one action (e.g. ClearData) should push only once at the end.
        private void SaveMeditation(bool push = true)
        {
            var d = SaveManager.Get<StreakSaveData>();
            d.meditationCount    = _meditationStreakCount;
            d.meditationDate     = _meditationLastDate;
            d.meditationClaimed  = _meditationClaimed;
            d.tutorialStreakDate = _tutorialStreakDate;
            SaveManager.Save(d);
            SaveManager.Flush();
            if (push) PushToServer();
        }

        private void SaveWalk(bool push = true)
        {
            var d = SaveManager.Get<StreakSaveData>();
            d.walkCount   = _walkStreakCount;
            d.walkDate    = _walkLastDate;
            d.walkClaimed = _walkClaimed;
            SaveManager.Save(d);
            SaveManager.Flush();
            if (push) PushToServer();
        }

        private void SaveFreeze(bool push = true)
        {
            var d = SaveManager.Get<StreakSaveData>();
            d.freezeCount = _freezeCount;
            SaveManager.Save(d);
            SaveManager.Flush();
            if (push) PushToServer();
        }

        private void SaveRecovery(bool push = true)
        {
            var d = SaveManager.Get<StreakSaveData>();
            d.recoveryWindowStartDate = _recoveryWindowStartDate;
            d.recoveryTimeAccumulated = _recoveryTimeAccumulated;
            SaveManager.Save(d);
            SaveManager.Flush();
            if (push) PushToServer();
        }

        private void SaveDays(bool push = true)
        {
            var d = SaveManager.Get<StreakSaveData>();
            d.daysStatus      = (int[])_daysStatus.Clone();
            d.firstDayChecked = _firstDayChecked;
            SaveManager.Save(d);
            SaveManager.Flush();
            if (push) PushToServer();
        }

        /// <summary>Coerce a loaded/received array to exactly <see cref="DaysHistoryLength"/> entries
        /// (defaulting missing entries to 0/UnChecked), so callers can rely on a fixed-length array.</summary>
        private static int[] NormalizeDays(int[] src)
        {
            var days = new int[DaysHistoryLength];
            if (src != null)
                Array.Copy(src, days, Math.Min(src.Length, DaysHistoryLength));
            return days;
        }

        /// <summary>True when every day is <see cref="StreakDayStatus.UnChecked"/> (i.e. never populated).</summary>
        private static bool IsAllUnchecked(int[] days)
        {
            if (days == null) return true;
            foreach (var s in days)
                if (s != (int)StreakDayStatus.UnChecked) return false;
            return true;
        }

        /// <summary>Build the initial day history from a streak count: the most recent
        /// <paramref name="streak"/> days are Checked (all <see cref="DaysHistoryLength"/> when
        /// streak >= that), the rest UnChecked. e.g. streak 3 → [1,1,1,0,0,0,0].</summary>
        private static int[] BuildDaysFromStreak(int streak)
        {
            var days = new int[DaysHistoryLength];
            for (int i = 0; i < DaysHistoryLength; i++)
                days[i] = i < streak ? (int)StreakDayStatus.Checked : (int)StreakDayStatus.UnChecked;
            return days;
        }

        /// <summary>Index of the most recent non-UnChecked day (where "today" sits), or -1 if none.</summary>
        private static int LastFilledIndex(int[] days)
        {
            int last = -1;
            if (days != null)
                for (int i = 0; i < days.Length; i++)
                    if (days[i] != (int)StreakDayStatus.UnChecked) last = i;
            return last;
        }

        /// <summary>Append day statuses to the rolling history (oldest → newest), shifting the oldest
        /// day out the front once the buffer is full so "today" stays at the last index.</summary>
        private void AppendDays(params int[] statuses)
        {
            int writePos = LastFilledIndex(_daysStatus) + 1; // 0 when empty
            foreach (var s in statuses)
            {
                if (writePos >= DaysHistoryLength)
                {
                    Array.Copy(_daysStatus, 1, _daysStatus, 0, DaysHistoryLength - 1);
                    _daysStatus[DaysHistoryLength - 1] = s;
                    writePos = DaysHistoryLength; // subsequent entries keep shifting
                }
                else
                {
                    _daysStatus[writePos] = s;
                    writePos++;
                }
            }
        }

        /// <summary>Number of full days skipped between two "yyyy-MM-dd" dates (0 when consecutive, i.e.
        /// <paramref name="lastDate"/> is the day before <paramref name="today"/>).</summary>
        private static int MissedDaysBetween(string lastDate, string today)
        {
            if (!TryParseDate(lastDate, out var from) || !TryParseDate(today, out var to)) return 0;
            int diff = (int)(to.Date - from.Date).TotalDays;
            return Math.Max(0, diff - 1);
        }

        private static bool TryParseDate(string date, out DateTime value)
        {
            return DateTime.TryParseExact(date, "yyyy-MM-dd", null,
                System.Globalization.DateTimeStyles.AssumeUniversal |
                System.Globalization.DateTimeStyles.AdjustToUniversal, out value);
        }

        private static bool TryParseExactTime(string dateStr, out DateTime value)
        {
            if (DateTime.TryParse(dateStr, null, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out value))
                return true;
            return TryParseDate(dateStr, out value);
        }

        /// <summary>True when a meditation streak exists but the last active day is neither today nor
        /// yesterday — a full day was missed, so the streak is broken pending the next session.</summary>
        public bool IsMeditationStreakBroken()
        {
            if (_meditationStreakCount <= 0 || string.IsNullOrEmpty(_meditationLastDate)) return false;
            return _meditationLastDate != TodayUtc() && _meditationLastDate != YesterdayUtc();
        }

        /// <summary>Streak value to display: 0 while broken (real count kept for the freeze restore).</summary>
        private int DisplayMeditationStreak() => IsMeditationStreakBroken() ? 0 : _meditationStreakCount;

        private void PushToServer()
        {
            _ = PushToServerAsync();
        }

        private async Task PushToServerAsync()
        {
            if (ServerApiCall.Instance == null) return;
            var payload = new List<ServerStreakEntry>
            {
                new ServerStreakEntry { Type = "meditation", StreakCount = _meditationStreakCount, LastActivityDate = DateToUnixMs(_meditationLastDate), Claimed = _meditationClaimed },
                new ServerStreakEntry { Type = "walk",       StreakCount = _walkStreakCount,       LastActivityDate = DateToUnixMs(_walkLastDate),       Claimed = _walkClaimed },
                // Freeze is a global item count, not a per-day activity, so date/claimed are unused.
                new ServerStreakEntry { Type = "freeze",     StreakCount = _freezeCount },
                // Latest-7-days status history + the weekly-consistency run anchor (first Checked day).
                new ServerStreakEntry { Type = "days",       DaysStatus  = (int[])_daysStatus.Clone(), FirstDayChecked = DateToUnixMs(_firstDayChecked) },
                // In-progress Recovery Window: start date + accumulated meditation seconds, so a
                // partial recovery survives a re-login / device switch (date/claimed unused).
                new ServerStreakEntry { Type = "recovery",   RecoveryStartDate = RecoveryStartUnixMs(), RecoveryTimeAccumulated = _recoveryTimeAccumulated },
            };
            var resp = await ServerApiCall.Instance.Push<bool>("push_streak", payload);
            if (resp.Success)
            {
                SetPendingPush(false);
                LogManager.Log($"[StreakManager] PushToServer – meditation={_meditationStreakCount}, walk={_walkStreakCount}, freeze={_freezeCount}, days=[{string.Join(",", _daysStatus)}], recovery={_recoveryTimeAccumulated}s@{_recoveryWindowStartDate}");
            }
            else
            {
                SetPendingPush(true);
                LogManager.LogWarning($"[StreakManager] PushToServer failed: {resp.Error?.Message}");
            }
        }

        private static long? DateToUnixMs(string date)
        {
            if (string.IsNullOrEmpty(date)) return null;
            if (DateTime.TryParseExact(date, "yyyy-MM-dd", null,
                    System.Globalization.DateTimeStyles.AssumeUniversal |
                    System.Globalization.DateTimeStyles.AdjustToUniversal, out var dt))
                return new DateTimeOffset(dt).ToUnixTimeMilliseconds();
            return null;
        }

        /// <summary>Unix-ms of the active Recovery Window start (the ISO-8601 <see
        /// cref="_recoveryWindowStartDate"/>), or null when there's no active window / it can't be
        /// parsed. Symmetric with the pull in <see cref="ApplyServerData"/>.</summary>
        private long? RecoveryStartUnixMs()
        {
            if (string.IsNullOrEmpty(_recoveryWindowStartDate)) return null;
            if (TryParseExactTime(_recoveryWindowStartDate, out var dt))
                return new DateTimeOffset(dt).ToUnixTimeMilliseconds();
            return null;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        /// <summary>Returns today's UTC date as "yyyy-MM-dd".</summary>
        public static string TodayUtc() => NowUtc.ToString("yyyy-MM-dd");

        /// <summary>Returns yesterday's UTC date as "yyyy-MM-dd".</summary>
        private static string YesterdayUtc()
        {
            return NowUtc.AddDays(-1).ToString("yyyy-MM-dd");
        }

        // ── Public API ────────────────────────────────────────────────────────

        public int GetMeditationStreakCount() => _meditationStreakCount;

        /// <summary>Number of streak-freeze items the user currently owns.</summary>
        public int GetFreezeCount() => _freezeCount;

        /// <summary>True once the user holds the max streak-freeze items — the shop hides the item then.</summary>
        public bool IsFreezeMaxed() => _freezeCount >= MaxFreeze;

        /// <summary>
        /// Add to the streak-freeze item count (e.g. after buying one in the shop) and persist.
        /// Clamped to <see cref="MaxFreeze"/>. Pushes the updated count to the server alongside the
        /// streak state. No-ops (no save/push) when nothing actually changes.
        /// </summary>
        public void AddFreeze(int amount)
        {
            if (amount <= 0) return;
            SetFreeze(_freezeCount + amount);
        }

        /// <summary>
        /// Set the streak-freeze item count directly (used by the cheat panel), clamped to
        /// [0, <see cref="MaxFreeze"/>]. Persists and pushes to the server. No-ops when the clamped
        /// value already matches the current count.
        /// </summary>
        public void SetFreeze(int value)
        {
            int clamped = Mathf.Clamp(value, 0, MaxFreeze);
            if (clamped == _freezeCount) return;
            LogManager.Log($"[StreakManager] SetFreeze {_freezeCount} → {clamped}");
            _freezeCount = clamped;
            SaveFreeze();
        }

        /// <summary>
        /// Latest-7-days streak status (oldest → newest), one <see cref="StreakDayStatus"/> per day.
        /// Returns a copy — mutate via <see cref="SetDaysStatus"/> / <see cref="SetDayStatus"/>.
        /// </summary>
        public int[] GetDaysStatus() => (int[])_daysStatus.Clone();

        /// <summary>
        /// Replace the whole latest-7-days status array (coerced to <see cref="DaysHistoryLength"/>
        /// entries) and persist + push. No-ops when the normalized value matches the current one.
        /// </summary>
        public void SetDaysStatus(int[] status)
        {
            var next = NormalizeDays(status);
            bool changed = false;
            for (int i = 0; i < DaysHistoryLength; i++)
                if (next[i] != _daysStatus[i]) { changed = true; break; }
            if (!changed) return;

            _daysStatus = next;
            LogManager.Log($"[StreakManager] SetDaysStatus [{string.Join(",", _daysStatus)}]");
            SaveDays();
        }

        /// <summary>
        /// Set a single day's status (<paramref name="index"/> 0 = oldest .. 6 = newest) and persist +
        /// push. No-ops for an out-of-range index or when the value is unchanged.
        /// </summary>
        public void SetDayStatus(int index, StreakDayStatus status)
        {
            if (index < 0 || index >= DaysHistoryLength) return;
            if (_daysStatus[index] == (int)status) return;
            _daysStatus[index] = (int)status;
            SaveDays();
        }

        /// <summary>
        /// First day ("yyyy-MM-dd") of the current unbroken Checked run — the anchor the weekly
        /// "perfect week" <see cref="AchievementType.MasterOfConsistency"/> reward is measured from.
        /// "" when there is no active run. Managed internally by <see cref="IncreaseStreak"/>.
        /// </summary>
        public string GetFirstDayChecked() => _firstDayChecked;

        /// <summary>
        /// Evaluate the weekly "perfect week" reward after today has just been appended to the day
        /// history as a Checked day. <paramref name="today"/> is the UTC date string.
        ///
        /// <para>Anchors on <see cref="_firstDayChecked"/> (the first day of the current unbroken
        /// Checked run). A new run starts (anchor reset to today) whenever today is the first Checked
        /// day after a gap — i.e. the previous history day is not Checked (Freeze/Recovery/reset), or
        /// the anchor was cleared by the previous week's award. Once the run reaches
        /// <see cref="DaysHistoryLength"/> consecutive Checked days (anchor exactly
        /// DaysHistoryLength-1 days before today AND every history slot Checked), grant the reward once
        /// and clear the anchor so the next Checked day begins a fresh, non-overlapping week.</para>
        ///
        /// <para>Does not persist/push on its own — the caller (<see cref="IncreaseStreak"/>) writes
        /// <see cref="_firstDayChecked"/> via <see cref="SaveDays"/>; the reward grant pushes its own
        /// achievement delta.</para>
        /// </summary>
        private void EvaluateWeeklyConsistency(string today)
        {
            int last = LastFilledIndex(_daysStatus);
            if (last < 0 || _daysStatus[last] != (int)StreakDayStatus.Checked) return; // today not Checked

            bool prevChecked = last >= 1 && _daysStatus[last - 1] == (int)StreakDayStatus.Checked;

            // First Checked day of a new run: right after a Freeze/Recovery/reset gap, or right after
            // the previous week was awarded (anchor cleared). Seed the anchor and wait for the run.
            if (!prevChecked || string.IsNullOrEmpty(_firstDayChecked))
            {
                _firstDayChecked = today;
                return;
            }

            // Continuing the run: award once it spans a full window of consecutive Checked days.
            int daysPassed = DaysPassed(_firstDayChecked, today);
            bool wholeWindowChecked = IsWholeWindowChecked();
            bool perfectWeek = daysPassed == DaysHistoryLength - 1 && wholeWindowChecked;
            if (perfectWeek)
            {
                AchievementManager.Instance?.UpdateReward(AchievementType.MasterOfConsistency);
                _firstDayChecked = ""; // re-arm: the next Checked day seeds a fresh, non-overlapping week
            }
        }

        /// <summary>True when every slot in the day history is <see cref="StreakDayStatus.Checked"/>.</summary>
        private bool IsWholeWindowChecked()
        {
            for (int i = 0; i < _daysStatus.Length; i++)
                if (_daysStatus[i] != (int)StreakDayStatus.Checked) return false;
            return true;
        }

        /// <summary>
        /// Get current streak state for the given activity.
        /// Mirrors getStreak(activity) in StreakManager.ts.
        /// </summary>
        public StreakSendData GetStreak(string activity)
        {
            GetActivityState(activity, out int count, out string lastDate, out bool claimed);

            string today = TodayUtc();
            bool alreadyIncreaseToday  = lastDate == today;
            bool alreadyClaimedToday   = alreadyIncreaseToday && claimed;

            // A broken meditation streak reads as 0 until the next session restores or resets it.
            if (activity == "meditation" && IsMeditationStreakBroken()) count = 0;

            // Reset claimed flag if date changed (mirrors TS logic)
            if (!alreadyIncreaseToday)
            {
                SetActivityClaimed(activity, false);
            }

            return new StreakSendData
            {
                streakCount          = count,
                alreadyClaimedToday  = alreadyClaimedToday,
                alreadyIncreaseToday = alreadyIncreaseToday,
            };
        }

        /// <summary>
        /// Cheat helper: Forces the current recovery window to expire by backdating its start date.
        /// </summary>
        public void ForceExpireRecoveryWindowForCheat()
        {
            if (!string.IsNullOrEmpty(_recoveryWindowStartDate))
            {
                _recoveryWindowStartDate = NowUtc.AddDays(-(RecoveryWindowDays + 1)).ToString("O");
                SaveRecovery();
                LogManager.Log("[StreakManager] Cheat: Forced Recovery Window to expire by backdating start date.");
            }
        }

        public void SetRecoveryWindowRemainingTimeForCheat(int secondsLeft)
        {
            if (!string.IsNullOrEmpty(_recoveryWindowStartDate))
            {
                // To have exactly `secondsLeft` remaining, the window must have started `(RecoveryWindowDays - secondsLeft)` ago.
                // startDate = Now + secondsLeft - RecoveryWindowDays
                _recoveryWindowStartDate = NowUtc.AddSeconds(secondsLeft).AddDays(-RecoveryWindowDays).ToString("O");
                SaveRecovery();
                LogManager.Log($"[StreakManager] Cheat: Forced Recovery Window to have {secondsLeft}s remaining.");
            }
        }

        public bool IsRecoveryWindowExpired()
        {
            if (string.IsNullOrEmpty(_recoveryWindowStartDate)) return false;
            if (TryParseExactTime(_recoveryWindowStartDate, out var startDate))
            {
                TimeSpan passed = NowUtc - startDate;
                return passed.TotalDays >= RecoveryWindowDays;
            }
            return false;
        }

        public float GetRecoveryTimeAccumulated()
        {
            if (IsRecoveryWindowExpired()) return 0f;
            return _recoveryTimeAccumulated;
        }
        public int GetRecoveryDaysLeft()
        {
            if (string.IsNullOrEmpty(_recoveryWindowStartDate)) return RecoveryWindowDays;
            if (TryParseExactTime(_recoveryWindowStartDate, out var start))
            {
                TimeSpan diff = start.AddDays(RecoveryWindowDays) - NowUtc;
                return Mathf.Max(0, (int)diff.TotalDays);
            }
            return RecoveryWindowDays;
        }

        public TimeSpan GetRecoveryTimeLeft()
        {
            if (string.IsNullOrEmpty(_recoveryWindowStartDate)) return TimeSpan.FromDays(RecoveryWindowDays);
            if (TryParseExactTime(_recoveryWindowStartDate, out var startDate))
            {
                DateTime expiryDate = startDate.AddDays(RecoveryWindowDays);
                TimeSpan remaining = expiryDate - NowUtc;
                return remaining.Ticks > 0 ? remaining : TimeSpan.Zero;
            }
            return TimeSpan.Zero;
        }

        public void ClearRecoveryWindow()
        {
            _recoveryWindowStartDate = "";
            _recoveryTimeAccumulated = 0f;
            // Push the cleared window so the server no longer restores a stale in-progress recovery
            // on the next login / device switch.
            SaveRecovery();
        }

        /// <summary>
        /// Processes a session duration (in seconds) for Streak Recovery. 
        /// If a recovery window is active (or needs to start because the streak is broken),
        /// it accumulates the time and triggers recovery if the target is met.
        /// </summary>
        public MeditationStreakOutcome AddRecoveryTime(float durationSeconds)
        {
            if (durationSeconds >= 300f)
            {
                UnityEngine.PlayerPrefs.SetInt("ValidSession_" + TodayUtc(), 1);
                UnityEngine.PlayerPrefs.Save();
            }

            if (!IsMeditationStreakBroken())
            {
                // Streak is not broken. If a window was somehow active, clear it (and push so the
                // server drops the stale window too).
                if (!string.IsNullOrEmpty(_recoveryWindowStartDate))
                {
                    _recoveryWindowStartDate = "";
                    _recoveryTimeAccumulated = 0f;
                    SaveRecovery();
                }
                return MeditationStreakOutcome.NoChange;
            }

            // Check if the user has enough Freezes to cover this gap AND they are not currently in a recovery window.
            // If so, we bypass Recovery. If this is a qualifying session (>= 5 mins), IncreaseStreak will consume the freeze to restore the streak automatically.
            int missedDays = string.IsNullOrEmpty(_meditationLastDate) ? 0 : MissedDaysBetween(_meditationLastDate, TodayUtc());
            bool isInRecovery = !string.IsNullOrEmpty(_recoveryWindowStartDate) && !IsRecoveryWindowExpired();
            
            LogManager.Log($"[StreakManager] AddRecoveryTime check: missedDays={missedDays}, _freezeCount={_freezeCount}, isInRecovery={isInRecovery}, duration={durationSeconds}");
            if (missedDays > 0 && _freezeCount >= missedDays && !isInRecovery)
            {
                LogManager.Log($"[StreakManager] AddRecoveryTime bypassing Recovery due to enough freezes.");
                return MeditationStreakOutcome.NoChange;
            }

            string today = TodayUtc();
            if (string.IsNullOrEmpty(_recoveryWindowStartDate))
            {
                // Start a new recovery window at this exact time
                _recoveryWindowStartDate = NowUtc.ToString("O");
                _recoveryTimeAccumulated = 0f;
                LogManager.Log($"[StreakManager] Started Recovery Window on {_recoveryWindowStartDate}");
            }
            else if (IsRecoveryWindowExpired())
            {
                LogManager.Log($"[StreakManager] Recovery Window expired. Restarting.");
                _recoveryWindowStartDate = NowUtc.ToString("O");
                _recoveryTimeAccumulated = 0f;
            }

            _recoveryTimeAccumulated += durationSeconds;
            LogManager.Log($"[StreakManager] AddRecoveryTime: +{durationSeconds}s. Total: {_recoveryTimeAccumulated}s");

            // NOTE: the success branch below pushes via RestoreStreakFromRecovery / IncreaseStreak
            // (whose payload already carries the recovery fields); the progressed branch pushes at the
            // end of this method so partial recovery progress reaches the server too.

            if (_recoveryTimeAccumulated >= RecoveryTargetSeconds)
            {
                // Recovery Success!
                LogManager.Log("[StreakManager] Recovery Success!");
                RestoreStreakFromRecovery();
                
                bool hasValidSessionToday = UnityEngine.PlayerPrefs.GetInt("ValidSession_" + today, 0) == 1;
                if (hasValidSessionToday)
                {
                    IncreaseStreak("meditation");
                }

                // We NO LONGER clear the window here so the UI can still read it.
                // It will be explicitly cleared by the UI (or auto-cleared on next session).
                return MeditationStreakOutcome.RecoverySucceeded;
            }

            // Persist + push so partial recovery progress (window start + accumulated time) survives a
            // re-login / device switch.
            SaveRecovery();
            return MeditationStreakOutcome.RecoveryProgressed;
        }

        /// <summary>
        /// Increase streak for the given activity (at most once per UTC day).
        ///
        /// Meditation additionally maintains the day-status history and consumes streak-freezes to
        /// bridge missed days:
        ///  • last active = yesterday → +1 and today marked Checked (normal continuation);
        ///  • a gap of N missed days, freezeCount >= N → spend N freezes, +1 (frozen days don't add
        ///    to the count), each missed day marked Freeze and today Checked (streak preserved);
        ///  • a gap the freezes can't cover (or first-ever) → reset to 1 and history to [Checked,0…].
        ///
        /// Returns how it resolved so the reward flow can pick the right end-of-session popup.
        /// </summary>
        public MeditationStreakOutcome IncreaseStreak(string activity)
        {
            GetActivityState(activity, out int count, out string lastDate, out bool claimed);

            string today     = TodayUtc();
            string yesterday = YesterdayUtc();

            if (lastDate == today)
            {
                return MeditationStreakOutcome.NoChange; // already counted today
            }

            if (activity != "meditation")
            {
                // Walk has no day-history / freeze handling — keep the simple rule.
                int wc = (lastDate == yesterday) ? count + 1 : 1;
                SetActivityState(activity, wc, today, false);
                return MeditationStreakOutcome.NoChange; // walk doesn't drive the meditation popups
            }

            int  newCount;
            MeditationStreakOutcome outcome;
            bool continuing = lastDate == yesterday;
            int  missedDays = continuing || string.IsNullOrEmpty(lastDate)
                ? 0
                : MissedDaysBetween(lastDate, today);

            if (continuing)
            {
                newCount = count + 1;
                outcome  = MeditationStreakOutcome.Continued;
                AppendDays((int)StreakDayStatus.Checked);
            }
            else if (missedDays > 0 && _freezeCount >= missedDays)
            {
                // Freezes cover the whole gap: keep the streak (count is the real pre-break value),
                // add today, and record the bridged days as Freeze.
                _freezeCount -= missedDays;
                newCount = count + 1;
                outcome  = MeditationStreakOutcome.FreezeCovered;

                var appended = new int[missedDays + 1];
                for (int i = 0; i < missedDays; i++) appended[i] = (int)StreakDayStatus.Freeze;
                appended[missedDays] = (int)StreakDayStatus.Checked;
                AppendDays(appended);
            }
            else
            {
                // First-ever session, or a gap the freezes can't cover → fresh start.
                newCount    = 1;
                outcome     = MeditationStreakOutcome.Reset;
                _daysStatus = BuildDaysFromStreak(1); // [1,0,0,0,0,0,0]
            }
            
            // Today is now the newest Checked day in the history: update the perfect-week run anchor and
            // grant MasterOfConsistency if this completes a full week of consecutive Checked days.
            EvaluateWeeklyConsistency(today);

            LogManager.Log($"[StreakManager] IncreaseStreak – {count}→{newCount} date={today} " +
                           $"missed={missedDays} freezeLeft={_freezeCount} days=[{string.Join(",", _daysStatus)}] " +
                           $"firstDayChecked={_firstDayChecked} outcome={outcome}");

            // Persist the freeze + day-history changes locally first (no push), then let
            // SetActivityState fire the single push — its payload reads these in-memory fields.
            SaveFreeze(push: false);
            SaveDays(push: false);
            SetActivityState(activity, newCount, today, false);
            return outcome;
        }

        /// <summary>
        /// Claim the streak reward for the given activity.
        /// Mirrors claimReward(activity) in StreakManager.ts.
        /// <paramref name="increaseStreak"/> defaults to true (ensures the streak is counted before
        /// claiming). The meditation reward flow passes false because the streak is already advanced
        /// (conditionally, gated on session length) in RewardPopupController.SetMeditationTimes.
        /// </summary>
        public void ClaimReward(string activity, bool increaseStreak = true)
        {
            if (increaseStreak) IncreaseStreak(activity); // ensure streak increased
            SetActivityClaimed(activity, true);
            LogManager.Log($"[StreakManager] ClaimReward – activity={activity}");
        }

        /// <summary>Clear all streak data (mirrors clearLocalData()).</summary>
        public void ClearData()
        {
            if (MeditationManager.Instance != null)
            {
                MeditationManager.Instance.streak = 0;
                MeditationManager.Instance.alreadyIncreaseToday = false;
                MeditationManager.Instance.alreadyClaimedToday = false;
            }
            _meditationStreakCount = 0;
            _meditationLastDate    = "";
            _meditationClaimed     = false;
            _tutorialStreakDate    = "";

            _walkStreakCount = 0;
            _walkLastDate    = "";
            _walkClaimed     = false;

            _freezeCount     = 0;
            _recoveryWindowStartDate = "";
            _recoveryTimeAccumulated = 0f;
            _daysStatus      = new int[DaysHistoryLength];
            _firstDayChecked = "";

            SaveMeditation(push: false);
            SaveWalk(push: false);
            SaveFreeze(push: false);
            SaveRecovery(push: false);
            SaveDays();
            LogManager.Log("[StreakManager] ClearData – all streaks reset.");
        }

        /// <summary>
        /// Directly set the meditation streak count.
        /// Mirrors setStreak(value) in StreakManager.ts.
        /// <para><paramref name="countAsToday"/> controls the last-activity date. Default (false)
        /// backdates it to yesterday so today's session still counts as a continuation (+1) — the
        /// normal "seed a streak the user can keep growing today" behaviour. When true, today is
        /// recorded as the last active day, so a later session the same day reads as already-counted
        /// (<see cref="IncreaseStreak"/> returns <see cref="MeditationStreakOutcome.NoChange"/>) and
        /// the streak can't be bumped again until tomorrow — used when onboarding grants the day-1
        /// streak as if the tutorial itself were today's meditation.</para>
        /// </summary>
        public void SetMeditationStreak(int value, bool countAsToday = false)
        {
            if (MeditationManager.Instance != null)
                MeditationManager.Instance.streak = value;
            _meditationStreakCount = value;
            _meditationLastDate    = countAsToday ? TodayUtc() : YesterdayUtc();
            _meditationClaimed     = false;
            _tutorialStreakDate    = (countAsToday && value > 0) ? TodayUtc() : "";
            SaveMeditation();

            // Rebuild the day history to match the streak: the most recent `value` days Checked, the
            // rest UnChecked (all Checked once value >= DaysHistoryLength). e.g. 3 → [1,1,1,0,0,0,0],
            // 7+ → [1,1,1,1,1,1,1].
            _daysStatus = BuildDaysFromStreak(value);
            // Anchor the perfect-week run at the first day of the streak. The last Checked day is
            // yesterday (or today when countAsToday), so a run of `value` days starts value-1 days
            // before it: today-value normally, today-(value-1) when the last day is today. value 0 = no run.
            _firstDayChecked = value > 0
                ? (countAsToday ? NowUtc.AddDays(-(value - 1)) : NowUtc.AddDays(-value)).ToString("yyyy-MM-dd")
                : "";
            SaveDays();
        }

        /// <summary>
        /// Cheat/testing helper: pretend the last meditation was <paramref name="daysAgo"/> days ago
        /// (clamped ≥ 1) by backdating the last-activity date, without touching the streak count or day
        /// history — so the next session exercises the freeze-restore path. Refreshes the displayed
        /// streak (0 once this makes it broken), persists, and pushes. Returns the resulting missed-day
        /// count (0 when daysAgo == 1, i.e. yesterday → still a continuation).
        /// </summary>
        public int SkipMeditationDays(int daysAgo)
        {
            daysAgo = Mathf.Max(1, daysAgo);
            _meditationLastDate = NowUtc.AddDays(-daysAgo).ToString("yyyy-MM-dd");
            _tutorialStreakDate = "";
            if (MeditationManager.Instance != null)
                MeditationManager.Instance.streak = DisplayMeditationStreak();
            SaveMeditation();
            
            UnityEngine.PlayerPrefs.DeleteKey("ValidSession_" + TodayUtc());

            int missed = MissedDaysBetween(_meditationLastDate, TodayUtc());
            LogManager.Log($"[StreakManager] SkipMeditationDays daysAgo={daysAgo} lastDate={_meditationLastDate} missed={missed}");
            return missed;
        }

        public string GetMeditationLastDate() => _meditationLastDate;

        /// <summary>
        /// True when today's meditation streak (day 1) was granted by completing the onboarding tutorial
        /// rather than a regular meditation session. Automatically becomes false on the next UTC day
        /// (or if streak data is cleared/backdated/overwritten by a returning account).
        /// </summary>
        public bool HasReceivedTutorialStreakToday()
        {
            string today = TodayUtc();
            if (string.IsNullOrEmpty(today) || _meditationLastDate != today)
                return false;

            if (!string.IsNullOrEmpty(_tutorialStreakDate) && _tutorialStreakDate == today)
                return true;

            // Fallback for accounts that finished tutorial before tutorialStreakDate was saved (or synced
            // across devices on Day 1): streak == 1 today, unclaimed, and < 5 minutes of daily playtime.
            if (_meditationStreakCount == 1 && !_meditationClaimed)
            {
                var playtimeData = SaveManager.Get<PlaytimeSaveData>();
                float dailyMinutes = playtimeData != null ? playtimeData.dailyPlaytime : 0f;
                if (dailyMinutes < 5f)
                    return true;
            }

            return false;
        }

        public static int DaysPassed(string fromDate, string toDate)
        {
            if (!TryParseDate(fromDate, out var from) || !TryParseDate(toDate, out var to)) return 0;
            return (int)(to.Date - from.Date).TotalDays;
        }

        private void RestoreStreakFromRecovery()
        {
            string today = TodayUtc();
            int missedDays = string.IsNullOrEmpty(_meditationLastDate) ? 0 : MissedDaysBetween(_meditationLastDate, today);

            // Recover the gap. We ONLY add Recovery statuses for the missed days (ending yesterday).
            // Today remains unfilled until the user completes a valid session.
            if (missedDays > 0)
            {
                var appended = new int[missedDays];
                for (int i = 0; i < missedDays; i++) appended[i] = (int)StreakDayStatus.Recovery;
                AppendDays(appended);
            }
            
            // Set the last date to yesterday, so the gap is closed,
            // but today is still pending completion.
            SetActivityState("meditation", _meditationStreakCount, YesterdayUtc(), false);
        }

        private void GetActivityState(string activity, out int count, out string lastDate, out bool claimed)
        {
            if (activity == "meditation")
            {
                count    = _meditationStreakCount;
                lastDate = _meditationLastDate;
                claimed  = _meditationClaimed;
            }
            else // "walk"
            {
                count    = _walkStreakCount;
                lastDate = _walkLastDate;
                claimed  = _walkClaimed;
            }
        }

        private void SetActivityState(string activity, int count, string lastDate, bool claimed)
        {
            if (activity == "meditation")
            {
                _meditationStreakCount = count;
                _meditationLastDate    = lastDate;
                _meditationClaimed     = claimed;
                _tutorialStreakDate    = "";
                if (MeditationManager.Instance != null)
                    MeditationManager.Instance.streak = count;
                SaveMeditation();
                if (AchievementManager.Instance != null)
                {
                    int prevRecord = AchievementManager.Instance.GetPersonalBestMaxCount(AchievementType.StreakRecord);
                    
                    AchievementManager.Instance.SetPersonalBest(AchievementType.StreakRecord, count);
                    AchievementManager.Instance.SetReward(AchievementType.StreakGuru, count);

                    // StreakRecover (one-time): reached the previous best streak again the second+ time.
                    // if (prevRecord > 0 && count == prevRecord)
                        // AchievementManager.Instance.SetReward(AchievementType.StreakRecover, 1);
                }
            }
            else
            {
                _walkStreakCount = count;
                _walkLastDate    = lastDate;
                _walkClaimed     = claimed;
                SaveWalk();
            }
        }

        private void SetActivityClaimed(string activity, bool claimed)
        {
            if (activity == "meditation")
            {
                _meditationClaimed = claimed;
                SaveMeditation();
            }
            else
            {
                _walkClaimed = claimed;
                SaveWalk();
            }
        }

        /// <summary>
        /// Apply streak data pulled from the server, updating both in-memory state and SaveManager.
        /// Called by ServerBackup after a successful user_streak pull.
        /// </summary>
        public void ApplyServerData(List<ServerStreakEntry> entries)
        {
            foreach (var entry in entries)
            {
                if (string.IsNullOrEmpty(entry.Type)) continue;
                string dateStr = entry.LastActivityDate.HasValue
                    ? DateTimeOffset.FromUnixTimeMilliseconds(entry.LastActivityDate.Value)
                        .UtcDateTime.ToString("yyyy-MM-dd")
                    : "";
                string act = entry.Type.ToLower();
                var d = SaveManager.Get<StreakSaveData>();
                if (act == "meditation")
                {
                    _meditationStreakCount = entry.StreakCount;
                    _meditationLastDate    = dateStr;
                    _meditationClaimed     = entry.Claimed;
                    d.meditationCount   = _meditationStreakCount;
                    d.meditationDate    = _meditationLastDate;
                    d.meditationClaimed = _meditationClaimed;
                    if (_meditationStreakCount != 1 || _meditationLastDate != _tutorialStreakDate || _meditationClaimed)
                        _tutorialStreakDate = "";
                    d.tutorialStreakDate = _tutorialStreakDate;
                    SaveManager.Save(d);

                    if (MeditationManager.Instance != null)
                    {
                        MeditationManager.Instance.streak               = _meditationStreakCount;
                        MeditationManager.Instance.alreadyClaimedToday  = entry.Claimed;
                        MeditationManager.Instance.alreadyIncreaseToday = entry.Claimed;
                    }
                    AchievementManager.Instance?.SetPersonalBest(AchievementType.StreakRecord, _meditationStreakCount);
                    AchievementManager.Instance?.SetReward(AchievementType.StreakGuru, _meditationStreakCount);
                }
                else if (act == "walk")
                {
                    _walkStreakCount = entry.StreakCount;
                    _walkLastDate    = dateStr;
                    _walkClaimed     = entry.Claimed;
                    d.walkCount   = _walkStreakCount;
                    d.walkDate    = _walkLastDate;
                    d.walkClaimed = _walkClaimed;
                    SaveManager.Save(d);
                }
                else if (act == "freeze")
                {
                    _freezeCount   = entry.StreakCount;
                    d.freezeCount  = _freezeCount;
                    SaveManager.Save(d);
                }
                else if (act == "days")
                {
                    _daysStatus      = NormalizeDays(entry.DaysStatus);
                    _firstDayChecked = entry.FirstDayChecked.HasValue
                        ? DateTimeOffset.FromUnixTimeMilliseconds(entry.FirstDayChecked.Value).UtcDateTime.ToString("yyyy-MM-dd")
                        : "";
                    d.daysStatus      = (int[])_daysStatus.Clone();
                    d.firstDayChecked = _firstDayChecked;
                    SaveManager.Save(d);
                }
                else if (act == "recovery")
                {
                    // Restore the in-progress Recovery Window (ISO-8601 O-format, symmetric with the
                    // push in RecoveryStartUnixMs). Empty start date = no active window.
                    _recoveryWindowStartDate = entry.RecoveryStartDate.HasValue
                        ? DateTimeOffset.FromUnixTimeMilliseconds(entry.RecoveryStartDate.Value).UtcDateTime.ToString("O")
                        : "";
                    _recoveryTimeAccumulated  = entry.RecoveryTimeAccumulated;
                    d.recoveryWindowStartDate = _recoveryWindowStartDate;
                    d.recoveryTimeAccumulated = _recoveryTimeAccumulated;
                    SaveManager.Save(d);
                }
            }
            // Came *from* the server, so nothing is owed to it — drop any pending retry inherited
            // from the previous account.
            SetPendingPush(false);
            SaveManager.Flush();
            LogManager.Log($"[StreakManager] ApplyServerData – {entries.Count} entries applied.");
        }
    }
}

