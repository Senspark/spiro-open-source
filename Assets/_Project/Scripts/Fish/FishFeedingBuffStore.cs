using System;
using System.Collections.Generic;
using Spiro.Shared;

/// <summary>
/// Disk-backed store for the feeding "well fed" size buff, keyed by fish id. Wraps
/// <see cref="FishFeedingBuffSaveData"/> via <see cref="SaveManager"/>. Stacks are stored as absolute
/// expiry times (Unix ms, UTC) so cooldowns keep counting in real time while away — even across an
/// app restart — and are pruned on read. See docs/feeding_scene.md.
///
/// No clock-tamper protection by design: moving the device clock changes the buff, accepted for a
/// cosmetic perk. Writes mark the category dirty (SaveManager.Save); the shared write-behind flushes
/// on app pause/quit, so per-feed feeding never thrashes the disk.
/// </summary>
public static class FishFeedingBuffStore
{
    public const float STACK_MULTIPLIER = 1.1f;
    public const int MAX_STACKS = 3;
    private const long STACK_DURATION_MS = 300_000; // 5 minutes

    private static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static FishFeedingBuffSaveData Data => SaveManager.Get<FishFeedingBuffSaveData>();

    /// <summary>Active (non-expired) stack count for a fish, pruning expired entries in memory.</summary>
    public static int GetActiveCount(int fishId)
    {
        if (fishId < 0) return 0;
        var data = Data;
        if (!data.expiriesByFishId.TryGetValue(fishId, out var list) || list == null) return 0;

        PruneExpired(list);
        if (list.Count == 0)
        {
            data.expiriesByFishId.Remove(fishId);
            return 0;
        }
        return list.Count;
    }

    /// <summary>
    /// Grant one stack (expires 5 minutes from now). At <see cref="MAX_STACKS"/>, refresh the
    /// soonest-to-expire stack instead of adding, so the buff tracks the 3 most recent feeds.
    /// </summary>
    public static void AddStack(int fishId)
    {
        if (fishId < 0) return;
        var data = Data;
        if (!data.expiriesByFishId.TryGetValue(fishId, out var list) || list == null)
        {
            list = new List<long>(MAX_STACKS);
            data.expiriesByFishId[fishId] = list;
        }

        PruneExpired(list);

        long expiry = NowMs + STACK_DURATION_MS;
        if (list.Count >= MAX_STACKS)
        {
            int oldest = 0;
            for (int i = 1; i < list.Count; i++)
                if (list[i] < list[oldest]) oldest = i;
            list[oldest] = expiry;
        }
        else
        {
            list.Add(expiry);
        }

        SaveManager.Save(data);
    }

    /// <summary>
    /// Drop buff data for fish the player no longer owns (sold/fused), so it can never resurface on a
    /// later id reuse. Call on FeedingScene entry with the current set of owned fish ids.
    /// </summary>
    public static void RemoveOrphans(ICollection<int> validFishIds)
    {
        if (validFishIds == null) return;
        var data = Data;
        if (data.expiriesByFishId.Count == 0) return;

        List<int> toRemove = null;
        foreach (var id in data.expiriesByFishId.Keys)
        {
            if (validFishIds.Contains(id)) continue;
            (toRemove ??= new List<int>()).Add(id);
        }
        if (toRemove == null) return;

        foreach (var id in toRemove)
            data.expiriesByFishId.Remove(id);
        SaveManager.Save(data);
    }

    /// <summary>Wipe all stored feeding buffs (used by the "Reset Fish Size" cheat).</summary>
    public static void ClearAll()
    {
        var data = Data;
        if (data.expiriesByFishId.Count == 0) return;
        data.expiriesByFishId.Clear();
        SaveManager.Save(data);
    }

    private static void PruneExpired(List<long> list)
    {
        long now = NowMs;
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i] <= now) list.RemoveAt(i);
    }
}
