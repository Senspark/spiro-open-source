using System;

public class RelaxPathState : NormalPathState
{
    public override FishState StateName => FishState.RELAX;

    public RelaxPathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override void Enter(object data = null)
    {
        Log("Enter RELAX");
        speedMul = GameModeManager.Instance.CurrentFish.speed;
        StartPathState();
    }
}
