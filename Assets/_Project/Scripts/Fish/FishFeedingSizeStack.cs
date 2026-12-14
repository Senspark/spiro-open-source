using UnityEngine;

/// "Well fed" size buff for one fish, granted by <see cref="FeedingScene"/> when the fish is fed
/// (premium only). The authoritative state — up to 3 stacks, each an absolute 5-minute expiry — lives
/// in <see cref="FishFeedingBuffStore"/> keyed by fish id, so it persists across leaving/re-entering
/// FeedingScene and across app restarts (see docs/feeding_scene.md). This component is just the
/// in-scene view: it reflects the store's active stack count onto the fish node's localScale while the
/// fish exists, and is added dynamically (never wired on the prefab). Scale steps 110% → 121% → 133%.
public class FishFeedingSizeStack : MonoBehaviour
{
    // Poll the store on this cadence (not every frame) to retire stacks whose real-time expiry passed.
    private const float POLL_INTERVAL = 1f;

    private int _fishId = int.MinValue;
    private int _appliedStacks; // how many ×STACK_MULTIPLIER factors are currently baked into localScale
    private float _pollTimer;

    public int StackCount => FishFeedingBuffStore.GetActiveCount(FishId);

    // Size multiplier this buff currently applies (1 with no stacks, up to 1.331 at 3). Used to grow
    // the tap hitbox in step with the visual size.
    public float CurrentMultiplier => Mathf.Pow(FishFeedingBuffStore.STACK_MULTIPLIER, StackCount);

    private int FishId
    {
        get
        {
            if (_fishId == int.MinValue)
            {
                var view = GetComponent<FishViewRenderer>();
                _fishId = view != null ? view.GetFishId() : -1;
            }
            return _fishId;
        }
    }

    // Restore the buffed size from the store when the fish (re)spawns into the scene.
    private void Start() => SyncScale();

    private void Update()
    {
        _pollTimer += Time.deltaTime;
        if (_pollTimer < POLL_INTERVAL) return;
        _pollTimer = 0f;
        SyncScale();
    }

    /// <summary>Grant one feed's worth of buff. Returns false when already at max (only refreshed a timer).</summary>
    public bool TryAddStack()
    {
        int before = FishFeedingBuffStore.GetActiveCount(FishId);
        FishFeedingBuffStore.AddStack(FishId);
        SyncScale();
        return FishFeedingBuffStore.GetActiveCount(FishId) > before;
    }

    /// <summary>
    /// Immediately undo all baked buff scale, returning the fish node to its base size. Used by the
    /// "Reset Fish Size" cheat (which also clears the store, so this won't re-apply on the next poll).
    /// </summary>
    public void ResetToBase()
    {
        while (_appliedStacks > 0)
        {
            transform.localScale /= FishFeedingBuffStore.STACK_MULTIPLIER;
            _appliedStacks--;
        }
    }

    // Bake localScale up/down so it matches the store's active stack count (the source of truth).
    private void SyncScale()
    {
        int target = FishFeedingBuffStore.GetActiveCount(FishId);
        while (_appliedStacks < target)
        {
            transform.localScale *= FishFeedingBuffStore.STACK_MULTIPLIER;
            _appliedStacks++;
        }
        while (_appliedStacks > target)
        {
            transform.localScale /= FishFeedingBuffStore.STACK_MULTIPLIER;
            _appliedStacks--;
        }
    }
}
