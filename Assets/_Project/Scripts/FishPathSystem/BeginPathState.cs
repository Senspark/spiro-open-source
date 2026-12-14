using System;
using UnityEngine;

public class BeginPathState : BaseFishPathState
{
    public override FishState StateName => FishState.BEGIN;

    public BeginPathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override void Enter(object data = null)
    {
        Log("Enter BEGIN — waiting for first fish before going to NORMAL");
        // Do NOT transition yet: the controller is still empty when BEGIN.Enter fires
        // (FishPathController is constructed before any AddFish calls). Transitioning here
        // would anchor the shared path at (0,0) with zero offsets, making every group
        // converge on screen center. Instead, wait in Update until fish are present so
        // NORMAL can anchor the path at the real clustered spawn positions.
        isInit = true;
    }

    public override void Exit() { isInit = false; }

    public override void Update(float dt)
    {
        // Transition the first frame fish exist — no delay, no random-TARGET dance.
        // FishPathController.UpdateDt is gated by 'active' (set true on first AddFish),
        // so this runs at most once, on the same frame the first fish is added.
        if (ctx.fishViews.Count > 0)
            changeState(FishState.NORMAL, null);
    }
}

// ── State data classes (also used by TargetPathState / HomePathState) ──

public class TargetStateData
{
    public Vector2 target;
    public bool isFromUser;
    public float? force;
}

public class HomeStateData
{
    public Vector2 homeTarget;
}
