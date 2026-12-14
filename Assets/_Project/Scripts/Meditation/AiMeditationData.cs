using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Spiro.Meditation
{
    // Cấu trúc dữ liệu thu thập (Push)
    public class AiMeditationTrackingData
    {
        [JsonProperty("modes")]
        public Dictionary<string, int> Modes { get; set; } = new Dictionary<string, int>();

        [JsonProperty("modes_default")]
        public Dictionary<string, int> ModesDefault { get; set; } = new Dictionary<string, int>();

        [JsonProperty("list_musics")]
        public Dictionary<string, MusicTrackingData> ListMusics { get; set; } = new Dictionary<string, MusicTrackingData>();

        [JsonProperty("meditation_time")]
        public Dictionary<string, MeditationTimeData> MeditationTime { get; set; } = new Dictionary<string, MeditationTimeData>();

        [JsonProperty("manual_config")]
        public ManualConfigTrackingData ManualConfig { get; set; } = new ManualConfigTrackingData();

        [JsonProperty("list_sports")]
        public Dictionary<string, int> ListSports { get; set; } = new Dictionary<string, int>();

        [JsonProperty("sport_default")]
        public Dictionary<string, int> SportDefault { get; set; } = new Dictionary<string, int>();
        
        [JsonIgnore]
        public int UnsyncedChangesCount { get; set; } = 0;
    }

    public class MusicTrackingData
    {
        [JsonProperty("play_count")]
        public int PlayCount { get; set; }
        
        [JsonProperty("avg_listen_seconds")]
        public float AvgListenSeconds { get; set; }
        
        // Field thêm để phân tích nội bộ (nếu cần xử lý thêm trước khi đẩy)
        [JsonIgnore]
        public float TotalListenSeconds { get; set; }
    }

    public class MeditationTimeData
    {
        [JsonProperty("count")]
        public int Count { get; set; }

        [JsonProperty("avg_completed_seconds")]
        public float AvgCompletedSeconds { get; set; }
        
        [JsonIgnore]
        public float TotalCompletedSeconds { get; set; }
    }

    public class ManualConfigTrackingData
    {
        [JsonProperty("fish_speed")]
        public float FishSpeed { get; set; }

        [JsonProperty("landscape_speed")]
        public float LandscapeSpeed { get; set; }

        [JsonProperty("bpm")]
        public float Bpm { get; set; }
    }

    // Cấu trúc request push
    public class AiPushRequest
    {
        [JsonProperty("items")]
        public List<AiPushItem> Items { get; set; } = new List<AiPushItem>();
    }

    public class AiPushItem
    {
        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("data")]
        public AiMeditationTrackingData Data { get; set; }
    }

    // Cấu trúc response pull (Cá nhân hoá)
    public class AiPullResponseData
    {
        [JsonProperty("need_update")]
        public bool NeedUpdate { get; set; }

        [JsonProperty("items")]
        public List<AiPullItem> Items { get; set; }
    }

    public class AiPullItem
    {
        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("data")]
        public AiMeditationConfigData Data { get; set; }
    }

    public class AiMeditationConfigData
    {
        [JsonProperty("modes")]
        public List<string> Modes { get; set; }

        [JsonProperty("list_musics")]
        public Dictionary<string, List<string>> ListMusics { get; set; }

        [JsonProperty("meditation_time")]
        public AiMeditationTimeConfig MeditationTime { get; set; }

        [JsonProperty("manual_config")]
        public AiManualConfigData ManualConfig { get; set; }

        [JsonProperty("list_sports")]
        public List<string> ListSports { get; set; }
    }

    public class AiMeditationTimeConfig
    {
        [JsonProperty("premium_seconds")]
        public float PremiumSeconds { get; set; }

        [JsonProperty("free_seconds")]
        public float FreeSeconds { get; set; }
    }

    public class AiManualConfigData
    {
        [JsonProperty("fish_speed")]
        public float FishSpeed { get; set; }

        [JsonProperty("landscape_speed")]
        public float LandscapeSpeed { get; set; }

        [JsonProperty("bpm")]
        public float Bpm { get; set; }
    }
}
