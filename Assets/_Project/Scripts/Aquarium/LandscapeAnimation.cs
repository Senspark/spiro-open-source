using System.Collections.Generic;
using UnityEngine;

public class LandscapeAnimation : MonoBehaviour
{
    [SerializeField] private Transform creatureNode;

    private GameObject currentCreatureInstance;
    private ICustomAnimation customAnimation;

    private static readonly List<LandscapeAnimation> activeInstances = new();
    public static IReadOnlyList<LandscapeAnimation> GetActiveInstances() => activeInstances;

    void Awake()
    {
        if (creatureNode)
            creatureNode.gameObject.SetActive(false);

        // Find or add ICustomAnimation. Don't call Play() here —
        // SkeletonAnimation.Awake() may not have run yet.
        customAnimation = GetComponent<ICustomAnimation>();
        if (customAnimation == null)
            customAnimation = gameObject.AddComponent<NormalLoopAnimation>();

        activeInstances.Add(this);
    }

    public void Play()
    {
        customAnimation?.Play();
    }

    public void Stop()
    {
        customAnimation?.Stop();
    }

    public void EnableCreatures(string path, bool useAnimation = false)
    {
        TeardownCreature();

        if (string.IsNullOrEmpty(path))
        {
            if (creatureNode) creatureNode.gameObject.SetActive(false);
            return;
        }

        var creaturePrefab = MeditationManager.Instance.GetCreatureAnimation(path);
        if (!creaturePrefab)
        {
            LogManager.LogWarning($"Creature prefab not found for path: {path}");
            return;
        }

        var creatureInstance = Instantiate(creaturePrefab, creatureNode);
        if (creatureInstance)
        {
            // creatureInstance.GetComponent<Transform>().SetParent(creatureNode);
            // WorldLayerProvider.AttachPreservingWorldPos(creatureInstance.transform, creatureNode);
            var worldPos = (Vector2)creatureInstance.transform.position;
            var creatureLocal = WorldLayerProvider.WorldToLocal(creatureInstance.transform.position);
            int zIndex = ZIndexConfig.GetZIndexCreature(creatureLocal.y);
            ZIndexConfig.ApplySortingOrder(creatureInstance, zIndex);
            currentCreatureInstance = creatureInstance;

            LogManager.Log($"[Creature] path={path} worldPos=({worldPos.x:F2},{worldPos.y:F2}) " +
                      $"creatureLocal=({creatureLocal.x:F2},{creatureLocal.y:F2}) " +
                      $"localPos=({creatureInstance.transform.localPosition.x:F2},{creatureInstance.transform.localPosition.y:F2}) " +
                      $"parent={creatureInstance.transform.parent?.name ?? "null"}");

            // Register repulsion anchor in WorldLayer-local space
            RepulsionAnchorRegistry.Register(
                creatureInstance.GetInstanceID().ToString(),
                creatureLocal
            );

            // Play/stop creature animation
            var creatureAnim = creatureInstance.GetComponent<CreatureAnimation>();
            if (creatureAnim)
            {
                if (useAnimation) creatureAnim.Play();
                else creatureAnim.Stop();
            }

            if (creatureNode) creatureNode.gameObject.SetActive(true);
        }
    }

    private void TeardownCreature()
    {
        if (currentCreatureInstance)
        {
            RepulsionAnchorRegistry.Unregister(currentCreatureInstance.GetInstanceID().ToString());
            Destroy(currentCreatureInstance);
            currentCreatureInstance = null;
        }
    }

    void OnDestroy()
    {
        TeardownCreature();
        activeInstances.Remove(this);
    }
}
