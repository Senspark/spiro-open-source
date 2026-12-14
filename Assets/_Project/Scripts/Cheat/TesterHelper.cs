using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Cheat
{
    /// <summary>
    /// Backs the "Tester Mode" cheat (Server group, CheatManagerApp). See
    /// docs/tester_mode.md for the full design and the server-side contract.
    ///
    /// Created lazily on the first StartTestingAsync() call and reused after that —
    /// StartTestingAsync()/StopTesting() are safe to call repeatedly, they never spawn a second
    /// runner. Once active it
    /// keeps polling every SyncIntervalSeconds and pushing whatever changed via
    /// ServerTesterApi.UpdateTestingData, independent of scene loads, app pause/resume, or a
    /// logout/re-login (see TesterSaveData.PersistThroughLogout). Within a running session the only
    /// way to stop it is flipping the Tester Mode toggle off in the cheat panel; across an app
    /// restart, ResumeIfActive() additionally gates the resume on ServerTesterApi.IsReadyTest() —
    /// if the server no longer has this device's session cached (or can't be reached), Tester Mode
    /// is turned off locally instead of resuming.
    ///
    /// Handles two kinds of data:
    ///   • "saved"     — every SaveManager category currently on disk (SaveManager.GetSaveFileEntries()),
    ///                   diffed by content hash so only a changed category's file is ever re-sent.
    ///                   InventorySaveData, CheatSaveData, PreRegistrationRewardSaveData, and
    ///                   DeviceSaveData are excluded from this push.
    ///   • "temporary" — in-memory state that hasn't gone through SaveManager yet. Other systems opt
    ///                   in via RegisterTemporaryDataProvider(category, () => currentValue) if they
    ///                   want their live (unsaved) state included in the soak test too; nothing is
    ///                   included here by default.
    /// </summary>
    public static class TesterHelper
    {
        private const float SyncIntervalSeconds = 5f;

        private static TesterHelperRunner _runner;
        private static bool _fullSyncPending;

        private static readonly Dictionary<string, Func<object>> _temporaryProviders = new();
        private static readonly Dictionary<string, string> _temporarySignatures = new();

        public static bool IsActive => SaveManager.Get<TesterSaveData>().isTesting;

        /// <summary>
        /// Fires whenever <see cref="IsActive"/> changes as a result of something other than the
        /// caller's own optimistic UI update — i.e. the boot-time readiness check turning Tester
        /// Mode off, or a start_testing call resolving after the toggle was already shown. Lets
        /// CheatPanelUI keep the toggle's visual in sync with the real, server-confirmed state
        /// instead of trusting whatever it drew at build time.
        /// </summary>
        public static event Action<bool> OnActiveChanged;

        // ── Public API ──────────────────────────────────────────────────────────

        /// <summary>
        /// Generates a fresh 6-digit code and awaits start_testing before marking Tester Mode
        /// active — isTesting only flips true, the push loop only starts, and a code is only
        /// handed back for display once the server has actually accepted the session. On failure
        /// nothing is persisted and nothing starts, so a network hiccup can't leave the device
        /// silently "on" with no session the server knows about.
        /// </summary>
        public static async Task<(bool Success, int[] Numbers, string Error)> StartTestingAsync()
        {
            var numbers = GenerateTestCode();

            ApiResponse<object> resp;
            try
            {
                resp = await ServerTesterApi.StartTesting(numbers);
            }
            catch (Exception ex)
            {
                return (false, numbers, ex.Message);
            }

            if (!resp.Success)
                return (false, numbers, resp.Error?.Message ?? "Unknown error");

            var d = SaveManager.Get<TesterSaveData>();
            d.isTesting = true;
            SaveManager.Save(d);
            SaveManager.Flush();

            _fullSyncPending = true; // next tick re-sends every category, not just diffs
            EnsureRunner();
            _runner.StartLoop();

            OnActiveChanged?.Invoke(true);
            return (true, numbers, null);
        }

        /// <summary>The only thing that stops the push loop — called from the cheat panel toggle.</summary>
        public static void StopTesting()
        {
            var d = SaveManager.Get<TesterSaveData>();
            d.isTesting = false;
            SaveManager.Save(d);
            SaveManager.Flush();

            _runner?.StopLoop();
            OnActiveChanged?.Invoke(false);
        }

        /// <summary>
        /// Called once at boot (after login is confirmed) so a soak test that was running before
        /// the app closed keeps running — does NOT regenerate the code or re-call start_testing,
        /// it just resumes the diff/push loop for the still-active session, gated on the server
        /// still recognizing this session (see <see cref="ResumeIfActiveAsync"/>).
        /// </summary>
        public static void ResumeIfActive()
        {
            if (!CheatManagerApp.CheatsEnabled) return;
            if (!IsActive) return;

            ResumeIfActiveAsync();
        }

        /// <summary>
        /// Asks the server (is_ready_test) whether it still has a cached testing session for this
        /// device before resuming the push loop. True → resume as normal. False, or the call
        /// failing/timing out (unreachable server counts the same as false), → this device's
        /// Tester Mode is turned off locally (isTesting = false) and the loop is never started, so
        /// no update_testing_data calls go out for a session the server has already forgotten.
        /// </summary>
        private static async void ResumeIfActiveAsync()
        {
            try
            {
                var resp = await ServerTesterApi.IsReadyTest();
                bool ready = resp.Success && (resp.Data?.Ready ?? false);
                if (!ready)
                {
                    var d = SaveManager.Get<TesterSaveData>();
                    d.isTesting = false;
                    SaveManager.Save(d);
                    SaveManager.Flush();
                    LogManager.LogWarning("[TesterHelper] is_ready_test returned false (or unreachable) — Tester Mode turned off for this device.");
                    OnActiveChanged?.Invoke(false);
                    return;
                }

                EnsureRunner();
                _runner.StartLoop();
            }
            catch (Exception ex)
            {

                // Treat an unexpected exception the same as "not ready" — a device that fails this
                // check by throwing rather than returning a clean failure should still end up off,
                // not stuck with whatever isTesting happened to be beforehand.
                var d = SaveManager.Get<TesterSaveData>();
                d.isTesting = false;
                SaveManager.Save(d);
                SaveManager.Flush();
                OnActiveChanged?.Invoke(false);
            }
        }

        /// <summary>
        /// Lets another system feed its own not-yet-saved state into the soak test. `provider` is
        /// called on every tick while Tester Mode is active; its return value is diffed the same
        /// way as a saved category (only pushed when it actually changed).
        /// </summary>
        public static void RegisterTemporaryDataProvider(string category, Func<object> provider)
        {
            if (string.IsNullOrEmpty(category) || provider == null) return;
            _temporaryProviders[category] = provider;
        }

        // ── Runner lifecycle ───────────────────────────────────────────────────

        private static void EnsureRunner()
        {
            if (_runner != null) return;

            var go = new GameObject("TesterHelperRunner") { hideFlags = HideFlags.HideInHierarchy };
            UnityEngine.Object.DontDestroyOnLoad(go);
            _runner = go.AddComponent<TesterHelperRunner>();
        }

        private static int[] GenerateTestCode()
        {
            var numbers = new int[6];
            for (int i = 0; i < numbers.Length; i++)
                numbers[i] = UnityEngine.Random.Range(0, 10);
            return numbers;
        }

        // ── Sync tick (called by TesterHelperRunner) ──────────────────────────

        internal static async UniTask SyncTickAsync()
        {
            if (!IsActive) return;

            bool forceAll = _fullSyncPending;
            _fullSyncPending = false;

            var d = SaveManager.Get<TesterSaveData>();
            d.categorySignatures ??= new Dictionary<string, string>();
            bool signaturesChanged = false;

            foreach (var entry in SaveManager.GetSaveFileEntries())
            {
                if (entry.CategoryType == typeof(TesterSaveData)) continue; // never sync our own bookkeeping file
                if (entry.CategoryType == typeof(InventorySaveData)) continue; // excluded from Tester Mode sync
                if (entry.CategoryType == typeof(CheatSaveData)) continue; // excluded from Tester Mode sync
                if (entry.CategoryType == typeof(PreRegistrationRewardSaveData)) continue; // excluded from Tester Mode sync
                if (entry.CategoryType == typeof(DeviceSaveData)) continue; // excluded from Tester Mode sync
                if (entry.CategoryType == typeof(AudioSaveData)) continue; // excluded from Tester Mode sync

                if (!IsActive) break; // StopTesting() may have fired mid-loop

                string json;
                try
                {
                    json = SaveManager.DecryptSaveFile(entry.FullPath);
                }
                catch (Exception ex)
                {
                    continue;
                }

                object data;
                try
                {
                    var token = JToken.Parse(json);
                    // Every delta-sync manager persists its own last-synced baseline dict as a field
                    // ending in "Signatures" (syncSignatures, personalBestSignatures, rewardSignatures,
                    // ... — see delta_sync_client.md, a reusable pattern more managers adopt over time).
                    // That's bookkeeping for each manager's own real-sync push, not test-visible data —
                    // strip all of them so they neither get sent nor cause a spurious "changed" hash
                    // when the real fields didn't change.
                    if (token is JObject obj)
                    {
                        foreach (var prop in obj.Properties().Where(p => p.Name.EndsWith("Signatures", StringComparison.Ordinal)).ToList())
                            prop.Remove();
                    }
                    data = token;
                }
                catch { data = json; } // not valid JSON for some reason — still send it raw rather than drop it

                string hash = ComputeHash(data is JToken dataToken ? dataToken.ToString(Formatting.None) : json);
                if (!forceAll && d.categorySignatures.TryGetValue(entry.CategoryName, out var prevHash) && prevHash == hash)
                    continue; // unchanged since last successful push

                var resp = await ServerTesterApi.UpdateTestingData(entry.CategoryName, "saved", data);
                if (resp.Success)
                {
                    d.categorySignatures[entry.CategoryName] = hash;
                    signaturesChanged = true;
                }
            }

            foreach (var kv in _temporaryProviders)
            {
                if (!IsActive) break;

                object value;
                try { value = kv.Value(); }
                catch (Exception ex)
                {
                    continue;
                }
                if (value == null) continue;

                string json = JsonConvert.SerializeObject(value);
                string hash = ComputeHash(json);
                if (!forceAll && _temporarySignatures.TryGetValue(kv.Key, out var prevHash) && prevHash == hash)
                    continue;

                var resp = await ServerTesterApi.UpdateTestingData(kv.Key, "temporary", value);
                if (resp.Success) _temporarySignatures[kv.Key] = hash;
            }

            if (signaturesChanged)
            {
                SaveManager.Save(d);
                SaveManager.Flush();
            }
        }

        internal static float SyncInterval => SyncIntervalSeconds;

        private static string ComputeHash(string text)
        {
            using var sha256 = SHA256.Create();
            var bytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(text ?? string.Empty));
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }
    }
}
