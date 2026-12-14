namespace Spiro.Shared
{
    /// <summary>
    /// Implemented by any component that supports paginated navigation.
    /// Used by SwipePageDetector so it can drive any panel, not just AquariumInventoryPanel.
    /// </summary>
    public interface IPageNavigable
    {
        void NextPage();
        void PreviousPage();
    }
}

