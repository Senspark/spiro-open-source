using System;
using System.Collections.Generic;
using System.Linq;

namespace Spiro.Shared
{
    /// <summary>
    /// Another user's achievements, mapped from the friend_profile "achievement" block into the same
    /// <see cref="PersonalBestData"/> / <see cref="RewardData"/> the achievement cells render. Always
    /// fresh objects — never shared with <see cref="AchievementManager"/>, so nothing shown here can
    /// leak into (or be claimed against) the current user's own data.
    /// <para>
    /// The server only sends type / maxCount / date (personal bests) and type / count / progress / date
    /// (rewards); every owner-only field is defaulted: count 0, isNew false, isClaimed false, league 0.
    /// When the block is missing or has no entries at all the user is shown as a fresh account (every
    /// default type, nothing unlocked); otherwise only the entries the server returned are shown.
    /// </para>
    /// <para>
    /// A reward's <c>progress</c> is re-derived from its <c>count</c> (highest tier the count has reached,
    /// see <see cref="ProgressFromCount"/>) instead of the owner's claimed progress: the cells / info popup
    /// cap the shown milestone at <c>conditions[progress]</c>, so an owner who hasn't claimed would
    /// otherwise always read as the first tier. The values are a snapshot of the friend_profile fetch.
    /// </para>
    /// </summary>
    public sealed class ViewedAchievements
    {
        public IReadOnlyList<PersonalBestData> PersonalBests { get; }
        public IReadOnlyList<RewardData>       Rewards       { get; }

        private ViewedAchievements(IReadOnlyList<PersonalBestData> personalBests, IReadOnlyList<RewardData> rewards)
        {
            PersonalBests = personalBests;
            Rewards       = rewards;
        }

        /// <param name="config">Supplies each reward's tier thresholds for the progress re-derivation;
        /// when null the server's progress is kept.</param>
        public static ViewedAchievements FromServer(ServerAchievementData data, AchievementConfig config = null)
        {
            if (!HasAnyEntries(data)) return CreateFreshAccount();

            return new ViewedAchievements(
                MapEntries(data.PersonalBests, ToPersonalBest),
                MapEntries(data.Rewards, (type, entry) => ToReward(type, entry, config)));
        }

        /// <summary>
        /// Index of the highest tier whose threshold <paramref name="count"/> has reached; 0 when it
        /// hasn't reached any (or there are no conditions). Null condition slots are skipped.
        /// </summary>
        public static int ProgressFromCount(int count, RewardDataConditionEntry[] conditions)
        {
            if (conditions == null) return 0;

            int progress = 0;
            for (int i = 0; i < conditions.Length; i++)
            {
                if (conditions[i] != null && count >= conditions[i].condition) progress = i;
            }
            return progress;
        }

        /// <summary>
        /// Display order for reward cells — same as <see cref="AchievementManager.GetRewardData"/> minus
        /// its isNew key (always false here): unlocked first, then by count descending. Stable.
        /// </summary>
        public static List<RewardData> OrderRewardsForDisplay(IEnumerable<RewardData> rewards, Func<RewardData, bool> isUnlocked) =>
            rewards
                .OrderByDescending(isUnlocked)
                .ThenByDescending(r => r.count)
                .ToList();

        /// <summary>Unlocked = count has reached the first tier's condition (mirrors AchievementManager.IsRewardUnlocked).</summary>
        public static bool IsRewardUnlocked(RewardData data, AchievementConfig config)
        {
            var conditions     = config != null ? config.GetReward(data.type)?.dataEntry?.conditions : null;
            var firstCondition = conditions != null && conditions.Length > 0 ? conditions[0] : null;
            return firstCondition == null || data.count >= firstCondition.condition;
        }

        private static bool HasAnyEntries(ServerAchievementData data) =>
            data != null &&
            ((data.PersonalBests != null && data.PersonalBests.Count > 0) ||
             (data.Rewards       != null && data.Rewards.Count       > 0));

        private static ViewedAchievements CreateFreshAccount() =>
            new ViewedAchievements(
                AchievementManager.DefaultPersonalBestTypes.Select(NewPersonalBest).ToList(),
                AchievementManager.DefaultRewardTypes.Select(NewReward).ToList());

        /// <summary>Unknown type strings and repeated types (first one wins) are dropped.</summary>
        private static List<T> MapEntries<T>(List<ServerAchievementEntry> entries, Func<AchievementType, ServerAchievementEntry, T> map)
        {
            var result = new List<T>();
            if (entries == null) return result;

            var seen = new HashSet<AchievementType>();
            foreach (var entry in entries)
            {
                if (entry == null || !Enum.TryParse<AchievementType>(entry.Type, out var type)) continue;
                if (!seen.Add(type)) continue;
                result.Add(map(type, entry));
            }
            return result;
        }

        private static PersonalBestData ToPersonalBest(AchievementType type, ServerAchievementEntry entry)
        {
            var pb = NewPersonalBest(type);
            pb.maxCount = Math.Max(0, entry.MaxCount);
            pb.date     = entry.Date ?? "";
            return pb;
        }

        private static RewardData ToReward(AchievementType type, ServerAchievementEntry entry, AchievementConfig config)
        {
            var rw = NewReward(type);
            rw.count = Math.Max(0, entry.Count);
            var conditions = config != null ? config.GetReward(type)?.dataEntry?.conditions : null;
            // A negative progress would index conditions[-1] in the cell / info popup.
            rw.progress = conditions != null ? ProgressFromCount(rw.count, conditions) : Math.Max(0, entry.Progress);
            rw.date     = entry.Date ?? "";
            return rw;
        }

        private static PersonalBestData NewPersonalBest(AchievementType type) =>
            new PersonalBestData { type = type, count = 0, maxCount = 0, date = "", isNew = false, league = 0 };

        private static RewardData NewReward(AchievementType type) =>
            new RewardData { type = type, count = 0, progress = 0, date = "", isNew = false, isClaimed = false };
    }
}
