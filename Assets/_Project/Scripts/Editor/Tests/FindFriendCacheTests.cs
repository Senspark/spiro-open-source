using System.Collections.Generic;
using NUnit.Framework;
using Spiro.Shared;

namespace Spiro.Editor.Tests
{
    /// <summary>EditMode tests for the shared find_friend cache (Window > General > Test Runner).</summary>
    public class FindFriendCacheTests
    {
        private static FindFriendUser User(string guestName, bool isFollowing = false) =>
            new FindFriendUser { GuestName = guestName, UserName = guestName.ToUpperInvariant(), IsFollowing = isFollowing, MutualFriends = 2 };

        private static FindFriendResult ResultOf(params FindFriendUser[] users) =>
            new FindFriendResult { Users = new List<FindFriendUser>(users) };

        [SetUp]
        public void SetUp() => FindFriendCache.Clear();

        [TearDown]
        public void TearDown() => FindFriendCache.Clear();

        [Test]
        public void Users_IsEmptyNotNull_WhenNothingCached()
        {
            Assert.IsFalse(FindFriendCache.HasResult);
            Assert.IsNotNull(FindFriendCache.Users);
            Assert.AreEqual(0, FindFriendCache.Users.Count);
        }

        [Test]
        public void Set_CopiesTheList_SoLaterEditsDoNotTouchTheSource()
        {
            // Arrange
            var source = ResultOf(User("a"), User("b"));

            // Act
            FindFriendCache.Set(source);
            FindFriendCache.Remove("a");

            // Assert
            Assert.AreEqual(2, source.Users.Count);
            Assert.AreEqual(1, FindFriendCache.Users.Count);
        }

        [Test]
        public void Set_WithNullUsers_NormalisesToEmptyList()
        {
            FindFriendCache.Set(new FindFriendResult { Users = null });

            Assert.IsTrue(FindFriendCache.HasResult);
            Assert.AreEqual(0, FindFriendCache.Users.Count);
        }

        [Test]
        public void SetFollowing_ReplacesOnlyThatUser_AndReturnsTheNewObject()
        {
            // Arrange
            var original = User("b");
            FindFriendCache.Set(ResultOf(User("a"), original, User("c")));

            // Act
            var updated = FindFriendCache.SetFollowing("b", true);

            // Assert
            Assert.IsNotNull(updated);
            Assert.IsTrue(updated.IsFollowing);
            Assert.AreEqual("B", updated.UserName);
            Assert.IsFalse(original.IsFollowing, "source object must not be mutated");
            Assert.AreEqual(new[] { "a", "b", "c" }, GuestNames());
            Assert.IsTrue(FindFriendCache.Users[1].IsFollowing);
            Assert.IsFalse(FindFriendCache.Users[0].IsFollowing);
        }

        [Test]
        public void SetFollowing_UnknownUser_ReturnsNullAndLeavesCacheUntouched()
        {
            var before = ResultOf(User("a"));
            FindFriendCache.Set(before);
            var cached = FindFriendCache.Result;

            var updated = FindFriendCache.SetFollowing("zzz", true);

            Assert.IsNull(updated);
            Assert.AreSame(cached, FindFriendCache.Result);
        }

        [Test]
        public void Remove_DropsTheUser_KeepsOrder_ReturnsTrue()
        {
            FindFriendCache.Set(ResultOf(User("a"), User("b"), User("c")));

            var removed = FindFriendCache.Remove("b");

            Assert.IsTrue(removed);
            Assert.AreEqual(new[] { "a", "c" }, GuestNames());
        }

        [Test]
        public void Remove_UnknownUser_ReturnsFalse()
        {
            FindFriendCache.Set(ResultOf(User("a")));

            Assert.IsFalse(FindFriendCache.Remove("zzz"));
            Assert.AreEqual(1, FindFriendCache.Users.Count);
        }

        [Test]
        public void Clear_DropsTheResult()
        {
            FindFriendCache.Set(ResultOf(User("a")));

            FindFriendCache.Clear();

            Assert.IsFalse(FindFriendCache.HasResult);
            Assert.IsNull(FindFriendCache.SetFollowing("a", true));
            Assert.IsFalse(FindFriendCache.Remove("a"));
        }

        private static string[] GuestNames()
        {
            var names = new List<string>();
            foreach (var user in FindFriendCache.Users) names.Add(user.GuestName);
            return names.ToArray();
        }
    }
}
