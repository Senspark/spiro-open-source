using UnityEngine;
using Spine.Unity;

public class CreatureAnimation : MonoBehaviour
{
    private SkeletonAnimation skeletonAnimation;

    void Awake()
    {
        skeletonAnimation = GetComponentInChildren<SkeletonAnimation>();
    }

    public void Play()
    {
        if (skeletonAnimation)
            skeletonAnimation.AnimationState.SetAnimation(0, "Idle", true);
    }

    public void Stop()
    {
        if (skeletonAnimation)
            skeletonAnimation.AnimationState.ClearTracks();
    }
}
