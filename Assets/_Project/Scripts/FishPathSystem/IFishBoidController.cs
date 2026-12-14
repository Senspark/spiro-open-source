using System.Collections.Generic;
using UnityEngine;

public interface IFishBoidController
{
    void UpdateDt(float dt);
    void SetTarget(Vector2 position, bool isFromUser = false);
    void SetHome(Vector2 position);
    void AddFish(IFishView fishView, Vector2 position, FishRenderingParameters renderingParameters, int layerIndex = 0, bool isDropIn = false);
    IFishView RemoveFish(int layerIndex, int fishIndex);
    IFishView RemoveFishCompatibility(int index);
    int GetFishCount();
    bool CanFishBeFed(int fishIndex);
    bool IsBigFish();
    bool IsNotFish();
    bool CanMoveHome();
    // True while the layer is actively in the TARGET state (steering to a SetTarget point). Used to
    // gate the bubble-seek boost so only groups that actually committed to swim over get sped up.
    bool IsInTargetState();
    IReadOnlyList<IFishView> GetAllFishViews();
    List<Vector2> GetInternalPositions();
    List<Vector2> GetInternalVelocities();
    List<IFishView> ClearAllFish();
    void StartFeedingRandomFish(float feedingDuration = 0, bool excludeLastFed = true);
    void StartFeedingFishAt(int fishIndex, float feedingDuration = 0);
    // Silent hold: freeze one fish in place for `duration` seconds (same overlay as feeding) but
    // without the eating animation/food icon. See FishPathController.HoldFishAt.
    void HoldFishAt(int fishIndex, float duration);
    void StartFeedingFishesAt(IReadOnlyList<int> fishIndices, float feedingDuration = 0);
    bool StopFeeding();
    (int layerIndex, int fishIndex, float timeRemaining)? GetCurrentFeedingFish();
    void ResetToBeginState();
}

public class FishRenderingParameters
{
    public FishName fishName;
    public float smoothFactor;
    public float minRotationSpeed;
    public float rotationSmoothFactor;
    public float fishWidth;
    public float fishHeight;
}

public class MovementParameters
{
    public float maxSpeed;
    public float maxForce;
}
