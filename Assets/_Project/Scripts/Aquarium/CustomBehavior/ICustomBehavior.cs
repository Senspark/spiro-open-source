using UnityEngine;

public interface ICustomBehavior
{
    void Initialize(Transform node);
    void Active();
}

public abstract class LandscapeBehaviorBase : MonoBehaviour, ICustomBehavior
{
    public abstract void Initialize(Transform node);
    public abstract void Active();
}
