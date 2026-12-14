using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Spiro.Inventory;
using Spiro.Shared;
using Spiro.Shop;
using UnityEngine;
using Random = UnityEngine.Random;
using Spiro.Meditation;

public class MeditationManager
{
    private static MeditationManager _instance;
    public static MeditationManager Instance => _instance ??= new MeditationManager();

    private MeditationManager()
    {
        var med = SaveManager.Get<MeditationSaveData>();
        sportMode = med.sportMode;
        _lastSelectedPlayMode = (PlayMode)med.lastPlayMode;
    }

    public float meditateTime;

    // Local wall-clock time captured when the user starts a session
    // (PopupChooseMode.OnMeditateButtonClicked). Read at session end (RewardPopupController) to
    // award the time-of-day rewards (DawnGuardian / MoonDreamer / EarlyBird / NightOwl). Null
    // until a session has started this run.
    public DateTime? meditateStartTime;

    /// <summary>Active Manual mode configuration (BPM, fish speed, landscape speed).</summary>
    public ManualConfigData manualData = new ManualConfigData();

    /// <summary>Currently selected sport in Sport mode (e.g. "Running", "Cycling"). Set by SportPopup.Play/Close.</summary>
    public string sportMode;

    private List<FishBoidSetting2> fishSettings = new();
    private List<GameObject> creatureSettings = new();
    private List<GameObject> landscapeSettings = new();

    private Dictionary<string, Sprite> backgroundThumbnailsCache = new();
        
    // For random tank
    public List<FishTank> activeFishTanksRandom = new();
    public List<FishTank> allFishTanksRandom = new();
    public List<LandscapeInfo> listLandscapesRandom = new();
    public List<FishInfo> listFishesRandom = new();

    // ── Computed from FishTankManager ─────────────────────────────────────────

    public List<FishTank> allFishTanks =>
        FishTankManager.Instance != null
            ? MiddleBridge.ToFishTanks(FishTankManager.Instance.GetFishTanks())
            : new List<FishTank>();

    public List<FishTank> activeFishTanks =>
        FishTankManager.Instance != null
            ? MiddleBridge.ToFishTanks(FishTankManager.Instance.GetActiveFishTanks())
            : new List<FishTank>();

    /// <summary>
    /// The single tank marked as background. Free users have only one active tank (which is
    /// always the background); subscribers can have up to 10 active tanks but exactly one is
    /// flagged isBackground. Mirrors the fallback chain in
    /// MeditateController.GetCorrectBackgroundFishTank: no tank flagged isBackground → first
    /// active tank → first tank overall → null if the user has no fish tanks at all.
    /// </summary>
    public FishTank backgroundFishTank
    {
        get
        {
            var background = allFishTanks.Find(t => t.isBackground);
            if (background != null) return background;

            var tanks = activeFishTanks;
            if (tanks.Count > 0) return tanks[0];

            var all = allFishTanks;
            return all.Count > 0 ? all[0] : null;
        }
    }

    // ── Computed from FishManager ─────────────────────────────────────────────

    public List<FishInfo> listFishes =>
        FishManager.Instance != null
            ? MiddleBridge.ToFishInfoList(FishManager.Instance.GetFishes())
            : new List<FishInfo>();

    public List<FishInfo> cheatFishes =>
        FishManager.Instance != null
            ? MiddleBridge.ToFishInfoList(FishManager.Instance.TestFishes)
            : new List<FishInfo>();

    // ── Computed from LandscapeManager ───────────────────────────────────────

    public List<LandscapeInfo> listLandscapes =>
        LandscapeManager.Instance != null
            ? MiddleBridge.ToLandscapeInfoList(LandscapeManager.Instance.GetLandscapes())
            : new List<LandscapeInfo>();

    public List<LandscapeInfo> cheatLandscapes =>
        LandscapeManager.Instance != null
            ? MiddleBridge.ToLandscapeInfoList(LandscapeManager.Instance.TestLandscapes)
            : new List<LandscapeInfo>();

    // decorFishTankId is the id of the tank currently marked as background in FishTankManager.
    // decorFishTank is null until SetFishTankToDecor is called (or after RefreshBackgroundForNewUser/ResetState) — -1 means "none".
    public int decorFishTankId =>
        decorFishTank?.id ?? -1;

    // ── Fields refreshed via SetFishTankToDecor ───────────────────────────────

    public FishTank bestFishTank;
    public FishTank decorFishTank;
    public List<FishDecor> listFishDecor = new();
    public List<LandscapeDecor> listLandscapeDecor = new();
    public int fishTankSlot;
    public int curFishTankSlot;

    public float totalPlaytime; // Minutes
    public int streak;
    public bool alreadyClaimedToday;
    public bool alreadyIncreaseToday;
    public int zenPoint;
    public int starCore;
    public int spiritLevel;
    public int decorLandscapeId = -1;
    public bool toggleState = true;
    public Subscription subscription;
    public Settings settings;

    public List<SongConfig> listSong = new();
    public SongConfig currentSong = null;
    private List<SongConfig> _downloadedSongs = new();
    
    public bool bannerStatus;
    public float bannerSize;

    public string lastSelectedDecorToggle = "Landscape";

    // Meditate screen's play-mode button selection. Persisted to MeditationSaveData.lastPlayMode so
    // it survives an app restart; the setter writes through to SaveManager automatically.
    private PlayMode _lastSelectedPlayMode = PlayMode.Shuffle;
    public PlayMode lastSelectedPlayMode
    {
        // Changing the play mode is a premium-only action (see MeditateController.OnChangeModeBtn),
        // so a user without an active subscription benefit is forced back to Shuffle. Unlike a
        // transient display mask, the reset is written through to disk: if they subscribe again
        // later they start from the default and must re-pick their mode. Guarded on Instance != null
        // so we never wipe a premium user's stored choice before SubscriptionService has loaded at
        // boot (HasBenefit() also returns false while the singleton doesn't exist yet).
        get
        {
            if (SubscriptionService.Instance != null && !SubscriptionService.HasBenefit()
                && _lastSelectedPlayMode != PlayMode.Shuffle)
                lastSelectedPlayMode = PlayMode.Shuffle;   // setter persists + flushes
            return _lastSelectedPlayMode;
        }
        set
        {
            _lastSelectedPlayMode = value;
            var d = SaveManager.Get<MeditationSaveData>();
            d.lastPlayMode = (int)value;
            SaveManager.Save(d);
            SaveManager.Flush();
        }
    }
    // double, not float: this stores a UTC unix-ms epoch timestamp (~1.7e12 today).
    // float's 24-bit mantissa only gives ~2^17ms (~2 min) precision at that magnitude,
    // which made the CurrentTimeMs() < lastCompleteMeditationTime clock-rollback guard in
    // MeditateController spuriously trip on legitimate back-to-back sessions.
    public double lastCompleteMeditationTime;
    public bool isDecor;
    public bool isRestartSession = false;

    // ─── Landscape decor ─────────────────────────────────────────────────────

    public void UpdateLandscapeDecorPosition(int id, int newPedestalPos)
    {
        // Persist the position change through LandscapeManager.
        LandscapeManager.Instance?.UpdateLandscapePosition(id, newPedestalPos);

        // Keep the local decor list in sync for the current scene.
        var decor = listLandscapeDecor.Find(d => d.id == id);
        if (decor != null)
        {
            decor.pedestalPos = newPedestalPos;
            if (newPedestalPos == -1)
                listLandscapeDecor.RemoveAll(d => d.id == id);
        }
        else
        {
            LogManager.LogWarning($"Decor not found with id: {id}");
        }
    }

    public void UpdateLandscapePosition(int id, int newPedestalPos)
    {
        // listLandscapes is computed from LandscapeManager, so write through directly.
        LandscapeManager.Instance?.UpdateLandscapePosition(id, newPedestalPos);
    }

    public FishRendererData GetFishRendererById(int id)
    {
        var fish = listFishes.Find(f => f.id == id);
        if (fish != null)
            return new FishRendererData
            {
                id       = id,
                type     = fish.renderer.type,
                fin      = fish.renderer.fin,
                tail     = fish.renderer.tail,
                animation = fish.renderer.animation,
                rarity   = RarityHelper.GetNumber(fish.rarity),
                fishSize = fish.fishSize > 0f ? fish.fishSize : 1.0f,
            };
        return new FishRendererData { id = id, type = 1, fin = 1, tail = 1, animation = null, rarity = 1, fishSize = 1.0f };
    }

    public void SetFishTankToDecor(FishTank fishTank)
    {
        if (fishTank == null) return;

        // Persist the selected decor tank in FishTankManager so decorFishTankId stays in sync.
        FishTankManager.Instance?.SetActiveBackground(fishTank.id);

        fishTankSlot = fishTank.decorSlot;
        curFishTankSlot = fishTank.curDecorSlot;
        decorFishTank = fishTank;

        // listFishes and listLandscapes are computed from managers — read them fresh.
        listFishDecor = listFishes
            .Where(f => f.fishTankId == fishTank.id)
            .Select(f => new FishDecor { id = f.id, name = f.name, bonusRate = f.bonusRate })
            .ToList();

        listLandscapeDecor = listLandscapes
            .Where(l => l.fishTankId == fishTank.id)
            .Select(l => new LandscapeDecor
            {
                id = l.id,
                name = l.name,
                bonusRate = l.bonusRate,
                pedestalPos = l.pedestalPos,
                useAnimation = l.useAnimation,
                creature = l.creature != null
                    ? new Creature { useAnimation = l.creature.useAnimation, name = l.creature.name }
                    : null,
            })
            .ToList();
    }

    public void UpdateLandscapeDecor()
    {
        if (decorLandscapeId == -1) return;
        if (listLandscapeDecor.Any(d => d.id == decorLandscapeId)) return;

        var landscape = listLandscapes.Find(l => l.id == decorLandscapeId);
        if (landscape == null) return;

        listLandscapeDecor.Add(new LandscapeDecor
        {
            id = landscape.id,
            name = landscape.name,
            bonusRate = landscape.bonusRate,
            pedestalPos = landscape.pedestalPos,
            useAnimation = landscape.useAnimation,
            creature = landscape.creature != null
                ? new Creature { useAnimation = landscape.creature.useAnimation, name = landscape.creature.name }
                : null,
        });
    }

    public int GetMaxStarCoreCanClaim()
    {
        int totalCapacity = 0;
        int totalCurrent = 0;
        foreach (var tank in activeFishTanks)
        {
            totalCapacity += tank.starCoreCapacity;
            totalCurrent += tank.curStarCore;
        }
        return totalCapacity - totalCurrent;
    }

    public float GetFishTankBonusRate(int fishTankId)
    {
        float total = 0;
        foreach (var fish in listFishes.Where(f => f.fishTankId == fishTankId))
            total += fish.bonusRate;
        foreach (var landscape in listLandscapes.Where(l => l.fishTankId == fishTankId))
            total += landscape.bonusRate;
        return total;
    }

    // ─── Prefab getters ──────────────────────────────────────────────────────

    public List<FishBoidSetting2> GetFishSettings()
    {
        if (fishSettings.Count == 0)
            fishSettings = MeditationLoader.Instance.GetAllFishSettings();
        return fishSettings;
    }

    public List<GameObject> GetLandscapeSettings()
    {
        if (landscapeSettings.Count == 0)
            landscapeSettings = MeditationLoader.Instance.GetAllLandscapeSettings();
        return landscapeSettings;
    }

    public List<GameObject> GetCreatureSettings()
    {
        if (creatureSettings.Count == 0)
            creatureSettings = MeditationLoader.Instance.GetAllCreatureSettings();
        return creatureSettings;
    }

    public GameObject GetCreatureAnimation(string name)
    {
        var list = GetCreatureSettings();
        if (string.IsNullOrEmpty(name) || list.Count == 0) return null;
        return list.Find(p => p.name == name || p.name.Contains(name));
    }

    public GameObject GetLandscapeAnimation(string path)
    {
        var list = GetLandscapeSettings();
        if (string.IsNullOrEmpty(path) || list.Count == 0) return null;
        return list.Find(p => p.name == path || p.name.Contains(path));
    }

    // ─── Background paths ────────────────────────────────────────────────────

    public string GetActiveBackgroundPath()
    {
        if (decorFishTank != null && isDecor)
            return $"{RarityHelper.ToSnakeCase(decorFishTank.rarity)}/{decorFishTank.backgroundPath}";

        var paths = GetActiveBackgroundPaths();
        return paths.Count > 0 ? paths[0] : "common/c1";
    }

    /// <summary>
    /// Every active fish tank, ordered with the mainBackground (isBackground) tank at index 0 and
    /// the remaining active tanks after it. This is the canonical ordering the meditate-screen swap
    /// buttons cycle through — <see cref="GetActiveBackgroundPaths"/> and the whole-tank decor swap
    /// in MeditateController both index into this same order, so a given swap index maps to one tank.
    /// </summary>
    public List<FishTank> GetActiveBackgroundTanks()
    {
        var result = new List<FishTank>();
        // Snapshot once: activeFishTanks is a computed property that rebuilds fresh FishTank
        // instances on every access, so both loops must iterate the same objects.
        var tanks = activeFishTanks;

        FishTank main = null;
        foreach (var t in tanks)
            if (t.isBackground) { main = t; break; }

        if (main != null) result.Add(main);

        foreach (var t in tanks)
        {
            if (t == main) continue;
            result.Add(t);
        }
        return result;
    }

    /// <summary>
    /// Full background paths ("rarity/backgroundPath") of every active fish tank, ordered with the
    /// mainBackground (isBackground) tank at index 0 and the remaining active tanks after it.
    /// Free users only have one active tank (which is the background), so the list holds a single
    /// entry; subscribers can have several active tanks and index 0 is the one they picked as the
    /// background. Consumed by <see cref="BackgroundAnimation"/> to load index 0 by default.
    /// </summary>
    public List<string> GetActiveBackgroundPaths()
    {
        var result = new List<string>();
        foreach (var t in GetActiveBackgroundTanks())
            result.Add($"{RarityHelper.ToSnakeCase(t.rarity)}/{t.backgroundPath}");
        return result;
    }

    public string GetSelectedBackgroundPath(int id)
    {
        var tank = allFishTanks.Find(t => t.id == id);
        return tank != null
            ? $"{RarityHelper.ToSnakeCase(tank.rarity)}/{tank.backgroundPath}"
            : "common/c1";
    }

    public string GetRandomBackgroundPath(Rarity rarity)
    {
        var configs = GetRarityConfigs();
        var config = configs.Find(c => c.rarity == rarity);
        if (config.count == 0) throw new System.ArgumentException($"Invalid rarity: {rarity}");
        int index = Random.Range(1, config.count + 1);
        return $"{RarityHelper.ToSnakeCase(rarity)}/{config.prefix}{index}";
    }

    public Sprite GetBackgroundThumbnail(string path)
    {
        return GetBackgroundSprite(path);
    }

    // ─── Background sprite ───────────────────────────────────────────────────

    public Sprite GetActiveOrDecorBackgroundSprite()
    {
        string path = GetActiveBackgroundPath();
        return GetBackgroundSprite(path);
    }

    public Sprite GetBackgroundSpriteById(int id)
    {
        string path = GetSelectedBackgroundPath(id);
        return GetBackgroundSprite(path);
    }

    public Sprite GetBackgroundSprite(string path)
    {
        if (backgroundThumbnailsCache.TryGetValue(path, out var cached) && cached)
            return cached;

        var sprite = MeditationLoader.Instance.LoadBackgroundFirstFrame(path);
        if (sprite) backgroundThumbnailsCache[path] = sprite;
        return sprite;
    }

    /// <summary>
    /// Sync totalPlaytime, zenPoint, and streak from their authoritative managers.
    /// Call this after all managers have finished loading (e.g. LoadingSceneManager.Start,
    /// ServerBackup.LoadFromServerAsync).
    /// </summary>
    public void SyncUserStats()
    {
        totalPlaytime = SaveManager.Get<PlaytimeSaveData>().totalPlaytime;
        zenPoint   = BalancesManager.Instance != null
            ? (int)BalancesManager.Instance.ZenPoint
            : (int)SaveManager.Get<BalancesSaveData>().zenPoint;
        starCore   = BalancesManager.Instance != null
            ? (int)BalancesManager.Instance.StarCore
            : (int)SaveManager.Get<BalancesSaveData>().starCore;
        streak        = StreakManager.Instance != null
            ? StreakManager.Instance.GetStreak("meditation").streakCount
            : SaveManager.Get<StreakSaveData>().meditationCount;
    }

    /// <summary>
    /// Apply playtime data pulled from the server, updating both in-memory state and SaveManager.
    /// Called by ServerBackup after a successful user_playtime pull.
    /// </summary>
    public void ApplyServerPlaytimeData(float playtime)
    {
        totalPlaytime = playtime;
        var d = SaveManager.Get<PlaytimeSaveData>();
        d.totalPlaytime = playtime;
        SaveManager.Save(d);
        SaveManager.Flush();
        LogManager.Log("[MeditationManager] ApplyServerData – playtime loaded from server.");
    }

    // ─── Preloading ──────────────────────────────────────────────────────────

    private bool _preloaded;

    /// <summary>Fire-and-forget wrapper kept for call sites that don't need to await preload completion.</summary>
    public void PreloadAll() => PreloadAllAsync().Forget();

    private bool _preloading;

    /// <summary>
    /// Loads fish/creature/landscape settings, yielding between steps so the work is spread
    /// across multiple frames instead of one large synchronous spike. Background sprites
    /// (31 full-screen 1080x1920 PNGs, ~84 MB on disk) are loaded lazily on demand via
    /// <see cref="GetBackgroundSprite"/> so boot only pays for the active tank's background.
    /// </summary>
    public async UniTask PreloadAllAsync()
    {
        if (_preloaded || _preloading) return;
        _preloading = true;
        try
        {
            // The *Async variants slice each multi-folder Resources.LoadAll across frames — the
            // synchronous ones cost ~1s in a single frame on device, freezing the loading spinner.
            if (fishSettings.Count == 0)
            {
                var loadedFish = await MeditationLoader.Instance.GetAllFishSettingsAsync();
                if (fishSettings.Count == 0)
                    fishSettings = loadedFish;
            }
            if (creatureSettings.Count == 0)
                creatureSettings = MeditationLoader.Instance.GetAllCreatureSettings();
            await UniTask.Yield();
            if (landscapeSettings.Count == 0)
            {
                var loadedLandscapes = await MeditationLoader.Instance.GetAllLandscapeSettingsAsync();
                if (landscapeSettings.Count == 0)
                    landscapeSettings = loadedLandscapes;
            }
            _preloaded = fishSettings.Count > 0 && creatureSettings.Count > 0 && landscapeSettings.Count > 0;
        }
        finally
        {
            _preloading = false;
        }
    }

    private void PreloadActiveBackgroundSprite()
    {
        GetActiveOrDecorBackgroundSprite();
    }

    private const int ThumbnailBatchSize = 6;

    private async UniTask PreloadAllBackgroundThumbnailsAsync()
    {
        var allPaths = GetAllBackgroundPaths();
        var pathsToLoad = allPaths.Where(p => !backgroundThumbnailsCache.ContainsKey(p)).ToList();

        if (pathsToLoad.Count == 0) return;

        for (int i = 0; i < pathsToLoad.Count; i += ThumbnailBatchSize)
        {
            var batch = pathsToLoad.GetRange(i, Math.Min(ThumbnailBatchSize, pathsToLoad.Count - i));
            var loaded = MeditationLoader.Instance.LoadAllBackgroundThumbnails(batch);
            foreach (var kvp in loaded)
                backgroundThumbnailsCache[kvp.Key] = kvp.Value;
            await UniTask.Yield();
        }

        LogManager.Log($"Loaded background thumbnails. Total cached: {backgroundThumbnailsCache.Count}");
    }

    // ─── Private helpers ─────────────────────────────────────────────────────

    private List<string> GetAllBackgroundPaths()
    {
        var paths = new List<string>();
        foreach (var config in GetRarityConfigs())
        {
            for (int i = 1; i <= config.count; i++)
                paths.Add($"{RarityHelper.ToSnakeCase(config.rarity)}/{config.prefix}{i}");
        }
        return paths;
    }

    private List<(Rarity rarity, string prefix, int count)> GetRarityConfigs() => new()
    {
        (Rarity.Common, "c", 1),
        (Rarity.Rare, "r", 6),
        (Rarity.SuperRare, "sr", 6),
        (Rarity.Epic, "e", 6),
        (Rarity.Legend, "l", 6),
        (Rarity.SuperLegend, "sl", 6),
    };

    public SongConfig GetCurrentSong()
    {
        if (currentSong == null)
        {
            var all = GetAvailableSongs();
            if (all.Count > 0)
                currentSong = all[Random.Range(0, all.Count)];
        }
        return currentSong;
    }
    
    public void SetCurrentSong(SongConfig song)
    {
        currentSong = song;
    }

    public void ClearCurrentSong()
    {
        currentSong = null;
    }

    public List<SongConfig> GetAllMusicList() => GetAvailableSongs();

    /// <summary>
    /// Replaces the cached downloaded song list. Call this after AudioDownloadService
    /// reports a change (download completed or track deleted).
    /// </summary>
    public void RefreshDownloadedSongs(List<SongConfig> downloaded)
    {
        _downloadedSongs = downloaded ?? new List<SongConfig>();
        LogManager.Log($"[Audio] MeditationManager.RefreshDownloadedSongs — {_downloadedSongs.Count} downloaded songs: [{string.Join(", ", _downloadedSongs.Select(s => s.key))}]");
    }

    // Returns the track list for the current mode.
    // showAllIfAutoPlay=true: when UserIntent is AutoPlay, return all tracks (used by
    //   the track picker in Home where the user hasn't committed to a mode yet).
    // showAllIfAutoPlay=false: always filter by EffectiveMode (used for actual playback).
    public List<SongConfig> GetTracksForCurrentMode(bool showAllIfAutoPlay)
    {
        var all = GetAvailableSongs();

        if (showAllIfAutoPlay && GameModeManager.Instance.UserIntent == GameModeManager.GameMode.AutoPlay)
            return all;

        // Manual mode: filter by BPM range (±20 around the configured BPM).
        // If no track falls in that range, fall back to the nearest-tempo track(s).
        if (GameModeManager.Instance.EffectiveMode == GameModeManager.GameMode.Manual)
        {
            int bpm = manualData?.Bpm ?? 100;
            var inRange = all.Where(s => s.tempo.HasValue && s.tempo.Value >= bpm - 20 && s.tempo.Value <= bpm + 20).ToList();
            if (inRange.Count > 0)
            {
                LogManager.Log($"[Audio] Manual BPM={bpm}: {inRange.Count} tracks in ±20 range: [{string.Join(", ", inRange.Select(s => s.key))}]");
                return inRange;
            }
            // Fallback: nearest tempo(s)
            var withTempo = all.Where(s => s.tempo.HasValue).ToList();
            if (withTempo.Count > 0)
            {
                int minDiff = withTempo.Min(s => Math.Abs(s.tempo.Value - bpm));
                var nearest = withTempo.Where(s => Math.Abs(s.tempo.Value - bpm) == minDiff).ToList();
                LogManager.Log($"[Audio] Manual BPM={bpm}: no tracks in range, using nearest (diff={minDiff}): [{string.Join(", ", nearest.Select(s => s.key))}]");
                return nearest;
            }
            // No tempo data at all — return everything
            LogManager.LogWarning($"[Audio] Manual BPM={bpm}: no tempo data on any track, returning all {all.Count} tracks.");
            return all;
        }

        AudioMode? audioMode = GameModeManager.ToAudioMode(GameModeManager.Instance.EffectiveMode);
        if (audioMode == null)
            return all;

        var target = audioMode.Value;
        var suitable = all.Where(s => s.primaryType == target || s.secondaryType == target).ToList();
        if (suitable.Count > 0)
        {
            // Target's own primaryType tracks sort first (its own header in MusicPopup), then
            // tracks that only qualify via secondaryType, grouped by their own primaryType in
            // GameModeManager.AudioModeOrder — the same order MusicPopup lays out the other mode
            // headers in. OrderBy is stable, so within each group the original `all` order
            // (built-in tracks before downloaded ones, each in their own list order) is preserved,
            // matching MusicPopup.BuildList's modeBuiltIn-then-modeDownloaded row order exactly.
            var result = suitable
                .OrderBy(s => s.primaryType == target ? -1 : Array.IndexOf(GameModeManager.AudioModeOrder, s.primaryType))
                .ToList();
            LogManager.Log($"[Audio] MeditationManager.GetTracksForCurrentMode — mode={audioMode}, matched={result.Count}/{all.Count}: [{string.Join(", ", result.Select(s => s.key))}]");
            return result;
        }
        LogManager.LogWarning($"[Audio] MeditationManager.GetTracksForCurrentMode — mode={audioMode} matched nothing, returning all {all.Count} tracks");
        return all;
    }

    // Built-in tracks for free users; built-in + downloaded (merged) for subscribers/premium
    // users (SubscriptionService.Current.CanUseDownloadMusic — see SubscriptionBenefitConfig).
    private List<SongConfig> GetAvailableSongs() =>
        SubscriptionService.Current.CanUseDownloadMusic ? MergeSongLists(listSong, _downloadedSongs) : listSong;

    // Merges built-in and downloaded lists; downloaded version wins on duplicate keys.
    private static List<SongConfig> MergeSongLists(List<SongConfig> builtIn, List<SongConfig> downloaded)
    {
        if (downloaded == null || downloaded.Count == 0)
            return builtIn;

        var downloadedKeys = new HashSet<string>(downloaded.Select(s => s.key));
        var result = new List<SongConfig>(builtIn.Where(s => !downloadedKeys.Contains(s.key)));
        result.AddRange(downloaded);
        LogManager.Log($"[Audio] MeditationManager.MergeSongLists — builtIn={builtIn.Count}, downloaded={downloaded.Count}, merged={result.Count} (downloaded overrides {downloadedKeys.Count} keys)");
        return result;
    }

    /// <summary>
    /// Called after a server backup restore so the background immediately reflects
    /// the newly loaded user's active fish tank instead of the previous user's data.
    /// Clears stale decor state and the background frame/thumbnail caches.
    /// </summary>
    public void RefreshBackgroundForNewUser()
    {
        decorFishTank = null;
        isDecor = false;
        backgroundThumbnailsCache = new Dictionary<string, Sprite>();
    }

    /// <summary>
    /// Reset the decorate screen's remembered tab (<see cref="lastSelectedDecorToggle"/>) back to the
    /// default, Landscape. Called when a login triggers the onboarding tutorial, whose decorate step
    /// expects the Landscape tab. The field is session-long on this singleton and is NOT reset on a
    /// login-from-Settings/account switch (that path skips RestartLoginFlow → ResetState), so a
    /// previous session that left it on "Fish" would otherwise open the tutorial on the Fish tab.
    /// </summary>
    public void ResetDecorToggleToDefault()
    {
        lastSelectedDecorToggle = "Landscape";
    }

    public void ResetState()
    {
        meditateTime = 0;
        meditateStartTime = null;
        manualData = new ManualConfigData();
        sportMode = "Running";

        fishSettings = new();
        creatureSettings = new();
        landscapeSettings = new();
        backgroundThumbnailsCache = new();
        _preloaded = false;

        activeFishTanksRandom = new();
        allFishTanksRandom = new();
        listLandscapesRandom = new();
        listFishesRandom = new();

        bestFishTank = null;
        decorFishTank = null;
        listFishDecor = new();
        listLandscapeDecor = new();
        fishTankSlot = 0;
        curFishTankSlot = 0;

        streak = 0;
        alreadyClaimedToday = false;
        alreadyIncreaseToday = false;
        zenPoint = 0;
        starCore = 0;
        spiritLevel = 0;
        decorLandscapeId = -1;
        toggleState = true;
        subscription = null;
        settings = null;

        listSong = new();
        currentSong = null;
        _downloadedSongs = new();

        bannerStatus = false;
        bannerSize = 0;

        lastSelectedDecorToggle = "Landscape";
        lastSelectedPlayMode = PlayMode.Shuffle;
        lastCompleteMeditationTime = 0;
        isDecor = false;
    }
}
