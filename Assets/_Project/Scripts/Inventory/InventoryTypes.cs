namespace Spiro.Inventory
{
    /// <summary>
    /// Inventory tab enum.
    /// Mirrors: InventoryTab type in Inventory.tsx ('sneaker' | 'boosters' | 'aquarium').
    /// </summary>
    public enum InventoryTab
    {
        Aquarium,
        Sneaker,
        Boosters
    }

    /// <summary>
    /// Aquarium sub-tab enum.
    /// Mirrors: inventoryTabs = ['FishTank', 'Fish', 'Landscape'] in InventoryAquarium.tsx.
    /// </summary>
    public enum AquariumTab
    {
        FishTank,
        Fish,
        Landscape
    }

    /// <summary>
    /// Main (filter) sorting dimension.
    /// Mirrors: MainSortingType = 'All' | 'Equipped' | 'Not_Equipped' in GameDefinitions.ts.
    /// </summary>
    public enum MainSortingType
    {
        All,
        Equipped,
        NotEquipped   // React: 'Not_Equipped'
    }

    /// <summary>
    /// Sub (order) sorting dimension.
    /// Mirrors: SubSortingType = 'Newest' | 'Oldest' | 'High_Rarity' | 'Low_Rarity' in GameDefinitions.ts.
    /// </summary>
    public enum SubSortingType
    {
        Newest,
        Oldest,
        HighRarity,   // React: 'High_Rarity'
        LowRarity     // React: 'Low_Rarity'
    }
}

