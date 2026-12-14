using UnityEngine;

public class FinEffect : MonoBehaviour
{
    public float skewFactorX = 6f;
    public float skewFactorY = 4f;
    public float animationDuration = 2.5f;
    public float xSpeedMultiplier = 1.0f;
    public float ySpeedMultiplier = 0.8f;

    [SerializeField] private bool useRandomOffset = true;
    public float phaseOffset = Mathf.PI / 4f;

    private float originalRotationZ;
    private float time;
    private float randomOffset;

    void Awake()
    {
        originalRotationZ = transform.localEulerAngles.z;
        if (useRandomOffset)
            randomOffset = Random.Range(0f, Mathf.PI * 2f);
    }

    /// <summary>
    /// Called by FishViewRenderer each frame (replaces Cocos update with customUpdate pattern).
    /// Unity doesn't have skew — we approximate with rotation for X-skew.
    /// </summary>
    public void CustomUpdate(float dt)
    {
        time += dt;

        float frequency = (2f * Mathf.PI) / animationDuration;

        // X-skew approximated as Z rotation
        float xFrequency = frequency * xSpeedMultiplier;
        float xSineValue = Mathf.Sin(time * xFrequency + randomOffset);
        float rotationAmount = xSineValue * skewFactorX;

        var euler = transform.localEulerAngles;
        euler.z = originalRotationZ + rotationAmount;
        transform.localEulerAngles = euler;
    }

    public void PauseAnimation() => enabled = false;
    public void ResumeAnimation() => enabled = true;
    public void SetSkewFactors(float xFactor, float yFactor) { skewFactorX = xFactor; skewFactorY = yFactor; }
    public void SetAnimationSpeed(float newDuration) => animationDuration = newDuration;
    public void SetSpeedMultipliers(float xMultiplier, float yMultiplier) { xSpeedMultiplier = xMultiplier; ySpeedMultiplier = yMultiplier; }

    public void ResetToOriginal()
    {
        var euler = transform.localEulerAngles;
        euler.z = originalRotationZ;
        transform.localEulerAngles = euler;
    }
}
