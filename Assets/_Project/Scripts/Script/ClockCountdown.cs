using System;
using System.Collections;
using DG.Tweening;
using TMPro;
using UnityEngine;

public class ClockCountdown : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI timeTxt;
    [SerializeField] private RectTransform clockHand;

    private float stepDuration = 0.5f;    // time to swing one 90° step
    private float stepDelay = 0.5f;       // pause between steps
    private float bounceOvershoot = 1f;   // how far past the mark it bounces (smaller = subtler)

    private Sequence _handSequence;
    private float _handAngle;
    private Coroutine _countdownRoutine;

    private void OnEnable()
    {
        PlayHandAnimation();
        UpdateTimeText();
        _countdownRoutine = StartCoroutine(CountdownLoop());
    }

    private void OnDisable()
    {
        _handSequence?.Kill();
        _handSequence = null;

        if (_countdownRoutine != null)
        {
            StopCoroutine(_countdownRoutine);
            _countdownRoutine = null;
        }
    }

    // Ticks the remaining-time label once per second. Recomputed from DailyManager each tick (rather
    // than decrementing a local counter) so it never drifts and rolls straight over to ~23:59:59 the
    // instant the daily reset passes.
    private IEnumerator CountdownLoop()
    {
        var wait = new WaitForSeconds(1f);
        while (true)
        {
            yield return wait;
            UpdateTimeText();
        }
    }

    public static bool TryGetRemainingTimeText(out string formatted)
    {
        var daily = DailyManager.Instance;
        if (daily == null)
        {
            formatted = null;
            return false;
        }

        var remain = daily.TimeUntilNextDay;
        if (remain < TimeSpan.Zero) remain = TimeSpan.Zero;
        formatted = remain.ToString(@"hh\:mm\:ss");
        return true;
    }

    private void UpdateTimeText()
    {
        if (timeTxt == null) return;
        if (TryGetRemainingTimeText(out var formatted))
            timeTxt.text = formatted;
    }

    // Sweeps the hand through 0 → -90 → -180 → -270 → -360 then loops. Each 90° step takes
    // stepDuration with an OutBack ease, so it slightly overshoots (e.g. to -91) and bounces back onto
    // the mark (-90), then holds for stepDelay before the next step. LoopType.Restart rewinds the hand
    // to 0 on each loop; since -360 is the same orientation as 0, that wrap is seamless.
    //
    // We tween a raw float angle and build the rotation from it ourselves rather than tweening the
    // Transform's rotation directly: Unity normalises localEulerAngles (-90 becomes 270), which would
    // make DOTween wind the hand the long way back through 0 instead of continuing -90 → -91 → -92…
    private void PlayHandAnimation()
    {
        if (clockHand == null) return;

        _handSequence?.Kill();
        SetHandAngle(0f);

        _handSequence = DOTween.Sequence();
        for (var step = 1; step <= 4; step++)
        {
            var z = -90f * step;
            _handSequence.Append(
                DOTween.To(() => _handAngle, SetHandAngle, z, stepDuration)
                    .SetEase(Ease.OutBack, bounceOvershoot));
            _handSequence.AppendInterval(stepDelay);
        }

        _handSequence.SetLoops(-1, LoopType.Restart);
        _handSequence.SetLink(gameObject);
    }

    private void SetHandAngle(float z)
    {
        _handAngle = z;
        clockHand.localRotation = Quaternion.Euler(0f, 0f, z);
    }
}