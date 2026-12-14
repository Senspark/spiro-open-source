using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Meditation
{
    public class AiMeditationService
    {
        private static AiMeditationService _instance;
        public static AiMeditationService Instance => _instance ??= new AiMeditationService();

        private const int PushTriggerCount = 20;

        private AiMeditationSaveData SaveData => SaveManager.Get<AiMeditationSaveData>();
        
        public void Initialize()
        {
            // Được gọi khi khởi tạo
            // Load pull config nếu cần
            _ = PullConfigAsync();
        }
        
        // ── Tracking Methods ────────────────────────────────────────────────────────

        private string _lastActivelySelectedMode = null;

        public void MarkModeActivelySelected(string mode)
        {
            _lastActivelySelectedMode = mode;
        }

        public void TrackSessionStarted(string mode)
        {
            var data = SaveData.TrackingData;
            bool isDefault = (_lastActivelySelectedMode != mode);
            
            if (isDefault)
            {
                if (data.Modes.ContainsKey(mode) && data.Modes[mode] > 0)
                {
                    data.Modes[mode]++;
                }
                else
                {
                    if (!data.ModesDefault.ContainsKey(mode)) data.ModesDefault[mode] = 0;
                    data.ModesDefault[mode]++;
                }
            }
            else
            {
                if (!data.Modes.ContainsKey(mode)) data.Modes[mode] = 0;
                data.Modes[mode]++;
                
                // Theo đúng quy định: "Chỉ tồn tại đối với những mode mà user chưa từng chủ động chọn"
                // -> Nếu đã chọn chủ động thì xoá hẳn khỏi danh sách default.
                if (data.ModesDefault.ContainsKey(mode))
                {
                    data.ModesDefault.Remove(mode);
                }
            }
            
            // Xoá cờ sau khi đã track xong cho session này
            _lastActivelySelectedMode = null;

            IncrementChangesAndCheckPush();
        }

        public void TrackMusicPlayed(string songKey, float listenSeconds)
        {
            var data = SaveData.TrackingData;
            
            if (!data.ListMusics.ContainsKey(songKey))
            {
                data.ListMusics[songKey] = new MusicTrackingData { PlayCount = 0, TotalListenSeconds = 0 };
            }

            var musicData = data.ListMusics[songKey];
            musicData.PlayCount++;
            musicData.TotalListenSeconds += listenSeconds;
            musicData.AvgListenSeconds = musicData.TotalListenSeconds / musicData.PlayCount;

            IncrementChangesAndCheckPush();
        }

        public void TrackMeditationTime(float selectedSeconds, float completedSeconds)
        {
            var data = SaveData.TrackingData;
            string key = selectedSeconds.ToString("0");

            if (!data.MeditationTime.ContainsKey(key))
            {
                data.MeditationTime[key] = new MeditationTimeData { Count = 0, TotalCompletedSeconds = 0 };
            }

            var timeData = data.MeditationTime[key];
            timeData.Count++;
            timeData.TotalCompletedSeconds += completedSeconds;
            timeData.AvgCompletedSeconds = timeData.TotalCompletedSeconds / timeData.Count;

            IncrementChangesAndCheckPush();
        }

        public void TrackManualConfig(float fishSpeed, float landscapeSpeed, float bpm)
        {
            var data = SaveData.TrackingData;
            data.ManualConfig.FishSpeed = fishSpeed;
            data.ManualConfig.LandscapeSpeed = landscapeSpeed;
            data.ManualConfig.Bpm = bpm;

            IncrementChangesAndCheckPush();
        }

        private string _lastActivelySelectedSport = null;

        public void MarkSportActivelySelected(string sport)
        {
            _lastActivelySelectedSport = sport;
        }

        public void TrackSportSelected(string sport)
        {
            var data = SaveData.TrackingData;
            bool isDefault = (_lastActivelySelectedSport != sport);

            if (isDefault)
            {
                if (data.ListSports.ContainsKey(sport) && data.ListSports[sport] > 0)
                {
                    data.ListSports[sport]++;
                }
                else
                {
                    if (!data.SportDefault.ContainsKey(sport)) data.SportDefault[sport] = 0;
                    data.SportDefault[sport]++;
                }
            }
            else
            {
                if (!data.ListSports.ContainsKey(sport)) data.ListSports[sport] = 0;
                data.ListSports[sport]++;

                // Theo đúng quy định: "Chỉ tồn tại đối với những môn mà user chưa từng chủ động chọn"
                if (data.SportDefault.ContainsKey(sport))
                {
                    data.SportDefault.Remove(sport);
                }
            }
            
            _lastActivelySelectedSport = null;

            IncrementChangesAndCheckPush();
        }

        private void IncrementChangesAndCheckPush()
        {
            SaveData.TrackingData.UnsyncedChangesCount++;
            SaveManager.Save(SaveData);
            
            if (SaveData.TrackingData.UnsyncedChangesCount >= PushTriggerCount)
            {
                _ = PushDataAsync();
            }
        }

        // ── Data Application ───────────────────────────────────────────────────────
        
        public AiMeditationConfigData GetConfig()
        {
            return SaveData.ConfigData ?? new AiMeditationConfigData();
        }
        
        public string GetRecommendedMode(List<string> availableModes)
        {
            var config = GetConfig();
            if (config.Modes != null && config.Modes.Count > 0)
            {
                foreach (var mode in config.Modes)
                {
                    if (availableModes.Contains(mode))
                    {
                        return mode;
                    }
                }
            }
            return null; // Fallback
        }

        public List<string> GetRecommendedMusics(string mode)
        {
            var config = GetConfig();
            if (config.ListMusics != null && config.ListMusics.TryGetValue(mode, out var musics))
            {
                return musics;
            }
            return new List<string>();
        }

        // ── Server Sync (Mock) ─────────────────────────────────────────────────────

        public async Task PushDataOnLogout()
        {
            if (SaveData.TrackingData.UnsyncedChangesCount > 0)
            {
                await PushDataAsync();
            }
            // Luôn xoá khi logout theo document
            ClearTrackingData();
        }

        private async Task PushDataAsync()
        {
            try
            {
                var request = new AiPushRequest
                {
                    Items = new List<AiPushItem>
                    {
                        new AiPushItem
                        {
                            Type = "meditation",
                            Data = SaveData.TrackingData
                        }
                    }
                };

                var response = await ServerApiCall.Instance.PushAi(request);
                
                if (response != null && response.Success)
                {
                    ClearTrackingData();
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[AiMeditationService] Push error: {ex}");
            }
        }

        public async Task PullConfigAsync()
        {
            try
            {
                // Gọi real API (Sẽ parse JSON từ server chuẩn bằng ParseResponseWithStatus)
                var response = await ServerApiCall.Instance.PullAi();

                AiMeditationConfigData configDataToApply = null;

                if (response != null && response.Success && response.Data != null)
                {
                    if (!response.Data.NeedUpdate)
                    {
                        LogManager.Log("[AiMeditationService] Pull success but no update needed.");
                        return;
                    }
                    var meditationConfigItem = response.Data.Items?.FirstOrDefault(i => i.Type == "meditation");
                    if (meditationConfigItem != null)
                    {
                        configDataToApply = meditationConfigItem.Data;
                    }
                }

                if (configDataToApply != null)
                {
                    var newConfig = SafeCheckConfig(configDataToApply);
                    SaveData.ConfigData = newConfig;
                    SaveManager.Save(SaveData);
                    SaveManager.Flush();
                    LogManager.Log("[AiMeditationService] Config applied successfully.");
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[AiMeditationService] Pull error: {ex}");
            }
        }
        
        private AiMeditationConfigData SafeCheckConfig(AiMeditationConfigData config)
        {
            if (config == null) return new AiMeditationConfigData();

            if (config.ManualConfig != null)
            {
                if (config.ManualConfig.FishSpeed < 0 || config.ManualConfig.FishSpeed > 20) config.ManualConfig.FishSpeed = 1;
                if (config.ManualConfig.LandscapeSpeed < 0 || config.ManualConfig.LandscapeSpeed > 20) config.ManualConfig.LandscapeSpeed = 1;
                if (config.ManualConfig.Bpm <= 0 || config.ManualConfig.Bpm > 100) config.ManualConfig.Bpm = 44;
            }

            if (config.MeditationTime != null)
            {
                if (config.MeditationTime.FreeSeconds < 0) config.MeditationTime.FreeSeconds = 300;
                if (config.MeditationTime.PremiumSeconds < 0) config.MeditationTime.PremiumSeconds = 1500;
            }

            return config;
        }

        private void ClearTrackingData()
        {
            SaveData.TrackingData = new AiMeditationTrackingData();
            SaveManager.Save(SaveData);
            SaveManager.Flush();
        }
    }
}
