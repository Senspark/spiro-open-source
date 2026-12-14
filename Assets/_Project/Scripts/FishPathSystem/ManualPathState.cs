using System;

public class ManualPathState : NormalPathState
{
    public override FishState StateName => FishState.MANUAL;

    public ManualPathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override void Enter(object data = null)
    {
        Log("Enter MANUAL");
        speedMul = GameModeManager.Instance.CurrentFish.speed;
        StartPathState();
    }
}
