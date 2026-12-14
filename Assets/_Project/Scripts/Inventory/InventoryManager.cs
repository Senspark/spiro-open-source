using Spiro.Shared;
using UnityEngine;

namespace Spiro.Inventory
{
    /// <summary>
    /// Manages the selected inventory tab and persists the selection via SaveManager.
    /// Mirrors: selectedTab state + PlayerPrefs in Inventory.tsx.
    ///
    /// Attach to: InventoryScene/TabBar
    /// </summary>
    public class InventoryManager : MonoBehaviour
    {
        private const string SelectedTabKey = "InventorySelectedTab";

        public static InventoryManager Instance { get; private set; }

        /// <summary>Currently selected inventory tab.</summary>
        public InventoryTab SelectedTab { get; private set; } = InventoryTab.Aquarium;

        /// <summary>
        /// True if the back-button should be visible (navigated from game).
        /// Mirrors: backButton state in Inventory.tsx.
        /// </summary>
        public bool ShowBackButton { get; private set; }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;

            // Restore persisted tab
            SelectedTab = SaveManager.Get<InventorySaveData>().selectedTab;
        }

        /// <summary>
        /// Select an inventory tab and persist the choice.
        /// Mirrors: setSelectedTab() in Inventory.tsx.
        /// </summary>
        public void SelectTab(InventoryTab tab)
        {
            SelectedTab = tab;
            var d = SaveManager.Get<InventorySaveData>();
            d.selectedTab = tab;
            SaveManager.Save(d);
            LogManager.Log($"[InventoryManager] SelectTab → {tab}");
        }

        /// <summary>
        /// Set whether the back button should be visible.
        /// Mirrors: setBackButton(from === 'game') in Inventory.tsx.
        /// </summary>
        public void SetShowBackButton(bool show)
        {
            ShowBackButton = show;
        }

        /// <summary>
        /// Checks if there are any unseen (isNew) items in the Aquarium tabs.
        /// </summary>
        public bool HasNewItems()
        {
            if (FishTankManager.Instance?.GetFishTanks().Exists(x => x.isNew) == true) return true;
            if (FishManager.Instance?.GetFishes().Exists(x => x.isNew) == true) return true;
            if (LandscapeManager.Instance?.GetLandscapes().Exists(x => x.isNew) == true) return true;
            return false;
        }
    }
}
