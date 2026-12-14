using System;
using System.Collections.Generic;

namespace Spiro.Shared
{
    /// <summary>
    /// Save data class for News Feed feature.
    /// Manages:
    /// 1. Cumulative earned Star Core & Zen Points (never reset on spend).
    /// 2. Session counts per mode & total quality sessions.
    /// 3. Triggered milestone keys for deduplication.
    /// </summary>
    [Serializable]
    public class NewsFeedSaveData : SaveData
    {
        public override string FileName => "news_feed.sav";

        /// <summary>Cumulative total Star Cores earned by the player across all sources.</summary>
        public long cumulativeEarnedStarCore;

        /// <summary>Cumulative total Zen Points earned by the player across all sources.</summary>
        public long cumulativeEarnedZenPoint;

        /// <summary>Total quality sessions (>= 60 minutes) completed across all modes.</summary>
        public int totalQualitySessions;

        /// <summary>Session counts per mode.</summary>
        public List<ModeSessionCount> modeSessionCounts = new List<ModeSessionCount>();

        /// <summary>
        /// Set of milestone keys already triggered and posted to feed.
        /// Prevents double posting when reaching the same milestone again.
        /// </summary>
        public List<string> triggeredMilestones = new List<string>();

        public bool HasTriggered(string key)
        {
            return triggeredMilestones != null && triggeredMilestones.Contains(key);
        }

        public void MarkTriggered(string key)
        {
            if (triggeredMilestones == null) triggeredMilestones = new List<string>();
            if (!triggeredMilestones.Contains(key))
            {
                triggeredMilestones.Add(key);
            }
        }

        public int GetModeSessionCount(string mode)
        {
            if (modeSessionCounts == null) return 0;
            var item = modeSessionCounts.Find(m => m.mode == mode);
            return item != null ? item.count : 0;
        }

        public int IncrementModeSessionCount(string mode)
        {
            if (modeSessionCounts == null) modeSessionCounts = new List<ModeSessionCount>();
            var item = modeSessionCounts.Find(m => m.mode == mode);
            if (item != null)
            {
                item.count++;
                return item.count;
            }
            else
            {
                modeSessionCounts.Add(new ModeSessionCount { mode = mode, count = 1 });
                return 1;
            }
        }
    }

    [Serializable]
    public class ModeSessionCount
    {
        public string mode;
        public int count;
    }
}
