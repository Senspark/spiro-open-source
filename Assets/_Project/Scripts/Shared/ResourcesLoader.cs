using UnityEngine;

namespace Spiro.Shared
{
    // Single choke point for every Resources.Load* call in the project.
    // Never call Resources.* directly elsewhere — add a path to ResourcesPath and
    // route the load through here. See docs/resources_loading.md.
    public static class ResourcesLoader
    {
        // Generic pass-throughs, for callers that don't fit a typed helper below.
        public static T Load<T>(string path) where T : Object => Resources.Load<T>(path);
        public static T[] LoadAll<T>(string path) where T : Object => Resources.LoadAll<T>(path);
        public static TextAsset LoadText(string path) => Resources.Load<TextAsset>(path);

        // Loads a Sprite from Resources, falling back to creating one from Texture2D if no Sprite asset exists at that path.
        public static Sprite LoadSprite(string path)
        {
            var s = Resources.Load<Sprite>(path);
            if (s != null) return s;
            var t = Resources.Load<Texture2D>(path);
            if (t != null) return Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f));
            return null;
        }

        // Loads the display sprite for a fish item using a rarity-aware fallback chain ending at a generic fish icon.
        public static Sprite LoadFishSprite(string name, string rarity)
        {
            int basicIdx = name switch
            {
                "fish1" => 1, "fish2" => 2, "fish3" => 3,
                "fish4" => 4, "fish5" => 5, "fish6" => 6,
                _       => 0
            };

            Sprite spr = null;
            if (basicIdx > 0)
                spr = Resources.Load<Sprite>(ResourcesPath.Fish.Full(basicIdx));
            if (spr == null && (rarity == "epic" || rarity == "legend" || rarity == "super_legend"))
                spr = Resources.Load<Sprite>(ResourcesPath.Fish.Rarity(rarity, name));
            if (spr == null) spr = Resources.Load<Sprite>(ResourcesPath.Fish.Anim(name));
            if (spr == null) spr = Resources.Load<Sprite>(ResourcesPath.Fish.Named(name));
            if (spr == null) spr = Resources.Load<Sprite>(ResourcesPath.Icon.Fish);
            return spr;
        }

        // Loads the display sprite for a landscape item using a rarity-aware fallback chain ending at a generic landscape icon.
        public static Sprite LoadLandscapeSprite(string name, string rarity)
        {
            Sprite spr = null;
            if (rarity == "legend" || rarity == "super_legend")
                spr = Resources.Load<Sprite>(ResourcesPath.Landscape.Rarity(rarity, name));
            if (spr == null) spr = Resources.Load<Sprite>(ResourcesPath.Landscape.Named(name));
            if (spr == null) spr = Resources.Load<Sprite>(ResourcesPath.Icon.Landscape);
            return spr;
        }

        // Loads the display sprite for a fish or landscape decoration item.
        public static Sprite LoadDecorSprite(string name, string rarity, bool isFish) =>
            isFish ? LoadFishSprite(name, rarity) : LoadLandscapeSprite(name, rarity);

        // Loads a prefab GameObject from Resources.
        public static GameObject LoadPrefab(string path) => Resources.Load<GameObject>(path);

        // Loads an AudioClip from Resources.
        public static AudioClip LoadAudio(string path) => Resources.Load<AudioClip>(path);
    }
}
