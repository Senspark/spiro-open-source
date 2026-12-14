using UnityEngine;
using Spine;

public class TreasureAnimation : CustomAnimationBase
{
    private bool isPlaying;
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
        StartAnimationCycle();
    }

    public override void Stop()
    {
        isPlaying = false;
        pendingPlaying = false;
        if (skeleton)
            skeleton.AnimationState.Complete -= OnAnimationComplete;
    }

    private void StartAnimationCycle()
    {
        if (!isPlaying || !skeleton) return;
        skeleton.AnimationState.SetAnimation(0, "Breathing", false);
        skeleton.AnimationState.Complete += OnAnimationComplete;
    }

    private void OnAnimationComplete(TrackEntry trackEntry)
    {
        if (!isPlaying || !skeleton) return;

        if (trackEntry.Animation.Name == "Breathing")
            skeleton.AnimationState.SetAnimation(0, "Idle", false);
        else if (trackEntry.Animation.Name == "Idle")
            skeleton.AnimationState.SetAnimation(0, "Breathing", false);
    }
}
