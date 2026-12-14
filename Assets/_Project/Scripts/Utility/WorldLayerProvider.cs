using UnityEngine;

public static class WorldLayerProvider
{
    private static Transform _cached;

    public static void Set(Transform node)
    {
        _cached = node;
    }

    public static Transform Get()
    {
        if (_cached) return _cached;

        LogManager.LogError(
            "WorldLayerProvider: WorldLayer not available. " +
            "Ensure the scene script creates WorldLayer before this call."
        );
        _cached = null;
        return null;
    }

    public static void Reset()
    {
        _cached = null;
    }

    public static Vector2 WorldToLocal(Vector2 worldPos)
    {
        var layer = Get();
        if (!layer) return worldPos;
        return layer.InverseTransformPoint(worldPos);
    }

    /// <summary>
    /// Reparents node onto WorldLayer while preserving its visual position.
    /// </summary>
    public static void AttachPreservingWorldPos(Transform node, Transform anchor)
    {
        if (!node) return;
        var worldLayer = Get();
        if (!worldLayer)
        {
            node.SetParent(anchor, false);
            return;
        }

        node.SetParent(anchor, false);
        Vector3 worldPosition = node.position;
        node.SetParent(worldLayer, false);
        node.position = worldPosition;
    }
}
