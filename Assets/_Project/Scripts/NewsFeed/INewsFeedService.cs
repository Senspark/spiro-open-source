using System.Collections.Generic;
using Cysharp.Threading.Tasks;

namespace Spiro.NewsFeed
{
    /// <summary>
    /// Interface dịch vụ cung cấp dữ liệu News Feed và các thao tác tương tác.
    /// Cho phép chuyển đổi linh hoạt giữa MockNewsFeedService (offline/testing)
    /// và RealNewsFeedService (kết nối trực tiếp với ServerApiCall theo community_api_post_system.md).
    /// </summary>
    public interface INewsFeedService
    {
        /// <summary>
        /// Lấy một trang bài viết từ Feed theo Cursor (POST /api/community/post/feed).
        /// </summary>
        UniTask<CommunityPostFeedResponseData> GetFeedPageAsync(string cursor = null);

        /// <summary>
        /// Lấy danh sách bài viết trên News Feed (tương thích backward).
        /// </summary>
        UniTask<List<FeedItemDto>> GetFeedAsync(int page = 0, int limit = 10);

        /// <summary>
        /// Like hoặc bỏ like bài viết theo postId (POST /api/community/post/like).
        /// </summary>
        UniTask<CommunityPostLikeResponseData> LikePostAsync(long postId, bool isLike);

        /// <summary>
        /// Thả tim (Like) bài viết (tương thích backward).
        /// </summary>
        UniTask<bool> LikeAsync(string feedId);

        /// <summary>
        /// Bỏ thả tim (Unlike) bài viết (tương thích backward).
        /// </summary>
        UniTask<bool> UnlikeAsync(string feedId);

        /// <summary>
        /// Lấy một trang bình luận của một bài viết theo Cursor (POST /api/community/post/comments).
        /// </summary>
        UniTask<CommunityPostCommentsResponseData> GetCommentsPageAsync(long postId, string cursor = null);

        /// <summary>
        /// Lấy danh sách bình luận của một bài viết (tương thích backward).
        /// </summary>
        UniTask<List<CommentDto>> GetCommentsAsync(string feedId);

        /// <summary>
        /// Gửi bình luận mới vào bài viết (POST /api/community/post/comment).
        /// </summary>
        UniTask<CommunityPostCommentResponseData> PostCommentAsync(long postId, string content);

        /// <summary>
        /// Gửi một bình luận mới vào bài viết (tương thích backward).
        /// </summary>
        UniTask<CommentDto> PostCommentAsync(string feedId, string content);

        /// <summary>
        /// Đăng tin mới lên feed (POST /api/community/post/publish).
        /// </summary>
        UniTask<bool> PublishPostAsync(string type, string data = "");

        /// <summary>
        /// Đăng tin tự động hoặc do người dùng trigger từ client (POST /api/community/post/publish).
        /// </summary>
        UniTask<bool> PostFeedItemAsync(NewsFeedType type, Dictionary<string, string> placeholders);

        /// <summary>
        /// Helper đăng tin chia sẻ vật phẩm từ Inventory (Item 6).
        /// </summary>
        UniTask<bool> PostItemShareAsync(string rarity, string itemType, string itemName);
    }
}
