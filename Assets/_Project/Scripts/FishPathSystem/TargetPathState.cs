using System;
using UnityEngine;

public class TargetPathState : BaseFishPathState
{
    public override FishState StateName => FishState.TARGET;

    private Vector2 targetPos;
    private bool isFromUser;
    private bool hasReached;
    private bool canChange;
    private float speedMul = 1.8f;
    private bool groupFlipState;
    private FishState modeAtEntry;

    private const float FLOCK_H = 25f;

    private Vector2 smoothedTravelDir;
    private const float DIR_SMOOTH_SPEED = 2f;

    // Chord direction from group start to target, captured at Enter.
    private Vector2 entryChordDir;

    private float exitBlendTimer;
    private const float EXIT_BLEND_DURATION = 0.5f;
    private float speedMulAtArrival;
    private float normalSpeedMulTarget;

    public TargetPathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override bool CanChangeState(FishState s) => canChange;

    public override void Enter(object data = null)
    {
        Log("Enter TARGET");

        if (data is not TargetStateData td)
        {
            canChange = true;
            changeState(FishState.NORMAL, null);
            return;
        }

        // Priority: an active user-target cannot be displaced by a non-user command
        if (isFromUser && !hasReached && !td.isFromUser)
        {
            Log("TARGET: ignoring non-user target while tracking user target");
            canChange = true;
            changeState(FishState.NORMAL, null);
            return;
        }

        // Whole-group facing gate: ignore if group would need to flip to face the target
        if (!GroupFacesDirection(td.target))
        {
            Log("TARGET: group facing away — ignoring");
            canChange = true;
            changeState(FishState.NORMAL, null);
            return;
        }

        targetPos      = td.target;
        isFromUser     = td.isFromUser;
        hasReached     = false;
        canChange      = false;
        exitBlendTimer = 0f;
        speedMul       = 1.8f;
        modeAtEntry    = GameModeManager.Instance.CurrentFishState;

        var avgVelEntry = GetAverageVelocity();
        smoothedTravelDir = avgVelEntry.sqrMagnitude > 0.0001f
            ? avgVelEntry.normalized
            : (ctx.pathTravelDir.sqrMagnitude > 0.0001f ? ctx.pathTravelDir.normalized : Vector2.right);
        ctx.smoothedTravelDir = smoothedTravelDir;

        var start = GetAveragePosition();
        // Straight-line path to target (curvature = 0)
        (ctx.pathP0, ctx.pathP1, ctx.pathP2) = PathGenerator.BuildBezier(start, targetPos, 0f);
        ctx.pathLen       = PathGenerator.EstimateLength(ctx.pathP0, ctx.pathP1, ctx.pathP2);
        ctx.pathDist      = 0f;
        entryChordDir     = (targetPos - start).sqrMagnitude > 0.0001f
            ? (targetPos - start).normalized : Vector2.right;
        ctx.pathTravelDir = entryChordDir;
        ctx.pathGroupCenter = start;
        ctx.hasPath         = true;

        // Re-express each fish's formation offset in the new travel direction's frame
        // so its world position is unchanged.
        var newDir  = ctx.pathTravelDir;
        var newPerp = new Vector2(-newDir.y, newDir.x);
        for (int i = 0; i < ctx.groupOffsets.Count && i < ctx.positions.Count; i++)
        {
            var worldOff = ctx.positions[i] - start;
            ctx.groupOffsets[i] = new Vector2(
                Vector2.Dot(worldOff, newDir),
                Vector2.Dot(worldOff, newPerp));
        }
        PathGenerator.ExtendFormationOffsets(ctx.groupOffsets, ctx.fishViews.Count, prm.groupSpread);

        groupFlipState = smoothedTravelDir.x < 0f;
        isInit = true;
    }

    public override void Exit()
    {
        Log("Exit TARGET");
        isInit         = false;
        isFromUser     = false;
        hasReached     = false;
        exitBlendTimer = 0f;
    }

    public override void Update(float dt)
    {
        if (!isInit) return;

        // Cancel TARGET if the game mode changed since we entered.
        if (GameModeManager.Instance.CurrentFishState != modeAtEntry)
        {
            canChange = true;
            changeState(FishState.NORMAL, null);
            return;
        }

        float speed = prm.maxSpeed * speedMul;

        ctx.pathDist += speed * dt;
        float t = Mathf.Clamp01(ctx.pathLen > 0f ? ctx.pathDist / ctx.pathLen : 1f);
        ctx.pathGroupCenter = PathGenerator.EvalBezier(t, ctx.pathP0, ctx.pathP1, ctx.pathP2);

        var tangent = PathGenerator.EvalBezierTangent(t, ctx.pathP0, ctx.pathP1, ctx.pathP2);
        if (tangent.sqrMagnitude > 0.0001f) ctx.pathTravelDir = tangent.normalized;

        float lerpFactor = Mathf.Clamp01(DIR_SMOOTH_SPEED * dt);
        smoothedTravelDir = Vector2.Lerp(smoothedTravelDir, ctx.pathTravelDir, lerpFactor);
        if (smoothedTravelDir.sqrMagnitude > 0.0001f) smoothedTravelDir = smoothedTravelDir.normalized;
        else smoothedTravelDir = ctx.pathTravelDir;
        ctx.smoothedTravelDir = smoothedTravelDir;

        if (!hasReached)
        {
            bool arrived = (GetAveragePosition() - targetPos).magnitude < FishPathConfig.TARGET_ARRIVAL_DISTANCE
                        || ctx.pathDist >= ctx.pathLen;
            if (arrived)
            {
                hasReached = true;

                var preArrivalCenter = ctx.pathGroupCenter;
                var preArrivalDir    = ctx.pathTravelDir;

                var avgPos   = GetAveragePosition();
                float exitDist = Mathf.Max(prm.movementBounds.width, prm.movementBounds.height);
                var rawDest  = avgPos + entryChordDir * exitDist;
                var dest     = new Vector2(
                    Mathf.Clamp(rawDest.x, prm.movementBounds.xMin, prm.movementBounds.xMax),
                    Mathf.Clamp(rawDest.y, prm.movementBounds.yMin, prm.movementBounds.yMax));

                (ctx.pathP0, ctx.pathP1, ctx.pathP2) = PathGenerator.BuildBezier(avgPos, dest, 0f);
                ctx.pathLen         = PathGenerator.EstimateLength(ctx.pathP0, ctx.pathP1, ctx.pathP2);
                ctx.pathDist        = 0f;
                ctx.pathGroupCenter = avgPos;
                ctx.pathTravelDir   = entryChordDir;

                var tDir  = entryChordDir;
                var tPerp = new Vector2(-tDir.y, tDir.x);
                for (int i = 0; i < ctx.groupOffsets.Count; i++)
                {
                    var idealPos = preArrivalCenter
                                 + PathGenerator.LocalToWorld(ctx.groupOffsets[i], preArrivalDir);
                    var worldOff = idealPos - avgPos;
                    ctx.groupOffsets[i] = new Vector2(
                        Vector2.Dot(worldOff, tDir),
                        Vector2.Dot(worldOff, tPerp));
                }

                exitBlendTimer       = EXIT_BLEND_DURATION;
                speedMulAtArrival    = speedMul;
                normalSpeedMulTarget = GameModeManager.Instance.CurrentFish.speed;
            }
        }
        else
        {
            exitBlendTimer -= dt;
            float blendProgress = Mathf.Clamp01(1f - exitBlendTimer / EXIT_BLEND_DURATION);
            speedMul = Mathf.Lerp(speedMulAtArrival, normalSpeedMulTarget, blendProgress);
            if (exitBlendTimer <= 0f)
            {
                speedMul = normalSpeedMulTarget;
                canChange = true;
                changeState(FishState.NORMAL, null);
                return;
            }
        }

        float rot = RotationFromDir(smoothedTravelDir);

        float absRot = Mathf.Abs(rot);
        if (!groupFlipState && absRot > 90f + FLOCK_H) groupFlipState = true;
        else if (groupFlipState && absRot < 90f - FLOCK_H) groupFlipState = false;

        bool inGroup = ctx.fishViews.Count > 1;
        for (int i = 0; i < ctx.fishViews.Count; i++)
        {
            if (UpdateFeedingFish(i, dt)) continue;
            if (UpdateFreeFish(i, dt)) continue;
            var off = i < ctx.groupOffsets.Count ? ctx.groupOffsets[i] : Vector2.zero;
            var tp  = ctx.pathGroupCenter + PathGenerator.LocalToWorld(off, ctx.pathTravelDir);
            ClampToMovement(ref tp);
            tp = ApplySeparation(i, tp);
            ctx.positions[i]  = tp;
            ctx.velocities[i] = ctx.pathTravelDir * speed;
            SetFishView(ctx.fishViews[i], new FishViewData
            {
                position     = tp,
                rotation     = rot,
                velocity     = ctx.velocities[i],
                hasNeighbors = inGroup,
                forceFlip    = inGroup ? (bool?)groupFlipState : null,
            });
            ctx.fishViews[i].UpdateDt(dt);
        }

        DrawPathDebug();
        DrawTargetDebug();
    }

    private void DrawTargetDebug()
    {
        if (!FishPathConfig.ShowPathDebug) return;

        var targetColor = new Color(1f, 0.5f, 0f);
        DrawCross((Vector3)targetPos, 0.35f, targetColor);

        for (int i = 0; i < ctx.positions.Count; i++)
        {
            if (IsFreeFish(i)) continue;
            Debug.DrawLine((Vector3)ctx.positions[i], (Vector3)targetPos, Color.blue);
        }
    }
}
