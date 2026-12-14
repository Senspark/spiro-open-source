using Newtonsoft.Json;
using Spiro.Meditation;

namespace Spiro.Shared
{
    public class AiMeditationSaveData : SaveData
    {
        public override string FileName => "ai_meditation.dat";

        [JsonProperty("tracking_data")]
        public AiMeditationTrackingData TrackingData { get; set; } = new AiMeditationTrackingData();

        [JsonProperty("config_data")]
        public AiMeditationConfigData ConfigData { get; set; } = new AiMeditationConfigData();
    }
}
