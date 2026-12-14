using System;
using UnityEngine;

public class NormalPathState : BaseFishPathState
{
    public override FishState StateName => FishState.NORMAL;
    protected float speedMul = 1f;
    private const float DIR_SMOOTH_SPEED = 2f;

    protected PaddingEdge lastEdge = PaddingEdge.Right;
    private bool groupFlipState;

    public NormalPathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override void Enter(object data = null)
    {
        Log("Enter NORMAL");

        // Mirror original NormalFishState: redirect to the current game mode state if needed
        var mode = GameModeManager.Instance.CurrentFishState;
        if (mode != StateName)
        {
            // RELAX is skipped for big fish and non-fish (they stay in NORMAL)
            if (mode == FishState.RELAX && (IsBigFish() || IsNotFish()))
            {
                // Fall through: stay as NORMAL with speed multiplier
            }
            else
            {
                changeState(mode, null);
                return;
            }
        }

        speedMul = GameModeManager.Instance.CurrentFish.speed;
        StartPathState();
    }

    // Called by all subclasses after setting speedMul
    protected void StartPathState()
    {
        if (ctx.hasPath && ctx.groupOffsets.Count == ctx.fishViews.Count)
        {
            // Mid-swim mode change: keep the path the group is already on.
            // Only speedMul was updated — position, heading, and formation are preserved
            // so the user sees no jump.
            //
            // Derive lastEdge from the travel direction rather than pathP2's position.
            // pathP2 from TARGET's exit bezier is clamped to movementBounds and can land
            // on a corner (e.g. bottom-left), making CurrentEdgeFromPosition flip between
            // Left and Bottom. EdgeFromTravelDir uses the dominant axis of the heading,
            // so OppositeEdge always returns the correct opposite side (not a perpendicular
            // side that would require a visible group flip post-TARGET).
            lastEdge = PathGenerator.EdgeFromTravelDir(ctx.pathTravelDir);
            // Use the smoothed direction for flip-state init so a post-TARGET entry where
            // smoothedTravelDir lags slightly behind pathTravelDir doesn't trigger a snap-flip.
            groupFlipState = ctx.smoothedTravelDir.x < 0;
        }
        else
        {
            // First time entering this state (or path was reset / fish count changed):
            // build a fresh path from the group's current real positions.
            ctx.pathGroupCenter = GetAveragePosition();
            lastEdge = PathGenerator.CurrentEdgeFromPosition(ctx.pathGroupCenter, prm.safeBounds);
            InitNewPath();
        }
        isInit = true;
    }

    public override void Exit()
    {
        Log($"Exit {StateName}");
        isInit = false;
    }

    public override void Update(float dt)
    {
        if (!isInit) return;

        // Defensive: if fish were added after the path was built (e.g. cheat drop-in),
        // regenerate formation offsets so they get a real slot instead of Vector2.zero.
        if (ctx.groupOffsets.Count != ctx.fishViews.Count)
            PathGenerator.GenerateFormationOffsets(ctx.groupOffsets, ctx.fishViews.Count, GetFormationSpread());

        // Re-read speed from manager each frame so AutoPlay mode-changes (via SetFishState)
        // take effect without requiring a path reset.
        speedMul = GameModeManager.Instance.CurrentFish.speed;
        float speed = prm.maxSpeed * speedMul;
        float sDt   = dt * speedMul;

        // Advance distance along the path
        ctx.pathDist += speed * sDt;

        float progressFraction = ctx.pathLen > 0f ? ctx.pathDist / ctx.pathLen : 1f;
        // Re-path only once all formation fish are fully off-screen (invisible transition).
        // Safety cap: if the path runs very long (deep formation can't clear quickly),
        // force a re-path so the group doesn't coast forever.
        bool allOut  = progressFraction > FishPathConfig.MIN_PATH_PROGRESS_FRACTION
                       && AllFishOutsideSafeBounds();
        bool stalled = progressFraction > FishPathConfig.MAX_PATH_PROGRESS_FRACTION;

        if (allOut || stalled)
        {
            // Snap virtual center to actual fish positions before re-pathing so the new
            // bezier doesn't start from an unclamped off-screen point.
            ctx.pathGroupCenter = GetAveragePosition();
            lastEdge = PathGenerator.OppositeEdge(lastEdge);
            InitNewPath();
            return;
        }

        // Advance group center along bezier while within the path; glide past the end
        // in the last known heading so trailing fish continue off-screen before re-path.
        if (progressFraction < 1f)
        {
            float t = ctx.pathDist / ctx.pathLen;
            ctx.pathGroupCenter = PathGenerator.EvalBezier(t, ctx.pathP0, ctx.pathP1, ctx.pathP2);
            var tangent = PathGenerator.EvalBezierTangent(t, ctx.pathP0, ctx.pathP1, ctx.pathP2);
            if (tangent.sqrMagnitude > 0.0001f) ctx.pathTravelDir = tangent.normalized;
        }
        else
        {
            // Glide past path end: advance the virtual center unclamped so trailing fish
            // can catch up and exit SafeBounds. Individual fish positions are still clamped.
            ctx.pathGroupCenter += ctx.pathTravelDir * speed * dt;
        }

        float lerpFactor = Mathf.Clamp01(DIR_SMOOTH_SPEED * dt);
        ctx.smoothedTravelDir = Vector2.Lerp(ctx.smoothedTravelDir, ctx.pathTravelDir, lerpFactor);
        if (ctx.smoothedTravelDir.sqrMagnitude > 0.0001f) ctx.smoothedTravelDir = ctx.smoothedTravelDir.normalized;
        else ctx.smoothedTravelDir = ctx.pathTravelDir;
        float rot = RotationFromDir(ctx.smoothedTravelDir);

        // Synchronize flip state across the whole group so no fish faces the wrong way.
        const float FLOCK_H = 25f;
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
    }

    private void InitNewPath()
    {
        var dest = PathGenerator.RandomPaddingPoint(lastEdge, prm.safeBounds, prm.movementBounds);
        (ctx.pathP0, ctx.pathP1, ctx.pathP2) = PathGenerator.BuildBezier(
            ctx.pathGroupCenter, dest, prm.curvatureStrength);
        ctx.pathLen  = PathGenerator.EstimateLength(ctx.pathP0, ctx.pathP1, ctx.pathP2);
        ctx.pathDist = 0f;
        ctx.pathTravelDir = (ctx.pathP2 - ctx.pathP0).sqrMagnitude > 0.0001f
            ? (ctx.pathP2 - ctx.pathP0).normalized
            : Vector2.right;
        ctx.hasPath = true;
        groupFlipState = ctx.pathTravelDir.x < 0;
        ctx.smoothedTravelDir = ctx.pathTravelDir;
        PathGenerator.GenerateFormationOffsets(ctx.groupOffsets, ctx.fishViews.Count, GetFormationSpread());
    }

    // Overridden by FocusPathState to tighten the spread
    protected virtual float GetFormationSpread() => prm.groupSpread;
}
