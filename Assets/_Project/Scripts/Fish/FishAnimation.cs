using UnityEngine;
using Spine.Unity;

public class FishAnimation : MonoBehaviour
{
    private SkeletonAnimation skeleton;
    private string currentAnimation = "";

    void Awake()
    {
        if (!skeleton)
            skeleton = GetComponent<SkeletonAnimation>();

        if (!skeleton)
        {
            LogManager.LogWarning("FishAnimation: No SkeletonAnimation component found!");
            return;
        }

        PlayMove();
    }

    // Drive Spine playback speed from GameModeManager.CurrentFish.speed every frame —
    // same pattern as NormalLoopAnimation for landscapes, but applied in every mode since
    // GameModeManager already has a per-mode fish speed config (not just Manual).
    void Update()
    {
        if (!skeleton) return;

        float ts = GameModeManager.Instance.CurrentFish.speed;
        if (!Mathf.Approximately(skeleton.timeScale, ts))
            skeleton.timeScale = ts;
    }

    private void PlayMove()
    {
        if (currentAnimation == "Move") return;

        if (!skeleton) return;

        try
        {
            skeleton.AnimationState.SetAnimation(0, "Move", true);
            currentAnimation = "Move";
        }
        catch (System.Exception error)
        {
            LogManager.LogWarning($"FishAnimation: Failed to play move animation: {error}");
        }
    }

    private void PlayIdle()
    {
        if (currentAnimation == "Idle") return;
        if (!skeleton) return;

        try
        {
            skeleton.AnimationState.SetAnimation(0, "Idle", true);
            skeleton.timeScale = 1f;
            currentAnimation = "Idle";
        }
        catch (System.Exception error)
        {
            LogManager.LogWarning($"FishAnimation: Failed to play idle animation: {error}");
        }
    }
    
    void OnMouseDown()
    {
        var name = transform.parent.parent.name.Replace("(Clone)", "").Trim();
        var scale = transform.localScale.y;
        EventManager.Instance.Emit(EventKey.ScaleFish, new CheatScaleFishData()
        {
            fishName = name,
            fishScale = scale,
            fishTrf = transform,
        });
    }
}
