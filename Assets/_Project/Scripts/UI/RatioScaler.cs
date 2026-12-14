using UnityEngine;

/// <summary>
/// Scales the object it is attached to on <see cref="Awake"/> based on the screen
/// aspect ratio (height / width), mirroring the mascot scaling in
/// <c>RewardPopupController</c> / <c>StreakPopupController</c>.
///
/// The upper bound (<c>maxScale</c>) is taken from the object's own authored scale
/// in the editor, and the lower bound is 0.6 of that. The applied scale is
/// interpolated between them as the ratio goes from <see cref="minRatio"/>
/// (wide screens) to <see cref="maxRatio"/> (tall screens); ratios outside that
/// band are clamped.
/// </summary>
[RequireComponent(typeof(RectTransform))]
public class RatioScaler : MonoBehaviour
{
    [Tooltip("Aspect ratio (height / width) mapped to the smallest scale.")]
    private float minRatio = 1.33f;
    [Tooltip("Aspect ratio (height / width) mapped to the object's authored scale.")]
    private float maxRatio = 1.77f;

    private RectTransform _rectTransform;

    private void Awake()
    {
        _rectTransform = (RectTransform)transform;

        // Capture the authored scale as the upper bound before we overwrite it.
        float maxScale = _rectTransform.localScale.x;
        Apply(maxScale);
    }

    /// <summary>Recomputes and applies the scale from the current screen ratio.</summary>
    /// <param name="maxScale">Upper-bound scale (reached at <see cref="maxRatio"/>).</param>
    public void Apply(float maxScale)
    {
        if (Screen.width <= 0) return;

        float minScale = maxScale * 0.6f;
        float ratio = (float)Screen.height / Screen.width;
        float scale = Mathf.Lerp(minScale, maxScale, Mathf.InverseLerp(minRatio, maxRatio, ratio));
        _rectTransform.localScale = new Vector3(scale, scale, 1f);
    }
}