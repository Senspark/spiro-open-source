using System;
using System.Collections.Generic;
using Spiro.Shared;

/// <summary>
/// Single in-memory owner of the last successful find_friend result, shared by FindFriendScene
/// (PopupFindFriend, top-N slots) and FindFriendSeeAllScene (FindFriendSeeAll, full list) so an
/// edit made on one screen — a confirmed follow, a removed user — is what the other renders.
///
/// Every edit builds a new FindFriendResult / list; the previous objects are never mutated, so
/// anything still holding them (an in-flight render) is unaffected. Lives until Clear() or the
/// process ends — it is not invalidated on logout yet (see docs/community.md).
/// Pure C#, covered by FindFriendCacheTests.
/// </summary>
public static class FindFriendCache
{
    private static readonly IReadOnlyList<FindFriendUser> NoUsers = Array.Empty<FindFriendUser>();

    /// <summary>Last successful result, or null before the first fetch (or after Clear).</summary>
    public static FindFriendResult Result { get; private set; }

    public static bool HasResult => Result != null;

    /// <summary>Users of the cached result; empty (never null) when nothing is cached.</summary>
    public static IReadOnlyList<FindFriendUser> Users => Result?.Users ?? NoUsers;

    /// <summary>Replace the cache with a fresh server result (Users normalised to non-null).</summary>
    public static void Set(FindFriendResult result)
    {
        if (result == null)
        {
            Result = null;
            return;
        }
        Result = new FindFriendResult { Users = new List<FindFriendUser>(result.Users ?? new List<FindFriendUser>()) };
    }

    public static void Clear() => Result = null;

    /// <summary>
    /// Flip is_following for <paramref name="guestName"/>. Returns the new user object, or null
    /// when the user is not cached. The follower count is not tracked on FindFriendUser.
    /// </summary>
    public static FindFriendUser SetFollowing(string guestName, bool isFollowing)
    {
        if (Result == null || string.IsNullOrEmpty(guestName)) return null;

        FindFriendUser updated = null;
        var replaced = new List<FindFriendUser>(Result.Users.Count);
        foreach (var user in Result.Users)
        {
            if (user.GuestName != guestName)
            {
                replaced.Add(user);
                continue;
            }
            updated = CloneWithFollowing(user, isFollowing);
            replaced.Add(updated);
        }

        if (updated != null) Result = new FindFriendResult { Users = replaced };
        return updated;
    }

    /// <summary>Drop <paramref name="guestName"/> from the cached list. Returns false when not present.</summary>
    public static bool Remove(string guestName)
    {
        if (Result == null || string.IsNullOrEmpty(guestName)) return false;

        var remaining = new List<FindFriendUser>(Result.Users.Count);
        foreach (var user in Result.Users)
            if (user.GuestName != guestName) remaining.Add(user);

        if (remaining.Count == Result.Users.Count) return false;
        Result = new FindFriendResult { Users = remaining };
        return true;
    }

    /// <summary>New user object with the follow relationship flipped; the source is left untouched.</summary>
    public static FindFriendUser CloneWithFollowing(FindFriendUser src, bool isFollowing)
    {
        return new FindFriendUser
        {
            UserName      = src.UserName,
            GuestName     = src.GuestName,
            Avatar        = src.Avatar,
            MutualFriends = src.MutualFriends,
            IsFollowing   = isFollowing,
            IsFollowMe    = src.IsFollowMe,
        };
    }
}
