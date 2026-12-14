// ══════════════════════════════════════════════════════════════════════════
// ScrollPicker.cs  –  plain C# class (NOT a MonoBehaviour)
//
// GameObject layout required in hierarchy:
//   pickerRootObject   ← touch/pointer target, has a RectMask2D or Mask
//                         (height = visibleCount * itemHeight)
//     └─ Content       ← child named exactly "Content"
//
// Usage (from a MonoBehaviour):
//   _picker = new ScrollPicker(rootRect, contentRect, new ScrollPickerOptions {
//       Min = 0, Max = 23, Initial = 0
//   });
//   void Update()      => _picker.Update(Time.deltaTime);
//   void OnDestroy()   => _picker.Destroy();
//   int value          =  _picker.GetValue();
// ══════════════════════════════════════════════════════════════════════════

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

[Serializable]
public class ScrollPickerOptions
{
    public int   min;
    public int   max;
    public int   initial        = 0;
    public float itemHeight     = 0f;    // 0 = auto-derive from font size
    public int   visibleCount   = 5;     // must be odd
    public float edgeAlpha      = 80f / 255f;   // opacity at edges  (0-1)
    public float centerScale    = 1.15f;
    public float edgeScale      = 0.75f;
    public int   highlightFontSize = 50;
    public bool  loop           = true;  // false = clamp at min/max instead of wrapping around
}

public class ScrollPicker : IPointerDownHandler, IDragHandler, IPointerUpHandler
{
    // ── Public callbacks ─────────────────────────────────────────
    /// <summary>Called when the selected value changes after a snap.</summary>
    public Action<int> onValueChanged;

    /// <summary>Called on every scroll move when the highlighted index changes.</summary>
    public Action onScroll;

    // ── Config ───────────────────────────────────────────────────
    // _min/_max are the wheel's built label content (defaults to the full range passed at
    // construction, e.g. 0-23 for an hour picker) and normally never change, so the wheel
    // shows/scrolls through every number in that range. _limitMin/_limitMax are a separate,
    // mutable sub-range (defaults to the full _min.._max) that the *value* is clamped into —
    // set via SetLimit() at runtime (e.g. PopupChooseMode.ApplyBenefitLimits restricting a
    // free user's hour picker to 0) without rebuilding the wheel's labels.
    // SetLimit's optional restrictVisibleRange param additionally rebuilds _min/_max (and the
    // labels) to match, so the wheel only ever shows the reachable sub-range — used by the
    // minute picker so free users never see/scroll past 15 (see PopupChooseMode.ApplyBenefitLimits).
    private int   _min;
    private int   _max;
    private int   _limitMin;
    private int   _limitMax;
    private bool  _loop;
    private readonly float _itemH;
    private readonly int   _visibleCount;
    private readonly float _edgeAlpha;
    private readonly float _centerScale;
    private readonly float _edgeScale;
    private readonly int   _highlightFontSize;

    // True unless SetInteractable(false) was called (e.g. hour picker locked for free users).
    private bool _interactable = true;

    // ── GameObject ───────────────────────────────────────────────
    private readonly GameObject _root;
    private readonly GameObject _content;

    // ── Pointer-event plumbing ───────────────────────────────────
    // We attach a thin EventSystemProxy MonoBehaviour to the root GameObject
    // so we can receive Unity pointer events without being a MonoBehaviour ourselves.
    private EventSystemProxy _proxy;

    // ── Scroll state ─────────────────────────────────────────────
    private float _rawOffset;       // source of truth (px, unbounded)
    private float _tweenOffset;     // tracks interpolated position during snap
    private bool  _dragging;
    private float _lastY;
    private float _velocity;
    private int   _lastScrollValue = int.MinValue;

    // ── Tween state ──────────────────────────────────────────────
    private bool  _tweening;
    private float _tweenElapsed;
    private float _tweenDuration = 0.22f;
    private float _tweenStart;
    private float _tweenEnd;

    // ── Cached label list ─────────────────────────────────────────
    private readonly List<RectTransform> _items = new List<RectTransform>();

    // ── Derived helpers ───────────────────────────────────────────
    private int   Count => _max - _min + 1;
    private float LoopH => Count * _itemH;

    // ─────────────────────────────────────────────────────────────

    public ScrollPicker(GameObject root, GameObject content, ScrollPickerOptions opts)
    {
        _root    = root;
        _content = content;

        _min              = opts.min;
        _max              = opts.max;
        _limitMin         = opts.min;
        _limitMax         = opts.max;
        _loop             = opts.loop;
        _visibleCount     = opts.visibleCount;
        _edgeAlpha        = opts.edgeAlpha;
        _centerScale      = opts.centerScale;
        _edgeScale        = opts.edgeScale;
        _highlightFontSize = opts.highlightFontSize;

        // Auto-derive item height (same logic as TS original)
        float minSafeH = Mathf.Ceil(_highlightFontSize * _centerScale) + 16f;
        if (opts.itemHeight > 0f)
            _itemH = Mathf.Max(opts.itemHeight, minSafeH);
        else
            _itemH = Mathf.Max(60f, minSafeH);

        int initial   = Mathf.Clamp(opts.initial, _min, _max);
        _rawOffset    = (initial - _min) * _itemH;
        _tweenOffset  = _rawOffset;

        BuildLabels();
        MoveContent(_rawOffset);
        RefreshVisuals(_rawOffset);

        // Attach proxy MonoBehaviour for pointer events
        _proxy = root.gameObject.AddComponent<EventSystemProxy>();
        _proxy.Init(this);
    }

    // ── Public API ───────────────────────────────────────────────

    /// <summary>Call every frame from the parent MonoBehaviour's Update(). </summary>
    public void Update(float dt)
    {
        if (!_tweening) return;

        _tweenElapsed += dt;
        float t = Mathf.Min(_tweenElapsed / _tweenDuration, 1f);
        float e = 1f - Mathf.Pow(1f - t, 3f);   // cubicOut easing
        float off = _tweenStart + (_tweenEnd - _tweenStart) * e;

        MoveContent(off);
        RefreshVisuals(off);

        if (t >= 1f)
        {
            _tweening = false;
            MoveContent(_tweenEnd);
            RefreshVisuals(_tweenEnd);
        }
    }

    /// <summary>Call from parent OnDestroy(). Removes the proxy component.</summary>
    public void Destroy()
    {
        if (_proxy != null)
            UnityEngine.Object.Destroy(_proxy);
    }

    /// <summary>Returns the currently selected value.</summary>
    public int GetValue() => OffsetToIndex(_rawOffset) + _min;

    /// <summary>Programmatically jump to a value with no animation.</summary>
    public void SetValue(int value)
    {
        int clamped    = Mathf.Clamp(value, _limitMin, _limitMax);
        _rawOffset     = (clamped - _min) * _itemH;
        _tweenOffset   = _rawOffset;
        _tweening      = false;
        MoveContent(_rawOffset);
        RefreshVisuals(_rawOffset);
    }

    /// <summary>
    /// Restricts the pickable value to [min, max] and sets whether scrolling loops, at
    /// runtime (e.g. subscription tier change). Re-clamps the current value into the new
    /// limit if it now falls outside it.
    ///
    /// By default this does not touch the wheel's underlying label content — it still
    /// shows/scrolls through the full range it was constructed (or last rebuilt) with, only
    /// the reachable value is restricted. Pass <paramref name="restrictVisibleRange"/> = true
    /// to also rebuild the wheel's labels to exactly [min, max], so numbers outside the limit
    /// are never shown/scrolled to at all.
    /// </summary>
    public void SetLimit(int min, int max, bool loop, bool restrictVisibleRange = false)
    {
        _loop = loop;

        if (restrictVisibleRange && (min != _min || max != _max))
        {
            int currentValue = GetValue();
            _min      = min;
            _max      = max;
            _limitMin = min;
            _limitMax = max;
            BuildLabels();
            SetValue(Mathf.Clamp(currentValue, _min, _max));
            return;
        }

        _limitMin = Mathf.Clamp(min, _min, _max);
        _limitMax = Mathf.Clamp(max, _min, _max);

        int current = GetValue();
        int clamped = Mathf.Clamp(current, _limitMin, _limitMax);
        if (clamped != current) SetValue(clamped);
    }

    /// <summary>Blocks/unblocks drag-to-scroll input without changing the current value.</summary>
    public void SetInteractable(bool interactable)
    {
        _interactable = interactable;
        if (!_interactable) _dragging = false;
    }

    // ── IPointerDownHandler / IDragHandler / IPointerUpHandler ───
    // Called by EventSystemProxy

    void IPointerDownHandler.OnPointerDown(PointerEventData evt)
    {
        if (!_interactable) return;
        _tweening  = false;
        _dragging  = true;
        _lastY     = evt.position.y;
        _velocity  = 0f;
    }

    void IDragHandler.OnDrag(PointerEventData evt)
    {
        if (!_dragging) return;

        float dy    = evt.position.y - _lastY;
        _lastY      = evt.position.y;
        _velocity   = -dy;
        _rawOffset -= dy;
        if (!_loop) _rawOffset = Mathf.Clamp(_rawOffset, (_limitMin - _min) * _itemH, (_limitMax - _min) * _itemH);

        MoveContent(_rawOffset);
        RefreshVisuals(_rawOffset);

        int current = GetValue();
        if (onScroll != null)
        {
            _lastScrollValue = current;
            onScroll.Invoke();
        }
    }

    void IPointerUpHandler.OnPointerUp(PointerEventData evt)
    {
        if (!_dragging) return;
        _dragging   = false;
        _rawOffset -= _velocity * 3f;

        if (_loop)
        {
            float loopH   = LoopH;
            float wrapped = ((_rawOffset % loopH) + loopH) % loopH;
            float snapped = Mathf.Round(wrapped / _itemH) * _itemH;
            _rawOffset    = _rawOffset - wrapped + snapped;
        }
        else
        {
            float minOffset = (_limitMin - _min) * _itemH;
            float maxOffset = (_limitMax - _min) * _itemH;
            _rawOffset = Mathf.Clamp(Mathf.Round(_rawOffset / _itemH) * _itemH, minOffset, maxOffset);
        }

        StartTween(_rawOffset);
        onValueChanged?.Invoke(GetValue());
    }

    // ── Label construction ───────────────────────────────────────

    private void BuildLabels()
    {
        // Destroy existing children
        for (int i = _content.transform.childCount - 1; i >= 0; i--)
            UnityEngine.Object.Destroy(_content.transform.GetChild(i).gameObject);
        _items.Clear();

        // Looping wheels get 3 stacked copies of the label set so scrolling past either end
        // wraps seamlessly into the next/previous copy. Non-looping wheels get exactly 1 copy
        // so there is nothing to see past _min/_max — no wrapped "0" below the max item or
        // "max" above the min item (see PopupChooseMode's free-tier minute picker).
        int copyRange = _loop ? 1 : 0;
        for (int copy = -copyRange; copy <= copyRange; copy++)
        {
            for (int i = 0; i < Count; i++)
            {
                var go  = new GameObject($"item_{i}");
                go.transform.SetParent(_content.transform, false);

                var rt          = go.AddComponent<RectTransform>();
                rt.sizeDelta    = new Vector2(_root.GetComponent<RectTransform>().sizeDelta.x, _itemH);
                // Position: y increases downward in Unity UI, so invert
                rt.anchoredPosition = new Vector2(0f, (copy * Count + i) * _itemH);

                var lbl              = go.AddComponent<TextMeshProUGUI>();
                lbl.text             = Fmt(i + _min);
                lbl.fontSize         = _highlightFontSize;
                lbl.alignment        = TextAlignmentOptions.Center;
                lbl.color            = Color.white;
                lbl.enableAutoSizing = false;

                _items.Add(rt);
            }
        }

        // Resize content to hold all three copies
        _content.GetComponent<RectTransform>().sizeDelta = new Vector2(_content.GetComponent<RectTransform>().sizeDelta.x, LoopH * 3f);
    }

    private static string Fmt(int v) => v < 10 ? $"0{v}" : $"{v}";

    // ── Core helpers ─────────────────────────────────────────────

    private int OffsetToIndex(float rawOffset)
    {
        float loopH   = LoopH;
        float wrapped = ((rawOffset % loopH) + loopH) % loopH;
        return (int)Mathf.Round(wrapped / _itemH) % Count;
    }

    private void MoveContent(float rawOffset)
    {
        float loopH   = LoopH;
        float wrapped = ((rawOffset % loopH) + loopH) % loopH;
        // Invert sign: Unity UI y-axis is inverted vs Cocos
        _content.GetComponent<RectTransform>().anchoredPosition = new Vector2(_content.GetComponent<RectTransform>().anchoredPosition.x, -wrapped);
    }

    // ── Visuals ──────────────────────────────────────────────────

    private void RefreshVisuals(float rawOffset)
    {
        float loopH   = LoopH;
        int   half    = _visibleCount / 2;
        float wrapped = ((rawOffset % loopH) + loopH) % loopH;
        float centreF = wrapped / _itemH;

        foreach (var rt in _items)
        {
            if (!int.TryParse(rt.name.Replace("item_", ""), out int valIdx)) continue;

            float dist = valIdx - centreF;
            while (dist >  Count / 2f) dist -= Count;
            while (dist < -Count / 2f) dist += Count;

            float t = Mathf.Min(Mathf.Abs(dist) / half, 1f);

            // Opacity
            var lbl = rt.GetComponent<TextMeshProUGUI>();
            if (lbl != null)
            {
                Color c = lbl.color;
                c.a     = Mathf.Lerp(1f, _edgeAlpha, t);
                lbl.color = c;

                // Font size
                int minFontSize = Mathf.RoundToInt(_highlightFontSize * 0.6f);
                lbl.fontSize = Mathf.RoundToInt(Mathf.Lerp(_highlightFontSize, minFontSize, t));
            }

            // Scale
            float s = Mathf.Lerp(_centerScale, _edgeScale, t);
            rt.localScale = new Vector3(s, s, 1f);
        }

        _tweenOffset = rawOffset;
    }

    // ── Snap tween ───────────────────────────────────────────────

    private void StartTween(float targetOffset)
    {
        _tweening     = true;
        _tweenElapsed = 0f;
        _tweenStart   = _tweenOffset;
        _tweenEnd     = targetOffset;
    }
    
    // ── Touch handlers ──────────────────────────────────────────

    public void OnPointerDown(PointerEventData evt)
    {
        if (!_interactable) return;
        _tweening  = false;   // cancel any running tween
        _dragging  = true;
        _lastY     = evt.position.y;
        _velocity  = 0f;
    }

    public void OnDrag(PointerEventData evt)
    {
        if (!_dragging) return;

        float dy   = evt.position.y - _lastY;
        _lastY     = evt.position.y;
        _velocity  = -dy;
        _rawOffset -= dy;
        if (!_loop) _rawOffset = Mathf.Clamp(_rawOffset, (_limitMin - _min) * _itemH, (_limitMax - _min) * _itemH);

        MoveContent(_rawOffset);
        RefreshVisuals(_rawOffset);

        int currentValue = GetValue();
        if (onScroll != null && currentValue != _lastScrollValue)
        {
            _lastScrollValue = currentValue;
            onScroll.Invoke();
        }
    }

    public void OnPointerUp(PointerEventData evt)
    {
        if (!_dragging) return;
        _dragging   = false;
        _rawOffset  -= _velocity * 3f;

        if (_loop)
        {
            float loopH   = LoopH;
            float wrapped = ((_rawOffset % loopH) + loopH) % loopH;
            float snapped = Mathf.Round(wrapped / _itemH) * _itemH;
            _rawOffset    = _rawOffset - wrapped + snapped;
        }
        else
        {
            float minOffset = (_limitMin - _min) * _itemH;
            float maxOffset = (_limitMax - _min) * _itemH;
            _rawOffset = Mathf.Clamp(Mathf.Round(_rawOffset / _itemH) * _itemH, minOffset, maxOffset);
        }

        StartTween(_rawOffset);

        onValueChanged?.Invoke(GetValue());
    }
    
    public void SetValue(int value, bool animated = false)
    {
        int clamped  = Mathf.Clamp(value, _limitMin, _limitMax);
        float target = (clamped - _min) * _itemH;
        _rawOffset   = target;

        if (animated)
        {
            StartTween(target);
        }
        else
        {
            _tweenOffset = target;
            _tweening    = false;
            MoveContent(target);
            RefreshVisuals(target);
        }
    }

    // ════════════════════════════════════════════════════════════
    // Inner proxy MonoBehaviour – bridges Unity's event system to
    // the plain C# ScrollPicker class.
    // ════════════════════════════════════════════════════════════
    public class EventSystemProxy : MonoBehaviour,
        IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private ScrollPicker _owner;

        public void Init(ScrollPicker owner) => _owner = owner;

        public void OnPointerDown(PointerEventData evt) => _owner.OnPointerDown(evt);
        public void OnDrag(PointerEventData evt)        => _owner.OnDrag(evt);
        public void OnPointerUp(PointerEventData evt)   => _owner.OnPointerUp(evt);
    }
}