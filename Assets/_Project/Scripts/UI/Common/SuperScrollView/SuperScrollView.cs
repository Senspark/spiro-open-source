using System;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace Spiro.UI.Common.SuperScrollView
{
    /// <summary>
    /// Scroll direction
    /// </summary>
    public enum ScrollDirection
    {
        Vertical,
        Horizontal
    }

    /// <summary>
    /// Main controller for super scroll view with recyclable items,
    /// dynamic height calculation, and infinite pagination.
    /// </summary>
    [RequireComponent(typeof(ScrollRect))]
    public class SuperScrollView : MonoBehaviour, ISuperScrollView
    {
        [Header("Settings")]
        [SerializeField] private ScrollDirection direction = ScrollDirection.Vertical;
        [SerializeField] private float itemSpacing = 0f;
        [SerializeField] private float itemPadding = 0f;
        [SerializeField] private float contentPaddingStart = 20f; // Top for vertical, Left for horizontal
        [SerializeField] private float contentPaddingEnd = 100f;  // Bottom for vertical, Right for horizontal

        [Header("Infinite Pagination")]
        [Tooltip("Khoảng cách tính bằng pixel tới đáy danh sách để kích hoạt OnNearBottom")]
        [SerializeField] private float nearBottomThreshold = 300f;
        [Tooltip("Ngưỡng normalizedPosition (0.0 đáy -> 1.0 đỉnh) để kích hoạt OnNearBottom")]
        [SerializeField] private float nearBottomNormalizedThreshold = 0.15f;

        // Components
        private ScrollRect _scrollRect;
        private RectTransform _content;
        private RectTransform _viewport;
        private SuperScrollViewItem _itemPrefab;

        // Pool and items
        private IObjectPooling<SuperScrollViewItem> _itemPool;
        private readonly List<SuperScrollViewItem> _visibleItems = new List<SuperScrollViewItem>();

        // Data
        private System.Collections.IList _dataList;

        // Positioning
        private float _contentSize;
        private float _viewportSize;
        private readonly Dictionary<int, float> _itemPositions = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _itemSizes = new Dictionary<int, float>();

        // Callbacks
        public Action<int> OnScrollToIndex;
        public Action OnNearBottom;
        private bool _nearBottomTriggered = false;

        // Properties
        public ScrollRect ScrollRect => _scrollRect;
        public int TotalItemCount => _dataList?.Count ?? 0;
        public bool IsVertical => direction == ScrollDirection.Vertical;
        public RectTransform Content => _content;
        public RectTransform Viewport => _viewport;
        public float ItemSpacing => itemSpacing;

        private void EnsureComponents()
        {
            if (_scrollRect == null) _scrollRect = GetComponent<ScrollRect>();
            if (_scrollRect != null)
            {
                if (_content == null) _content = _scrollRect.content;
                if (_viewport == null) _viewport = _scrollRect.viewport;
            }
        }

        private void Awake()
        {
            EnsureComponents();

            // Đảm bảo không bị xung đột layout với ContentSizeFitter hay LayoutGroup cũ trên Content
            if (_content != null)
            {
                var csf = _content.GetComponent<ContentSizeFitter>();
                if (csf != null) Destroy(csf);

                var vlg = _content.GetComponent<VerticalLayoutGroup>();
                if (vlg != null) Destroy(vlg);

                var hlg = _content.GetComponent<HorizontalLayoutGroup>();
                if (hlg != null) Destroy(hlg);
            }

            // Setup scroll rect based on direction
            if (IsVertical)
            {
                _scrollRect.vertical = true;
                _scrollRect.horizontal = false;
            }
            else
            {
                _scrollRect.vertical = false;
                _scrollRect.horizontal = true;
            }

            // Listen to scroll events
            _scrollRect.onValueChanged.AddListener(OnScrollValueChanged);
        }

        /// <summary>
        /// Initialize scroll view with data
        /// </summary>
        public void Initialize<T>(List<T> dataList, SuperScrollViewItem itemPrefab)
        {
            EnsureComponents();

            if (itemPrefab == null)
            {
                Debug.LogError("[SuperScrollView] Item prefab is not assigned!");
                return;
            }

            if (dataList == null)
            {
                Debug.LogError("[SuperScrollView] Data list cannot be null!");
                return;
            }

            _itemPrefab = itemPrefab;
            _dataList = dataList;

            // Create or reset pool
            if (_itemPool == null)
            {
                _itemPool = new SuperScrollViewItemPool<SuperScrollViewItem>(itemPrefab, _content, this);
            }
            else
            {
                _itemPool.ReturnAll();
            }

            _visibleItems.Clear();
            _viewportSize = 0;
            _nearBottomTriggered = false;

            // Calculate sizes
            CalculateItemPositions();

            // Update content size
            UpdateContentSize();

            // Initial refresh
            RefreshVisibleItems();
            ScrollToIndex(0);
        }

        /// <summary>
        /// Nối tiếp trang dữ liệu mới vào danh sách mà không làm giật scroll view.
        /// </summary>
        public void AppendData<T>(List<T> newItems)
        {
            if (newItems == null || newItems.Count == 0) return;

            if (_dataList == null)
            {
                Initialize(newItems, _itemPrefab);
                return;
            }

            var list = _dataList as System.Collections.IList;
            if (list == null)
            {
                Debug.LogError("[SuperScrollView] DataList does not implement IList!");
                return;
            }

            // Kiểm tra xem newItems đã được thêm vào _dataList trước khi gọi hàm này hay chưa
            int existingCount = list.Count;
            bool alreadyAdded = false;
            if (existingCount >= newItems.Count)
            {
                bool matchesTail = true;
                for (int k = 0; k < newItems.Count; k++)
                {
                    if (!ReferenceEquals(list[existingCount - newItems.Count + k], newItems[k]))
                    {
                        matchesTail = false;
                        break;
                    }
                }
                if (matchesTail)
                {
                    alreadyAdded = true;
                }
            }

            int startIndex;
            if (alreadyAdded)
            {
                startIndex = existingCount - newItems.Count;
            }
            else
            {
                startIndex = existingCount;
                foreach (var item in newItems)
                {
                    list.Add(item);
                }
            }

            float currentPos = startIndex > 0 && _itemPositions.ContainsKey(startIndex - 1)
                ? _itemPositions[startIndex - 1] + _itemSizes[startIndex - 1] + itemSpacing
                : contentPaddingStart;

            for (int i = startIndex; i < _dataList.Count; i++)
            {
                _itemPositions[i] = currentPos;
                float itemSize = GetItemSize(i);
                _itemSizes[i] = itemSize;
                currentPos += itemSize + itemSpacing;
            }

            _contentSize = _dataList.Count > 0 ? currentPos - itemSpacing + contentPaddingEnd : 0;
            UpdateContentSize();

            _nearBottomTriggered = false;

            RefreshVisibleItems();
        }

        /// <summary>
        /// Calculate all item positions
        /// </summary>
        private void CalculateItemPositions()
        {
            _itemPositions.Clear();
            _itemSizes.Clear();

            int totalCount = TotalItemCount;
            if (totalCount == 0)
            {
                _contentSize = 0;
                return;
            }

            float currentPos = contentPaddingStart;

            for (int i = 0; i < totalCount; i++)
            {
                _itemPositions[i] = currentPos;

                float itemSize = GetItemSize(i);
                _itemSizes[i] = itemSize;

                currentPos += itemSize + itemSpacing;
            }

            _contentSize = totalCount > 0 ? currentPos - itemSpacing + contentPaddingEnd : 0;
        }

        /// <summary>
        /// Get item size at index
        /// </summary>
        private float GetItemSize(int index)
        {
            // Try to get from cache first
            if (_itemSizes.ContainsKey(index))
            {
                return _itemSizes[index];
            }

            // Try to calculate size from data using prefab's GetItemSize method
            if (_itemPrefab != null && _dataList != null && index < _dataList.Count)
            {
                var data = _dataList[index];
                var calculatedSize = _itemPrefab.GetItemSize(IsVertical, data);
                return calculatedSize;
            }

            // Use default size from prefab RectTransform
            if (_itemPrefab != null)
            {
                var rect = _itemPrefab.GetComponent<RectTransform>();
                if (rect != null)
                {
                    return IsVertical
                        ? rect.sizeDelta.y + itemPadding
                        : rect.sizeDelta.x + itemPadding;
                }
            }

            // Fallback to default size
            Debug.LogWarning($"[SuperScrollView] Using fallback size for item {index}");
            return 100f;
        }

        /// <summary>
        /// Update content size based on total items
        /// </summary>
        private void UpdateContentSize()
        {
            if (_content == null) return;
            var sizeDelta = _content.sizeDelta;

            if (IsVertical)
            {
                sizeDelta.y = _contentSize;
            }
            else
            {
                sizeDelta.x = _contentSize;
            }

            _content.sizeDelta = sizeDelta;
        }

        /// <summary>
        /// Called when scroll value changes
        /// </summary>
        private void OnScrollValueChanged(Vector2 value)
        {
            RefreshVisibleItems();
            CheckNearBottom();
        }

        private void CheckNearBottom()
        {
            if (OnNearBottom == null || TotalItemCount == 0) return;

            bool isNear = false;
            if (IsVertical)
            {
                float scrollPos = GetScrollPosition();
                float viewportSize = GetViewportSize();
                float maxScroll = _contentSize - viewportSize;

                if (maxScroll > 0)
                {
                    float distanceToBottom = maxScroll - scrollPos;
                    if (distanceToBottom <= nearBottomThreshold || _scrollRect.verticalNormalizedPosition <= nearBottomNormalizedThreshold)
                    {
                        isNear = true;
                    }
                }
            }
            else
            {
                if (_scrollRect.horizontalNormalizedPosition >= (1f - nearBottomNormalizedThreshold))
                {
                    isNear = true;
                }
            }

            if (isNear)
            {
                if (!_nearBottomTriggered)
                {
                    _nearBottomTriggered = true;
                    OnNearBottom.Invoke();
                }
            }
            else
            {
                _nearBottomTriggered = false;
            }
        }

        /// <summary>
        /// Refresh visible items based on current scroll position
        /// </summary>
        public void RefreshVisibleItems()
        {
            int totalCount = TotalItemCount;
            if (totalCount == 0 || _itemPool == null) return;

            // Get viewport bounds (account for content padding)
            float viewportStart = GetScrollPosition() - contentPaddingStart;
            float viewportEnd = viewportStart + GetViewportSize();

            // Find visible range
            int startIndex = FindItemIndexAtPosition(viewportStart);
            int endIndex = FindItemIndexAtPosition(viewportEnd);

            // Clamp indices with buffer for smooth scrolling
            startIndex = Mathf.Max(0, startIndex - 2);
            endIndex = Mathf.Min(totalCount - 1, endIndex + 2);

            // Track which items should be visible
            var shouldBeVisible = new HashSet<int>();
            for (int i = startIndex; i <= endIndex; i++)
            {
                shouldBeVisible.Add(i);
            }

            // Return items that are no longer visible
            for (int i = _visibleItems.Count - 1; i >= 0; i--)
            {
                var item = _visibleItems[i];
                if (item == null || !shouldBeVisible.Contains(item.ItemIndex))
                {
                    if (item != null)
                    {
                        _itemPool.Return(item);
                    }
                    _visibleItems.RemoveAt(i);
                }
            }

            // Show items that should be visible
            for (int index = startIndex; index <= endIndex; index++)
            {
                var existingItem = _visibleItems.Find(item => item != null && item.ItemIndex == index);
                if (existingItem == null)
                {
                    var newItem = _itemPool.Get(index);
                    newItem.Padding = itemPadding;
                    _visibleItems.Add(newItem);

                    // Update data - CRITICAL: Must be called before positioning
                    if (_dataList != null && index < _dataList.Count)
                    {
                        newItem.UpdateData(_dataList[index]);
                    }

                    // Position item
                    PositionItem(newItem, index);
                }
            }
        }

        /// <summary>
        /// Find item index at given position using binary search
        /// </summary>
        private int FindItemIndexAtPosition(float position)
        {
            int totalCount = TotalItemCount;
            if (totalCount <= 0) return 0;
            int left = 0;
            int right = totalCount - 1;

            while (left <= right)
            {
                int mid = (left + right) / 2;
                if (!_itemPositions.TryGetValue(mid, out float itemPos))
                {
                    itemPos = mid > 0 && _itemPositions.TryGetValue(mid - 1, out float prevPos)
                        ? prevPos + 400f
                        : contentPaddingStart + mid * 400f;
                }

                if (!_itemSizes.TryGetValue(mid, out float itemSize))
                {
                    itemSize = GetItemSize(mid);
                }

                if (position < itemPos)
                {
                    right = mid - 1;
                }
                else if (position > itemPos + itemSize)
                {
                    left = mid + 1;
                }
                else
                {
                    return mid;
                }
            }

            return Mathf.Clamp(left, 0, totalCount - 1);
        }

        /// <summary>
        /// Position item at index
        /// </summary>
        private void PositionItem(SuperScrollViewItem item, int index)
        {
            if (item == null || !_itemPositions.ContainsKey(index)) return;

            float position = _itemPositions[index];
            var rect = item.RectTransform;

            if (IsVertical)
            {
                rect.anchorMin = new Vector2(rect.anchorMin.x, 1f);
                rect.anchorMax = new Vector2(rect.anchorMax.x, 1f);
                rect.pivot = new Vector2(rect.pivot.x, 1f);

                var anchoredPos = rect.anchoredPosition;
                anchoredPos.x = 0f;
                anchoredPos.y = -position;
                rect.anchoredPosition = anchoredPos;
            }
            else
            {
                rect.anchorMin = new Vector2(0f, rect.anchorMin.y);
                rect.anchorMax = new Vector2(0f, rect.anchorMax.y);
                rect.pivot = new Vector2(0f, rect.pivot.y);

                var anchoredPos = rect.anchoredPosition;
                anchoredPos.x = position;
                anchoredPos.y = 0f;
                rect.anchoredPosition = anchoredPos;
            }
        }

        private bool _isUpdatingSize = false;

        /// <summary>
        /// Thông báo chiều cao thực tế của cell sau khi render hoặc khi tương tác (Like/Comment).
        /// Cập nhật lại mảng vị trí của các item bên dưới và điều chỉnh content size mượt mà.
        /// </summary>
        public void NotifyItemSizeChanged(int index, float newSize)
        {
            if (_isUpdatingSize) return;
            if (!_itemSizes.ContainsKey(index)) return;

            float oldSize = _itemSizes[index];
            float delta = newSize - oldSize;
            if (Mathf.Abs(delta) < 1f) return;

            _isUpdatingSize = true;
            try
            {
                _itemSizes[index] = newSize;

                // Dịch chuyển tọa độ của tất cả các item đứng sau
                for (int i = index + 1; i < TotalItemCount; i++)
                {
                    if (_itemPositions.ContainsKey(i))
                    {
                        _itemPositions[i] += delta;
                    }
                }

                _contentSize += delta;
                UpdateContentSize();

                // Cập nhật lại vị trí các visible items đứng sau
                foreach (var item in _visibleItems)
                {
                    if (item != null && item.ItemIndex > index)
                    {
                        PositionItem(item, item.ItemIndex);
                    }
                }
            }
            finally
            {
                _isUpdatingSize = false;
            }
        }

        /// <summary>
        /// Get current scroll position
        /// </summary>
        private float GetScrollPosition()
        {
            if (_content == null) return 0f;
            if (IsVertical)
            {
                return _content.anchoredPosition.y;
            }
            return -_content.anchoredPosition.x;
        }

        /// <summary>
        /// Get viewport size (recalculates if needed)
        /// </summary>
        private float GetViewportSize()
        {
            if (_viewport == null)
            {
                return 0f;
            }

            float currentSize = IsVertical ? _viewport.rect.height : _viewport.rect.width;
            if (currentSize > 0)
            {
                _viewportSize = currentSize;
            }

            return _viewportSize;
        }

        #region Scrolling

        public void ScrollToIndex(int index, float timeToScroll = 0f)
        {
            if (index < 0 || index >= TotalItemCount)
            {
                Debug.LogWarning($"[SuperScrollView] Cannot scroll to invalid index: {index}");
                return;
            }

            if (!_itemPositions.ContainsKey(index))
            {
                Debug.LogWarning($"[SuperScrollView] Item position not calculated for index: {index}");
                return;
            }

            float targetPos = 0f;
            if (index > 0)
            {
                targetPos = _itemPositions[index];
                float viewportSize = GetViewportSize();
                float maxScroll = Mathf.Max(0f, _contentSize - viewportSize);
                targetPos = Mathf.Clamp(targetPos - contentPaddingStart, 0f, maxScroll);
            }

            if (timeToScroll <= 0)
            {
                if (IsVertical)
                {
                    var pos = _content.anchoredPosition;
                    pos.y = targetPos;
                    _content.anchoredPosition = pos;
                }
                else
                {
                    var pos = _content.anchoredPosition;
                    pos.x = -targetPos;
                    _content.anchoredPosition = pos;
                }
                RefreshVisibleItems();
                OnScrollToIndex?.Invoke(index);
            }
            else
            {
                _content.DOKill();

                if (IsVertical)
                {
                    _content.DOAnchorPosY(targetPos, timeToScroll)
                        .SetEase(Ease.OutQuad)
                        .OnUpdate(RefreshVisibleItems)
                        .OnComplete(() => OnScrollToIndex?.Invoke(index));
                }
                else
                {
                    _content.DOAnchorPosX(-targetPos, timeToScroll)
                        .SetEase(Ease.OutQuad)
                        .OnUpdate(RefreshVisibleItems)
                        .OnComplete(() => OnScrollToIndex?.Invoke(index));
                }
            }
        }

        public void ScrollToOffset(float offset, float timeToScroll = 0f)
        {
            if (timeToScroll <= 0)
            {
                if (IsVertical)
                {
                    var pos = _content.anchoredPosition;
                    pos.y = offset;
                    _content.anchoredPosition = pos;
                }
                else
                {
                    var pos = _content.anchoredPosition;
                    pos.x = -offset;
                    _content.anchoredPosition = pos;
                }
                RefreshVisibleItems();
            }
            else
            {
                _content.DOKill();

                if (IsVertical)
                {
                    _content.DOAnchorPosY(offset, timeToScroll)
                        .SetEase(Ease.OutQuad)
                        .OnUpdate(RefreshVisibleItems);
                }
                else
                {
                    _content.DOAnchorPosX(-offset, timeToScroll)
                        .SetEase(Ease.OutQuad)
                        .OnUpdate(RefreshVisibleItems);
                }
            }
        }

        #endregion

        /// <summary>
        /// Refresh item at index
        /// </summary>
        public void RefreshItemByIndex(int index)
        {
            if (_dataList == null || index < 0 || index >= TotalItemCount) return;

            var item = _visibleItems.Find(i => i != null && i.ItemIndex == index);
            if (item != null)
            {
                item.UpdateData(_dataList[index]);
                PositionItem(item, index);
            }
        }

        /// <summary>
        /// Insert data at index
        /// </summary>
        public void InsertData<T>(int index, T data)
        {
            if (_dataList == null) return;
            if (index < 0 || index > TotalItemCount) return;

            (_dataList as System.Collections.IList).Insert(index, data);

            CalculateItemPositions();
            UpdateContentSize();
            RefreshVisibleItems();
        }

        /// <summary>
        /// Remove data at index
        /// </summary>
        public void RemoveData(int index)
        {
            if (_dataList == null) return;
            if (index < 0 || index >= TotalItemCount) return;

            (_dataList as System.Collections.IList).RemoveAt(index);

            foreach (var item in _visibleItems)
            {
                if (item != null)
                {
                    _itemPool.Return(item);
                }
            }
            _visibleItems.Clear();

            CalculateItemPositions();
            UpdateContentSize();
            RefreshVisibleItems();
        }

        /// <summary>
        /// Clear all data
        /// </summary>
        public void ClearData()
        {
            _dataList?.Clear();
            _itemPool?.ReturnAll();
            _visibleItems.Clear();
            _contentSize = 0;
            UpdateContentSize();
        }

        /// <summary>
        /// Update data at specific index
        /// </summary>
        public void UpdateData<T>(int index, T data)
        {
            if (_dataList == null || index < 0 || index >= TotalItemCount) return;

            _dataList[index] = data;
            RefreshItemByIndex(index);
        }

        public int GetTotalItemCount()
        {
            return TotalItemCount;
        }

        public List<SuperScrollViewItem> GetAllVisibleItems()
        {
            return new List<SuperScrollViewItem>(_visibleItems);
        }

        private void OnDestroy()
        {
            if (_scrollRect != null)
            {
                _scrollRect.onValueChanged.RemoveListener(OnScrollValueChanged);
            }
            if (_content != null)
            {
                _content.DOKill();
            }
            _itemPool?.Clear();
            _visibleItems.Clear();
            _dataList = null;
        }
    }
}
