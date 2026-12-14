using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using Spiro.Shop;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Utilities;

public class FeedButton : MonoBehaviour
{
    private const float DoubleTapWindow = 0.3f;
    private const float HoldRecognizeThreshold = 0.35f;
    private const float HoldLogInterval = 1f;
    private const float DoubleTapLockDuration = 3f;
    private const float HoldLockDuration = 2f;

    private Button feedButton;

    private bool isPointerDown;
    private bool isHolding;
    private int pendingTapCount;

    private CancellationTokenSource holdCts;
    private CancellationTokenSource tapCts;

    private void Awake()
    {
        feedButton = GetComponentInChildren<Button>();
        feedButton.onClick.RemoveAllListeners();

        EventTrigger trigger = feedButton.gameObject.GetComponent<EventTrigger>();
        if (!trigger) trigger = feedButton.gameObject.AddComponent<EventTrigger>();

        EventTrigger.Entry pointerDownEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
        pointerDownEntry.callback.AddListener(_ => OnPointerDown());
        trigger.triggers.Add(pointerDownEntry);

        EventTrigger.Entry pointerUpEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
        pointerUpEntry.callback.AddListener(_ => OnPointerUp());
        trigger.triggers.Add(pointerUpEntry);
    }

    private void OnDestroy()
    {
        holdCts?.Cancel();
        tapCts?.Cancel();
    }

    private static bool HasPremiumFeed => SubscriptionService.Current.AllowPremiumFeed;

    private void OnPointerDown()
    {
        if (!feedButton.interactable) return;

        isPointerDown = true;
        isHolding = false;

        // Free users only get the plain single-tap feed — skip hold detection entirely.
        if (!HasPremiumFeed) return;

        holdCts?.Cancel();
        holdCts = new CancellationTokenSource();
        DetectHold(holdCts.Token).Forget();
    }

    private void OnPointerUp()
    {
        if (!isPointerDown) return;
        isPointerDown = false;
        holdCts?.Cancel();

        if (isHolding)
        {
            isHolding = false;
            LogManager.Log("[FeedButton] hold released");
            LockButton(HoldLockDuration).Forget();
            return;
        }

        // Free users don't get double-tap (feed all) — resolve every tap as a single tap immediately.
        if (!HasPremiumFeed)
        {
            OnSingleClick();
            return;
        }

        RegisterTap();
    }

    private async UniTaskVoid DetectHold(CancellationToken token)
    {
        bool canceled = await UniTask
            .Delay((int)(HoldRecognizeThreshold * 1000f), cancellationToken: token)
            .SuppressCancellationThrow();
        if (canceled || !isPointerDown) return;

        // Held past the threshold: this is a hold, not a tap. Drop any pending tap/double-tap resolution.
        isHolding = true;
        tapCts?.Cancel();
        pendingTapCount = 0;

        while (isPointerDown)
        {
            FeedOneRandomFish("hold");
            canceled = await UniTask
                .Delay((int)(HoldLogInterval * 1000f), cancellationToken: token)
                .SuppressCancellationThrow();
            if (canceled) return;
        }
    }

    private void RegisterTap()
    {
        pendingTapCount++;

        if (pendingTapCount >= 2)
        {
            tapCts?.Cancel();
            pendingTapCount = 0;
            OnDoubleTap();
            return;
        }

        // Do NOT feed on the first tap: a premium user can still turn this into a double-tap, whose
        // FeedAllFish feeds every fish — a superset that would double-feed this one (fed once here,
        // again by FeedAllFish → 2 feeds / 2 size stacks). Defer the single feed to ResolveSingleTap,
        // which fires only once the double-tap window closes with no second tap. Mirrors
        // FeedGestureHandler.OnSingleClickResolved (see docs/feed_fish2.md).
        tapCts?.Cancel();
        tapCts = new CancellationTokenSource();
        ResolveSingleTap(tapCts.Token).Forget();
    }

    private async UniTaskVoid ResolveSingleTap(CancellationToken token)
    {
        bool canceled = await UniTask
            .Delay((int)(DoubleTapWindow * 1000f), cancellationToken: token)
            .SuppressCancellationThrow();
        if (canceled) return; // a second tap arrived → OnDoubleTap handled it, so don't single-feed

        pendingTapCount = 0;
        FeedOneRandomFish("single");
        LockButton(FishConfig.COUNT_DOWN).Forget();
    }

    private void FeedOneRandomFish(string style)
    {
        VibrationHelper.Vibrate();

        EventManager.Instance.Emit(EventKey.FeedFish, 0f);
        LogManager.Log("[FeedButton] feedFish event");
        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.FeedFish, new Dictionary<string, object> { { "style", style } });
    }

    private void OnSingleClick()
    {
        FeedOneRandomFish("single");
        LockButton(FishConfig.COUNT_DOWN).Forget();
    }

    private void OnDoubleTap()
    {
        VibrationHelper.Vibrate();

        EventManager.Instance.Emit(EventKey.FeedAllFish, 0f);
        LogManager.Log("[FeedButton] double tap detected - feeding all fish (pellets)");
        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.FeedFish, new Dictionary<string, object> { { "style", "feed_all" } });

        LockButton(DoubleTapLockDuration).Forget();
    }

    private async UniTaskVoid LockButton(float seconds)
    {
        feedButton.interactable = false;
        await UniTask.Delay((int)(seconds * 1000f));
        if (feedButton) feedButton.interactable = true;
    }
}
