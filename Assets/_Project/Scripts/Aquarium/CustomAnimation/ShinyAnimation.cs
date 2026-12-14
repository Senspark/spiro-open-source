using Cysharp.Threading.Tasks;
using UnityEngine;

public class ShinyAnimation : CustomAnimationBase
{
    private bool isPlaying;
    private bool pendingPlaying;
    private bool hasVfxAnimation;

    void Awake()
    {
        if (!skeleton)
            skeleton = GetComponentInChildren<Spine.Unity.SkeletonAnimation>();

        if (skeleton)
            hasVfxAnimation = skeleton.Skeleton.Data.FindAnimation("VFX") != null;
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
        if (isPlaying || !skeleton) return;

        if (!hasVfxAnimation)
        {
            LogManager.LogWarning($"ShinyAnimation: 'VFX' animation not found in '{GetHierarchyPath()}', skipping VFX cycle");
            skeleton.AnimationState.SetAnimation(0, "Idle", true);
            return;
        }

        isPlaying = true;
        StartAnimationCycle().Forget();
    }

    public override void Stop()
    {
        // Intentionally does not stop — matches TS behavior
    }

    private string GetHierarchyPath()
    {
        var path = name;
        var t = transform.parent;
        while (t)
        {
            path = t.name + "/" + path;
            t = t.parent;
        }
        return path;
    }

    private async UniTaskVoid StartAnimationCycle()
    {
        if (!isPlaying || !skeleton) return;
        skeleton.AnimationState.SetAnimation(0, "Idle", true);

        while (isPlaying && skeleton)
        {
            await UniTask.Delay((int)(Random.Range(3f, 5f) * 1000f));
            if (!isPlaying || !skeleton) return;

            skeleton.AnimationState.SetAnimation(0, "VFX", true);
            await UniTask.Delay(4000);
            if (!isPlaying || !skeleton) return;

            skeleton.AnimationState.SetAnimation(0, "Idle", true);
        }
    }
}
