using System;

public class FocusPathState : NormalPathState
{
    public override FishState StateName => FishState.FOCUS;

    public FocusPathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override void Enter(object data = null)
    {
        Log("Enter FOCUS");
        speedMul = GameModeManager.Instance.CurrentFish.speed;
        StartPathState();
    }

    // Tighter formation for the focus state — fish swim closer together
    protected override float GetFormationSpread() => prm.groupSpread * 0.5f;
}
