using TMPro;

namespace Spiro.Shared.UI
{
    /// <summary>
    /// One-line adoption path for <see cref="NumberTextAnimator"/>: turns an existing
    /// <c>label.text = value.ToString()</c> into <c>label.SetNumber(value)</c>, no prefab
    /// wiring and no per-screen tween code.
    ///
    /// Every method is null-safe, so the <c>if (label)</c> guards the call sites already have
    /// stay optional.
    /// </summary>
    public static class TMPNumberExtensions
    {
        /// <summary>Roll the label from its current number to <paramref name="value"/>.</summary>
        public static void SetNumber(this TMP_Text label, long value,
            string format = NumberTextAnimator.FormatGrouped, string prefix = null,
            float delay = 0f, float? rollDuration = null)
        {
            NumberTextAnimator.Attach(label)?
                .Configure(format, prefix)
                .SetValue(value, animate: true, delay: delay, rollDuration: rollDuration);
        }

        /// <summary>
        /// Show <paramref name="value"/> with no roll — for a screen being populated, or a reset.
        /// Goes through the animator (rather than assigning .text) so the next animated call knows
        /// where it is rolling from.
        /// </summary>
        public static void SetNumberInstant(this TMP_Text label, long value,
            string format = NumberTextAnimator.FormatGrouped, string prefix = null)
        {
            NumberTextAnimator.Attach(label)?
                .Configure(format, prefix)
                .SetValueInstant(value);
        }

        /// <summary>
        /// Roll from an explicit starting number — for "+N" reward labels, which count up from 0
        /// each time they are shown rather than from the previous session's reward.
        /// </summary>
        public static void CountFrom(this TMP_Text label, long from, long to,
            string format = NumberTextAnimator.FormatPlain, string prefix = null,
            float delay = 0f, float? rollDuration = null)
        {
            NumberTextAnimator.Attach(label)?
                .Configure(format, prefix)
                .PlayFrom(from, to, delay, rollDuration);
        }
    }
}
