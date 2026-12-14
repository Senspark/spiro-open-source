using UnityEngine;

/// <summary>
/// Attach to any scene GameObject to control fish-path debug visualization.
/// Toggle "Show Path" in the Inspector to draw bezier paths in the Scene view.
/// </summary>
public class FishPathDebugger : MonoBehaviour
{
    [Header("Fish Path Debug")]
    [Tooltip("Draw bezier paths, control points, and formation slots in the Scene view.")]
    public bool showPath = true;

    private void OnValidate() => FishPathConfig.ShowPathDebug = showPath;
    private void Update()     => FishPathConfig.ShowPathDebug = showPath;
    private void OnDisable()  => FishPathConfig.ShowPathDebug = false;
}
