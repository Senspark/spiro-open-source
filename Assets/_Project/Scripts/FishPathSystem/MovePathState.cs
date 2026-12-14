using System;

public class MovePathState : NormalPathState
{
    public override FishState StateName => FishState.MOVE;

    public MovePathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override void Enter(object data = null)
    {
        Log("Enter MOVE");
        speedMul = GameModeManager.Instance.CurrentFish.speed;
        StartPathState();
    }
}
