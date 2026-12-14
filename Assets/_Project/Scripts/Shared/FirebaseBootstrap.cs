using System;
using System.IO;
using Cysharp.Threading.Tasks;
using Firebase;
using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Shared cached initializer for Firebase dependencies via
    /// <see cref="FirebaseApp.CheckAndFixDependenciesAsync"/>.
    /// Safe when Firebase config files (<c>google-services.json</c> / <c>GoogleService-Info.plist</c>
    /// / <c>google-services-desktop.json</c>) are absent: returns <c>false</c> instead of throwing.
    /// </summary>
    public static class FirebaseBootstrap
    {
        public static bool IsReady { get; private set; }

        private static UniTask<bool>? _initTask;

        public static UniTask<bool> EnsureInitializedAsync()
        {
            if (IsReady) return UniTask.FromResult(true);
            _initTask ??= InitializeInternalAsync().Preserve();
            return _initTask.Value;
        }

        private static async UniTask<bool> InitializeInternalAsync()
        {
            if (!HasFirebaseConfig())
            {
                LogManager.LogWarning("[FirebaseBootstrap] Firebase config file not found — Firebase Analytics/RemoteConfig/Crashlytics disabled.");
                return false;
            }

            try
            {
                var status = await FirebaseApp.CheckAndFixDependenciesAsync();
                IsReady = status == DependencyStatus.Available;
                if (!IsReady)
                    LogManager.LogWarning($"[FirebaseBootstrap] Firebase dependencies unavailable: {status}");
                return IsReady;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[FirebaseBootstrap] Firebase init failed: {ex.Message}");
                return false;
            }
        }

        private static bool HasFirebaseConfig()
        {
#if UNITY_EDITOR
            return File.Exists(Path.Combine(Application.streamingAssetsPath, "google-services-desktop.json"));
#elif UNITY_ANDROID || UNITY_IOS
            return true;
#else
            return File.Exists(Path.Combine(Application.streamingAssetsPath, "google-services-desktop.json"));
#endif
        }
    }
}
