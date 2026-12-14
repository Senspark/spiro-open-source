using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Home;
using Spiro.Localization;
using Spiro.Shared;
using Spiro.UI.Common.SuperScrollView;
using Utilities;
using Cysharp.Threading.Tasks;

namespace Spiro.NewsFeed
{
    /// <summary>
    /// Component điều khiển hiển thị từng bài viết (Card Item) trên News Feed:
    /// - Kế thừa SuperScrollViewItem<FeedItemDto> để hỗ trợ Object Pooling và Virtualized Scrolling.
    /// - Header: Avatar có viền, Username bold, Chấm Online, Icon tin tức bên phải.
    /// - Text tin tức thay thế placeholder tự động theo Data_new_feed (hỗ trợ cả field "Status" hoặc "ContentText").
    /// - Nút Like dạng capsule đổi màu #00FFA6, tự co giãn theo số lượng.
    /// - Nút Comment hiển thị số lượng, vô hiệu hóa nếu can_comment = false.
    /// - Like Summary: Avatar 3 người like đầu tiên + bold text.
    /// - Comment Preview: 1 bình luận đầu tiên dưới cùng.
    /// - Hỗ trợ cả 2 layout Follow: 1 nút toggle hoặc 2 nút riêng (FollowButton & FollowingButton).
    /// - Tuân thủ đặc tả server: ẩn nút like/comment đối với post riêng tư NewFollower, khóa nút khi Đang follow.
    /// - Tự động liên kết (Auto-resolve) các component con nếu chưa được kéo vào Inspector.
    /// </summary>
    public class NewsFeedItemCell : SuperScrollViewItem<FeedItemDto>
    {
        [Header("Author Header")]
        [SerializeField] private AvatarRenderer authorAvatarRenderer;
        [SerializeField] private TextMeshProUGUI authorNameText;
        [SerializeField] private Button authorAvatarButton;
        [SerializeField] private Button authorNameButton;
        [SerializeField] private GameObject onlineBadge;
        [SerializeField] private GameObject offlineBadge;
        [SerializeField] private Image newsIconImage;

        [Header("News Content")]
        [SerializeField] private TextMeshProUGUI contentText;

        [Header("Like Button")]
        [SerializeField] private Button likeButton;
        [SerializeField] private Image likeIconImage;
        [SerializeField] private TextMeshProUGUI likeCountText;

        [Header("Comment Button")]
        [SerializeField] private Button commentButton;
        [SerializeField] private TextMeshProUGUI commentCountText;
        [SerializeField] private CanvasGroup commentButtonGroup;

        [Header("Follow Button (Dành cho tin người mới follow)")]
        [SerializeField] private GameObject followButtonContainer;
        [SerializeField] private Button followButton;
        [SerializeField] private TextMeshProUGUI followButtonText;
        [SerializeField] private Image followButtonIcon;
        [SerializeField] private Sprite followPlusIcon;
        [SerializeField] private Sprite followTickIcon;

        [Header("Separate Following Button (Hỗ trợ layout 2 nút riêng)")]
        [SerializeField] private GameObject followingButtonContainer;
        [SerializeField] private Button followingButton;

        [Header("Summary & Preview")]
        [SerializeField] private NewsFeedLikeDisplay likeDisplay;
        [SerializeField] private GameObject commentPreviewContainer;
        [SerializeField] private TextMeshProUGUI commentPreviewText;

        [Header("Divider")]
        [SerializeField] private GameObject divider;

        [Header("Configuration")]
        [SerializeField] private NewsFeedConfig config;

        private FeedItemDto _itemData;
        public new FeedItemDto Data => _itemData ?? base.Data;
        private INewsFeedService _feedService;
        private Action<FeedItemDto> _onCommentClicked;
        private bool _isFollowInFlight = false;
        private bool _isLikeInFlight = false;
        private bool? _desiredLikeState = null;
        private RectTransform _actionsRowRect;

        private LocalizedText _authorNameLocalized;
        private LocalizedText _contentLocalized;
        private LocalizedText _likeCountLocalized;
        private LocalizedText _commentCountLocalized;
        private LocalizedText _followButtonLocalized;
        private LocalizedText _commentPreviewLocalized;

        private void OnEnable()
        {
            LocalizationService.OnLanguageChanged += HandleLanguageChanged;
        }

        private void OnDisable()
        {
            LocalizationService.OnLanguageChanged -= HandleLanguageChanged;
        }

        private void HandleLanguageChanged()
        {
            if (_itemData != null)
            {
                if (authorNameText != null)
                {
                    string rawAuthorName = !string.IsNullOrEmpty(_itemData.author?.userName)
                        ? _itemData.author.userName
                        : (!string.IsNullOrEmpty(_itemData.author?.guestName)
                            ? _itemData.author.guestName
                            : (LocalizationService.Resolve("player", Spiro.Localization.TextCaseOption.UpperFirst) ?? "User"));
                    string truncated = Helpers.TruncateName(rawAuthorName);
                    if (_authorNameLocalized != null)
                    {
                        _authorNameLocalized.SetText(truncated);
                    }
                    else
                    {
                        authorNameText.text = truncated;
                    }
                }

                if (_contentLocalized != null)
                {
                    _contentLocalized.SetText(FormatFeedContent(_itemData));
                }
                else if (contentText != null)
                {
                    contentText.text = FormatFeedContent(_itemData);
                }

                RefreshFollowButton();
            }
        }

        private void Awake()
        {
            AutoResolveReferences();

            if (authorNameText != null) _authorNameLocalized = LocalizedText.GetOrAdd(authorNameText);
            if (contentText != null) _contentLocalized = LocalizedText.GetOrAdd(contentText);
            if (likeCountText != null) _likeCountLocalized = LocalizedText.GetOrAdd(likeCountText);
            if (commentCountText != null) _commentCountLocalized = LocalizedText.GetOrAdd(commentCountText);
            if (followButtonText != null) _followButtonLocalized = LocalizedText.GetOrAdd(followButtonText);
            if (commentPreviewText != null) _commentPreviewLocalized = LocalizedText.GetOrAdd(commentPreviewText);

            if (authorAvatarButton != null)
                authorAvatarButton.onClick.AddListener(OnAuthorProfileClicked);

            if (authorNameButton != null)
                authorNameButton.onClick.AddListener(OnAuthorProfileClicked);

            if (likeButton != null)
                likeButton.onClick.AddListener(OnLikeButtonClicked);

            if (commentButton != null)
                commentButton.onClick.AddListener(OnCommentButtonClicked);

            if (followButton != null)
                followButton.onClick.AddListener(OnFollowButtonClicked);

            if (followingButton != null)
                followingButton.onClick.AddListener(OnFollowButtonClicked);

            SetupCommentPreviewClick();
        }

        private void AutoResolveReferences()
        {
            if (config == null)
            {
                config = Resources.Load<NewsFeedConfig>(NewsFeedConfig.ResourcePath);
            }

            if (authorAvatarRenderer == null)
            {
                authorAvatarRenderer = GetComponentInChildren<AvatarRenderer>(true);
            }

            if (authorAvatarButton == null)
            {
                var avatarSlot = transform.Find("TopRow/AvatarSlot")
                              ?? transform.Find("AvatarSlot")
                              ?? (authorAvatarRenderer != null ? authorAvatarRenderer.transform : null);
                if (avatarSlot != null)
                {
                    authorAvatarButton = avatarSlot.GetComponent<Button>();
                    if (authorAvatarButton == null)
                    {
                        var img = avatarSlot.GetComponent<Image>();
                        if (img == null)
                        {
                            img = avatarSlot.gameObject.AddComponent<Image>();
                        }
                        img.color = Color.clear;
                        img.raycastTarget = true;
                        authorAvatarButton = avatarSlot.gameObject.AddComponent<Button>();
                        authorAvatarButton.transition = Selectable.Transition.None;
                    }
                }
            }

            if (authorAvatarRenderer != null)
            {
                // Vô hiệu hóa raycast trên các layer con của AvatarRenderer để raycast rơi trúng AvatarSlot button
                foreach (var g in authorAvatarRenderer.GetComponentsInChildren<Graphic>(true))
                {
                    if (authorAvatarButton != null && g.gameObject == authorAvatarButton.gameObject) continue;
                    g.raycastTarget = false;
                }
            }

            if (authorNameText == null)
            {
                authorNameText = transform.Find("TopRow/UserInfoCol/Username")?.GetComponent<TextMeshProUGUI>()
                              ?? transform.Find("UserInfoCol/Username")?.GetComponent<TextMeshProUGUI>();
            }

            if (authorNameText != null)
            {
                if (authorNameButton == null)
                {
                    authorNameButton = authorNameText.GetComponent<Button>();
                    if (authorNameButton == null)
                    {
                        authorNameButton = authorNameText.gameObject.AddComponent<Button>();
                        authorNameButton.transition = Selectable.Transition.None;
                    }
                }
                authorNameText.raycastTarget = true;
            }

            if (onlineBadge == null)
            {
                onlineBadge = transform.Find("TopRow/UserInfoCol/OnlineBadge")?.gameObject
                           ?? transform.Find("UserInfoCol/OnlineBadge")?.gameObject;
            }

            if (offlineBadge == null)
            {
                offlineBadge = transform.Find("TopRow/UserInfoCol/OfflineBadge")?.gameObject
                            ?? transform.Find("UserInfoCol/OfflineBadge")?.gameObject
                            ?? transform.Find("OfflineBadge")?.gameObject;
            }

            if (newsIconImage == null)
            {
                newsIconImage = transform.Find("TopRow/NewsIcon")?.GetComponent<Image>()
                             ?? transform.Find("NewsIcon")?.GetComponent<Image>();
            }

            // Content text (Status hoặc ContentText)
            if (contentText == null)
            {
                contentText = transform.Find("Status")?.GetComponent<TextMeshProUGUI>()
                           ?? transform.Find("ContentText")?.GetComponent<TextMeshProUGUI>();
            }

            // Like button
            if (likeButton == null)
            {
                var actionsRow = transform.Find("ActionsRow") ?? transform;
                for (int i = 0; i < actionsRow.childCount; i++)
                {
                    var child = actionsRow.GetChild(i);
                    if (child.name.ToLower().Contains("like"))
                    {
                        likeButton = child.GetComponent<Button>();
                        if (likeButton != null) break;
                    }
                }
            }

            if (likeButton != null)
            {
                if (likeIconImage == null)
                {
                    likeIconImage = likeButton.transform.Find("Icon")?.GetComponent<Image>()
                                 ?? likeButton.GetComponent<Image>();
                }

                if (likeCountText == null)
                {
                    likeCountText = likeButton.transform.Find("TextCountLike")?.GetComponent<TextMeshProUGUI>()
                                 ?? likeButton.transform.Find("LikeCount")?.GetComponent<TextMeshProUGUI>()
                                 ?? likeButton.GetComponentInChildren<TextMeshProUGUI>(true);
                }
            }

            // Comment button
            if (commentButton == null)
            {
                var actionsRow = transform.Find("ActionsRow") ?? transform;
                for (int i = 0; i < actionsRow.childCount; i++)
                {
                    var child = actionsRow.GetChild(i);
                    if (child.name.ToLower().Contains("comment"))
                    {
                        commentButton = child.GetComponent<Button>();
                        if (commentButton != null) break;
                    }
                }
            }

            if (commentButton != null)
            {
                if (commentCountText == null)
                {
                    commentCountText = commentButton.transform.Find("TextCountComment")?.GetComponent<TextMeshProUGUI>()
                                    ?? commentButton.transform.Find("CommentCount")?.GetComponent<TextMeshProUGUI>()
                                    ?? commentButton.GetComponentInChildren<TextMeshProUGUI>(true);
                }

                if (commentButtonGroup == null)
                {
                    commentButtonGroup = commentButton.GetComponent<CanvasGroup>();
                }
            }

            // Follow & Following buttons (supports both 1-button and 2-button layouts)
            var actionsOrTop = transform.Find("ActionsRow") ?? transform.Find("TopRow") ?? transform;
            if (followButton == null)
            {
                var fBtn = actionsOrTop.Find("FollowButton") ?? transform.Find("FollowButton");
                if (fBtn != null)
                {
                    followButton = fBtn.GetComponent<Button>();
                    followButtonContainer = fBtn.gameObject;
                    followButtonText = fBtn.GetComponentInChildren<TextMeshProUGUI>(true);
                    followButtonIcon = fBtn.Find("Icon")?.GetComponent<Image>();
                }
            }

            if (followingButton == null)
            {
                var fBtn = actionsOrTop.Find("FollowingButton") ?? transform.Find("FollowingButton");
                if (fBtn != null)
                {
                    followingButton = fBtn.GetComponent<Button>();
                    followingButtonContainer = fBtn.gameObject;
                }
            }

            // Like display
            if (likeDisplay == null)
            {
                likeDisplay = GetComponentInChildren<NewsFeedLikeDisplay>(true);
            }

            // Comment preview
            if (commentPreviewContainer == null)
            {
                var cp = transform.Find("CommentPreview");
                if (cp != null)
                {
                    commentPreviewContainer = cp.gameObject;
                }
            }

            if (commentPreviewContainer != null && commentPreviewText == null)
            {
                commentPreviewText = commentPreviewContainer.GetComponent<TextMeshProUGUI>()
                                  ?? commentPreviewContainer.GetComponentInChildren<TextMeshProUGUI>(true);
            }

            if (commentPreviewText != null)
            {
                commentPreviewText.richText = true;
                commentPreviewText.raycastTarget = true;
            }

            // Divider (Line đen phân cách giữa các item)
            if (divider == null)
            {
                var d = transform.Find("Divider");
                if (d != null) divider = d.gameObject;
            }

            if (divider != null)
            {
                divider.SetActive(true);
                var img = divider.GetComponent<Image>();
                if (img != null)
                {
                    img.color = new Color(0f, 0f, 0f, 1f);
                }

                var le = divider.GetComponent<LayoutElement>();
                if (le == null)
                {
                    le = divider.AddComponent<LayoutElement>();
                }
                le.minHeight = 3f;
                le.preferredHeight = 3f;
            }
        }

        private void SetupCommentPreviewClick()
        {
            if (commentPreviewContainer == null) return;

            if (commentPreviewText != null)
            {
                commentPreviewText.raycastTarget = true;
            }

            var previewBtn = commentPreviewContainer.GetComponent<Button>();
            if (previewBtn == null)
            {
                previewBtn = commentPreviewContainer.AddComponent<Button>();
                previewBtn.transition = Selectable.Transition.None;
            }

            if (previewBtn.targetGraphic == null && commentPreviewText != null)
            {
                previewBtn.targetGraphic = commentPreviewText;
            }

            previewBtn.onClick.RemoveListener(OnCommentButtonClicked);
            previewBtn.onClick.AddListener(OnCommentButtonClicked);
        }

        public override void UpdateData(FeedItemDto item)
        {
            base.UpdateData(item);
            _itemData = item;
            Bind(item, _feedService ?? NewsFeedSceneManager.Service, _onCommentClicked ?? (NewsFeedSceneManager.Instance != null ? NewsFeedSceneManager.Instance.OnCommentClicked : null));
        }

        public override float GetItemSize(bool isVertical, FeedItemDto item)
        {
            if (!isVertical || item == null)
            {
                return base.GetItemSize(isVertical, item);
            }

            return CalculateEstimatedHeight(item);
        }

        private float CalculateEstimatedHeight(FeedItemDto item)
        {
            // Base padding (40) + TopRow (180) + ActionsRow (127) + Space (24) + Divider (3) = 374px
            float baseHeight = 374f;

            // Ước lượng chiều cao của text
            float textHeight = 50f;
            string formatted = FormatFeedContent(item);
            if (contentText != null)
            {
                float pref = contentText.GetPreferredValues(formatted, 930f, 0f).y;
                if (pref > 0) textHeight = pref;
            }
            if (textHeight <= 50f && !string.IsNullOrEmpty(formatted))
            {
                textHeight = Mathf.Max(50f, (formatted.Length / 35 + 1) * 45f);
            }

            bool isPrivateFollowItem = item.isPrivate || item.type == NewsFeedType.Follow ||
                                       string.Equals(item.typeString, NewsFeedTypeHelper.TypeNewFollower, StringComparison.OrdinalIgnoreCase);

            float extras = 0f;
            if (!isPrivateFollowItem)
            {
                if (item.likeCount > 0) extras += 57f;
                if (item.firstComment != null && !string.IsNullOrEmpty(item.firstComment.content))
                {
                    int len = item.firstComment.content.Length;
                    extras += len > 80 ? 95f : (len > 40 ? 70f : 45f);
                }
            }

            return baseHeight + textHeight + extras;
        }

        protected override void OnReset()
        {
            base.OnReset();
            _isLikeInFlight = false;
            _desiredLikeState = null;
            _isFollowInFlight = false;
        }

        public void Bind(FeedItemDto item, INewsFeedService feedService, Action<FeedItemDto> onCommentClicked)
        {
            _itemData = item;
            _feedService = feedService;
            _onCommentClicked = onCommentClicked;
            _isLikeInFlight = false;
            _desiredLikeState = null;
            _isFollowInFlight = false;

            if (item == null) return;

            AutoResolveReferences();

            // 1. Author Header
            if (authorNameText != null)
            {
                string rawAuthorName = !string.IsNullOrEmpty(item.author?.userName)
                    ? item.author.userName
                    : (!string.IsNullOrEmpty(item.author?.guestName) ? item.author.guestName : (LocalizationService.Resolve("player", Spiro.Localization.TextCaseOption.UpperFirst) ?? "User"));
                string truncatedAuthor = Helpers.TruncateName(rawAuthorName);
                if (_authorNameLocalized == null) _authorNameLocalized = LocalizedText.GetOrAdd(authorNameText);
                if (_authorNameLocalized != null)
                {
                    _authorNameLocalized.SetText(truncatedAuthor);
                }
                else
                {
                    authorNameText.text = truncatedAuthor;
                }
                authorNameText.ForceMeshUpdate();
            }

            if (authorAvatarRenderer != null && item.author != null)
            {
                var avatarData = UserAvatarData.ParseFromServer(item.author.avatar);
                authorAvatarRenderer.SetAvatarData(avatarData);
            }

            bool hasAuthor = item.author != null;
            bool isAuthorOnline = hasAuthor && item.author.isOnline;

            if (onlineBadge != null)
                onlineBadge.SetActive(isAuthorOnline);

            if (offlineBadge != null)
                offlineBadge.SetActive(hasAuthor && !isAuthorOnline);

            // 2. Icon đại diện tin tức
            if (newsIconImage != null)
            {
                var icon = config != null ? config.GetIcon(item.type) : null;
                newsIconImage.gameObject.SetActive(icon != null);
                if (icon != null) newsIconImage.sprite = icon;
            }

            // 3. Nội dung tin tức
            if (contentText != null)
            {
                string formattedContent = FormatFeedContent(item);
                if (_contentLocalized == null) _contentLocalized = LocalizedText.GetOrAdd(contentText);
                if (_contentLocalized != null)
                {
                    _contentLocalized.SetText(formattedContent);
                }
                else
                {
                    contentText.text = formattedContent;
                }
                contentText.ForceMeshUpdate();
            }

            bool isPrivateFollowItem = item.isPrivate || item.type == NewsFeedType.Follow ||
                                       string.Equals(item.typeString, NewsFeedTypeHelper.TypeNewFollower, StringComparison.OrdinalIgnoreCase);

            if (isPrivateFollowItem)
            {
                // Quy tắc server: Tin NewFollower ẩn hoàn toàn like, comment và summaries
                if (likeButton != null) likeButton.gameObject.SetActive(false);
                if (commentButton != null) commentButton.gameObject.SetActive(false);
                if (likeDisplay != null) likeDisplay.gameObject.SetActive(false);
                if (commentPreviewContainer != null) commentPreviewContainer.SetActive(false);

                RefreshFollowButton();
            }
            else
            {
                if (likeButton != null) likeButton.gameObject.SetActive(true);

                if (followButtonContainer != null) followButtonContainer.SetActive(false);
                if (followingButtonContainer != null) followingButtonContainer.SetActive(false);

                // 4. Cập nhật nút Like
                RefreshLikeUI();

                // 5. Cập nhật nút Comment & Quyền bình luận (can_comment từ server hoặc bạn bè)
                RefreshCommentUI();

                // 6. Like Summary (Tên + Avatar 3 người like đầu)
                if (likeDisplay != null)
                {
                    likeDisplay.SetLikes(item.likeCount, item.firstLikers);
                }

                // 7. Preview 1 bình luận đầu tiên bên ngoài feed
                RefreshCommentPreview();
            }

            // 8. Ép tính toán layout ActionsRow và cell
            RebuildActionsLayout();
            LayoutRebuilder.ForceRebuildLayoutImmediate(GetComponent<RectTransform>());
            float actualHeight = RectTransform.rect.height;
            if (actualHeight > 0)
            {
                NotifySizeChanged(actualHeight);
            }
        }

        private string FormatFeedContent(FeedItemDto item)
        {
            string rawAuthorName = !string.IsNullOrEmpty(item.author?.userName)
                ? item.author.userName
                : (!string.IsNullOrEmpty(item.author?.guestName) ? item.author.guestName : (LocalizationService.Resolve("player", Spiro.Localization.TextCaseOption.UpperFirst) ?? "User"));
            string x = Helpers.TruncateName(rawAuthorName);
            string y = item.GetPlaceholder("y", "0");
            string mode = item.GetPlaceholder("mode", "");
            string achName = item.GetPlaceholder("achievement_name", item.GetPlaceholder("Achievement name", ""));
            string rarity = item.GetPlaceholder("rarity", "");
            string itemType = item.GetPlaceholder("item_type", "");
            string league = item.GetPlaceholder("league", item.GetPlaceholder("League", ""));
            string lb = item.GetPlaceholder("leaderboard", "Star Core");

            // Localize theo key của type (data JSON hoặc câu tiếng Anh ghép sẵn tách bằng regex)
            string localized = NewsFeedPostLocalizer.TryLocalize(item, x);
            if (!string.IsNullOrEmpty(localized)) return localized;

            // Nếu post có data dạng text thuần không phải JSON, ưu tiên hiển thị nếu có
            if (!string.IsNullOrEmpty(item.data) && !item.data.TrimStart().StartsWith("{"))
            {
                return item.data;
            }

            switch (item.type)
            {
                case NewsFeedType.Milestone1:
                    return $"{x} completed {y} {mode} sessions!";
                case NewsFeedType.Milestone2:
                    return $"Completed a total of {y} quality sessions!";
                case NewsFeedType.Achievement:
                    return $"{x} completed {achName}!";
                case NewsFeedType.Streak:
                    return $"{x} has reached a {y}-day streak!";
                case NewsFeedType.Follow:
                    return $"<b>{x}</b> started following you!";
                case NewsFeedType.ShareItem:
                    return $"{x} got a {rarity} {itemType}!";
                case NewsFeedType.Ranking1:
                    return $"{x} finished #{y} in the {league} of the Star Core Leaderboard this Season!";
                case NewsFeedType.Ranking2:
                    return $"{x} reached #{y} in the {league} of the {lb}!";
                case NewsFeedType.Milestone3:
                    return $"{x} earned {y} Star Cores!";
                case NewsFeedType.Milestone4:
                    return $"{x} earned {y} Zen Points!";
                default:
                    return $"{x} made an achievement!";
            }
        }

        private void RefreshLikeUI()
        {
            if (_itemData == null) return;

            Color activeCol = config != null ? config.LikeActiveColor : new Color(0f, 1f, 0.651f);
            Color inactiveCol = config != null ? config.LikeInactiveColor : Color.white;

            if (likeIconImage != null)
                likeIconImage.color = _itemData.isLiked ? activeCol : inactiveCol;

            if (likeCountText != null)
            {
                if (_itemData.likeCount > 0)
                {
                    likeCountText.gameObject.SetActive(true);
                    if (_likeCountLocalized == null) _likeCountLocalized = LocalizedText.GetOrAdd(likeCountText);
                    if (_likeCountLocalized != null)
                    {
                        _likeCountLocalized.SetText(_itemData.likeCount.ToString());
                    }
                    else
                    {
                        likeCountText.text = _itemData.likeCount.ToString();
                    }
                    likeCountText.color = _itemData.isLiked ? activeCol : Color.white;
                }
                else
                {
                    likeCountText.gameObject.SetActive(false);
                }
            }

            RebuildActionsLayout();
        }

        private void RefreshCommentUI()
        {
            if (_itemData == null) return;

            bool isPrivateFollowItem = _itemData.isPrivate || _itemData.type == NewsFeedType.Follow ||
                                       string.Equals(_itemData.typeString, NewsFeedTypeHelper.TypeNewFollower, StringComparison.OrdinalIgnoreCase);

            if (isPrivateFollowItem)
            {
                if (commentButton != null) commentButton.gameObject.SetActive(false);
                return;
            }

            // Kiểm tra quyền bình luận: chỉ hiện nút comment nếu là bạn bè (mutual follow) hoặc chính chủ bài viết
            bool isMine = _itemData.isMine;
            string myGuestName = UserService.Instance?.GetGuestName();
            if (!isMine && !string.IsNullOrEmpty(myGuestName) && _itemData.author != null)
            {
                isMine = _itemData.author.guestName == myGuestName;
            }

            bool isFriend = (_itemData.isFollowing && _itemData.isFollowMe) ||
                            (_itemData.author != null && (_itemData.author.isFriend || NewsFeedFriendHelper.IsFriend(_itemData.author)));

            bool canComment = !_itemData.isPrivate && (isMine || isFriend || _itemData.canComment);

            // Cập nhật trạng thái hiển thị nút Comment: ẩn nếu không phải bạn bè
            if (commentButton != null)
            {
                commentButton.gameObject.SetActive(canComment);
                commentButton.interactable = canComment;
            }

            if (commentButtonGroup != null)
                commentButtonGroup.alpha = 1.0f;

            if (commentCountText != null)
            {
                if (_itemData.commentCount > 0)
                {
                    commentCountText.gameObject.SetActive(true);
                    if (_commentCountLocalized == null) _commentCountLocalized = LocalizedText.GetOrAdd(commentCountText);
                    if (_commentCountLocalized != null)
                    {
                        _commentCountLocalized.SetText(_itemData.commentCount.ToString());
                    }
                    else
                    {
                        commentCountText.text = _itemData.commentCount.ToString();
                    }
                }
                else
                {
                    commentCountText.gameObject.SetActive(false);
                }
            }

            RebuildActionsLayout();
        }

        private void RefreshCommentPreview()
        {
            if (commentPreviewContainer == null) return;

            if (_itemData != null && _itemData.firstComment != null && !string.IsNullOrEmpty(_itemData.firstComment.content))
            {
                commentPreviewContainer.SetActive(true);
                SetupCommentPreviewClick();
                if (commentPreviewText != null)
                {
                    string rawCommenter = !string.IsNullOrEmpty(_itemData.firstComment.author?.userName)
                        ? _itemData.firstComment.author.userName
                        : (!string.IsNullOrEmpty(_itemData.firstComment.author?.guestName)
                            ? _itemData.firstComment.author.guestName
                            : (LocalizationService.Resolve("player", Spiro.Localization.TextCaseOption.UpperFirst) ?? "User"));
                    string commenterName = Helpers.TruncateName(rawCommenter);
                    string previewText = $"<b>{commenterName}</b>  <color=grey>{_itemData.firstComment.content}</color>";
                    if (_commentPreviewLocalized == null) _commentPreviewLocalized = LocalizedText.GetOrAdd(commentPreviewText);
                    if (_commentPreviewLocalized != null)
                    {
                        _commentPreviewLocalized.SetText(previewText);
                    }
                    else
                    {
                        commentPreviewText.text = previewText;
                    }
                }
            }
            else
            {
                commentPreviewContainer.SetActive(false);
            }
        }

        public void RefreshCommentDisplay()
        {
            RefreshCommentUI();
            RefreshCommentPreview();
            RebuildActionsLayout();
            LayoutRebuilder.ForceRebuildLayoutImmediate(GetComponent<RectTransform>());
            float actualHeight = RectTransform.rect.height;
            if (actualHeight > 0)
            {
                NotifySizeChanged(actualHeight);
            }
        }

        public void RefreshFollowState()
        {
            RefreshFollowButton();
            RefreshCommentUI();
        }

        public void RebuildActionsLayout()
        {
            if (likeButton != null)
            {
                var rt = likeButton.GetComponent<RectTransform>();
                var csf = likeButton.GetComponent<ContentSizeFitter>();
                var hlg = likeButton.GetComponent<HorizontalLayoutGroup>();
                if (hlg != null)
                {
                    hlg.childAlignment = TextAnchor.MiddleCenter;
                }

                if (rt != null)
                {
                    bool isZero = _itemData == null || _itemData.likeCount == 0;
                    if (isZero)
                    {
                        if (csf != null) csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                        float h = rt.rect.height > 0 ? rt.rect.height : (rt.sizeDelta.y > 0 ? rt.sizeDelta.y : 51.7679f);
                        rt.sizeDelta = new Vector2(h, h);
                    }
                    else
                    {
                        if (csf != null) csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
                        LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
                    }
                }
            }

            if (commentButton != null && commentButton.gameObject.activeSelf)
            {
                var rt = commentButton.GetComponent<RectTransform>();
                var csf = commentButton.GetComponent<ContentSizeFitter>();
                var hlg = commentButton.GetComponent<HorizontalLayoutGroup>();
                if (hlg != null)
                {
                    hlg.childAlignment = TextAnchor.MiddleCenter;
                }

                if (rt != null)
                {
                    bool isZero = _itemData == null || _itemData.commentCount == 0;
                    if (isZero)
                    {
                        if (csf != null) csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                        float h = rt.rect.height > 0 ? rt.rect.height : (rt.sizeDelta.y > 0 ? rt.sizeDelta.y : 51.7679f);
                        rt.sizeDelta = new Vector2(h, h);
                    }
                    else
                    {
                        if (csf != null) csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
                        LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
                    }
                }
            }

            var actionsRow = _actionsRowRect != null
                ? _actionsRowRect
                : (_actionsRowRect = (transform.Find("ActionsRow") ?? transform.Find("TopRow/ActionsRow")) as RectTransform);
            if (actionsRow != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(actionsRow);
            }
        }

        private void RefreshFollowButton()
        {
            bool isSelf = _itemData?.author?.guestName == UserService.Instance?.GetGuestName();
            bool isPrivate = _itemData != null && (_itemData.isPrivate || _itemData.type == NewsFeedType.Follow);
            bool shouldShow = isPrivate && _itemData?.author != null && !isSelf;

            bool isFollowing = shouldShow && (_itemData.isFollowing ||
                                               (_itemData.author != null && _itemData.author.isFollowing) ||
                                               NewsFeedFriendHelper.IsFollowing(_itemData.author.guestName));

            // Hỗ trợ 2 nút riêng biệt (FollowButton & FollowingButton)
            if (followButtonContainer != null && followingButtonContainer != null)
            {
                followButtonContainer.SetActive(shouldShow && !isFollowing);
                followingButtonContainer.SetActive(shouldShow && isFollowing);
                if (followingButton != null)
                {
                    followingButton.interactable = true; // Cho phép bấm lại để unfollow
                    var followingTmp = followingButton.GetComponentInChildren<TextMeshProUGUI>(true);
                    if (followingTmp != null)
                    {
                        var loc = LocalizedText.GetOrAdd(followingTmp);
                        if (loc != null)
                        {
                            loc.SetText("following", Spiro.Localization.TextCaseOption.UpperFirst);
                        }
                    }
                }
                if (followButton != null)
                {
                    followButton.interactable = true;
                }
            }
            // Hỗ trợ 1 nút toggle đơn lẻ
            else if (followButtonContainer != null)
            {
                followButtonContainer.SetActive(shouldShow);
                if (shouldShow)
                {
                    if (followButtonText != null)
                    {
                        string followKey = isFollowing ? "following" : "follow";
                        if (_followButtonLocalized == null) _followButtonLocalized = LocalizedText.GetOrAdd(followButtonText);
                        if (_followButtonLocalized != null)
                        {
                            _followButtonLocalized.SetText(followKey, Spiro.Localization.TextCaseOption.UpperFirst);
                        }
                        else
                        {
                            followButtonText.text = LocalizationService.Resolve(followKey, Spiro.Localization.TextCaseOption.UpperFirst)
                                                    ?? (isFollowing ? "Following" : "Follow");
                        }
                    }

                    if (followButtonIcon != null)
                    {
                        followButtonIcon.sprite = isFollowing ? followTickIcon : followPlusIcon;
                    }

                    if (followButton != null)
                    {
                        followButton.interactable = true; // Cho phép bấm lại để unfollow
                    }
                }
            }
        }

        private void OnLikeButtonClicked()
        {
            if (_itemData == null) return;
            Utilities.VibrationHelper.Vibrate();

            // 1. Optimistic UI toggle - phản hồi ngay lập tức mỗi lần bấm, không bao giờ bị đơ
            bool targetLike = !_itemData.isLiked;
            _itemData.isLiked = targetLike;
            _itemData.likeCount = Mathf.Max(0, _itemData.likeCount + (targetLike ? 1 : -1));

            string myGuestName = UserService.Instance?.GetGuestName() ?? "guest_me";
            string myName = UserService.Instance?.GetUserName() ?? "Me";
            string myAvatar = AvatarManager.Instance != null ? AvatarManager.Instance.GetData().ToServerString() : "";
            var meUser = new FeedUserDto(myGuestName, myName, myAvatar);

            _itemData.firstLikers ??= new List<FeedUserDto>();
            if (targetLike)
            {
                if (!_itemData.firstLikers.Any(u => u.guestName == myGuestName) && _itemData.firstLikers.Count < 3)
                    _itemData.firstLikers.Add(meUser);
            }
            else
            {
                _itemData.firstLikers.RemoveAll(u => u.guestName == myGuestName);
            }

            RefreshLikeUI();
            if (likeDisplay != null)
                likeDisplay.SetLikes(_itemData.likeCount, _itemData.firstLikers);

            RebuildActionsLayout();
            LayoutRebuilder.ForceRebuildLayoutImmediate(GetComponent<RectTransform>());
            float actualLikeHeight = RectTransform.rect.height;
            if (actualLikeHeight > 0)
            {
                NotifySizeChanged(actualLikeHeight);
            }

            // 2. Xếp hàng đồng bộ lên server (tuân thủ community_api_post_system.md: đợi request đang chạy xong rồi gửi trạng thái cuối)
            _desiredLikeState = targetLike;
            if (!_isLikeInFlight)
            {
                SyncLikeWithServerAsync().Forget();
            }
        }

        private async UniTaskVoid SyncLikeWithServerAsync()
        {
            if (_feedService == null || _itemData == null) return;
            _isLikeInFlight = true;

            try
            {
                // Vòng lặp đồng bộ: nếu trong lúc request mạng đang chạy mà người dùng bấm thêm (đổi ý),
                // sau khi request hiện tại xong sẽ tiếp tục gửi trạng thái cuối cùng lên server
                while (_desiredLikeState.HasValue && _itemData != null)
                {
                    bool stateToSend = _desiredLikeState.Value;
                    long postId = _itemData.postId;

                    var likeResult = await _feedService.LikePostAsync(postId, stateToSend);

                    // Kiểm tra nếu cell đã bị tái chế hoặc đổi item khác trong lúc chờ mạng
                    if (_itemData == null || _itemData.postId != postId)
                    {
                        break;
                    }

                    // Nếu trong lúc chờ mạng, người dùng không bấm thêm lần nào nữa (trạng thái mong muốn vẫn là stateToSend)
                    if (_desiredLikeState == stateToSend)
                    {
                        _desiredLikeState = null;

                        if (likeResult != null)
                        {
                            // Đồng bộ với kết quả chính thức từ server
                            _itemData.likeCount = likeResult.likeCount;
                            _itemData.isLiked = likeResult.isLiked;
                            RefreshLikeUI();
                            if (likeDisplay != null)
                                likeDisplay.SetLikes(_itemData.likeCount, _itemData.firstLikers);
                        }
                        else
                        {
                            // Thất bại do mất mạng / lỗi server: hoàn tác trạng thái vừa gửi
                            _itemData.isLiked = !stateToSend;
                            _itemData.likeCount = Mathf.Max(0, _itemData.likeCount + (!stateToSend ? 1 : -1));
                            string myGuest = UserService.Instance?.GetGuestName() ?? "guest_me";
                            if (!stateToSend)
                            {
                                string myUName = UserService.Instance?.GetUserName() ?? "Me";
                                string myAv = AvatarManager.Instance != null ? AvatarManager.Instance.GetData().ToServerString() : "";
                                if (!_itemData.firstLikers.Any(u => u.guestName == myGuest) && _itemData.firstLikers.Count < 3)
                                    _itemData.firstLikers.Add(new FeedUserDto(myGuest, myUName, myAv));
                            }
                            else
                            {
                                _itemData.firstLikers.RemoveAll(u => u.guestName == myGuest);
                            }
                            RefreshLikeUI();
                            if (likeDisplay != null)
                                likeDisplay.SetLikes(_itemData.likeCount, _itemData.firstLikers);
                        }
                    }
                    // Nếu _desiredLikeState != stateToSend: vòng lặp while sẽ tiếp tục chạy lần nữa với trạng thái cuối cùng!
                }
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[NewsFeedItemCell] SyncLikeWithServer exception: {ex.Message}");
            }
            finally
            {
                _isLikeInFlight = false;
                _desiredLikeState = null;
            }
        }

        private void OnCommentButtonClicked()
        {
            if (_itemData == null) return;
            Utilities.VibrationHelper.Vibrate();
            if (_onCommentClicked != null)
            {
                _onCommentClicked.Invoke(_itemData);
            }
            else
            {
                NewsFeedSceneManager.Instance?.OnCommentClicked(_itemData);
            }
        }

        private async void OnFollowButtonClicked()
        {
            if (_itemData == null || _itemData.author == null || _isFollowInFlight) return;

            Utilities.VibrationHelper.Vibrate();
            _isFollowInFlight = true;

            string targetGuestName = _itemData.author.guestName;
            bool currentFollowing = _itemData.isFollowing ||
                                    (_itemData.author != null && _itemData.author.isFollowing) ||
                                    NewsFeedFriendHelper.IsFollowing(targetGuestName);
            bool targetFollowing = !currentFollowing;

            // Optimistic UI toggle
            _itemData.isFollowing = targetFollowing;
            if (_itemData.author != null) _itemData.author.isFollowing = targetFollowing;
            _itemData.canComment = !_itemData.isPrivate && (_itemData.isMine || (_itemData.isFollowing && _itemData.isFollowMe));
            FindFriendCache.SetFollowing(targetGuestName, targetFollowing);
            RefreshFollowButton();
            RefreshCommentUI();

            bool ok = await NewsFeedFriendHelper.ToggleFollowAsync(targetGuestName, targetFollowing);
            if (ok)
            {
                // Đồng bộ cập nhật cho mọi bài viết khác của tác giả này trên feed
                NewsFeedSceneManager.Instance?.OnAuthorFollowChanged(targetGuestName, targetFollowing);
            }
            else
            {
                // Rollback nếu API thất bại
                _itemData.isFollowing = currentFollowing;
                if (_itemData.author != null) _itemData.author.isFollowing = currentFollowing;
                _itemData.canComment = !_itemData.isPrivate && (_itemData.isMine || (_itemData.isFollowing && _itemData.isFollowMe));
                FindFriendCache.SetFollowing(targetGuestName, currentFollowing);
                RefreshFollowButton();
                RefreshCommentUI();
            }

            _isFollowInFlight = false;
        }

        private void OnAuthorProfileClicked()
        {
            if (_itemData == null || _itemData.author == null) return;
            string guestName = !string.IsNullOrEmpty(_itemData.author.guestName)
                ? _itemData.author.guestName
                : _itemData.author.id;
            if (string.IsNullOrWhiteSpace(guestName)) return;

            VibrationHelper.Vibrate();
            if (GameNavigationService.Instance != null)
            {
                GameNavigationService.Instance.GoToUserProfile(guestName);
            }
            else
            {
                LogManager.LogWarning("[NewsFeedItemCell] OnAuthorProfileClicked – GameNavigationService.Instance is null.");
            }
        }
    }
}
