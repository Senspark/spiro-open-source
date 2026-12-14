using UnityEngine;

public interface IFishView
{
    void SetRenderingParameters(float smoothFactor, float minRotationSpeed,
        float rotationSmoothFactor, float fishWidth, float fishHeight);
    void SetViewData(FishViewData data);
    void SetCurrentState(FishState state);
    void UpdateDt(float dt);
    Vector2 GetPosition();
    float GetRotation();
    bool IsFacingLeft();
    FishFeeding GetFishFeeding();
    FishBuilder GetFishBuilder();
    // Current size multiplier of the fish node (1 at base, >1 while the feeding size buff is active).
    // Used to grow the tap/hello hitbox in step with a fed fish's on-screen size.
    float GetTapHitScale();
    // Sorting order of this fish's currently-visible renderer (higher = drawn in front). Used to
    // pick the front-most fish when a tap lands on two overlapping fish.
    int GetSortingOrder();
    // Owning fish's id (-1 if unknown). Used to key persistent per-fish runtime state, e.g. the
    // feeding size buff store.
    int GetFishId();
    void SetStartRotation(float angle, bool isFlip);
    bool IsDebugEnabled();
}
