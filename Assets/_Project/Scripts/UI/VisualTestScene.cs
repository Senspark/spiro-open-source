using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Scene controller for VisualTest.unity.
/// Creates scene infrastructure, orchestrates the full boot sequence
/// (preload → pedestal → landscapes → fish), and cleans up on exit.
/// </summary>
public class VisualTestScene : MonoBehaviour
{
    [SerializeField] private PedestalManager pedestalManager;
    // Now a persistent global service (created by LoadingSceneManager) rather than a
    // scene-embedded Inspector reference.
    private static FishBoidManager fishBoidManager => FishBoidManager.Instance;

    [SerializeField, Tooltip("Total fish to spawn across all layers.")]
    private int totalFishCount = 20;

    void Awake()
    {
        fishBoidManager?.LeaveScene();
        CreateSceneInfrastructure();
    }

    void Start()
    {
        Bootstrap().Forget();
    }

    void Update()
    {
        var pointer = Pointer.current;
        if (pointer != null && pointer.press.wasPressedThisFrame && fishBoidManager)
        {
            var cam = Camera.main;
            if (!cam) return;
            Vector3 mousePos = pointer.position.ReadValue();
            mousePos.z = -cam.transform.position.z;
            var worldPos = (Vector2)cam.ScreenToWorldPoint(mousePos);
            fishBoidManager.SetTargetForAllFish(worldPos, true);
        }
    }

    void OnDestroy()
    {
        RepulsionAnchorRegistry.Clear();
        SceneElementRegistry.Clear();
        FishBandRerollManager.Clear();
        FishLayerRegistry.Clear();
        WorldLayerProvider.Reset();
        CameraBounds.Reset();
    }

    private void CreateSceneInfrastructure()
    {
        // WorldLayer is a plain Transform at world origin — fish are
        // SpriteRenderers in world space, not UI under Canvas.
        var worldLayerGO = new GameObject("WorldLayer");
        worldLayerGO.transform.position = Vector3.zero;
        WorldLayerProvider.Set(worldLayerGO.transform);
    }

    private async UniTaskVoid Bootstrap()
    {
        if (!pedestalManager || !fishBoidManager)
        {
            LogManager.LogError("VisualTestScene: required references missing in Inspector.");
            return;
        }

        PositionCamera();

        DataManager.Instance.Initialize();
        MeditationManager.Instance.PreloadAll();
        await UniTask.Yield();

        CreateBackground();
        SpawnPedestalGroup();
        await UniTask.Yield();
        LogPedestalPositions();
        SpawnLandscapesOnEverySlot();

        fishBoidManager.EnterScene();
        await UniTask.Yield();

        SpawnFishPopulation();
    }

    private void PositionCamera()
    {
        var cam = Camera.main;
        if (!cam) return;

        cam.transform.position = new Vector3(0f, 0f, -10f);
        cam.orthographicSize = 9.6f; // half world height: 1920 / 100 / 2
        CameraBounds.Initialize(cam);
    }

    private void LogPedestalPositions()
    {
        int count = pedestalManager.GetPedestalCount();
        LogManager.Log($"=== PEDESTAL POSITIONS ({count} slots) ===");
        for (int i = 0; i < count; i++)
        {
            var decor = pedestalManager.GetPedestalDecorPosition(i);
            if (decor)
            {
                var worldPos = decor.position;
                var localPos = decor.localPosition;
                string parentName = decor.parent ? decor.parent.name : "none";
                LogManager.Log($"  [{i}] {parentName}/{decor.name}: local=({localPos.x:F2},{localPos.y:F2}) world=({worldPos.x:F2},{worldPos.y:F2})");
            }
        }
        LogManager.Log("=== END PEDESTAL POSITIONS ===");
    }

    private void CreateBackground()
    {
        var cam = Camera.main;
        if (!cam) return;

        // Disable first so OnEnable doesn't fire before sprite is wired.
        var bgGO = new GameObject("Background");
        bgGO.SetActive(false);
        bgGO.transform.position = Vector3.zero;

        var sr = bgGO.AddComponent<SpriteRenderer>();
        sr.sortingOrder = ZIndexConfig.BACKGROUND_IMAGE;

        var bgAnim = bgGO.AddComponent<BackgroundAnimation>();
        bgAnim.SetSpriteRenderer(sr);

        // Now enable — OnEnable→PlayBackground runs with sprite wired.
        bgGO.SetActive(true);
    }

    private void SpawnPedestalGroup()
    {
        var (rarity, id) = pedestalManager.FindLargestGroup();
        pedestalManager.SpawnPedestal(rarity, id);
    }

    private void SpawnLandscapesOnEverySlot()
    {
        var landscapes = MeditationManager.Instance.GetLandscapeSettings();
        var creatures = MeditationManager.Instance.GetCreatureSettings();
        if (landscapes.Count == 0)
        {
            LogManager.LogWarning("VisualTestScene: no landscape prefabs loaded.");
            return;
        }

        int slotCount = pedestalManager.GetPedestalCount();
        for (int i = 0; i < slotCount; i++)
        {
            var prefab = landscapes[Random.Range(0, landscapes.Count)];
            string creatureName = creatures.Count > 0 ? creatures[Random.Range(0, creatures.Count)].name : null;
            SpawnLandscapeAt(prefab, i, creatureName);
        }
    }

    private void SpawnLandscapeAt(GameObject prefab, int pedestalPos, string creatureName)
    {
        if (!prefab) return;
        var landscape = Instantiate(prefab);
        var anchor = pedestalManager.GetPedestalDecorPosition(pedestalPos);
        WorldLayerProvider.AttachPreservingWorldPos(landscape.transform, anchor);

        Vector2 worldPos = landscape.transform.position;
        var local = WorldLayerProvider.WorldToLocal(worldPos);
        int zIndex = ZIndexConfig.GetZIndexLandscape(local.y);
        ZIndexConfig.ApplySortingOrder(landscape, zIndex);
        landscape.name = prefab.name;
        SceneElementRegistry.Register(landscape.GetInstanceID().ToString(), local);

        var animation = landscape.GetComponent<LandscapeAnimation>();
        if (animation)
        {
            animation.Play();
            if (!string.IsNullOrEmpty(creatureName))
                animation.EnableCreatures(creatureName, true);
        }
    }

    private void SpawnFishPopulation()
    {
        var types = fishBoidManager.GetAvailableFishTypes();
        if (types.Count == 0)
        {
            LogManager.LogWarning("VisualTestScene: no fish types available.");
            return;
        }

        for (int i = 0; i < totalFishCount; i++)
        {
            var t = types[Random.Range(0, types.Count)];
            fishBoidManager.SpawnFish(t);
        }
    }
}
