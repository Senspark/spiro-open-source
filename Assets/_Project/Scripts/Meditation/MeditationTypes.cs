using System;
using System.Collections.Generic;
using UnityEngine;
using Spiro.Inventory;

namespace Spiro.Meditation
{
    // ── Cheat flags (mirrors CheatMeditation in src/Types/CheatMeditation.ts) ───

    [Serializable]
    public class CheatMeditation
    {
        public bool cheatBackground;
        public bool cheatTimeMeditation;
        public bool cheatPedestal;
        public bool cheatDecor;
        public bool cheatScaleFish;
    }

    // ── Subscription multiplier (mirrors Subscription in src/Types/Subscription.ts) ──

    [Serializable]
    public class MeditationSubscription
    {
        public float starCoreMultiplier;
    }

    // ── Audio status (mirrors AudioStatus in AudioPlayerService.ts) ─────────────

    [Serializable]
    public class MeditationAudioStatus
    {
        public bool   isPlaying;
        public float  position;
        public float  duration;
        public string currentFile;
        public string name;
    }

    // ── Thumbnail update (mirrors UpdateThumbnailData in FishTankManager.ts) ────

    [Serializable]
    public class UpdateThumbnailData
    {
        public string name;     // backgroundPath
        public string rarity;
    }

    // ── User settings (mirrors UserSettings in SettingManager.ts) ───────────────

    [Serializable]
    public class MeditationSettings
    {
        public bool music;
        public bool sound;
        public bool notification;
    }

    // ── Banner status (mirrors bannerStatus message in MeditationCommunicateService.ts) ──

    [Serializable]
    public class BannerStatusData
    {
        public bool  bannerEnable;
        public float paddingBottom;
    }

    // ── Start-game payload ───────────────────────────────────────────────────────

    [Serializable]
    public class StartGameData
    {
        public string gameMode;   // always "Meditation"
        public bool   isDecor;
        public bool   isRandom;
    }

    // ── Streak data sent to game (mirrors getStreak() return shape) ──────────────

    [Serializable]
    public class StreakSendData
    {
        public int  streakCount;
        public bool alreadyClaimedToday;
        public bool alreadyIncreaseToday;
    }

    // ── PlayMode request (mirrors PlayModeRequest in MeditationCommunicateService.ts) ──

    [Serializable]
    public class PlayModeRequest
    {
        public string   mode;
        public string[] playList;
    }

    // ── addFish / removeFish payloads ────────────────────────────────────────────

    [Serializable]
    public class AddFishPayload
    {
        public int fishId;
        public int fishTankId;
        public int decorWeight;
    }

    [Serializable]
    public class FishWithWeight
    {
        public int fishId;
        public int decorWeight;
    }

    [Serializable]
    public class AddMultipleFishPayload
    {
        public int             fishTankId;
        public FishWithWeight[] listItem;
    }

    // ── addLandscape / removeLandscape payloads ──────────────────────────────────

    [Serializable]
    public class AddLandscapePayload
    {
        public int landscapeId;
        public int fishTankId;
        public int decorWeight;
        public int pedestalPos;
    }

    [Serializable]
    public class UpdateLandscapePosPayload
    {
        public int landscapeId;
        public int pedestalPos;
    }

    // ── Streak reward creation payloads ──────────────────────────────────────────

    [Serializable]
    public class FishTankCreationData
    {
        public string rarity;
        public string backgroundPath;
    }

    [Serializable]
    public class FishCreationData
    {
        public string rarity;
        public string name;
        public int    fishTankId;
        public int    decorWeight;
    }

    [Serializable]
    public class LandscapeCreationData
    {
        public string rarity;
        public string name;
        public int    fishTankId;
        public int    decorWeight;
        public int    pedestalPos;
    }

    // ── LogEvent payload ─────────────────────────────────────────────────────────

    [Serializable]
    public class LogEventPayload
    {
        public string eventName;
        /// <summary>Raw JSON string for extra params. Parse on receive.</summary>
        public string paramsJson;
    }

    // ── SaveScaleFish payload ────────────────────────────────────────────────────

    [Serializable]
    public class SaveScaleFishPayload
    {
        public int   fishId;
        public float scale;
    }
}

