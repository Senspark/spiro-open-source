using UnityEngine;

public static class FishConfig
{
    public static readonly float FISH_FEED_TIME = 3f;
    public static readonly float LOVE_TIME = 2f;
    public static readonly float COUNT_DOWN = 1f;

    public static readonly Vector2 FISH_SIZE = new(0.35f, 0.25f);

    public static readonly float BOUNDARY_MARGIN = 1f;
    public static readonly float MIN_SEPARATION_DISTANCE = 0.05f;

    public static readonly float TARGET_ARRIVAL_DISTANCE = 0.5f;
    public static readonly float HOME_ARRIVAL_DISTANCE = 1f;
    public static readonly float ARRIVAL_RADIUS = 4.5f;
    public static readonly float BREAK_MULTIPLIER = 0.8f;

    public static readonly int URGENT_SEEK_DURATION = 45;

    public static readonly float HOME_STAY_DURATION = 16f;
    public static readonly float CIRCLE_RADIUS = 1.5f;
    public static readonly float CIRCLE_SPEED = 1f;

    // Relax-state sin-path parameters
    public static readonly float SIN_SPEED = 0.8f;
    public static readonly float SIN_AMPLITUDE = 0.5f;
    public static readonly float SIN_FREQUENCY = 0.7f;
    public static readonly float ROTATION_SMOOTH_SPEED = 3f;
    public static readonly float TARGET_SPEED_MULTIPLIER = 0.3f;
    public static readonly float RELAX_MARGIN = -1.5f;


}
