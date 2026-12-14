using UnityEngine;

public class BodyEffect : MonoBehaviour
{
    public float scaleFactor = 1.1f;

    [SerializeField] private float animationDuration = 2.0f;
    [SerializeField] private bool useRandomOffset = true;

    private float originalScaleY;
    private float time;
    private float randomOffset;

    void Awake()
    {
        originalScaleY = transform.localScale.y;
        if (useRandomOffset)
            randomOffset = Random.Range(0f, Mathf.PI * 2f);
    }

    void Update()
    {
        time += Time.deltaTime;

        float frequency = (2f * Mathf.PI) / animationDuration;
        float sineValue = Mathf.Sin(time * frequency + randomOffset);
        float scaleMultiplier = 1.0f + (scaleFactor - 1.0f) * (sineValue + 1.0f) / 2.0f;

        var scale = transform.localScale;
        scale.y = originalScaleY * scaleMultiplier;
        transform.localScale = scale;
    }

    public void PauseAnimation() => enabled = false;
    public void ResumeAnimation() => enabled = true;
    public void SetScaleFactor(float newFactor) => scaleFactor = newFactor;
    public void SetAnimationSpeed(float newDuration) => animationDuration = newDuration;
}
