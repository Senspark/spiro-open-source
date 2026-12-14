using Spine.Unity;
using UnityEngine;

public class BubbleExplosion : MonoBehaviour
{
    [SerializeField] private SkeletonAnimation skeleton;
    
    [SerializeField, SpineAnimation] private string animationName = "Explosion_01";
    
    public void PlayExplosionAnimation()
    {
        skeleton.AnimationState.SetAnimation(0, animationName, true);
    }
}
