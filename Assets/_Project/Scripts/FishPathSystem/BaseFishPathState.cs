using System;
using UnityEngine;

public abstract class BaseFishPathState : IFishPathState
{
    protected readonly FishPathContext ctx;
    protected readonly FishPathParameters prm;
    protected readonly Action<FishState, object> changeState;

    public abstract FishState StateName { get; }
    protected bool isInit;

    protected BaseFishPathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState)
    {
        this.ctx = ctx;
        this.prm = prm;
        this.changeState = changeState;
        Initialize();
    }

    public virtual bool CanChangeState(FishState newState) => true;
    public void Initialize() { }
    public abstract void Enter(object data = null);
    public abstract void Exit();
    public abstract void Update(float dt);

    protected void Log(string msg)
    {
        if (ctx.fishViews.Count == 0) return;
        LogManager.Log($"[PathState] {FishNameHelper.GetFishNameString(ctx.fishName)}: {msg}");
    }

    protected Vector2 GetAveragePosition()
    {
        if (ctx.positions.Count == 0) return Vector2.zero;
        var s = Vector2.zero;
        int count = 0;
        for (int i = 0; i < ctx.positions.Count; i++)
        {
            if (IsFreeFish(i) || IsBeingFed(i)) continue;
            s += ctx.positions[i];
            count++;
        }
        // Fall back to first position if every fish is a free-swimmer (edge case)
        return count > 0 ? s / count : ctx.positions[0];
    }

    protected Vector2 GetAverageVelocity()
    {
        if (ctx.velocities.Count == 0) return Vector2.zero;
        var s = Vector2.zero;
        int count = 0;
        for (int i = 0; i < ctx.velocities.Count; i++)
        {
            if (IsFreeFish(i) || IsBeingFed(i)) continue;
            s += ctx.velocities[i];
            count++;
        }
        return count > 0 ? s / count : Vector2.zero;
    }

    protected bool IsBigFish() =>
        ctx.fishName == FishName.L_Wisper_Eel ||
        ctx.fishName == FishName.L_Mystic_Stingray ||
        ctx.fishName == FishName.SL_Thunder_Eel ||
        ctx.fishName == FishName.SL_Void_Ray;

    protected bool IsNotFish() =>
        ctx.fishName == FishName.L_Crystal_Jelly_Fish ||
        ctx.fishName == FishName.L_Crystal_Shrimp ||
        ctx.fishName == FishName.SL_Crystal_Lotus_JellyFish;

    protected void SetFishView(IFishView view, FishViewData data)
    {
        view.SetViewData(data);
        view.SetCurrentState(StateName);
    }

    protected float RotationFromDir(Vector2 dir) =>
        Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;

    protected void ClampToMovement(ref Vector2 p)
    {
        p.x = Mathf.Clamp(p.x, prm.movementBounds.xMin + prm.fishHalfWidth,
                                 prm.movementBounds.xMax - prm.fishHalfWidth);
        p.y = Mathf.Clamp(p.y, prm.movementBounds.yMin + prm.fishHalfHeight,
                                 prm.movementBounds.yMax - prm.fishHalfHeight);
    }

    // Returns true when every *formation* fish has its full sprite body outside the visible
    // safe area (AABB check with half-dimensions). Free (dropped-in) fish are ignored.
    protected bool AllFishOutsideSafeBounds()
    {
        var s = prm.safeBounds;
        float hw = prm.fishHalfWidth;
        float hh = prm.fishHalfHeight;
        bool hasFormationFish = false;
        for (int i = 0; i < ctx.positions.Count; i++)
        {
            if (IsFreeFish(i) || IsBeingFed(i)) continue;
            hasFormationFish = true;
            var p = ctx.positions[i];
            // Fish AABB overlaps SafeBounds → sprite still partially visible
            if (p.x + hw > s.xMin && p.x - hw < s.xMax &&
                p.y + hh > s.yMin && p.y - hh < s.yMax)
                return false;
        }
        // If there are no formation fish yet, consider "all outside" so we don't block.
        return hasFormationFish;
    }

    // True when the full sprite body of a single fish has cleared the safe zone.
    // Uses half-dimensions so the fish must be fully off-screen before re-pathing,
    // matching the group-fish behaviour in AllFishOutsideSafeBounds.
    private bool IsOutsideSafeBounds(Vector2 p)
    {
        var s  = prm.safeBounds;
        float hw = prm.fishHalfWidth;
        float hh = prm.fishHalfHeight;
        return p.x + hw <= s.xMin || p.x - hw >= s.xMax ||
               p.y + hh <= s.yMin || p.y - hh >= s.yMax;
    }

    // Returns true if fish index i has a free-swim path (dropped-in independent fish).
    protected bool IsFreeFish(int i) =>
        i < ctx.freePaths.Count && ctx.freePaths[i] != null;

    // Returns true if fish index i is currently held by the feeding overlay.
    protected bool IsBeingFed(int i) =>
        i < ctx.feedingTimers.Count && ctx.feedingTimers[i] > 0f;

    // Per-fish feeding overlay — independent of which IFishPathState is current for the
    // layer. Holds the fish at zero velocity playing its feed animation while its timer
    // counts down; on expiry re-derives its groupOffset from its actual position (mirrors
    // the same fix UpdateFreeFish-adjacent formation code needs after any hold) so the
    // ordinary per-fish branch that runs immediately after this call, same frame, lands on
    // ~its current spot instead of snapping to a stale offset evaluated against a
    // pathGroupCenter that kept advancing the whole time this fish sat still.
    // Returns true when the fish is still held this frame (caller should `continue`);
    // false once released — including the release frame itself, so the fish resumes
    // motion immediately rather than sitting frozen for one extra frame.
    protected bool UpdateFeedingFish(int i, float dt)
    {
        if (i >= ctx.feedingTimers.Count || ctx.feedingTimers[i] <= 0f) return false;

        ctx.feedingTimers[i] -= dt;
        if (ctx.feedingTimers[i] > 0f)
        {
            var view = ctx.fishViews[i];
            ctx.velocities[i] = Vector2.zero;
            SetFishView(view, new FishViewData
            {
                position = ctx.positions[i],
                rotation = RotationFromDir(Vector2.up),
                velocity = Vector2.zero,
            });
            // Silent holds (feedShowAnim[i] == false, e.g. the "say hello" gesture) freeze the fish
            // exactly the same way but skip the eating animation/food icon. The greeting icon is NOT
            // driven from here — it's fired once, in real time, at tap (FishBoidManager), so it never
            // couples to this speed-scaled per-frame clock.
            bool showAnim = i >= ctx.feedShowAnim.Count || ctx.feedShowAnim[i];
            if (showAnim)
            {
                var fishFeeding = view.GetFishFeeding();
                if (fishFeeding) fishFeeding.Feed();
            }
            view.UpdateDt(dt);
            return true;
        }

        ctx.feedingTimers[i] = 0f;
        // Release the feeding claim on the SAME frame the feed window ends, so FishFeeding.isFeeding
        // shares one clock with feedingTimers. Otherwise a separately-timed claim could drop while
        // this timer was still > 0, letting the Feed() call above re-show the food icon (the fish_6
        // pellet bug — see docs/feed_fish2.md). A silent hold never claimed, so there's nothing to
        // release; reset its flag so the slot is clean for a later real feed.
        if (i < ctx.feedShowAnim.Count && !ctx.feedShowAnim[i])
            ctx.feedShowAnim[i] = true;
        else
            ctx.fishViews[i].GetFishFeeding()?.ReleaseFeedingClaim();
        if (!IsFreeFish(i) && i < ctx.groupOffsets.Count)
        {
            var worldOff = ctx.positions[i] - ctx.pathGroupCenter;
            ctx.groupOffsets[i] = PathGenerator.WorldToLocal(worldOff, ctx.pathTravelDir);
        }
        return false;
    }

    // Advance a dropped-in fish's solo bezier path. Returns true when the fish was
    // handled so the calling state's per-fish loop can skip the formation logic.
    protected bool UpdateFreeFish(int i, float dt)
    {
        if (!IsFreeFish(i)) return false;
        var fp = ctx.freePaths[i];

        // Ramp speed from 0 to maxSpeed over DROP_IN_RAMP_DURATION seconds so the fish
        // eases out of the drop position instead of lurching to full speed immediately.
        fp.entryElapsed += dt;
        float speed = prm.maxSpeed * Mathf.Clamp01(fp.entryElapsed / FishPathConfig.DROP_IN_RAMP_DURATION);

        fp.dist += speed * dt;
        float progress = fp.len > 0f ? fp.dist / fp.len : 1f;

        // Re-path once the fish has left the visible area (mirrors NormalPathState logic).
        bool allOut  = progress > FishPathConfig.MIN_PATH_PROGRESS_FRACTION
                       && IsOutsideSafeBounds(ctx.positions[i]);
        bool stalled = progress > FishPathConfig.MAX_PATH_PROGRESS_FRACTION;

        if (allOut || stalled)
        {
            // Free fish never join the formation — always start a fresh solo leg.
            fp.lastEdge = PathGenerator.OppositeEdge(fp.lastEdge);
            var dest = PathGenerator.RandomPaddingPoint(fp.lastEdge, prm.safeBounds, prm.movementBounds);
            (fp.p0, fp.p1, fp.p2) = PathGenerator.BuildBezier(ctx.positions[i], dest, prm.curvatureStrength);
            fp.len   = PathGenerator.EstimateLength(fp.p0, fp.p1, fp.p2);
            fp.dist  = 0f;
            fp.dir   = (fp.p2 - fp.p0).sqrMagnitude > 0.0001f
                        ? (fp.p2 - fp.p0).normalized : Vector2.right;
            progress = 0f;
        }

        Vector2 newPos;
        if (progress < 1f)
        {
            float t = fp.dist / fp.len;
            newPos  = PathGenerator.EvalBezier(t, fp.p0, fp.p1, fp.p2);
            var tangent = PathGenerator.EvalBezierTangent(t, fp.p0, fp.p1, fp.p2);
            if (tangent.sqrMagnitude > 0.0001f) fp.dir = tangent.normalized;
        }
        else
        {
            // Glide past path end along last heading until re-path triggers
            newPos = ctx.positions[i] + fp.dir * (speed * dt);
        }

        newPos = ApplySeparation(i, newPos);
        ClampToMovement(ref newPos);
        ctx.positions[i]  = newPos;
        ctx.velocities[i] = fp.dir * speed;

        SetFishView(ctx.fishViews[i], new FishViewData
        {
            position     = newPos,
            rotation     = RotationFromDir(fp.dir),
            velocity     = ctx.velocities[i],
            hasNeighbors = false,
        });
        ctx.fishViews[i].UpdateDt(dt);
        return true;
    }

    // Whole-group facing gate: returns true if worldTarget lies on the same horizontal side
    // the group is actually drawn facing (strict half-plane at x=0 relative to the group).
    // A right-facing group only accepts targets with toTarget.x >= 0, and a left-facing group
    // only toTarget.x <= 0 — there is no tolerance band, so the group can never be sent
    // "moonwalking" toward, or later snap-flipping toward, a target behind it. Targets whose
    // direction is nearly straight up/down impose no horizontal preference and are always
    // allowed. Horizontal facing itself only ever changes via the NORMAL edge-exit re-path.
    protected bool GroupFacesDirection(Vector2 worldTarget)
    {
        var avgPos   = GetAveragePosition();
        var toTarget = worldTarget - avgPos;
        if (toTarget.sqrMagnitude < 0.0001f) return true;

        if (Mathf.Abs(toTarget.x) < FishPathConfig.FACING_GATE_VERTICAL_EPSILON * toTarget.magnitude)
            return true;

        bool facingLeft = GroupIsFacingLeft();
        bool targetLeft = toTarget.x < 0f;
        return facingLeft == targetLeft;
    }

    // Which way the school is actually drawn facing, from each formation fish's sprite flip
    // state (majority vote; free/dropped-in fish are excluded since they path independently).
    // Falls back to the movement heading's x-sign when no formation view is available yet
    // (e.g. before the first frame) or the vote is exactly tied.
    private bool GroupIsFacingLeft()
    {
        int left = 0, right = 0;
        for (int i = 0; i < ctx.fishViews.Count; i++)
        {
            if (IsFreeFish(i)) continue;
            if (ctx.fishViews[i].IsFacingLeft()) left++; else right++;
        }
        if (left != right && (left + right) > 0) return left > right;

        var avgVel = GetAverageVelocity();
        if (avgVel.magnitude >= prm.maxSpeed * FishPathConfig.FACING_GATE_MIN_SPEED_FRACTION)
            return avgVel.x < 0f;
        return ctx.pathTravelDir.sqrMagnitude > 0.0001f && ctx.pathTravelDir.x < 0f;
    }

    // Gentle position-based separation: push fish apart if closer than separationRadius
    protected Vector2 ApplySeparation(int idx, Vector2 pos)
    {
        var push = Vector2.zero;
        for (int j = 0; j < ctx.positions.Count; j++)
        {
            if (j == idx) continue;
            var d = pos - ctx.positions[j];
            float dist = d.magnitude;
            if (dist < prm.separationRadius && dist > 0.001f)
                push += d.normalized * (1f - dist / prm.separationRadius);
        }
        return pos + push * 0.3f;
    }

    protected static void LimitMag(ref Vector2 v, float max)
    {
        if (v.sqrMagnitude > max * max) v = v.normalized * max;
    }

    // ── Editor path debug ─────────────────────────────────────────────────────

    protected void DrawPathDebug()
    {
        if (!FishPathConfig.ShowPathDebug) return;

        // Group/formation bezier (cyan)
        if (ctx.hasPath)
        {
            const int steps = 24;
            var prev = (Vector3)ctx.pathP0;
            for (int s = 1; s <= steps; s++)
            {
                float t = (float)s / steps;
                var next = (Vector3)PathGenerator.EvalBezier(t, ctx.pathP0, ctx.pathP1, ctx.pathP2);
                Debug.DrawLine(prev, next, Color.cyan);
                prev = next;
            }

            Debug.DrawLine((Vector3)ctx.pathP0, (Vector3)ctx.pathP1, Color.yellow);
            Debug.DrawLine((Vector3)ctx.pathP1, (Vector3)ctx.pathP2, Color.yellow);

            DrawCross((Vector3)ctx.pathP0,          0.2f,  Color.green);
            DrawCross((Vector3)ctx.pathP1,          0.15f, Color.yellow);
            DrawCross((Vector3)ctx.pathP2,          0.2f,  Color.red);
            DrawCross((Vector3)ctx.pathGroupCenter, 0.25f, Color.white);

            // Per-fish formation target slots (magenta)
            for (int i = 0; i < ctx.fishViews.Count; i++)
            {
                if (IsFreeFish(i)) continue;
                var off  = i < ctx.groupOffsets.Count ? ctx.groupOffsets[i] : Vector2.zero;
                var slot = ctx.pathGroupCenter + PathGenerator.LocalToWorld(off, ctx.pathTravelDir);
                DrawCross((Vector3)slot, 0.12f, Color.magenta);
            }
        }

        // Individual free-fish (dropped-in) beziers (orange)
        const int freeSteps = 16;
        for (int i = 0; i < ctx.freePaths.Count; i++)
        {
            var fp = ctx.freePaths[i];
            if (fp == null) continue;

            var fprev = (Vector3)fp.p0;
            for (int s = 1; s <= freeSteps; s++)
            {
                float t    = (float)s / freeSteps;
                var fnext  = (Vector3)PathGenerator.EvalBezier(t, fp.p0, fp.p1, fp.p2);
                Debug.DrawLine(fprev, fnext, Color.red);
                fprev = fnext;
            }
            DrawCross((Vector3)fp.p0, 0.15f, Color.green);
            DrawCross((Vector3)fp.p1, 0.10f, Color.yellow);
            DrawCross((Vector3)fp.p2, 0.15f, Color.red);
        }
    }

    protected static void DrawCross(Vector3 center, float size, Color color)
    {
        Debug.DrawLine(center - Vector3.right * size, center + Vector3.right * size, color);
        Debug.DrawLine(center - Vector3.up    * size, center + Vector3.up    * size, color);
    }
}
