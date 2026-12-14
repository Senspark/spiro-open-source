using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Spiro.Leaderboard
{
    /// <summary>
    /// Lightweight virtualized list for the leaderboard scroll views. Only instantiates the rows
    /// that fit the viewport (plus a small buffer) and recycles them as the user scrolls, so a
    /// 200-row list costs the same as a ~12-row one for both instantiation and layout.
    ///
    /// Requirements on the wired ScrollRect (see docs/leaderboard.md):
    ///  - Content:   top-anchored (AnchorMin/Max y = 1), pivot y = 1, and NO VerticalLayoutGroup /
    ///               ContentSizeFitter (this class positions rows and sizes the content itself).
    ///  - Row prefab: fixed height, top-anchored (AnchorMin (0,1) / AnchorMax (1,1)), pivot y = 1,
    ///               Left/Right = 0 so the row width follows the content width.
    /// </summary>
    public sealed class RecyclingRankingList
    {
        private readonly ScrollRect _scrollRect;
        private readonly RectTransform _viewport;
        private readonly RectTransform _content;
        private readonly LeaderboardItem _itemPrefab;
        private readonly float _rowHeight;   // one row's height (px)
        private readonly float _spacing;     // gap between rows (px)
        private readonly int _bufferRows;    // extra rows kept beyond the viewport to hide pop-in
        private readonly Action<RankingListInfo> _onRowClicked;

        // Parallel lists: _rows[i] is a pooled row, _boundIndex[i] is the data index it currently
        // shows (-1 = unbound). A row's pool slot is (dataIndex % _poolSize), so a contiguous window
        // never maps two indices to the same slot and each row rebinds only when it recycles.
        private readonly List<LeaderboardItem> _rows = new List<LeaderboardItem>();
        private readonly List<int> _boundIndex = new List<int>();

        private IReadOnlyList<RankingListInfo> _data;
        private int _count;
        private int _poolSize;

        private float Stride => _rowHeight + _spacing;

        public RecyclingRankingList(
            ScrollRect scrollRect, LeaderboardItem itemPrefab,
            float rowHeight, float spacing, int bufferRows,
            Action<RankingListInfo> onRowClicked = null)
        {
            _scrollRect = scrollRect;
            _viewport = scrollRect.viewport != null
                ? scrollRect.viewport
                : (RectTransform)scrollRect.transform;
            _content = scrollRect.content;
            _itemPrefab = itemPrefab;
            _rowHeight = Mathf.Max(1f, rowHeight);
            _spacing = Mathf.Max(0f, spacing);
            _bufferRows = Mathf.Max(0, bufferRows);
            _onRowClicked = onRowClicked;

            // An auto-layout on the content fights manual virtualization: a ContentSizeFitter clamps
            // the content height to only the active (pooled) rows — so the list can't scroll past
            // them — and a LayoutGroup overrides the row positions. Disable them here so the list
            // works even if the prefab still has them attached.
            DisableAutoLayout(_content);

            // Hide any design-time template rows the content was authored with. This list creates and
            // owns every row it shows (via Instantiate below), so anything already parented under the
            // content is a leftover editor template — if left active it renders as a stray default row
            // (e.g. rank "1") in the empty area whenever the real rows don't fill the viewport.
            DeactivateExistingChildren(_content);

            _scrollRect.onValueChanged.AddListener(OnScrolled);
        }

        private static void DeactivateExistingChildren(RectTransform content)
        {
            for (var i = 0; i < content.childCount; i++)
            {
                var child = content.GetChild(i).gameObject;
                if (child.activeSelf) child.SetActive(false);
            }
        }

        /// <summary>
        /// Bind a new data set: resets scroll to the top, resizes the content to the full virtual
        /// height, and lays out the currently visible rows.
        /// </summary>
        public void SetData(IReadOnlyList<RankingListInfo> data, int maxItems)
        {
            _data = data;
            _count = data == null ? 0 : Mathf.Min(data.Count, maxItems);

            // Size the content to the full virtual height (no trailing spacing after the last row).
            var size = _content.sizeDelta;
            size.y = _count > 0 ? _count * Stride - _spacing : 0f;
            _content.sizeDelta = size;

            // Reset to the top and force a full rebind (the row -> index mapping is now stale).
            _scrollRect.StopMovement();
            _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, 0f);
            InvalidateBindings();
            UpdateVisible();
        }

        /// <summary>
        /// Re-evaluate which rows are visible. Call when the panel is shown, because the viewport
        /// may have gained or changed height while it was inactive (data can arrive off-screen).
        /// </summary>
        public void Refresh()
        {
            if (_data == null) return;
            UpdateVisible();
        }

        /// <summary>Remove the scroll listener. Call from the owner's OnDestroy.</summary>
        public void Dispose()
        {
            if (_scrollRect != null) _scrollRect.onValueChanged.RemoveListener(OnScrolled);
        }

        private static void DisableAutoLayout(RectTransform content)
        {
            var layoutGroup = content.GetComponent<LayoutGroup>();
            if (layoutGroup != null) layoutGroup.enabled = false;

            var sizeFitter = content.GetComponent<ContentSizeFitter>();
            if (sizeFitter != null) sizeFitter.enabled = false;
        }

        private void OnScrolled(Vector2 _) => UpdateVisible();

        private void InvalidateBindings()
        {
            for (var i = 0; i < _boundIndex.Count; i++) _boundIndex[i] = -1;
        }

        private void UpdateVisible()
        {
            var viewH = _viewport.rect.height;
            if (viewH <= 0f || _count == 0)
            {
                DeactivateAll();
                return;
            }

            var stride = Stride;

            // Size the pool from the *current* viewport height, so it self-adjusts to any screen
            // size / orientation without a fixed viewport assumption.
            var visible = Mathf.CeilToInt(viewH / stride) + 1 + _bufferRows;
            EnsurePool(visible);

            var scrollY = Mathf.Max(0f, _content.anchoredPosition.y);
            var first = Mathf.Clamp(Mathf.FloorToInt(scrollY / stride), 0, Mathf.Max(0, _count - 1));
            var last = Mathf.Min(_count - 1, first + _poolSize - 1);

            // Bind (and reposition) every row in the window; skip rows already showing the right index.
            for (var index = first; index <= last; index++)
            {
                var slot = index % _poolSize;
                var row = _rows[slot];
                if (_boundIndex[slot] != index)
                {
                    _boundIndex[slot] = index;
                    var rt = (RectTransform)row.transform;
                    rt.anchoredPosition = new Vector2(0f, -(index * stride));
                    row.SetData(_data[index]);
                }
                if (!row.gameObject.activeSelf) row.gameObject.SetActive(true);
            }

            // Deactivate rows that recycled out of the window, plus any surplus beyond the pool size.
            for (var slot = 0; slot < _poolSize; slot++)
            {
                var bi = _boundIndex[slot];
                if ((bi < first || bi > last) && _rows[slot].gameObject.activeSelf)
                    _rows[slot].gameObject.SetActive(false);
            }
            for (var s = _poolSize; s < _rows.Count; s++)
                if (_rows[s].gameObject.activeSelf) _rows[s].gameObject.SetActive(false);
        }

        private void EnsurePool(int size)
        {
            size = Mathf.Max(1, size);
            if (size == _poolSize) return;

            while (_rows.Count < size)
            {
                var row = UnityEngine.Object.Instantiate(_itemPrefab, _content);

                // Force each row to a top-anchored, fixed-height rect so anchoredPosition.y placement
                // is correct regardless of how the prefab root was anchored. Width follows the
                // content (horizontal stretch, zero offset); height is the fixed row height.
                var rt = (RectTransform)row.transform;
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.sizeDelta = new Vector2(0f, _rowHeight);

                row.SetOnRowClicked(_onRowClicked);
                row.gameObject.SetActive(false);
                _rows.Add(row);
                _boundIndex.Add(-1);
            }

            // The slot mapping (index % _poolSize) changed, so every existing binding is now stale.
            _poolSize = size;
            InvalidateBindings();
        }

        private void DeactivateAll()
        {
            for (var i = 0; i < _rows.Count; i++)
                if (_rows[i].gameObject.activeSelf) _rows[i].gameObject.SetActive(false);
        }
    }
}
