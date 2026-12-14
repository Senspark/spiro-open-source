using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// Soft ocean-current reveal for the aquarium screens.
//  1. Freeze one snapshot of the CURRENT frame (grabs the composited backbuffer into a RenderTexture).
//  2. The overlay shows the snapshot (identical to the live view, so nothing visibly changes), then
//     onSwitchScene fires: clear / re-instantiate / activate the NEW scene underneath. The player cannot see it.
//  3. The circular wave edge sweeps across, erasing the snapshot and revealing the live new scene.
//
// The snapshot is taken with ScreenCapture.CaptureScreenshotIntoRenderTexture (the final composited
// frame), NOT by rendering a camera into a RenderTexture. The aquarium gameplay lives on a
// Screen Space - Overlay canvas (GamePlay_Canvas), which is composited AFTER camera render and is
// invisible to a camera->RenderTexture capture — that path only saw the camera's solid clear color,
// so the frozen snapshot came out as a flat blue screen on device. Capturing the backbuffer includes
// the overlay canvases and never touches any camera's targetTexture.
public class OceanWaveTransition : MonoBehaviour
{
    [Serializable] public class IntEvent : UnityEvent<int> { }

    [Header("Wave overlay (full-screen UI Image using the UI/OceanWaveTransition material)")]
    [SerializeField] Graphic waveOverlay;

    [SerializeField, Range(0.25f, 1f)] float snapshotScale = 1f;   // lower = less memory, softer old scene

    [Tooltip("The backbuffer capture is top-origin on D3D/Metal/Vulkan and bottom-origin on GLES, so " +
             "the snapshot is flipped V by default only where SystemInfo.graphicsUVStartsAtTop is true. " +
             "Tick this if the snapshot still shows upside-down on a given device to invert that choice.")]
    [SerializeField] bool invertSnapshotFlip;

    [Header("Timing / motion")]
    [SerializeField] float duration = 1.5f;                         // seconds
    [SerializeField, Range(0f, 0.3f)] float oldSceneSlide = 0.1f;   // old scene drifts away by this fraction of screen width
    [SerializeField] AnimationCurve ease = AnimationCurve.EaseInOut(0, 0, 1, 1);

    [Header("Scene switching")]
    [Tooltip("Called while the screen is covered by the frozen snapshot. dir: +1 = Next, -1 = Back. Clear / instantiate / SetActive the new scene here.")]
    public IntEvent onSwitchScene;
    [Tooltip("Optional: assign from code for async loading. The wave waits for it to finish.")]
    public Func<int, IEnumerator> switchRoutine;
    public UnityEvent onFinished;

    public bool IsPlaying { get; private set; }

    // Runtime (cheat) override for the sweep duration in seconds. Static so it survives the live
    // Instance being re-created and so cheats can set it without a scene reference. Null = use the
    // serialized `duration` authored in the Inspector.
    static float? _durationOverride;

    /// <summary>Cheat hook: override the sweep duration (seconds). Clamped to a sane minimum.</summary>
    public static void SetDurationOverride(float seconds) => _durationOverride = Mathf.Max(0.05f, seconds);

    /// <summary>The duration a cheat last set, or null if none — lets the cheat UI show the current value.</summary>
    public static float? DurationOverride => _durationOverride;

    /// <summary>
    /// The live overlay instance (lives in the persistent MainScene, not in the runtime-loaded screen
    /// prefabs, so those prefabs resolve it through here instead of a serialized cross-scene reference).
    /// </summary>
    public static OceanWaveTransition Instance { get; private set; }

    static readonly int ProgressId  = Shader.PropertyToID("_Progress");
    static readonly int DirectionId = Shader.PropertyToID("_Direction");
    static readonly int AspectId    = Shader.PropertyToID("_AspectY");
    static readonly int SnapTexId   = Shader.PropertyToID("_SnapTex");
    static readonly int SnapOnId    = Shader.PropertyToID("_SnapOn");
    static readonly int SnapOffId   = Shader.PropertyToID("_SnapOffset");
    static readonly int SnapFlipId  = Shader.PropertyToID("_SnapFlipY");

    Material mat;
    RenderTexture snapshot;

    void Awake()
    {
        Instance = this;
        mat = Instantiate(waveOverlay.material);      // per-instance copy
        waveOverlay.material = mat;
        waveOverlay.raycastTarget = false;            // pass taps through while idle; blocked only during a sweep
        waveOverlay.enabled = false;
        mat.SetFloat(SnapOnId, 0f);
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        ReleaseSnapshot();
    }

    public void Next() => Play(+1);   // wave left -> right
    public void Back() => Play(-1);   // wave right -> left

    void Play(int dir)
    {
        if (!IsPlaying) StartCoroutine(Run(dir));
    }

    IEnumerator Run(int dir)
    {
        IsPlaying = true;

        // 1) Freeze the CURRENT frame — the composited backbuffer, so the Screen Space - Overlay
        //    aquarium canvas is included (a camera->RenderTexture render would miss it and capture
        //    only the camera's blue clear color). The capture resolves at end of frame, so wait for
        //    it before showing the overlay.
        int w = Mathf.Max(16, Mathf.RoundToInt(Screen.width * snapshotScale));
        int h = Mathf.Max(16, Mathf.RoundToInt(Screen.height * snapshotScale));
        snapshot = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
        snapshot.Create();
#if UNITY_EDITOR
        // In the Editor, ScreenCapture captures the backbuffer of whichever window has focus.
        // If the Scene view is focused you get the Scene view, not the game. Focus the Game view
        // so the snapshot matches what a build captures. (No-op/irrelevant on device.)
        FocusGameViewInEditor();
#endif
        ScreenCapture.CaptureScreenshotIntoRenderTexture(snapshot);
        yield return new WaitForEndOfFrame();

        mat.SetTexture(SnapTexId, snapshot);
        mat.SetFloat(SnapOnId, 1f);
        mat.SetFloat(SnapOffId, 0f);
        mat.SetFloat(DirectionId, dir);
        mat.SetFloat(AspectId, (float)Screen.height / Screen.width);
        mat.SetFloat(ProgressId, 0f);
        // The backbuffer grab is top-origin on graphics APIs where UVs start at the top (D3D, Metal,
        // Vulkan) and bottom-origin on GLES; flip V when sampling so the snapshot is always upright.
        bool flipY = SystemInfo.graphicsUVStartsAtTop ^ invertSnapshotFlip;
        mat.SetFloat(SnapFlipId, flipY ? 1f : 0f);
        waveOverlay.raycastTarget = true;    // swallow uGUI taps while the screen is covered
        waveOverlay.enabled = true;

        yield return null;   // let the snapshot draw for one frame BEFORE touching the scene

        // 2) Switch the real scene underneath (hidden by the snapshot). Heavy spawning happens here.
        onSwitchScene?.Invoke(dir);
        if (switchRoutine != null) yield return StartCoroutine(switchRoutine(dir));
        yield return null;   // let the new scene render at least one frame

        // 3) Sweep: the wave erases the snapshot and reveals the new scene.
        float dur = _durationOverride ?? duration;
        for (float t = 0; t < 1f; t += Mathf.Min(Time.unscaledDeltaTime, 0.05f) / dur)
        {
            float p = ease.Evaluate(t);
            mat.SetFloat(ProgressId, p);
            mat.SetFloat(SnapOffId, dir * oldSceneSlide * p);   // old scene drifts away (Next: left, Back: right)
            yield return null;
        }

        mat.SetFloat(ProgressId, 1f);
        mat.SetFloat(SnapOnId, 0f);
        waveOverlay.enabled = false;
        waveOverlay.raycastTarget = false;   // restore pass-through when idle
        ReleaseSnapshot();
        IsPlaying = false;
        onFinished?.Invoke();
    }

#if UNITY_EDITOR
    // Focus the Game view window so ScreenCapture reads the game backbuffer, not the Scene view.
    // GameView is an internal Editor type, so reach it by name via reflection.
    static void FocusGameViewInEditor()
    {
        var gameViewType = typeof(UnityEditor.EditorWindow).Assembly.GetType("UnityEditor.GameView");
        if (gameViewType == null) return;
        var window = UnityEditor.EditorWindow.GetWindow(gameViewType, false, null, false);
        if (window != null) window.Focus();
    }
#endif

    void ReleaseSnapshot()
    {
        if (snapshot == null) return;
        if (mat != null) mat.SetTexture(SnapTexId, null);
        snapshot.Release();
        Destroy(snapshot);
        snapshot = null;
    }
}
