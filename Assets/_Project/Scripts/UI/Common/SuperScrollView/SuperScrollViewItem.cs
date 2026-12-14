using UnityEngine;

namespace Spiro.UI.Common.SuperScrollView
{
    /// <summary>
    /// Base class for all recyclable scroll view items
    /// </summary>
    public abstract class SuperScrollViewItem : MonoBehaviour
    {
        /// <summary>
        /// Current data index in the list
        /// </summary>
        public int ItemIndex { get; private set; }

        /// <summary>
        /// Whether this item is currently in use
        /// </summary>
        public bool IsActive { get; private set; }

        /// <summary>
        /// Reference to parent SuperScrollView
        /// </summary>
        public SuperScrollView ScrollView { get; internal set; }

        /// <summary>
        /// RectTransform cache
        /// </summary>
        public RectTransform RectTransform
        {
            get
            {
                if (this.rectTransform == null)
                    this.rectTransform = GetComponent<RectTransform>();
                return this.rectTransform;
            }
            private set { this.rectTransform = value; }
        }

        private RectTransform rectTransform;

        /// <summary>
        /// Item padding for spacing
        /// </summary>
        public float Padding { get; set; }

        /// <summary>
        /// Called when item is created (like Awake)
        /// </summary>
        protected virtual void OnAwake() { }

        /// <summary>
        /// Initialize item with data at given index
        /// </summary>
        public void Init(int index, SuperScrollView parentView = null)
        {
            ItemIndex = index;
            ScrollView = parentView;
            IsActive = true;
            gameObject.SetActive(true);
        }

        /// <summary>
        /// Update item data - Override this to bind data to UI
        /// </summary>
        public abstract void UpdateData(object data);

        /// <summary>
        /// Reset item to pool
        /// </summary>
        public void Reset()
        {
            IsActive = false;
            OnReset();
        }

        /// <summary>
        /// Called when item is returned to pool
        /// </summary>
        protected virtual void OnReset() { }

        /// <summary>
        /// Get item size (width for horizontal, height for vertical)
        /// Override this method to calculate size based on data
        /// </summary>
        public virtual float GetItemSize(bool isVertical, object data = null)
        {
            var rect = RectTransform != null ? RectTransform : GetComponent<RectTransform>();

            if (rect == null)
            {
                Debug.LogWarning($"[SuperScrollViewItem] RectTransform not found on {gameObject.name}");
                return 100f; // Fallback
            }

            if (isVertical)
            {
                return rect.sizeDelta.y + Padding;
            }
            return rect.sizeDelta.x + Padding;
        }

        /// <summary>
        /// Notify the parent SuperScrollView that this item's height/width changed at runtime
        /// </summary>
        public void NotifySizeChanged(float newSize)
        {
            if (ScrollView != null && IsActive)
            {
                ScrollView.NotifyItemSizeChanged(ItemIndex, newSize + Padding);
            }
        }
    }

    /// <summary>
    /// Generic base class for scroll view items with typed data
    /// </summary>
    public abstract class SuperScrollViewItem<T> : SuperScrollViewItem where T : class
    {
        public T Data { get; private set; }

        public override sealed void UpdateData(object data)
        {
            if (data is T typedData)
            {
                Data = typedData;
                UpdateData(typedData);
            }
            else
            {
                Debug.LogWarning($"[SuperScrollViewItem] Data type mismatch. Expected {typeof(T)}, got {data?.GetType()}");
            }
        }

        public virtual void UpdateData(T data)
        {
            Data = data;
        }

        /// <summary>
        /// Override this in derived classes to calculate size based on typed data
        /// </summary>
        public virtual float GetItemSize(bool isVertical, T data)
        {
            return base.GetItemSize(isVertical, data);
        }

        public override sealed float GetItemSize(bool isVertical, object data = null)
        {
            if (data is T typedData)
            {
                return GetItemSize(isVertical, typedData);
            }
            // Use Data property if no data provided
            if (Data != null)
            {
                return GetItemSize(isVertical, Data);
            }
            return base.GetItemSize(isVertical, data);
        }
    }
}
