using DG.Tweening;
using UnityEngine;

/// <summary>
/// One food pellet for the FeedFish2 mechanic. Spawned by <see cref="DecorSpawnService.SpawnFood"/>
/// under the fish WorldLayer, so its <c>localPosition</c> is exactly the sim coordinate the
/// <see cref="FeedingScene"/> proximity check compares against fish positions.
///
/// A fish "eats" the pellet by reaching it; FeedingScene owns the detection loop and calls
/// <see cref="Consume"/>, which fades the pellet out over <see cref="FadeDurationRatio"/> ×
/// FISH_FEED_TIME and then destroys it.
/// </summary>
public class FishFood : MonoBehaviour
{
    // Pellet fades to transparent over this fraction of the feed window before it is destroyed.
    private const float FadeDurationRatio = 0.75f;

    public bool Consumed { get; private set; }
    public float Age { get; private set; }

    /// Sim-space position (== localPosition under WorldLayer), used by the FeedingScene distance check.
    /// The pellet gently bobs/sways around its spawn anchor, so this tracks the drawn position — the
    /// float is small and bounded (a sine around the anchor), and fish eat by proximity to it, so the
    /// eat point always matches what's on screen.
    public Vector2 SimPosition => transform.localPosition;

    [SerializeField] private SpriteRenderer sprite;

    [Header("Floating (hover) effect")]
    [SerializeField, Tooltip("Vertical bob amplitude in world units.")]
    private float bobAmplitude = 0.1f;
    [SerializeField, Tooltip("Vertical bob speed (cycles per second).")]
    private float bobFrequency = 0.6f;
    [SerializeField, Tooltip("Horizontal sway amplitude in world units.")]
    private float swayAmplitude = 0.05f;
    [SerializeField, Tooltip("Horizontal sway speed (cycles per second).")]
    private float swayFrequency = 0.4f;

    // Spawn position the float oscillates around. Captured in Start (not Awake) because SpawnFood sets
    // localPosition right after Instantiate, which can be after a prefab-carried FishFood's Awake ran.
    private Vector2 _anchor;
    private bool _anchored;
    private float _phase; // per-pellet random phase so pellets don't bob in lockstep

    // Consume's fade + delayed-destroy tweens, tracked so OnDestroy can kill them if the pellet is
    // destroyed early (e.g. FeedingScene.ClearAllFood on scene exit) while a fade is still running.
    private Tween _fadeTween;
    private Tween _destroyTween;

    private void Start()
    {
        _anchor = transform.localPosition;
        _anchored = true;
        _phase = Random.value * Mathf.PI * 2f;
    }

    private void Update()
    {
        Age += Time.deltaTime;
        if (_anchored) ApplyFloat();
    }

    // Gentle underwater hover: vertical bob + smaller horizontal sway around the spawn anchor.
    // Preserves z so band/sorting is untouched.
    private void ApplyFloat()
    {
        const float twoPi = Mathf.PI * 2f;
        float bob  = bobAmplitude  * Mathf.Sin(Time.time * bobFrequency  * twoPi + _phase);
        float sway = swayAmplitude * Mathf.Sin(Time.time * swayFrequency * twoPi + _phase);
        var p = transform.localPosition;
        transform.localPosition = new Vector3(_anchor.x + sway, _anchor.y + bob, p.z);
    }

    /// <summary>
    /// Match this pellet's draw order to the fish it was dropped for, so it renders at the same
    /// order-in-layer as that fish's base body sprite (see FishBuilder.GetBaseSortingOrder).
    /// </summary>
    public void SetSortingOrder(int order)
    {
        if (sprite) sprite.sortingOrder = order;
    }

    public void Consume()
    {
        if (Consumed) return;
        Consumed = true;

        float fadeDuration = FishPathConfig.FISH_FEED_TIME * FadeDurationRatio;

        if (sprite) _fadeTween = sprite.DOFade(0f, fadeDuration);

        // Destroy once the fade finishes. Kept as its own timer (not the fade's OnComplete) so a
        // pellet with no SpriteRenderer still disappears on the same schedule.
        _destroyTween = DOVirtual.DelayedCall(fadeDuration, () => Destroy(gameObject));
    }

    private void OnDestroy()
    {
        // Kill any in-flight Consume tweens so nothing keeps running against this destroyed pellet
        // (avoids DOTween target-null warnings and a dangling DelayedCall after an early Destroy).
        _fadeTween?.Kill();
        _destroyTween?.Kill();
    }
}