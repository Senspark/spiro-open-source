using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;

namespace Spiro.UI.Common.SuperScrollView
{
    /// <summary>
    /// Generic object pool for scroll view items using Unity's ObjectPool
    /// </summary>
    public class SuperScrollViewItemPool<T> : IObjectPooling<T> where T : SuperScrollViewItem
    {
        private readonly T _prefab;
        private readonly Transform _parent;
        private readonly SuperScrollView _owner;
        private readonly ObjectPool<T> _pool;
        private readonly List<T> _activeItems;
        private int _createdCount;

        public int PoolSize => _pool.CountInactive;
        public int ActiveCount => _activeItems.Count;
        public int TotalCreated => _createdCount;

        public SuperScrollViewItemPool(T prefab, Transform parent, SuperScrollView owner = null, int defaultCapacity = 10, int maxSize = 100)
        {
            _prefab = prefab;
            _parent = parent;
            _owner = owner;
            _activeItems = new List<T>();
            _createdCount = 0;

            // Create Unity ObjectPool with callbacks
            _pool = new ObjectPool<T>(
                createFunc: OnCreateItem,
                actionOnGet: OnGetItem,
                actionOnRelease: OnReleaseItem,
                actionOnDestroy: OnDestroyItem,
                collectionCheck: true,
                defaultCapacity: defaultCapacity,
                maxSize: maxSize
            );
        }

        /// <summary>
        /// Pre-create items to avoid runtime allocation
        /// </summary>
        public void PreCreateItems(int count)
        {
            var tempList = new List<T>(count);

            for (int i = 0; i < count; i++)
            {
                tempList.Add(_pool.Get());
            }

            foreach (var item in tempList)
            {
                _pool.Release(item);
            }

            tempList.Clear();
        }

        /// <summary>
        /// Get item from pool
        /// </summary>
        public T Get(int index)
        {
            var item = _pool.Get();
            item.Init(index, _owner);
            _activeItems.Add(item);
            return item;
        }

        /// <summary>
        /// Return item to pool
        /// </summary>
        public void Return(T item)
        {
            if (item == null) return;

            _activeItems.Remove(item);
            _pool.Release(item);
        }

        /// <summary>
        /// Return all active items to pool
        /// </summary>
        public void ReturnAll()
        {
            for (int i = _activeItems.Count - 1; i >= 0; i--)
            {
                Return(_activeItems[i]);
            }
        }

        /// <summary>
        /// Clear pool and destroy all items
        /// </summary>
        public void Clear()
        {
            ReturnAll();
            _pool.Clear();
            _activeItems.Clear();
            _createdCount = 0;
        }

        /// <summary>
        /// Get all active items
        /// </summary>
        public List<T> GetAllActiveItems()
        {
            return _activeItems;
        }

        #region Unity ObjectPool Callbacks

        private T OnCreateItem()
        {
            var item = Object.Instantiate(_prefab, _parent);
            item.gameObject.name = $"{_prefab.name}_{_createdCount}";
            _createdCount++;

            var rt = item.GetComponent<RectTransform>();
            if (rt != null)
            {
                rt.anchorMin = new Vector2(rt.anchorMin.x, 1f);
                rt.anchorMax = new Vector2(rt.anchorMax.x, 1f);
                rt.pivot = new Vector2(rt.pivot.x, 1f);
            }

            return item;
        }

        private void OnGetItem(T item)
        {
            if (item != null)
            {
                item.gameObject.SetActive(true);
            }
        }

        private void OnReleaseItem(T item)
        {
            if (item != null)
            {
                item.Reset();
                item.gameObject.SetActive(false);
            }
        }

        private void OnDestroyItem(T item)
        {
            if (item != null)
            {
                Object.Destroy(item.gameObject);
            }
        }

        #endregion
    }
}
