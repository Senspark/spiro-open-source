using UnityEngine;
using Spine.Unity;

public interface ICustomAnimation
{
    void Play();
    void Stop();
}

public abstract class CustomAnimationBase : MonoBehaviour, ICustomAnimation
{
    [SerializeField] protected SkeletonAnimation skeleton;
    [SerializeField] protected bool autoPlay;

    public abstract void Play();
    public abstract void Stop();
}
