using System.Collections.Generic;
using Spiro.Shared;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

/// <summary>
/// Canvas-UI counterpart of <see cref="BackgroundAnimation"/>: same active-tank / swap / game-mode
/// logic, but it drives a UI <see cref="Image"/> (not a <see cref="SpriteRenderer"/>) and a
/// <see cref="WaveShaderEffect"/> (the UI-Image waving effect) instead of
/// <see cref="SpriteWaveShaderEffect"/>. Both wave components use the same <c>Custom/UIWaveEffect</c>
/// shader, so the ripple looks identical.
///
/// Sizing: unlike the sprite version — which stretches its transform to fill the orthographic camera
/// (<c>ScaleToFillCamera</c>) — the UI background is sized by its RectTransform (stretch anchors) in
/// the Canvas, so there is no per-frame scaling here.
/// </summary>
[RequireComponent(typeof(WaveShaderEffect))]
public class BackgroundAnimationUI : MonoBehaviour
{
    public static BackgroundAnimationUI Instance { get; private set; }

    [SerializeField] private Image image;
    [SerializeField] private GameObject fallbackImageNode;

    private WaveShaderEffect waveEffect;

    // The background image is stretched to fill its parent, but the parent's bottom is raised to make
    // room for the bottom banner ad — so the image stops short and leaves a gap below it. This
    // resolver reports the banner height (canvas units) and we lower the image's bottom edge by it
    // (offsetMin.y = original - height) so the background extends back down behind the banner and
    // still looks full-screen. Mirrors PopupBannerOffset but in the opposite direction.
    private BannerBottomOffset _bannerOffset;
    private float _imageOriginalBottom;
    private bool _imageOriginalBottomCaptured;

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

    public void SetImage(Image img)
    {
        image = img;
        // New target image: drop the old baseline so the next apply captures this image's design-time
        // bottom, and re-sync so a banner already showing offsets the new image immediately.
        _imageOriginalBottomCaptured = false;
        if (isActiveAndEnabled) BannerOffset.SyncNow();
    }

    void Awake()
    {
        Instance = this;

        waveEffect = GetComponent<WaveShaderEffect>();
        // Make the UI background wave identical to the sprite aquarium background (BackgroundAnimation
        // / SpriteWaveShaderEffect): they share the Custom/UIWaveEffect shader and cover the same
        // screen area, so matching amplitude + frequency (here) and speed (ApplySpeed) makes the motion
        // identical. Without this the UI's larger amplitude / lower frequency read as a faster, bigger
        // wave. SetSpeedMultiplier only drives speed, so amplitude/frequency are copied explicitly here
        // (the prefab's serialized values differ and can't be relied on).
        if (waveEffect)
        {
            waveEffect.SetAmplitude(SpriteWaveShaderEffect.DefaultAmplitude);
            waveEffect.SetFrequency(SpriteWaveShaderEffect.DefaultFrequency);
        }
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
        // Re-show the Image in case a stale ActiveBackground(false) latched it off while this object
        // was inactive (the event fires before the scene prefab is reactivated, and the subscription
        // persists across disable). A scene-embedded background is only visible when its own scene is
        // active, so showing it here is always correct.
        if (image) image.enabled = true;
        PlayBackground();
        BannerOffset.Enable();
    }

    void OnDisable()
    {
        BannerOffset.Disable();
    }

    private BannerBottomOffset BannerOffset => _bannerOffset ??= new BannerBottomOffset(
        scaleFactorProvider: () =>
        {
            var canvas = image != null ? image.canvas : null;
            return canvas != null ? canvas.scaleFactor : 1f;
        },
        applyCanvasHeight: ApplyBannerCanvasHeight,
        logTag: nameof(BackgroundAnimationUI),
        canApply: IsImageStretched);

    // Only act on a vertically stretched image, where offsetMin.y genuinely is the bottom inset.
    private bool IsImageStretched() =>
        image != null &&
        Mathf.Approximately(image.rectTransform.anchorMin.y, 0f) &&
        Mathf.Approximately(image.rectTransform.anchorMax.y, 1f);

    // Lower the image's bottom edge by the banner height (relative to its captured design-time
    // baseline) so the stretched background fills back down behind the banner; 0 restores the
    // baseline.
    private void ApplyBannerCanvasHeight(float canvasHeight)
    {
        if (!IsImageStretched()) return;
        var rt = image.rectTransform;

        if (!_imageOriginalBottomCaptured)
        {
            _imageOriginalBottom = rt.offsetMin.y;
            _imageOriginalBottomCaptured = true;
        }

        var offsetMin = rt.offsetMin;
        offsetMin.y = _imageOriginalBottom - canvasHeight;
        rt.offsetMin = offsetMin;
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
            LogManager.LogWarning("[BackgroundAnimationUI] No background sprite found.");
            if (image && !image.sprite && fallbackImageNode) fallbackImageNode.SetActive(true);
            return;
        }

        if (fallbackImageNode) fallbackImageNode.SetActive(false);

        if (image)
        {
            image.sprite = bgSprite;
            // The RectTransform already fills its parent (stretch anchors), so nothing to scale here
            // — unlike the SpriteRenderer version which must stretch its transform to the camera.
        }
    }

    private void OnUpdateThumbnail(UpdateThumbnailData data)
    {
        LogManager.Log($"[BackgroundAnimationUI] UpdateThumbnail: {data.name} {data.rarity}");
    }

    private void OnActiveBackground(bool isActive)
    {
        if (image) image.enabled = isActive;
    }
}