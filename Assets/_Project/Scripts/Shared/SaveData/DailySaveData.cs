using System;

namespace Spiro.Shared
{
    [Serializable]
    public class DailySaveData : SaveData
    {
        public override string FileName => "daily.sav";

        /// <summary>UTC date string (yyyy-MM-dd) of the last day daily data was recorded.</summary>
        public string date = "";
        /// <summary>Star cores earned today (resets at 00:00 UTC).</summary>
        public int starCore;
        /// <summary>Steps counted today (resets at 00:00 UTC).</summary>
        public int step;
        /// <summary>Kcal burned today (resets at 00:00 UTC).</summary>
        public int kcal;
        /// <summary>Bitmask of claimed star-core checkpoint indices (bits 0-4, resets daily).</summary>
        public int starCoreClaimedMask;
        /// <summary>Bitmask of claimed step checkpoint indices (bits 0-4, resets daily).</summary>
        public int stepClaimedMask;
        /// <summary>Bitmask of claimed kcal checkpoint indices (bits 0-4, resets daily).</summary>
        public int kcalClaimedMask;
        /// <summary>
        /// Most fish equipped in a single Fish Tank, counted toward the one-time Feeding feature
        /// unlock. All-time (does NOT reset at day rollover, only cleared on sign-out) and frozen once
        /// the threshold is reached. See DailyManager.FeedingUnlock.
        /// </summary>
        public int feedingUnlock;
        /// <summary>
        /// Cumulative kcal burned in Sport mode, counted toward the Kcal feature unlock. All-time
        /// (does NOT reset at day rollover, only cleared on sign-out) and frozen once the threshold is
        /// reached. See DailyManager.KcalUnlock.
        /// </summary>
        public int kcalUnlock;
        /// <summary>
        /// Cumulative minutes in Sport mode, counted toward the Kcal feature unlock.
        /// All-time (does NOT reset at day rollover, only cleared on sign-out) and frozen once the
        /// threshold is reached. See DailyManager.KcalTimeUnlock.
        /// </summary>
        public float kcalTimeUnlock;
        /// <summary>
        /// Cumulative steps counted across Walk and Sport modes, toward the Walking feature unlock.
        /// All-time (does NOT reset at day rollover, only cleared on sign-out) and frozen once the
        /// threshold is reached. See DailyManager.WalkingUnlock.
        /// </summary>
        public int walkingUnlock;
        /// <summary>
        /// Cumulative minutes across Walk and Sport modes, counted toward the Walking feature unlock.
        /// All-time (does NOT reset at day rollover, only cleared on sign-out) and frozen once the
        /// threshold is reached. See DailyManager.WalkingTimeUnlock.
        /// </summary>
        public float walkingTimeUnlock;

        /// <summary>
        /// True only when the last push to the server failed and the current daily state is still
        /// unsynced. Gates the PendingSyncCoordinator retry so it only re-sends a real, known-failed
        /// push (safe to resend as-is — DailyManager.PushToServerAsync always sends the full current
        /// state, not a delta). Survives an app kill so the retry isn't lost. Mirrors
        /// BalancesSaveData.hasPendingPush / ShopAdsSaveData.hasPendingPush.
        /// </summary>
        public bool hasPendingPush;
    }
}
