using System;
using System.Collections.Generic;
using Spiro.Inventory;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Notification
{
    public static class NotificationDecorTrigger
    {
        public static void CheckAndScheduleDecorEvents()
        {
            if (NotificationManager.Instance == null) return;

            var activeTanks = FishTankManager.Instance.GetActiveFishTanks();
            LogManager.Log($"[DecorTrigger] activeTanks count: {activeTanks.Count}");

            bool isAnyEmpty = false;
            bool isAnyNotFull = false;

            var allFish = FishManager.Instance?.GetFishes() ?? new List<FishData>();
            var allLandscapes = LandscapeManager.Instance?.GetLandscapes() ?? new List<LandscapeData>();

            foreach (var tank in activeTanks)
            {
                int fishCount = 0;
                foreach (var f in allFish) { if (f.fishTankId == tank.id) fishCount++; }

                int decorCount = 0;
                foreach (var l in allLandscapes) { if (l.fishTankId == tank.id) decorCount++; }
                
                LogManager.Log($"[DecorTrigger] Tank {tank.id}: fish={fishCount} decor={decorCount} curWeight={tank.curDecorSlot} maxWeight={tank.decorSlot}");

                // 1. Check Empty Tank
                if (fishCount == 0 && decorCount == 0)
                {
                    isAnyEmpty = true;
                }
                
                // 2. Check Not Full Tank
                // If it has something, but weight is not maxed out
                if ((fishCount > 0 || decorCount > 0) && tank.curDecorSlot < tank.decorSlot)
                {
                    isAnyNotFull = true;
                }
            }

            // ── TRIGGER 1: Empty Tank ──
            if (isAnyEmpty)
            {
                LogManager.Log("[DecorTrigger] -> Triggering decor_empty_tank");
                NotificationManager.Instance.ScheduleFeatureEvent("decor_empty_tank");
            }
            else
            {
                NotificationManager.Instance.CancelFeatureEvent("decor_empty_tank");
            }

            // ── TRIGGER 2: Not Full Tank ──
            if (isAnyNotFull && !isAnyEmpty)
            {
                LogManager.Log("[DecorTrigger] -> Triggering decor_not_full");
                NotificationManager.Instance.ScheduleFeatureEvent("decor_not_full");
            }
            else
            {
                NotificationManager.Instance.CancelFeatureEvent("decor_not_full");
            }

            // ── TRIGGER 3: Rare Unused ──
            var activeTankIds = new HashSet<int>();
            foreach (var t in activeTanks) activeTankIds.Add(t.id);

            int maxUnusedRarity = -1;
            int minEquippedRarity = 999;

            foreach (var f in allFish)
            {
                if (string.IsNullOrEmpty(f.rarity)) continue;
                int r = RarityHelper.GetNumber(RarityHelper.Parse(f.rarity));
                if (f.fishTankId == -1) maxUnusedRarity = Mathf.Max(maxUnusedRarity, r);
                else if (activeTankIds.Contains(f.fishTankId)) minEquippedRarity = Mathf.Min(minEquippedRarity, r);
            }

            foreach (var l in allLandscapes)
            {
                if (string.IsNullOrEmpty(l.rarity)) continue;
                int r = RarityHelper.GetNumber(RarityHelper.Parse(l.rarity));
                if (l.fishTankId == -1) maxUnusedRarity = Mathf.Max(maxUnusedRarity, r);
                else if (activeTankIds.Contains(l.fishTankId)) minEquippedRarity = Mathf.Min(minEquippedRarity, r);
            }

            if (maxUnusedRarity > minEquippedRarity)
            {
                LogManager.Log("[DecorTrigger] -> Triggering decor_rare_unused");
                NotificationManager.Instance.ScheduleFeatureEvent("decor_rare_unused");
            }
            else
            {
                NotificationManager.Instance.CancelFeatureEvent("decor_rare_unused");
            }
        }
    }
}
