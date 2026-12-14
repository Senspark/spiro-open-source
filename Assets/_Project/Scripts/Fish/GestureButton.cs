using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class GestureButton : MonoBehaviour
{
    [Header("Timing (seconds)")]
    [SerializeField] private float doubleTapWindow = 0.3f;
    [SerializeField] private float holdRecognizeThreshold = 0.35f;
    [SerializeField] private float holdTickInterval = 1f;
    
    public bool EnableAdvancedGestures { get; set; } = true;

    public event Action OnPointerDownEvent;
    public event Action OnPointerUpEvent;
    public event Action OnSingleClick;
    public event Action OnSingleClickResolved;
    public event Action OnDoubleTap;
    public event Action OnHoldStart;
    public event Action OnHoldTick;
    public event Action OnHoldReleased;

    private Button button;

    private bool isPointerDown;
    private bool isHolding;
    private int pendingTapCount;

    private CancellationTokenSource holdCts;
    private CancellationTokenSource tapCts;

    public bool Interactable
    {
        get => button && button.interactable;
        set { if (button) button.interactable = value; }
    }

    private void Awake()
    {
        button = GetComponentInChildren<Button>();
        button.onClick.RemoveAllListeners();

        EventTrigger trigger = button.gameObject.GetComponent<EventTrigger>();
        if (!trigger) trigger = button.gameObject.AddComponent<EventTrigger>();

        AddTrigger(trigger, EventTriggerType.PointerDown, OnPointerDown);
        AddTrigger(trigger, EventTriggerType.PointerUp, OnPointerUp);
    }

    private void OnDestroy()
    {
        holdCts?.Cancel();
        tapCts?.Cancel();
    }

    private static void AddTrigger(EventTrigger trigger, EventTriggerType type, Action handler)
    {
        EventTrigger.Entry entry = new EventTrigger.Entry { eventID = type };
        entry.callback.AddListener(_ => handler());
        trigger.triggers.Add(entry);
    }

    private void OnPointerDown()
    {
        if (!button.interactable) return;

        isPointerDown = true;
        isHolding = false;

        OnPointerDownEvent?.Invoke();

        // Without advanced gestures every press resolves to a plain single tap - skip hold detection.
        if (!EnableAdvancedGestures) return;

        holdCts?.Cancel();
        holdCts = new CancellationTokenSource();
        DetectHold(holdCts.Token).Forget();
    }

    private void OnPointerUp()
    {
        if (!isPointerDown) return;
        isPointerDown = false;
        holdCts?.Cancel();

        OnPointerUpEvent?.Invoke();

        if (isHolding)
        {
            isHolding = false;
            OnHoldReleased?.Invoke();
            return;
        }

        if (!EnableAdvancedGestures)
        {
            OnSingleClick?.Invoke();
            return;
        }

        RegisterTap();
    }

    private async UniTaskVoid DetectHold(CancellationToken token)
    {
        bool canceled = await UniTask
            .Delay((int)(holdRecognizeThreshold * 1000f), cancellationToken: token)
            .SuppressCancellationThrow();
        if (canceled || !isPointerDown) return;

        // Held past the threshold: this is a hold, not a tap. Drop any pending tap resolution.
        isHolding = true;
        tapCts?.Cancel();
        pendingTapCount = 0;

        OnHoldStart?.Invoke();

        while (isPointerDown)
        {
            OnHoldTick?.Invoke();
            canceled = await UniTask
                .Delay((int)(holdTickInterval * 1000f), cancellationToken: token)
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
            OnDoubleTap?.Invoke();
            return;
        }

        // Fire the single tap immediately so it never feels delayed. If a second tap arrives,
        // OnDoubleTap fires as well - subscribers should treat double-tap as a superset of single
        // so an early single tap never causes a problem.
        OnSingleClick?.Invoke();

        tapCts?.Cancel();
        tapCts = new CancellationTokenSource();
        ResolveSingleTap(tapCts.Token).Forget();
    }

    private async UniTaskVoid ResolveSingleTap(CancellationToken token)
    {
        bool canceled = await UniTask
            .Delay((int)(doubleTapWindow * 1000f), cancellationToken: token)
            .SuppressCancellationThrow();
        if (canceled) return;

        pendingTapCount = 0;
        OnSingleClickResolved?.Invoke();
    }

    /// <summary>Disable interaction for <paramref name="seconds"/>, then re-enable. Handy cooldown helper for subscribers.</summary>
    public void Lock(float seconds) => LockRoutine(seconds).Forget();

    private async UniTaskVoid LockRoutine(float seconds)
    {
        if (button) button.interactable = false;
        await UniTask.Delay((int)(seconds * 1000f));
        if (button) button.interactable = true;
    }
}
