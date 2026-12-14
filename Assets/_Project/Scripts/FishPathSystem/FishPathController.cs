using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class FishPathController : IFishBoidController
{
    private readonly FishPathContext ctx;
    private readonly FishPathParameters prm;
    private readonly FishPathStateManager stateManager;

    // Canonical (path-derived) velocities written each frame after the state update.
    // Used next frame to detect external velocity modifications (e.g. pedestal repulsion)
    // and translate them into positional nudges.
    private readonly List<Vector2> canonicalVelocities = new();
    private bool active;

    public FishPathController(
        List<IFishView> fishViews,
        List<Vector2> initialPositions,
        FishRenderingParameters renderParams,
        FishPathParameters pathParams)
    {
        prm = pathParams;
        ctx = new FishPathContext { fishName = renderParams.fishName };

        foreach (var v in fishViews) ApplyRenderParams(v, renderParams);

        for (int i = 0; i < fishViews.Count; i++)
        {
            ctx.fishViews.Add(fishViews[i]);
            ctx.positions.Add(initialPositions[i]);
            ctx.velocities.Add(Vector2.zero);
            ctx.groupOffsets.Add(Vector2.zero);
            ctx.circleAngles.Add(null);
            ctx.freePaths.Add(null);  // initial fish are always formation fish
            ctx.feedingTimers.Add(0f);
            ctx.feedShowAnim.Add(true);
            canonicalVelocities.Add(Vector2.zero);
        }

        if (fishViews.Count > 0) active = true;

        stateManager = new FishPathStateManager(ctx, prm);
        EventManager.Instance.On(EventKey.ResetFishToBeginState, ResetToBeginState);
    }

    public bool IsBigFish() =>
        ctx.fishName == FishName.L_Wisper_Eel ||
        ctx.fishName == FishName.L_Mystic_Stingray ||
        ctx.fishName == FishName.SL_Thunder_Eel ||
        ctx.fishName == FishName.SL_Void_Ray;

    public bool IsNotFish() =>
        ctx.fishName == FishName.L_Crystal_Jelly_Fish ||
        ctx.fishName == FishName.L_Crystal_Shrimp ||
        ctx.fishName == FishName.SL_Crystal_Lotus_JellyFish;

    public bool CanMoveHome()  => stateManager.CanChangeToState(FishState.HOME);

    public bool IsInTargetState() => active && stateManager.CurrentStateName == FishState.TARGET;

    // Feeding is a per-fish overlay independent of the layer's FSM (see ctx.feedingTimers) —
    // a specific fish can be fed regardless of what state the rest of the layer is in.
    public bool CanFishBeFed(int fishIndex) =>
        fishIndex >= 0 && fishIndex < ctx.feedingTimers.Count && ctx.feedingTimers[fishIndex] <= 0f;

    public void UpdateDt(float dt)
    {
        if (!active) return;

        // Apply any external velocity delta (from ApplyMidgroundRepulsion) as a position nudge.
        // ApplyMidgroundRepulsion modifies ctx.velocities after UpdateDt returns; next frame
        // we detect the delta and apply it to positions so pedestal avoidance affects movement.
        for (int i = 0; i < ctx.positions.Count && i < canonicalVelocities.Count; i++)
        {
            var delta = ctx.velocities[i] - canonicalVelocities[i];
            if (delta.sqrMagnitude > 0.0001f)
            {
                var p = ctx.positions[i] + delta * dt;
                ClampToMovement(ref p);
                ctx.positions[i] = p;
            }
        }

        stateManager.Update(dt);

        // Snapshot path-derived velocities as canonical for next frame's delta detection
        while (canonicalVelocities.Count < ctx.velocities.Count)
            canonicalVelocities.Add(Vector2.zero);
        for (int i = 0; i < ctx.velocities.Count; i++)
            canonicalVelocities[i] = ctx.velocities[i];
    }

    public void SetTarget(Vector2 position, bool isFromUser = false)
    {
        if (!active) return;
        stateManager.ChangeState(FishState.TARGET, new TargetStateData
            { target = position, isFromUser = isFromUser });
    }

    public void SetHome(Vector2 position)
    {
        if (!active) return;
        stateManager.ChangeState(FishState.HOME, new HomeStateData { homeTarget = position });
    }

    public void ResetToBeginState() => stateManager.ChangeState(FishState.BEGIN);

    public void StartFeedingRandomFish(float feedingDuration = 0, bool excludeLastFed = true)
    {
        var candidates = new List<int>();
        for (int i = 0; i < ctx.fishViews.Count; i++)
            if (CanFishBeFed(i)) candidates.Add(i);
        if (candidates.Count == 0) return;
        StartFeedingFishAt(candidates[UnityEngine.Random.Range(0, candidates.Count)], feedingDuration);
    }

    public void StartFeedingFishAt(int fishIndex, float feedingDuration = 0)
        => StartFeedingFishesAt(new[] { fishIndex }, feedingDuration);

    public void StartFeedingFishesAt(IReadOnlyList<int> fishIndices, float feedingDuration = 0)
    {
        float dur = feedingDuration > 0f ? feedingDuration : FishPathConfig.FISH_FEED_TIME;
        foreach (var idx in fishIndices)
            if (idx >= 0 && idx < ctx.feedingTimers.Count)
            {
                ctx.feedingTimers[idx] = dur;
                ctx.feedShowAnim[idx] = true; // real feed → play the eating animation
            }
    }

    // Silent variant of the feeding hold: freezes one fish in place for `duration` seconds using the
    // same zero-velocity overlay as feeding, but WITHOUT the eating animation/food icon. Used by the
    // "say hello" gesture so the fish just stops. Reuses feedingTimers, so CanFishBeFed still gates
    // it (a fish already held/fed is skipped).
    public void HoldFishAt(int fishIndex, float duration)
    {
        if (fishIndex < 0 || fishIndex >= ctx.feedingTimers.Count) return;
        ctx.feedingTimers[fishIndex] = duration > 0f ? duration : FishPathConfig.FISH_FEED_TIME;
        ctx.feedShowAnim[fishIndex] = false; // silent hold → no eating visual
    }

    public bool StopFeeding() => false;
    public (int layerIndex, int fishIndex, float timeRemaining)? GetCurrentFeedingFish() => null;

    public void AddFish(IFishView view, Vector2 position, FishRenderingParameters renderParams, int layerIndex = 0, bool isDropIn = false)
    {
        ApplyRenderParams(view, renderParams);
        ctx.fishViews.Add(view);
        ctx.positions.Add(position);
        ctx.velocities.Add(Vector2.zero);
        ctx.groupOffsets.Add(Vector2.zero);
        ctx.circleAngles.Add(null);
        ctx.feedingTimers.Add(0f);
        ctx.feedShowAnim.Add(true);
        canonicalVelocities.Add(Vector2.zero);

        // Dropped-in fish swim an independent solo path and never join the formation.
        if (isDropIn)
        {
            // Fish always faces right at the moment of drop, so the first path must go right
            // to avoid an immediate direction flip inside the safe zone.
            var dest = PathGenerator.RandomPaddingPoint(PaddingEdge.Right, prm.safeBounds, prm.movementBounds);
            var (p0, p1, p2) = PathGenerator.BuildBezier(position, dest, prm.curvatureStrength);
            var fp = new FreeFishPath
            {
                p0 = p0, p1 = p1, p2 = p2,
                len  = PathGenerator.EstimateLength(p0, p1, p2),
                dist = 0f,
                dir  = (p2 - p0).sqrMagnitude > 0.0001f ? (p2 - p0).normalized : Vector2.right,
                lastEdge = PaddingEdge.Right,
            };
            ctx.freePaths.Add(fp);
        }
        else
        {
            ctx.freePaths.Add(null);
        }

        active = true;
    }

    public IFishView RemoveFish(int layerIndex, int fishIndex)
    {
        if (fishIndex < 0 || fishIndex >= ctx.fishViews.Count) return null;
        var removed = ctx.fishViews[fishIndex];
        ctx.fishViews.RemoveAt(fishIndex);
        ctx.positions.RemoveAt(fishIndex);
        ctx.velocities.RemoveAt(fishIndex);
        ctx.groupOffsets.RemoveAt(fishIndex);
        if (fishIndex < ctx.circleAngles.Count)   ctx.circleAngles.RemoveAt(fishIndex);
        if (fishIndex < ctx.freePaths.Count)      ctx.freePaths.RemoveAt(fishIndex);
        if (fishIndex < ctx.feedingTimers.Count)  ctx.feedingTimers.RemoveAt(fishIndex);
        if (fishIndex < ctx.feedShowAnim.Count)   ctx.feedShowAnim.RemoveAt(fishIndex);
        if (fishIndex < canonicalVelocities.Count) canonicalVelocities.RemoveAt(fishIndex);
        if (ctx.fishViews.Count == 0) active = false;
        return removed;
    }

    public IFishView RemoveFishCompatibility(int index) => RemoveFish(0, index);
    public int GetFishCount() => ctx.fishViews.Count;

    public IReadOnlyList<IFishView> GetAllFishViews() => ctx.fishViews;
    public List<Vector2> GetInternalPositions()  => ctx.positions;
    public List<Vector2> GetInternalVelocities() => ctx.velocities;

    public List<IFishView> ClearAllFish()
    {
        var removed = ctx.fishViews.ToList();
        ctx.fishViews.Clear();
        ctx.positions.Clear();
        ctx.velocities.Clear();
        ctx.groupOffsets.Clear();
        ctx.circleAngles.Clear();
        ctx.freePaths.Clear();
        ctx.feedingTimers.Clear();
        ctx.feedShowAnim.Clear();
        canonicalVelocities.Clear();

        // Reset shared path state so a freshly re-spawned group always builds a new path
        // from its spawn positions rather than inheriting the previous session's bezier.
        ctx.hasPath  = false;
        ctx.pathDist = 0f;

        // Force the FSM back to BEGIN regardless of canChange — the fish list is now empty,
        // so a lock left over from a mid-flight teardown (e.g. TARGET/HOME with
        // canChange=false) must not survive into the next scene's fish. feedingTimers is
        // already cleared above, so a fresh fish reusing this same index can't inherit a
        // stale mid-feed hold either.
        stateManager.ForceState(FishState.BEGIN);

        active = false;
        return removed;
    }

    private static void ApplyRenderParams(IFishView view, FishRenderingParameters rp)
        => view.SetRenderingParameters(rp.smoothFactor, rp.minRotationSpeed,
            rp.rotationSmoothFactor, rp.fishWidth, rp.fishHeight);

    private void ClampToMovement(ref Vector2 p)
    {
        p.x = Mathf.Clamp(p.x, prm.movementBounds.xMin + prm.fishHalfWidth,
                                 prm.movementBounds.xMax - prm.fishHalfWidth);
        p.y = Mathf.Clamp(p.y, prm.movementBounds.yMin + prm.fishHalfHeight,
                                 prm.movementBounds.yMax - prm.fishHalfHeight);
    }
}
