using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public enum ScreenGestureType { None, Tap, DoubleTap, HoldStart, HoldTick, HoldRelease, Swipe }

public readonly struct ScreenGesture
{
    public readonly ScreenGestureType Type;
    public readonly Vector2 WorldPos;   // tap / double-tap / hold position (also swipe start)
    public readonly Vector2 SwipeDir;   // normalized world direction (Swipe only)

    public ScreenGesture(ScreenGestureType type, Vector2 worldPos, Vector2 swipeDir)
    {
        Type = type;
        WorldPos = worldPos;
        SwipeDir = swipeDir;
    }

    public static readonly ScreenGesture None = new(ScreenGestureType.None, default, default);
}

public class ScreenGestureDetector
{
    // Timing (seconds)
    private const float DoubleTapWindow = 0.3f;
    private const float HoldThreshold = 0.35f;
    private const float HoldTickInterval = 1f;

    // Movement thresholds in density-independent pixels (dp), scaled by device DPI at runtime.
    // A raw-pixel constant shrinks physically as screen density rises: on a high-DPI phone the old
    // 15 px tolerance was ~1 mm, so ordinary finger jitter exceeded it and taps were dropped. Android
    // baseline: 160 dpi ⇒ 1 dp = 1 px. See MoveTolerance / SwipeMinDistance below.
    private const float MoveToleranceDp = 24f;    // max travel still counted as a stationary tap/hold
    private const float SwipeMinDistanceDp = 60f; // min travel on release (no hold) to count as a swipe

    // dp → px for this device. Screen.dpi can be 0 when the platform can't report it; fall back to a
    // mid-range density (~2.5×) so the thresholds stay forgiving rather than collapsing to raw dp.
    private static float DpToPx(float dp)
    {
        float dpi = Screen.dpi;
        float scale = dpi > 0f ? dpi / 160f : 2.5f;
        return dp * scale;
    }

    private static float MoveTolerance => DpToPx(MoveToleranceDp);
    private static float SwipeMinDistance => DpToPx(SwipeMinDistanceDp);

    // Active-pointer state
    private bool tracking;
    private Vector2 downScreenPos;
    private float downTime;
    private bool moved;
    private bool holdActive;
    private float lastHoldTick;

    // Pending single tap (held back to see whether a second tap turns it into a double-tap)
    private bool pendingTap;
    private float pendingTapTime;
    private Vector2 pendingTapWorld;

    /// <summary>Call once per frame. Returns the gesture recognized this frame, or None.</summary>
    public ScreenGesture Poll()
    {
        // New Input System: Pointer.current unifies the editor mouse and on-device touch. It can be
        // null when no pointing device is present this frame — bail out rather than throw.
        var pointer = Pointer.current;
        if (pointer == null) return ScreenGesture.None;

        if (pointer.press.wasPressedThisFrame) BeginPointer();

        if (tracking && pointer.press.isPressed)
        {
            var hold = UpdateHold();
            if (hold.Type != ScreenGestureType.None) return hold;
        }

        if (pointer.press.wasReleasedThisFrame)
        {
            var up = EndPointer();
            if (up.Type != ScreenGestureType.None) return up;
        }

        return ResolvePendingTap();
    }

    private void BeginPointer()
    {
        // Ignore presses that start over a UI element (buttons, etc.) — those belong to the UI.
        if (IsOverUI()) { tracking = false; return; }

        tracking = true;
        downScreenPos = PointerScreenPos();
        downTime = Time.unscaledTime;
        moved = false;
        holdActive = false;
        lastHoldTick = downTime;
    }

    private ScreenGesture UpdateHold()
    {
        if (Vector2.Distance(PointerScreenPos(), downScreenPos) > MoveTolerance)
            moved = true; // drifted too far — no longer a stationary tap/hold

        if (moved) return ScreenGesture.None;

        float held = Time.unscaledTime - downTime;
        if (!holdActive && held >= HoldThreshold)
        {
            holdActive = true;
            lastHoldTick = Time.unscaledTime;
            return new ScreenGesture(ScreenGestureType.HoldStart, WorldPoint(PointerScreenPos()), default);
        }
        if (holdActive && Time.unscaledTime - lastHoldTick >= HoldTickInterval)
        {
            lastHoldTick = Time.unscaledTime;
            return new ScreenGesture(ScreenGestureType.HoldTick, WorldPoint(PointerScreenPos()), default);
        }
        return ScreenGesture.None;
    }

    private ScreenGesture EndPointer()
    {
        if (!tracking) return ScreenGesture.None;
        tracking = false;

        if (holdActive)
        {
            holdActive = false;
            return new ScreenGesture(ScreenGestureType.HoldRelease, WorldPoint(PointerScreenPos()), default);
        }

        float dist = Vector2.Distance(PointerScreenPos(), downScreenPos);
        if (dist > SwipeMinDistance)
        {
            Vector2 dir = (WorldPoint(PointerScreenPos()) - WorldPoint(downScreenPos)).normalized;
            return new ScreenGesture(ScreenGestureType.Swipe, WorldPoint(downScreenPos), dir);
        }

        // Any release below the swipe threshold that never became a hold is a tap. No separate
        // "moved" dead-zone: finger jitter under the swipe distance must not silently drop the tap.
        // `moved` still exists solely to block a drifting press from turning into a hold (UpdateHold).
        Vector2 world = WorldPoint(PointerScreenPos());
        if (pendingTap && Time.unscaledTime - pendingTapTime <= DoubleTapWindow)
        {
            pendingTap = false;
            return new ScreenGesture(ScreenGestureType.DoubleTap, world, default);
        }

        pendingTap = true;
        pendingTapTime = Time.unscaledTime;
        pendingTapWorld = world;
        return ScreenGesture.None;
    }

    // A pending first tap becomes a confirmed single tap once the double-tap window closes.
    private ScreenGesture ResolvePendingTap()
    {
        if (!pendingTap) return ScreenGesture.None;
        if (Time.unscaledTime - pendingTapTime <= DoubleTapWindow) return ScreenGesture.None;

        pendingTap = false;
        return new ScreenGesture(ScreenGestureType.Tap, pendingTapWorld, default);
    }

    private static bool IsOverUI() =>
        EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

    // Current pointer position in screen pixels (New Input System). Returns zero when no pointing
    // device is present; callers only reach here inside a frame where Pointer.current was non-null.
    private static Vector2 PointerScreenPos()
    {
        var p = Pointer.current;
        return p != null ? p.position.ReadValue() : Vector2.zero;
    }

    private static Vector2 WorldPoint(Vector3 screenPos)
    {
        var cam = Camera.main;
        if (!cam) return Vector2.zero;
        screenPos.z = -cam.transform.position.z;
        return cam.ScreenToWorldPoint(screenPos);
    }
}