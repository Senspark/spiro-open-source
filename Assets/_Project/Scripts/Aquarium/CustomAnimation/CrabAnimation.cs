using Cysharp.Threading.Tasks;
using UnityEngine;

public class CrabAnimation : CustomAnimationBase
{
    private bool isPlaying;
    private string currentAnimation = "Idle";
    private const string Idle = "Idle";
    private const string Move = "Move";
    private bool pendingPlaying;

    void Awake()
    {
        if (!skeleton)
            skeleton = GetComponentInChildren<Spine.Unity.SkeletonAnimation>();
    }

    void Start()
    {
        if (autoPlay || pendingPlaying)
        {
            Play();
            pendingPlaying = false;
        }
    }

    public override void Play()
    {
        if (!skeleton) { pendingPlaying = true; return; }
        if (isPlaying) return;
        isPlaying = true;
        StartAnimationCycle().Forget();
    }

    public override void Stop()
    {
        isPlaying = false;
        pendingPlaying = false;
    }

    private async UniTaskVoid StartAnimationCycle()
    {
        if (!isPlaying || !skeleton) return;
        skeleton.AnimationState.SetAnimation(0, currentAnimation, true);
        await UniTask.Delay(4000);
        if (!isPlaying) return;
        PlayLoopAnimation().Forget();
    }

    private async UniTaskVoid PlayLoopAnimation()
    {
        while (isPlaying && skeleton)
        {
            string newAnimation = ChangeAnimation();
            skeleton.AnimationState.SetAnimation(0, newAnimation, true);
            await UniTask.Delay(4000);
        }
    }

    private string ChangeAnimation()
    {
        currentAnimation = currentAnimation == Idle ? Move : Idle;
        return currentAnimation;
    }
}
