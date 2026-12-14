using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Localization;
using Spiro.Shared;
using Spiro.UI.Common.SuperScrollView;

namespace Spiro.NewsFeed
{
    /// <summary>
    /// Scene Manager điều khiển màn hình News Feed (gắn trên CommunityScene.prefab).
    /// - Quản lý ScrollRect danh sách bài viết bằng SuperScrollView tái chế phần tử (Object Pooling).
    /// - Hỗ trợ phân trang vô tận Cursor-based mà không gây giật lag (Zero Instantiate & Rebuild All).
    /// - Binding dữ liệu từ INewsFeedService (hỗ trợ chuyển đổi Mock / Real API).
    /// - Mở PopupComment khi bấm vào nút Comment trên bài viết.
    /// - Đồng bộ trạng thái follow và quyền comment của tác giả cho toàn bộ feed.
    /// - Bảo toàn tracking funnel: community_scene.
    /// </summary>
    public class NewsFeedSceneManager : MonoBehaviour
    {
        public static NewsFeedSceneManager Instance { get; private set; }
        public static INewsFeedService Service => (Instance != null && Instance._feedService != null) ? Instance._feedService : (INewsFeedService)RealNewsFeedService.Instance;

        [Header("Header")]
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private Image bannerImage;

        [Header("Feed List")]
        [SerializeField] private ScrollRect scrollRect;
        [SerializeField] private SuperScrollView superScrollView;
        [SerializeField] private RectTransform contentContainer;
        [SerializeField] private GameObject itemCellPrefab;
        [SerializeField] private GameObject emptyState;

        [Header("Loading")]
        [SerializeField] private GameObject loadingOverlay;

        [Header("Configuration")]
        [SerializeField] private NewsFeedConfig config;
        [Tooltip("Bật để kết nối trực tiếp với backend server thật qua RealNewsFeedService.")]
        [SerializeField] private bool useRealService = true;

        private INewsFeedService _feedService;
        private readonly List<FeedItemDto> _posts = new List<FeedItemDto>();
        public IReadOnlyList<FeedItemDto> Posts => _posts;

        private bool _isActiveScene = false;
        private bool _isLoading = false;
        private bool _isLoadingMore = false;
        private string _nextCursor = null;
        private bool _hasMore = false;

        private void Awake()
        {
            Instance = this;

            SetupUI();
            UpdateService();

            if (superScrollView == null && scrollRect != null)
            {
                superScrollView = scrollRect.GetComponent<SuperScrollView>() ?? scrollRect.gameObject.AddComponent<SuperScrollView>();
            }

            if (superScrollView != null)
            {
                superScrollView.OnNearBottom = () =>
                {
                    if (_hasMore && !_isLoading && !_isLoadingMore && !string.IsNullOrEmpty(_nextCursor))
                    {
                        LoadNextPage().Forget();
                    }
                };
            }
        }

        private void OnEnable()
        {
            if (ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene != "CommunityScene")
                return;

            _isActiveScene = true;
            // Bảo toàn Funnel tracking cũ
            FunnelTrackingService.Instance?.SetSceneName("community_scene");

            SetupUI();
            UpdateService();

            NewsFeedTriggerHandler.Instance?.CheckBalanceMilestones();

            LoadFeed().Forget();
        }

        private void OnDisable()
        {
            if (!_isActiveScene) return;
            _isActiveScene = false;

            if (loadingOverlay != null)
            {
                loadingOverlay.SetActive(false);
            }
        }

        public void UpdateService()
        {
            _feedService = RealNewsFeedService.Instance;
        }

        private void SetupUI()
        {
            if (config == null)
            {
                config = Resources.Load<NewsFeedConfig>(NewsFeedConfig.ResourcePath);
            }

            // 1. Kích hoạt TitleBar và hiển thị Title "News"
            if (titleText != null)
            {
                if (titleText.transform.parent != null)
                {
                    titleText.transform.parent.gameObject.SetActive(true);
                }
                titleText.gameObject.SetActive(true);

                var loc = LocalizedText.GetOrAdd(titleText);
                if (loc != null)
                {
                    loc.enabled = true;
                    loc.SetText("news", Spiro.Localization.TextCaseOption.UpperFirst);
                }
                else
                {
                    titleText.text = Spiro.Localization.LocalizationService.Resolve("news", Spiro.Localization.TextCaseOption.UpperFirst) ?? "News";
                }

                if (config != null)
                {
                    titleText.color = config.NewsTitleColor;
                }
            }

            if (emptyState != null)
            {
                var emptyTmp = emptyState.GetComponentInChildren<TextMeshProUGUI>(true);
                if (emptyTmp != null)
                {
                    var emptyLoc = LocalizedText.GetOrAdd(emptyTmp);
                    if (emptyLoc != null)
                    {
                        emptyLoc.SetText("newsfeed_empty", Spiro.Localization.TextCaseOption.UpperFirst);
                    }
                }
            }

            // 2. Đảm bảo bannerImage được hiển thị
            if (bannerImage != null)
            {
                bannerImage.gameObject.SetActive(true);
            }

            // 3. Đảm bảo ScrollRect và Viewport luôn hứng Raycast để cuộn mượt mà mọi vị trí
            if (scrollRect != null)
            {
                scrollRect.scrollSensitivity = 25f;

                if (scrollRect.viewport != null)
                {
                    var vpImg = scrollRect.viewport.GetComponent<Image>();
                    if (vpImg == null)
                    {
                        vpImg = scrollRect.viewport.gameObject.AddComponent<Image>();
                    }
                    vpImg.color = Color.clear;
                    vpImg.raycastTarget = true;
                }
            }
        }

        public void SetFeedService(INewsFeedService service)
        {
            _feedService = service;
        }

        /// <summary>
        /// Tải feed từ đầu (cursor = null).
        /// </summary>
        public async UniTaskVoid LoadFeed()
        {
            if (_isLoading) return;
            _isLoading = true;
            _nextCursor = null;
            _hasMore = false;

            if (emptyState != null) emptyState.SetActive(false);
            if (loadingOverlay != null)
            {
                loadingOverlay.SetActive(true);
                loadingOverlay.transform.SetAsLastSibling();
            }

            CanvasGroup cg = null;
            if (contentContainer != null)
            {
                cg = contentContainer.GetComponent<CanvasGroup>();
                if (cg == null) cg = contentContainer.gameObject.AddComponent<CanvasGroup>();
                cg.alpha = 0f; // Ẩn tạm thời để tránh chớp đè layout dở dang
            }

            try
            {
                var feedData = await _feedService.GetFeedPageAsync(cursor: null);
                var items = feedData?.posts;
                _hasMore = feedData?.hasMore ?? false;
                _nextCursor = feedData?.nextCursor;

                _posts.Clear();
                if (superScrollView != null)
                {
                    superScrollView.ClearData();
                }

                if (items == null || items.Count == 0)
                {
                    if (emptyState != null) emptyState.SetActive(true);
                }
                else
                {
                    _posts.AddRange(items);
                    var cellPrefab = itemCellPrefab != null ? itemCellPrefab.GetComponent<NewsFeedItemCell>() : null;
                    if (superScrollView != null && cellPrefab != null)
                    {
                        superScrollView.Initialize(_posts, cellPrefab);
                    }
                }
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[NewsFeedSceneManager] Error loading feed: {ex.Message}");
            }
            finally
            {
                if (cg != null) cg.alpha = 1f;
                if (loadingOverlay != null) loadingOverlay.SetActive(false);
                _isLoading = false;
            }
        }

        /// <summary>
        /// Tải trang kế tiếp bằng cursor khi người dùng cuộn xuống đáy.
        /// </summary>
        public async UniTaskVoid LoadNextPage()
        {
            if (!_hasMore || _isLoading || _isLoadingMore || string.IsNullOrEmpty(_nextCursor)) return;
            _isLoadingMore = true;

            try
            {
                var feedData = await _feedService.GetFeedPageAsync(_nextCursor);
                if (feedData != null && feedData.posts != null && feedData.posts.Count > 0)
                {
                    _hasMore = feedData.hasMore;
                    _nextCursor = feedData.nextCursor;

                    var newPosts = new List<FeedItemDto>();
                    foreach (var item in feedData.posts)
                    {
                        // Chống trùng: Bỏ qua các post_id đã có trong danh sách
                        if (_posts.Any(p => p != null && p.postId == item.postId))
                            continue;

                        newPosts.Add(item);
                    }

                    if (newPosts.Count > 0)
                    {
                        if (superScrollView != null)
                        {
                            superScrollView.AppendData(newPosts);
                        }
                        else
                        {
                            _posts.AddRange(newPosts);
                        }
                    }
                }
                else
                {
                    _hasMore = false;
                    _nextCursor = null;
                }
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[NewsFeedSceneManager] Error loading next page: {ex.Message}");
            }
            finally
            {
                _isLoadingMore = false;
            }
        }

        private void OnScroll(Vector2 pos)
        {
            // pos.y <= 0.15f tương đương đã cuộn tới gần đáy của danh sách
            if (_hasMore && !_isLoading && !_isLoadingMore && !string.IsNullOrEmpty(_nextCursor) && pos.y <= 0.15f)
            {
                LoadNextPage().Forget();
            }
        }

        /// <summary>
        /// Cập nhật trạng thái follow và quyền comment cho tất cả các bài viết của một tác giả.
        /// Được gọi khi user follow tác giả từ card NewFollower hoặc friend helper.
        /// </summary>
        public void OnAuthorFollowChanged(string guestName, bool isFollowing)
        {
            if (string.IsNullOrEmpty(guestName)) return;

            for (int i = 0; i < _posts.Count; i++)
            {
                var post = _posts[i];
                if (post != null && post.author != null && post.author.guestName == guestName)
                {
                    post.isFollowing = isFollowing;
                    post.author.isFollowing = isFollowing;
                    post.canComment = !post.isPrivate && (post.isMine || (post.isFollowing && post.isFollowMe));
                    if (superScrollView != null)
                    {
                        superScrollView.RefreshItemByIndex(i);
                    }
                }
            }
        }

        /// <summary>
        /// Gỡ một post khỏi danh sách feed (ví dụ khi post đã quá hạn 4 ngày).
        /// </summary>
        public void RemovePost(long postId)
        {
            int index = _posts.FindIndex(p => p != null && p.postId == postId);
            if (index >= 0)
            {
                _posts.RemoveAt(index);
                if (superScrollView != null)
                {
                    superScrollView.RemoveData(index);
                }
                if (_posts.Count == 0 && emptyState != null)
                {
                    emptyState.SetActive(true);
                }
            }
        }

        public void OnCommentClicked(FeedItemDto item)
        {
            if (item == null) return;
            LogManager.Log($"[NewsFeedSceneManager] Open Comment for post: {item.postId}");

            var popup = PopupComment.Instance;
            if (popup == null)
            {
                var go = PopupManager.Instance?.GetOrLoad(PopupManager.CommentPopup);
                popup = go != null ? go.GetComponent<PopupComment>() : null;
            }

            if (popup != null)
            {
                popup.Show(item, (count, newComment) =>
                {
                    if (item.firstComment == null)
                    {
                        item.firstComment = newComment;
                    }
                    item.commentCount = count;
                    int index = _posts.FindIndex(p => p != null && p.postId == item.postId);
                    if (index >= 0 && superScrollView != null)
                    {
                        superScrollView.RefreshItemByIndex(index);
                    }
                });
            }
        }
    }
}
