using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Reserves a unique sortingOrder block per fish so no two fish <b>anywhere in the scene</b> share a
/// sortingOrder. Uniqueness is scene-wide (not per-school) — the z-layout in <see cref="ZIndexConfig"/>
/// is wide enough that every fish gets its own slot, so there is no longer any per-fish z nudge to
/// separate collisions; draw order is governed purely by sortingOrder.
///
/// A fish is placed in its rolled band's range (<see cref="ZIndexConfig.GetBandRange"/>). If that band
/// is fully booked it <b>spills into another band</b> that still has room rather than sharing a layer
/// (its visual depth shifts, but it stays unique). Only if every band is exhausted — which the wide
/// ranges make unreachable in practice — does it log an error and reuse a slot.
/// </summary>
public static class FishLayerRegistry
{
    /// A reserved rendering slot: a sortingOrder unique scene-wide, plus the band it was actually
    /// taken from (differs from the requested band only on spill).
    public readonly struct LayerSlot
    {
        public readonly int sortingOrder;
        public readonly int band;
        public LayerSlot(int sortingOrder, int band)
        {
            this.sortingOrder = sortingOrder;
            this.band = band;
        }
    }

    private class Reservation
    {
        public int start;
        public int length;
    }

    private static readonly Dictionary<Transform, Reservation> reservations = new();
    // Every sortingOrder currently taken by any fish, scene-wide. The bands are disjoint integer
    // ranges (ZIndexConfig), so a single global set enforces uniqueness across all bands and schools.
    private static readonly HashSet<int> used = new();

    // Order to try bands in when the requested one is full: requested first, then the rest, so a
    // fish still gets a unique slot (in a neighbouring depth) instead of sharing a layer.
    private static readonly int[] AllBands = { ZIndexConfig.BAND_BG, ZIndexConfig.BAND_MG, ZIndexConfig.BAND_FG };

    public static LayerSlot Reserve(int band, Transform fish, int length = 1)
    {
        Release(fish); // free this fish's previous block first, so it never blocks its own re-reservation
        length = Mathf.Max(1, length);

        int chosenBand = band;
        int? start = PickFreeBlock(ZIndexConfig.GetBandRange(band), length);
        if (start == null)
        {
            foreach (var other in AllBands)
            {
                if (other == band) continue;
                start = PickFreeBlock(ZIndexConfig.GetBandRange(other), length);
                if (start != null) { chosenBand = other; break; }
            }
        }
        if (start == null)
        {
            start = FallbackBlock(band, length); // every band exhausted — should not happen with wide ranges
            chosenBand = band;
        }

        for (int i = 0; i < length; i++)
            used.Add(start.Value + i);
        reservations[fish] = new Reservation { start = start.Value, length = length };
        return new LayerSlot(start.Value, chosenBand);
    }

    public static void Release(Transform fish)
    {
        if (!reservations.TryGetValue(fish, out var reservation)) return;
        reservations.Remove(fish);
        for (int i = 0; i < reservation.length; i++)
            used.Remove(reservation.start + i);
    }

    public static void Clear()
    {
        reservations.Clear();
        used.Clear();
    }

    // Finds a free block of `length` consecutive sortingOrders inside `range`. Probes from a random
    // offset and returns the first free block, rather than building a candidate list of the whole
    // (now wide) range every call — keeps spawn/reroll allocation-free and fast while still spreading
    // fish across the range. Returns null if the range has no free block of that size.
    private static int? PickFreeBlock((int min, int max) range, int length)
    {
        int span = range.max - length + 1 - range.min + 1;
        if (span <= 0) return null;

        int offset = Random.Range(0, span);
        for (int k = 0; k < span; k++)
        {
            int start = range.min + (offset + k) % span;
            if (IsBlockFree(start, length)) return start;
        }
        return null;
    }

    private static bool IsBlockFree(int start, int length)
    {
        for (int i = 0; i < length; i++)
            if (used.Contains(start + i)) return false;
        return true;
    }

    private static int FallbackBlock(int band, int length)
    {
        LogManager.LogError($"FishLayerRegistry: all fish bands are full (requested band {band}, needed {length}); a fish will share a layer.");
        return ZIndexConfig.GetBandRange(band).min;
    }
}