using System.Collections.Generic;
using NUnit.Framework;
using Spiro.Shared;

namespace Spiro.Editor.Tests
{
    /// <summary>EditMode tests for PopupFindFriend.PickNextSuggestion — the slot refill after delete / follow.</summary>
    public class PopupFindFriendTests
    {
        private static FindFriendUser User(string guestName, bool isFollowing = false) =>
            new FindFriendUser { GuestName = guestName, UserName = guestName.ToUpperInvariant(), IsFollowing = isFollowing };

        [Test]
        public void PickNext_ReturnsFirstUserNotExcluded_InServerOrder()
        {
            var users = new List<FindFriendUser> { User("a"), User("b"), User("c"), User("d") };

            var next = PopupFindFriend.PickNextSuggestion(users, new HashSet<string> { "a", "b" });

            Assert.AreEqual("c", next.GuestName);
        }

        [Test]
        public void PickNext_SkipsFollowedUsers()
        {
            var users = new List<FindFriendUser> { User("a"), User("b", isFollowing: true), User("c") };

            var next = PopupFindFriend.PickNextSuggestion(users, new HashSet<string> { "a" });

            Assert.AreEqual("c", next.GuestName);
        }

        [Test]
        public void PickNext_ReturnsNull_WhenEveryUserIsExcludedOrFollowed()
        {
            var users = new List<FindFriendUser> { User("a"), User("b", isFollowing: true) };

            var next = PopupFindFriend.PickNextSuggestion(users, new HashSet<string> { "a" });

            Assert.IsNull(next);
        }

        [Test]
        public void PickNext_ReturnsNull_ForNullOrEmptyList()
        {
            Assert.IsNull(PopupFindFriend.PickNextSuggestion(null, new HashSet<string>()));
            Assert.IsNull(PopupFindFriend.PickNextSuggestion(new List<FindFriendUser>(), new HashSet<string>()));
        }

        [Test]
        public void PickNext_WithNoExclusions_ReturnsFirstUnfollowedUser()
        {
            var users = new List<FindFriendUser> { User("a", isFollowing: true), User("b") };

            var next = PopupFindFriend.PickNextSuggestion(users, null);

            Assert.AreEqual("b", next.GuestName);
        }
    }
}
