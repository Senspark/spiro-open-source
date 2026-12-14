using UnityEngine;
using UnityEngine.UI;
using Utilities;
using Spiro.Shared;

namespace Spiro.Fusion
{
    /// <summary>
    /// Manages the bottom rarity selection bar visuals.
    /// Toggles frame_rarity_select_on / frame_rarity_select_off for each button.
    ///
    /// Mirrors: the rarityList.map() rarity bar in Fusion.tsx (bottom Select Bar section).
    ///
    /// Attach to: FusionScene/RarityBar GameObject.
    /// </summary>
    public class FusionRarityBar : MonoBehaviour
    {
        [Header("Rarity Buttons (index 0=Rare … 4=SuperLegend)")]
        public Image[]  rarityButtonBGs;   // background Image per button
        public Button[] rarityButtons;     // Button component per button

        [Header("Arrow Buttons")]
        public Button arrowLeftButton;
        public Button arrowRightButton;

        private Sprite _spriteOn;
        private Sprite _spriteOff;

        private void Awake()
        {
            _spriteOn  = ResourcesLoader.LoadSprite(ResourcesPath.Frame.RaritySelectOn);
            _spriteOff = ResourcesLoader.LoadSprite(ResourcesPath.Frame.RaritySelectOff);
        }

        private void Start()
        {
            // Wire rarity buttons
            if (rarityButtons != null)
            {
                for (int i = 0; i < rarityButtons.Length; i++)
                {
                    int capturedIndex = i;
                    rarityButtons[i]?.onClick.AddListener(() =>
                    {
                        VibrationHelper.Vibrate();
                        FusionSceneManager.Instance?.SelectRarity(capturedIndex);
                    });
                }
            }

            // Wire arrow buttons
            arrowLeftButton?.onClick.AddListener(() =>
            {
                VibrationHelper.Vibrate();
                FusionSceneManager.Instance?.PrevRarity();
            });
            arrowRightButton?.onClick.AddListener(() =>
            {
                VibrationHelper.Vibrate();
                FusionSceneManager.Instance?.NextRarity();
            });

            RefreshSelection(0);
        }

        /// <summary>
        /// Update button background sprites to reflect the selected index.
        /// Called by FusionSceneManager.SelectRarity().
        /// </summary>
        public void RefreshSelection(int selectedIndex)
        {
            if (rarityButtonBGs == null) return;
            for (int i = 0; i < rarityButtonBGs.Length; i++)
            {
                if (rarityButtonBGs[i] == null) continue;
                rarityButtonBGs[i].sprite = (i == selectedIndex) ? _spriteOn : _spriteOff;
            }
        }
    }
}

