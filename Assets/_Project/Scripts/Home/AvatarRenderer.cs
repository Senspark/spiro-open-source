using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;

namespace Spiro.Home
{
    /// <summary>
    /// Renders the player avatar by stacking sprite layers in order:
    /// Body → Head → Hair → Beard → Emotion → Hat → Glasses
    /// Each layer is a child Image component tinted by its color property.
    /// </summary>
    public class AvatarRenderer : MonoBehaviour
    {
        [SerializeField] private AvatarConfig _config;
        [SerializeField] private Image body;
        [SerializeField] private Image head;
        [SerializeField] private Image hair;
        [SerializeField] private Image beard;
        [SerializeField] private Image emotion;
        [SerializeField] private Image eye;
        [SerializeField] private Image hat;
        [SerializeField] private Image glasses;
        [SerializeField] private Image background;
        [SerializeField] private bool squareAvatar;

        private List<int> _hatsShowingHair = new List<int>
        {
            0,
            13,
        };

        // True once SetAvatarData() or SetAvatar() has been called externally before Start() runs.
        // Prevents Start() from overwriting externally-provided data with the current user's avatar.
        private bool _dataSetExternally;

        /// <summary>
        /// When true (default) this renderer subscribes to AvatarManager.OnAvatarChanged
        /// and re-renders automatically whenever the player saves new avatar data.
        /// Set to false on the PopupAvatar live-preview renderer so it only responds to
        /// direct SetAvatarData() calls during editing, and on any renderer showing another
        /// user's avatar (community rows, another user's profile). Checked when the event fires,
        /// so it can be toggled at runtime.
        /// </summary>
        [Tooltip("Auto-refresh this renderer when the player saves avatar changes.")]
        public bool AutoRefreshOnAvatarChanged = true;

        private void Start()
        {
            // Skip auto-load if data was already provided externally (e.g. leaderboard list items).
            if (_dataSetExternally) return;

            // Initial render using saved data (or defaults if AvatarManager not ready yet).
            var data = AvatarManager.Instance != null
                ? AvatarManager.Instance.GetData()
                : UserAvatarData.Default();
            SetAvatarData(data);
        }

        private void OnEnable()
        {
            // Subscribe regardless of the flag — OnAvatarChanged checks it, so an owner can flip it
            // after this OnEnable (e.g. PopupProfile switching between own / other profile).
            if (AvatarManager.Instance != null)
            {
                AvatarManager.Instance.OnAvatarChanged += OnAvatarChanged;
            }
        }

        private void OnDisable()
        {
            if (AvatarManager.Instance != null)
            {
                AvatarManager.Instance.OnAvatarChanged -= OnAvatarChanged;
            }
        }

        private void OnAvatarChanged(UserAvatarData data)
        {
            if (!AutoRefreshOnAvatarChanged) return;
            SetAvatarData(data);
        }

        /// <summary>
        /// Full avatar data including colors.  Used by PopupProfile and PopupAvatar.
        /// Colors are applied as a single tint (editor approximation of the React
        /// two-layer white-sprite + color-overlay technique).
        /// Emotion files are named Emotion_N (no "white_" prefix).
        /// </summary>
        public void SetAvatarData(UserAvatarData data)
        {
            _dataSetExternally = true;
            
            body.sprite = _config.GetDisplay(Part.Body, data.body);
            hair.sprite = _config.GetDisplay(Part.HairStyle, data.hair);
            beard.sprite = _config.GetDisplay(Part.Beard, data.beard);
            emotion.sprite = _config.GetDisplay(Part.Emotion, data.emotion);
            eye.sprite = _config.GetDisplay(Part.Eye, data.emotion);
            hat.sprite = _config.GetDisplay(Part.Hat, data.hat);
            glasses.sprite = _config.GetDisplay(Part.Glasses, data.glasses);
            background.sprite = squareAvatar
                ? _config.GetAvatarDisplay(data.background)
                : _config.GetDisplay(Part.Background, data.background);

            // Most hats fully cover the hair, so hair is hidden by default; only the hat ids in this
            // list keep the hair layer visible.
            hair.enabled = _hatsShowingHair.Contains(data.hat);
            
            body.color = Helpers.ParseHex(data.clothesColor);
            head.color = Helpers.ParseHex(data.skinColor);
            hair.color = Helpers.ParseHex(data.hairColor);
            beard.color = Helpers.ParseHex(data.beardColor);
            eye.color = Helpers.ParseHex(data.eyeColor);
            hat.color = Helpers.ParseHex(data.hatColor);
            glasses.color = Helpers.ParseHex(data.glassesColor);
            background.color = data.background == 0 ? Helpers.ParseHex(data.backgroundColor) : Color.white;
        }
    }
}

