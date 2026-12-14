using UnityEngine;

public struct FishViewData
{
    public Vector2 position;
    public float rotation;
    public Vector2 velocity;
    public bool freeRotation;
    public bool hasNeighbors;
    // When set, overrides per-fish flip hysteresis so every fish in a group faces the same way.
    public bool? forceFlip;
}
