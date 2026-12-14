using System;

public class CalmPathState : NormalPathState
{
    public override FishState StateName => FishState.CALM;

    public CalmPathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override void Enter(object data = null)
    {
        Log("Enter CALM");
        speedMul = GameModeManager.Instance.CurrentFish.speed;
        StartPathState();
    }
}
