using System.Threading.Tasks;
using System.Collections.Generic;

namespace Spiro.Fusion
{
    /// <summary>
    /// Interface that every item-type manager must implement to participate in fusion.
    /// Mirrors: fishTankManager.fusion / fishManager.fusion / etc. in Fusion.tsx.
    ///
    /// Each concrete manager (FishTankFusionManager, FishFusionManager, …) is a
    /// MonoBehaviour singleton and should be placed on a persistent GameObject.
    /// </summary>
    public interface IFusionItemManager
    {
        /// <summary>
        /// Perform a single fusion call to the server.
        /// Mirrors: manager.fusion(rarity, items, fusionRate)
        /// Returns null on failure.
        /// </summary>
        Task<FusionItemResult> FusionAsync(string rarity, List<int> itemIds, int fusionRate = 100);

        /// <summary>
        /// Fetch a single item by ID (used for remainder items after extended fusion).
        /// Mirrors: manager.getById(id)
        /// </summary>
        Task<FusionItemResult> GetByIdAsync(int id);

        /// <summary>
        /// Persist item data after fusion.
        /// Mirrors: manager.saveFishTanks() / manager.saveFishes() / etc.
        /// </summary>
        Task SaveAsync();
    }
}

