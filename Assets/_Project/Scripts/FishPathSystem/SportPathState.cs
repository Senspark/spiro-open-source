using System;

public class SportPathState : NormalPathState
{
    public override FishState StateName => FishState.SPORT;

    public SportPathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override void Enter(object data = null)
    {
        Log("Enter SPORT");
        speedMul = GameModeManager.Instance.CurrentFish.speed;
        StartPathState();
    }
}
