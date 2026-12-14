using UnityEngine;

public class TailEffect : MonoBehaviour
{
    public float scaleFactor = 1.15f;
    public float animationDuration = 2.0f;
    private float targetDuration = 2.0f;
    private float durationChangeSpeed = 3.0f;

    [SerializeField] private bool useRandomOffset = true;
    public float skewFactor = 7f;

    [SerializeField] private float skewSpeedMultiplier = 1.5f;

    private float originalScaleX;
    private float originalScaleY;
    private float originalRotationZ;
    private float time;
    private float randomOffset;

    void Awake()
    {
        originalScaleX = transform.localScale.x;
        originalScaleY = transform.localScale.y;
        originalRotationZ = transform.localEulerAngles.z;

        if (useRandomOffset)
            randomOffset = Random.Range(0f, Mathf.PI * 2f);
    }

    /// <summary>
    /// Called by FishViewRenderer each frame.
    /// </summary>
    public void CustomUpdate(float dt)
    {
        // Smooth duration transition
        if (Mathf.Abs(animationDuration - targetDuration) > 0.05f)
        {
            float diff = targetDuration - animationDuration;
            float maxChange = durationChangeSpeed * dt;
            animationDuration = Mathf.Abs(diff) <= maxChange
                ? targetDuration
                : animationDuration + Mathf.Sign(diff) * maxChange;
        }

        time += dt;

        float frequency = (2f * Mathf.PI) / animationDuration;
        float sineValue = Mathf.Sin(time * frequency + randomOffset);
        float scaleMultiplier = 1.0f + (scaleFactor - 1.0f) * (sineValue + 1.0f) / 2.0f;

        // Skew approximated as rotation
        float skewFrequency = frequency * skewSpeedMultiplier;
        float skewSineValue = Mathf.Sin(time * skewFrequency + randomOffset * 0.7f);
        float rotationAmount = skewSineValue * skewFactor;

        var scale = transform.localScale;
        scale.x = originalScaleX * scaleMultiplier;
        scale.y = originalScaleY * scaleMultiplier;
        transform.localScale = scale;

        var euler = transform.localEulerAngles;
        euler.z = originalRotationZ + rotationAmount;
        transform.localEulerAngles = euler;
    }

    public void PauseAnimation() => enabled = false;
    public void ResumeAnimation() => enabled = true;
    public void SetScaleFactor(float newFactor) => scaleFactor = newFactor;
    public void SetAnimationSpeed(float newDuration) => animationDuration = newDuration;
    public void SetFishSpeed(float speed) { /* Not used anymore */ }
}
