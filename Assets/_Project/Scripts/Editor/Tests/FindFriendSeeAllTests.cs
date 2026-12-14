using System.Collections.Generic;
using NUnit.Framework;
using Spiro.Shared;

namespace Spiro.Editor.Tests
{
    /// <summary>EditMode tests for FindFriendSeeAll.ExcludeGuestNames — the local Remove filter.</summary>
    public class FindFriendSeeAllTests
    {
        private static FindFriendUser User(string guestName) =>
            new FindFriendUser { GuestName = guestName, UserName = guestName?.ToUpperInvariant() };

        [Test]
        public void Exclude_DropsListedUsers_KeepsServerOrder()
        {
            var users = new List<FindFriendUser> { User("a"), User("b"), User("c"), User("d") };

            var result = FindFriendSeeAll.ExcludeGuestNames(users, new HashSet<string> { "b", "d" });

            CollectionAssert.AreEqual(new[] { "a", "c" }, GuestNames(result));
        }

        [Test]
        public void Exclude_DoesNotModifyTheSourceList()
        {
            var users = new List<FindFriendUser> { User("a"), User("b") };

            FindFriendSeeAll.ExcludeGuestNames(users, new HashSet<string> { "a" });

            Assert.AreEqual(2, users.Count);
        }

        [Test]
        public void Exclude_WithNoExclusions_ReturnsEveryUser()
        {
            var users = new List<FindFriendUser> { User("a"), User("b") };

            CollectionAssert.AreEqual(new[] { "a", "b" }, GuestNames(FindFriendSeeAll.ExcludeGuestNames(users, null)));
            CollectionAssert.AreEqual(new[] { "a", "b" }, GuestNames(FindFriendSeeAll.ExcludeGuestNames(users, new HashSet<string>())));
        }

        [Test]
        public void Exclude_NullUsers_ReturnsEmptyList()
        {
            var result = FindFriendSeeAll.ExcludeGuestNames(null, new HashSet<string> { "a" });

            Assert.IsNotNull(result);
            Assert.AreEqual(0, result.Count);
        }

        [Test]
        public void Exclude_KeepsUsersWithoutGuestName()
        {
            var users = new List<FindFriendUser> { User(null), User("a") };

            var result = FindFriendSeeAll.ExcludeGuestNames(users, new HashSet<string> { "a" });

            Assert.AreEqual(1, result.Count);
            Assert.IsNull(result[0].GuestName);
        }

        private static List<string> GuestNames(IReadOnlyList<FindFriendUser> users)
        {
            var names = new List<string>(users.Count);
            foreach (var user in users) names.Add(user.GuestName);
            return names;
        }
    }
}
