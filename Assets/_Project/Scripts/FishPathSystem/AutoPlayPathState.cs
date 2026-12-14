using System;

public class AutoPlayPathState : BaseFishPathState
{
    public override FishState StateName => FishState.AUTO_PLAY;

    public AutoPlayPathState(FishPathContext ctx, FishPathParameters prm,
        Action<FishState, object> changeState) : base(ctx, prm, changeState) { }

    public override void Enter(object data = null)
    {
        Log("Enter AUTO_PLAY");
        var targetMode = GameModeManager.Instance.EffectiveMode;
        GameModeManager.Instance.SetFishState(targetMode);
        var targetState = GameModeManager.Instance.CurrentFishState;

        // RELAX uses sinusoidal movement inside the safe zone instead of the
        // bezier cross-screen path used by every other state. AutoPlay always
        // keeps the bezier-path behavior, so remap RELAX → CALM (bezier, relaxed
        // feel), mirroring how NormalPathState skips RELAX for big/non-fish.
        if (targetState == FishState.RELAX)
        {
            GameModeManager.Instance.SetFishState(GameModeManager.GameMode.Calm);
            targetState = GameModeManager.Instance.CurrentFishState;
        }

        changeState(targetState, null);
    }

    public override void Exit() { isInit = false; }
    public override void Update(float dt) { }
}
