using System;
using System.Collections.Generic;
using UnityEngine;

public class HomePathState : BaseFishPathState
{
    public override FishState StateName => FishState.HOME;

    private Vector2 homeTarget;
    private bool isGoingHome;    // true while at least one fish is still in formation
    private bool isAtHome;       // true once all fish have left formation; timer counts down
    private float homeStayTimer;
    private bool canChange;
    private float speedMul = 1.8f;
    private FishState modeAtEntry;

    // Per-fish: false = still following group bezier, true = drifting/orbiting independently.
    private readonly List<bool> fishDetached = new();

    // Each fish individually leaves the formation when its own distance to homeTarget drops
    // below this. With BASE_SPREAD=1.5 and a 4-fish V-formation the leader detaches when the
    // group center is ~2.5 units away, flanking fish at ~1.3 units, rear fish at ~0.2 units —
    // giving a natural staggered arrival instead of a simultaneous group switch.
    private const float PER_FISH_ARRIVE_DIST = 2.5f;

    public HomePathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override bool CanChangeState(FishState s) => canChange;

    public override void Enter(object data = null)
    {
        Log("Enter HOME");

        if (data is not HomeStateData hd)
        {
            canChange = true;
            changeState(FishState.NORMAL, null);
            return;
        }

        // Whole-group facing gate: ignore if group would need to flip to face home
        if (!GroupFacesDirection(hd.homeTarget))
        {
            Log("HOME: group facing away — ignoring");
            canChange = true;
            changeState(FishState.NORMAL, null);
            return;
        }

        homeTarget    = hd.homeTarget;
        isGoingHome   = true;
        isAtHome      = false;
        homeStayTimer = 0f;
        canChange     = false;
        modeAtEntry   = GameModeManager.Instance.CurrentFishState;

        fishDetached.Clear();
        while (fishDetached.Count < ctx.fishViews.Count) fishDetached.Add(false);

        while (ctx.circleAngles.Count < ctx.fishViews.Count) ctx.circleAngles.Add(null);
        for (int i = 0; i < ctx.circleAngles.Count; i++) ctx.circleAngles[i] = null;

        var start = GetAveragePosition();
        (ctx.pathP0, ctx.pathP1, ctx.pathP2) = PathGenerator.BuildBezier(
            start, homeTarget, prm.curvatureStrength * 0.2f);
        ctx.pathLen         = PathGenerator.EstimateLength(ctx.pathP0, ctx.pathP1, ctx.pathP2);
        ctx.pathDist        = 0f;
        ctx.pathTravelDir   = (homeTarget - start).sqrMagnitude > 0.0001f
            ? (homeTarget - start).normalized : Vector2.right;
        ctx.pathGroupCenter = start;
        ctx.hasPath         = true;
        PathGenerator.ExtendFormationOffsets(ctx.groupOffsets, ctx.fishViews.Count, prm.groupSpread);
        isInit = true;
    }

    public override void Exit() { Log("Exit HOME"); isInit = false; }

    public override void Update(float dt)
    {
        if (!isInit) return;

        // Cancel HOME if the game mode changed since we entered (same as TARGET).
        if (GameModeManager.Instance.CurrentFishState != modeAtEntry)
        {
            canChange = true;
            changeState(FishState.NORMAL, null);
            return;
        }

        // Grow lists defensively in case fish were added after Enter
        while (fishDetached.Count < ctx.fishViews.Count) fishDetached.Add(true);
        while (ctx.circleAngles.Count < ctx.fishViews.Count) ctx.circleAngles.Add(null);

        // Advance the shared group bezier while any fish is still in formation
        if (isGoingHome) AdvanceGroupPath(dt);

        bool anyStillGoing = false;
        for (int i = 0; i < ctx.fishViews.Count; i++)
        {
            bool wasFed = UpdateFeedingFish(i, dt);
            if (wasFed)
            {
                // A fish held mid-feed while still en route to home must still count as
                // "in flight" — otherwise the group can conclude everyone has arrived
                // while this fish is frozen mid-swim, which stops AdvanceGroupPath and
                // permanently strands pathGroupCenter, marooning this fish near its feed
                // spot once released instead of letting it reach home.
                if (!fishDetached[i]) anyStillGoing = true;
                continue;
            }

            if (UpdateFreeFish(i, dt)) continue;

            if (!fishDetached[i])
            {
                UpdateFormationFish(i, dt);

                // Individual fish breaks from formation when it's close enough to homeTarget
                // or when the bezier path is fully traversed (safety fallback).
                bool close    = (ctx.positions[i] - homeTarget).magnitude < PER_FISH_ARRIVE_DIST;
                bool pathDone = ctx.pathDist >= ctx.pathLen;
                if (close || pathDone)
                    fishDetached[i] = true;
                else
                    anyStillGoing = true;
            }

            if (fishDetached[i])
                UpdateDetachedFish(i, dt);
        }

        // Once the last fish leaves formation, start the stay timer
        if (isGoingHome && !anyStillGoing)
        {
            isGoingHome   = false;
            isAtHome      = true;
            homeStayTimer = FishPathConfig.HOME_STAY_DURATION;
        }

        if (isAtHome)
        {
            homeStayTimer -= dt;
            if (homeStayTimer <= 0f)
            {
                isAtHome = false;
                PrepareExitPath();
                for (int i = 0; i < ctx.circleAngles.Count; i++) ctx.circleAngles[i] = null;
                canChange = true;
                changeState(FishState.NORMAL, null);
            }
        }
    }

    // Advance the shared bezier: pathDist, pathGroupCenter, pathTravelDir
    private void AdvanceGroupPath(float dt)
    {
        ctx.pathDist += prm.maxSpeed * speedMul * dt;
        float t = Mathf.Clamp01(ctx.pathLen > 0f ? ctx.pathDist / ctx.pathLen : 1f);
        ctx.pathGroupCenter = PathGenerator.EvalBezier(t, ctx.pathP0, ctx.pathP1, ctx.pathP2);
        var tangent = PathGenerator.EvalBezierTangent(t, ctx.pathP0, ctx.pathP1, ctx.pathP2);
        if (tangent.sqrMagnitude > 0.0001f) ctx.pathTravelDir = tangent.normalized;
    }

    // Move a fish that is still in formation along the bezier at its slot offset
    private void UpdateFormationFish(int i, float dt)
    {
        var off = i < ctx.groupOffsets.Count ? ctx.groupOffsets[i] : Vector2.zero;
        var tp  = ctx.pathGroupCenter + PathGenerator.LocalToWorld(off, ctx.pathTravelDir);
        ClampToMovement(ref tp);
        ctx.positions[i]  = tp;
        ctx.velocities[i] = ctx.pathTravelDir * prm.maxSpeed * speedMul;
        SetFishView(ctx.fishViews[i], new FishViewData
        {
            position     = tp,
            rotation     = RotationFromDir(ctx.pathTravelDir),
            velocity     = ctx.velocities[i],
            hasNeighbors = ctx.fishViews.Count > 1,
        });
        ctx.fishViews[i].UpdateDt(dt);
    }

    // Drift fish independently toward homeTarget; snap to orbit once within CIRCLE_RADIUS
    private void UpdateDetachedFish(int i, float dt)
    {
        var view = ctx.fishViews[i];
        var pos  = ctx.positions[i];

        if (!ctx.circleAngles[i].HasValue)
        {
            var toHome = homeTarget - pos;
            float dist = toHome.magnitude;

            if (dist <= FishPathConfig.CIRCLE_RADIUS)
            {
                // Within orbit radius — lock angle from current direction and fall through
                var fromHome = pos - homeTarget;
                ctx.circleAngles[i] = Mathf.Atan2(fromHome.y, fromHome.x);
            }
            else
            {
                // Drift toward homeTarget
                float spd = Mathf.Min(prm.maxSpeed, dist * 2f);
                var vel   = toHome.normalized * spd;
                pos += vel * dt;
                ClampToMovement(ref pos);
                ctx.positions[i]  = pos;
                ctx.velocities[i] = vel;
                SetFishView(view, new FishViewData
                {
                    position = pos,
                    rotation = RotationFromDir(vel),
                    velocity = vel,
                });
                view.UpdateDt(dt);
                return;
            }
        }

        // Orbit phase: on-rails circular path around homeTarget
        ctx.circleAngles[i] += FishPathConfig.CIRCLE_SPEED * dt;
        float ang = ctx.circleAngles[i].Value;

        var newPos = new Vector2(
            homeTarget.x + FishPathConfig.CIRCLE_RADIUS * Mathf.Cos(ang),
            homeTarget.y + FishPathConfig.CIRCLE_RADIUS * Mathf.Sin(ang));

        ctx.positions[i]  = newPos;
        ctx.velocities[i] = Vector2.zero;

        var tangVel = new Vector2(-Mathf.Sin(ang), Mathf.Cos(ang)).normalized;
        SetFishView(view, new FishViewData
        {
            position     = newPos,
            rotation     = RotationFromDir(tangVel),
            velocity     = tangVel,
            freeRotation = true,
        });
        view.UpdateDt(dt);
    }

    // Compute average tangent of orbiting fish and build a straight exit bezier so
    // NORMAL inherits a heading matching the fish's current facing — no flip on rejoin.
    private void PrepareExitPath()
    {
        var avgTangent = Vector2.zero;
        int n = 0;
        for (int i = 0; i < ctx.fishViews.Count; i++)
        {
            if (IsFreeFish(i)) continue;
            if (i < ctx.circleAngles.Count && ctx.circleAngles[i].HasValue)
            {
                float ang = ctx.circleAngles[i].Value;
                avgTangent += new Vector2(-Mathf.Sin(ang), Mathf.Cos(ang));
                n++;
            }
        }
        if (n == 0 || avgTangent.sqrMagnitude < 0.0001f) return;

        avgTangent = avgTangent.normalized;
        var avgPos    = GetAveragePosition();
        float exitDist = Mathf.Max(prm.movementBounds.width, prm.movementBounds.height);
        var rawDest   = avgPos + avgTangent * exitDist;
        var dest      = new Vector2(
            Mathf.Clamp(rawDest.x, prm.movementBounds.xMin, prm.movementBounds.xMax),
            Mathf.Clamp(rawDest.y, prm.movementBounds.yMin, prm.movementBounds.yMax));

        (ctx.pathP0, ctx.pathP1, ctx.pathP2) = PathGenerator.BuildBezier(avgPos, dest, 0f);
        ctx.pathLen           = PathGenerator.EstimateLength(ctx.pathP0, ctx.pathP1, ctx.pathP2);
        ctx.pathDist          = 0f;
        ctx.pathGroupCenter   = avgPos;
        ctx.pathTravelDir     = avgTangent;
        ctx.smoothedTravelDir = avgTangent;
        ctx.hasPath           = true;

        var tDir  = avgTangent;
        var tPerp = new Vector2(-tDir.y, tDir.x);
        for (int i = 0; i < ctx.groupOffsets.Count && i < ctx.positions.Count; i++)
        {
            if (IsFreeFish(i)) continue;
            var worldOff = ctx.positions[i] - avgPos;
            ctx.groupOffsets[i] = new Vector2(
                Vector2.Dot(worldOff, tDir),
                Vector2.Dot(worldOff, tPerp));
        }
    }
}
