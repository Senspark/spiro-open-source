using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Firebase.RemoteConfig;

namespace Spiro.Shared
{
    public class RemoteConfigService
    {
        public static RemoteConfigService Instance { get; private set; }

        public bool IsInitialized { get; private set; }

        public RemoteConfigService()
        {
            Instance = this;
        }

        [Serializable]
        private class RemoteConfigDefaultData
        {
            public float tuto_home_meditation_time = 3f;
            public float tuto_v2_meditation_time = 1f;
            public string ftue_flow_id = "ftue_v4";
        }

        // Max seconds a brand-new user waits at loading for the first Remote Config fetch.
        private const float FtueFetchTimeoutSeconds = 3f;
        private string _ftueFlowDefault = "ftue_v4";
        private RemoteConfigDefaultData _defaultData = new RemoteConfigDefaultData();
        private bool _defaultsLoaded;
        private bool _firebaseReady;
        private bool _initializing;
        private UniTask _initTask;

        public void LoadDefaults()
        {
            if (_defaultsLoaded) return;
            _defaultsLoaded = true;

            _defaultData = new RemoteConfigDefaultData();
            var json = ResourcesLoader.LoadText(ResourcesPath.Config.RemoteConfigDefault);
            if (json != null)
            {
                UnityEngine.JsonUtility.FromJsonOverwrite(json.text, _defaultData);
            }
            else
            {
                LogManager.LogWarning($"[RemoteConfigService] Resources/{ResourcesPath.Config.RemoteConfigDefault}.json not found; using hardcoded defaults.");
            }

            if (!string.IsNullOrEmpty(_defaultData.ftue_flow_id))
                _ftueFlowDefault = _defaultData.ftue_flow_id;
        }

        public UniTask InitAsync()
        {
            if (IsInitialized) return UniTask.CompletedTask;
            if (_initializing) return _initTask;
            _initTask = InitInternalAsync().Preserve();
            return _initTask;
        }

        private async UniTask InitInternalAsync()
        {
            _initializing = true;
            try
            {
                LoadDefaults();

                bool firebaseReady = await FirebaseBootstrap.EnsureInitializedAsync();
                if (!firebaseReady)
                {
                    LogManager.LogWarning("[RemoteConfigService] Firebase not ready, using local defaults only.");
                    IsInitialized = true;
                    if (Spiro.Tutorial.NewFlow.TutorialSystem.NeedsRemoteFlowAssignment())
                        Spiro.Tutorial.NewFlow.TutorialSystem.Instance.ApplyRemoteFlow(GetFtueFlowId());
                    return;
                }

                var rc = FirebaseRemoteConfig.DefaultInstance;
                var defaults = new Dictionary<string, object>
                {
                    { "tuto_home_meditation_time", _defaultData.tuto_home_meditation_time },
                    { "tuto_v2_meditation_time", _defaultData.tuto_v2_meditation_time },
                    { "ftue_flow_id", _ftueFlowDefault }
                };
                await rc.SetDefaultsAsync(defaults);

                _firebaseReady = true;
                IsInitialized = true;

                if (Spiro.Tutorial.NewFlow.TutorialSystem.NeedsRemoteFlowAssignment())
                {
                    try
                    {
                        var fetchTask = rc.FetchAndActivateAsync().AsUniTask();
                        await UniTask.WhenAny(fetchTask, UniTask.Delay(TimeSpan.FromSeconds(FtueFetchTimeoutSeconds)));
                    }
                    catch (Exception ex)
                    {
                        LogManager.LogWarning($"[RemoteConfigService] FTUE fetch failed: {ex.Message}");
                    }
                    Spiro.Tutorial.NewFlow.TutorialSystem.Instance.ApplyRemoteFlow(GetFtueFlowId());
                }
                else
                {
                    rc.FetchAndActivateAsync().AsUniTask().Forget();
                }

                LogManager.Log($"[RemoteConfigService] Init complete. tuto_home={GetTutoHomeTime()} tuto_v2={GetTutoV2Time()}");
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[RemoteConfigService] Init exception: {ex.Message}");
                IsInitialized = true;
            }
            finally
            {
                _initializing = false;
            }
        }

        public float GetTutoHomeTime()
        {
            if (!_firebaseReady) return _defaultData?.tuto_home_meditation_time ?? 3f;
            try
            {
                return (float)FirebaseRemoteConfig.DefaultInstance.GetValue("tuto_home_meditation_time").DoubleValue;
            }
            catch
            {
                return _defaultData?.tuto_home_meditation_time ?? 3f;
            }
        }

        // Remote-configured FTUE flow id ("ftue_v4" | "ftue_v3"); falls back to the default.
        public string GetFtueFlowId()
        {
            if (!_firebaseReady) return _ftueFlowDefault;
            try
            {
                var value = FirebaseRemoteConfig.DefaultInstance.GetValue("ftue_flow_id").StringValue;
                return string.IsNullOrEmpty(value) ? _ftueFlowDefault : value;
            }
            catch
            {
                return _ftueFlowDefault;
            }
        }

        public float GetTutoV2Time()
        {
            if (!_firebaseReady) return _defaultData?.tuto_v2_meditation_time ?? 1f;
            try
            {
                return (float)FirebaseRemoteConfig.DefaultInstance.GetValue("tuto_v2_meditation_time").DoubleValue;
            }
            catch
            {
                return _defaultData?.tuto_v2_meditation_time ?? 1f;
            }
        }
    }
}
