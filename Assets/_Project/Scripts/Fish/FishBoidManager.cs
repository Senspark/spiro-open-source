using System;
using System.Collections.Generic;
using UnityEngine;
using DG.Tweening;
using Spiro.Shared;
using Spiro.Shop;
using Utilities;
using Random = UnityEngine.Random;

/// <summary>
/// Manages all fish instances in the scene.
/// Spawns fish prefabs, creates FishPathController for each fish group,
/// handles path updates, random target generation, band rerolling,
/// and applies midground repulsion from pedestal/landscape positions.
/// </summary>
public class FishBoidManager : MonoBehaviour
{
    /// <summary>
    /// Single persistent instance, created once by LoadingSceneManager and kept alive
    /// for the whole session (DontDestroyOnLoad). Shared by DecorScene, MeditateScene,
    /// and RandomFishTankScene instead of each embedding its own copy.
    /// </summary>
    public static FishBoidManager Instance { get; private set; }

    /// <summary>True only while a gameplay scene has called EnterScene() and hasn't yet
    /// called LeaveScene(). Gates Update() so ticking/click-to-retarget doesn't run on
    /// non-gameplay screens (Home, Shop, etc).</summary>
    private bool _active;

    /// <summary>Whether the feeding-only gestures — swipe → BoostFishSwimmingToward, double-tap →
    /// SpawnBubble, hold → StartGrowingBubble, and tap-a-fish → "hello" — are allowed in the current
    /// scene. Only FeedingScene passes <c>true</c> to EnterScene; every other gameplay scene
    /// (Meditate/Decor/RandomFishTank) leaves it false, so those four gestures are feeding-only.
    /// Tap-to-retarget is NOT gated by this — it is the one gesture that works in every scene.
    /// Reset on LeaveScene.</summary>
    private bool _feedingGesturesEnabled;

    // Screen gesture recognizer, polled from Update (so it inherits the _active gate — only runs
    // during gameplay). Wired actions: Swipe → directional speed boost (BoostFishSwimmingToward),
    // Tap → retarget (HandleTapRetarget), DoubleTap → spawn a bubble to pop (SpawnBubble), Hold →
    // inflate a growing bubble that bursts at max size or on fish contact, and freezes on release
    // (StartGrowingBubble); multiple hold bubbles coexist. See docs/fish_gestures.md.
    private readonly ScreenGestureDetector _gestures = new();

    private List<FishBoidSetting2> boidLayerSettings = new();

    /// <summary>
    /// The visible / safe area used for spawning fish, clamping touch targets,
    /// and generating random movement targets.
    /// Derived from CameraBounds (camera orthographic size × aspect).
    /// </summary>
    private Rect SafeBounds => new Rect(
        -CameraBounds.HalfWidth,
        -CameraBounds.HalfHeight,
        CameraBounds.Width,
        CameraBounds.Height
    );

    /// <summary>
    /// The expanded physics boundary passed to each boid controller.
    /// Fish can roam freely outside SafeBounds but are pushed back / clamped
    /// when they reach this outer limit (1.4x SafeBounds on every side).
    /// </summary>
    private Rect MovementBounds
    {
        get
        {
            float expandedW = CameraBounds.Width * 1.6f;
            float expandedH = CameraBounds.Height * 1.4f;
            return new Rect(
                -expandedW / 2f,
                -expandedH / 2f,
                expandedW,
                expandedH
            );
        }
    }

    private float spawnRadiusMultiplier = 0.5f;

    [SerializeField] private bool toggleDebugger;

    [SerializeField, Tooltip("Enable random target system for natural movement")]
    private bool enableRandomTarget = true;

    [SerializeField, Tooltip("Minimum time between random target updates (seconds)")]
    private float randomTargetMinInterval = 3.0f;

    [SerializeField, Tooltip("Maximum time between random target updates (seconds)")]
    private float randomTargetMaxInterval = 8.0f;

    [SerializeField, Tooltip("Margin from world boundaries for random targets (pixels)")]
    private float randomTargetMargin = 1f;

    // --- Fish band distribution (BG / MG / FG) ---
    // Probabilities used by FishBandController at spawn and on periodic re-roll.
    // Should sum to 1.0; FishBandController normalizes by their total if not.

    [field: SerializeField, Tooltip("Probability a new fish gets the Background band.")]
    public float BgProbability { get; set; } = 0.25f;

    [field: SerializeField, Tooltip("Probability a new fish gets the Midground band.")]
    public float MgProbability { get; set; } = 0.40f;

    [field: SerializeField, Tooltip("Probability a new fish gets the Foreground band.")]
    public float FgProbability { get; set; } = 0.35f;

    // --- Midground repulsion tuning ---
    // Applied only to fish whose current zIndex sits in the midground band, so
    // they curve away from each pedestal's top-center and never cross a
    // creature's anchor region.

    [field: SerializeField, Tooltip("Max distance (px) at which pedestal top affects a midground fish.")]
    public float RepulsionRadius { get; set; } = 2.2f;

    [field: SerializeField, Tooltip("Gaussian width of the falloff. Smaller = sharper.")]
    public float RepulsionSigma { get; set; } = 1f;

    [field: SerializeField, Tooltip("Peak speed of the repulsion nudge at the pedestal top.")]
    public float RepulsionStrength { get; set; } = 2.2f;

    [SerializeField, Tooltip("Y offset (Unity world units) added to every creature-base repulsion anchor. Positive = shift up, negative = shift down.")]
    private float repulsionOffsetY;

    [SerializeField, Tooltip("Show visual indicators for random targets (for testing)")]
    private bool showTargetIndicators = true;

    // For testing target indicators
    private float targetIndicatorSize = 0.3f;
    private float targetIndicatorDuration = 2.0f;

    // --- Swipe speed-boost tuning ---
    // A swipe speeds up every fish group currently swimming toward the swipe direction.

    [Header("Swipe speed boost")]
    [SerializeField, Tooltip("Speed multiplier applied to a matching fish group (2.5 = +150%).")]
    private float swipeBoostMultiplier = 2.5f;

    [SerializeField, Tooltip("How long the swipe speed boost lasts (seconds).")]
    private float swipeBoostDuration = 4f;

    [SerializeField, Range(0f, 180f),
     Tooltip("Max angle (degrees) between a group's heading and the swipe direction for the group " +
             "to count as swimming 'toward' the swipe and receive the boost.")]
    private float swipeAlignAngle = 20f;

    // --- Double-tap bubble tuning ---
    // A double-tap spawns a bubble; groups already heading toward it swim over to pop it.

    [Header("Double-tap bubble")]
    [SerializeField, Tooltip("How close (world units) a fish must get to the bubble to pop it.")]
    private float bubbleRadius = 0.6f;

    [SerializeField, Tooltip("Extra pop reach (world units) added on top of the radius for big-fish " +
        "layers. Pop tests use the fish centre, so a large fish's body/fins overlap the bubble while " +
        "its centre is still outside the radius — this closes that gap. Applies to both bubble kinds.")]
    private float bigFishPopRadiusBonus = 0.5f;


    [SerializeField, Tooltip("Speed multiplier for a group swimming to pop a bubble.")]
    private float bubbleSeekBoost = 2.5f;

    [SerializeField, Tooltip("Scales the pop burst to match the bubble on screen. The effect prefab's " +
        "authored size usually differs from the bubble's, so lower/raise this until a double-tap burst " +
        "covers the bubble. Hold-bubble bursts multiply this by the bubble's growth.")]
    private float bubbleEffectScale = 1f;

    [SerializeField, Tooltip("Vertical bob amplitude (world units) so a resting bubble gently floats " +
        "instead of sitting frozen. Visual only — the pop/seek anchor stays put.")]
    private float bubbleBobAmplitude = 0.12f;

    [SerializeField, Tooltip("Vertical bob speed, in cycles per second.")]
    private float bubbleBobFrequency = 0.6f;

    [SerializeField, Tooltip("Horizontal sway amplitude (world units) for the floating drift.")]
    private float bubbleSwayAmplitude = 0.06f;

    [SerializeField, Tooltip("Horizontal sway speed, in cycles per second.")]
    private float bubbleSwayFrequency = 0.35f;

    [SerializeField, Tooltip("How long (seconds) a resting bubble lives before it bursts on its own, " +
        "playing the same pop effect as a fish pop. Counted from spawn for a double-tap bubble and " +
        "from the moment the finger is lifted for a hold bubble. 0 or less = never expires.")]
    private float bubbleLifetimeSeconds = 5f;

    // --- Hold growing-bubble tuning ---
    // Holding on a point inflates a single bubble that grows over time; it bursts when it reaches
    // max size, when its expanding edge touches a fish, or when the finger is lifted.

    // These are multiples of the bubble prefab's own authored scale (its "1x" size), not absolute
    // local scale — so the prefab's designed size is respected and stays correct if it's re-scaled.

    [Header("Hold growing bubble")]
    [SerializeField, Tooltip("Start size as a multiple of the prefab's authored scale (1 = prefab size).")]
    private float holdBubbleStartScale = 1f;

    [SerializeField, Tooltip("Max size as a multiple of the prefab's authored scale; the bubble bursts once it grows this big.")]
    private float holdBubbleMaxScale = 8f;

    [SerializeField, Tooltip("Inflation speed while held, in prefab-size multiples per second.")]
    private float holdBubbleGrowthRate = 3f;

    [SerializeField, Tooltip("Visible bubble radius as a fraction of the sprite's full height. The " +
        "bubble art is centred in a mostly-transparent image, so the drawn circle is smaller than the " +
        "sprite quad — e.g. 0.25 means the visible radius is a quarter of the image height. Used for " +
        "the fish-touch pop test so fish pop the bubble at its real edge, not the transparent padding.")]
    private float holdBubbleSpriteRadiusFraction = 0.15f;

    // Haptic "tick" step: every time the inflating bubble grows this much (in prefab-size multiples)
    // a Vibrate() pulse fires — the same discrete per-step feedback the hour/minute ScrollPicker in
    // PopupChooseMode gives on each scroll step (see ScrollPicker.onScroll → VibrationHelper.Vibrate).
    private const float HoldBubbleVibrateScaleStep = 1f;

    // Duration (ms) + amplitude used for every hold-bubble haptic pulse (the spawn pulse and each
    // growth-step tick), via VibrationHelper.VibrateDetail — uniform across the gesture so it feels
    // like the minute ScrollPicker's even per-step rung. Defaults ≈ the old Medium (60 ms, amp 160).
    // Runtime-tunable only so the "Bubble Vibrate" cheat can sweep candidate values on-device; once a
    // pair feels right, hardcode these two defaults for the release build (session-only, not
    // persisted — see CheatManagerApp). amp is on Android's 1–255 VibrationEffect scale.
    public static int HoldBubbleVibrateMillis = 60;
    public static int HoldBubbleVibrateAmp    = 120;

    // Formula that maps a single cheat index → (millis, amp), so a tester can step through candidate
    // intensities with one number instead of typing two. Both ramp up together with the index. Tune
    // these constants while searching; the cheat echoes the resulting millis/amp so the winning pair
    // can be read off and hardcoded into the two fields above.
    private const int HoldBubbleVibrateMsBase  = 20;   // index 0 duration (ms)
    private const int HoldBubbleVibrateMsStep  = 10;   // + per index
    private const int HoldBubbleVibrateMsMax   = 200;  // duration ceiling
    private const int HoldBubbleVibrateAmpBase = 40;   // index 0 amplitude
    private const int HoldBubbleVibrateAmpStep = 20;   // + per index

    // Applies the index formula to the live hold-bubble haptic values and returns the resulting
    // (millis, amp) for the cheat to display. index is clamped at 0; amp is clamped to 1–255.
    public static (int millis, int amp) SetHoldBubbleVibrateFromIndex(int index)
    {
        index = Mathf.Max(0, index);
        int ms  = Mathf.Min(HoldBubbleVibrateMsBase + index * HoldBubbleVibrateMsStep, HoldBubbleVibrateMsMax);
        int amp = Mathf.Clamp(HoldBubbleVibrateAmpBase + index * HoldBubbleVibrateAmpStep, 1, 255);
        HoldBubbleVibrateMillis = ms;
        HoldBubbleVibrateAmp    = amp;
        return (ms, amp);
    }

    // --- Tap fish (say hello) tuning ---
    // Tapping directly on a fish stops that fish in place for a moment (no eating animation).

    [Header("Tap fish (say hello)")]
    [SerializeField, Tooltip("Max distance (world units) from a fish centre for a tap to count as hitting it.")]
    private float fishTapHitRadius = 0.6f;

    [SerializeField, Tooltip("How long a tapped fish stays stopped, in seconds.")]
    private float fishHelloHoldSeconds = 3f;
    
    // Time.time of the last "move to home" trigger (tap on a pedestal). A screen tap that resolves
    // within HOME_TAP_GUARD_SEC of this is treated as part of that same interaction and is NOT used
    // to retarget fish. A timestamp (not a per-frame flag) because the gesture Tap resolves a moment
    // after the press that fired the home trigger.
    private float _homeTriggeredTime = -999f;
    private const float HOME_TAP_GUARD_SEC = 0.7f;

    private class LayerControllerInfo
    {
        public FishBoidSetting2 settings;
        public IFishBoidController controller;

        // Time.time at which this layer's swipe speed boost expires (0 = no active boost).
        public float speedBoostUntil;

        // Swipe direction that armed the active boost (normalized). The boost is cancelled early
        // if the group turns away from this direction — see the tick in Update().
        public Vector2 speedBoostDir;

        // GameObject of the bubble this layer is currently swimming over to pop (null = none). Works
        // for both bubble kinds (double-tap and a released hold bubble). Cleared when that bubble is
        // popped/expired; keeps the seek speed boost alive until then.
        public GameObject seekBubble;
    }

    // A single bubble spawned by a double-tap. Visual is just the instantiated prefab; popping
    // destroys it and plays the bubble-pop burst (see SpawnBubbleEffect / PopBubble).
    private class ScreenBubble
    {
        public GameObject go;
        public Vector2 pos;        // logical anchor: seek target + pop-test point (does not bob)
        public float bobSeed;      // per-bubble phase offset so bubbles don't float in lockstep
        public float spawnTime;    // Time.time at creation — start of the bubbleLifetimeSeconds countdown
    }

    private readonly List<ScreenBubble> bubbles = new();

    // A bubble inflated by a hold gesture. Unlike a double-tap bubble, fish do not swim over to it —
    // it grows in place, caps at max scale, freezes on release, and bursts when a fish touches it.
    // Many can coexist; because the screen is single-touch, only one inflates at a time (the rest
    // are frozen), tracked by activeGrowingBubble.
    private class GrowingBubble
    {
        public GameObject go;
        public SpriteRenderer sr; // read the live world radius as the bubble scales
        public Vector2 pos;
        public float baseScale;   // prefab's authored uniform scale — the "1x" reference
        public float scale;       // current growth multiple of baseScale
        public bool growing;      // true while the finger is down; false once released (frozen)
        public float bobSeed;     // per-bubble float phase, applied only once frozen
        public float nextVibrateScale; // next scale threshold at which to fire a haptic tick while growing
        public float restStartTime; // Time.time the finger was lifted — start of the bubbleLifetimeSeconds
                                    // countdown (a bubble still under the finger never expires)
    }

    private readonly List<GrowingBubble> growingBubbles = new();
    private GrowingBubble activeGrowingBubble; // the one inflating under the finger now (null = none)

    // Pop bursts currently on screen. They are spawned unparented (world-space root objects) and
    // normally clean themselves up via the timed Destroy in SpawnBubbleEffect — but that timer keeps
    // running across a scene switch, and ScenePrefabNavigator only deactivates the scene *prefabs*,
    // so a burst spawned right before Back would keep playing on top of HomeScene. Tracking them here
    // lets ClearBubbles kill any still-playing burst on LeaveScene, like it already does for bubbles.
    private readonly List<GameObject> bubbleEffects = new();

    // Bubble prefab, loaded from Resources on first use and cached. This manager is created at
    // runtime via AddComponent (LoadingSceneManager), so there is no Inspector to assign a prefab
    // reference — it must be loaded from Resources like the fish settings.
    private GameObject _bubblePrefab;
    private GameObject BubblePrefab =>
        _bubblePrefab ? _bubblePrefab : (_bubblePrefab = ResourcesLoader.Load<GameObject>(ResourcesPath.Fish.BubblePrefab));

    // Spine burst played when a fish pops a bubble, loaded lazily like the bubble prefab.
    private GameObject _bubbleEffectPrefab;
    private GameObject BubbleEffectPrefab =>
        _bubbleEffectPrefab ? _bubbleEffectPrefab : (_bubbleEffectPrefab = ResourcesLoader.Load<GameObject>(ResourcesPath.Fish.BubbleEffectPrefab));

    // Fallback lifetime (s) for a spawned burst when its Spine animation duration can't be read.
    private const float BubbleEffectFallbackLifetime = 2f;

    // Radians in one full cycle — converts a cycles-per-second frequency into a sine argument.
    private const float TwoPi = Mathf.PI * 2f;

    // Alignment half-angle (swipeAlignAngle) expressed as a dot-product threshold.
    private float SwipeAlignMinDot => Mathf.Cos(swipeAlignAngle * Mathf.Deg2Rad);

    private readonly List<LayerControllerInfo> layerControllers = new();

    private readonly List<IFishBoidController> foregroundControllers = new();

    // Random target system variables
    private float randomTargetTimer;
    private float nextRandomTargetTime;

    // Feeding system variables.
    // Scene-wide no-repeat feeding cycle: every fish across every layer/group must be fed
    // once before any fish repeats. Tracked by view identity (not index) since indices
    // shift when fish are added/removed. Cleared whenever the cycle exhausts itself and
    // whenever the scene is (re)entered/left.
    private readonly HashSet<IFishView> fedFishThisCycle = new();

    // Last per-frame repulsion deflect per midground fish. Populated each frame
    // by ApplyMidgroundRepulsion, consumed by debug overlay to draw the actual
    // force vector applied.
    private readonly Dictionary<IFishView, Vector2> lastRepulsionByFish = new();

    // --- Per-fish debug-arrow overlay (toggleable) ---
    private bool debugArrowsEnabled;
    private float debugLogAccumulator;
    private bool _homeTriggeredThisFrame;

    // Cycled through (wrapping) on each tap while the intro tutorial is active, so repeated taps show
    // a rotating set of "just watch" prompts instead of the same message every time.
    private static readonly string[] JustWatchMessages =
    {
        "nothing_to_do_just_watch",
        "nothing_to_do_next_few_minutes",
        "watch_fish_listen_breathe",
    };
    private int _justWatchMessageIndex;

    // A tap this close to the end of the meditation session no longer gets a "just watch" prompt —
    // see TryShowJustWatchPrompt. Sized off ScreenGestureDetector's DoubleTapWindow (0.3s), the delay
    // between the finger lifting and the tap resolving, with room to spare.
    private static readonly float JUST_WATCH_MIN_REMAINING_SECONDS = 1f;

    private static readonly float DEBUG_ARROW_VELOCITY_SCALE = 0.4f;
    private static readonly float DEBUG_ARROW_REPULSION_SCALE = 100f;
    private static readonly float DEBUG_LOG_INTERVAL_SEC = 1.0f;

    // Sticky per-band visibility (debug). New fish spawned or re-rolled into a
    // hidden band inherit opacity 0 via the getter passed to FishBandController.
    private readonly Dictionary<int, bool> bandVisibility = new()
    {
        { ZIndexConfig.BAND_BG, true },
        { ZIndexConfig.BAND_MG, true },
        { ZIndexConfig.BAND_FG, true },
    };

    private Func<int, bool> IsBandVisible => band =>
        !bandVisibility.ContainsKey(band) || bandVisibility[band];
    
    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    /// <summary>
    /// Called by a gameplay scene manager's OnEnable when it becomes active.
    /// Clears any leftover fish from a previous scene, re-subscribes events, and
    /// respawns this scene's layers. Replaces the old per-instance InitOnEnable().
    /// </summary>
    public void EnterScene(bool allowFeedingGestures = false)
    {
        _feedingGesturesEnabled = allowFeedingGestures;
        RemoveOldFishes();
        fedFishThisCycle.Clear();

        EventManager.Instance.On<float>(EventKey.FeedFish, FeedRandomFish);
        EventManager.Instance.On<float>(EventKey.FeedAllFish, FeedAllFish);
        // Debug toggles driven by AquariumDebugController via public methods
        EventManager.Instance.On<Vector2>(EventKey.MoveToHome, SetHome);

        Init();
        _active = true;
    }

    /// <summary>
    /// Called by a gameplay scene manager's OnDisable when it deactivates.
    /// Unsubscribes events and clears fish, then goes idle until the next EnterScene().
    /// Replaces the old Unity OnDisable() auto-wipe (this object is never disabled now).
    /// </summary>
    public void LeaveScene()
    {
        _active = false;
        _feedingGesturesEnabled = false;
        debugArrowsEnabled = false;

        EventManager.Instance.Off<float>(EventKey.FeedFish, FeedRandomFish);
        EventManager.Instance.Off<float>(EventKey.FeedAllFish, FeedAllFish);
        EventManager.Instance.Off<Vector2>(EventKey.MoveToHome, SetHome);

        ClearBubbles();
        RemoveOldFishes();
        fedFishThisCycle.Clear();
    }

    private void OnDestroy()
    {
        foreach (var layerInfo in layerControllers)
        {
            layerInfo.controller = null;
        }
        layerControllers.Clear();
        foregroundControllers.Clear();
    }

    private void OnDrawGizmos()
    {
        var cam = Camera.main;
        if (!cam) return;

        float halfH = cam.orthographicSize;
        float halfW = halfH * cam.aspect;

        // SafeBounds — green
        Gizmos.color = new Color(0f, 1f, 0f, 0.9f);
        DrawGizmoRect(-halfW, -halfH, halfW * 2f, halfH * 2f);

        // MovementBounds — yellow (matches 1.6× expansion in MovementBounds property)
        float mHalfW = halfW * 1.6f;
        float mHalfH = halfH * 1.4f;
        Gizmos.color = new Color(1f, 1f, 0f, 0.9f);
        DrawGizmoRect(-mHalfW, -mHalfH, mHalfW * 2f, mHalfH * 2f);
    }

    private static void DrawGizmoRect(float x, float y, float width, float height)
    {
        var tl = new Vector3(x,         y + height, 0f);
        var tr = new Vector3(x + width, y + height, 0f);
        var br = new Vector3(x + width, y,          0f);
        var bl = new Vector3(x,         y,          0f);
        Gizmos.DrawLine(tl, tr);
        Gizmos.DrawLine(tr, br);
        Gizmos.DrawLine(br, bl);
        Gizmos.DrawLine(bl, tl);
    }

    // --- Debug toggle handlers ---

    public void OnDebugTogglePedestalRepulsion(bool visible)
    {
        SetPedestalRepulsionDebugVisible(visible);
    }

    public void OnDebugToggleFishArrows(bool visible)
    {
        SetDebugArrowsVisible(visible);
    }

    public void OnDebugToggleFishBandVisible(int band, bool visible)
    {
        int? normalizedBand = NormalizeBand(band);
        if (normalizedBand == null) return;
        SetFishBandVisible(normalizedBand.Value, visible);
    }

    public void OnDebugToggleFishBandVisible(string bandName, bool visible)
    {
        int? normalizedBand = NormalizeBand(bandName);
        if (normalizedBand == null) return;
        SetFishBandVisible(normalizedBand.Value, visible);
    }

    /// <summary>Maps loose band identifiers ("bg" | "mg" | "fg" | numeric) to BAND_* constants.</summary>
    private int? NormalizeBand(int raw)
    {
        if (raw == ZIndexConfig.BAND_BG || raw == ZIndexConfig.BAND_MG || raw == ZIndexConfig.BAND_FG)
            return raw;
        return null;
    }

    private int? NormalizeBand(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return null;
        switch (raw.Trim().ToLower())
        {
            case "bg":
            case "background":
                return ZIndexConfig.BAND_BG;
            case "mg":
            case "midground":
                return ZIndexConfig.BAND_MG;
            case "fg":
            case "foreground":
                return ZIndexConfig.BAND_FG;
        }
        LogManager.LogWarning($"FishBoidManager: unknown band identifier {raw}");
        return null;
    }

    /// <summary>
    /// Shows/hides the midground-repulsion debug circle for every live
    /// creature (anchored at its base). Sized by RepulsionRadius.
    /// The actual drawing is handled by AquariumDebugController reading this flag,
    /// or by OnDrawGizmos in editor.
    /// </summary>
    public bool RepulsionDebugVisible { get; private set; }

    public void SetPedestalRepulsionDebugVisible(bool visible)
    {
        RepulsionDebugVisible = visible;
    }

    public void Init()
    {
        FishBandRerollManager.SetCanvasSize(CameraBounds.HalfWidth, CameraBounds.HalfHeight);

        // Initialize random target timer
        ResetRandomTargetTimer();

        boidLayerSettings = MeditationManager.Instance.GetFishSettings();

        for (int index = 0; index < boidLayerSettings.Count; index++)
        {
            var settings = boidLayerSettings[index];
            if (!settings)
            {
                LogManager.LogWarning($"BoidScene: Null settings at index {index}, skipping.");
                continue;
            }

            if (!settings.FishPrefab)
            {
                LogManager.LogWarning($"BoidScene: Layer {index} ({settings.name}) has no fish prefab assigned, skipping.");
                continue;
            }

            string layerPrefix = settings.IsForeground ? $"FG{index}" : $"BG{index}";
            var controller = SpawnBoidLayer(settings, layerPrefix);

            layerControllers.Add(new LayerControllerInfo
            {
                settings = settings,
                controller = controller,
            });

            if (settings.IsForeground && controller != null)
            {
                foregroundControllers.Add(controller);
            }
        }
    }

    private IFishBoidController SpawnBoidLayer(FishBoidSetting2 settings, string layerPrefix)
    {
        // No container node: fish are spawned as DIRECT children of WorldLayer
        // so each fish's per-band zIndex sorts it against pedestals, landscapes,
        // and creatures in one z-space.
        return new FishPathController(
            new List<IFishView>(),
            new List<Vector2>(),
            CreateRenderingParameters(settings),
            CreatePathParameters(settings)
        );
    }

    /// <summary>Probability bundle handed to each new FishBandController.</summary>
    private BandProbabilities CurrentBandProbabilities()
    {
        return new BandProbabilities { bg = BgProbability, mg = MgProbability, fg = FgProbability };
    }

    /// <summary>
    /// Attaches and initializes a per-fish band controller. Each fish picks a
    /// random band at spawn (sets zIndex), and re-rolls on a private timer.
    /// </summary>
    private void AttachBandController(GameObject fishNode, FishBoidSetting2 settings)
    {
        var band = fishNode.GetComponent<FishBandController>();
        if (!band) band = fishNode.AddComponent<FishBandController>();
        band.Init(
            CurrentBandProbabilities(),
            IsBandVisible,
            settings ? settings.AllowMidgroundBand : true,
            settings ? settings.FishWidth / 2f : 35f,
            settings ? settings.FishHeight / 2f : 25f
        );
    }

    private FishPathParameters CreatePathParameters(FishBoidSetting2 settings)
    {
        return new FishPathParameters
        {
            safeBounds        = SafeBounds,
            movementBounds    = MovementBounds,
            maxSpeed          = FishPathConfig.BASE_SPEED,
            groupSpread       = FishPathConfig.BASE_SPREAD,
            separationRadius  = FishPathConfig.BASE_SEPARATION,
            fishHalfWidth     = settings.FishWidth  / 2f,
            fishHalfHeight    = settings.FishHeight / 2f,
            curvatureStrength = FishPathConfig.DEFAULT_CURVATURE,
        };
    }

    private FishRenderingParameters CreateRenderingParameters(FishBoidSetting2 settings)
    {
        return new FishRenderingParameters
        {
            fishName = settings.FishNameValue,
            smoothFactor = settings.FishViewSmoothFactor,
            minRotationSpeed = settings.fishViewMinRotationSpeed,
            rotationSmoothFactor = settings.fishViewRotationSmoothFactor,
            fishWidth = settings.FishWidth,
            fishHeight = settings.FishHeight
        };
    }

    private MovementParameters CreateMovementParameters(FishBoidSetting2 settings)
    {
        return new MovementParameters
        {
            maxSpeed = settings.maxSpeed,
            maxForce = settings.maxForce
        };
    }

    /// <summary>
    /// Advance the whole fish simulation by `frames` fixed-dt steps synchronously.
    /// Called right after spawning so position/rotation/flip lerps and the BEGIN->NORMAL
    /// path init all converge before the first frame renders — the user never sees the
    /// spawn/group/flip settle.
    /// </summary>
    public void WarmUpSimulation(int frames = 40, float dt = 1f / 60f)
    {
        for (int f = 0; f < frames; f++)
        {
            foreach (var layerInfo in layerControllers)
            {
                if (layerInfo.controller != null && layerInfo.settings)
                    layerInfo.controller.UpdateDt(dt * layerInfo.settings.speedMultiplier);
            }
            //ApplyMidgroundRepulsion(dt);
        }
    }

    void Update()
    {
        if (!_active) return;

        var gesture = _gestures.Poll();
        switch (gesture.Type)
        {
            case ScreenGestureType.Swipe:
                // Swipe-to-boost is a premium interaction, and is feeding-only (FeedingScene passes
                // allowFeedingGestures:true to EnterScene; other scenes leave _feedingGesturesEnabled false).
                if (PremiumGesturesUnlocked && _feedingGesturesEnabled)
                {
                    BoostFishSwimmingToward(gesture.SwipeDir);
                }
                break;
            case ScreenGestureType.Tap:
                HandleTap(gesture.WorldPos); // hello (tap-a-fish) is gated inside; retarget stays free
                break;
            case ScreenGestureType.DoubleTap:
                // Double-tap bubble is a premium interaction, and is feeding-only (FeedingScene passes
                // allowFeedingGestures:true to EnterScene; other scenes leave _feedingGesturesEnabled false).
                if (PremiumGesturesUnlocked && _feedingGesturesEnabled) SpawnBubble(gesture.WorldPos);
                break;
            case ScreenGestureType.HoldStart:
                // Hold-to-inflate bubble is a premium interaction, and is feeding-only. Gating only
                // HoldStart is enough: with no bubble started, the HoldTick/HoldRelease branches below
                // are already no-ops.
                if (PremiumGesturesUnlocked && _feedingGesturesEnabled) StartGrowingBubble(gesture.WorldPos);
                break;
            case ScreenGestureType.HoldTick:
                // Finger may drift slightly within the detector's move tolerance — keep the bubble
                // under it so it always inflates around the current touch point.
                if (activeGrowingBubble != null) MoveGrowingBubble(gesture.WorldPos);
                break;
            case ScreenGestureType.HoldRelease:
                FreezeGrowingBubble();
                break;
        }

        float dt = Time.deltaTime;

        // Random target system — disabled since pedestals were added
        // if (enableRandomTarget) UpdateRandomTarget(dt);

        ReconcileBubbleSeekBoosts(); // drop boost from layers no longer committed to their bubble
        UpdateBubbles();
        UpdateGrowingBubbles(dt);

        foreach (var layerInfo in layerControllers)
        {
            if (layerInfo.controller != null && layerInfo.settings)
            {
                // A live speed boost scales this layer's tick, so its fish advance further per
                // real second (movement + fin/tail animation both speed up naturally). Swipe boosts
                // stop when the group turns away; a bubble-seek boost lasts until the bubble is
                // reached or expires.
                float boost = ResolveSpeedBoost(layerInfo);
                layerInfo.controller.UpdateDt(dt * layerInfo.settings.speedMultiplier * boost);
            }
        }

        
        // This feature is for the fish can swim middle the landscape and feature, not implement complete in unity 
        // and now remove the fish boid system, replace with fish path system so this feature not implement
        //ApplyMidgroundRepulsion(dt);
        //FishBandRerollManager.Tick(dt);

        // if (debugArrowsEnabled)
        // {
        //     // Debug arrows drawn by AquariumDebugController.OnRenderObject() using GL.Lines
        //     debugLogAccumulator += dt;
        //     if (debugLogAccumulator >= DEBUG_LOG_INTERVAL_SEC)
        //     {
        //         debugLogAccumulator = 0f;
        //         LogRepulsionDiagnostics();
        //     }
        // }
        
    }

    /// <summary>
    /// Screen tap router: in FeedingScene a tap that lands on a fish makes that one fish stop and say
    /// hello; a tap on open water — and every tap in any other scene — retargets the school as before.
    /// A consumed fish tap never retargets (even if that fish is already mid-hello), so the two
    /// interactions don't fight over the same press.
    /// </summary>
    // Swipe-to-boost, double-tap/hold bubbles, and the tap-a-fish "hello" are premium interactions,
    // unlocked only for users with an active subscription benefit, and are additionally feeding-only
    // (see _feedingGesturesEnabled). Tap-to-retarget stays free and works in every scene.
    private static bool PremiumGesturesUnlocked => SubscriptionService.HasBenefit();

    private void HandleTap(Vector2 worldPos)
    {
        // During the intro tutorial there's nothing to interact with yet, so a tap shouldn't say hello
        // or send the fish chasing a target — just prompt the user to keep watching.
        if (TryShowJustWatchPrompt()) return;

        // "Say hello" (tap a fish) is premium AND feeding-only; for free users — and in every scene
        // other than FeedingScene — the tap falls through to retarget instead.
        if (PremiumGesturesUnlocked && _feedingGesturesEnabled && TryHelloFishAtPoint(worldPos)) return;
        HandleTapRetarget(worldPos);               // tapped open water → steer the school
    }

    /// <summary>
    /// While the intro tutorial is still running (Meditate scene only — not Decor, which also sets
    /// GamePlayIsMeditate — and the user's TutorialMainState isn't Done), a tap has nothing to act on
    /// yet: instead of retargeting the school it shows a rotating "just watch" prompt (cycled through
    /// <see cref="JustWatchMessages"/>) and consumes the tap. Returns true when it handled the tap —
    /// including the tail-of-session case below, where it consumes the tap without showing anything.
    /// </summary>
    private bool TryShowJustWatchPrompt()
    {
        var nav = GameNavigationService.Instance;
        bool isMeditateNotDecor = nav != null && nav.GamePlayIsMeditate && !nav.GamePlayIsDecor;
        if (!isMeditateNotDecor) return false;

        if (UserService.Instance == null || UserService.Instance.TutorialMainState == TutorialMainState.Done)
            return false;
        
        // A tap resolves ~DoubleTapWindow (0.3s) after the finger lifts, so one made in the last
        // moments of the session would raise its prompt *after* the session-end handoff — landing on
        // top of the reward/streak popup, past the HidePopupFull emits meant to clear it. Still
        // consume the tap (there is nothing to interact with either way), just show nothing.
        var meditate = MeditateController.Current;
        if (meditate != null && meditate.IsEndingWithin(JUST_WATCH_MIN_REMAINING_SECONDS)) return true;

        if (FtueV4StepAnalytics.TryTrackMeditationSessionInteraction(FtueV3Interaction.MeditateJustWatch))
        {
            // ftue_v4 pure-meditation session (step_index 7) — logged by the call above.
        }
        else if (nav.GamePlayIsTutorialV2)
        {
            // ftue_v3 premium session. The Module BCD session is step_index 8 (ToFinishMeditate); the
            // earlier Module A first-premium session is step_index 1 (ToPremiumMediate). CurrentModule
            // separates them — completing Module A bumps it to ModuleA_FirstPremium.
            var step = NewTutorialManager.CurrentModule >= NewTutorialModule.ModuleA_FirstPremium
                ? FtueV3SubState.ToFinishMeditate
                : FtueV3SubState.ToPremiumMediate;
            FtueV3StepAnalytics.TrackInteraction(step, FtueV3Interaction.MeditateJustWatch);
        }
        else
        {
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.TutorialLegacyStep, new Dictionary<string, object>
            {
                { "ftue_version", AppConfig.FtueVersion },
                { "step_index",  (int)UserService.Instance.TutorialSubState },
                { "step_name",   "MeditateJustWatch" },
            });
        }

        EventManager.Instance.Emit(EventKey.ShowPopupFull, JustWatchMessages[_justWatchMessageIndex]);
        _justWatchMessageIndex = (_justWatchMessageIndex + 1) % JustWatchMessages.Length;
        return true;
    }

    /// <summary>
    /// If <paramref name="worldPos"/> lands within <see cref="fishTapHitRadius"/> of a fish, hold that
    /// (nearest) fish in place for <see cref="fishHelloHoldSeconds"/> seconds without the eating
    /// animation (<c>HoldFishAt</c>) and returns true so the tap is consumed. A fish already held/fed
    /// still consumes the tap but isn't re-held. Returns false when the tap missed every fish.
    /// </summary>
    private bool TryHelloFishAtPoint(Vector2 worldPos)
    {
        IFishBoidController hitController = null;
        int hitIndex = -1;
        int bestOrder = int.MinValue;
        float bestSqr = float.MaxValue;

        foreach (var layerInfo in layerControllers)
        {
            var controller = layerInfo.controller;
            var positions = controller?.GetInternalPositions();
            if (positions == null) continue;
            var views = controller.GetAllFishViews();

            for (int f = 0; f < positions.Count; f++)
            {
                // Scale the hitbox by the fish's current on-screen size so a fed (enlarged) fish stays
                // tappable out to its visible edge. fishTapHitRadius is tuned for the base size, while
                // the feeding size buff multiplies the fish node's localScale (GetTapHitScale).
                float scale = (views != null && f < views.Count) ? views[f].GetTapHitScale() : 1f;
                float radius = fishTapHitRadius * scale;
                float sqr = (positions[f] - worldPos).sqrMagnitude;
                if (sqr > radius * radius) continue; // tap outside this fish's hitbox

                // When a tap lands on two overlapping fish, prefer the one drawn on top (highest
                // sortingOrder); break exact ties by nearest centre so the pick is still deterministic.
                int order = (views != null && f < views.Count) ? views[f].GetSortingOrder() : 0;
                if (order > bestOrder || (order == bestOrder && sqr < bestSqr))
                {
                    bestOrder = order;
                    bestSqr = sqr;
                    hitController = controller;
                    hitIndex = f;
                }
            }
        }

        if (hitController == null) return false; // missed every fish → let the school retarget

        if (hitController.CanFishBeFed(hitIndex)) // skip if that fish is already held/feeding
        {
            VibrationHelper.Vibrate();
            // Silent hold freezes the fish (no eating animation); the "Hello" icon is a separate,
            // self-timed real-time animation fired once right here — decoupled from the feeding
            // overlay's speed-scaled clock so it can't desync or re-trigger.
            hitController.HoldFishAt(hitIndex, fishHelloHoldSeconds);
            hitController.GetAllFishViews()[hitIndex].GetFishFeeding()?.SayHello(fishHelloHoldSeconds);
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.TapFishHello, new Dictionary<string, object> { { "hold_seconds", fishHelloHoldSeconds } });
        }
        return true; // a fish was tapped — consume the tap, never retarget
    }

    /// <summary>
    /// Screen tap → steer every eligible fish group toward the tapped point. Driven by the resolved
    /// gesture <see cref="ScreenGestureType.Tap"/> (not raw <c>GetMouseButtonDown</c>) so a swipe —
    /// which shares the same initial press — no longer retargets fish by mistake. Only groups that
    /// already face the target respond; those that would need to flip are silently ignored inside
    /// <c>TargetPathState.Enter()</c>. Presses that start over UI are already filtered by the
    /// detector, so no extra UI check is needed here.
    /// </summary>
    private void HandleTapRetarget(Vector2 worldPos)
    {
        bool isRandomMode = GameNavigationService.Instance != null &&
                            GameNavigationService.Instance.GamePlayIsRandom;
        if (isRandomMode) return;

        // A tap that lands right after a "move to home" trigger (tapping a pedestal) is part of that
        // same interaction — don't also retarget on it.
        if (Time.time - _homeTriggeredTime < HOME_TAP_GUARD_SEC) return;

        VibrationHelper.Vibrate();
        SetTargetForAllFish(worldPos, true);
        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.TapMoveTarget);
    }

    /// <summary>
    /// Returns the speed multiplier to apply to <paramref name="layerInfo"/> this frame.
    /// A boost stays live only while its window is open <b>and</b> the group is still swimming
    /// toward the swipe direction that armed it. The moment the group turns away (heading angle
    /// exceeds <see cref="swipeAlignAngle"/>), the boost is cleared and speed snaps back to 1x.
    /// </summary>
    private float ResolveSwipeBoost(LayerControllerInfo layerInfo)
    {
        if (Time.time >= layerInfo.speedBoostUntil) return 1f; // no active boost / window closed

        var heading = AverageHeading(layerInfo.controller);
        // While momentarily stationary (near-zero heading) keep the boost rather than false-cancel.
        if (heading.sqrMagnitude >= 0.0001f &&
            Vector2.Dot(heading.normalized, layerInfo.speedBoostDir) < SwipeAlignMinDot)
        {
            layerInfo.speedBoostUntil = 0f; // turned away → reset speed to original
            return 1f;
        }

        return swipeBoostMultiplier;
    }

    /// <summary>
    /// Swipe action: every fish group (layer) currently swimming roughly toward
    /// <paramref name="swipeDir"/> gets a temporary speed boost. Fish swim as per-layer groups
    /// sharing one heading, so alignment is judged per layer from the group's average heading:
    /// if the angle between it and the swipe is within <see cref="swipeAlignAngle"/> degrees the
    /// layer's boost timer is (re)armed for <see cref="swipeBoostDuration"/> seconds. A later
    /// qualifying swipe simply refreshes the window rather than stacking the multiplier.
    /// </summary>
    private void BoostFishSwimmingToward(Vector2 swipeDir)
    {
        if (swipeDir.sqrMagnitude < 0.0001f) return;
        swipeDir = swipeDir.normalized;

        // Convert the configured alignment half-angle to a dot-product threshold once.
        float minDot = SwipeAlignMinDot;
        float boostUntil = Time.time + swipeBoostDuration;

        int boostedLayers = 0;
        foreach (var layerInfo in layerControllers)
        {
            if (layerInfo.controller == null) continue;

            var heading = AverageHeading(layerInfo.controller);
            if (heading.sqrMagnitude < 0.0001f) continue; // group effectively stationary

            float dot = Vector2.Dot(heading.normalized, swipeDir);
            if (dot >= minDot)
            {
                layerInfo.speedBoostUntil = boostUntil;
                layerInfo.speedBoostDir = swipeDir; // remember it so we can cancel on direction change
                boostedLayers++;

            }
        }

        if (boostedLayers > 0)
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.SwipeBoostFish, new Dictionary<string, object> { { "layers", boostedLayers } });
    }

    /// <summary>Mean of a layer's internal per-fish velocities — its overall swim heading.</summary>
    private static Vector2 AverageHeading(IFishBoidController controller)
    {
        var velocities = controller.GetInternalVelocities();
        if (velocities == null || velocities.Count == 0) return Vector2.zero;

        var sum = Vector2.zero;
        foreach (var v in velocities) sum += v;
        return sum / velocities.Count;
    }

    /// <summary>
    /// Per-frame speed multiplier for a layer: the stronger of the swipe boost and, while the layer
    /// is swimming over to pop a bubble, the bubble-seek boost.
    /// </summary>
    private float ResolveSpeedBoost(LayerControllerInfo layerInfo)
    {
        float boost = ResolveSwipeBoost(layerInfo);
        if (layerInfo.seekBubble != null)
            boost = Mathf.Max(boost, bubbleSeekBoost);
        return boost;
    }

    /// <summary>
    /// Double-tap action: spawn a bubble at <paramref name="worldPos"/>. The bubble is offered to
    /// every layer as a target exactly like a tap-to-retarget (<see cref="SeekBubble"/>): each group's
    /// facing gate decides whether to commit, and only groups that actually turn to swim over are
    /// marked as seeking — so only they get the <see cref="ResolveSpeedBoost"/> speed-up and can pop it.
    /// </summary>
    private void SpawnBubble(Vector2 worldPos)
    {
        var prefab = BubblePrefab;
        if (!prefab)
        {
            return;
        }

        var go = Instantiate(prefab, worldPos, Quaternion.identity);
        var bubble = new ScreenBubble
        {
            go = go,
            pos = worldPos,
            bobSeed = Random.value, // desync each bubble's float phase
            spawnTime = Time.time
        };
        bubbles.Add(bubble);

        // Haptic feedback when a double-tap bubble is spawned.
        VibrationHelper.Vibrate();

        int seekingLayers = SeekBubble(worldPos, go);
    }

    /// <summary>
    /// Point every eligible fish group at <paramref name="pos"/> exactly like a tap-to-retarget:
    /// <c>SetTarget</c> broadcasts the bubble as a target and each layer's own facing gate
    /// (<c>TargetPathState.Enter</c> → <c>GroupFacesDirection</c>) decides whether to commit — a group
    /// that would have to flip to face the bubble simply ignores it. Only a group that actually entered
    /// TARGET (i.e. is now swimming over to pop the bubble) is marked as seeking
    /// <paramref name="bubbleGo"/>, so <see cref="ResolveSpeedBoost"/> speeds up **only** the groups
    /// that can reach and pop it — not groups facing away. Re-run every frame by
    /// <see cref="UpdateBubbles"/>/<see cref="UpdateGrowingBubbles"/> so a group that only later turns
    /// to face the bubble still gets picked up. Groups already seeking a bubble, or already committed
    /// to another target (e.g. a user tap), are left alone. Returns how many layers began seeking.
    /// </summary>
    private int SeekBubble(Vector2 pos, GameObject bubbleGo)
    {
        int seekingLayers = 0;
        foreach (var layerInfo in layerControllers)
        {
            if (layerInfo.controller == null) continue;
            if (layerInfo.seekBubble != null) continue;          // already chasing a bubble
            if (layerInfo.controller.IsInTargetState()) continue; // busy with another target (e.g. tap)

            // Offer the bubble as a target; the layer's facing gate accepts only if it can swim there
            // without a flip. If it commits (now in TARGET), it's genuinely heading to pop the bubble.
            layerInfo.controller.SetTarget(pos, true);
            if (layerInfo.controller.IsInTargetState())
            {
                layerInfo.seekBubble = bubbleGo;
                seekingLayers++;
            }
        }
        return seekingLayers;
    }

    /// <summary>
    /// A layer keeps its bubble-seek boost only while it is actually in TARGET swimming to the bubble.
    /// The instant it leaves TARGET (arrived, or a mode change bounced it back to NORMAL) without the
    /// bubble having been popped, drop the boost so it stops speeding and becomes eligible to re-seek
    /// next frame. This keeps "boosted" in lockstep with "actually swimming over to pop the bubble".
    /// </summary>
    private void ReconcileBubbleSeekBoosts()
    {
        foreach (var layerInfo in layerControllers)
        {
            if (layerInfo.seekBubble == null) continue;
            if (layerInfo.controller == null || !layerInfo.controller.IsInTargetState())
                layerInfo.seekBubble = null;
        }
    }

    /// <summary>
    /// Each frame: pop bubbles a fish has reached, and burst any that outlived
    /// <see cref="bubbleLifetimeSeconds"/> — an untouched bubble bursts on its own with the same pop
    /// effect instead of floating forever (it is also cleared when the scene is left, see
    /// <see cref="ClearBubbles"/>).
    /// Popping clears the seek link so chasing groups drop their boost. While a bubble is still alive,
    /// re-run <see cref="SeekBubble"/> so any group that has since turned to face it starts swimming
    /// over — seeking is not just decided once at spawn.
    /// </summary>
    private void UpdateBubbles()
    {
        for (int i = bubbles.Count - 1; i >= 0; i--)
        {
            var bubble = bubbles[i];
            if (IsBubbleExpired(bubble.spawnTime) || AnyFishWithin(bubble.pos, bubbleRadius))
            {
                PopBubble(bubble);
                bubbles.RemoveAt(i);
                continue;
            }
            SeekBubble(bubble.pos, bubble.go); // pick up groups that only now turned toward it
            ApplyBubbleFloat(bubble);
        }
    }

    /// <summary>
    /// True once <see cref="bubbleLifetimeSeconds"/> has passed since <paramref name="startTime"/>, so
    /// the bubble should burst on its own. The clock starts when the bubble begins resting: at spawn
    /// for a double-tap bubble, at release for a hold bubble. A non-positive lifetime disables the
    /// timer and the bubble lives until a fish pops it.
    /// </summary>
    private bool IsBubbleExpired(float startTime)
    {
        return bubbleLifetimeSeconds > 0f && Time.time - startTime >= bubbleLifetimeSeconds;
    }

    /// <summary>
    /// The floating offset for a resting bubble: a slow sine bob (vertical) + sway (horizontal),
    /// phased by <paramref name="bobSeed"/> so bubbles don't drift in lockstep. Purely cosmetic — the
    /// caller keeps the bubble's logical anchor fixed and only offsets its transform.
    /// </summary>
    private Vector2 BubbleFloatOffset(float bobSeed)
    {
        float phase = bobSeed * TwoPi;
        float bob = bubbleBobAmplitude * Mathf.Sin(Time.time * bubbleBobFrequency * TwoPi + phase);
        float sway = bubbleSwayAmplitude * Mathf.Sin(Time.time * bubbleSwayFrequency * TwoPi + phase);
        return new Vector2(sway, bob);
    }

    /// <summary>
    /// Float a resting double-tap bubble around its anchor. <see cref="ScreenBubble.pos"/> — the seek
    /// target and pop-test point — stays fixed, so the drift never affects when a fish pops it.
    /// </summary>
    private void ApplyBubbleFloat(ScreenBubble bubble)
    {
        if (!bubble.go) return;
        bubble.go.transform.position = bubble.pos + BubbleFloatOffset(bubble.bobSeed);
    }

    /// <summary>Remove a bubble's GameObject, play the pop burst, and detach any layer that was seeking it.</summary>
    private void PopBubble(ScreenBubble bubble)
    {
        if (bubble.go)
        {
            SpawnBubbleEffect(bubble.pos, bubble.go.transform.localScale);
            ClearSeekLinksFor(bubble.go);
            Destroy(bubble.go);
        }
    }

    /// <summary>Detach every layer that was swimming over to <paramref name="bubbleGo"/>, dropping its seek boost.</summary>
    private void ClearSeekLinksFor(GameObject bubbleGo)
    {
        foreach (var layerInfo in layerControllers)
            if (layerInfo.seekBubble == bubbleGo) layerInfo.seekBubble = null;
    }

    /// <summary>
    /// True if any fish in any layer sits within <paramref name="radius"/> of the point. Positions are
    /// fish centres, so big-fish layers get <see cref="bigFishPopRadiusBonus"/> added — their body and
    /// fins reach well past the centre, and without it a big fish can overlap the bubble yet not pop it.
    /// </summary>
    private bool AnyFishWithin(Vector2 point, float radius)
    {
        foreach (var layerInfo in layerControllers)
        {
            var controller = layerInfo.controller;
            var positions = controller?.GetInternalPositions();
            if (positions == null) continue;

            float effectiveRadius = radius + (controller.IsBigFish() ? bigFishPopRadiusBonus : 0f);
            float r2 = effectiveRadius * effectiveRadius;
            foreach (var p in positions)
                if ((p - point).sqrMagnitude <= r2) return true;
        }
        return false;
    }

    /// <summary>Destroy every active bubble and clear all seek links. Called when a scene is left.</summary>
    private void ClearBubbles()
    {
        foreach (var bubble in bubbles)
            if (bubble.go) Destroy(bubble.go);
        bubbles.Clear();
        foreach (var layerInfo in layerControllers)
            layerInfo.seekBubble = null;

        DestroyGrowingBubbles();
        DestroyBubbleEffects();
    }

    /// <summary>
    /// Destroy every pop burst still playing and clear the list. Called from ClearBubbles when a scene
    /// is left, so a burst spawned in the last frames of the scene can't outlive it and play over the
    /// next screen (its own timed Destroy would otherwise still be pending).
    /// </summary>
    private void DestroyBubbleEffects()
    {
        foreach (var effect in bubbleEffects)
            if (effect) Destroy(effect);
        bubbleEffects.Clear();
    }

    /// <summary>
    /// Hold action: begin inflating a new bubble at <paramref name="worldPos"/>. Any bubble that is
    /// still inflating (single-touch means there should be at most one) is frozen in place first, so
    /// earlier hold bubbles are kept — they are not removed by starting a new one.
    /// </summary>
    private void StartGrowingBubble(Vector2 worldPos)
    {
        var prefab = BubblePrefab;
        if (!prefab)
        {
            return;
        }

        // Freeze whatever was inflating (defensive — HoldRelease normally already did) so it stays.
        FreezeGrowingBubble();

        var go = Instantiate(prefab, worldPos, Quaternion.identity);
        float baseScale = go.transform.localScale.x; // prefab-authored size = the 1x reference
        go.transform.localScale = Vector3.one * (baseScale * holdBubbleStartScale);
        activeGrowingBubble = new GrowingBubble
        {
            go = go,
            sr = go.GetComponentInChildren<SpriteRenderer>(),
            pos = worldPos,
            baseScale = baseScale,
            scale = holdBubbleStartScale,
            growing = true,
            bobSeed = Random.value, // desync the float once this bubble freezes
            nextVibrateScale = holdBubbleStartScale + HoldBubbleVibrateScaleStep
        };
        growingBubbles.Add(activeGrowingBubble);

        
        // First haptic tick the instant the bubble appears, matching the picker's per-step feedback.
        VibrationHelper.VibrateDetail(HoldBubbleVibrateMillis, HoldBubbleVibrateAmp);
    }

    /// <summary>Keep the inflating bubble under the finger as it drifts within the hold tolerance.</summary>
    private void MoveGrowingBubble(Vector2 worldPos)
    {
        if (activeGrowingBubble == null) return;
        activeGrowingBubble.pos = worldPos;
        if (activeGrowingBubble.go) activeGrowingBubble.go.transform.position = worldPos;
    }

    /// <summary>
    /// Each frame, for every live hold bubble: while it is the one being held, grow it toward
    /// <see cref="holdBubbleMaxScale"/>. Each bursts the instant it reaches max size (only while
    /// inflating) or its edge overlaps a fish; frozen bubbles keep their size until a fish pops them
    /// or they have rested for <see cref="bubbleLifetimeSeconds"/> since release.
    /// </summary>
    private void UpdateGrowingBubbles(float dt)
    {
        for (int i = growingBubbles.Count - 1; i >= 0; i--)
        {
            var bubble = growingBubbles[i];
            if (!bubble.go) { RemoveGrowingBubbleAt(i); continue; } // GO destroyed elsewhere

            if (bubble.growing)
            {
                bubble.scale = Mathf.Min(holdBubbleMaxScale, bubble.scale + holdBubbleGrowthRate * dt);
                bubble.go.transform.localScale = Vector3.one * (bubble.baseScale * bubble.scale);

                // Fire a haptic tick each time growth crosses the next scale step — discrete pulses
                // as the bubble inflates, like the ScrollPicker's per-scroll-step vibration. `while`
                // catches multiple steps crossed in one frame (fast growth / long frame).
                while (bubble.scale >= bubble.nextVibrateScale && bubble.nextVibrateScale <= holdBubbleMaxScale)
                {
                    VibrationHelper.VibrateDetail(HoldBubbleVibrateMillis, HoldBubbleVibrateAmp);
                    bubble.nextVibrateScale += HoldBubbleVibrateScaleStep;
                }
            }
            else
            {
                // Once frozen it no longer tracks a finger, so float it gently around its anchor.
                // Visual only — the burst hit-test below still uses the fixed bubble.pos.
                bubble.go.transform.position = bubble.pos + BubbleFloatOffset(bubble.bobSeed);
                // Re-run seeking each frame so a group that only now turns toward this resting bubble
                // starts swimming over — like double-tap bubbles, it isn't decided once at freeze.
                SeekBubble(bubble.pos, bubble.go);
            }

            // Bursts at max size (only reachable while still inflating), the moment a fish touches
            // its edge, or once it has rested for bubbleLifetimeSeconds since the finger was lifted.
            // A released bubble is frozen below max, so it is popped by a fish or by that lifetime;
            // one still being held never expires, however long the hold lasts.
            if (bubble.scale >= holdBubbleMaxScale ||
                (!bubble.growing && IsBubbleExpired(bubble.restStartTime)) ||
                AnyFishWithin(bubble.pos, GrowingBubbleRadius(bubble)))
            {
                if (bubble.go)
                {
                    SpawnBubbleEffect(bubble.pos, bubble.go.transform.localScale); // burst sized to the bubble
                    ClearSeekLinksFor(bubble.go);                // drop the boost of any chasing group
                    Destroy(bubble.go);
                }
                RemoveGrowingBubbleAt(i);
            }
        }
    }

    /// <summary>
    /// Current world-space pop radius of a hold bubble, taken from its live rendered size scaled by
    /// <see cref="holdBubbleSpriteRadiusFraction"/> — the sprite is a small circle centred in a mostly
    /// transparent image, so the raw quad extents are far larger than the visible bubble. Using the
    /// fraction of the full height keeps the fish-touch test on the drawn edge, not the padding.
    /// </summary>
    private float GrowingBubbleRadius(GrowingBubble bubble)
    {
        if (bubble.sr) return bubble.sr.bounds.size.y * holdBubbleSpriteRadiusFraction;
        return bubbleRadius * bubble.scale; // fallback if the prefab has no SpriteRenderer
    }

    /// <summary>
    /// Finger lifted: stop inflating the active bubble and leave it frozen in place. Now that it is a
    /// fixed target, fish groups heading toward it swim over to pop it — same seek/boost as a double-tap
    /// bubble (<see cref="SeekBubble"/>). It stays (along with any earlier hold bubbles) until a fish
    /// touches its edge, <see cref="bubbleLifetimeSeconds"/> elapses from this moment, or the scene is
    /// left.
    /// </summary>
    private void FreezeGrowingBubble()
    {
        if (activeGrowingBubble == null) return;
        activeGrowingBubble.growing = false;
        // The lifetime countdown starts here, not at spawn: a bubble is only "resting" once released,
        // so a long hold never eats into the time it is left floating for a fish to reach.
        activeGrowingBubble.restStartTime = Time.time;
        if (activeGrowingBubble.go)
        {
            // Finger lifted: the bubble now rests, so start its floating Spine idle loop.
            var bubbleAnim = activeGrowingBubble.go.GetComponent<Bubble>();
            if (bubbleAnim) bubbleAnim.PlayIdleAnimation();

            SeekBubble(activeGrowingBubble.pos, activeGrowingBubble.go);
        }
        activeGrowingBubble = null;
    }

    /// <summary>Drop the hold bubble at <paramref name="index"/> from the list (and clear the active ref if it was it).</summary>
    private void RemoveGrowingBubbleAt(int index)
    {
        var bubble = growingBubbles[index];
        if (bubble == activeGrowingBubble) activeGrowingBubble = null;
        growingBubbles.RemoveAt(index);
    }

    /// <summary>Destroy every hold bubble's GameObject and clear the list. Called when a scene is left.</summary>
    private void DestroyGrowingBubbles()
    {
        foreach (var bubble in growingBubbles)
            if (bubble.go) Destroy(bubble.go);
        growingBubbles.Clear();
        activeGrowingBubble = null;
    }

    /// <summary>
    /// Spawn the one-shot bubble-pop burst at <paramref name="pos"/>. The burst is a Spine effect: its
    /// transform scale is set to the popped bubble's own scale (<paramref name="bubbleScale"/>) ×
    /// <see cref="bubbleEffectScale"/> so it covers exactly the bubble it replaces, then its explosion
    /// animation is played via <see cref="BubbleExplosion"/>. The instance self-destructs after that
    /// animation's duration, falling back to <see cref="BubbleEffectFallbackLifetime"/> if it can't be read.
    /// It is also tracked in <see cref="bubbleEffects"/> so <see cref="ClearBubbles"/> can destroy it
    /// early when the scene is left — the timed Destroy alone would let it play over the next screen.
    /// </summary>
    private void SpawnBubbleEffect(Vector2 pos, Vector3 bubbleScale)
    {
        var prefab = BubbleEffectPrefab;
        if (!prefab)
        {
            return;
        }

        var go = Instantiate(prefab, pos, Quaternion.identity);
        // Match the burst to the bubble it replaces (Spine honours transform scale, unlike particles).
        go.transform.localScale = bubbleScale * bubbleEffectScale;

        var explosion = go.GetComponent<BubbleExplosion>();
        if (explosion) explosion.PlayExplosionAnimation();

        // Drop entries whose timed Destroy already fired, so the list can't grow over a long session.
        bubbleEffects.RemoveAll(effect => !effect);
        bubbleEffects.Add(go);

        Destroy(go, ResolveBubbleEffectLifetime(go));
    }

    /// <summary>
    /// Lifetime (s) of a spawned pop burst = the duration of the Spine animation it plays, read from
    /// its <see cref="Spine.Unity.SkeletonAnimation"/>. Falls back to
    /// <see cref="BubbleEffectFallbackLifetime"/> if no duration can be resolved.
    /// </summary>
    private float ResolveBubbleEffectLifetime(GameObject effect)
    {
        try
        {
            var skeleton = effect.GetComponent<Spine.Unity.SkeletonAnimation>();
            Spine.Animation anim = skeleton?.AnimationState?.GetCurrent(0)?.Animation;
            if (anim == null && skeleton != null && !string.IsNullOrEmpty(skeleton.AnimationName))
                anim = skeleton.Skeleton?.Data?.FindAnimation(skeleton.AnimationName);
            if (anim != null && anim.Duration > 0f) return anim.Duration;
        }
        catch (Exception e)
        {
            AutoBugReporter.ReportError("FishBoidManager.ResolveBubbleEffectLifetime", e);
        }
        return BubbleEffectFallbackLifetime;
    }

    /// <summary>
    /// Once-per-second snapshot of the repulsion system. Runs only while
    /// debug arrows are enabled.
    /// </summary>
    private void LogRepulsionDiagnostics()
    {
        var tops = RepulsionAnchorRegistry.GetAll();
        float oY = repulsionOffsetY;
        string topsStr;
        if (tops.Count == 0)
        {
            topsStr = "(none)";
        }
        else
        {
            var parts = new List<string>();
            for (int i = 0; i < tops.Count; i++)
            {
                var t = tops[i];
                parts.Add($"#{i} {t.Id}=({t.Pos.x:F1},{(t.Pos.y + oY):F1})");
            }
            topsStr = string.Join(" | ", parts);
        }
        LogManager.Log($"[Repulsion] radius={RepulsionRadius} strength={RepulsionStrength} offsetY={oY} tops={tops.Count} {topsStr}");

        int totalFish = 0;
        int bgFish = 0, mgFish = 0, fgFish = 0, noBand = 0;
        IFishView firstMgView = null;
        Vector2 firstMgPos = Vector2.zero;
        bool foundFirstMg = false;

        foreach (var layerInfo in layerControllers)
        {
            if (layerInfo.controller == null) continue;
            var views = layerInfo.controller.GetAllFishViews();
            var positions = layerInfo.controller.GetInternalPositions();
            for (int i = 0; i < views.Count; i++)
            {
                totalFish++;
                var comp = views[i] as MonoBehaviour;
                if (!comp || !comp.gameObject) continue;
                var bandCtrl = comp.GetComponent<FishBandController>();
                if (!bandCtrl) { noBand++; continue; }
                int band = bandCtrl.GetCurrentBand();
                if (band == ZIndexConfig.BAND_BG) bgFish++;
                else if (band == ZIndexConfig.BAND_MG) mgFish++;
                else if (band == ZIndexConfig.BAND_FG) fgFish++;
                if (band == ZIndexConfig.BAND_MG && !foundFirstMg && i < positions.Count)
                {
                    firstMgView = views[i];
                    firstMgPos = positions[i];
                    foundFirstMg = true;
                }
            }
        }
        LogManager.Log($"[Repulsion] fish total={totalFish} bg={bgFish} mg={mgFish} fg={fgFish} noBand={noBand}");

        if (!foundFirstMg)
        {
            LogManager.Log("[Repulsion] no MG fish sampled this tick");
            return;
        }

        float radiusSq = RepulsionRadius * RepulsionRadius;
        var distParts = new List<string>();
        bool insideAny = false;
        foreach (var top in tops)
        {
            float dx = firstMgPos.x - top.Pos.x;
            float dy = firstMgPos.y - (top.Pos.y + oY);
            float dSq = dx * dx + dy * dy;
            bool inside = dSq < radiusSq;
            if (inside) insideAny = true;
            distParts.Add($"{top.Id}={Mathf.Sqrt(dSq):F1}{(inside ? "*" : "")}");
        }

        string forceStr;
        if (lastRepulsionByFish.TryGetValue(firstMgView, out var force))
            forceStr = $"({force.x:F2},{force.y:F2})";
        else
            forceStr = "null";

        LogManager.Log(
            $"[Repulsion] mg[0] pos=({firstMgPos.x:F1},{firstMgPos.y:F1}) " +
            $"insideAny={insideAny} dist=[{string.Join(" ", distParts)}] lastForce={forceStr}"
        );
    }

    /// <summary>Update the random target system</summary>
    private void UpdateRandomTarget(float dt)
    {
        randomTargetTimer += dt;
        if (randomTargetTimer >= nextRandomTargetTime)
        {
            SetRandomTargetForRandomController();
            ResetRandomTargetTimer();
        }
    }

    /// <summary>Reset the random target timer with a new random interval</summary>
    private void ResetRandomTargetTimer()
    {
        randomTargetTimer = 0f;
        nextRandomTargetTime = randomTargetMinInterval +
            Random.Range(0f, 1f) * (randomTargetMaxInterval - randomTargetMinInterval);
    }

    /// <summary>
    /// Steers midground-band fish around each pedestal's top-center.
    ///
    /// Runs once per frame, AFTER each controller's steering update, and
    /// mutates the controller's internal velocity array. Position is not
    /// touched -- letting the controller integrate the new velocity next frame
    /// gives natural, non-jittery motion.
    ///
    /// Force shape (per fish, per pedestal in range):
    ///   force = (tangent * 0.85 + radial * 0.15) * gaussianFalloff * strength * dt
    /// </summary>
    private void ApplyMidgroundRepulsion(float dt)
    {
        if (debugArrowsEnabled) lastRepulsionByFish.Clear();

        var rawTops = RepulsionAnchorRegistry.GetAll();
        if (rawTops.Count == 0) return;

        float offsetY = repulsionOffsetY;
        float radiusSq = RepulsionRadius * RepulsionRadius;
        float sigmaSq = Mathf.Max(1f, RepulsionSigma * RepulsionSigma);
        const float tangentialBias = 0.85f;
        const float radialBias = 0.15f;

        foreach (var layerInfo in layerControllers)
        {
            if (layerInfo.controller == null) continue;
            var views = layerInfo.controller.GetAllFishViews();
            var positions = layerInfo.controller.GetInternalPositions();
            var velocities = layerInfo.controller.GetInternalVelocities();
            if (views == null || positions == null || velocities == null) continue;

            int count = Mathf.Min(views.Count, Mathf.Min(positions.Count, velocities.Count));
            float maxSpeed = layerInfo.settings ? layerInfo.settings.maxSpeed : 400f;

            for (int i = 0; i < count; i++)
            {
                var fishComp = views[i] as MonoBehaviour;
                if (!fishComp || !fishComp.gameObject) continue;

                // Check if this fish is in the midground band
                var bandCtrl = fishComp.GetComponent<FishBandController>();
                if (!bandCtrl || bandCtrl.GetCurrentBand() != ZIndexConfig.BAND_MG) continue;

                var pos = positions[i];
                var vel = velocities[i];
                // Snapshot the fish's current speed
                float speedBefore = Mathf.Sqrt(vel.x * vel.x + vel.y * vel.y);
                float appliedX = 0f, appliedY = 0f;

                foreach (var top in rawTops)
                {
                    float topX = top.Pos.x;
                    float topY = top.Pos.y + offsetY;
                    float ox = pos.x - topX;
                    float oy = pos.y - topY;
                    float distSq = ox * ox + oy * oy;
                    if (distSq >= radiusSq) continue;

                    // Outward radial unit vector (degenerate-safe).
                    float radialX, radialY;
                    if (distSq < 1e-6f)
                    {
                        radialX = 1f;
                        radialY = 0f;
                    }
                    else
                    {
                        float inv = 1f / Mathf.Sqrt(distSq);
                        radialX = ox * inv;
                        radialY = oy * inv;
                    }

                    // Two perpendiculars to radial; pick whichever the fish
                    // is already swimming closer toward.
                    float tCwX = radialY, tCwY = -radialX;
                    float tCcwX = -radialY, tCcwY = radialX;
                    float dotCw = vel.x * tCwX + vel.y * tCwY;
                    float dotCcw = vel.x * tCcwX + vel.y * tCcwY;
                    float tangX = dotCw >= dotCcw ? tCwX : tCcwX;
                    float tangY = dotCw >= dotCcw ? tCwY : tCcwY;

                    float falloff = Mathf.Exp(-distSq / (2f * sigmaSq));
                    float accel = RepulsionStrength * falloff * dt;
                    float ax = (tangX * tangentialBias + radialX * radialBias) * accel;
                    float ay = (tangY * tangentialBias + radialY * radialBias) * accel;
                    vel.x += ax;
                    vel.y += ay;
                    appliedX += ax;
                    appliedY += ay;
                }

                if (appliedX != 0f || appliedY != 0f)
                {
                    // Restore the fish's pre-repulsion speed
                    float speedAfter = Mathf.Sqrt(vel.x * vel.x + vel.y * vel.y);
                    if (speedAfter > 1e-6f && speedBefore > 1e-6f)
                    {
                        float scale = speedBefore / speedAfter;
                        vel.x *= scale;
                        vel.y *= scale;
                    }
                    // Write back the mutated velocity
                    velocities[i] = vel;

                    if (debugArrowsEnabled)
                    {
                        lastRepulsionByFish[views[i]] = new Vector2(appliedX, appliedY);
                    }
                }
                else
                {
                    // Write back in case vel was mutated by inner loop before continue
                    velocities[i] = vel;
                }
            }
        }
    }

    /// <summary>
    /// Returns the per-frame velocity delta applied by the most recent
    /// ApplyMidgroundRepulsion pass, or null if the fish wasn't repelled.
    /// </summary>
    public Vector2? GetLastRepulsionFor(IFishView view)
    {
        return lastRepulsionByFish.TryGetValue(view, out var v) ? v : null;
    }

    /// <summary>First spawned fish view across all layers, or null. Test-scene helper.</summary>
    public IFishView GetFirstFishView()
    {
        foreach (var layerInfo in layerControllers)
        {
            var views = layerInfo.controller?.GetAllFishViews();
            if (views != null && views.Count > 0) return views[0];
        }
        return null;
    }

    /// <summary>
    /// Toggles the per-MG-fish debug-arrow overlay.
    /// </summary>
    public void SetDebugArrowsVisible(bool visible)
    {
        debugArrowsEnabled = visible;
        // Actual GL arrow drawing handled by AquariumDebugController.OnRenderObject()
    }

    /// <summary>Flat list of every live fish view across all boid layers. Test-scene helper.</summary>
    public List<IFishView> GetAllFishViewsFlat()
    {
        var result = new List<IFishView>();
        foreach (var layerInfo in layerControllers)
        {
            if (layerInfo.controller == null) continue;
            var views = layerInfo.controller.GetAllFishViews();
            foreach (var v in views) result.Add(v);
        }
        return result;
    }

    /// <summary>
    /// Sets the same target on every layer's controller. Test-scene helper.
    /// </summary>
    public void SetTargetForAllFish(Vector2 position, bool isFromUser = true)
    {
        // var clamped = ClampPositionToTankBoundary(position);
        foreach (var layerInfo in layerControllers)
        {
            layerInfo.controller?.SetTarget(position, isFromUser);
        }
    }

    /// <summary>
    /// Returns a copy of the fish's current internal velocity, or null if
    /// the fish isn't found in any layer. Test-scene helper.
    /// </summary>
    public Vector2? GetInternalVelocityFor(IFishView view)
    {
        foreach (var layerInfo in layerControllers)
        {
            if (layerInfo.controller == null) continue;
            var views = layerInfo.controller.GetAllFishViews();
            int idx = -1;
            for (int i = 0; i < views.Count; i++)
            {
                if (views[i] == view) { idx = i; break; }
            }
            if (idx == -1) continue;
            var velocities = layerInfo.controller.GetInternalVelocities();
            if (idx < velocities.Count) return velocities[idx];
        }
        return null;
    }

    /// <summary>
    /// Set a random target for a randomly selected foreground controller.
    /// </summary>
    private void SetRandomTargetForRandomController()
    {
        if (foregroundControllers.Count == 0) return;

        int randomIndex = Mathf.FloorToInt(Random.Range(0f, 1f) * foregroundControllers.Count);
        randomIndex = Mathf.Min(randomIndex, foregroundControllers.Count - 1);
        var selectedController = foregroundControllers[randomIndex];

        var randomTarget = GenerateRandomTargetPosition();
        selectedController.SetTarget(randomTarget);

        // TODO: target indicator visuals (Cocos cc.Graphics → Unity LineRenderer/Gizmos)

        LogData($"Random target set for controller {randomIndex}: ({randomTarget.x:F1}, {randomTarget.y:F1})");
    }

    /// <summary>Generate a random position within world boundaries with margin.</summary>
    private Vector2 GenerateRandomTargetPosition()
    {
        var safe = SafeBounds;
        float halfWidth = safe.width / 2f;
        float halfHeight = safe.height / 2f;

        float minX = -halfWidth + randomTargetMargin;
        float maxX = halfWidth - randomTargetMargin;
        float minY = -halfHeight + randomTargetMargin;
        float maxY = halfHeight - randomTargetMargin;

        float x = Random.Range(minX, maxX);
        float y = Random.Range(minY, maxY);

        return new Vector2(x, y);
    }

    /// <summary>
    /// Clamp a position to be within the safe (visible) tank boundaries.
    /// </summary>
    private Vector2 ClampPositionToTankBoundary(Vector2 position)
    {
        var safe = SafeBounds;
        float halfWidth = safe.width / 2f;
        float halfHeight = safe.height / 2f;

        float minX = -halfWidth + randomTargetMargin;
        float maxX = halfWidth - randomTargetMargin;
        float minY = -halfHeight + randomTargetMargin;
        float maxY = halfHeight - randomTargetMargin;

        float clampedX = Mathf.Max(minX, Mathf.Min(maxX, position.x));
        float clampedY = Mathf.Max(minY, Mathf.Min(maxY, position.y));

        return new Vector2(clampedX, clampedY);
    }

    /// <summary>
    /// Touch handler — sets target for all foreground fish.
    /// In Cocos this was onTouchStart on Canvas; in Unity use Input or
    /// EventSystem. This method can be called externally.
    /// </summary>
    public void OnTouchStart(Vector2 screenPosition)
    {
        // Convert screen position to local space
        var worldPos = (Vector2)transform.InverseTransformPoint(screenPosition);
        var clampedWorldPos = ClampPositionToTankBoundary(worldPos);

        foreach (var controller in foregroundControllers)
        {
            controller.SetTarget(clampedWorldPos, true);
        }
    }

    /// <summary>
    /// Take min 4 fish, if one layer not enough fish, take the rest from another layer.
    /// </summary>
    private void SetHome(Vector2 position)
    {
        _homeTriggeredTime = Time.time;
        // Shuffle foregroundControllers to randomize selection
        var shuffledControllers = new List<IFishBoidController>(foregroundControllers);
        for (int i = shuffledControllers.Count - 1; i > 0; i--)
        {
            int j = Mathf.FloorToInt(Random.Range(0f, 1f) * (i + 1));
            j = Mathf.Min(j, i);
            (shuffledControllers[i], shuffledControllers[j]) = (shuffledControllers[j], shuffledControllers[i]);
        }

        int totalFish = 0;
        var selectedControllers = new List<IFishBoidController>();
        foreach (var controller in shuffledControllers)
        {
            if (controller.IsBigFish() || !controller.CanMoveHome())
                continue;
            int fishCount = controller.GetFishCount();
            selectedControllers.Add(controller);
            totalFish += fishCount;
            if (totalFish >= 4) break;
        }

        foreach (var controller in selectedControllers)
        {
            controller.SetHome(position);
        }

        if (selectedControllers.Count > 0)
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.MoveFishHome, new Dictionary<string, object> { { "fish_count", totalFish } });
    }

    private void LogData(string msg)
    {
        // Debug log — Cocos used an EditBox for on-screen logging
        LogManager.Log($"[FishBoidManager] {msg}");
    }

    /// <summary>
    /// Add a fish to a specific layer at runtime.
    /// </summary>
    private bool AddFishToLayer(int layerIndex, FishRendererData renderer = null, Vector2? position = null)
    {
        if (layerIndex < 0 || layerIndex >= layerControllers.Count)
        {
            LogManager.LogWarning($"BoidScene: Invalid layer index {layerIndex}. Valid range: 0-{layerControllers.Count - 1}");
            return false;
        }

        var layerInfo = layerControllers[layerIndex];
        if (layerInfo.controller == null || !layerInfo.settings)
        {
            LogManager.LogWarning($"BoidScene: Layer {layerIndex} has no valid controller or settings");
            return false;
        }

        var worldLayer = WorldLayerProvider.Get();
        if (!worldLayer)
        {
            LogManager.LogWarning($"BoidScene: WorldLayer missing; cannot spawn fish for layer {layerIndex}");
            return false;
        }

        // Create new fish node
        var fishNode = Instantiate(layerInfo.settings.FishPrefab);
        layerInfo.settings.fishCount++;

        // Direct child of WorldLayer
        fishNode.transform.SetParent(worldLayer, false);

        // Apply per-fish size (randomised at creation time, stored in FishData.fishSize)
        float fishScale = renderer != null && renderer.fishSize > 0f ? renderer.fishSize : 1.0f;
        fishNode.transform.localScale = Vector3.one * fishScale;

        // Set position
        Vector2 fishPosition;
        Vector2 spawnPosition;
        if (position.HasValue)
        {
            spawnPosition = position.Value;
            fishPosition = position.Value + new Vector2(0f, CameraBounds.Height); // Start above visible area
        }
        else
        {
            // Cluster-spawn: place this fish near the other fish already in this layer
            // so the whole species group appears together from frame 1.
            var safe = SafeBounds;
            var existingPositions = layerInfo.controller.GetInternalPositions();

            if (existingPositions.Count == 0)
            {
                // First fish of this layer — pick a random group anchor in the central safe area
                float x = (Random.Range(0f, 1f) * 2f - 1f) * safe.width  * spawnRadiusMultiplier;
                float y = (Random.Range(0f, 1f) * 2f - 1f) * safe.height * spawnRadiusMultiplier;
                spawnPosition = new Vector2(x, y);
            }
            else
            {
                // Subsequent fish — place near the centroid of the existing group
                var centroid = Vector2.zero;
                for (int k = 0; k < existingPositions.Count; k++) centroid += existingPositions[k];
                centroid /= existingPositions.Count;

                // Small random offset within ~BASE_SPREAD radius so fish aren't stacked
                float spread = FishPathConfig.BASE_SPREAD;
                float angle  = Random.Range(0f, 360f) * Mathf.Deg2Rad;
                float radius = Random.Range(0f, spread);
                var offset   = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                spawnPosition = new Vector2(
                    Mathf.Clamp(centroid.x + offset.x, safe.xMin, safe.xMax),
                    Mathf.Clamp(centroid.y + offset.y, safe.yMin, safe.yMax));
            }

            fishPosition = spawnPosition;

            // All fish in the group start with the same facing direction so they look
            // like a school from the first frame (NORMAL will set the exact path heading)
            bool useLeftSide = existingPositions.Count > 0
                ? layerInfo.controller.GetInternalVelocities().Count > 0 &&
                  layerInfo.controller.GetInternalVelocities()[0].x < 0f
                : Random.Range(0f, 1f) < 0.5f;
            float randomAngle = -50f + Random.Range(0f, 1f) * 100f;
            var fishRenderer = fishNode.GetComponent<FishViewRenderer>();
            if (fishRenderer)
            {
                fishRenderer.SetStartRotation(randomAngle, useLeftSide);
            }
        }
        fishNode.transform.localPosition = new Vector3(fishPosition.x, fishPosition.y, 0f);

        if (position.HasValue)
        {
            // Tween from above to spawn position
            DOTween.Kill(fishNode.transform);
            fishNode.transform
                .DOLocalMove(new Vector3(spawnPosition.x, spawnPosition.y, 0f), 1f)
                .SetEase(Ease.OutQuad)
                .OnComplete(() =>
                {
                    var fvr = fishNode.GetComponent<FishViewRenderer>();
                    if (fvr) fvr.SetSpawningDone(spawnPosition);
                });
        }
        else
        {
            var fvr = fishNode.GetComponent<FishViewRenderer>();
            if (fvr) fvr.SetSpawningDone(spawnPosition);
        }

        // Get or add FishViewRenderer component
        var fishView = fishNode.GetComponent<FishViewRenderer>();
        if (!fishView)
        {
            fishView = fishNode.AddComponent<FishViewRenderer>();
        }

        // Update visual for fish
        var fishBuilder = fishView.GetFishBuilder();
        if (renderer == null)
        {
            renderer = new FishRendererData { type = 1, fin = 1, tail = 1, animation = null, rarity = 1 };
        }

        // Carry the owning fish id onto the view so per-fish runtime state (e.g. the feeding size
        // buff store) can be keyed by it after respawns.
        fishView.SetFishId(renderer.id);
        if (fishBuilder)
        {
            var fishData = new FishInputData
            {
                type = renderer.type,
                fin = renderer.fin,
                tail = renderer.tail,
                animation = renderer.animation,
                rarity = renderer.rarity,
            };
            fishBuilder.SetFishData(fishData);
        }

        // Add to controller. Explicitly dropped fish (position.HasValue) swim independently
        // so they don't teleport into the school's formation after landing.
        var renderingParams = CreateRenderingParameters(layerInfo.settings);
        layerInfo.controller.AddFish(fishView, spawnPosition, renderingParams, isDropIn: position.HasValue);

        // Per-fish band assignment runs AFTER the boid controller is set up
        AttachBandController(fishNode, layerInfo.settings);

        LogData($"Added fish to layer {layerIndex} at position ({fishPosition.x:F1}, {fishPosition.y:F1})");
        return true;
    }

    /// <summary>
    /// Get a random spawn point within the valid range (30-40% from height, 20-80% from width).
    /// </summary>
    public Vector2 GetSpawnPoint()
    {
        var safe = SafeBounds;
        float halfWidth = safe.width * 0.5f;
        float minX = -halfWidth + safe.width * 0.2f;
        float maxX = -halfWidth + safe.width * 0.8f;
        float spawnX = Mathf.Lerp(minX, maxX, Random.Range(0f, 1f));

        float halfHeight = safe.height * 0.5f;
        float minY = -halfHeight + safe.height * 0.3f;
        float maxY = -halfHeight + safe.height * 0.4f;
        float spawnY = Mathf.Lerp(minY, maxY, Random.Range(0f, 1f));

        return new Vector2(spawnX, spawnY);
    }

    /// <summary>
    /// Remove a fish from a specific layer by index.
    /// </summary>
    private bool RemoveFishFromLayer(int layerIndex, int fishIndex)
    {
        if (layerIndex < 0 || layerIndex >= layerControllers.Count)
        {
            LogManager.LogWarning($"BoidScene: Invalid layer index {layerIndex}. Valid range: 0-{layerControllers.Count - 1}");
            return false;
        }

        var layerInfo = layerControllers[layerIndex];
        if (layerInfo.controller == null)
        {
            LogManager.LogWarning($"BoidScene: Layer {layerIndex} has no valid controller");
            return false;
        }

        var removedFishView = layerInfo.controller.RemoveFish(0, fishIndex);
        if (removedFishView == null) return false;
        layerInfo.settings.fishCount--;

        var fishComp = removedFishView as MonoBehaviour;
        if (fishComp && fishComp.gameObject)
        {
            Destroy(fishComp.gameObject);
        }

        LogData($"Removed fish {fishIndex} from layer {layerIndex}");
        return true;
    }

    /// <summary>
    /// Remove multiple fish from a specific layer (removes from the end).
    /// </summary>
    private int RemoveMultipleFishFromLayer(int layerIndex, int count)
    {
        if (layerIndex < 0 || layerIndex >= layerControllers.Count)
        {
            LogManager.LogWarning($"BoidScene: Invalid layer index {layerIndex}");
            return 0;
        }

        var layerInfo = layerControllers[layerIndex];
        if (layerInfo.controller == null)
        {
            LogManager.LogWarning($"BoidScene: Layer {layerIndex} has no valid controller");
            return 0;
        }

        int removedCount = 0;
        int currentCount = layerInfo.controller.GetFishCount();
        int actualCount = Mathf.Min(count, currentCount);

        for (int i = 0; i < actualCount; i++)
        {
            int fishIndex = layerInfo.controller.GetFishCount() - 1;
            if (RemoveFishFromLayer(layerIndex, fishIndex))
            {
                removedCount++;
            }
        }

        return removedCount;
    }

    /// <summary>
    /// Clear all fish from a specific layer.
    /// </summary>
    private int ClearLayerFish(int layerIndex)
    {
        if (layerIndex < 0 || layerIndex >= layerControllers.Count)
        {
            LogManager.LogWarning($"BoidScene: Invalid layer index {layerIndex}");
            return 0;
        }

        var layerInfo = layerControllers[layerIndex];
        if (layerInfo.controller == null)
        {
            LogManager.LogWarning($"BoidScene: Layer {layerIndex} has no valid controller");
            return 0;
        }

        var removedFishViews = layerInfo.controller.ClearAllFish();

        foreach (var fishView in removedFishViews)
        {
            var fishComp = fishView as MonoBehaviour;
            if (fishComp && fishComp.gameObject)
            {
                Destroy(fishComp.gameObject);
            }
        }

        LogData($"Cleared {removedFishViews.Count} fish from layer {layerIndex}");
        return removedFishViews.Count;
    }

    /// <summary>Get the number of fish in a specific layer.</summary>
    public int GetLayerFishCount(int layerIndex)
    {
        if (layerIndex < 0 || layerIndex >= layerControllers.Count) return -1;
        var layerInfo = layerControllers[layerIndex];
        return layerInfo.controller != null ? layerInfo.controller.GetFishCount() : -1;
    }

    // ===== FishName-based Fish Management Methods =====

    private class LayerSearchResult
    {
        public FishBoidSetting2 settings;
        public IFishBoidController controller;
        public int layerIndex;
    }

    /// <summary>Find the settings for a specific fish name.</summary>
    private LayerSearchResult FindLayerByFishName(FishName fishName)
    {
        for (int i = 0; i < layerControllers.Count; i++)
        {
            var layerInfo = layerControllers[i];
            if (layerInfo.settings && layerInfo.settings.FishNameValue == fishName)
            {
                return new LayerSearchResult
                {
                    settings = layerInfo.settings,
                    controller = layerInfo.controller,
                    layerIndex = i
                };
            }
        }
        return null;
    }

    public void RemoveOldFishes()
    {
        foreach (var layerInfo in layerControllers)
        {
            if (layerInfo.controller == null) continue;
            var removed = layerInfo.controller.ClearAllFish();
            foreach (var view in removed)
            {
                var comp = view as MonoBehaviour;
                if (comp && comp.gameObject) Destroy(comp.gameObject);
            }
            if (layerInfo.settings) layerInfo.settings.fishCount = 0;
        }
    }

    /// <summary>
    /// Add a fish by fish name at runtime.
    /// </summary>
    public bool SpawnFish(FishName fishName, FishRendererData renderer = null, Vector2? position = null)
    {
        var layerInfo = FindLayerByFishName(fishName);
        if (layerInfo == null)
        {
            LogManager.LogWarning($"FishBoidManager: No layer found for fish name {fishName}");
            return false;
        }

        return AddFishToLayer(layerInfo.layerIndex, renderer, position);
    }

    public void ResetLayerToBeginStateIfNeeded(FishName fishName)
    {
        var layerInfo = FindLayerByFishName(fishName);
        if (layerInfo == null) return;
        if (layerInfo.controller.GetFishCount() < 3)
            layerInfo.controller.ResetToBeginState();
    }

    /// <summary>
    /// Remove a fish by fish name (removes the last fish of that type).
    /// </summary>
    public bool RemoveFish(FishName fishName)
    {
        var layerInfo = FindLayerByFishName(fishName);
        if (layerInfo == null)
        {
            LogManager.LogWarning($"FishBoidManager: No layer found for fish name {fishName}");
            return false;
        }

        int fishCount = layerInfo.controller.GetFishCount();
        if (fishCount <= 0)
        {
            LogManager.LogWarning($"FishBoidManager: No fish to remove for {fishName}");
            return false;
        }

        return RemoveFishFromLayer(layerInfo.layerIndex, fishCount - 1);
    }

    /// <summary>Clear all fish of a specific type.</summary>
    public int ClearFish(FishName fishName)
    {
        var layerInfo = FindLayerByFishName(fishName);
        if (layerInfo == null)
        {
            LogManager.LogWarning($"FishBoidManager: No layer found for fish name {fishName}");
            return 0;
        }

        return ClearLayerFish(layerInfo.layerIndex);
    }

    /// <summary>Clear all fish from all layers.</summary>
    public int ClearAllFish()
    {
        int totalRemoved = 0;
        for (int i = 0; i < layerControllers.Count; i++)
        {
            totalRemoved += ClearLayerFish(i);
        }
        LogData($"Cleared all fish: {totalRemoved} fish removed from {layerControllers.Count} layers");
        return totalRemoved;
    }

    /// <summary>Get the number of fish of a specific type.</summary>
    public int GetFishCount(FishName fishName)
    {
        var layerInfo = FindLayerByFishName(fishName);
        if (layerInfo == null) return -1;
        return layerInfo.controller != null ? layerInfo.controller.GetFishCount() : -1;
    }

    /// <summary>Get all available fish types in this manager.</summary>
    public List<FishName> GetAvailableFishTypes()
    {
        var fishTypes = new List<FishName>();
        foreach (var layerInfo in layerControllers)
        {
            if (layerInfo.settings)
            {
                fishTypes.Add(layerInfo.settings.FishNameValue);
            }
        }
        return fishTypes;
    }

    /// <summary>Get the total number of fish across all layers.</summary>
    public int GetTotalFishCount()
    {
        int total = 0;
        foreach (var layerInfo in layerControllers)
        {
            if (layerInfo.controller != null)
            {
                total += layerInfo.controller.GetFishCount();
            }
        }
        return total;
    }

    /// <summary>Get the number of layers.</summary>
    public int GetLayerCount() => layerControllers.Count;

    /// <summary>Get layer information (read-only).</summary>
    public (bool isForeground, int fishCount)? GetLayerInfo(int layerIndex)
    {
        if (layerIndex < 0 || layerIndex >= layerControllers.Count) return null;
        var layerInfo = layerControllers[layerIndex];
        return (
            layerInfo.settings.IsForeground,
            layerInfo.controller != null ? layerInfo.controller.GetFishCount() : 0
        );
    }

    /// <summary>
    /// Start feeding a random fish, drawn from a scene-wide no-repeat pool spanning every
    /// layer/group. Each feed marks the chosen fish as fed and removes it from the pool;
    /// once every fish in the scene has been fed once, the pool resets and the full cycle
    /// starts over. The cycle also resets on EnterScene()/LeaveScene() (see fedFishThisCycle).
    /// </summary>
    public void FeedRandomFish(float feedingDuration = 0f)
    {
        if (feedingDuration <= 0f) feedingDuration = FishConfig.FISH_FEED_TIME;

        // Flat pool of every feedable fish across every layer. Feeding is a per-fish
        // overlay (ctx.feedingTimers), so a layer with some fish already mid-feed still
        // offers its other fish as candidates instead of excluding the whole layer.
        var candidates = new List<(int layerIndex, int fishIndex, IFishView view)>();
        for (int i = 0; i < layerControllers.Count; i++)
        {
            var controller = layerControllers[i].controller;
            if (controller == null) continue;

            var views = controller.GetAllFishViews();
            for (int f = 0; f < views.Count; f++)
                if (controller.CanFishBeFed(f))
                    candidates.Add((i, f, views[f]));
        }

        if (candidates.Count == 0)
        {
            LogData("No fish available for feeding - no layers with fish found");
            return;
        }

        // Restrict to fish not yet fed this cycle; once none remain, the cycle is complete
        // and resets so the full scene becomes eligible again.
        var remaining = new List<(int layerIndex, int fishIndex, IFishView view)>();
        foreach (var candidate in candidates)
        {
            if (!fedFishThisCycle.Contains(candidate.view))
                remaining.Add(candidate);
        }

        if (remaining.Count == 0)
        {
            fedFishThisCycle.Clear();
            remaining = candidates;
        }

        int randomIndex = Mathf.FloorToInt(Random.Range(0f, 1f) * remaining.Count);
        randomIndex = Mathf.Min(randomIndex, remaining.Count - 1);
        var selected = remaining[randomIndex];

        var selectedController = layerControllers[selected.layerIndex].controller;
        if (selectedController == null) return;

        fedFishThisCycle.Add(selected.view);
        selectedController.StartFeedingFishAt(selected.fishIndex, feedingDuration);

        var fishName = layerControllers[selected.layerIndex].settings.FishNameValue;
        LogData($"[Feed] Chose fish ({fishName}) layer={selected.layerIndex} " +
                $"indexInLayer={selected.fishIndex} duration={feedingDuration}s — " +
                $"{fedFishThisCycle.Count}/{candidates.Count} fed this cycle");
    }

    /// <summary>
    /// Feed literally every fish in every layer at the same time, resetting the scene-wide
    /// no-repeat cycle first. Each fish's feeding overlay (ctx.feedingTimers) is set
    /// independently, so every fish in a layer is passed in one call rather than picking a
    /// single representative.
    /// </summary>
    public void FeedAllFish(float feedingDuration = 0f)
    {
        if (feedingDuration <= 0f) feedingDuration = FishConfig.FISH_FEED_TIME;

        fedFishThisCycle.Clear();

        for (int i = 0; i < layerControllers.Count; i++)
        {
            var controller = layerControllers[i].controller;
            if (controller == null) continue;

            var views = controller.GetAllFishViews();
            if (views.Count == 0) continue;

            var allIndices = new List<int>(views.Count);
            for (int f = 0; f < views.Count; f++) allIndices.Add(f);

            controller.StartFeedingFishesAt(allIndices, feedingDuration);

            var fishName = layerControllers[i].settings.FishNameValue;
            LogData($"[FeedAll] Fed all {allIndices.Count} fish in layer={i} ({fishName}) " +
                    $"duration={feedingDuration}s");
        }
    }

    // --- FeedFish2 support (food-on-path mechanic, driven by FeedingScene) ---

    /// <summary>Snapshot of a fish that is currently eligible to be fed, in sim space.</summary>
    public struct FeedableFishInfo
    {
        public IFishView view;
        public Vector2 position;   // WorldLayer-local sim coordinate (matches FishFood.SimPosition)
        public Vector2 velocity;   // sim-space heading * speed
    }

    /// <summary>
    /// Fills <paramref name="buffer"/> with every feedable fish across all layers. Used by
    /// FeedingScene to place food ahead of fish and to detect when a fish reaches a pellet.
    /// Reuses the caller's list to avoid per-frame allocation.
    /// </summary>
    public void GetFeedableFishInfos(List<FeedableFishInfo> buffer)
    {
        if (buffer == null) return;
        buffer.Clear();

        foreach (var layerInfo in layerControllers)
        {
            var controller = layerInfo.controller;
            if (controller == null) continue;

            var views = controller.GetAllFishViews();
            var positions = controller.GetInternalPositions();
            var velocities = controller.GetInternalVelocities();

            for (int f = 0; f < views.Count; f++)
            {
                if (!controller.CanFishBeFed(f)) continue;
                buffer.Add(new FeedableFishInfo
                {
                    view = views[f],
                    position = f < positions.Count ? positions[f] : views[f].GetPosition(),
                    velocity = f < velocities.Count ? velocities[f] : Vector2.zero,
                });
            }
        }
    }

    /// <summary>
    /// Feed a specific fish (by its view) if it is still feedable. Routes through the same
    /// StartFeedingFishAt path as tap-feeding, so scale-up + countdown behave identically.
    /// Returns true if the fish was fed.
    /// </summary>
    public bool TryFeedFishView(IFishView view, float feedingDuration = 0f)
    {
        if (view == null) return false;

        foreach (var layerInfo in layerControllers)
        {
            var controller = layerInfo.controller;
            if (controller == null) continue;

            var views = controller.GetAllFishViews();
            for (int f = 0; f < views.Count; f++)
            {
                if (!ReferenceEquals(views[f], view)) continue;
                if (!controller.CanFishBeFed(f)) return false;
                controller.StartFeedingFishAt(f, feedingDuration);
                return true;
            }
        }
        return false;
    }

    // --- Debug keyboard handlers ---
    // In Cocos these were onKeyDown events. In Unity, wire via Input or
    // dedicated debug UI. The methods are kept for parity.

    public void DebugAddRandomFish()
    {
        var randomFish = GetRandomFish();
        SpawnFish(randomFish, RandomRenderer(randomFish));
        LogManager.Log($"Add random fish: {randomFish}");
    }

    public void DebugAddFish(FishName fishName)
    {
        SpawnFish(fishName, RandomRenderer(fishName));
        LogManager.Log($"Add {fishName}");
    }

    public void DebugRemoveFish(FishName fishName)
    {
        RemoveFish(fishName);
        LogManager.Log($"Remove {fishName}");
    }

    private FishRendererData RandomRenderer(FishName fishName)
    {
        return new FishRendererData
        {
            type = (int)fishName + 1,
            fin = Mathf.FloorToInt(Random.Range(0f, 6f)) + 1,
            tail = Mathf.FloorToInt(Random.Range(0f, 6f)) + 1,
            animation = null,
            rarity = 1,
        };
    }

    private FishName GetRandomFish()
    {
        var fishValues = (FishName[])Enum.GetValues(typeof(FishName));
        int randomIndex = Mathf.FloorToInt(Random.Range(0f, 1f) * fishValues.Length);
        randomIndex = Mathf.Min(randomIndex, fishValues.Length - 1);
        return fishValues[randomIndex];
    }

    // --- Debug overlays ---

    /// <summary>
    /// Show/hide every live fish currently in the given band, and remember the
    /// choice so newly-spawned or band-re-rolled fish inherit it via
    /// FishBandController.ApplyBand. Uses opacity (not active) so steering keeps
    /// running for hidden fish.
    /// </summary>
    public void SetFishBandVisible(int band, bool visible)
    {
        bandVisibility[band] = visible;
        foreach (var layerInfo in layerControllers)
        {
            if (layerInfo.controller == null) continue;
            foreach (var view in layerInfo.controller.GetAllFishViews())
            {
                var comp = view as MonoBehaviour;
                if (!comp || !comp.gameObject) continue;
                var bandCtrl = comp.GetComponent<FishBandController>();
                if (bandCtrl && bandCtrl.GetCurrentBand() == band)
                {
                    foreach (var r in comp.GetComponentsInChildren<Renderer>())
                        r.enabled = visible;
                }
            }
        }
    }
}
