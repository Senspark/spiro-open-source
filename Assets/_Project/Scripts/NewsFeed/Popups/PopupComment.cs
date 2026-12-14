using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;
using Cysharp.Threading.Tasks;
using Spiro.Home;
using Spiro.Localization;
using Spiro.Shared;
using Utilities;

namespace Spiro.NewsFeed
{
    /// <summary>
    /// Comment Popup Controller:
    /// - Displays a list of comments for a specific feed item.
    /// - Shows empty state ("Be the first to comment!") if no comments exist.
    /// - Input field with placeholder "Add comment…" and Send button.
    /// - Optimistic UI: Immediately appends the new comment with timestamp "now" and author's avatar.
    /// - Enforces Friend rule: only friends of the post author (or self) can submit comments.
    /// - Supports background tap to close (dimmer).
    /// - Auto-resolves serialized fields if unlinked in inspector.
    /// </summary>
    public class PopupComment : MonoBehaviour
    {
        public static PopupComment Instance { get; private set; }

        [Header("Root & Headers")]
        [SerializeField] private GameObject popupRoot;
        [SerializeField] private RectTransform header;
        [SerializeField] private Button closeButton;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private GameObject headerDivider;

        [Header("Dimmer Background")]
        [SerializeField] private Button dimmerButton;

        [Header("Comments List")]
        [SerializeField] private ScrollRect scrollRect;
        [SerializeField] private RectTransform commentsContainer;
        [SerializeField] private CommentItemCell commentItemPrefab;
        [SerializeField] private GameObject emptyStateObject;

        [Header("Input Bar")]
        [SerializeField] private RectTransform inputBar;
        [SerializeField] private TMP_InputField commentInputField;
        [SerializeField] private Button sendButton;
        [SerializeField] private GameObject inputBarDivider;

        [Header("Loading")]
        [SerializeField] private GameObject loadingOverlay;

        private FeedItemDto _currentFeedItem;
        private Action<int, CommentDto> _onCommentAdded;
        private readonly List<CommentItemCell> _spawnedCells = new();
        private INewsFeedService _service;
        private bool _isLoadingComments = false;
        private bool _isInputFocused = false;

        private void Awake()
        {
            if (Instance == null) Instance = this;

            AutoResolveReferences();
            if (emptyStateObject != null)
            {
                emptyStateObject.SetActive(false);
                var emptyText = emptyStateObject.GetComponentInChildren<TMP_Text>(true);
                if (emptyText != null)
                {
                    var emptyLoc = LocalizedText.GetOrAdd(emptyText);
                    if (emptyLoc != null)
                    {
                        emptyLoc.SetText("newsfeed_comment_empty", TextCaseOption.UpperFirst);
                    }
                    else
                    {
                        emptyText.text = LocalizationService.Format("newsfeed_comment_empty", TextCaseOption.UpperFirst);
                    }
                }
            }
            if (loadingOverlay != null) loadingOverlay.SetActive(false);

            closeButton?.onClick.AddListener(() =>
            {
                VibrationHelper.Vibrate();
                Hide();
            });

            SetupSendButton();
            SetupInputField();

            // Ensure no popup animator or scale animation affects this popup or its bg
            var animators = GetComponents<MonoBehaviour>();
            foreach (var a in animators)
            {
                if (a != null && a.GetType().Name == "PopupAnimator")
                {
                    Destroy(a);
                }
            }

            // Tap background (dimmer) to close
            if (dimmerButton != null)
            {
                dimmerButton.transform.localScale = Vector3.one;
                dimmerButton.onClick.AddListener(() =>
                {
                    Utilities.VibrationHelper.Vibrate();
                    Hide();
                });
            }
            else
            {
                var bgTrans = transform.Find("Bg") ?? transform.Find("Dimmer");
                if (bgTrans != null)
                {
                    bgTrans.localScale = Vector3.one;
                    var bgBtn = bgTrans.GetComponent<Button>();
                    if (bgBtn == null) bgBtn = bgTrans.gameObject.AddComponent<Button>();
                    bgBtn.onClick.AddListener(() =>
                    {
                        Utilities.VibrationHelper.Vibrate();
                        Hide();
                    });
                }
            }
            if (popupRoot != null) popupRoot.transform.localScale = Vector3.one;
            transform.localScale = Vector3.one;
        }

        private void SetupSendButton()
        {
            if (sendButton == null) return;

            var pointerHandler = sendButton.gameObject.GetComponent<PointerDownForwarder>();
            if (pointerHandler == null) pointerHandler = sendButton.gameObject.AddComponent<PointerDownForwarder>();
            pointerHandler.onPointerDown = OnSendTriggered;

            sendButton.onClick.RemoveAllListeners();
            sendButton.onClick.AddListener(OnSendTriggered);
        }

        private void SetupInputField()
        {
            if (commentInputField == null) return;

            // Xóa bất kỳ PointerDownForwarder nào bị gán nhầm lên commentInputField
            // để TMP_InputField tự nhận OnPointerDown và mở bàn phím ảo
            var existingForwarder = commentInputField.GetComponent<PointerDownForwarder>();
            if (existingForwarder != null)
            {
                Destroy(existingForwarder);
            }

            commentInputField.onSubmit.RemoveAllListeners();
            commentInputField.onSubmit.AddListener(_ => OnSendTriggered());

            commentInputField.onSelect.RemoveAllListeners();
            commentInputField.onSelect.AddListener(OnInputSelected);

            commentInputField.onDeselect.RemoveAllListeners();
            commentInputField.onDeselect.AddListener(OnInputDeselected);

            commentInputField.onValueChanged.RemoveAllListeners();
            commentInputField.onValueChanged.AddListener(OnInputValueChanged);

            InputFieldHelper.ConfigureVisibleCaret(commentInputField);
        }

        private void OnSendTriggered()
        {
            if (sendButton == null || !sendButton.interactable) return;
            if (_isSendingComment) return;

            string text = commentInputField != null ? commentInputField.text.Trim() : string.Empty;
            if (string.IsNullOrEmpty(text)) return;

            VibrationHelper.Vibrate();
            SendComment().Forget();
        }

        private void OnInputSelected(string _)
        {
            _isInputFocused = true;
            SetPlaceholderVisible(false);
            if (commentInputField != null && !commentInputField.isFocused)
            {
                commentInputField.ActivateInputField();
            }
        }

        private void OnInputDeselected(string value)
        {
            _isInputFocused = false;
            SetPlaceholderVisible(string.IsNullOrEmpty(commentInputField != null ? commentInputField.text : value));
        }

        private void OnInputValueChanged(string value)
        {
            if (_isInputFocused || !string.IsNullOrEmpty(value))
            {
                SetPlaceholderVisible(false);
            }
            else
            {
                SetPlaceholderVisible(true);
            }
        }

        private Color _placeholderDefaultColor = Color.white;
        private bool _hasCachedPlaceholderColor = false;

        private void SetPlaceholderVisible(bool visible)
        {
            if (commentInputField == null || commentInputField.placeholder == null) return;

            if (!_hasCachedPlaceholderColor && commentInputField.placeholder is Graphic g)
            {
                _placeholderDefaultColor = g.color;
                _hasCachedPlaceholderColor = true;
            }

            commentInputField.placeholder.gameObject.SetActive(visible);

            if (commentInputField.placeholder is Graphic graphic)
            {
                var col = _placeholderDefaultColor;
                col.a = visible ? _placeholderDefaultColor.a : 0f;
                graphic.color = col;
            }
        }

        private void AutoResolveReferences()
        {
            if (popupRoot == null)
            {
                var pr = transform.Find("PopupRoot");
                popupRoot = pr != null ? pr.gameObject : gameObject;
            }

            if (closeButton == null)
            {
                closeButton = transform.Find("PopupRoot/Header/CloseButton")?.GetComponent<Button>()
                           ?? transform.Find("Header/CloseButton")?.GetComponent<Button>()
                           ?? GetComponentInChildren<Button>(true);
            }

            if (titleText == null)
            {
                titleText = transform.Find("PopupRoot/Header/Text (TMP)")?.GetComponent<TMP_Text>()
                         ?? transform.Find("PopupRoot/Header/Text")?.GetComponent<TMP_Text>()
                         ?? transform.Find("PopupRoot/Header/Title")?.GetComponent<TMP_Text>();
            }

            if (scrollRect == null)
            {
                scrollRect = GetComponentInChildren<ScrollRect>(true);
            }

            if (commentsContainer == null && scrollRect != null)
            {
                commentsContainer = scrollRect.content;
            }

            if (commentItemPrefab == null)
            {
                commentItemPrefab = Resources.Load<CommentItemCell>("Prefabs/NewsFeed/CommentItemCell");
            }

            if (emptyStateObject == null)
            {
                emptyStateObject = transform.Find("PopupRoot/ScrollView/EmptyState")?.gameObject
                                ?? transform.Find("PopupRoot/EmptyState")?.gameObject;
            }

            if (commentInputField == null)
            {
                commentInputField = GetComponentInChildren<TMP_InputField>(true);
            }
            if (commentInputField != null)
            {
                commentInputField.characterLimit = 300;
                commentInputField.shouldHideMobileInput = true;

                if (commentInputField.placeholder is Graphic phGraphic)
                    phGraphic.raycastTarget = false;
                if (commentInputField.textComponent != null)
                    commentInputField.textComponent.raycastTarget = false;
            }

            if (sendButton == null)
            {
                sendButton = transform.Find("PopupRoot/InputBar/SendButton")?.GetComponent<Button>()
                          ?? transform.Find("InputBar/SendButton")?.GetComponent<Button>();
            }

            if (dimmerButton == null)
            {
                dimmerButton = transform.Find("Bg")?.GetComponent<Button>()
                            ?? transform.Find("Dimmer")?.GetComponent<Button>();
            }

            if (header == null)
            {
                header = (transform.Find("PopupRoot/Header") ?? transform.Find("Header")) as RectTransform;
            }

            if (inputBar == null)
            {
                inputBar = (transform.Find("PopupRoot/InputBar") ?? transform.Find("InputBar")) as RectTransform;
            }

            if (loadingOverlay == null)
            {
                var overlayTrans = transform.Find("PopupRoot/ScrollView/Viewport/LoadingOverlay")
                                ?? transform.Find("PopupRoot/LoadingOverlay")
                                ?? transform.Find("LoadingOverlay");
                if (overlayTrans == null)
                {
                    var allTransforms = GetComponentsInChildren<Transform>(true);
                    foreach (var t in allTransforms)
                    {
                        if (t.name == "LoadingOverlay")
                        {
                            overlayTrans = t;
                            break;
                        }
                    }
                }
                if (overlayTrans != null)
                {
                    loadingOverlay = overlayTrans.gameObject;
                }
            }

            EnsureDividers();

            // Setup EmptyState at top of ScrollView with "Be the first to comment!"
            if (emptyStateObject != null)
            {
                emptyStateObject.SetActive(false);
                var emptyRt = emptyStateObject.GetComponent<RectTransform>();
                if (emptyRt != null)
                {
                    emptyRt.anchorMin = new Vector2(0f, 1f);
                    emptyRt.anchorMax = new Vector2(1f, 1f);
                    emptyRt.pivot = new Vector2(0.5f, 1f);
                    emptyRt.anchoredPosition = new Vector2(0f, -30f);
                    emptyRt.sizeDelta = new Vector2(0f, 60f);
                }

                var emptyText = emptyStateObject.GetComponentInChildren<TMP_Text>(true);
                if (emptyText != null)
                {
                    var rt = emptyText.rectTransform;
                    rt.anchorMin = Vector2.zero;
                    rt.anchorMax = Vector2.one;
                    rt.sizeDelta = Vector2.zero;
                    rt.anchoredPosition = Vector2.zero;
                    emptyText.alignment = TextAlignmentOptions.Center;
                }
            }
        }

        private float GetSafeAreaBottomCanvas()
        {
            if (Screen.safeArea.y <= 0f) return 0f;
            if (_parentCanvas == null) _parentCanvas = GetComponentInParent<Canvas>();
            float scaleFactor = _parentCanvas != null && _parentCanvas.scaleFactor > 0f ? _parentCanvas.scaleFactor : 1f;
            return Screen.safeArea.y / scaleFactor;
        }

        private void UpdateInputBarLayout()
        {
            Transform inputBarTrans = inputBar != null ? inputBar : (transform.Find("PopupRoot/InputBar") ?? transform.Find("InputBar"));
            if (inputBarTrans == null) return;

            float safeAreaBottom = GetSafeAreaBottomCanvas();
            float inputBarHeight = 150f + safeAreaBottom;

            var inputBarRt = inputBarTrans.GetComponent<RectTransform>();
            if (inputBarRt != null)
            {
                inputBarRt.anchorMin = new Vector2(0f, 0f);
                inputBarRt.anchorMax = new Vector2(1f, 0f);
                inputBarRt.pivot = new Vector2(0.5f, 0f);
                inputBarRt.anchoredPosition = Vector2.zero;
                inputBarRt.sizeDelta = new Vector2(0f, inputBarHeight);
            }

            var hlg = inputBarTrans.GetComponent<HorizontalLayoutGroup>();
            if (hlg != null)
            {
                int horizPad = safeAreaBottom > 0f ? 32 : 24;
                int bottomPad = Mathf.RoundToInt(25f + safeAreaBottom);
                hlg.padding = new RectOffset(horizPad, horizPad, 25, bottomPad);
                hlg.spacing = 16f;
                hlg.childAlignment = TextAnchor.MiddleCenter;
                hlg.childControlWidth = true;
                hlg.childControlHeight = false;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = false;
            }
        }

        private void EnsureDividers()
        {
            // 1. Header black divider line under close button and title
            Transform headerTrans = header != null ? header : (transform.Find("PopupRoot/Header") ?? transform.Find("Header"));
            if (headerTrans != null)
            {
                if (headerDivider == null)
                {
                    var existing = headerTrans.Find("Divider") ?? headerTrans.Find("HeaderDivider");
                    if (existing != null) headerDivider = existing.gameObject;
                }

                if (headerDivider == null)
                {
                    var divGo = new GameObject("Divider", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                    divGo.transform.SetParent(headerTrans, false);
                    headerDivider = divGo;
                }

                if (headerDivider != null)
                {
                    var img = headerDivider.GetComponent<Image>();
                    if (img != null)
                    {
                        img.color = Color.black;
                        img.raycastTarget = false;
                    }

                    var rt = headerDivider.GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        rt.anchorMin = new Vector2(0f, 0f);
                        rt.anchorMax = new Vector2(1f, 0f);
                        rt.pivot = new Vector2(0.5f, 0f);
                        rt.anchoredPosition = Vector2.zero;
                        rt.sizeDelta = new Vector2(0f, 3f);
                    }
                    headerDivider.SetActive(true);
                }
            }

            // 2. InputBar: increase height and add black divider line above it
            UpdateInputBarLayout();
            Transform inputBarTrans = inputBar != null ? inputBar : (transform.Find("PopupRoot/InputBar") ?? transform.Find("InputBar"));
            if (inputBarTrans != null)
            {

                if (commentInputField != null)
                {
                    var le = commentInputField.GetComponent<LayoutElement>();
                    if (le == null) le = commentInputField.gameObject.AddComponent<LayoutElement>();
                    le.minWidth = 100f;
                    le.flexibleWidth = 1f;
                    le.preferredWidth = -1f;
                }

                if (sendButton != null)
                {
                    var le = sendButton.GetComponent<LayoutElement>();
                    if (le == null) le = sendButton.gameObject.AddComponent<LayoutElement>();
                    le.minWidth = 64f;
                    le.preferredWidth = 64f;
                    le.flexibleWidth = 0f;
                    le.minHeight = 64f;
                    le.preferredHeight = 64f;
                    le.flexibleHeight = 0f;

                    sendButton.gameObject.SetActive(true);
                    var srt = sendButton.GetComponent<RectTransform>();
                    if (srt != null)
                    {
                        srt.sizeDelta = new Vector2(64f, 64f);
                    }
                }

                if (inputBarDivider == null)
                {
                    var existing = inputBarTrans.Find("Divider") ?? inputBarTrans.Find("InputBarDivider");
                    if (existing != null) inputBarDivider = existing.gameObject;
                }

                if (inputBarDivider == null)
                {
                    var divGo = new GameObject("Divider", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
                    divGo.transform.SetParent(inputBarTrans, false);
                    inputBarDivider = divGo;
                }

                if (inputBarDivider != null)
                {
                    var le = inputBarDivider.GetComponent<LayoutElement>();
                    if (le == null) le = inputBarDivider.AddComponent<LayoutElement>();
                    le.ignoreLayout = true;

                    var img = inputBarDivider.GetComponent<Image>();
                    if (img != null)
                    {
                        img.color = Color.black;
                        img.raycastTarget = false;
                    }

                    var rt = inputBarDivider.GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        rt.anchorMin = new Vector2(0f, 1f);
                        rt.anchorMax = new Vector2(1f, 1f);
                        rt.pivot = new Vector2(0.5f, 1f);
                        rt.anchoredPosition = Vector2.zero;
                        rt.sizeDelta = new Vector2(0f, 3f);
                    }
                    inputBarDivider.SetActive(true);
                }
            }

            // 3. ScrollView bounds & physics: đồng bộ thông số cuộn mượt mà giống hệt outer feed (NewsFeedSceneManager)
            if (scrollRect != null)
            {
                scrollRect.horizontal = false;
                scrollRect.vertical = true;
                scrollRect.movementType = ScrollRect.MovementType.Elastic;
                scrollRect.elasticity = 0.1f;
                scrollRect.inertia = true;
                scrollRect.decelerationRate = 0.135f;
                scrollRect.scrollSensitivity = 25f;

                var srt = scrollRect.GetComponent<RectTransform>();
                if (srt != null)
                {
                    srt.anchorMin = new Vector2(0f, 0f);
                    srt.anchorMax = new Vector2(1f, 1f);
                    srt.pivot = new Vector2(0.5f, 0.5f);
                    srt.anchoredPosition = new Vector2(0f, 18.5f);
                    srt.sizeDelta = new Vector2(0f, -263f);
                }

                // Đảm bảo Viewport luôn hứng Raycast để cuộn mượt mà mọi vị trí (kể cả khoảng trống giữa các comment)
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

            // 4. Configure commentsContainer (Content)
            if (commentsContainer != null)
            {
                commentsContainer.anchorMin = new Vector2(0f, 1f);
                commentsContainer.anchorMax = new Vector2(1f, 1f);
                commentsContainer.pivot = new Vector2(0.5f, 1f);
                commentsContainer.anchoredPosition = Vector2.zero;

                var vlg = commentsContainer.GetComponent<VerticalLayoutGroup>();
                if (vlg != null)
                {
                    vlg.childAlignment = TextAnchor.UpperLeft;
                    vlg.childControlWidth = true;
                    vlg.childControlHeight = false;
                    vlg.childForceExpandWidth = true;
                    vlg.childForceExpandHeight = false;
                    vlg.padding = new RectOffset(16, 16, 16, 30);
                    vlg.spacing = 16f;
                }

                var csf = commentsContainer.GetComponent<ContentSizeFitter>();
                if (csf == null) csf = commentsContainer.gameObject.AddComponent<ContentSizeFitter>();
                csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            }
        }

        private RectTransform _popupRootRect;
        private Canvas _parentCanvas;
        private float _currentOffsetY = 0f;
        private float _baseBannerOffset = 0f;
        private bool _wasKeyboardOpen = false;

        private void Update()
        {
            UpdateKeyboardAndBannerOffset();
        }

        private float GetKeyboardHeightPx()
        {
            float height = 0f;

#if UNITY_ANDROID && !UNITY_EDITOR
            // 1. Kiểm tra qua SpiroActivity WindowInsetsCompat IME
            try
            {
                using (var actClass = new AndroidJavaClass("network.spiro.SpiroActivity"))
                {
                    int h = actClass.CallStatic<int>("getKeyboardHeight");
                    if (h > 0) return (float)h;
                }
            }
            catch { }

            // 2. Fallback: DecorView getWindowVisibleDisplayFrame
            try
            {
                using (var unityClass = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                {
                    using (var activity = unityClass.GetStatic<AndroidJavaObject>("currentActivity"))
                    {
                        if (activity != null)
                        {
                            using (var window = activity.Call<AndroidJavaObject>("getWindow"))
                            {
                                using (var decorView = window.Call<AndroidJavaObject>("getDecorView"))
                                {
                                    using (var rect = new AndroidJavaObject("android.graphics.Rect"))
                                    {
                                        decorView.Call("getWindowVisibleDisplayFrame", rect);
                                        int decorHeight = decorView.Call<int>("getHeight");
                                        int bottom = rect.Get<int>("bottom");
                                        int diff = decorHeight - bottom;
                                        if (diff > Screen.height * 0.15f)
                                        {
                                            return (float)diff;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
#elif UNITY_IOS && !UNITY_EDITOR
            if (TouchScreenKeyboard.visible || TouchScreenKeyboard.area.height > 0f)
            {
                height = TouchScreenKeyboard.area.height;
                if (height > 0f) return height;
            }
#endif

            if (TouchScreenKeyboard.visible && TouchScreenKeyboard.area.height > 0f)
            {
                return TouchScreenKeyboard.area.height;
            }

            // 3. Fallback khi inputField đang focused (cả Editor lẫn khi native đang trượt lên)
            if (commentInputField != null && commentInputField.isFocused)
            {
                return Screen.height * 0.38f;
            }

            return 0f;
        }

        private void UpdateKeyboardAndBannerOffset()
        {
            if (popupRoot == null) return;
            if (_popupRootRect == null) _popupRootRect = popupRoot.GetComponent<RectTransform>();
            if (_popupRootRect == null) return;

            // Đảm bảo placeholder luôn ẩn khi inputField đang focused
            if (commentInputField != null && commentInputField.isFocused)
            {
                _isInputFocused = true;
                SetPlaceholderVisible(false);
            }

            float targetOffset = _baseBannerOffset;

            // Kiểm tra chiều cao bàn phím ảo trên mobile / editor khi đang mở
            float keyboardHeightPx = GetKeyboardHeightPx();

            // Nếu bàn phím vừa đóng trên thiết bị native (người dùng bấm nút Back Android), tự động hủy focus input
            if (_wasKeyboardOpen && keyboardHeightPx <= 0f)
            {
                _wasKeyboardOpen = false;
                _isInputFocused = false;
                if (commentInputField != null)
                {
                    if (commentInputField.isFocused)
                    {
                        commentInputField.DeactivateInputField();
                    }
                    SetPlaceholderVisible(string.IsNullOrEmpty(commentInputField.text));
                }
                if (EventSystem.current != null && !EventSystem.current.alreadySelecting)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }
            }
            else if (keyboardHeightPx > 0f)
            {
                _wasKeyboardOpen = true;
            }

            if (keyboardHeightPx > 0f)
            {
                if (_parentCanvas == null) _parentCanvas = GetComponentInParent<Canvas>();
                float scaleFactor = _parentCanvas != null && _parentCanvas.scaleFactor > 0f ? _parentCanvas.scaleFactor : 1f;
                float keyboardHeightCanvas = keyboardHeightPx / scaleFactor;
                targetOffset = Mathf.Max(targetOffset, keyboardHeightCanvas);
            }

            // Trượt mượt mà (smooth glide) theo độ cao bàn phím
            if (Mathf.Abs(_currentOffsetY - targetOffset) > 0.5f)
            {
                _currentOffsetY = Mathf.MoveTowards(_currentOffsetY, targetOffset, Time.unscaledDeltaTime * 4000f);
                _popupRootRect.anchoredPosition = new Vector2(_popupRootRect.anchoredPosition.x, _currentOffsetY);
            }
            else if (_currentOffsetY != targetOffset)
            {
                _currentOffsetY = targetOffset;
                _popupRootRect.anchoredPosition = new Vector2(_popupRootRect.anchoredPosition.x, _currentOffsetY);
            }
        }

        private void OnEnable()
        {
            if (AdsManager.Instance != null)
            {
                AdsManager.OnBannerVisibilityChanged += OnBannerVisibilityChanged;
            }
            SyncBannerOffset();
        }

        private void OnDisable()
        {
            TouchScreenKeyboard.hideInput = true;

            if (AdsManager.Instance != null)
            {
                AdsManager.OnBannerVisibilityChanged -= OnBannerVisibilityChanged;
            }
            ResetBannerOffset();
        }

        private void SyncBannerOffset()
        {
            bool visible = AdsManager.Instance?.IsBannerVisible ?? false;
            float bannerHeight = visible ? (AdsManager.Instance?.BannerHeightInPixels ?? 0f) : 0f;
            OnBannerVisibilityChanged(visible, bannerHeight);
        }

        private void OnBannerVisibilityChanged(bool visible, float bannerHeightPx)
        {
            if (popupRoot == null) return;
            if (_popupRootRect == null) _popupRootRect = popupRoot.GetComponent<RectTransform>();
            if (_popupRootRect == null) return;

            if (!visible)
            {
                _baseBannerOffset = 0f;
                return;
            }

            var canvas = GetComponentInParent<Canvas>();
            float scaleFactor = canvas != null && canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;

#if UNITY_EDITOR
            if (TryGetEditorStubBannerHeightPx(out float stubHeightPx))
            {
                _baseBannerOffset = (stubHeightPx + Screen.safeArea.y) / scaleFactor;
                return;
            }
#endif

            float density = MaxSdkUtils.GetScreenDensity();
            float screenWidthDp = Screen.width / density;
            float adaptiveHeightDp = MaxSdkUtils.GetAdaptiveBannerHeight(screenWidthDp);
            float resolvedHeightPx = (adaptiveHeightDp > 0f) ? adaptiveHeightDp * density : (bannerHeightPx > 0f ? bannerHeightPx : 100f);
            float totalOffsetPx = resolvedHeightPx + Screen.safeArea.y;
            _baseBannerOffset = totalOffsetPx / scaleFactor;
        }

        private void ResetBannerOffset()
        {
            _baseBannerOffset = 0f;
            _currentOffsetY = 0f;
            if (_popupRootRect != null)
            {
                _popupRootRect.anchoredPosition = new Vector2(_popupRootRect.anchoredPosition.x, 0f);
            }
        }

#if UNITY_EDITOR
        private static bool TryGetEditorStubBannerHeightPx(out float heightPx)
        {
            heightPx = 0f;
            var canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var c in canvases)
            {
                var go = c.gameObject;
                if (go.activeInHierarchy && go.name.StartsWith("BannerBottom", StringComparison.Ordinal))
                {
                    foreach (Transform child in go.transform)
                    {
                        if (child is RectTransform rt)
                        {
                            var corners = new Vector3[4];
                            rt.GetWorldCorners(corners);
                            heightPx = corners[1].y - corners[0].y;
                            return heightPx > 0f;
                        }
                    }
                }
            }
            return false;
        }
#endif

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void SetService(INewsFeedService service)
        {
            _service = service;
        }

        /// <summary>
        /// Opens the comment popup for a specific feed item.
        /// </summary>
        /// <param name="feedItem">The feed item being commented on.</param>
        /// <param name="onCommentAdded">Callback when a comment is posted (totalComments, newComment).</param>
        public void Show(FeedItemDto feedItem, Action<int, CommentDto> onCommentAdded = null)
        {
            _currentFeedItem = feedItem;
            _onCommentAdded = onCommentAdded;

            if (_currentFeedItem == null)
            {
                Hide();
                return;
            }

            if (_service == null)
            {
                _service = NewsFeedSceneManager.Service;
            }

            bool canComment = CanCommentOnCurrentItem();

            // Ẩn/hiện thanh nhập InputBar tùy theo quyền bình luận / quan hệ bạn bè
            Transform inputBarTrans = inputBar != null ? inputBar : (transform.Find("PopupRoot/InputBar") ?? transform.Find("InputBar"));
            if (inputBarTrans != null)
            {
                inputBarTrans.gameObject.SetActive(canComment);
            }

            if (canComment)
            {
                if (commentInputField != null)
                {
                    commentInputField.interactable = true;
                    commentInputField.text = string.Empty;
                }
                _isInputFocused = false;
                SetPlaceholderVisible(true);

                if (sendButton != null)
                {
                    sendButton.interactable = true;
                    sendButton.gameObject.SetActive(true);
                }
            }
            else
            {
                _isInputFocused = false;
                if (commentInputField != null)
                {
                    commentInputField.text = string.Empty;
                }
            }

            UpdateInputBarLayout();
            AdjustScrollViewLayout(canComment);

            // Ẩn empty state ban đầu khi vừa mở popup
            if (emptyStateObject != null)
            {
                emptyStateObject.SetActive(false);
            }

            // Hiển thị loading overlay trong thời gian load dữ liệu từ server khi chưa có items
            bool hasLoadedComments = _currentFeedItem.comments != null && _currentFeedItem.comments.Count > 0;
            if (!hasLoadedComments)
            {
                if (loadingOverlay != null)
                {
                    loadingOverlay.SetActive(true);
                    loadingOverlay.transform.SetAsLastSibling();
                }
            }
            else
            {
                if (loadingOverlay != null)
                {
                    loadingOverlay.SetActive(false);
                }
            }

            _isLoadingComments = true;
            RebuildCommentsList(canComment);

            // Fetch comments from service
            LoadCommentsAsync(_currentFeedItem.postId).Forget();

            // Ensure parent and popup root are active immediately without any scale/fade animation
            transform.localScale = Vector3.one;
            if (dimmerButton != null)
            {
                dimmerButton.transform.localScale = Vector3.one;
            }
            else
            {
                var bgTrans = transform.Find("Bg") ?? transform.Find("Dimmer");
                if (bgTrans != null) bgTrans.localScale = Vector3.one;
            }

            if (popupRoot != null)
            {
                popupRoot.transform.localScale = Vector3.one;
                popupRoot.SetActive(true);
            }
            gameObject.SetActive(true);
            transform.SetAsLastSibling();

            if (canComment)
            {
                if (inputBar != null)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(inputBar);
                }
                else if (inputBarTrans is RectTransform ibRt)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(ibRt);
                }
            }

            SyncBannerOffset();
            ScrollToTop();
        }

        private void OnRectTransformDimensionsChange()
        {
            if (gameObject.activeInHierarchy && _currentFeedItem != null)
            {
                UpdateInputBarLayout();
                AdjustScrollViewLayout(CanCommentOnCurrentItem());
            }
        }

        private void AdjustScrollViewLayout(bool canComment)
        {
            if (scrollRect == null) return;
            var srt = scrollRect.GetComponent<RectTransform>();
            if (srt == null) return;

            float safeAreaBottom = GetSafeAreaBottomCanvas();

            if (canComment)
            {
                // Có InputBar: để chừa khoảng trống cho header (113px) và inputBar (150px + safeAreaBottom)
                srt.anchorMin = new Vector2(0f, 0f);
                srt.anchorMax = new Vector2(1f, 1f);
                srt.pivot = new Vector2(0.5f, 0.5f);
                srt.anchoredPosition = new Vector2(0f, 18.5f + safeAreaBottom * 0.5f);
                srt.sizeDelta = new Vector2(0f, -263f - safeAreaBottom);
            }
            else
            {
                // Ẩn InputBar: mở rộng ScrollView xuống sát đáy popup (chừa padding đáy 24px + safeAreaBottom)
                srt.anchorMin = new Vector2(0f, 0f);
                srt.anchorMax = new Vector2(1f, 1f);
                srt.pivot = new Vector2(0.5f, 0.5f);
                srt.anchoredPosition = new Vector2(0f, -44.5f + safeAreaBottom * 0.5f);
                srt.sizeDelta = new Vector2(0f, -137f - safeAreaBottom);
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(srt);
        }

        public void Hide()
        {
            _isInputFocused = false;
            if (commentInputField != null)
            {
                commentInputField.DeactivateInputField();
            }
            SetPlaceholderVisible(true);

            if (EventSystem.current != null && !EventSystem.current.alreadySelecting)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }

            TouchScreenKeyboard.hideInput = true;
            ResetBannerOffset();

            if (loadingOverlay != null)
            {
                loadingOverlay.SetActive(false);
            }

            if (popupRoot != null)
            {
                popupRoot.SetActive(false);
            }

            gameObject.SetActive(false);
            PopupManager.Instance?.Hide(PopupManager.CommentPopup);
        }

        private bool CanCommentOnCurrentItem()
        {
            if (_currentFeedItem == null) return false;
            if (_currentFeedItem.isPrivate) return false;

            // 1. Tự comment vào bài của chính mình
            if (_currentFeedItem.isMine) return true;
            string myGuestName = UserService.Instance?.GetGuestName();
            if (!string.IsNullOrEmpty(myGuestName) && _currentFeedItem.author != null && _currentFeedItem.author.guestName == myGuestName)
                return true;

            // 2. canComment được server xác nhận
            if (_currentFeedItem.canComment) return true;

            // 3. Bài viết của bạn bè (mutual follow: is_following && is_follow_me)
            if (_currentFeedItem.isFollowing && _currentFeedItem.isFollowMe)
                return true;

            if (_currentFeedItem.author != null)
            {
                if (_currentFeedItem.author.isFriend || NewsFeedFriendHelper.IsFriend(_currentFeedItem.author))
                    return true;
            }

            return false;
        }

        private async UniTaskVoid LoadCommentsAsync(long postId)
        {
            var service = _service ?? NewsFeedSceneManager.Service;
            if (service == null || postId <= 0)
            {
                _isLoadingComments = false;
                if (loadingOverlay != null)
                {
                    loadingOverlay.SetActive(false);
                }
                return;
            }

            try
            {
                var response = await service.GetCommentsPageAsync(postId, null);
                if (_currentFeedItem != null && _currentFeedItem.postId == postId && response != null && response.comments != null)
                {
                    _currentFeedItem.comments = response.comments;
                    _currentFeedItem.commentCount = response.comments.Count;
                }
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[PopupComment] Failed to load comments: {ex.Message}");
            }
            finally
            {
                _isLoadingComments = false;
                if (loadingOverlay != null)
                {
                    loadingOverlay.SetActive(false);
                }
                if (_currentFeedItem != null && _currentFeedItem.postId == postId)
                {
                    RebuildCommentsList(CanCommentOnCurrentItem());
                    ScrollToTop();
                }
            }
        }

        private void RebuildCommentsList(bool canComment = true)
        {
            // Clear existing spawned cells
            foreach (var cell in _spawnedCells)
            {
                if (cell != null) Destroy(cell.gameObject);
            }
            _spawnedCells.Clear();

            var comments = _currentFeedItem?.comments;
            bool hasComments = comments != null && comments.Count > 0;

            // Chỉ hiển thị "Be the first to comment!" khi:
            // 1. Đã kết thúc tải (_isLoadingComments == false)
            // 2. Không có comment nào trong danh sách
            bool shouldShowEmpty = !_isLoadingComments && !hasComments;

            if (emptyStateObject != null)
            {
                emptyStateObject.SetActive(shouldShowEmpty);
                if (shouldShowEmpty)
                {
                    var emptyText = emptyStateObject.GetComponentInChildren<TMP_Text>(true);
                    if (emptyText != null)
                    {
                        var emptyLoc = LocalizedText.GetOrAdd(emptyText);
                        if (emptyLoc != null)
                        {
                            emptyLoc.SetText("newsfeed_comment_empty", TextCaseOption.UpperFirst);
                        }
                        else
                        {
                            emptyText.text = LocalizationService.Format("newsfeed_comment_empty", TextCaseOption.UpperFirst);
                        }
                    }
                }
            }

            if (!hasComments || commentItemPrefab == null || commentsContainer == null) return;

            foreach (var comment in comments)
            {
                var cell = Instantiate(commentItemPrefab, commentsContainer);
                cell.SetData(comment);
                _spawnedCells.Add(cell);
            }

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(commentsContainer);
        }

        private bool _isSendingComment = false;

        private async UniTaskVoid SendComment()
        {
            if (_currentFeedItem == null || _isSendingComment) return;

            string text = commentInputField != null ? commentInputField.text.Trim() : string.Empty;
            if (string.IsNullOrEmpty(text)) return;
            if (text.Length > 300) text = text.Substring(0, 300);

            if (!CanCommentOnCurrentItem())
            {
                EventManager.Instance?.Emit(EventKey.ShowPopupFull, "Only friends can comment on this post.");
                return;
            }

            _isSendingComment = true;
            if (sendButton != null) sendButton.interactable = false;

            // Clear input field và đóng bàn phím ảo ngay lập tức
            _isInputFocused = false;
            if (commentInputField != null)
            {
                commentInputField.text = string.Empty;
                commentInputField.DeactivateInputField();
            }
            SetPlaceholderVisible(true);

            if (EventSystem.current != null && !EventSystem.current.alreadySelecting)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
            TouchScreenKeyboard.hideInput = true;

            // Optimistic UI: create local comment with current player's avatar
            string myGuestName = UserService.Instance?.GetGuestName() ?? "guest_me";
            string myUserName = UserService.Instance?.GetUserName() ?? "You";
            string myAvatar = AvatarManager.Instance != null ? AvatarManager.Instance.GetData().ToServerString() : "";
            var myAuthor = new FeedUserDto(myGuestName, myUserName, myAvatar);
            var optimisticComment = new CommentDto(
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                myAuthor,
                text,
                DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                isMine: true
            );

            // Append to data
            _currentFeedItem.comments ??= new List<CommentDto>();
            _currentFeedItem.comments.Insert(0, optimisticComment);
            _currentFeedItem.commentCount = _currentFeedItem.comments.Count;

            RebuildCommentsList(true);
            ScrollToTop();

            // Notify outer card
            _onCommentAdded?.Invoke(_currentFeedItem.commentCount, optimisticComment);

            // Asynchronously dispatch to service/server
            var service = _service ?? NewsFeedSceneManager.Service;
            if (service != null)
            {
                try
                {
                    var resultData = await service.PostCommentAsync(_currentFeedItem.postId, text);
                    if (resultData != null && resultData.comment != null)
                    {
                        optimisticComment.commentId = resultData.comment.commentId;
                        _currentFeedItem.commentCount = resultData.commentCount;
                        _onCommentAdded?.Invoke(_currentFeedItem.commentCount, resultData.comment);
                    }
                    else
                    {
                        // Giữ nguyên text trong ô nhập nếu gửi thất bại
                        if (commentInputField != null)
                        {
                            commentInputField.text = text;
                            SetPlaceholderVisible(false);
                        }
                        _currentFeedItem.comments.Remove(optimisticComment);
                        _currentFeedItem.commentCount = _currentFeedItem.comments.Count;
                        RebuildCommentsList(CanCommentOnCurrentItem());
                        EventManager.Instance?.Emit(EventKey.ShowPopupFull, "Unable to post comment. Please check your content.");
                    }
                }
                catch (Exception ex)
                {
                    LogManager.LogWarning($"[PopupComment] Failed to post comment: {ex.Message}");
                    if (commentInputField != null)
                    {
                        commentInputField.text = text;
                        SetPlaceholderVisible(false);
                    }
                    _currentFeedItem.comments.Remove(optimisticComment);
                    _currentFeedItem.commentCount = _currentFeedItem.comments.Count;
                    RebuildCommentsList(CanCommentOnCurrentItem());
                    EventManager.Instance?.Emit(EventKey.ShowPopupFull, "Failed to post comment.");
                }
            }

            _isSendingComment = false;
            if (sendButton != null) sendButton.interactable = CanCommentOnCurrentItem();
        }

        private void ScrollToTop()
        {
            if (scrollRect != null)
            {
                Canvas.ForceUpdateCanvases();
                scrollRect.velocity = Vector2.zero;
                scrollRect.verticalNormalizedPosition = 1f;
                if (scrollRect.content != null)
                {
                    var pos = scrollRect.content.anchoredPosition;
                    pos.y = 0f;
                    scrollRect.content.anchoredPosition = pos;
                }
            }
        }
    }

    /// <summary>
    /// Lightweight pointer-down forwarder to ensure immediate tap handling on mobile without EventTrigger interface bloat.
    /// </summary>
    internal class PointerDownForwarder : MonoBehaviour, IPointerDownHandler
    {
        public Action onPointerDown;

        public void OnPointerDown(PointerEventData eventData)
        {
            onPointerDown?.Invoke();
        }
    }
}
