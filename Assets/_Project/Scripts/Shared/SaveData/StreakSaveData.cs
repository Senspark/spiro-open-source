using System;

namespace Spiro.Shared
{
    [Serializable]
    public class StreakSaveData : SaveData
    {
        public override string FileName => "streak.sav";

        public int    meditationCount;
        public string meditationDate = "";
        public bool   meditationClaimed;
        public int    walkCount;
        public string walkDate = "";
        public bool   walkClaimed;

        // Number of streak-freeze items the user owns (bought in the shop). Consumed to protect a
        // streak from resetting after a missed day. Pushed/pulled alongside the streak counts.
        public int    freezeCount;

        // Start date of the current Recovery Window (ISO 8601 string or empty if no active window).
        public string recoveryWindowStartDate = "";

        // Total actual duration (in seconds) accumulated during the current Recovery Window.
        public float recoveryTimeAccumulated;

        // Status of the latest 7 days, oldest → newest. Each entry is a StreakDayStatus value:
        // 0 = UnChecked, 1 = Checked, 2 = Freeze, 3 = Recovery. Defaults to all-UnChecked.
        // Pushed/pulled alongside the streak counts.
        public int[]  daysStatus = new int[7];

        // First day ("yyyy-MM-dd") of the current unbroken Checked run — the anchor the weekly "perfect
        // week" MasterOfConsistency reward is measured from (granted once the run reaches 7 consecutive
        // Checked days, then cleared to re-arm the next week). "" = no active run. Pushed/pulled
        // alongside the streak state.
        public string firstDayChecked = "";

        // True when a push_streak failed and this streak state is still unsynced. Persisted (rather
        // than kept only in StreakManager._hasPendingPush) so the retry survives the app being
        // killed — on the next launch the flag is reloaded and the push is retried after login.
        public bool hasPendingPush;

        // UTC date ("yyyy-MM-dd") when onboarding granted the day-1 meditation streak (countAsToday: true).
        // Empty when not granted by tutorial (or cleared). Used by QuestScene to hide StreakWidgetCard on
        // that first day since today's +1 streak was already awarded by the tutorial.
        public string tutorialStreakDate = "";
    }
}
