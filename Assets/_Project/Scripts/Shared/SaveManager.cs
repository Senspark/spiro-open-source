using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Spiro.Inventory;
using Spiro.Shop;
using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Central static gateway for ALL local save data.
    ///
    /// Storage format: one AES-encrypted JSON file per <see cref="SaveData"/> subclass under
    /// Application.persistentDataPath/save/. Each subclass's fields ARE the set of values valid
    /// for that category — there are no separate key strings. Writes are write-behind — Save()
    /// marks the type dirty in memory; Flush() debounces the actual disk write (see below), and
    /// SaveManagerLifecycle forces an immediate write on app pause/quit.
    ///
    /// Usage:
    ///   var avatar = SaveManager.Get&lt;AvatarSaveData&gt;();
    ///   avatar.body = 3;
    ///   SaveManager.Save(avatar);
    ///   SaveManager.Flush();
    ///
    /// Rules:
    ///   • Every class in the project must call SaveManager instead of touching PlayerPrefs or
    ///     files directly.
    ///   • All save-data field definitions live under Shared/SaveData/ — do NOT declare save
    ///     fields elsewhere.
    ///   • Get&lt;T&gt;() returns the live cached instance, but mutating its fields does not by
    ///     itself queue a write — Save&lt;T&gt;() must still be called to mark the type dirty.
    ///   • Flush() coalesces bursts of nearby calls into a single write, FlushDebounceMs apart —
    ///     it does not write synchronously. Call SaveManager.FlushImmediate() when a write must
    ///     complete before the next line of code runs (e.g. right before an operation that must
    ///     survive an immediate crash). SaveManagerLifecycle already does this on app pause/quit.
    ///
    /// Migration: on first launch after the original PlayerPrefs -> per-category refactor,
    /// <see cref="MigrateFromPlayerPrefsIfNeeded"/> (registered via [RuntimeInitializeOnLoadMethod],
    /// so it runs before any scene/manager reads data) copies every legacy PlayerPrefs value into
    /// the new per-category store and deletes the PlayerPrefs key, so it costs nothing on
    /// subsequent launches. This migration path is meant to be temporary — safe to delete (this
    /// method and the bootstrap call) once old clients have all upgraded past it.
    /// </summary>
    public static class SaveManager
    {
        // ══════════════════════════════════════════════════════════════════════════
        //  BOOTSTRAP
        // ══════════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Runs once, before the first scene loads — earlier than any manager's first data read.
        /// Migrates any legacy PlayerPrefs data, then installs the pause/quit flush hook.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap()
        {
            StartupTimer.Log("SaveManager.Bootstrap start");
            MigrateFromPlayerPrefsIfNeeded();
            StartupTimer.Log("SaveManager.Bootstrap done (PlayerPrefs migration checked)");

            var lifecycleObject = new GameObject("SaveManagerLifecycle")
            {
                hideFlags = HideFlags.HideInHierarchy
            };
            lifecycleObject.AddComponent<SaveManagerLifecycle>();
            UnityEngine.Object.DontDestroyOnLoad(lifecycleObject);
        }

        // ══════════════════════════════════════════════════════════════════════════
        //  TYPE REGISTRY (one-time reflection scan, NOT per-frame)
        // ══════════════════════════════════════════════════════════════════════════

        private static Type[] _allSaveDataTypes;

        private static Type[] AllSaveDataTypes() => _allSaveDataTypes ??= typeof(SaveData).Assembly
            .GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(SaveData).IsAssignableFrom(t))
            .ToArray();

        // ══════════════════════════════════════════════════════════════════════════
        //  IN-MEMORY STORE
        // ══════════════════════════════════════════════════════════════════════════

        private static readonly Dictionary<Type, SaveData> _cache = new();
        private static readonly HashSet<Type> _dirty = new();

        // Cancel-and-restart debounce window for Flush() — same idiom as the server-push
        // debounce in BalancesManager/AchievementManager/DailyManager, applied to the local
        // disk write instead.
        private const int FlushDebounceMs = 300;
        private static CancellationTokenSource _flushCts;

        /// <summary>Returns the live cached instance for T, lazily loading it from disk on first access.</summary>
        public static T Get<T>() where T : SaveData, new()
        {
            if (_cache.TryGetValue(typeof(T), out SaveData existing)) return (T)existing;

            T loaded = SaveStore.Load<T>(SaveStore.PathFor(new T().FileName));
            _cache[typeof(T)] = loaded;
            return loaded;
        }

        /// <summary>Marks T dirty so it is written to disk on the next Flush().</summary>
        public static void Save<T>(T data) where T : SaveData
        {
            _cache[typeof(T)] = data;
            _dirty.Add(typeof(T));
        }

        /// <summary>
        /// Requests a write of every dirty category's file, coalesced with any other Flush()
        /// call within the next FlushDebounceMs — a cancel-and-restart debounce, so a burst of
        /// Flush() calls a few ms apart (e.g. several managers reacting to one user action)
        /// results in one disk write instead of one per call. For a crash-risk moment where the
        /// write must happen before the next line of code runs, use FlushImmediate() instead.
        /// </summary>
        public static void Flush()
        {
            _flushCts?.Cancel();
            _flushCts = new CancellationTokenSource();
            DebouncedFlushAsync(_flushCts.Token).Forget();
        }

        private static async UniTaskVoid DebouncedFlushAsync(CancellationToken token)
        {
            try
            {
                await UniTask.Delay(FlushDebounceMs, cancellationToken: token);
                FlushImmediate();
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer Flush() call within the debounce window.
            }
        }

        /// <summary>
        /// Writes every dirty category's file to disk right now, bypassing any pending debounce.
        /// Used for crash-risk moments (SaveManagerLifecycle's pause/focus-loss/quit hooks, the
        /// boot-time PlayerPrefs migration) where the write must complete before the process
        /// might be killed or before continuing with code that depends on the write being done.
        /// </summary>
        public static void FlushImmediate()
        {
            _flushCts?.Cancel();
            _flushCts = null;
            foreach (Type type in _dirty)
            {
                SaveData data = _cache[type];
                SaveStore.Save(SaveStore.PathFor(data.FileName), data);
            }
            _dirty.Clear();
        }

        /// <summary>
        /// Wipe ALL stored data — every category, in memory and on disk — except categories whose
        /// <see cref="SaveData.PersistThroughLogout"/> is true (see that property for why).
        /// </summary>
        public static void DeleteAll()
        {
            foreach (Type type in AllSaveDataTypes())
            {
                var fresh = (SaveData)Activator.CreateInstance(type);
                if (fresh.PersistThroughLogout) continue;
                _cache[type] = fresh;
                _dirty.Remove(type);
                SaveStore.Delete(SaveStore.PathFor(fresh.FileName));
            }
        }

        // ══════════════════════════════════════════════════════════════════════════
        //  EDITOR-ONLY RAW FILE ACCESS (used by SaveManagerEditorTools)
        // ══════════════════════════════════════════════════════════════════════════

        /// <summary>One entry in the on-disk save folder, as surfaced to editor tooling.</summary>
        public readonly struct SaveFileEntry
        {
            public readonly Type CategoryType;
            public readonly string CategoryName;
            public readonly string FullPath;

            public SaveFileEntry(Type categoryType, string categoryName, string fullPath)
            {
                CategoryType = categoryType;
                CategoryName = categoryName;
                FullPath = fullPath;
            }
        }

        /// <summary>Directory every category's encrypted save file lives under.</summary>
        public static string GetSaveDirectory() => SaveStore.SaveDirectory;

        /// <summary>
        /// Lists every category whose save file currently exists on disk, for editor tooling that
        /// needs to present a pickable list. Categories that have never been saved (no file yet)
        /// are omitted.
        /// </summary>
        public static List<SaveFileEntry> GetSaveFileEntries()
        {
            var entries = new List<SaveFileEntry>();
            foreach (Type type in AllSaveDataTypes())
            {
                var fresh = (SaveData)Activator.CreateInstance(type);
                string path = SaveStore.PathFor(fresh.FileName);
                if (System.IO.File.Exists(path))
                    entries.Add(new SaveFileEntry(type, type.Name, path));
            }
            return entries;
        }

        /// <summary>Decrypts a save file to raw JSON text. Throws if the file is missing, corrupt, or tampered.</summary>
        public static string DecryptSaveFile(string filePath) => SaveStore.DecryptFile(filePath);

        /// <summary>
        /// Encrypts JSON text back to a save file. If <paramref name="categoryType"/> is provided,
        /// also drops that type's in-memory cache entry (if any) so a subsequent <see cref="Get{T}"/>
        /// re-reads the just-written file instead of returning a stale cached instance — relevant
        /// only if this is called while the app is running in the same process (e.g. Play Mode).
        /// </summary>
        public static void EncryptSaveFile(string filePath, string json, Type categoryType = null)
        {
            SaveStore.EncryptToFile(filePath, json);
            if (categoryType != null)
            {
                _cache.Remove(categoryType);
                _dirty.Remove(categoryType);
            }
        }

        // ══════════════════════════════════════════════════════════════════════════
        //  MIGRATION FROM PLAYERPREFS (legacy clients only — safe to delete later)
        // ══════════════════════════════════════════════════════════════════════════

        /// <summary>Legacy JsonUtility wrapper shape: {"items":[...]}. Parsed with Newtonsoft, which reads it fine.</summary>
        private class LegacyItemsWrapper<T> { public List<T> items; }

        private class LegacySyncEntry { public int id; public string sig; }

        private class LegacySelectedIds { public List<int> ids; }

        private static List<T> LegacyItems<T>(string json)
            => JsonConvert.DeserializeObject<LegacyItemsWrapper<T>>(json)?.items ?? new List<T>();

        private static Dictionary<int, string> LegacySyncDict(string json)
            => LegacyItems<LegacySyncEntry>(json).ToDictionary(e => e.id, e => e.sig);

        /// <summary>
        /// Mirrors the pre-refactor GetLong's legacy-fallback logic: read as a decimal string
        /// first (the modern encoding), and fall back to a plain int for values written by even
        /// older builds that stored balances as an int.
        /// </summary>
        private static long LegacyGetLong(string key, long defaultValue = 0)
        {
            string raw = PlayerPrefs.GetString(key, null);
            if (raw != null && long.TryParse(raw, out long parsed)) return parsed;
            if (PlayerPrefs.HasKey(key)) return PlayerPrefs.GetInt(key, (int)defaultValue);
            return defaultValue;
        }

        /// <summary>
        /// One-time migration: copies every legacy PlayerPrefs value into the new per-category
        /// encrypted store, then deletes it from PlayerPrefs. Idempotent — once a key is deleted,
        /// later launches simply find nothing to migrate for it. Grouped by target type: Get&lt;T&gt;()
        /// once per type, one `if (PlayerPrefs.HasKey(...))` block per field, Save&lt;T&gt;() once per
        /// type if anything changed. Intentionally verbose/manual rather than data-driven — this is
        /// temporary, one-time code, same as the table it replaces.
        /// </summary>
        private static void MigrateFromPlayerPrefsIfNeeded()
        {
            try
            {
                bool migratedAny = false;

                // Captured up front, before any deletions below, since the Tutorial block needs
                // to know whether "user_guestName" existed in *legacy* PlayerPrefs — by the time
                // the Tutorial block runs, the UserCredentials block below will have already
                // deleted it.
                bool hadGuestName = PlayerPrefs.HasKey("user_guestName");
                bool hadTutorialMainStateKey = PlayerPrefs.HasKey("tutorial_main_state");

                // ── UserCredentials ──────────────────────────────────────────────────
                {
                    var d = Get<UserCredentialsSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("user_guestName")) { d.guestName = PlayerPrefs.GetString("user_guestName"); PlayerPrefs.DeleteKey("user_guestName"); touched = true; }
                    if (PlayerPrefs.HasKey("user_clientSecret")) { d.clientSecret = PlayerPrefs.GetString("user_clientSecret"); PlayerPrefs.DeleteKey("user_clientSecret"); touched = true; }
                    if (PlayerPrefs.HasKey("user_userName")) { d.userName = PlayerPrefs.GetString("user_userName"); PlayerPrefs.DeleteKey("user_userName"); touched = true; }
                    if (PlayerPrefs.HasKey("user_googleLinked")) { d.googleLinked = PlayerPrefs.GetInt("user_googleLinked") == 1; PlayerPrefs.DeleteKey("user_googleLinked"); touched = true; }
                    if (PlayerPrefs.HasKey("user_googleJwt")) { d.googleJwt = PlayerPrefs.GetString("user_googleJwt"); PlayerPrefs.DeleteKey("user_googleJwt"); touched = true; }
                    if (PlayerPrefs.HasKey("user_googleId")) { d.googleId = PlayerPrefs.GetString("user_googleId"); PlayerPrefs.DeleteKey("user_googleId"); touched = true; }
                    if (PlayerPrefs.HasKey("user_googleEmail")) { d.googleEmail = PlayerPrefs.GetString("user_googleEmail"); PlayerPrefs.DeleteKey("user_googleEmail"); touched = true; }
                    if (PlayerPrefs.HasKey("guestName")) { if (string.IsNullOrEmpty(d.guestName)) d.guestName = PlayerPrefs.GetString("guestName"); PlayerPrefs.DeleteKey("guestName"); touched = true; }
                    if (PlayerPrefs.HasKey("user_appleLinked")) { d.appleLinked = PlayerPrefs.GetInt("user_appleLinked") == 1; PlayerPrefs.DeleteKey("user_appleLinked"); touched = true; }
                    if (PlayerPrefs.HasKey("user_appleIdentityToken")) { d.appleIdentityToken = PlayerPrefs.GetString("user_appleIdentityToken"); PlayerPrefs.DeleteKey("user_appleIdentityToken"); touched = true; }
                    if (PlayerPrefs.HasKey("user_appleId")) { d.appleId = PlayerPrefs.GetString("user_appleId"); PlayerPrefs.DeleteKey("user_appleId"); touched = true; }
                    if (PlayerPrefs.HasKey("user_appleEmail")) { d.appleEmail = PlayerPrefs.GetString("user_appleEmail"); PlayerPrefs.DeleteKey("user_appleEmail"); touched = true; }
                    if (PlayerPrefs.HasKey("user_appleFullName")) { d.appleFullName = PlayerPrefs.GetString("user_appleFullName"); PlayerPrefs.DeleteKey("user_appleFullName"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Auth ─────────────────────────────────────────────────────────────
                {
                    var d = Get<AuthSaveData>();
                    if (PlayerPrefs.HasKey("auth_isLinked"))
                    {
                        d.isLinked = PlayerPrefs.GetInt("auth_isLinked") == 1;
                        PlayerPrefs.DeleteKey("auth_isLinked");
                        Save(d);
                        migratedAny = true;
                    }
                }

                // ── Subscription ─────────────────────────────────────────────────────
                {
                    var d = Get<SubscriptionSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("has_active_subs")) { d.hasActiveSubs = PlayerPrefs.GetInt("has_active_subs") == 1; PlayerPrefs.DeleteKey("has_active_subs"); touched = true; }
                    if (PlayerPrefs.HasKey("user_isPremium")) { d.isPremium = PlayerPrefs.GetInt("user_isPremium") == 1; PlayerPrefs.DeleteKey("user_isPremium"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Device ───────────────────────────────────────────────────────────
                {
                    var d = Get<DeviceSaveData>();
                    if (PlayerPrefs.HasKey("device-info"))
                    {
                        d.deviceInfo = PlayerPrefs.GetString("device-info");
                        PlayerPrefs.DeleteKey("device-info");
                        Save(d);
                        migratedAny = true;
                    }
                }

                // ── SpiritLevel ──────────────────────────────────────────────────────
                {
                    var d = Get<SpiritLevelSaveData>();
                    if (PlayerPrefs.HasKey("spiritLevel"))
                    {
                        d.level = PlayerPrefs.GetInt("spiritLevel");
                        PlayerPrefs.DeleteKey("spiritLevel");
                        Save(d);
                        migratedAny = true;
                    }
                }

                // ── Activity ─────────────────────────────────────────────────────────
                {
                    var d = Get<ActivitySaveData>();
                    if (PlayerPrefs.HasKey("selectedActivity"))
                    {
                        d.selectedActivity = (ActivityType)PlayerPrefs.GetInt("selectedActivity");
                        PlayerPrefs.DeleteKey("selectedActivity");
                        Save(d);
                        migratedAny = true;
                    }
                }

                // ── Avatar ───────────────────────────────────────────────────────────
                {
                    var d = Get<AvatarSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("avatar_body")) { d.body = PlayerPrefs.GetInt("avatar_body"); PlayerPrefs.DeleteKey("avatar_body"); touched = true; }
                    if (PlayerPrefs.HasKey("avatar_glasses")) { d.glasses = PlayerPrefs.GetInt("avatar_glasses"); PlayerPrefs.DeleteKey("avatar_glasses"); touched = true; }
                    if (PlayerPrefs.HasKey("avatar_beard")) { d.beard = PlayerPrefs.GetInt("avatar_beard"); PlayerPrefs.DeleteKey("avatar_beard"); touched = true; }
                    if (PlayerPrefs.HasKey("avatar_emotion")) { d.emotion = PlayerPrefs.GetInt("avatar_emotion"); PlayerPrefs.DeleteKey("avatar_emotion"); touched = true; }
                    if (PlayerPrefs.HasKey("avatar_hair")) { d.hair = PlayerPrefs.GetInt("avatar_hair"); PlayerPrefs.DeleteKey("avatar_hair"); touched = true; }
                    if (PlayerPrefs.HasKey("avatar_hat")) { d.hat = PlayerPrefs.GetInt("avatar_hat"); PlayerPrefs.DeleteKey("avatar_hat"); touched = true; }
                    if (PlayerPrefs.HasKey("avatar_clothesColor")) { d.clothesColor = PlayerPrefs.GetString("avatar_clothesColor"); PlayerPrefs.DeleteKey("avatar_clothesColor"); touched = true; }
                    if (PlayerPrefs.HasKey("avatar_skinColor")) { d.skinColor = PlayerPrefs.GetString("avatar_skinColor"); PlayerPrefs.DeleteKey("avatar_skinColor"); touched = true; }
                    if (PlayerPrefs.HasKey("avatar_beardColor")) { d.beardColor = PlayerPrefs.GetString("avatar_beardColor"); PlayerPrefs.DeleteKey("avatar_beardColor"); touched = true; }
                    if (PlayerPrefs.HasKey("avatar_hairColor")) { d.hairColor = PlayerPrefs.GetString("avatar_hairColor"); PlayerPrefs.DeleteKey("avatar_hairColor"); touched = true; }
                    if (PlayerPrefs.HasKey("avatar_hatColor")) { d.hatColor = PlayerPrefs.GetString("avatar_hatColor"); PlayerPrefs.DeleteKey("avatar_hatColor"); touched = true; }
                    if (PlayerPrefs.HasKey("avatar_glassesColor")) { d.glassesColor = PlayerPrefs.GetString("avatar_glassesColor"); PlayerPrefs.DeleteKey("avatar_glassesColor"); touched = true; }
                    if (PlayerPrefs.HasKey("avatar_backgroundColor")) { d.backgroundColor = PlayerPrefs.GetString("avatar_backgroundColor"); PlayerPrefs.DeleteKey("avatar_backgroundColor"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Settings ─────────────────────────────────────────────────────────
                {
                    var d = Get<SettingsSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("music")) { d.music = PlayerPrefs.GetInt("music") == 1; PlayerPrefs.DeleteKey("music"); touched = true; }
                    if (PlayerPrefs.HasKey("sound")) { d.sound = PlayerPrefs.GetInt("sound") == 1; PlayerPrefs.DeleteKey("sound"); touched = true; }
                    if (PlayerPrefs.HasKey("notification")) { d.notification = PlayerPrefs.GetInt("notification") == 1; PlayerPrefs.DeleteKey("notification"); touched = true; }
                    // Legacy SFX key AudioController actually honored. Unified onto d.sound; migrate
                    // it last so, on an old install where it diverged from the UI's "sound" key, the
                    // value that was really controlling SFX wins.
                    if (PlayerPrefs.HasKey("SOUND_ENABLED")) { d.sound = PlayerPrefs.GetInt("SOUND_ENABLED") == 1; PlayerPrefs.DeleteKey("SOUND_ENABLED"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Effects ──────────────────────────────────────────────────────────
                {
                    var d = Get<EffectsSaveData>();
                    if (PlayerPrefs.HasKey("effect_preset"))
                    {
                        d.preset = (Preset)PlayerPrefs.GetInt("effect_preset");
                        PlayerPrefs.DeleteKey("effect_preset");
                        Save(d);
                        migratedAny = true;
                    }
                }

                // ── Notifications ────────────────────────────────────────────────────
                {
                    var d = Get<NotificationsSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("notification_group_1_ids")) { d.group1Ids = JsonConvert.DeserializeObject<Dictionary<string, int>>(PlayerPrefs.GetString("notification_group_1_ids")) ?? new(); PlayerPrefs.DeleteKey("notification_group_1_ids"); touched = true; }
                    if (PlayerPrefs.HasKey("notification_group_2_id")) { d.group2Id = PlayerPrefs.GetString("notification_group_2_id"); PlayerPrefs.DeleteKey("notification_group_2_id"); touched = true; }
                    if (PlayerPrefs.HasKey("notification_group_3_ids")) { d.group3Ids = JsonConvert.DeserializeObject<Dictionary<string, int>>(PlayerPrefs.GetString("notification_group_3_ids")) ?? new(); PlayerPrefs.DeleteKey("notification_group_3_ids"); touched = true; }
                    if (PlayerPrefs.HasKey("notification_group_1_test")) { d.group1Test = JsonConvert.DeserializeObject<Dictionary<string, string>>(PlayerPrefs.GetString("notification_group_1_test")) ?? new(); PlayerPrefs.DeleteKey("notification_group_1_test"); touched = true; }
                    if (PlayerPrefs.HasKey("notification_group_2_test")) { d.group2Test = PlayerPrefs.GetString("notification_group_2_test"); PlayerPrefs.DeleteKey("notification_group_2_test"); touched = true; }
                    if (PlayerPrefs.HasKey("notification_group_3_test")) { d.group3Test = JsonConvert.DeserializeObject<Dictionary<string, string>>(PlayerPrefs.GetString("notification_group_3_test")) ?? new(); PlayerPrefs.DeleteKey("notification_group_3_test"); touched = true; }
                    if (PlayerPrefs.HasKey("notification_cheat_now")) { d.cheatNow = PlayerPrefs.GetString("notification_cheat_now"); PlayerPrefs.DeleteKey("notification_cheat_now"); touched = true; }
                    if (PlayerPrefs.HasKey("notification_cheat_after")) { d.cheatAfter = PlayerPrefs.GetString("notification_cheat_after"); PlayerPrefs.DeleteKey("notification_cheat_after"); touched = true; }
                    if (PlayerPrefs.HasKey("notification_permission_asked")) { d.permissionAsked = PlayerPrefs.GetInt("notification_permission_asked") == 1; PlayerPrefs.DeleteKey("notification_permission_asked"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── PackPurchases ────────────────────────────────────────────────────
                {
                    var d = Get<PackPurchasesSaveData>();
                    if (PlayerPrefs.HasKey("pack_purchases"))
                    {
                        d.items = JsonConvert.DeserializeObject<List<PackPurchaseItem>>(PlayerPrefs.GetString("pack_purchases")) ?? new();
                        PlayerPrefs.DeleteKey("pack_purchases");
                        Save(d);
                        migratedAny = true;
                    }
                }

                // ── ShopAds ──────────────────────────────────────────────────────────
                {
                    var d = Get<ShopAdsSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("shop_ads_diamond")) { d.diamondAdsUsed = PlayerPrefs.GetInt("shop_ads_diamond"); PlayerPrefs.DeleteKey("shop_ads_diamond"); touched = true; }
                    if (PlayerPrefs.HasKey("shop_ads_diamond_date")) { d.diamondAdsDate = PlayerPrefs.GetString("shop_ads_diamond_date"); PlayerPrefs.DeleteKey("shop_ads_diamond_date"); touched = true; }
                    if (PlayerPrefs.HasKey("shop_meditation_enabled")) { d.meditationEnabled = PlayerPrefs.GetInt("shop_meditation_enabled") == 1; PlayerPrefs.DeleteKey("shop_meditation_enabled"); touched = true; }
                    if (PlayerPrefs.HasKey("ads_interstitial_enable")) { PlayerPrefs.DeleteKey("ads_interstitial_enable"); }
                    if (PlayerPrefs.HasKey("ads_rewarded_enable")) { d.adsRewardedEnabled = PlayerPrefs.GetInt("ads_rewarded_enable") == 1; PlayerPrefs.DeleteKey("ads_rewarded_enable"); touched = true; }
                    if (PlayerPrefs.HasKey("ads_banner_enable")) { PlayerPrefs.DeleteKey("ads_banner_enable"); }
                    if (PlayerPrefs.HasKey("ads_test_mode")) { d.adsTestMode = PlayerPrefs.GetInt("ads_test_mode") == 1; PlayerPrefs.DeleteKey("ads_test_mode"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Meditation ───────────────────────────────────────────────────────
                {
                    var d = Get<MeditationSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("meditation_play_mode")) { d.playMode = PlayerPrefs.GetString("meditation_play_mode"); PlayerPrefs.DeleteKey("meditation_play_mode"); touched = true; }
                    if (PlayerPrefs.HasKey("manual_data")) { d.manualConfig = JsonConvert.DeserializeObject<ManualConfigData>(PlayerPrefs.GetString("manual_data")) ?? new(); PlayerPrefs.DeleteKey("manual_data"); touched = true; }
                    if (PlayerPrefs.HasKey("sport_mode")) { d.sportMode = PlayerPrefs.GetString("sport_mode"); PlayerPrefs.DeleteKey("sport_mode"); touched = true; }
                    // "toggle_state" / "last-meditation-time" intentionally dropped — no live reader anywhere.
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Cheat ────────────────────────────────────────────────────────────
                {
                    var d = Get<CheatSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("cheat_time_meditation")) { d.cheatTimeMeditation = PlayerPrefs.GetInt("cheat_time_meditation") == 1; PlayerPrefs.DeleteKey("cheat_time_meditation"); touched = true; }
                    else if (PlayerPrefs.HasKey("cheat_meditation_time")) { d.cheatTimeMeditation = PlayerPrefs.GetInt("cheat_meditation_time") == 1; touched = true; }
                    if (PlayerPrefs.HasKey("cheat_meditation_time")) PlayerPrefs.DeleteKey("cheat_meditation_time");
                    if (PlayerPrefs.HasKey("cheat_background")) { d.cheatBackground = PlayerPrefs.GetInt("cheat_background") == 1; PlayerPrefs.DeleteKey("cheat_background"); touched = true; }
                    if (PlayerPrefs.HasKey("cheat_pedestal")) { d.cheatPedestal = PlayerPrefs.GetInt("cheat_pedestal") == 1; PlayerPrefs.DeleteKey("cheat_pedestal"); touched = true; }
                    if (PlayerPrefs.HasKey("cheat_decor")) { d.cheatDecor = PlayerPrefs.GetInt("cheat_decor") == 1; PlayerPrefs.DeleteKey("cheat_decor"); touched = true; }
                    if (PlayerPrefs.HasKey("cheat_scale_fish")) { d.cheatScaleFish = PlayerPrefs.GetInt("cheat_scale_fish") == 1; PlayerPrefs.DeleteKey("cheat_scale_fish"); touched = true; }
                    if (PlayerPrefs.HasKey("cheat_shuffle")) { d.cheatShuffle = PlayerPrefs.GetInt("cheat_shuffle") == 1; PlayerPrefs.DeleteKey("cheat_shuffle"); touched = true; }
                    if (PlayerPrefs.HasKey("cheat_fab_visible")) { d.fabVisible = PlayerPrefs.GetInt("cheat_fab_visible") == 1; PlayerPrefs.DeleteKey("cheat_fab_visible"); touched = true; }
                    if (PlayerPrefs.HasKey("cheat_fab_pos_x")) { d.fabPosX = PlayerPrefs.GetFloat("cheat_fab_pos_x"); PlayerPrefs.DeleteKey("cheat_fab_pos_x"); touched = true; }
                    if (PlayerPrefs.HasKey("cheat_fab_pos_y")) { d.fabPosY = PlayerPrefs.GetFloat("cheat_fab_pos_y"); PlayerPrefs.DeleteKey("cheat_fab_pos_y"); touched = true; }
                    if (PlayerPrefs.HasKey("internal_log")) PlayerPrefs.DeleteKey("internal_log");
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Streak ───────────────────────────────────────────────────────────
                {
                    var d = Get<StreakSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("streak_meditation_count")) { d.meditationCount = PlayerPrefs.GetInt("streak_meditation_count"); PlayerPrefs.DeleteKey("streak_meditation_count"); touched = true; }
                    if (PlayerPrefs.HasKey("streak_meditation_date")) { d.meditationDate = PlayerPrefs.GetString("streak_meditation_date"); PlayerPrefs.DeleteKey("streak_meditation_date"); touched = true; }
                    if (PlayerPrefs.HasKey("streak_meditation_claimed")) { d.meditationClaimed = PlayerPrefs.GetInt("streak_meditation_claimed") == 1; PlayerPrefs.DeleteKey("streak_meditation_claimed"); touched = true; }
                    if (PlayerPrefs.HasKey("streak_walk_count")) { d.walkCount = PlayerPrefs.GetInt("streak_walk_count"); PlayerPrefs.DeleteKey("streak_walk_count"); touched = true; }
                    if (PlayerPrefs.HasKey("streak_walk_date")) { d.walkDate = PlayerPrefs.GetString("streak_walk_date"); PlayerPrefs.DeleteKey("streak_walk_date"); touched = true; }
                    if (PlayerPrefs.HasKey("streak_walk_claimed")) { d.walkClaimed = PlayerPrefs.GetInt("streak_walk_claimed") == 1; PlayerPrefs.DeleteKey("streak_walk_claimed"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Playtime ─────────────────────────────────────────────────────────
                {
                    var d = Get<PlaytimeSaveData>();
                    if (PlayerPrefs.HasKey("playtime"))
                    {
                        d.totalPlaytime = PlayerPrefs.GetFloat("playtime");
                        PlayerPrefs.DeleteKey("playtime");
                        Save(d);
                        migratedAny = true;
                    }
                }

                // ── Fitness ──────────────────────────────────────────────────────────
                {
                    var d = Get<FitnessSaveData>();
                    if (PlayerPrefs.HasKey("hc_install_prompt_shown_count"))
                    {
                        d.hcInstallPromptShownCount = PlayerPrefs.GetInt("hc_install_prompt_shown_count");
                        PlayerPrefs.DeleteKey("hc_install_prompt_shown_count");
                        Save(d);
                        migratedAny = true;
                    }
                }

                // ── FirstGift ────────────────────────────────────────────────────────
                {
                    var d = Get<FirstGiftSaveData>();
                    if (PlayerPrefs.HasKey("first_gift_given"))
                    {
                        d.firstGiftGiven = PlayerPrefs.GetInt("first_gift_given") == 1;
                        PlayerPrefs.DeleteKey("first_gift_given");
                        Save(d);
                        migratedAny = true;
                    }
                }

                // ── Inventory ────────────────────────────────────────────────────────
                {
                    var d = Get<InventorySaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("InventorySelectedTab")) { d.selectedTab = (InventoryTab)PlayerPrefs.GetInt("InventorySelectedTab"); PlayerPrefs.DeleteKey("InventorySelectedTab"); touched = true; }
                    if (PlayerPrefs.HasKey("InventoryAquariumTab")) { d.aquariumTab = (AquariumTab)PlayerPrefs.GetInt("InventoryAquariumTab"); PlayerPrefs.DeleteKey("InventoryAquariumTab"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Fish ─────────────────────────────────────────────────────────────
                {
                    var d = Get<FishSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("spiro_fish_id")) { d.nextId = PlayerPrefs.GetInt("spiro_fish_id"); PlayerPrefs.DeleteKey("spiro_fish_id"); touched = true; }
                    if (PlayerPrefs.HasKey("spiro_fishes")) { d.fishes = LegacyItems<FishData>(PlayerPrefs.GetString("spiro_fishes")); PlayerPrefs.DeleteKey("spiro_fishes"); touched = true; }
                    if (PlayerPrefs.HasKey("spiro_fish_sync")) { d.syncSignatures = LegacySyncDict(PlayerPrefs.GetString("spiro_fish_sync")); PlayerPrefs.DeleteKey("spiro_fish_sync"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── FishTank ─────────────────────────────────────────────────────────
                {
                    var d = Get<FishTankSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("spiro_fish_tank_id")) { d.nextId = PlayerPrefs.GetInt("spiro_fish_tank_id"); PlayerPrefs.DeleteKey("spiro_fish_tank_id"); touched = true; }
                    if (PlayerPrefs.HasKey("spiro_fish_tanks")) { d.fishTanks = LegacyItems<FishTankData>(PlayerPrefs.GetString("spiro_fish_tanks")); PlayerPrefs.DeleteKey("spiro_fish_tanks"); touched = true; }
                    if (PlayerPrefs.HasKey("spiro_fish_tank_sync")) { d.syncSignatures = LegacySyncDict(PlayerPrefs.GetString("spiro_fish_tank_sync")); PlayerPrefs.DeleteKey("spiro_fish_tank_sync"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Landscape ────────────────────────────────────────────────────────
                {
                    var d = Get<LandscapeSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("spiro_landscape_id")) { d.nextId = PlayerPrefs.GetInt("spiro_landscape_id"); PlayerPrefs.DeleteKey("spiro_landscape_id"); touched = true; }
                    if (PlayerPrefs.HasKey("spiro_landscapes")) { d.landscapes = LegacyItems<LandscapeData>(PlayerPrefs.GetString("spiro_landscapes")); PlayerPrefs.DeleteKey("spiro_landscapes"); touched = true; }
                    if (PlayerPrefs.HasKey("spiro_landscape_sync")) { d.syncSignatures = LegacySyncDict(PlayerPrefs.GetString("spiro_landscape_sync")); PlayerPrefs.DeleteKey("spiro_landscape_sync"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Balances (with the old int-fallback GetLong quirk preserved) ─────
                {
                    var d = Get<BalancesSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("balance_Token")) { d.token = LegacyGetLong("balance_Token"); PlayerPrefs.DeleteKey("balance_Token"); touched = true; }
                    if (PlayerPrefs.HasKey("balance_StarCore")) { d.starCore = LegacyGetLong("balance_StarCore"); PlayerPrefs.DeleteKey("balance_StarCore"); touched = true; }
                    if (PlayerPrefs.HasKey("balance_ZenPoint")) { d.zenPoint = LegacyGetLong("balance_ZenPoint"); PlayerPrefs.DeleteKey("balance_ZenPoint"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Audio ────────────────────────────────────────────────────────────
                {
                    var d = Get<AudioSaveData>();
                    if (PlayerPrefs.HasKey("audio-config"))
                    {
                        d.configs = JsonConvert.DeserializeObject<List<AudioConfig>>(PlayerPrefs.GetString("audio-config")) ?? new();
                        PlayerPrefs.DeleteKey("audio-config");
                        Save(d);
                        migratedAny = true;
                    }
                }

                // ── Fusion ───────────────────────────────────────────────────────────
                {
                    var d = Get<FusionSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("fusion_main_selected")) { d.mainSelectedIds = JsonConvert.DeserializeObject<LegacySelectedIds>(PlayerPrefs.GetString("fusion_main_selected"))?.ids ?? new(); PlayerPrefs.DeleteKey("fusion_main_selected"); touched = true; }
                    if (PlayerPrefs.HasKey("fusion_sub_selected")) { d.subSelectedIds = JsonConvert.DeserializeObject<LegacySelectedIds>(PlayerPrefs.GetString("fusion_sub_selected"))?.ids ?? new(); PlayerPrefs.DeleteKey("fusion_sub_selected"); touched = true; }
                    if (PlayerPrefs.HasKey("fusion_sub_rate")) { d.subRate = PlayerPrefs.GetFloat("fusion_sub_rate"); PlayerPrefs.DeleteKey("fusion_sub_rate"); touched = true; }
                    // "fusion_inv_{itemType}" entries intentionally dropped — only ever consumed by
                    // the now-deleted (unused) FusionInventoryStore.
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Daily ────────────────────────────────────────────────────────────
                {
                    var d = Get<DailySaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("daily_date")) { d.date = PlayerPrefs.GetString("daily_date"); PlayerPrefs.DeleteKey("daily_date"); touched = true; }
                    if (PlayerPrefs.HasKey("daily_starCore")) { d.starCore = PlayerPrefs.GetInt("daily_starCore"); PlayerPrefs.DeleteKey("daily_starCore"); touched = true; }
                    if (PlayerPrefs.HasKey("daily_step")) { d.step = PlayerPrefs.GetInt("daily_step"); PlayerPrefs.DeleteKey("daily_step"); touched = true; }
                    if (PlayerPrefs.HasKey("daily_starCore_claimed")) { d.starCoreClaimedMask = PlayerPrefs.GetInt("daily_starCore_claimed"); PlayerPrefs.DeleteKey("daily_starCore_claimed"); touched = true; }
                    if (PlayerPrefs.HasKey("daily_step_claimed")) { d.stepClaimedMask = PlayerPrefs.GetInt("daily_step_claimed"); PlayerPrefs.DeleteKey("daily_step_claimed"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Tutorial (+ old-account "skip tutorial" backfill) ────────────────
                {
                    var d = Get<TutorialSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("fusion_tutorial_main_state")) { d.fusionMainState = (FusionTutorialMainState)PlayerPrefs.GetInt("fusion_tutorial_main_state"); PlayerPrefs.DeleteKey("fusion_tutorial_main_state"); touched = true; }
                    if (PlayerPrefs.HasKey("fusion_tutorial_sub_state")) { d.fusionSubState = (FusionTutorialSubState)PlayerPrefs.GetInt("fusion_tutorial_sub_state"); PlayerPrefs.DeleteKey("fusion_tutorial_sub_state"); touched = true; }
                    if (hadTutorialMainStateKey) { d.mainState = (TutorialMainState)PlayerPrefs.GetInt("tutorial_main_state"); PlayerPrefs.DeleteKey("tutorial_main_state"); touched = true; }
                    if (PlayerPrefs.HasKey("tutorial_sub_state")) { d.subState = (TutorialSubState)PlayerPrefs.GetInt("tutorial_sub_state"); PlayerPrefs.DeleteKey("tutorial_sub_state"); touched = true; }
                    if (PlayerPrefs.HasKey("walking_tutorial_state")) { d.walkingState = (WalkingTutorialState)PlayerPrefs.GetInt("walking_tutorial_state"); PlayerPrefs.DeleteKey("walking_tutorial_state"); touched = true; }
                    if (PlayerPrefs.HasKey("star_core_tutorial_state")) { d.starCoreState = (StarCoreTutorialState)PlayerPrefs.GetInt("star_core_tutorial_state"); PlayerPrefs.DeleteKey("star_core_tutorial_state"); touched = true; }

                    // Cover for old accounts: if a legacy install already had credentials but the
                    // tutorial key was never written (pre-tutorial installs), default to Done so
                    // they skip the tutorial flow. This used to be a live per-load check in
                    // UserService (via SaveManager.HasKey) — relocated here since it only makes
                    // sense once, against the true legacy signal, not on every load.
                    if (hadGuestName && !hadTutorialMainStateKey)
                    {
                        d.mainState = TutorialMainState.Done;
                        d.fusionMainState = FusionTutorialMainState.Done;
                        touched = true;
                    }

                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Achievement ──────────────────────────────────────────────────────
                {
                    var d = Get<AchievementSaveData>();
                    bool touched = false;
                    if (PlayerPrefs.HasKey("achievement_personal_best")) { d.personalBests = LegacyItems<PersonalBestData>(PlayerPrefs.GetString("achievement_personal_best")); PlayerPrefs.DeleteKey("achievement_personal_best"); touched = true; }
                    if (PlayerPrefs.HasKey("achievement_reward")) { d.rewards = LegacyItems<RewardData>(PlayerPrefs.GetString("achievement_reward")); PlayerPrefs.DeleteKey("achievement_reward"); touched = true; }
                    if (touched) { Save(d); migratedAny = true; }
                }

                // ── Localization ─────────────────────────────────────────────────────
                {
                    var d = Get<LocalizationSaveData>();
                    if (PlayerPrefs.HasKey("localization_language"))
                    {
                        d.language = PlayerPrefs.GetString("localization_language");
                        PlayerPrefs.DeleteKey("localization_language");
                        Save(d);
                        migratedAny = true;
                    }
                }

                if (migratedAny)
                {
                    FlushImmediate();
                    PlayerPrefs.Save();
                    LogManager.Log("[SaveManager] Migrated legacy PlayerPrefs data to encrypted per-category typed files.");
                }
            }
            catch (Exception ex)
            {
                LogManager.LogError($"[SaveManager] Migration from PlayerPrefs failed: {ex}");
            }
        }
    }
}
