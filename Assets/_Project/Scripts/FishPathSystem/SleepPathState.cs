using System;

public class SleepPathState : NormalPathState
{
    public override FishState StateName => FishState.SLEEP;

    public SleepPathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override void Enter(object data = null)
    {
        Log("Enter SLEEP");
        speedMul = GameModeManager.Instance.CurrentFish.speed;
        StartPathState();
    }
}
