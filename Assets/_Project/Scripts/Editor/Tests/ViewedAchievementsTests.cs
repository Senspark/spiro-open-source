using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Spiro.Shared;

namespace Spiro.Editor.Tests
{
    /// <summary>EditMode tests for ViewedAchievements (Window > General > Test Runner).</summary>
    public class ViewedAchievementsTests
    {
        private static ServerAchievementEntry Entry(string type, int count = 0, int progress = 0, int maxCount = 0, string date = "") =>
            new ServerAchievementEntry { Type = type, Count = count, Progress = progress, MaxCount = maxCount, Date = date };

        [Test]
        public void FromServer_MapsRewards_WithOwnerOnlyFieldsDefaulted()
        {
            // Arrange
            var data = new ServerAchievementData
            {
                Rewards = new List<ServerAchievementEntry>
                {
                    new ServerAchievementEntry { Type = "FocusChampion", Count = 42, Progress = 2, Date = "Sep 18, 2026", IsNew = true, IsClaimed = true },
                },
            };

            // Act
            var viewed = ViewedAchievements.FromServer(data);

            // Assert
            var reward = viewed.Rewards.Single();
            Assert.AreEqual(AchievementType.FocusChampion, reward.type);
            Assert.AreEqual(42, reward.count);
            Assert.AreEqual(2, reward.progress);
            Assert.AreEqual("Sep 18, 2026", reward.date);
            Assert.IsFalse(reward.isNew);
            Assert.IsFalse(reward.isClaimed);
        }

        [Test]
        public void FromServer_MapsPersonalBests_WithCountAndLeagueDefaulted()
        {
            // Arrange
            var data = new ServerAchievementData
            {
                PersonalBests = new List<ServerAchievementEntry> { Entry("StreakRecord", count: 9, maxCount: 30, date: "Aug 2, 2026") },
            };

            // Act
            var viewed = ViewedAchievements.FromServer(data);

            // Assert
            var pb = viewed.PersonalBests.Single();
            Assert.AreEqual(AchievementType.StreakRecord, pb.type);
            Assert.AreEqual(30, pb.maxCount);
            Assert.AreEqual("Aug 2, 2026", pb.date);
            Assert.AreEqual(0, pb.count);
            Assert.AreEqual(0, pb.league);
            Assert.IsFalse(pb.isNew);
        }

        [Test]
        public void FromServer_ShowsOnlyReturnedEntries_WhenBlockHasData()
        {
            // Arrange
            var data = new ServerAchievementData
            {
                Rewards = new List<ServerAchievementEntry> { Entry("FirstSplash", count: 1) },
            };

            // Act
            var viewed = ViewedAchievements.FromServer(data);

            // Assert
            Assert.AreEqual(1, viewed.Rewards.Count);
            Assert.AreEqual(0, viewed.PersonalBests.Count);
        }

        [Test]
        public void FromServer_DropsUnknownAndDuplicateTypes()
        {
            // Arrange
            var data = new ServerAchievementData
            {
                Rewards = new List<ServerAchievementEntry>
                {
                    Entry("NotARealType", count: 5),
                    Entry("FirstSplash", count: 1),
                    Entry("FirstSplash", count: 99),
                    null,
                },
            };

            // Act
            var viewed = ViewedAchievements.FromServer(data);

            // Assert
            var reward = viewed.Rewards.Single();
            Assert.AreEqual(AchievementType.FirstSplash, reward.type);
            Assert.AreEqual(1, reward.count);
        }

        [Test]
        public void FromServer_ClampsNegativeValuesToZero()
        {
            // Arrange
            var data = new ServerAchievementData
            {
                Rewards       = new List<ServerAchievementEntry> { Entry("FirstSplash", count: -3, progress: -1) },
                PersonalBests = new List<ServerAchievementEntry> { Entry("StreakRecord", maxCount: -7) },
            };

            // Act
            var viewed = ViewedAchievements.FromServer(data);

            // Assert
            Assert.AreEqual(0, viewed.Rewards[0].count);
            Assert.AreEqual(0, viewed.Rewards[0].progress);
            Assert.AreEqual(0, viewed.PersonalBests[0].maxCount);
        }

        [Test]
        public void FromServer_ReturnsFreshAccountDefaults_WhenBlockIsNull()
        {
            // Act
            var viewed = ViewedAchievements.FromServer(null);

            // Assert
            CollectionAssert.AreEqual(AchievementManager.DefaultRewardTypes, viewed.Rewards.Select(r => r.type));
            CollectionAssert.AreEqual(AchievementManager.DefaultPersonalBestTypes, viewed.PersonalBests.Select(p => p.type));
            Assert.IsTrue(viewed.Rewards.All(r => r.count == 0 && !r.isNew && !r.isClaimed));
            Assert.IsTrue(viewed.PersonalBests.All(p => p.maxCount == 0));
        }

        [Test]
        public void FromServer_ReturnsFreshAccountDefaults_WhenBothListsAreEmpty()
        {
            // Arrange
            var data = new ServerAchievementData
            {
                PersonalBests = new List<ServerAchievementEntry>(),
                Rewards       = new List<ServerAchievementEntry>(),
            };

            // Act
            var viewed = ViewedAchievements.FromServer(data);

            // Assert
            Assert.AreEqual(AchievementManager.DefaultRewardTypes.Count, viewed.Rewards.Count);
        }

        private static RewardDataConditionEntry[] Conditions(params int[] thresholds) =>
            thresholds.Select(t => new RewardDataConditionEntry { condition = t }).ToArray();

        [TestCase(0,   0)]
        [TestCase(1,   0)]
        [TestCase(2,   0)]
        [TestCase(3,   1)]
        [TestCase(7,   2)]
        [TestCase(50,  4)]
        [TestCase(999, 5)]
        public void ProgressFromCount_ReturnsHighestTierReachedByCount(int count, int expected)
        {
            // Arrange
            var conditions = Conditions(1, 3, 5, 10, 50, 100);

            // Act
            var progress = ViewedAchievements.ProgressFromCount(count, conditions);

            // Assert
            Assert.AreEqual(expected, progress);
        }

        [Test]
        public void ProgressFromCount_ReturnsZero_WhenConditionsMissing()
        {
            Assert.AreEqual(0, ViewedAchievements.ProgressFromCount(42, null));
            Assert.AreEqual(0, ViewedAchievements.ProgressFromCount(42, new RewardDataConditionEntry[0]));
        }

        [Test]
        public void ProgressFromCount_SkipsNullConditions()
        {
            // Arrange
            var conditions = new[] { new RewardDataConditionEntry { condition = 1 }, null, new RewardDataConditionEntry { condition = 5 } };

            // Act
            var progress = ViewedAchievements.ProgressFromCount(6, conditions);

            // Assert
            Assert.AreEqual(2, progress);
        }

        [Test]
        public void OrderRewardsForDisplay_PutsUnlockedFirst_ThenCountDescending()
        {
            // Arrange
            var lockedHigh   = new RewardData { type = AchievementType.RelaxGuru,     count = 50 };
            var unlockedLow  = new RewardData { type = AchievementType.FirstSplash,   count = 1 };
            var unlockedHigh = new RewardData { type = AchievementType.FocusChampion, count = 42 };
            var locked       = new HashSet<AchievementType> { AchievementType.RelaxGuru };

            // Act
            var ordered = ViewedAchievements.OrderRewardsForDisplay(
                new[] { lockedHigh, unlockedLow, unlockedHigh }, r => !locked.Contains(r.type));

            // Assert
            CollectionAssert.AreEqual(new[] { unlockedHigh, unlockedLow, lockedHigh }, ordered);
        }
    }
}
