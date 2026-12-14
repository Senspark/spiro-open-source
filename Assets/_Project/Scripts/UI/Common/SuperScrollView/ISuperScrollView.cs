using System.Collections.Generic;

namespace Spiro.UI.Common.SuperScrollView
{
    public interface ISuperScrollView
    {
        void Initialize<T>(List<T> dataList, SuperScrollViewItem itemPrefab);
        void AppendData<T>(List<T> newItems);
        void InsertData<T>(int index, T data);
        void RemoveData(int index);
        void UpdateData<T>(int index, T data);
        void ScrollToIndex(int index, float timeToScroll = 0f);
        void ScrollToOffset(float offset, float timeToScroll = 0f);
        void RefreshVisibleItems();
        void RefreshItemByIndex(int index);
        void NotifyItemSizeChanged(int index, float newSize);
        int GetTotalItemCount();
        List<SuperScrollViewItem> GetAllVisibleItems();
    }
}
