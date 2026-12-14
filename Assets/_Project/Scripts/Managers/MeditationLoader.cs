using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Cysharp.Threading.Tasks;
using Spiro.Shared;

public class MeditationLoader
{
    private static MeditationLoader _instance;
    public static MeditationLoader Instance => _instance ??= new MeditationLoader();

    // Rarity paths
    private const string RARITY_NORMAL = "normal";
    private const string RARITY_EPIC = "epic";
    private const string RARITY_LEGEND = "legend";
    private const string RARITY_SUPER_LEGEND = "super_legend";

    // Defaults
    private const int DEFAULT_TYPE = 1;
    private const int DEFAULT_FIN = 1;
    private const int DEFAULT_TAIL = 1;

    public FishSpriteData GetFishBodyPart(FishInputData inputData)
    {
        int type = (inputData.type < 1 || inputData.type > 6) ? DEFAULT_TYPE : inputData.type;
        int fin = (inputData.fin < 1 || inputData.fin > 6) ? DEFAULT_FIN : inputData.fin;
        int tail = (inputData.tail < 1 || inputData.tail > 6) ? DEFAULT_TAIL : inputData.tail;

        var baseSprite = ResourcesLoader.LoadSprite(ResourcesPath.Meditation.FishBase(type));
        var finSprite = ResourcesLoader.LoadSprite(ResourcesPath.Meditation.FishFin(type, fin));
        var tailSprite = ResourcesLoader.LoadSprite(ResourcesPath.Meditation.FishTail(type, tail));

        if (baseSprite && finSprite && tailSprite)
            return new FishSpriteData { Base = baseSprite, Fin = finSprite, Tail = tailSprite };

        LogManager.LogWarning($"Failed to load fish parts (type={type}), trying fallback (type=1)");
        return GetFishBodyPartFallback();
    }

    public Sprite GetFishSprite(FishInputData inputData)
    {
        int type = (inputData.type < 1 || inputData.type > 6) ? DEFAULT_TYPE : inputData.type;
        string fullPath;

        if (!string.IsNullOrEmpty(inputData.animation))
        {
            fullPath = ResourcesPath.Fish.CellRarity(GetRarityPath(inputData.rarity), inputData.animation);
        }
        else
        {
            fullPath = ResourcesPath.Fish.CellFull(type);
        }

        var sprite = ResourcesLoader.LoadSprite(fullPath);
        if (sprite) return sprite;

        // Fallback chain
        if (!string.IsNullOrEmpty(inputData.animation))
        {
            string typeFallback = ResourcesPath.Fish.CellFull(type);
            sprite = ResourcesLoader.LoadSprite(typeFallback);
            if (sprite) return sprite;
        }

        if (type != DEFAULT_TYPE)
        {
            string defaultFallback = ResourcesPath.Fish.CellFull(DEFAULT_TYPE);
            sprite = ResourcesLoader.LoadSprite(defaultFallback);
            if (sprite) return sprite;
        }

        LogManager.LogError($"Failed to load fish sprite for type={type}");
        return null;
    }

    public List<FishBoidSetting2> GetAllFishSettings()
    {
        string[] rarityPaths = { RARITY_NORMAL, RARITY_EPIC, RARITY_LEGEND, RARITY_SUPER_LEGEND };
        var result = new List<FishBoidSetting2>();

        foreach (string rarity in rarityPaths)
        {
            string path = ResourcesPath.Meditation.FishSettingsRoot(rarity);
            var assets = ResourcesLoader.LoadAll<FishBoidSetting2>(path);
            LogManager.Log($"Loaded {assets.Length} FishBoidSetting2 assets from {path}");
            result.AddRange(assets);
        }

        LogManager.Log($"Total loaded {result.Count} fish settings");
        return result;
    }

    /// <summary>
    /// Same as <see cref="GetAllFishSettings"/> but yields a frame between each rarity folder.
    /// Boot path only: a single `Resources.LoadAll` over all four folders costs ~1s on device,
    /// which is one frozen frame and a visibly stuttering loading spinner. One folder per frame
    /// keeps each frame short enough for the spinner to keep turning. See docs/boot_sequence.md.
    /// </summary>
    public async UniTask<List<FishBoidSetting2>> GetAllFishSettingsAsync()
    {
        string[] rarityPaths = { RARITY_NORMAL, RARITY_EPIC, RARITY_LEGEND, RARITY_SUPER_LEGEND };
        var result = new List<FishBoidSetting2>();

        foreach (string rarity in rarityPaths)
        {
            string path = ResourcesPath.Meditation.FishSettingsRoot(rarity);
            var assets = ResourcesLoader.LoadAll<FishBoidSetting2>(path);
            LogManager.Log($"Loaded {assets.Length} FishBoidSetting2 assets from {path}");
            result.AddRange(assets);
            await UniTask.Yield();
        }

        LogManager.Log($"Total loaded {result.Count} fish settings");
        return result;
    }

    public List<GameObject> GetAllLandscapeSettings()
    {
        string[] rarityPaths = { RARITY_NORMAL, RARITY_LEGEND, RARITY_SUPER_LEGEND };
        var result = new List<GameObject>();

        foreach (string rarity in rarityPaths)
        {
            string path = ResourcesPath.Meditation.LandscapesRoot(rarity);
            var prefabs = ResourcesLoader.LoadAll<GameObject>(path);
            var valid = prefabs.Where(p => p.GetComponent<LandscapeAnimation>()).ToList();
            LogManager.Log($"Loaded {valid.Count} valid prefabs with LandscapeAnimation from {path}");
            result.AddRange(valid);
        }

        LogManager.Log($"Total loaded {result.Count} landscape settings");
        return result;
    }

    /// <summary>
    /// Frame-sliced twin of <see cref="GetAllLandscapeSettings"/> — see
    /// <see cref="GetAllFishSettingsAsync"/> for why the boot path needs this.
    /// </summary>
    public async UniTask<List<GameObject>> GetAllLandscapeSettingsAsync()
    {
        string[] rarityPaths = { RARITY_NORMAL, RARITY_LEGEND, RARITY_SUPER_LEGEND };
        var result = new List<GameObject>();

        foreach (string rarity in rarityPaths)
        {
            string path = ResourcesPath.Meditation.LandscapesRoot(rarity);
            var prefabs = ResourcesLoader.LoadAll<GameObject>(path);
            var valid = prefabs.Where(p => p.GetComponent<LandscapeAnimation>()).ToList();
            LogManager.Log($"Loaded {valid.Count} valid prefabs with LandscapeAnimation from {path}");
            result.AddRange(valid);
            await UniTask.Yield();
        }

        LogManager.Log($"Total loaded {result.Count} landscape settings");
        return result;
    }

    public List<GameObject> GetAllCreatureSettings()
    {
        var prefabs = ResourcesLoader.LoadAll<GameObject>(ResourcesPath.Meditation.CreaturesRoot);
        var valid = prefabs.Where(p => p.GetComponent<CreatureAnimation>()).ToList();
        LogManager.Log($"Loaded {valid.Count} valid creature prefabs");
        return valid;
    }

    public Sprite GetLandscapeSprite(string name, int rarity = 0)
    {
        string rarityPath = GetRarityPathForLandscape(rarity);
        string path = ResourcesPath.Landscape.CellRarity(rarityPath, name);

        var sprite = ResourcesLoader.LoadSprite(path);
        if (sprite) return sprite;

        if (rarityPath != RARITY_NORMAL)
        {
            string fallbackPath = ResourcesPath.Landscape.CellRarity(RARITY_NORMAL, name);
            sprite = ResourcesLoader.LoadSprite(fallbackPath);
            if (sprite) return sprite;
        }

        LogManager.LogError($"Failed to load landscape sprite: {name}");
        return null;
    }

    public Sprite GetCreatureSprite(string name)
    {
        string path = ResourcesPath.Creature.Plain(name);
        var sprite = ResourcesLoader.LoadSprite(path);
        if (!sprite) LogManager.LogError($"Failed to load creature sprite: {name}");
        return sprite;
    }

    public Sprite LoadBackgroundFirstFrame(string animationPath)
    {
        string fullPath = ResourcesPath.Meditation.BackgroundFrame(animationPath);
        var sprite = ResourcesLoader.LoadSprite(fullPath);
        if (!sprite) LogManager.LogWarning($"No background frame found at: {fullPath}");
        return sprite;
    }

    public Dictionary<string, Sprite> LoadAllBackgroundThumbnails(List<string> animationPaths)
    {
        var result = new Dictionary<string, Sprite>();

        foreach (string animationPath in animationPaths)
        {
            var sprite = LoadBackgroundFirstFrame(animationPath);
            if (sprite)
                result[animationPath] = sprite;
        }

        LogManager.Log($"Loaded {result.Count} background thumbnails out of {animationPaths.Count}");
        return result;
    }

    // ─── Private helpers ─────────────────────────────────────────────────────

    private FishSpriteData GetFishBodyPartFallback()
    {
        return new FishSpriteData
        {
            Base = ResourcesLoader.LoadSprite(ResourcesPath.Meditation.FishBase(DEFAULT_TYPE)),
            Fin = ResourcesLoader.LoadSprite(ResourcesPath.Meditation.FishFin(DEFAULT_TYPE, DEFAULT_FIN)),
            Tail = ResourcesLoader.LoadSprite(ResourcesPath.Meditation.FishTail(DEFAULT_TYPE, DEFAULT_TAIL)),
        };
    }

    private string GetRarityPath(int rarity) => rarity switch
    {
        4 => RARITY_EPIC,
        5 => RARITY_LEGEND,
        6 => RARITY_SUPER_LEGEND,
        _ => RARITY_EPIC,
    };

    private string GetRarityPathForLandscape(int rarity) => rarity switch
    {
        5 => RARITY_LEGEND,
        6 => RARITY_SUPER_LEGEND,
        _ => RARITY_NORMAL,
    };
}
