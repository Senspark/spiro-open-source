namespace Spiro.UI.Common.SuperScrollView
{
    /// <summary>
    /// Interface for scroll view data items
    /// </summary>
    public interface IScrollViewData
    {
        /// <summary>
        /// Unique identifier for this data
        /// </summary>
        string GetId();

        /// <summary>
        /// Get display name or title
        /// </summary>
        string GetDisplayName();
    }

    /// <summary>
    /// Base class for scroll view data
    /// </summary>
    public abstract class ScrollViewDataBase : IScrollViewData
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }

        public virtual string GetId() => Id;
        public virtual string GetDisplayName() => DisplayName;
    }
}
