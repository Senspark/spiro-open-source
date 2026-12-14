using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Attach to any GameObject with an Image component to apply a vertical-ripple
/// wave shader effect using a single sprite (replacement for frame-by-frame
/// wave animations). Adjust amplitude/frequency/speed in the Inspector.
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(Image))]
public class WaveShaderEffect : MonoBehaviour
{
    private static readonly int AmplitudeId = Shader.PropertyToID("_WaveAmplitude");
    private static readonly int FrequencyId = Shader.PropertyToID("_WaveFrequency");
    private static readonly int SpeedId = Shader.PropertyToID("_WaveSpeed");
    private static readonly int Amplitude2Id = Shader.PropertyToID("_WaveAmplitude2");
    private static readonly int Frequency2Id = Shader.PropertyToID("_WaveFrequency2");
    private static readonly int Speed2Id = Shader.PropertyToID("_WaveSpeed2");
    private static readonly int EdgeFadeId = Shader.PropertyToID("_WaveEdgeFade");

    public const float DefaultAmplitude = 0.02f;
    public const float DefaultFrequency = 3.5f;
    public const float DefaultAmplitude2 = 0f;
    public const float DefaultFrequency2 = 20f;
    // Kept equal to the sprite background's (SpriteWaveShaderEffect). The two share the
    // Custom/UIWaveEffect shader and cover the same screen area, and BackgroundAnimationUI also copies
    // the sprite background's amplitude + frequency at runtime (see BackgroundAnimationUI.Awake), so
    // with the same amplitude/frequency/speed the UI background waves identically to the aquarium
    // sprite background rather than looking faster/bigger.
    public const float DefaultSpeed = SpriteWaveShaderEffect.DefaultSpeed;
    public const float DefaultSpeed2 = SpriteWaveShaderEffect.DefaultSpeed2;
    public const float DefaultEdgeFade = 0.1f;

    [SerializeField] private Shader waveShader;

    [SerializeField] private float amplitude = DefaultAmplitude;
    [SerializeField] private float frequency = DefaultFrequency;
    [SerializeField] private float speed = DefaultSpeed;

    [Header("Small Waves (extra ripple layer)")]
    [SerializeField] private float amplitude2 = DefaultAmplitude2;
    [SerializeField] private float frequency2 = DefaultFrequency2;
    [SerializeField] private float speed2 = DefaultSpeed2;

    [Header("Edges")]
    [Tooltip("Fades the wave out near the left/right edges so they stay fixed and don't reveal what's behind the image.")]
    [SerializeField, Range(0, 0.5f)] private float edgeFade = DefaultEdgeFade;

    private Image image;
    private Material runtimeMaterial;
    private Material originalMaterial;

    private void OnEnable()
    {
        image = GetComponent<Image>();
        originalMaterial = image.material;

        var shader = waveShader != null ? waveShader : Shader.Find("Custom/UIWaveEffect");
        if (shader == null)
        {
            LogManager.LogWarning("[WaveShaderEffect] Could not find shader 'Custom/UIWaveEffect'.");
            return;
        }

        runtimeMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        image.material = runtimeMaterial;
        ApplyProperties();
    }

    private void OnDisable()
    {
        if (image != null) image.material = originalMaterial;

        if (runtimeMaterial != null)
        {
            if (Application.isPlaying) Destroy(runtimeMaterial);
            else DestroyImmediate(runtimeMaterial);
            runtimeMaterial = null;
        }
    }

    private void OnValidate()
    {
        ApplyProperties();
    }

    private void ApplyProperties()
    {
        if (runtimeMaterial == null) return;

        runtimeMaterial.SetFloat(AmplitudeId, amplitude);
        runtimeMaterial.SetFloat(FrequencyId, frequency);
        runtimeMaterial.SetFloat(SpeedId, speed);
        runtimeMaterial.SetFloat(Amplitude2Id, amplitude2);
        runtimeMaterial.SetFloat(Frequency2Id, frequency2);
        runtimeMaterial.SetFloat(Speed2Id, speed2);
        runtimeMaterial.SetFloat(EdgeFadeId, edgeFade);
    }

    public void SetAmplitude(float value)
    {
        amplitude = value;
        ApplyProperties();
    }

    public void SetFrequency(float value)
    {
        frequency = value;
        ApplyProperties();
    }

    public void SetSpeed(float value)
    {
        speed = value;
        ApplyProperties();
    }

    /// <summary>
    /// Scales both wave speeds relative to their defaults, e.g. for game-mode speed control.
    /// Mirrors <see cref="SpriteWaveShaderEffect.SetSpeedMultiplier"/> so UI and sprite backgrounds
    /// can share the same speed-driving code (see <c>BackgroundAnimationUI</c>).
    /// </summary>
    public void SetSpeedMultiplier(float multiplier)
    {
        speed = DefaultSpeed * multiplier;
        speed2 = DefaultSpeed2 * multiplier;
        ApplyProperties();
    }

    public void ResetToDefault()
    {
        amplitude = DefaultAmplitude;
        frequency = DefaultFrequency;
        speed = DefaultSpeed;
        amplitude2 = DefaultAmplitude2;
        frequency2 = DefaultFrequency2;
        speed2 = DefaultSpeed2;
        edgeFade = DefaultEdgeFade;
        ApplyProperties();
    }
}
