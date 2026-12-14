using System;
using System.Collections.Generic;

namespace Spiro.Shared
{
    /// <summary>
    /// Persisted state for the palate/premium feeding "well fed" size buff, keyed by fish id, so the
    /// buff (and its independent 5-minute cooldowns) survives leaving/re-entering FeedingScene — and
    /// even an app restart. Each entry is a list of absolute expiry times (Unix epoch milliseconds,
    /// UTC), so on return the buff is recomputed from real elapsed time. See docs/feeding_scene.md.
    /// </summary>
    [Serializable]
    public class FishFeedingBuffSaveData : SaveData
    {
        public override string FileName => "fish_feeding_buff.sav";

        /// <summary>fishId → up to 3 absolute stack expiry times (Unix ms, UTC).</summary>
        public Dictionary<int, List<long>> expiriesByFishId = new();
    }
}
