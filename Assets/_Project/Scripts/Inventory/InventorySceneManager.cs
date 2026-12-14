using Spiro.Shared;
using UnityEngine;

namespace Spiro.Inventory
{
    public class InventorySceneManager : MonoBehaviour
    {
        [Header("Tab Panels")]
        public GameObject aquariumPanel;
        public GameObject sneakerPanel;
        public GameObject boostersPanel;

        private InventoryManager _inventoryManager;

        private void Awake()
        {
            _inventoryManager = GetComponentInChildren<InventoryManager>(true);
        }

        private void OnEnable()
        {
            if (ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene != "InventoryScene")
                return;

            FunnelTrackingService.Instance.SetSceneName("inventory_scene");
            FunnelTrackingService.Instance.SetFeatureName("fish_tank");
        }
        
        private void Start()
        {
            SelectTab(InventoryTab.Aquarium);
            
            // Contextual trigger for Inventory Tutorial (Module E)
            if (UserService.Instance != null && UserService.Instance.TutorialMainState < TutorialMainState.Done)
            {
                if (UserService.Instance.TutorialSubState < TutorialSubState.ToInventory)
                {
                    // Skip HomePanel1 and ToInventory, jump straight to InventoryPanel1
                    UserService.Instance.TutorialSubState = TutorialSubState.InventoryPanel1;
                    PopupManager.Instance?.Show(PopupManager.Tutorial, "contextual_inventory_tutorial");
                }
            }
        }
        
        private void SelectTab(InventoryTab tab)
        {
            _inventoryManager?.SelectTab(tab);

            bool isAquarium = tab == InventoryTab.Aquarium;
            bool isSneaker  = tab == InventoryTab.Sneaker;
            bool isBoosters = tab == InventoryTab.Boosters;

            SetPanelActive(aquariumPanel,  isAquarium);
            SetPanelActive(sneakerPanel,   isSneaker);
            SetPanelActive(boostersPanel,  isBoosters);
        }
        
        private static void SetPanelActive(GameObject panel, bool active)
        {
            if (panel != null) panel.SetActive(active);
        }
    }
}

