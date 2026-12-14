using System.Globalization;
using DG.Tweening;
using TMPro;
using UnityEngine;

namespace Spiro.Shared.UI
{
    /// <summary>
    /// Rolls a TMP label from its previous number to a new one instead of snapping,
    /// with an optional scale punch when the value goes up.
    ///
    /// Two ways to reuse it, so no tab needs its own bespoke tween:
    ///  • Drop it on a label in a prefab and drive it with <see cref="SetValue"/>.
    ///  • Call <c>label.SetNumber(value)</c> (see <see cref="TMPNumberExtensions"/>) from any
    ///    existing <c>label.text = value.ToString()</c> site — the component is attached on
    ///    demand, so no prefab wiring is needed.
    ///
    /// The first value a label ever receives is rendered instantly: a screen opening should
    /// show the balance, not count up to it from zero.
    /// </summary>
    [AddComponentMenu("UI/Effects/Number Text Animator")]
    public class NumberTextAnimator : MonoBehaviour
    {
        /// <summary>Thousands-grouped, e.g. 1,234 — what the currency HUD uses.</summary>
        public const string FormatGrouped = "N0";

        /// <summary>No grouping, e.g. 1234 — what the reward popups use.</summary>
        public const string FormatPlain = "0";

        [Tooltip("Label to drive. Defaults to the TMP_Text on this GameObject.")]
        [SerializeField] private TMP_Text label;

        [Header("Text")]
        [Tooltip("Numeric format string: \"N0\" → 1,234, \"0\" → 1234.")]
        [SerializeField] private string format = FormatGrouped;
        [SerializeField] private string prefix = "";
        [SerializeField] private string suffix = "";

        [Header("Roll")]
        [Tooltip("Seconds the number takes to travel from the old value to the new one.")]
        [SerializeField, Min(0f)] private float duration = 0.6f;
        [SerializeField] private Ease ease = Ease.OutCubic;

        [Header("Punch")]
        [Tooltip("Scale-punch the label when the value increases.")]
        [SerializeField] private bool punchOnIncrease = true;
        [SerializeField, Min(0f)] private float punchStrength = 0.18f;
        [SerializeField, Min(0f)] private float punchDuration = 0.35f;

        // Value currently rendered (mid-roll this lags behind _target).
        private long _value;
        // Value the label is rolling towards; also what a Complete()/OnDisable snaps to.
        private long _target;
        // False until the label has shown a number once — the first one never animates.
        private bool _hasValue;

        private Tween _rollTween;
        private Tween _punchTween;
        private Vector3 _baseScale = Vector3.one;
        private bool _baseScaleCaptured;

        /// <summary>The value the label is showing, or rolling towards.</summary>
        public long Value => _target;

        private void Awake()
        {
            EnsureLabel();
        }

        private void OnDisable()
        {
            // A label hidden mid-roll must come back showing the final number, not a partial one.
            Complete();
        }

        private void OnDestroy()
        {
            _rollTween?.Kill();
            _punchTween?.Kill();
        }

        /// <summary>
        /// Get (or add) the animator driving <paramref name="target"/>. Lets call sites that only
        /// have a TMP_Text reference animate it without any prefab change.
        /// </summary>
        public static NumberTextAnimator Attach(TMP_Text target)
        {
            if (target == null) return null;

            var animator = target.GetComponent<NumberTextAnimator>();
            if (animator == null)
            {
                animator = target.gameObject.AddComponent<NumberTextAnimator>();
                animator.label = target;
            }
            return animator;
        }

        /// <summary>
        /// Override the inspector settings for this label. Null arguments leave a setting alone,
        /// so a call site can set just the format and keep the rest.
        /// </summary>
        public NumberTextAnimator Configure(string numberFormat = null, string textPrefix = null,
            string textSuffix = null)
        {
            if (numberFormat != null) format = numberFormat;
            if (textPrefix != null) prefix = textPrefix;
            if (textSuffix != null) suffix = textSuffix;
            return this;
        }

        /// <summary>
        /// Show <paramref name="value"/>, rolling to it from whatever is on screen.
        /// <paramref name="delay"/> holds the old number first — used to let a reward's flying
        /// icons land before the counter reacts.
        /// </summary>
        public void SetValue(long value, bool animate = true, float delay = 0f, float? rollDuration = null)
        {
            EnsureLabel();
            _target = value;

            var from = _value;
            var seconds = Mathf.Max(0f, rollDuration ?? duration);
            var canAnimate = animate && _hasValue && seconds > 0f && from != value && isActiveAndEnabled;
            if (!canAnimate)
            {
                RenderNow(value);
                return;
            }

            KillRoll();

            var progress = 0f;
            _rollTween = DOTween.To(() => progress, x =>
                {
                    progress = x;
                    Render(from + (long)System.Math.Round((value - from) * (double)x));
                }, 1f, seconds)
                .SetEase(ease)
                .SetDelay(delay)
                .SetLink(gameObject)
                .OnComplete(() => RenderNow(value));

            if (punchOnIncrease && value > from) Punch(delay);
        }

        /// <summary>Show <paramref name="value"/> immediately, with no roll.</summary>
        public void SetValueInstant(long value) => SetValue(value, animate: false);

        /// <summary>
        /// Roll from an explicit starting number — for "+N" reward labels, which want to count up
        /// from 0 every time they are shown rather than from their previous reward.
        /// </summary>
        public void PlayFrom(long from, long to, float delay = 0f, float? rollDuration = null)
        {
            SetValueInstant(from);
            SetValue(to, animate: true, delay: delay, rollDuration: rollDuration);
        }

        /// <summary>Stop any roll in progress and snap to the target value.</summary>
        public void Complete()
        {
            KillRoll();
            if (_hasValue) RenderNow(_target);
        }

        private void Punch(float delay)
        {
            KillPunch();
            if (label == null) return;

            _punchTween = label.rectTransform
                .DOPunchScale(Vector3.one * punchStrength, punchDuration, vibrato: 1, elasticity: 0.6f)
                .SetDelay(delay)
                .SetLink(gameObject)
                .OnComplete(() => label.rectTransform.localScale = _baseScale);
        }

        private void KillRoll()
        {
            _rollTween?.Kill();
            _rollTween = null;
        }

        private void KillPunch()
        {
            if (_punchTween == null) return;
            _punchTween.Kill();
            _punchTween = null;
            if (label != null) label.rectTransform.localScale = _baseScale;
        }

        private void RenderNow(long value)
        {
            KillRoll();
            Render(value);
        }

        private void Render(long value)
        {
            _value = value;
            _hasValue = true;
            if (label != null) label.text = prefix + value.ToString(format, CultureInfo.InvariantCulture) + suffix;
        }

        private void EnsureLabel()
        {
            if (label == null) label = GetComponent<TMP_Text>();
            if (label == null || _baseScaleCaptured) return;

            // Captured once: re-reading it while a punch is mid-flight would bake the punched
            // scale in as the resting one.
            _baseScale = label.rectTransform.localScale;
            _baseScaleCaptured = true;
        }
    }
}
