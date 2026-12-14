using UnityEngine;

namespace Utilities
{
    /// <summary>
    /// Shared helpers for driving progress <see cref="UnityEngine.UI.Slider"/>s. Use these wherever a
    /// normalized (0..1) progress value is pushed onto a slider so every bar behaves consistently.
    /// </summary>
    public static class SliderHelper
    {
        /// <summary>
        /// Minimum visible fill for a non-zero progress. A bar that has any progress at all should still
        /// read as "started" rather than looking empty, so values in (0, <see cref="MinVisibleProgress"/>]
        /// are clamped up to this floor.
        /// </summary>
        public const float MinVisibleProgress = 0.1f;

        /// <summary>
        /// Maps a raw normalized progress value to the value that should actually be shown on the slider:
        /// <list type="bullet">
        /// <item>0 (or less) → 0 — nothing started, bar is empty.</item>
        /// <item>(0, <see cref="MinVisibleProgress"/>] → <see cref="MinVisibleProgress"/> — any progress
        /// snaps up to the visible floor so the bar never looks empty while it has progress.</item>
        /// <item>&gt; <see cref="MinVisibleProgress"/> → the value itself (clamped to 1).</item>
        /// </list>
        /// </summary>
        public static float GetDisplayProgress(float value)
        {
            if (value <= 0f) return 0f;
            if (value <= MinVisibleProgress) return MinVisibleProgress;
            return Mathf.Min(value, 1f);
        }
    }
}