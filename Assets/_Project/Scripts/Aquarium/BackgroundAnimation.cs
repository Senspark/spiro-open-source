using System.Collections.Generic;
using Spiro.Shared;
using UnityEngine;
using Utilities;

[RequireComponent(typeof(SpriteWaveShaderEffect))]
public class BackgroundAnimation : MonoBehaviour
{
    public static BackgroundAnimation Instance { get; private set; }

    [SerializeField] private SpriteRenderer sprite;
    [SerializeField] private GameObject fallbackImageNode;

    private SpriteWaveShaderEffect waveEffect;
    private bool scaleDirty;

    // Full background paths ("rarity/backgroundPath") of the currently active fish tanks. Index 0 is
    // always the mainBackground (isBackground) tank — the one loaded by default. The list grows when a
    // tank is activated and shrinks when it is deactivated (rebuilt from the active tanks on each
    // PlayBackground). Exposed for any consumer that wants the other active tanks' backgrounds.
    private readonly List<string> _backgroundPaths = new();
    public IReadOnlyList<string> BackgroundPaths => _backgroundPaths;

    // Which entry of _backgroundPaths is currently displayed. Reset to 0 (the mainBackground) on
    // every rebuild; the meditate-screen swap buttons move it left/right (see SwapBackground).
    private int _backgroundIndex;

    // The index currently displayed. MeditateController reads this after SwapBackground to pick the
    // matching fish tank (from MeditationManager.GetActiveBackgroundTanks) and swap its decor too.
    public int BackgroundIndex => _backgroundIndex;

    public void SetSpriteRenderer(SpriteRenderer sr) => sprite = sr;

    void Awake()
    {
        Instance = this;

        waveEffect = GetComponent<SpriteWaveShaderEffect>();
        ApplySpeed();

        if (fallbackImageNode) fallbackImageNode.SetActive(false);

        EventManager.Instance.On<UpdateThumbnailData>(EventKey.UpdateThumbnail, OnUpdateThumbnail);
        EventManager.Instance.On<bool>(EventKey.ActiveBackground, OnActiveBackground);
        GameModeManager.Instance.OnEffectiveModeChanged += OnGameModeChanged;
        ScenePrefabNavigator.OnSceneChanged += OnSceneChangedHandler;
    }

    void OnDestroy()
    {
        EventManager.Instance.Off<bool>(EventKey.ActiveBackground, OnActiveBackground);
        GameModeManager.Instance.OnEffectiveModeChanged -= OnGameModeChanged;
        ScenePrefabNavigator.OnSceneChanged -= OnSceneChangedHandler;
    }

    private void OnGameModeChanged(GameModeManager.GameMode _)
    {
        ApplySpeed();
    }

    private void OnSceneChangedHandler(string _)
    {
        ApplySpeed();
    }

    private void ApplySpeed()
    {
        float speed = ScenePrefabNavigator.Instance != null && ScenePrefabNavigator.Instance.CurrentScene == "MeditateScene"
            ? GameModeManager.Instance.CurrentBackground.speed
            : 1f;
        float clampedSpeed = Mathf.Clamp(speed, 0.01f, 2f);
        if (waveEffect) waveEffect.SetSpeedMultiplier(clampedSpeed);
    }

    void OnEnable()
    {
        // During initial scene load (before FishTankManager is created by LoadingSceneManager),
        // the background is completely covered by the loading screen UI. Skip loading the
        // fallback "common/c1" 1080x1920 texture here; LoadingSceneManager.LoadTabBarAndNavigateAsync
        // (and gameplay scenes) explicitly call PlayBackground() once user tank data is ready.
        if (Spiro.Inventory.FishTankManager.Instance == null)
            return;

        PlayBackground();
    }

    void Update()
    {
        if (scaleDirty && sprite && sprite.sprite)
        {
            ScaleToFillCamera();
            scaleDirty = false;
        }
    }

    public void PlayBackground()
    {
        var mm = MeditationManager.Instance;
        if (mm == null) return;

        // Keep the active-tank path list in sync (index 0 = mainBackground tank).
        RebuildBackgroundPaths();
        
        if (Spiro.Shared.GameNavigationService.Instance != null && Spiro.Shared.GameNavigationService.Instance.GamePlayIsTutorialV2)
        {
            var setup = Spiro.Shared.GameNavigationService.Instance.TutorialV2Setup;
            if (setup.HasValue && !string.IsNullOrEmpty(setup.Value.backgroundPath))
            {
                ChangeBackgroundByPath(setup.Value.backgroundPath);
                return;
            }
        }

        // Decor preview (meditation-with-decor) overrides the active-tank list.
        if (mm.isDecor && mm.decorFishTank != null)
        {
            SetBackgroundSprite(mm.GetActiveOrDecorBackgroundSprite());
            return;
        }

        // Default: load index 0 — the mainBackground tank. The swap index (managed by
        // SwapBackground) is only reset when the meditate screen is disabled, so it isn't
        // touched here.
        if (_backgroundPaths.Count > 0)
        {
            SetBackgroundSprite(mm.GetBackgroundSprite(_backgroundPaths[0]));
            return;
        }

        // No active tank – fall back to the manager's default.
        SetBackgroundSprite(mm.GetActiveOrDecorBackgroundSprite());
    }

    /// <summary>
    /// Cycle the displayed background to the previous (<paramref name="direction"/> = -1) or next
    /// (+1) active-tank background, wrapping around <see cref="BackgroundPaths"/>. No-op when there
    /// are 0 or 1 active tanks (nothing to swap to). Driven by the meditate-screen swap buttons.
    /// </summary>
    public void SwapBackground(int direction)
    {
        int count = _backgroundPaths.Count;
        if (count <= 1) return; // only the mainBackground – nothing to swap

        VibrationHelper.Vibrate();
        _backgroundIndex = ((_backgroundIndex + direction) % count + count) % count;
        LoadBackgroundAtIndex();
    }

    /// <summary>
    /// Reset the swap index back to the mainBackground (index 0) and re-render it, so a swapped-to
    /// background visibly reverts to the mainBackground. Called when leaving the meditate screen /
    /// returning Home and whenever the active-tank set or chosen background changes.
    /// </summary>
    public void ResetBackgroundIndex()
    {
        _backgroundIndex = 0;
        LoadBackgroundAtIndex();
    }

    private void LoadBackgroundAtIndex()
    {
        var mm = MeditationManager.Instance;
        if (mm == null) return;
        
        if (Spiro.Shared.GameNavigationService.Instance != null && Spiro.Shared.GameNavigationService.Instance.GamePlayIsTutorialV2)
        {
            var setup = Spiro.Shared.GameNavigationService.Instance.TutorialV2Setup;
            if (setup.HasValue && !string.IsNullOrEmpty(setup.Value.backgroundPath))
            {
                ChangeBackgroundByPath(setup.Value.backgroundPath);
                return;
            }
        }

        if (_backgroundIndex < 0 || _backgroundIndex >= _backgroundPaths.Count) return;
        SetBackgroundSprite(mm.GetBackgroundSprite(_backgroundPaths[_backgroundIndex]));
    }

    /// <summary>
    /// Rebuild <see cref="_backgroundPaths"/> from the currently active fish tanks, keeping the
    /// mainBackground (isBackground) tank at index 0. Called on every <see cref="PlayBackground"/>,
    /// which fires whenever a tank is activated, deactivated, or made the background — so the list
    /// gains a path on activate, loses one on deactivate, and always leads with the mainBackground.
    /// </summary>
    public void RebuildBackgroundPaths()
    {
        _backgroundPaths.Clear();
        if (MeditationManager.Instance != null)
            _backgroundPaths.AddRange(MeditationManager.Instance.GetActiveBackgroundPaths());
    }

    public void PlayBackgroundById(int fishTankId)
    {
        SetBackgroundSprite(MeditationManager.Instance.GetBackgroundSpriteById(fishTankId));
    }

    public void ChangeBackgroundByPath(string path)
    {
        SetBackgroundSprite(MeditationLoader.Instance.LoadBackgroundFirstFrame(path));
    }

    private void SetBackgroundSprite(Sprite bgSprite)
    {
        if (!bgSprite)
        {
            LogManager.LogWarning("[BackgroundAnimation] No background sprite found.");
            if (sprite && !sprite.sprite && fallbackImageNode) fallbackImageNode.SetActive(true);
            return;
        }

        if (fallbackImageNode) fallbackImageNode.SetActive(false);

        if (sprite)
        {
            sprite.sprite = bgSprite;
            scaleDirty = true;
        }
    }

    /// <summary>
    /// Scales the SpriteRenderer to fill the camera view.
    /// Reads camera dimensions live — never hardcodes screen size.
    /// </summary>
    private void ScaleToFillCamera()
    {
        if (!sprite || !sprite.sprite) return;
        var cam = Camera.main;
        if (!cam) return;

        float worldHeight = cam.orthographicSize * 2f;
        float worldWidth = worldHeight * cam.aspect;

        var bounds = sprite.sprite.bounds;
        // Stretch independently on each axis so the sprite exactly matches
        // the camera's width and height, with no crop and no letterbox.
        float scaleX = worldWidth / bounds.size.x;
        float scaleY = worldHeight / bounds.size.y;
        transform.localScale = new Vector3(scaleX, scaleY, 1f);
    }

    private void OnUpdateThumbnail(UpdateThumbnailData data)
    {
        LogManager.Log($"[BackgroundAnimation] UpdateThumbnail: {data.name} {data.rarity}");
    }

    private void OnActiveBackground(bool isActive)
    {
        sprite.enabled = isActive;
    }
}
