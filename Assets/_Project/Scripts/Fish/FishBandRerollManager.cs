using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Re-rolls a fish's rendering band (BG/MG/FG) when it leaves the screen.
/// Checks once per second whether each fish transitioned from on-screen to off-screen.
/// </summary>
public static class FishBandRerollManager
{
    private const float CHECK_INTERVAL = 1f;

    private class Tracked
    {
        public Transform fish;
        public FishBandController band;
        public float halfW;
        public float halfH;
        public bool wasOnScreen;
    }

    private static readonly List<Tracked> TrackedList = new();
    private static readonly HashSet<Transform> RegisteredNodes = new();
    private static float canvasHalfW;
    private static float canvasHalfH;
    private static float accumulator;

    public static void SetCanvasSize(float halfW, float halfH)
    {
        canvasHalfW = halfW;
        canvasHalfH = halfH;
    }

    public static void Register(Transform fish, FishBandController band, float halfW, float halfH)
    {
        if (!fish || !band) return;
        if (RegisteredNodes.Contains(fish)) return;
        RegisteredNodes.Add(fish);
        TrackedList.Add(new Tracked
        {
            fish = fish,
            band = band,
            halfW = halfW,
            halfH = halfH,
            wasOnScreen = true,
        });
    }

    public static void Unregister(Transform fish)
    {
        if (!RegisteredNodes.Remove(fish)) return;
        int idx = TrackedList.FindIndex(t => t.fish == fish);
        if (idx != -1) TrackedList.RemoveAt(idx);
    }

    public static void Clear()
    {
        TrackedList.Clear();
        RegisteredNodes.Clear();
        canvasHalfW = 0f;
        canvasHalfH = 0f;
        accumulator = 0f;
    }

    public static void Tick(float dt)
    {
        if (canvasHalfW <= 0f || canvasHalfH <= 0f)
        {
            LogManager.LogError("FishBandRerollManager: canvas size not set");
            return;
        }

        accumulator += dt;
        if (accumulator < CHECK_INTERVAL) return;
        accumulator = 0f;

        for (int i = TrackedList.Count - 1; i >= 0; i--)
        {
            var t = TrackedList[i];
            if (!t.fish)
            {
                TrackedList.RemoveAt(i);
                continue;
            }

            bool onScreen = IsOnScreen(t.fish.localPosition.x, t.fish.localPosition.y, t.halfW, t.halfH);
            if (t.wasOnScreen && !onScreen)
                t.band.RollNewBand();
            t.wasOnScreen = onScreen;
        }
    }

    private static bool IsOnScreen(float x, float y, float halfW, float halfH)
    {
        return Mathf.Abs(x) < canvasHalfW + halfW
            && Mathf.Abs(y) < canvasHalfH + halfH;
    }
}
