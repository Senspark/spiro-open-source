using System;
using System.Collections.Generic;
using UnityEngine;

namespace Spiro.NewsFeed
{
    [System.Serializable]
    public class NewsFeedIconEntry
    {
        public NewsFeedType type;
        public Sprite icon;
    }

    /// <summary>
    /// ScriptableObject cấu hình giao diện News Feed (màu sắc, icon đại diện tin tức).
    /// Chừa sẵn các slot để dễ dàng gán asset/sprite trong Inspector sau này mà không sửa code.
    /// </summary>
    [CreateAssetMenu(fileName = "NewsFeedConfig", menuName = "Config/News Feed Config")]
    public class NewsFeedConfig : ScriptableObject
    {
        public const string ResourcePath = "NewsFeedConfig";

        [Header("Colors")]
        [Tooltip("Màu xanh ngọc của nút tim khi đã Like (#00FFA6)")]
        [SerializeField] private Color likeActiveColor = new Color(0.0f, 1.0f, 0.651f, 1.0f); // #00FFA6

        [Tooltip("Màu icon tim khi chưa Like")]
        [SerializeField] private Color likeInactiveColor = new Color(0.65f, 0.72f, 0.85f, 1.0f);

        [Tooltip("Màu vàng gold của tiêu đề News (#FFD56B)")]
        [SerializeField] private Color newsTitleColor = new Color(1.0f, 0.835f, 0.42f, 1.0f); // #FFD56B

        [Header("Icons for Data_new_feed (10 Types)")]
        [SerializeField] private List<NewsFeedIconEntry> iconEntries = new List<NewsFeedIconEntry>();

        public Color LikeActiveColor => likeActiveColor;
        public Color LikeInactiveColor => likeInactiveColor;
        public Color NewsTitleColor => newsTitleColor;

        /// <summary>
        /// Lấy icon đại diện cho từng loại tin tức. Nếu chưa được gán asset thì trả về null an toàn.
        /// </summary>
        public Sprite GetIcon(NewsFeedType type)
        {
            if (iconEntries == null) return null;
            var entry = iconEntries.Find(e => e.type == type);
            return entry?.icon;
        }
    }
}
