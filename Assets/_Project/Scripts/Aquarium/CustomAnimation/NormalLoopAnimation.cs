using UnityEngine;

public class NormalLoopAnimation : CustomAnimationBase
{
    private bool pendingPlaying;

    // Drive Spine playback speed from GameModeManager.CurrentLandscape.speed in Manual mode.
    // All other modes keep skeleton.timeScale = 1 (unchanged behaviour).
    private void Update()
    {
        if (!skeleton) return;
        float ts = GameModeManager.Instance.EffectiveMode == GameModeManager.GameMode.Manual
            ? GameModeManager.Instance.CurrentLandscape.speed
            : 1f;
        if (!Mathf.Approximately(skeleton.timeScale, ts))
            skeleton.timeScale = ts;
    }

    void Awake()
    {
        autoPlay = true;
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
        skeleton.AnimationState.SetAnimation(0, "Idle", true);
    }

    public override void Stop()
    {
        if (skeleton)
        {
            pendingPlaying = false;
            skeleton.AnimationState.ClearTracks();
        }
    }
}
