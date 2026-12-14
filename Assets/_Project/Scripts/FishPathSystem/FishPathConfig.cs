public static class FishPathConfig
{
    // ── Debug visualization (Scene view only) ─────────────────────────────────
    // Toggle via FishPathDebugger component or set directly in code.
    public static bool ShowPathDebug = true;

    // ── Global tuning — change these to adjust all fish at once ───────────────
    public static float BASE_SPEED = 0.8f;
    // Formation spacer — MAIN knob for fish spacing.
    // Each fish's V-formation slot is offset by (row × SPREAD × factor) from the leader.
    // ↑ increase → fish spread further apart in the group (wider, deeper formation).
    // ↓ decrease → fish cluster more tightly together.
    public static float BASE_SPREAD = 1.5f;
    // Reactive collision guard — secondary to BASE_SPREAD.
    // When two fish come within this radius, a gentle push separates them (×0.3 weight).
    // Only fires when fish are already overlapping; does NOT proactively widen the formation.
    // Set to at least the fish's visible diameter to prevent sprites clipping through each other.
    public static float BASE_SEPARATION = 1.5f;

    // Path curvature — max perpendicular offset from mid-point, world units
    public const float DEFAULT_CURVATURE = 1.5f;

    // Minimum path progress fraction before "all off-screen" re-path is allowed
    public const float MIN_PATH_PROGRESS_FRACTION = 0.25f;

    // Safety cap: force re-path if progress exceeds this (handles deep formations that
    // may never fully clear the visible area, e.g. when the screen is very wide)
    public const float MAX_PATH_PROGRESS_FRACTION = 2f;

    // Arrival thresholds (mirrored from FishConfig for compatibility)
    public const float TARGET_ARRIVAL_DISTANCE = 0.5f;
    public const float HOME_ARRIVAL_DISTANCE = 1f;

    // HOME circling (same values as FishConfig)
    public const float HOME_STAY_DURATION = 16f;
    public const float CIRCLE_RADIUS = 1.5f;
    public const float CIRCLE_SPEED = 1f;

    // Feeding duration (same as FishConfig)
    public const float FISH_FEED_TIME = 3f;

    // RELAX sin-path (same values as FishConfig)
    public const float SIN_SPEED = 0.8f;
    public const float SIN_AMPLITUDE = 0.5f;
    public const float SIN_FREQUENCY = 0.7f;
    public const float RELAX_MARGIN = -1.5f;

    // BEGIN state delay range (milliseconds)
    public const float BEGIN_DELAY_MIN = 2000f;
    public const float BEGIN_DELAY_MAX = 8000f;

    // Facing gate: minimum fraction of maxSpeed the group must be moving to apply the gate
    public const float FACING_GATE_MIN_SPEED_FRACTION = 0.15f;

    // Facing gate: targets whose direction is within this normalized x of straight
    // vertical impose no horizontal facing preference, so they are always allowed.
    public const float FACING_GATE_VERTICAL_EPSILON = 0.02f;

    // Drop-in fish: seconds to ramp from 0 to full speed after being placed in the tank
    public const float DROP_IN_RAMP_DURATION = 1.5f;
}
