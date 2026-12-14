public interface IFishPathState
{
    FishState StateName { get; }
    void Initialize();
    void Enter(object data = null);
    void Update(float dt);
    void Exit();
    bool CanChangeState(FishState newState);
}
