using System;

namespace Spiro.Shared
{
    [Serializable]
    public class PlaytimeSaveData : SaveData
    {
        public override string FileName => "playtime.sav";

        // All-time meditation playtime, in minutes (fractional). Source of truth for the
        // PlaytimeRecord / MeditationAdept hour achievements.
        public float totalPlaytime;

        // Per-day meditation playtime, in minutes (fractional). Reset at day rollover by
        // DailyManager.ResetData. Source of truth for the PlaytimeRecordDay hour achievement —
        // kept as a float so sub-hour sessions accumulate instead of flooring to 0 each session.
        public float dailyPlaytime;

        // Minutes recorded locally (session end) but not yet confirmed pushed to the server —
        // accumulates across failed push_playtime_v2 attempts so a failed delta is never lost,
        // rather than being silently dropped when the next session sends a fresh delta. Cleared to 0
        // on the next successful push. See ServerApiCall.PushPlaytimeDeltaAsync.
        public float pendingPlaytimeDelta;
    }
}
