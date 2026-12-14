using System.Collections.Generic;

public class FishPathStateManager
{
    private BaseFishPathState current;
    private readonly Dictionary<FishState, BaseFishPathState> states = new();

    public FishPathStateManager(FishPathContext ctx, FishPathParameters prm)
    {
        System.Action<FishState, object> fn = ChangeState;

        states[FishState.BEGIN]     = new BeginPathState(ctx, prm, fn);
        states[FishState.NORMAL]    = new NormalPathState(ctx, prm, fn);
        states[FishState.CALM]      = new CalmPathState(ctx, prm, fn);
        states[FishState.SLEEP]     = new SleepPathState(ctx, prm, fn);
        states[FishState.MOVE]      = new MovePathState(ctx, prm, fn);
        states[FishState.FOCUS]     = new FocusPathState(ctx, prm, fn);
        states[FishState.SPORT]     = new SportPathState(ctx, prm, fn);
        states[FishState.MANUAL]    = new ManualPathState(ctx, prm, fn);
        states[FishState.RELAX]     = new RelaxPathState(ctx, prm, fn);
        states[FishState.TARGET]    = new TargetPathState(ctx, prm, fn);
        states[FishState.HOME]      = new HomePathState(ctx, prm, fn);
        states[FishState.AUTO_PLAY] = new AutoPlayPathState(ctx, prm, fn);

        current = states[FishState.BEGIN];
        current.Enter();
    }

    public void Update(float dt) => current?.Update(dt);

    /// <summary>The state the layer is currently in.</summary>
    public FishState CurrentStateName => current != null ? current.StateName : FishState.BEGIN;

    public bool CanChangeToState(FishState s) => current.CanChangeState(s);
    
    // Bypasses CanChangeState. Used only when the fish list itself is being wiped (scene
    // teardown) — a state stuck mid-lock (e.g. TARGET/HOME with canChange=false) would
    // otherwise silently refuse ChangeState and leak stale per-fish state into whatever
    // fish next occupies these same array slots in a different scene.
    public void ForceState(FishState newState, object data = null)
    {
        current?.Exit();
        current = states[newState];
        current?.Enter(data);
    }

    public void ChangeState(FishState newState, object data = null)
    {
        if (current == states[newState])
        {
            // Allow TARGET re-entry only when the state itself permits it (canChange=true).
            // Without this check the re-entry bypasses CanChangeState, letting new taps
            // override fish that are already committed to an in-flight target.
            if (newState == FishState.TARGET && data != null && current.CanChangeState(newState))
            {
                current.Exit();
                current.Enter(data);
            }
            return;
        }
        if (!current.CanChangeState(newState))
        {
            LogManager.Log($"[PathStateManager] Cannot change from {current.StateName} to {newState}");
            return;
        }
        current?.Exit();
        current = states[newState];
        current?.Enter(data);
    }
}
