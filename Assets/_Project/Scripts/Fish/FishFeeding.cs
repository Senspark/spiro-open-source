using System;
using UnityEngine;
using DG.Tweening;

public class FishFeeding : MonoBehaviour
{
    // Fires once per feeding cycle (guarded by isFeeding below), regardless of scene — listeners
    // that only care about a specific scene (e.g. FeedingScene's size buff) subscribe/unsubscribe
    // in their own OnEnable/OnDisable so this stays scene-agnostic.
    public static event Action<FishFeeding> OnFed;

    [SerializeField] private GameObject foodIcon;
    [SerializeField] private GameObject loveIcon;
    // "Hello" greeting icon, shown when the fish is tapped (see FishBoidManager tap-a-fish gesture).
    // A child of the fish, so it inherits the fish's scale — the greeting is proportional to the fish.
    [SerializeField] private GameObject helloIcon;
    [SerializeField] private Transform helloTextTrans;
    
    
    private float foodAnimationDuration = FishConfig.FISH_FEED_TIME * 0.75f;
    private float loveDisplayDuration = FishConfig.LOVE_TIME;
    private float rotationAngle = 15f;
    private float rotationSpeed = 0.3f;

    // Greeting icon scale animation — mirrors loveIcon's feel (ShowLoveIcon): pop in to a peak,
    // settle down to a slightly smaller resting size (the little overshoot bounce), hold, then
    // shrink out. Timings/sizes kept identical to the love icon on purpose.
    private const float HELLO_POP_IN = 0.3f;     // scale-up time to the peak
    private const float HELLO_SETTLE = 0.2f;     // settle time from peak down to the resting size
    private const float HELLO_POP_OUT = 0.3f;    // scale-down time when it leaves
    private const float HELLO_PEAK_SCALE = 0.3f; // overshoot peak on pop-in (local scale)
    private const float HELLO_REST_SCALE = 0.2f; // resting size held in the middle (local scale)

    private bool isFeeding;
    private bool isSayingHello;
    private Sequence foodSequence;
    private Sequence loveSequence;
    private Sequence helloSequence;

    // The fish that owns this component — its IsSpriteMirrored() is the ground truth for whether the
    // sprite node is mirrored, used to keep the greeting text readable (see LateUpdate).
    private FishViewRenderer fishRenderer;

    void Awake()
    {
        if (foodIcon) foodIcon.SetActive(false);
        if (loveIcon) loveIcon.SetActive(false);
        if (helloIcon) helloIcon.SetActive(false);

        fishRenderer = GetComponentInParent<FishViewRenderer>();
    }

    // The greeting icon is a child of the fish's flipping sprite node, so when the fish turns to face
    // left the node's negative X scale mirrors it and the "Hello" text reads backwards. Cancel that on
    // the text transform (helloTextTrans, a child of the icon) instead of the icon itself: in
    // LateUpdate (after the renderer/DOTween have written this frame's scales) flip the text's own
    // local X sign whenever the fish faces left, keeping the text's world X scale positive so it stays
    // readable. The icon keeps its DOScale pop animation untouched (its X stays positive).
    void LateUpdate()
    {
        if (!isSayingHello || !helloTextTrans) return;

        // Only the sprite node flips (negative X), so its actual mirror state IS the parity: counter
        // it by making the text's own local X negative while the sprite is mirrored. The text's scale
        // magnitude is static (designer-set), so preserve it and only drive the sign.
        float sign = fishRenderer != null && fishRenderer.IsSpriteMirrored() ? -1f : 1f;
        var s = helloTextTrans.localScale;
        s.x = Mathf.Abs(s.x) * sign;
        helloTextTrans.localScale = s;
    }

    /// <summary>
    /// Show the "Hello" greeting icon for <paramref name="duration"/> real-time seconds, then hide
    /// it. Fired once when the fish is tapped (FishBoidManager) — it is self-contained and runs on
    /// DOTween's real clock, independent of the feeding overlay's speed-scaled hold timer. The
    /// <c>isSayingHello</c> guard just prevents a second overlapping greeting on the same fish.
    /// </summary>
    public void SayHello(float duration)
    {
        if (isSayingHello || !helloIcon) return;
        isSayingHello = true;

        helloIcon.SetActive(true);
        helloIcon.transform.localScale = Vector3.zero;

        // Pop in to the peak, settle down to the resting size (overshoot bounce, like loveIcon),
        // hold for the middle, then pop it out right at the end.
        float hold = Mathf.Max(0f, duration - HELLO_POP_IN - HELLO_SETTLE - HELLO_POP_OUT);

        helloSequence?.Kill();
        helloSequence = DOTween.Sequence()
            .Append(helloIcon.transform.DOScale(HELLO_PEAK_SCALE, HELLO_POP_IN))
            .Append(helloIcon.transform.DOScale(HELLO_REST_SCALE, HELLO_SETTLE))
            .AppendInterval(hold)
            .Append(helloIcon.transform.DOScale(0f, HELLO_POP_OUT))
            .SetLink(helloIcon)
            .OnComplete(() =>
            {
                helloIcon.SetActive(false);
                isSayingHello = false;
            });
    }

    /// <summary>Immediately hide the greeting icon and stop its animation (scene left / fish removed).</summary>
    public void StopHello()
    {
        helloSequence?.Kill();
        if (helloIcon)
        {
            DOTween.Kill(helloIcon.transform);
            helloIcon.SetActive(false);
        }
        isSayingHello = false;
    }

    public void Feed()
    {
        if (isFeeding) return;
        isFeeding = true;
        OnFed?.Invoke(this);
        StartFeedingSequence();
    }

    private void StartFeedingSequence()
    {
        if (foodIcon)
        {
            foodIcon.SetActive(true);
            foodIcon.transform.localEulerAngles = Vector3.zero;
            StartFoodAnimation();
        }
        if (loveIcon) loveIcon.SetActive(false);

        // After food animation, show love icon. Pass releaseFeedingOnComplete:false — isFeeding is
        // owned solely by ReleaseFeedingClaim (driven by feedingTimers in UpdateFeedingFish), the
        // same single-clock rule Feed2 already uses. Otherwise the love sequence would clear
        // isFeeding on its own (0.75*FEED + LOVE = 4.25s) schedule; if feedingTimers was extended
        // past that (a repeated/overlapping feed — hold, feed-all), the claim would drop while the
        // fish is still held, so UpdateFeedingFish's per-frame Feed() re-fires → the fish is fed
        // twice (a second OnFed / size stack). Feed() is only ever called from UpdateFeedingFish, so
        // feedingTimers always reaches 0 and ReleaseFeedingClaim always fires — no stuck claim.
        DOVirtual.DelayedCall(foodAnimationDuration, () =>
        {
            EndFoodAnimation();
            ShowLoveIcon(releaseFeedingOnComplete: false);
        });
    }
    
    public void Feed2()
    {
        if (isFeeding) return;
        isFeeding = true;
        OnFed?.Invoke(this);
        DOVirtual.DelayedCall(foodAnimationDuration, () =>
        {
            StartFeedingSequenceNoFood();        
        });
    }

    private void StartFeedingSequenceNoFood()
    {
        if (foodIcon) foodIcon.SetActive(false);
        if (loveIcon) loveIcon.SetActive(false);
        
        ShowLoveIcon(releaseFeedingOnComplete: false);
    }
    
    public void ReleaseFeedingClaim()
    {
        isFeeding = false;
    }

    private void StartFoodAnimation()
    {
        if (!foodIcon) return;

        foodSequence?.Kill();
        foodSequence = DOTween.Sequence()
            .Append(foodIcon.transform.DOLocalRotate(new Vector3(0, 0, rotationAngle), rotationSpeed))
            .Append(foodIcon.transform.DOLocalRotate(new Vector3(0, 0, -rotationAngle), rotationSpeed))
            .SetLoops(-1);
    }

    private void EndFoodAnimation()
    {
        if (!foodIcon) return;

        foodSequence?.Kill();
        foodIcon.transform.DOLocalRotate(Vector3.zero, 0.2f)
            .OnComplete(() => foodIcon.SetActive(false));
    }

    private void ShowLoveIcon(bool releaseFeedingOnComplete = true)
    {
        if (!loveIcon) return;

        loveIcon.SetActive(true);
        loveIcon.transform.localScale = Vector3.zero;

        loveSequence?.Kill();
        loveSequence = DOTween.Sequence()
            .Append(loveIcon.transform.DOScale(0.15f, 0.3f))
            .Append(loveIcon.transform.DOScale(0.1f, 0.2f))
            .AppendInterval(loveDisplayDuration - 0.8f)
            .Append(loveIcon.transform.DOScale(0f, 0.3f))
            .OnComplete(() =>
            {
                loveIcon.SetActive(false);
                if (releaseFeedingOnComplete) isFeeding = false;
            });
    }

    private void StopFeeding()
    {
        if (!isFeeding) return;

        foodSequence?.Kill();
        loveSequence?.Kill();
        DOTween.Kill(foodIcon?.transform);
        DOTween.Kill(loveIcon?.transform);

        if (foodIcon) foodIcon.SetActive(false);
        if (loveIcon) loveIcon.SetActive(false);

        isFeeding = false;
    }

    void OnDestroy()
    {
        StopFeeding();
        StopHello();
    }
}
