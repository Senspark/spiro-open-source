using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.NewsFeed
{
    /// <summary>
    /// Production implementation of INewsFeedService connecting directly
    /// to the backend endpoints through ServerApiCall.Instance.
    /// Follows community_api_post_system.md specifications.
    /// Handles network errors, timeouts, and authorization gracefully.
    /// </summary>
    public class RealNewsFeedService : INewsFeedService
    {
        private static RealNewsFeedService _instance;
        public static RealNewsFeedService Instance => _instance ??= new RealNewsFeedService();

        public async UniTask<CommunityPostFeedResponseData> GetFeedPageAsync(string cursor = null)
        {
            if (ServerApiCall.Instance == null)
            {
                LogManager.LogWarning("[RealNewsFeedService] ServerApiCall instance is null.");
                return new CommunityPostFeedResponseData();
            }

            try
            {
                var response = await ServerApiCall.Instance.GetCommunityFeedAsync(cursor);
                if (response != null && response.Success && response.Data != null)
                {
                    return response.Data;
                }
                else
                {
                    LogManager.LogWarning($"[RealNewsFeedService] GetFeedPageAsync failed: {response?.Error?.Message}");
                    return new CommunityPostFeedResponseData();
                }
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[RealNewsFeedService] GetFeedPageAsync exception: {ex.Message}");
                return new CommunityPostFeedResponseData();
            }
        }

        public async UniTask<List<FeedItemDto>> GetFeedAsync(int page = 0, int limit = 10)
        {
            var pageData = await GetFeedPageAsync(null);
            return pageData?.posts ?? new List<FeedItemDto>();
        }

        public async UniTask<CommunityPostLikeResponseData> LikePostAsync(long postId, bool isLike)
        {
            if (postId <= 0 || ServerApiCall.Instance == null) return null;

            try
            {
                var response = await ServerApiCall.Instance.LikeCommunityPostAsync(postId, isLike);
                if (response != null && response.Success && response.Data != null)
                {
                    return response.Data;
                }
                else
                {
                    LogManager.LogWarning($"[RealNewsFeedService] LikePostAsync({postId}) failed: {response?.Error?.Message}");
                    return null;
                }
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[RealNewsFeedService] LikePostAsync exception: {ex.Message}");
                return null;
            }
        }

        public async UniTask<bool> LikeAsync(string feedId)
        {
            if (long.TryParse(feedId, out var id))
            {
                var res = await LikePostAsync(id, true);
                return res != null;
            }
            return false;
        }

        public async UniTask<bool> UnlikeAsync(string feedId)
        {
            if (long.TryParse(feedId, out var id))
            {
                var res = await LikePostAsync(id, false);
                return res != null;
            }
            return false;
        }

        public async UniTask<CommunityPostCommentsResponseData> GetCommentsPageAsync(long postId, string cursor = null)
        {
            if (postId <= 0 || ServerApiCall.Instance == null)
                return new CommunityPostCommentsResponseData();

            try
            {
                var response = await ServerApiCall.Instance.GetCommunityCommentsAsync(postId, cursor);
                if (response != null && response.Success && response.Data != null)
                {
                    return response.Data;
                }
                LogManager.LogWarning($"[RealNewsFeedService] GetCommentsPageAsync failed: {response?.Error?.Message}");
                return new CommunityPostCommentsResponseData();
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[RealNewsFeedService] GetCommentsPageAsync exception: {ex.Message}");
                return new CommunityPostCommentsResponseData();
            }
        }

        public async UniTask<List<CommentDto>> GetCommentsAsync(string feedId)
        {
            if (long.TryParse(feedId, out var id))
            {
                var res = await GetCommentsPageAsync(id, null);
                return res?.comments ?? new List<CommentDto>();
            }
            return new List<CommentDto>();
        }

        public async UniTask<CommunityPostCommentResponseData> PostCommentAsync(long postId, string content)
        {
            if (postId <= 0 || string.IsNullOrEmpty(content) || ServerApiCall.Instance == null)
                return null;

            try
            {
                var response = await ServerApiCall.Instance.PostCommunityCommentAsync(postId, content);
                if (response != null && response.Success)
                {
                    return response.Data;
                }
                else
                {
                    LogManager.LogWarning($"[RealNewsFeedService] PostCommentAsync failed: {response?.Error?.Message}");
                    return null;
                }
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[RealNewsFeedService] PostCommentAsync exception: {ex.Message}");
                return null;
            }
        }

        public async UniTask<CommentDto> PostCommentAsync(string feedId, string content)
        {
            if (long.TryParse(feedId, out var id))
            {
                var res = await PostCommentAsync(id, content);
                return res?.comment;
            }
            return null;
        }

        public async UniTask<bool> PublishPostAsync(string type, string data = "")
        {
            if (ServerApiCall.Instance == null)
            {
                LogManager.LogError("[RealNewsFeedService] PublishPostAsync failed: ServerApiCall.Instance is null!");
                return false;
            }
            if (string.IsNullOrEmpty(type))
            {
                LogManager.LogError("[RealNewsFeedService] PublishPostAsync failed: type string is empty!");
                return false;
            }

            try
            {
                string targetUrl = ServerApiCall.Instance.BaseUrl;
                LogManager.Log($"[RealNewsFeedService] -> PublishPostAsync: type='{type}', data='{data}', url='{targetUrl}/api/community/post/publish'");
                var response = await ServerApiCall.Instance.PublishCommunityPostAsync(type, data ?? string.Empty);
                if (response != null && response.Success && response.Data != null)
                {
                    var post = response.Data.post;
                    LogManager.Log($"[RealNewsFeedService] ✅ PublishPostAsync SUCCESS: postId={post?.postId}, author='{post?.author?.userName}', created='{post?.createdAtIso}'");
                    return true;
                }
                else
                {
                    string errCode = response?.Error?.Code ?? "UNKNOWN";
                    string errMsg = response?.Error?.Message ?? "No error message provided";
                    LogManager.LogError($"[RealNewsFeedService] ❌ PublishPostAsync FAILED: code='{errCode}', message='{errMsg}'");
                    return false;
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[RealNewsFeedService] ❌ PublishPostAsync exception: {ex}");
                return false;
            }
        }

        public async UniTask<bool> PostFeedItemAsync(NewsFeedType type, Dictionary<string, string> placeholders)
        {
            string typeStr = type.ToServerTypeString();
            string dataStr = placeholders != null && placeholders.Count > 0
                ? JsonConvert.SerializeObject(placeholders)
                : string.Empty;

            return await PublishPostAsync(typeStr, dataStr);
        }

        public UniTask<bool> PostItemShareAsync(string rarity, string itemType, string itemName)
        {
            string myName = UserService.Instance?.GetUserName() ?? "You";
            var placeholders = new Dictionary<string, string>
            {
                { "x", myName },
                { "rarity", rarity ?? "Common" },
                { "item_type", itemType ?? "Fish" },
                { "item_name", itemName ?? "Item" },
                { "Item", itemName ?? "Item" }
            };

            return PostFeedItemAsync(NewsFeedType.ShareItem, placeholders);
        }
    }
}
