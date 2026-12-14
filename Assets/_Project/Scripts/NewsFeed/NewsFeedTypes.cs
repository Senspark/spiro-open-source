using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Spiro.Localization;

namespace Spiro.NewsFeed
{
    /// <summary>
    /// Các loại tin tức trên News Feed được định nghĩa theo bảng Data_new_feed và quy ước server.
    /// </summary>
    public enum NewsFeedType
    {
        /// <summary>ID 1: [x] completed [y] [mode] sessions!</summary>
        Milestone1 = 1,

        /// <summary>ID 2: Completed a total of [y] quality sessions!</summary>
        Milestone2 = 2,

        /// <summary>ID 3: [x] completed [Achievement name]!</summary>
        Achievement = 3,

        /// <summary>ID 4: [x] has reached a [y]-day streak!</summary>
        Streak = 4,

        /// <summary>ID 5: [x] started following you! (Server type: NewFollower)</summary>
        Follow = 5,

        /// <summary>ID 6: [x] got a [rarity] [Fish/Fish Tank/Decor]!</summary>
        ShareItem = 6,
        InventoryShare = 6,

        /// <summary>ID 7: [x] finished #[y] in the [League] of the Star Core Leaderboard this Season!</summary>
        Ranking1 = 7,

        /// <summary>ID 8: [x] reached #[y] in the [League] of the [Leaderboard]!</summary>
        Ranking2 = 8,

        /// <summary>ID 9: [x] earned [y] Star Cores!</summary>
        Milestone3 = 9,

        /// <summary>ID 10: [x] earned [y] Zen Points!</summary>
        Milestone4 = 10,
    }

    /// <summary>
    /// Tiện ích chuyển đổi chuỗi type giữa server và enum NewsFeedType.
    /// </summary>
    public static class NewsFeedTypeHelper
    {
        public const string TypeNewFollower = "NewFollower";
        public const string TypeMilestoneSessions = "MilestoneSessions";
        public const string TypeMilestoneQuality = "MilestoneQuality";
        public const string TypeAchievement = "Achievement";
        public const string TypeStreak = "StreakReached";
        public const string TypeShareItem = "ShareItem";
        public const string TypeRankingSeasonEnd = "RankingSeasonEnd";
        public const string TypeRankingInSeason = "RankingInSeason";
        public const string TypeMilestoneStarCore = "MilestoneStarCore";
        public const string TypeMilestoneZenPoint = "MilestoneZenPoint";

        public static string ToServerTypeString(this NewsFeedType type)
        {
            return type switch
            {
                NewsFeedType.Milestone1 => TypeMilestoneSessions,
                NewsFeedType.Milestone2 => TypeMilestoneQuality,
                NewsFeedType.Achievement => TypeAchievement,
                NewsFeedType.Streak => TypeStreak,
                NewsFeedType.Follow => TypeNewFollower,
                NewsFeedType.ShareItem => TypeShareItem,
                NewsFeedType.Ranking1 => TypeRankingSeasonEnd,
                NewsFeedType.Ranking2 => TypeRankingInSeason,
                NewsFeedType.Milestone3 => TypeMilestoneStarCore,
                NewsFeedType.Milestone4 => TypeMilestoneZenPoint,
                _ => type.ToString()
            };
        }

        public static NewsFeedType FromServerTypeString(string typeStr)
        {
            if (string.IsNullOrEmpty(typeStr)) return NewsFeedType.Milestone1;

            if (typeStr.Equals(TypeNewFollower, StringComparison.OrdinalIgnoreCase) ||
                typeStr.Equals("Follow", StringComparison.OrdinalIgnoreCase))
                return NewsFeedType.Follow;

            if (typeStr.Equals(TypeStreak, StringComparison.OrdinalIgnoreCase) ||
                typeStr.Equals("Streak", StringComparison.OrdinalIgnoreCase))
                return NewsFeedType.Streak;

            if (typeStr.Equals(TypeMilestoneSessions, StringComparison.OrdinalIgnoreCase))
                return NewsFeedType.Milestone1;

            if (typeStr.Equals(TypeMilestoneQuality, StringComparison.OrdinalIgnoreCase))
                return NewsFeedType.Milestone2;

            if (typeStr.Equals(TypeAchievement, StringComparison.OrdinalIgnoreCase))
                return NewsFeedType.Achievement;

            if (typeStr.Equals(TypeShareItem, StringComparison.OrdinalIgnoreCase) ||
                typeStr.Equals("InventoryShare", StringComparison.OrdinalIgnoreCase))
                return NewsFeedType.ShareItem;

            if (typeStr.Equals(TypeRankingSeasonEnd, StringComparison.OrdinalIgnoreCase))
                return NewsFeedType.Ranking1;

            if (typeStr.Equals(TypeRankingInSeason, StringComparison.OrdinalIgnoreCase))
                return NewsFeedType.Ranking2;

            if (typeStr.Equals(TypeMilestoneStarCore, StringComparison.OrdinalIgnoreCase))
                return NewsFeedType.Milestone3;

            if (typeStr.Equals(TypeMilestoneZenPoint, StringComparison.OrdinalIgnoreCase))
                return NewsFeedType.Milestone4;

            if (Enum.TryParse<NewsFeedType>(typeStr, true, out var parsed))
                return parsed;

            return NewsFeedType.Milestone1;
        }

        public static DateTime ParseUtcDateTime(string isoUtcString)
        {
            if (string.IsNullOrEmpty(isoUtcString)) return DateTime.UtcNow;

            // Numeric unix timestamp check
            if (long.TryParse(isoUtcString, out var unixTimestamp) && unixTimestamp > 0)
            {
                try
                {
                    return unixTimestamp > 100000000000L
                        ? DateTimeOffset.FromUnixTimeMilliseconds(unixTimestamp).UtcDateTime
                        : DateTimeOffset.FromUnixTimeSeconds(unixTimestamp).UtcDateTime;
                }
                catch { }
            }

            // Try InvariantCulture (covers standard ISO-8601 as well as Newtonsoft MM/dd/yyyy format)
            if (DateTime.TryParse(isoUtcString, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
            {
                return dt;
            }

            // Fallback to CurrentCulture in case device-specific string was used
            if (DateTime.TryParse(isoUtcString, CultureInfo.CurrentCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt))
            {
                return dt;
            }

            return DateTime.UtcNow;
        }

        public static string FormatRelativeTime(string isoUtcString)
        {
            if (string.IsNullOrEmpty(isoUtcString)) return LocalizationService.Format("newsfeed_time_now", TextCaseOption.UpperFirst);

            var dt = ParseUtcDateTime(isoUtcString);
            var diff = DateTime.UtcNow - dt;
            if (diff.TotalSeconds < 60) return LocalizationService.Format("newsfeed_time_now", TextCaseOption.UpperFirst);
            if (diff.TotalMinutes < 60) return LocalizationService.Format("newsfeed_time_minutes", (int)diff.TotalMinutes);
            if (diff.TotalHours < 24) return LocalizationService.Format("newsfeed_time_hours", (int)diff.TotalHours);
            int days = (int)diff.TotalDays;
            return days <= 1
                ? LocalizationService.Format("newsfeed_time_day")
                : LocalizationService.Format("newsfeed_time_days", days);
        }
    }

    /// <summary>
    /// Thông tin người dùng xuất hiện trong bài viết, like hoặc comment trên News Feed.
    /// Định danh server-side xuyên suốt là guestName (mirrors docs/community.md).
    /// </summary>
    [Serializable]
    public class FeedUserDto
    {
        [JsonProperty("guest_name")]
        public string guestName { get; set; }

        [JsonProperty("user_name")]
        public string userName { get; set; }

        /// <summary>
        /// Chuỗi avatar server format: "body-glasses-beard-emotion-hair-hat-..."
        /// Parse bằng UserAvatarData.ParseFromServer(avatar).
        /// </summary>
        [JsonProperty("avatar")]
        public string avatar { get; set; }

        [JsonProperty("is_online")]
        public bool isOnline { get; set; }

        [JsonProperty("is_following")]
        public bool isFollowing { get; set; }

        [JsonProperty("is_follow_me")]
        public bool isFollowMe { get; set; }

        /// <summary>
        /// Bạn bè được định nghĩa là cả 2 bên đã follow lẫn nhau (mutual follow).
        /// </summary>
        [JsonIgnore]
        public bool isFriend => isFollowing && isFollowMe;

        [JsonIgnore]
        public string id => guestName;

        public FeedUserDto() { }

        public FeedUserDto(string guestName, string userName, string avatar, bool isOnline = false, bool isFollowing = false, bool isFollowMe = false)
        {
            this.guestName = guestName;
            this.userName = userName;
            this.avatar = avatar;
            this.isOnline = isOnline;
            this.isFollowing = isFollowing;
            this.isFollowMe = isFollowMe;
        }
    }

    /// <summary>
    /// DTO bình luận trên bài viết.
    /// </summary>
    [Serializable]
    public class CommentDto
    {
        [JsonProperty("comment_id")]
        public long commentId { get; set; }

        [JsonIgnore]
        public string id
        {
            get => commentId.ToString();
            set
            {
                if (long.TryParse(value, out var parsed))
                    commentId = parsed;
            }
        }

        [JsonProperty("feed_id")]
        public string feedId { get; set; }

        [JsonProperty("author")]
        public FeedUserDto author { get; set; }

        [JsonProperty("content")]
        public string content { get; set; }

        [JsonProperty("created_at")]
        public string createdAtIso { get; set; }

        [JsonProperty("is_mine")]
        public bool isMine { get; set; }

        [JsonIgnore]
        public DateTime createdAt => NewsFeedTypeHelper.ParseUtcDateTime(createdAtIso);

        public CommentDto() { }

        public CommentDto(long commentId, FeedUserDto author, string content, string createdAtIso, bool isMine = false)
        {
            this.commentId = commentId;
            this.author = author;
            this.content = content;
            this.createdAtIso = createdAtIso;
            this.isMine = isMine;
        }

        public CommentDto(string commentIdStr, FeedUserDto author, string content, DateTime createdAt)
        {
            if (long.TryParse(commentIdStr, out var cid))
                this.commentId = cid;
            this.author = author;
            this.content = content;
            this.createdAtIso = createdAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        }

        /// <summary>
        /// Helper tính toán text thời gian tương đối (vd: "now", "5m", "2h", "3 days").
        /// </summary>
        [JsonIgnore]
        public string RelativeTimeString => NewsFeedTypeHelper.FormatRelativeTime(createdAtIso);
    }

    /// <summary>
    /// DTO một bài viết (Post / Feed Item) trên bảng tin Community.
    /// Khớp 100% với đặc tả Object Post trong community_api_post_system.md.
    /// </summary>
    [Serializable]
    public class FeedItemDto
    {
        [JsonProperty("post_id")]
        public long postId { get; set; }

        [JsonIgnore]
        public string feedId
        {
            get => postId.ToString();
            set
            {
                if (long.TryParse(value, out var parsed))
                    postId = parsed;
            }
        }

        [JsonIgnore]
        public string id => feedId;

        [JsonProperty("type")]
        public string typeString { get; set; }

        [JsonIgnore]
        public NewsFeedType type
        {
            get => NewsFeedTypeHelper.FromServerTypeString(typeString);
            set => typeString = value.ToServerTypeString();
        }

        [JsonProperty("author")]
        public FeedUserDto author { get; set; }

        /// <summary>
        /// Chuỗi text do client gửi lên khi publish (tối đa 4096 byte UTF-8).
        /// </summary>
        [JsonProperty("data")]
        public string data { get; set; } = string.Empty;

        [JsonProperty("created_at")]
        public string createdAtIso { get; set; }

        [JsonIgnore]
        public DateTime createdAt => NewsFeedTypeHelper.ParseUtcDateTime(createdAtIso);

        [JsonIgnore]
        public string RelativeTimeString => NewsFeedTypeHelper.FormatRelativeTime(createdAtIso);

        // ── Tương tác Like ────────────────────────────────────────────────────────
        [JsonProperty("is_liked")]
        public bool isLiked { get; set; }

        [JsonIgnore]
        public bool isLikedByMe
        {
            get => isLiked;
            set => isLiked = value;
        }

        [JsonProperty("like_count")]
        public int likeCount { get; set; }

        /// <summary>
        /// Danh sách tối đa 3 người like đầu tiên (like sớm nhất lên trước).
        /// </summary>
        [JsonProperty("first_likers")]
        public List<FeedUserDto> firstLikers { get; set; } = new List<FeedUserDto>();

        [JsonIgnore]
        public List<FeedUserDto> topLikedUsers
        {
            get => firstLikers;
            set => firstLikers = value;
        }

        // ── Tương tác Comment ─────────────────────────────────────────────────────
        [JsonProperty("comment_count")]
        public int commentCount { get; set; }

        /// <summary>
        /// Danh sách tối đa 3 người comment đầu tiên.
        /// </summary>
        [JsonProperty("first_commenters")]
        public List<FeedUserDto> firstCommenters { get; set; } = new List<FeedUserDto>();

        /// <summary>
        /// Bình luận đầu tiên (cũ nhất) để hiển thị preview bên ngoài feed.
        /// </summary>
        [JsonProperty("first_comment")]
        public CommentDto firstComment { get; set; }

        /// <summary>
        /// Danh sách đầy đủ các bình luận khi mở popup comment.
        /// </summary>
        [JsonIgnore]
        public List<CommentDto> comments { get; set; } = new List<CommentDto>();

        // ── Trạng thái quan hệ & bảo mật ─────────────────────────────────────────
        [JsonProperty("is_mine")]
        public bool isMine { get; set; }

        [JsonProperty("is_following")]
        public bool isFollowing { get; set; }

        [JsonProperty("is_follow_me")]
        public bool isFollowMe { get; set; }

        /// <summary>
        /// Post riêng tư do server tự tạo cho riêng user (vd: NewFollower).
        /// </summary>
        [JsonProperty("is_private")]
        public bool isPrivate { get; set; }

        /// <summary>
        /// Có quyền comment vào post hay không: !is_private && (is_mine || (is_following && is_follow_me)).
        /// </summary>
        [JsonProperty("can_comment")]
        public bool canComment { get; set; }

        /// <summary>
        /// Tham số động lưu trong data (dạng JSON hoặc key-value).
        /// </summary>
        [JsonIgnore]
        private Dictionary<string, string> _placeholders;

        [JsonIgnore]
        public Dictionary<string, string> placeholders
        {
            get
            {
                if (_placeholders == null)
                {
                    _placeholders = new Dictionary<string, string>();
                    if (!string.IsNullOrEmpty(data) && data.StartsWith("{") && data.EndsWith("}"))
                    {
                        try
                        {
                            var dict = JsonConvert.DeserializeObject<Dictionary<string, string>>(data);
                            if (dict != null) _placeholders = dict;
                        }
                        catch { }
                    }
                }
                return _placeholders;
            }
            set
            {
                _placeholders = value;
                if (_placeholders != null && _placeholders.Count > 0)
                {
                    data = JsonConvert.SerializeObject(_placeholders);
                }
            }
        }

        public string GetPlaceholder(string key, string fallback = "")
        {
            if (placeholders != null && placeholders.TryGetValue(key, out var val))
                return val;
            return fallback;
        }

        public void SetPlaceholder(string key, string value)
        {
            if (placeholders == null) _placeholders = new Dictionary<string, string>();
            _placeholders[key] = value;
            data = JsonConvert.SerializeObject(_placeholders);
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  API REQUEST & RESPONSE MODELS (POST /api/community/post/...)
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Request POST /api/community/post/publish
    /// </summary>
    public class CommunityPostPublishRequest
    {
        [JsonProperty("type")]
        public string type { get; set; }

        [JsonProperty("data")]
        public string data { get; set; } = string.Empty;
    }

    public class CommunityPostPublishResponseData
    {
        [JsonProperty("post")]
        public FeedItemDto post { get; set; }
    }

    /// <summary>
    /// Request POST /api/community/post/feed
    /// </summary>
    public class CommunityPostFeedRequest
    {
        [JsonProperty("cursor")]
        public string cursor { get; set; }
    }

    public class CommunityPostFeedResponseData
    {
        [JsonProperty("posts")]
        public List<FeedItemDto> posts { get; set; } = new List<FeedItemDto>();

        [JsonProperty("has_more")]
        public bool hasMore { get; set; }

        [JsonProperty("next_cursor")]
        public string nextCursor { get; set; }
    }

    /// <summary>
    /// Request POST /api/community/post/like
    /// </summary>
    public class CommunityPostLikeRequest
    {
        [JsonProperty("post_id")]
        public long postId { get; set; }

        [JsonProperty("is_like")]
        public bool isLike { get; set; }
    }

    public class CommunityPostLikeResponseData
    {
        [JsonProperty("post_id")]
        public long postId { get; set; }

        [JsonProperty("is_liked")]
        public bool isLiked { get; set; }

        [JsonProperty("like_count")]
        public int likeCount { get; set; }
    }

    /// <summary>
    /// Request POST /api/community/post/comment
    /// </summary>
    public class CommunityPostCommentRequest
    {
        [JsonProperty("post_id")]
        public long postId { get; set; }

        [JsonProperty("content")]
        public string content { get; set; }
    }

    public class CommunityPostCommentResponseData
    {
        [JsonProperty("post_id")]
        public long postId { get; set; }

        [JsonProperty("comment")]
        public CommentDto comment { get; set; }

        [JsonProperty("comment_count")]
        public int commentCount { get; set; }
    }

    /// <summary>
    /// Request POST /api/community/post/comments
    /// </summary>
    public class CommunityPostCommentsRequest
    {
        [JsonProperty("post_id")]
        public long postId { get; set; }

        [JsonProperty("cursor")]
        public string cursor { get; set; }
    }

    public class CommunityPostCommentsResponseData
    {
        [JsonProperty("post_id")]
        public long postId { get; set; }

        [JsonProperty("comments")]
        public List<CommentDto> comments { get; set; } = new List<CommentDto>();

        [JsonProperty("has_more")]
        public bool hasMore { get; set; }

        [JsonProperty("next_cursor")]
        public string nextCursor { get; set; }
    }
}
