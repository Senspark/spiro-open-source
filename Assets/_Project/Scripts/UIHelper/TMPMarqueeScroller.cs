using UnityEngine;
using TMPro;

/// <summary>
/// Attach to the SAME GameObject as a TMP_Text (TextMeshProUGUI / TextMeshPro).
/// Detects text overflow against a container width and, if it overflows,
/// scrolls it left to reveal the tail, pauses, scrolls back, pauses, and loops.
///
/// SETUP:
/// 1. Put the TMP text object inside a parent that has a Mask or Rect Mask 2D
///    component -- that parent is the visible "window" that clips the text
///    while it scrolls outside its bounds.
/// 2. Add this script directly on the TMP text object.
/// 3. (Optional) Assign "Viewport" to that masking parent's RectTransform.
///    If left empty it defaults to this object's direct parent.
/// 4. Tune Scroll Speed / Wait At Start / Wait At End to taste.
///
/// Text that fits within the viewport is left completely alone (original
/// alignment, overflow mode and position are all restored automatically).
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class TMPMarqueeScroller : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Defines the visible width (usually a masked parent). Defaults to this object's parent.")]
    [SerializeField] private RectTransform viewport;
    [Tooltip("Leave empty to auto-grab the TMP_Text on this GameObject.")]
    [SerializeField] private TMP_Text label;

    [Header("Scroll Behaviour")]
    [SerializeField] private float scrollSpeed = 40f;   // pixels per second
    [SerializeField] private float waitAtStart = 0.6f;  // pause before each scroll begins
    [SerializeField] private float waitAtEnd = 0.6f;    // pause once fully revealed, before scrolling back
    [Tooltip("Extra pixels scrolled past the exact reveal point, so the last letter isn't glued to the edge.")]
    [SerializeField] private float extraPadding = 10f;

    private RectTransform _rect;
    private float _initialX;
    private TextAlignmentOptions _originalAlignment;
    private TextOverflowModes _originalOverflow;

    private string _lastText;
    private bool _isOverflowing;
    private bool _scrollAllowed = true;
    private float _scroll;      // 0 = start position, _maxScroll = fully revealed
    private float _maxScroll;
    private float _timer;

    private enum State { Idle, WaitStart, ScrollToEnd, WaitEnd, ScrollToStart }
    private State _state = State.Idle;

    private void Awake()
    {
        _rect = GetComponent<RectTransform>();

        if (label == null)
            label = GetComponent<TMP_Text>();

        if (label == null)
        {
            Debug.LogError($"{nameof(TMPMarqueeScroller)} on '{name}' needs a TMP_Text component on the same object.", this);
            enabled = false;
            return;
        }

        if (viewport == null && transform.parent != null)
            viewport = transform.parent.GetComponent<RectTransform>();

        _initialX = _rect.anchoredPosition.x;
        _originalAlignment = label.alignment;
        _originalOverflow = label.overflowMode;
    }

    private void OnEnable()
    {
        _lastText = null; // force a re-check next Update
        CheckOverflow();
    }

    private void OnDisable()
    {
        ResetToIdle();
    }

    /// <summary>
    /// Enables or disables the actual scrolling animation without changing overflow detection.
    /// While disabled, overflowing text still switches to left-aligned/no-wrap so it isn't
    /// squashed, but stays parked at the start (scroll = 0) instead of animating.
    /// </summary>
    public void SetScrollEnabled(bool allowed)
    {
        if (_scrollAllowed == allowed) return;
        _scrollAllowed = allowed;

        if (!_isOverflowing) return;

        _scroll = 0f;
        ApplyScroll();
        if (_scrollAllowed)
        {
            _timer = waitAtStart;
            _state = State.WaitStart;
        }
        else
        {
            _state = State.Idle;
        }
    }

    private void Update()
    {
        if (label.text != _lastText)
        {
            _lastText = label.text;
            CheckOverflow();
        }

        if (!_isOverflowing || !_scrollAllowed)
            return;

        switch (_state)
        {
            case State.WaitStart:
                if (CountDown()) _state = State.ScrollToEnd;
                break;

            case State.ScrollToEnd:
                _scroll += scrollSpeed * Time.deltaTime;
                if (_scroll >= _maxScroll)
                {
                    _scroll = _maxScroll;
                    _timer = waitAtEnd;
                    _state = State.WaitEnd;
                }
                ApplyScroll();
                break;

            case State.WaitEnd:
                if (CountDown()) _state = State.ScrollToStart;
                break;

            case State.ScrollToStart:
                _scroll -= scrollSpeed * Time.deltaTime;
                if (_scroll <= 0f)
                {
                    _scroll = 0f;
                    _timer = waitAtStart;
                    _state = State.WaitStart;
                }
                ApplyScroll();
                break;
        }
    }

    private bool CountDown()
    {
        _timer -= Time.deltaTime;
        return _timer <= 0f;
    }

    private void CheckOverflow()
    {
        label.ForceMeshUpdate();

        float textWidth = label.preferredWidth;
        float viewWidth = viewport != null ? viewport.rect.width : _rect.rect.width;

        bool overflowing = textWidth > viewWidth;

        if (overflowing == _isOverflowing)
        {
            if (overflowing)
                _maxScroll = Mathf.Max(0f, textWidth - viewWidth) + extraPadding;
            return;
        }

        _isOverflowing = overflowing;

        if (_isOverflowing)
        {
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.overflowMode = TextOverflowModes.Overflow;
            label.enableWordWrapping = false; // older TMP API; use textWrappingMode = TextWrappingModes.NoWrap on newer versions if this warns

            _maxScroll = Mathf.Max(0f, textWidth - viewWidth) + extraPadding;
            _scroll = 0f;
            ApplyScroll();
            if (_scrollAllowed)
            {
                _timer = waitAtStart;
                _state = State.WaitStart;
            }
            else
            {
                _state = State.Idle;
            }
        }
        else
        {
            ResetToIdle();
        }
    }

    private void ResetToIdle()
    {
        if (label != null)
        {
            label.alignment = _originalAlignment;
            label.overflowMode = _originalOverflow;
        }
        _scroll = 0f;
        ApplyScroll();
        _state = State.Idle;
    }

    private void ApplyScroll()
    {
        Vector2 pos = _rect.anchoredPosition;
        pos.x = _initialX - _scroll;
        _rect.anchoredPosition = pos;
    }
}
