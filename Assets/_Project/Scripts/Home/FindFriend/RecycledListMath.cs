using UnityEngine;

/// <summary>
/// Pure index maths for a vertically recycled list (see FindFriendSeeAll). Rows are laid out
/// top-down at a fixed rowStep (height + spacing); only a small pool of row objects exists and
/// data index i always lives in pool slot i % poolSize, so scrolling one row re-binds exactly
/// one object.
/// </summary>
public static class RecycledListMath
{
    /// <summary>Total content height for count rows of rowStep with no trailing spacing.</summary>
    public static float ContentHeight(int count, float rowStep, float spacing)
    {
        if (count <= 0) return 0f;
        return count * rowStep - spacing;
    }

    /// <summary>Y offset (negative, content grows downwards) of the row at index.</summary>
    public static float RowOffset(int index, float rowStep) => -index * rowStep;

    /// <summary>
    /// How many row objects to keep alive: enough to fill the viewport plus bufferRows, never
    /// more than maxPoolSize or the data count. A non-positive viewport (layout not built yet)
    /// falls back to maxPoolSize.
    /// </summary>
    public static int PoolSize(int count, float viewportHeight, float rowStep, int bufferRows, int maxPoolSize)
    {
        if (count <= 0 || rowStep <= 0f) return 0;

        var visible = viewportHeight > 0f
            ? Mathf.CeilToInt(viewportHeight / rowStep) + bufferRows
            : maxPoolSize;

        return Mathf.Min(count, Mathf.Min(maxPoolSize, Mathf.Max(1, visible)));
    }

    /// <summary>
    /// First data index the pool should cover for the current scroll offset (content.anchoredPosition.y,
    /// >= 0 when scrolled down). Keeps one row of slack above the viewport and never lets the
    /// pool window run past the end of the data.
    /// </summary>
    public static int FirstIndex(float scrollY, float rowStep, int count, int poolSize)
    {
        if (count <= 0 || poolSize <= 0 || rowStep <= 0f) return 0;

        var topRow = Mathf.FloorToInt(Mathf.Max(0f, scrollY) / rowStep) - 1;
        return Mathf.Clamp(topRow, 0, Mathf.Max(0, count - poolSize));
    }

    /// <summary>Pool slot that data index maps to.</summary>
    public static int SlotOf(int index, int poolSize) => index % poolSize;
}
