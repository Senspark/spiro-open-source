using System.Collections.Generic;
using Spiro.Shared;
using Spiro.Shop;
using UnityEngine;
using Utilities;

/// <summary>
/// Example consumer for <see cref="GestureButton"/>. It owns the feed domain logic and wires it up
/// by subscribing to the gesture events - the button itself knows nothing about feeding.
/// Reproduces the original FeedButton behaviour (single tap feeds one fish, double tap feeds all,
/// hold repeatedly feeds), but keeps the gesture detection in a reusable component.
/// </summary>
public class FeedGestureHandler : MonoBehaviour
{
    private const float DoubleTapLockDuration = 3f;
    private const float HoldLockDuration = 2f;

    [SerializeField] private GestureButton gestureButton;

    private static bool HasPremiumFeed => SubscriptionService.Current.AllowPremiumFeed;

    private void Awake()
    {
        if (!gestureButton) gestureButton = GetComponentInChildren<GestureButton>();
    }

    private void OnEnable()
    {
        if (!gestureButton) return;

        RefreshPremiumGate();

        // Re-read the premium gate on every press. The subscription state resolves asynchronously
        // (server confirm / premium flag / cheat toggle) and may only become true AFTER this scene
        // is enabled, so caching it once here would leave double-tap (feed all) permanently dead for
        // a genuinely subscribed user. GestureButton fires OnPointerDownEvent before it reads
        // EnableAdvancedGestures, so refreshing here takes effect for the very same press — matching
        // the live-read behaviour of the old FeedButton.
        gestureButton.OnPointerDownEvent += RefreshPremiumGate;

        gestureButton.OnSingleClick += HandleSingleClick;
        gestureButton.OnSingleClickResolved += HandleSingleClickResolved;
        gestureButton.OnDoubleTap += HandleDoubleTap;
        gestureButton.OnHoldTick += HandleHoldTick;
        gestureButton.OnHoldReleased += HandleHoldReleased;
    }

    private void OnDisable()
    {
        if (!gestureButton) return;

        gestureButton.OnPointerDownEvent -= RefreshPremiumGate;

        gestureButton.OnSingleClick -= HandleSingleClick;
        gestureButton.OnSingleClickResolved -= HandleSingleClickResolved;
        gestureButton.OnDoubleTap -= HandleDoubleTap;
        gestureButton.OnHoldTick -= HandleHoldTick;
        gestureButton.OnHoldReleased -= HandleHoldReleased;
    }

    // Sync the gesture button's advanced-gesture gate with the current (live) premium entitlement.
    private void RefreshPremiumGate() => gestureButton.EnableAdvancedGestures = HasPremiumFeed;

    // In advanced (premium) mode a first tap may still turn into a double-tap, so DON'T feed here —
    // otherwise a double-tap drops a single pellet (from this immediate single click) *and* the
    // feed-all pellets, leaving one fish with two pellets. Feeding is deferred to
    // HandleSingleClickResolved, which fires only once the double-tap window closes with no second tap.
    // In non-advanced mode there is no double-tap (and OnSingleClickResolved never fires), so feed
    // immediately for responsiveness.
    private void HandleSingleClick()
    {
        if (!gestureButton.EnableAdvancedGestures) FeedOneRandomFish("single");
    }

    // Confirmed single tap (double-tap window elapsed with no second tap, advanced mode only) →
    // feed one fish, then apply the cooldown. A double-tap cancels this, so it never also feeds one.
    private void HandleSingleClickResolved()
    {
        FeedOneRandomFish("single");
        gestureButton.Lock(FishConfig.COUNT_DOWN);
    }

    private void HandleDoubleTap()
    {
        VibrationHelper.Vibrate();
        EventManager.Instance.Emit(EventKey.FeedAllFish2, 0f);
        LogManager.Log("[FeedGestureHandler] double tap - feeding all fish (pellets)");
        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.FeedFish, new Dictionary<string, object> { { "style", "feed_all" } });
        gestureButton.Lock(DoubleTapLockDuration);
    }

    private void HandleHoldTick() => FeedOneRandomFish("hold");

    private void HandleHoldReleased()
    {
        LogManager.Log("[FeedGestureHandler] hold released");
        gestureButton.Lock(HoldLockDuration);
    }

    private void FeedOneRandomFish(string style)
    {
        VibrationHelper.Vibrate();
        EventManager.Instance.Emit(EventKey.FeedFish2, 0f);
        LogManager.Log("[FeedGestureHandler] feedFish event");
        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.FeedFish, new Dictionary<string, object> { { "style", style } });
    }
}
