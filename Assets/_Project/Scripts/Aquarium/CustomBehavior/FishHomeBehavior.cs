using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;

public class FishHomeBehavior : LandscapeBehaviorBase, IPointerClickHandler
{
    private Transform landscapeNode;
    private float lastActiveTime;
    private float cooldownDuration = 1f;

    public override void Initialize(Transform node)
    {
        landscapeNode = node;
    }

    public override void Active()
    {
    }

    public void OnPointerClick(PointerEventData eventData)
    {
    }

    public void MoveToHome()
    {
        // Cooldown check
        if (Time.time - lastActiveTime < cooldownDuration)
        {
            return;
        }

        // Scale bounce effect
        if (landscapeNode)
        {
            landscapeNode.DOScale(1.2f, 0.08f)
                .OnComplete(() => landscapeNode.DOScale(1.0f, 0.08f));
        }

        // Emit MoveToHome event with position above the node
        lastActiveTime = Time.time;
        Vector2 worldPos = transform.position;
        var centerPos = new Vector2(worldPos.x, worldPos.y + 1f);
        EventManager.Instance.Emit(EventKey.MoveToHome, centerPos);
    }
}
