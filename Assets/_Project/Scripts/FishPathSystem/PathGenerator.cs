using System.Collections.Generic;
using UnityEngine;

public enum PaddingEdge { Left = 0, Right = 1, Bottom = 2, Top = 3 }

public static class PathGenerator
{
    public static PaddingEdge OppositeEdge(PaddingEdge e)
    {
        switch (e)
        {
            case PaddingEdge.Left:   return PaddingEdge.Right;
            case PaddingEdge.Right:  return PaddingEdge.Left;
            case PaddingEdge.Bottom: return PaddingEdge.Top;
            default:                 return PaddingEdge.Bottom;
        }
    }

    // Random point inside the given padding zone (outside safeBounds, inside movementBounds)
    public static Vector2 RandomPaddingPoint(PaddingEdge edge, Rect safe, Rect movement)
    {
        float x, y;
        switch (edge)
        {
            case PaddingEdge.Left:
                x = Random.Range(movement.xMin, safe.xMin - 0.1f);
                y = Random.Range(movement.yMin, movement.yMax);
                break;
            case PaddingEdge.Right:
                x = Random.Range(safe.xMax + 0.1f, movement.xMax);
                y = Random.Range(movement.yMin, movement.yMax);
                break;
            case PaddingEdge.Bottom:
                x = Random.Range(movement.xMin, movement.xMax);
                y = Random.Range(movement.yMin, safe.yMin - 0.1f);
                break;
            default: // Top
                x = Random.Range(movement.xMin, movement.xMax);
                y = Random.Range(safe.yMax + 0.1f, movement.yMax);
                break;
        }
        return new Vector2(x, y);
    }

    // Build a quadratic bezier from start to end with a mild random perpendicular curve.
    public static (Vector2 p0, Vector2 p1, Vector2 p2) BuildBezier(
        Vector2 start, Vector2 end, float curvatureStrength)
    {
        var chord = end - start;
        var dir = chord.sqrMagnitude > 0.0001f ? chord.normalized : Vector2.right;
        var perp = new Vector2(-dir.y, dir.x);
        float offset = Random.Range(-curvatureStrength, curvatureStrength);
        var control = (start + end) * 0.5f + perp * offset;
        return (start, control, end);
    }

    // Sample point on quadratic bezier at t ∈ [0,1]
    public static Vector2 EvalBezier(float t, Vector2 p0, Vector2 p1, Vector2 p2)
    {
        float u = 1f - t;
        return u * u * p0 + 2f * u * t * p1 + t * t * p2;
    }

    // Sample unnormalized tangent direction at t
    public static Vector2 EvalBezierTangent(float t, Vector2 p0, Vector2 p1, Vector2 p2)
        => 2f * (1f - t) * (p1 - p0) + 2f * t * (p2 - p1);

    // Approximate arc length by subdivision
    public static float EstimateLength(Vector2 p0, Vector2 p1, Vector2 p2, int steps = 8)
    {
        float len = 0f;
        var prev = p0;
        for (int i = 1; i <= steps; i++)
        {
            var next = EvalBezier((float)i / steps, p0, p1, p2);
            len += (next - prev).magnitude;
            prev = next;
        }
        return Mathf.Max(len, 0.01f);
    }

    // Determine which padding edge a travel direction is heading toward.
    // Used to set lastEdge when a path is inherited mid-swim so that the dominant
    // axis (not a clamped corner position) drives the next OppositeEdge re-path.
    public static PaddingEdge EdgeFromTravelDir(Vector2 dir)
    {
        if (Mathf.Abs(dir.x) >= Mathf.Abs(dir.y))
            return dir.x < 0f ? PaddingEdge.Left : PaddingEdge.Right;
        return dir.y < 0f ? PaddingEdge.Bottom : PaddingEdge.Top;
    }

    // Determine which padding edge the given position is closest to being outside of
    public static PaddingEdge CurrentEdgeFromPosition(Vector2 pos, Rect safe)
    {
        float dLeft   = safe.xMin - pos.x;   // positive = outside left
        float dRight  = pos.x - safe.xMax;   // positive = outside right
        float dBottom = safe.yMin - pos.y;   // positive = outside bottom
        float dTop    = pos.y - safe.yMax;   // positive = outside top

        float best = dLeft;
        PaddingEdge edge = PaddingEdge.Left;
        if (dRight  > best) { best = dRight;  edge = PaddingEdge.Right;  }
        if (dBottom > best) { best = dBottom; edge = PaddingEdge.Bottom; }
        if (dTop    > best) {                 edge = PaddingEdge.Top;    }
        return edge;
    }

    // Generate per-fish V-formation offsets in path-local space.
    // Fish[0] is the leader at origin; others fan out behind in a V pattern.
    // localX = along travel dir (negative = behind), localY = perpendicular.
    // Full shuffle — use only when the group is fully off-screen (safe to reshuffle).
    public static void GenerateFormationOffsets(List<Vector2> offsets, int count, float spread)
    {
        while (offsets.Count < count) offsets.Add(Vector2.zero);
        while (offsets.Count > count) offsets.RemoveAt(offsets.Count - 1);

        if (count == 0) return;
        offsets[0] = Vector2.zero;

        for (int i = 1; i < count; i++)
        {
            int row   = (i + 1) / 2;
            float side = (i % 2 == 1) ? 1f : -1f;
            float back = row * spread * (0.6f + Random.Range(0f, 0.25f));
            float lat  = side * spread * (0.4f + Random.Range(0f, 0.30f));
            offsets[i] = new Vector2(-back, lat);
        }
    }

    // Non-shuffling variant: keeps existing fish at their current slots; only fills slots
    // for newly-added fish (indices >= previous count). Use this for on-screen transitions
    // (TARGET / HOME entry) so existing fish don't jump to re-randomized positions.
    public static void ExtendFormationOffsets(List<Vector2> offsets, int count, float spread)
    {
        // Trim excess (fish removed)
        while (offsets.Count > count) offsets.RemoveAt(offsets.Count - 1);
        // Fill new slots only — leave existing indices untouched
        for (int i = offsets.Count; i < count; i++)
        {
            int row    = (i + 1) / 2;
            float side = (i % 2 == 1) ? 1f : -1f;
            float back = row * spread * (0.6f + Random.Range(0f, 0.25f));
            float lat  = side * spread * (0.4f + Random.Range(0f, 0.30f));
            offsets.Add(new Vector2(-back, lat));
        }
    }

    // Convert path-local offset to world space using the travel direction.
    // localX maps to travel dir, localY maps to the left perpendicular.
    public static Vector2 LocalToWorld(Vector2 localOff, Vector2 travelDir)
    {
        if (travelDir.sqrMagnitude < 0.0001f) travelDir = Vector2.right;
        var perp = new Vector2(-travelDir.y, travelDir.x);
        return travelDir * localOff.x + perp * localOff.y;
    }

    // Inverse of LocalToWorld: project a world-space offset back into path-local space.
    // travelDir/perp form an orthonormal basis, so this is a plain dot-product projection.
    public static Vector2 WorldToLocal(Vector2 worldOff, Vector2 travelDir)
    {
        if (travelDir.sqrMagnitude < 0.0001f) travelDir = Vector2.right;
        else travelDir = travelDir.normalized;
        var perp = new Vector2(-travelDir.y, travelDir.x);
        return new Vector2(Vector2.Dot(worldOff, travelDir), Vector2.Dot(worldOff, perp));
    }
}
