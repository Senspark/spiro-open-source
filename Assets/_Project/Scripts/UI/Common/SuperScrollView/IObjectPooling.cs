using System.Collections.Generic;

namespace Spiro.UI.Common.SuperScrollView
{
    public interface IObjectPooling<T> where T : class
    {
        /// <summary>
        /// Get item from pool
        /// </summary>
        T Get(int index);

        /// <summary>
        /// Return item to pool
        /// </summary>
        void Return(T item);

        /// <summary>
        /// Return all active items to pool
        /// </summary>
        void ReturnAll();

        /// <summary>
        /// Clear pool and destroy all items
        /// </summary>
        void Clear();

        /// <summary>
        /// Get all active items
        /// </summary>
        List<T> GetAllActiveItems();
    }
}
