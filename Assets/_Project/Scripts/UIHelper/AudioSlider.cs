using UnityEngine;
using UnityEngine.UI;

// Attach directly to the audio-progress Slider in the scene. Registers itself with
// AudioController.Instance on enable so AudioController no longer needs an Inspector-assigned
// reference to a specific slider — any scene that has one of these wired up will drive it.
[RequireComponent(typeof(Slider))]
public class AudioSlider : MonoBehaviour
{
    public Slider Slider { get; private set; }

    private void Awake()
    {
        Slider = GetComponent<Slider>();
    }

    private void OnEnable()
    {
        AudioController.Instance?.RegisterAudioSlider(this);
    }

    private void OnDisable()
    {
        AudioController.Instance?.UnregisterAudioSlider(this);
    }
}
