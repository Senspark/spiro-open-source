using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class RepulsionAnchor
{
    public string Id { get; }
    public Vector2 Pos { get; }

    public RepulsionAnchor(string id, Vector2 pos)
    {
        Id = id;
        Pos = pos;
    }
}

public static class RepulsionAnchorRegistry
{
    private static readonly Dictionary<string, RepulsionAnchor> Entries = new();
    private static readonly List<Action> Listeners = new();

    public static void Register(string id, Vector2 worldLayerLocal)
    {
        Entries[id] = new RepulsionAnchor(id, worldLayerLocal);
        Notify();
    }

    public static void Unregister(string id)
    {
        if (Entries.Remove(id)) Notify();
    }

    public static void Clear()
    {
        if (Entries.Count == 0) return;
        Entries.Clear();
        Notify();
    }

    public static IReadOnlyList<RepulsionAnchor> GetAll()
    {
        return Entries.Values.ToList();
    }

    public static Action OnChange(Action fn)
    {
        Listeners.Add(fn);
        return () => Listeners.Remove(fn);
    }

    private static void Notify()
    {
        foreach (var fn in Listeners.ToArray())
        {
            try { fn(); }
            catch (Exception e) { LogManager.LogError(e.Message); }
        }
    }
}
