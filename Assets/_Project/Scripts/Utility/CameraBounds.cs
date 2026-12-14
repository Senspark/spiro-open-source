using UnityEngine;

/// <summary>
/// Caches the orthographic camera's world-space bounds once at startup.
/// Screen dimensions never change during the application lifetime,
/// so all consumers read from here instead of recalculating.
/// </summary>
public static class CameraBounds
{
    public static float HalfWidth  { get; private set; }
    public static float HalfHeight { get; private set; }
    public static float Width  => HalfWidth * 2f;
    public static float Height => HalfHeight * 2f;

    public static bool IsInitialized { get; private set; }

    public static void Initialize(Camera cam)
    {
        HalfHeight = cam.orthographicSize;
        HalfWidth  = HalfHeight * cam.aspect;
        IsInitialized = true;
    }

    public static void Reset()
    {
        HalfWidth = 0f;
        HalfHeight = 0f;
        IsInitialized = false;
    }
}
