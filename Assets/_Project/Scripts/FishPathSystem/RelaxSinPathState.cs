// ARCHIVED — original RELAX sinusoidal path implementation.
// Not used in production. Kept here for reference; restore by renaming class back to
// RelaxPathState (and deleting the current NormalPathState-based RelaxPathState.cs).

using System;
using System.Collections.Generic;
using UnityEngine;

public class RelaxSinPathState : BaseFishPathState
{
    public override FishState StateName => FishState.RELAX;
    private float speedMul = 0.7f;

    private float sinPhase;
    private float phaseDir = 1f;
    private float travelSign = 1f;
    private float travelAngle;
    private List<Vector2> basePositions = new();

    private const float TRAVEL_AXIS_DEG    = 0f;
    private const float TRAVEL_AXIS_SPREAD = 40f;

    public RelaxSinPathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override void Enter(object data = null)
    {
        Log("Enter RELAX — starting sin motion in place");
        speedMul = GameModeManager.Instance.CurrentFish.speed;

        // Setting ctx.hasPath=false ensures that when returning to a NORMAL-family mode,
        // StartPathState builds a fresh bezier from current positions instead of resuming
        // the old (now-stale) one.
        ctx.hasPath = false;

        StartSinPhase();
        isInit = true;
    }

    public override void Exit() { Log("Exit RELAX"); isInit = false; }

    public override void Update(float dt)
    {
        if (!isInit) return;
        UpdateSinPath(dt);
        DrawRelaxDebug();
    }

    // ─── Debug visualization ───────────────────────────────────────────────────

    private void DrawRelaxDebug()
    {
        if (!FishPathConfig.ShowPathDebug) return;
        if (basePositions.Count == 0) return;

        var groupCenter = Vector2.zero;
        int count = 0;
        for (int i = 0; i < basePositions.Count; i++)
        {
            if (IsFreeFish(i)) continue;
            groupCenter += basePositions[i];
            count++;
        }
        if (count == 0) return;
        groupCenter /= count;

        float primCos = Mathf.Cos(travelAngle), primSin = Mathf.Sin(travelAngle);
        float perpCos = -Mathf.Sin(travelAngle), perpSin = Mathf.Cos(travelAngle);
        float speed = FishPathConfig.SIN_SPEED * speedMul;

        const int steps = 48;
        const float lookahead = 8f;
        float stepSec = lookahead / steps;
        var prev = (Vector3)groupCenter;
        for (int s = 1; s <= steps; s++)
        {
            float t = s * stepSec;
            float futureSDt  = t * speedMul;
            float futurePhase = sinPhase + futureSDt * phaseDir;
            float futureSine  = FishPathConfig.SIN_AMPLITUDE
                                * Mathf.Sin(futurePhase * FishPathConfig.SIN_FREQUENCY);
            var futureBase = new Vector2(
                groupCenter.x + travelSign * primCos * speed * futureSDt,
                groupCenter.y + travelSign * primSin * speed * futureSDt);
            var futurePos = new Vector3(
                futureBase.x + futureSine * perpCos,
                futureBase.y + futureSine * perpSin,
                0f);
            Debug.DrawLine(prev, futurePos, Color.cyan);
            prev = futurePos;
        }

        DrawCross((Vector3)groupCenter, 0.25f, Color.white);
        var travelDir = new Vector2(travelSign * primCos, travelSign * primSin);
        Debug.DrawLine((Vector3)groupCenter,
                       (Vector3)(groupCenter + travelDir * 0.6f), Color.green);

        for (int i = 0; i < ctx.fishViews.Count; i++)
        {
            if (IsFreeFish(i)) continue;
            DrawCross((Vector3)ctx.positions[i], 0.12f, Color.magenta);
        }

        var s2 = prm.safeBounds;
        float m  = FishPathConfig.RELAX_MARGIN;
        float hw = prm.fishHalfWidth, hh = prm.fishHalfHeight;
        float x0 = s2.xMin + hw + m, x1 = s2.xMax - hw - m;
        float y0 = s2.yMin + hh + m, y1 = s2.yMax - hh - m;
        Debug.DrawLine(new Vector3(x0, y0), new Vector3(x1, y0), Color.yellow);
        Debug.DrawLine(new Vector3(x1, y0), new Vector3(x1, y1), Color.yellow);
        Debug.DrawLine(new Vector3(x1, y1), new Vector3(x0, y1), Color.yellow);
        Debug.DrawLine(new Vector3(x0, y1), new Vector3(x0, y0), Color.yellow);
    }

    // ─── Helpers ──────────────────────────────────────────────────────────────

    private void StartSinPhase()
    {
        float angleDeg = TRAVEL_AXIS_DEG + UnityEngine.Random.Range(-TRAVEL_AXIS_SPREAD, TRAVEL_AXIS_SPREAD);
        travelAngle = angleDeg * Mathf.Deg2Rad;
        sinPhase    = 0f;
        phaseDir    = 1f;
        travelSign  = UnityEngine.Random.value < 0.5f ? 1f : -1f;

        int count = ctx.fishViews.Count;
        basePositions = new List<Vector2>(count);
        for (int i = 0; i < count; i++) basePositions.Add(ctx.positions[i]);
    }

    private void UpdateSinPath(float dt)
    {
        while (basePositions.Count < ctx.fishViews.Count)
            basePositions.Add(ctx.positions[basePositions.Count]);

        float sDt  = dt * speedMul;
        var safe   = prm.safeBounds;
        float margin = FishPathConfig.RELAX_MARGIN;
        float xMin = safe.xMin + prm.fishHalfWidth  + margin;
        float xMax = safe.xMax - prm.fishHalfWidth  - margin;
        float yMin = safe.yMin + prm.fishHalfHeight + margin;
        float yMax = safe.yMax - prm.fishHalfHeight - margin;

        float speed   = FishPathConfig.SIN_SPEED * speedMul;
        float primCos = Mathf.Cos(travelAngle), primSin = Mathf.Sin(travelAngle);
        float perpCos = -Mathf.Sin(travelAngle), perpSin = Mathf.Cos(travelAngle);

        float nextPhase  = sinPhase + sDt * phaseDir;
        float nextSine   = FishPathConfig.SIN_AMPLITUDE * Mathf.Sin(nextPhase * FishPathConfig.SIN_FREQUENCY);

        bool bounce = false; float escX = 0f, escY = 0f;
        for (int i = 0; i < basePositions.Count; i++)
        {
            if (IsFreeFish(i)) continue;
            var bp     = basePositions[i];
            float tbx  = bp.x + travelSign * primCos * speed * sDt;
            float tby  = bp.y + travelSign * primSin * speed * sDt;
            float tx   = tbx + nextSine * perpCos;
            float ty   = tby + nextSine * perpSin;
            if (tx > xMax)      { escX = -1f; bounce = true; }
            else if (tx < xMin) { escX =  1f; bounce = true; }
            if (ty > yMax)      { escY = -1f; bounce = true; }
            else if (ty < yMin) { escY =  1f; bounce = true; }
            if (bounce) break;
        }

        if (bounce)
        {
            float angleDeg  = TRAVEL_AXIS_DEG + UnityEngine.Random.Range(-TRAVEL_AXIS_SPREAD, TRAVEL_AXIS_SPREAD);
            travelAngle     = angleDeg * Mathf.Deg2Rad;
            float npc       = Mathf.Cos(travelAngle), nps = Mathf.Sin(travelAngle);
            float escDot    = npc * escX + nps * escY;
            travelSign      = Mathf.Abs(escDot) > 0.001f ? (escDot > 0f ? 1f : -1f) : -travelSign;
            float nPerpc    = -Mathf.Sin(travelAngle), nPerps = Mathf.Cos(travelAngle);
            float perpComp  = nPerpc * escX + nPerps * escY;
            sinPhase        = perpComp < 0f ? Mathf.PI / FishPathConfig.SIN_FREQUENCY : 0f;
            phaseDir        = 1f;
            for (int i = 0; i < basePositions.Count; i++) basePositions[i] = ctx.positions[i];
            primCos = npc; primSin = nps;
            perpCos = nPerpc; perpSin = nPerps;
        }

        sinPhase += sDt * phaseDir;
        float sine      = FishPathConfig.SIN_AMPLITUDE * Mathf.Sin(sinPhase * FishPathConfig.SIN_FREQUENCY);
        float sineDeriv = FishPathConfig.SIN_AMPLITUDE * FishPathConfig.SIN_FREQUENCY
                        * Mathf.Cos(sinPhase * FishPathConfig.SIN_FREQUENCY)
                        * phaseDir * speedMul;

        for (int i = 0; i < ctx.fishViews.Count; i++)
        {
            if (UpdateFreeFish(i, dt)) continue;
            var view = ctx.fishViews[i];
            var bp   = basePositions[i];
            bp.x += travelSign * primCos * speed * sDt;
            bp.y += travelSign * primSin * speed * sDt;
            basePositions[i] = bp;

            var newPos = new Vector2(bp.x + sine * perpCos, bp.y + sine * perpSin);
            ClampToMovement(ref newPos);
            ctx.positions[i]  = newPos;
            ctx.velocities[i] = Vector2.zero;

            var tangent = new Vector2(
                travelSign * speed * primCos + sineDeriv * perpCos,
                travelSign * speed * primSin + sineDeriv * perpSin);

            SetFishView(view, new FishViewData
            {
                position = newPos,
                rotation = RotationFromDir(tangent.sqrMagnitude > 0.001f ? tangent.normalized : Vector2.right),
                velocity = tangent,
            });
            view.UpdateDt(dt);
        }
    }
}
