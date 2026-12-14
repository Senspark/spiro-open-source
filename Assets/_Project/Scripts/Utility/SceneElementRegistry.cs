using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class SceneElement
{
    public string Id { get; }
    public Vector2 Pos { get; }

    public SceneElement(string id, Vector2 pos)
    {
        Id = id;
        Pos = pos;
    }
}

public static class SceneElementRegistry
{
    private static readonly Dictionary<string, SceneElement> Entries = new();

    public static void Register(string id, Vector2 worldLayerLocal)
    {
        Entries[id] = new SceneElement(id, worldLayerLocal);
    }

    public static void Unregister(string id)
    {
        Entries.Remove(id);
    }

    public static void Clear()
    {
        Entries.Clear();
    }

    public static IReadOnlyList<SceneElement> GetAll()
    {
        return Entries.Values.ToList();
    }
}
