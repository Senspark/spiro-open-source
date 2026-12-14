using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;

namespace Spiro.Inventory
{
    /// <summary>
    /// UI helper that swaps between selected/unselected sprites for tab buttons.
    /// Mirrors: frame_tab_select_on / frame_tab_select_off in InventoryAquarium.tsx.
    ///
    /// Attach to: any tab button GameObject.
    /// </summary>
    public class SelectedTabButton : MonoBehaviour
    {
        [SerializeField] private Image backgroundImage;
        [SerializeField] private Sprite selectedSprite;
        [SerializeField] private Sprite unselectedSprite;

        /// <summary>
        /// Optional indicator GameObject that is shown (SetActive true) when this tab
        /// is selected, and hidden (SetActive false) when it is not.
        /// Assigned by the builder (e.g. LeaderboardSceneBuilder).
        /// </summary>
        [SerializeField] public GameObject hoverIndicator;

        private void Awake()
        {
            if (backgroundImage == null)
                backgroundImage = GetComponent<Image>();

            if (selectedSprite == null)
                selectedSprite   = ResourcesLoader.LoadSprite(ResourcesPath.Frame.TabSelectOn);
            if (unselectedSprite == null)
                unselectedSprite = ResourcesLoader.LoadSprite(ResourcesPath.Frame.TabSelectOff);
        }

        public void SetSelected(bool selected)
        {
            if (backgroundImage == null) return;
            backgroundImage.sprite = selected ? selectedSprite : unselectedSprite;

            // Show or hide the hover indicator if one is assigned.
            if (hoverIndicator != null)
                hoverIndicator.SetActive(selected);
        }
    }
}

