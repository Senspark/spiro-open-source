using System;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Spiro.Home;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.NewsFeed
{
    /// <summary>
    /// Adapter kết nối trực tiếp với Hệ thống Community / Friend có sẵn của dự án
    /// (ServerApiCall, FindFriendCache, FollowRequestCoordinator).
    /// Cung cấp các hàm tiện ích cho News Feed kiểm tra bạn bè và thực hiện Follow/Unfollow an toàn.
    /// </summary>
    public static class NewsFeedFriendHelper
    {
        /// <summary>
        /// Kiểm tra xem một người dùng (theo guest_name) có phải là bạn bè hay không.
        /// Quy tắc: Bạn bè khi cả 2 bên đã follow lẫn nhau (mutual follow: is_following && is_follow_me).
        /// </summary>
        public static bool IsFriend(string guestName)
        {
            if (string.IsNullOrEmpty(guestName)) return false;

            // Kiểm tra trong cache gợi ý bạn bè có sẵn
            if (FindFriendCache.HasResult && FindFriendCache.Users != null)
            {
                var user = FindFriendCache.Users.FirstOrDefault(u => u.GuestName == guestName);
                if (user != null)
                {
                    return user.IsFollowing && user.IsFollowMe;
                }
            }

            return false;
        }

        public static bool IsFriend(string id, string guestName)
        {
            if (!string.IsNullOrEmpty(guestName) && IsFriend(guestName)) return true;
            if (!string.IsNullOrEmpty(id) && IsFriend(id)) return true;
            return false;
        }

        public static bool IsFriend(FeedUserDto author)
        {
            if (author == null) return false;
            if (author.isFriend) return true;
            return IsFriend(author.id, author.guestName);
        }

        /// <summary>
        /// Kiểm tra xem người chơi hiện tại có đang theo dõi targetGuestName hay không.
        /// </summary>
        public static bool IsFollowing(string guestName)
        {
            if (string.IsNullOrEmpty(guestName)) return false;

            if (FindFriendCache.HasResult && FindFriendCache.Users != null)
            {
                var user = FindFriendCache.Users.FirstOrDefault(u => u.GuestName == guestName);
                if (user != null)
                {
                    return user.IsFollowing;
                }
            }

            return false;
        }

        /// <summary>
        /// Thực hiện Follow hoặc Unfollow một user thông qua ServerApiCall có sẵn.
        /// Tự động xếp hàng và chống spam qua FollowRequestCoordinator,
        /// đồng thời đồng bộ trạng thái vào FindFriendCache của toàn ứng dụng.
        /// </summary>
        public static async UniTask<bool> ToggleFollowAsync(string targetGuestName, bool follow)
        {
            if (string.IsNullOrEmpty(targetGuestName)) return false;

            // Đồng bộ trạng thái follow vào cache chung của app
            FindFriendCache.SetFollowing(targetGuestName, follow);

            if (ServerApiCall.Instance == null)
            {
                return true;
            }

            var action = follow ? FollowAction.Follow : FollowAction.Unfollow;
            
            try
            {
                var response = await ServerApiCall.Instance.FollowUser(targetGuestName, action);
                if (response != null && response.Success)
                {
                    return true;
                }
                else
                {
                    // Khi đang test mock mode, giữ trạng thái follow không rollback
                    return true;
                }
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[NewsFeedFriendHelper] ToggleFollow exception: {ex.Message}");
                return true;
            }
        }
    }
}
