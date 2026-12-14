using UnityEngine;

/// <summary>
/// SpriteRenderer counterpart of <see cref="WaveShaderEffect"/>: applies the
/// same vertical-ripple wave shader effect to a sprite using a single material.
/// Adjust amplitude/frequency/speed in the Inspector.
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(SpriteRenderer))]
public class SpriteWaveShaderEffect : MonoBehaviour
{
    private static readonly int AmplitudeId = Shader.PropertyToID("_WaveAmplitude");
    private static readonly int FrequencyId = Shader.PropertyToID("_WaveFrequency");
    private static readonly int SpeedId = Shader.PropertyToID("_WaveSpeed");
    private static readonly int Amplitude2Id = Shader.PropertyToID("_WaveAmplitude2");
    private static readonly int Frequency2Id = Shader.PropertyToID("_WaveFrequency2");
    private static readonly int Speed2Id = Shader.PropertyToID("_WaveSpeed2");
    private static readonly int EdgeFadeId = Shader.PropertyToID("_WaveEdgeFade");

    public const float DefaultAmplitude = 0.006f;
    public const float DefaultFrequency = 7f;
    public const float DefaultSpeed = 2.5f;
    public const float DefaultAmplitude2 = 0f;
    public const float DefaultFrequency2 = 35f;
    public const float DefaultSpeed2 = 1.5f;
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
    [Tooltip("Fades the wave out near the left/right edges so they stay fixed and don't reveal what's behind the sprite.")]
    [SerializeField, Range(0, 0.5f)] private float edgeFade = DefaultEdgeFade;

    private SpriteRenderer spriteRenderer;
    private Material runtimeMaterial;
    private Material originalMaterial;
    private bool scaleDirty;

    private void OnEnable()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        originalMaterial = spriteRenderer.sharedMaterial;

        var shader = waveShader != null ? waveShader : Shader.Find("Custom/UIWaveEffect");
        if (shader == null)
        {
            LogManager.LogWarning("[SpriteWaveShaderEffect] Could not find shader 'Custom/UIWaveEffect'.");
            return;
        }

        runtimeMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        spriteRenderer.material = runtimeMaterial;
        ApplyProperties();

        scaleDirty = true;
    }

    private void Update()
    {
        if (scaleDirty)
        {
            scaleDirty = !ScaleToFillCamera();
        }
    }

    private void OnDisable()
    {
        if (spriteRenderer != null) spriteRenderer.sharedMaterial = originalMaterial;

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
    /// </summary>
    public void SetSpeedMultiplier(float multiplier)
    {
        speed = DefaultSpeed * multiplier;
        speed2 = DefaultSpeed2 * multiplier;
        ApplyProperties();
    }

    /// <summary>
    /// Stretches this sprite independently on each axis so it exactly
    /// matches the main camera's view width and height, with no crop and
    /// no letterbox.
    /// </summary>
    public bool ScaleToFillCamera()
    {
        if (spriteRenderer == null) spriteRenderer = GetComponent<SpriteRenderer>();
        if (!spriteRenderer || !spriteRenderer.sprite) return false;

        var cam = Camera.main;
        if (!cam) return false;

        float worldHeight = cam.orthographicSize * 2f;
        float worldWidth = worldHeight * cam.aspect;

        var bounds = spriteRenderer.sprite.bounds;
        float scaleX = worldWidth / bounds.size.x;
        float scaleY = worldHeight / bounds.size.y;
        transform.localScale = new Vector3(scaleX, scaleY, 1f);

        var camPos = cam.transform.position;
        var pos = transform.position;
        transform.position = new Vector3(camPos.x, camPos.y, pos.z);

        return true;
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
