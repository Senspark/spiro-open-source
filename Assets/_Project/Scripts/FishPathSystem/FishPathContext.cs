using System.Collections.Generic;
using UnityEngine;

// Path state for a fish that was dropped directly onto the scene.
// These fish swim an independent solo bezier and are excluded from the
// group formation and group-center math.
public class FreeFishPath
{
    public Vector2 p0, p1, p2;        // bezier control points
    public float len;                  // estimated arc length
    public float dist;                 // current distance travelled along the bezier
    public Vector2 dir;               // current heading (updated from bezier tangent)
    public PaddingEdge lastEdge;      // edge of last destination (used to flip direction)
    public float entryElapsed;        // time since drop-in, used for initial speed ramp-up
}

public class FishPathContext
{
    public List<IFishView> fishViews = new();
    public List<Vector2> positions = new();
    public List<Vector2> velocities = new();
    public List<Vector2> groupOffsets = new();   // per-fish path-local formation offset
    public List<float?> circleAngles = new();    // used by HOME circling
    // Per-fish free-swim path (null = formation fish, non-null = dropped-in independent fish)
    public List<FreeFishPath> freePaths = new();
    // Per-fish feeding overlay. <= 0 means "not being fed"; > 0 = seconds remaining.
    // Independent of freePaths and of the layer's current IFishPathState — a fish can be
    // held here while the layer keeps running NORMAL/TARGET/HOME/etc. untouched.
    public List<float> feedingTimers = new();
    // Index-aligned with feedingTimers. true (default) = the hold plays the feed animation/food
    // icon; false = a silent hold (fish just stops in place, no eating), used e.g. by the "say
    // hello" gesture. Reset to true when the hold ends so the slot is clean for a later real feed.
    public List<bool> feedShowAnim = new();
    public FishName fishName;

    // Shared path state — written by NormalPathState, read by the feeding overlay
    // (BaseFishPathState.UpdateFeedingFish) for continuity
    public Vector2 pathP0, pathP1, pathP2;       // bezier control points
    public float pathLen = 1f;
    public float pathDist;
    public Vector2 pathTravelDir = Vector2.right;
    public Vector2 pathGroupCenter;
    public bool hasPath;

    // Smoothed travel direction shared across states so rotation never snaps at transitions.
    public Vector2 smoothedTravelDir = Vector2.right;
}

public class FishPathParameters
{
    public Rect safeBounds;           // visible screen area
    public Rect movementBounds;       // expanded outer boundary with padding
    public float maxSpeed;
    public float groupSpread;         // formation radius — controls fish spread in group
    public float separationRadius;    // minimum fish-to-fish distance
    public float fishHalfWidth;
    public float fishHalfHeight;
    public float curvatureStrength;   // max perpendicular offset for bezier curve
}
