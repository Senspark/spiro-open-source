using System.Threading.Tasks;
using Spiro.Shared;

namespace Spiro.Meditation
{
    /// <summary>
    /// Stores the Manual meditation-mode configuration (BPM, fish speed, landscape speed)
    /// in PlayerPrefs under KEY_MANUAL_DATA and syncs it to the server.
    ///
    /// Push/pull type: "manual_data"
    /// Payload: { "bpm": <int 20-200>, "fishSpeed": <float 0.2-1.5>, "landscapeSpeed": <float 0.2-1.5> }
    ///
    /// Boot sequence:
    ///   1. LoadFromPrefs() — synchronous; config is available immediately.
    ///   2. SyncFromServer() — async pull; overwrites prefs if server responds.
    ///
    /// On user Apply (ManualPopup.Apply):
    ///   Save(data) — writes prefs immediately then pushes to server.
    ///   Also calls GameModeManager.SetManualSpeeds and MeditationManager.manualData.
    /// </summary>
    public static class ManualConfigService
    {
        private const string PushPullType = "manual_data";

        private static ManualConfigData _data = new ManualConfigData();
        private static bool _loaded;

        public static ManualConfigData Current => _data;

        // ── Boot ──────────────────────────────────────────────────────────────────

        public static void LoadFromPrefs()
        {
            try
            {
                _data = SaveManager.Get<MeditationSaveData>().manualConfig ?? new ManualConfigData();
            }
            catch (System.Exception ex)
            {
                LogManager.LogWarning($"[ManualConfigService] Failed to load from prefs – using defaults. {ex.Message}");
                _data = new ManualConfigData();
            }

            _loaded = true;
            ApplyToManagers();
            LogManager.Log("[ManualConfigService] Loaded from prefs.");
        }

        public static async Task SyncFromServer()
        {
            if (!_loaded) LoadFromPrefs();

            var api = ServerApiCall.Instance;
            if (api == null) return;

            var response = await api.Pull<ManualConfigData>(PushPullType);
            if (response.Success && response.Data != null)
            {
                _data = response.Data;
                WriteToPrefs();
                ApplyToManagers();
                LogManager.Log("[ManualConfigService] Synced from server, prefs updated.");
            }
            else
            {
                LogManager.LogWarning($"[ManualConfigService] Pull failed – using local prefs. {response.Error?.Message}");
            }
        }

        // ── Save on Apply ─────────────────────────────────────────────────────────

        public static async Task Save(ManualConfigData data)
        {
            if (!_loaded) LoadFromPrefs();
            _data = data;
            WriteToPrefs();
            ApplyToManagers();

            // Lắng nghe thay đổi gửi cho AI tracking
            _ = System.Threading.Tasks.Task.Run(() =>
            {
                AiMeditationService.Instance.TrackManualConfig(data.FishSpeed, data.LandscapeSpeed, data.Bpm);
            });

            await PushToServer();
        }

        // ── Helpers ───────────────────────────────────────────────────────────────

        private static void WriteToPrefs()
        {
            try
            {
                var d = SaveManager.Get<MeditationSaveData>();
                d.manualConfig = _data;
                SaveManager.Save(d);
                SaveManager.Flush();
            }
            catch (System.Exception ex)
            {
                LogManager.LogWarning($"[ManualConfigService] Failed to write to prefs. {ex.Message}");
            }
        }

        private static void ApplyToManagers()
        {
            MeditationManager.Instance.manualData = _data;
            GameModeManager.Instance.SetManualSpeeds(_data.FishSpeed, _data.LandscapeSpeed);
        }

        private static async Task PushToServer()
        {
            var api = ServerApiCall.Instance;
            if (api == null) return;

            var response = await api.Push<object>(PushPullType, _data);
            if (response.Success)
                LogManager.Log("[ManualConfigService] Pushed to server OK.");
            else
                LogManager.LogWarning($"[ManualConfigService] Push failed – local prefs saved as fallback. {response.Error?.Message}");
        }

    }
}
