using UnityEngine;
using UnityEngine.EventSystems;

namespace Utilities
{
    /// <summary>
    /// Fires a haptic pulse on every physical pointer-down (tap) on the GameObject it is attached to.
    /// Used on a <c>TMP_InputField</c> where <c>onSelect</c> is unreliable for tap feedback on device:
    /// it only fires on a *selection change*, so a first tap that the EventSystem doesn't register as a
    /// new selection — or a re-tap while already focused — produces no feedback. Pointer-down always
    /// fires on the actual touch. Add it via code (no prefab edit); it coexists with the input field's
    /// own pointer handling since the EventSystem dispatches the event to every handler on the object.
    /// </summary>
    [DisallowMultipleComponent]
    public class PointerDownVibrator : MonoBehaviour, IPointerDownHandler
    {
        [SerializeField] private VibrationStrength strength = VibrationStrength.Medium;

        public void OnPointerDown(PointerEventData eventData) => VibrationHelper.Vibrate(strength);
    }
}
