using System;
using Spine.Unity;
using UnityEngine;
public class Bubble : MonoBehaviour
{
    [SerializeField] private SkeletonAnimation skeleton;
    
    [SerializeField, SpineAnimation] private string animationName = "Idle";
    
    public void PlayIdleAnimation()
    {
        skeleton.AnimationState.SetAnimation(0, animationName, true);
    }
}