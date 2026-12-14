using System;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using Spiro.Shop;

namespace Spiro.Home
{
    /// <summary>
    /// Singleton that stores avatar data via SaveManager.
    /// Mirrors AvatarManager.ts. User name lives solely in <see cref="Spiro.Shared.UserService"/>.
    /// Server sync is bypassed in the editor — all writes go to PlayerPrefs only.
    /// </summary>
    public class AvatarManager
    {
        public static AvatarManager Instance { get; private set; }

        // ── Events ─────────────────────────────────────────────────────────────
        public event Action<UserAvatarData> OnAvatarChanged;

        // ── State ──────────────────────────────────────────────────────────────
        private UserAvatarData _current;

        // AvatarConfig (Resources/AvatarConfig.asset) drives which option indices are premium-locked
        // per part (via freeIds). Loaded once in InitAsync; null-safe — a missing config just disables
        // the locked-option sanitize. Mirrors how AchievementManager loads AchievementConfig.
        private const string ConfigResourcePath = "AvatarConfig";
        private AvatarConfig _config;

        // Parts whose selected option is an index into a premium-gated list. Colors are
        // not option-gated, so they're never sanitized.
        private static readonly Part[] GatedParts =
            { Part.Body, Part.Emotion, Part.HairStyle, Part.Glasses, Part.Beard, Part.Hat, Part.Background };

        /// <summary>True only when the last push attempt failed and the current avatar is still
        /// unsynced. Gates the PendingSyncCoordinator flush so it only retries a real, known-failed
        /// push (safe to resend as-is here since PushToServerAsync always sends the full current
        /// state, not a delta). Mirrored to <see cref="AvatarSaveData.hasPendingPush"/> so the retry
        /// survives the app being killed.</summary>
        private bool _hasPendingPush;

        /// <summary>Set the pending flag and persist it, so a failed push is still known about after
        /// a restart. Skips the write when the value hasn't changed — this runs on every successful
        /// push, and the common case is false → false.</summary>
        private void SetPendingPush(bool pending)
        {
            _hasPendingPush = pending;
            var d = SaveManager.Get<AvatarSaveData>();
            if (d.hasPendingPush == pending) return;
            d.hasPendingPush = pending;
            SaveManager.Save(d);
        }

        public AvatarManager()
        {
            Instance = this;
            PendingSyncCoordinator.Register(() => _hasPendingPush ? PushToServerAsync() : Task.CompletedTask);
        }

        
        public async UniTask InitAsync()
        {
            _config = ResourcesLoader.Load<AvatarConfig>(ConfigResourcePath);
            if (_config == null)
                LogManager.LogWarning($"[AvatarManager] AvatarConfig not found at Resources/{ConfigResourcePath} — locked-option reset disabled.");
            LoadFromPrefs();
            await UniTask.CompletedTask;
        }

        // ── Internal ───────────────────────────────────────────────────────────
        private void LoadFromPrefs()
        {
            var d = SaveManager.Get<AvatarSaveData>();
            _current = new UserAvatarData
            {
                body            = d.body,
                glasses         = d.glasses,
                beard           = d.beard,
                emotion         = d.emotion,
                hair            = d.hair,
                hat             = d.hat,
                background      = d.background,
                clothesColor    = d.clothesColor,
                skinColor       = d.skinColor,
                beardColor      = d.beardColor,
                hairColor       = d.hairColor,
                hatColor        = d.hatColor,
                glassesColor    = d.glassesColor,
                backgroundColor = d.backgroundColor,
                eyeColor        = d.eyeColor,
            };
            // A push that failed in a previous run left this set. PendingSyncCoordinator retries it
            // once login succeeds (ServerApiCall.RunLogin notifies it), so no push is fired here —
            // at this point in boot we may not be authenticated yet.
            _hasPendingPush = d.hasPendingPush;

            // Correct any premium-locked options the user is no longer entitled to. Persist the fix as
            // the new avatar and flag a pending push (we may not be authenticated yet this early in
            // boot — PendingSyncCoordinator retries it on login).
            if (SanitizeLockedOptions(ref _current))
            {
                SaveToPrefs(_current);
                SetPendingPush(true);
                _ = PushToServerAsync();
            }
        }

        // ── Public API ─────────────────────────────────────────────────────────

        public UserAvatarData GetData() => _current;

        /// <summary>
        /// Save avatar locally and push to the server.
        /// Mirrors updateData() in AvatarManager.ts.
        /// Called by PopupAvatar when the user confirms a change.
        /// </summary>
        public void SetData(UserAvatarData data)
        {
            SaveToPrefs(data);
            OnAvatarChanged?.Invoke(_current);
            _ = PushToServerAsync();
        }

        /// <summary>
        /// Push current avatar to the server.
        /// Mirrors pushStorageToServer() in AvatarManager.ts.
        /// Safe to call when unauthenticated — skips silently.
        /// </summary>
        public async Task PushToServerAsync()
        {
            if (ServerApiCall.Instance == null) return;
            if (UserService.Instance == null || !UserService.Instance.IsAuthenticated()) return;

            var resp = await ServerApiCall.Instance.Push<bool>("push_avatar", new
            {
                body         = _current.body,
                glasses      = _current.glasses,
                beard        = _current.beard,
                emotion      = _current.emotion,
                hair         = _current.hair,
                hat          = _current.hat,
                background   = _current.background,
                clothesColor = _current.clothesColor,
                skinColor    = _current.skinColor,
                beardColor   = _current.beardColor,
                hairColor    = _current.hairColor,
                hatColor     = _current.hatColor,
                glassesColor = _current.glassesColor,
                backgroundColor = _current.backgroundColor,
                eyeColor     = _current.eyeColor,
            });
            if (resp.Success)
            {
                SetPendingPush(false);
            }
            else
            {
                SetPendingPush(true);
                LogManager.LogWarning($"[AvatarManager] PushToServer failed: {resp.Error?.Message}");
            }
        }

        private void SaveToPrefs(UserAvatarData data)
        {
            _current = data;
            var d = SaveManager.Get<AvatarSaveData>();
            d.body            = data.body;
            d.glasses         = data.glasses;
            d.beard           = data.beard;
            d.emotion         = data.emotion;
            d.hair            = data.hair;
            d.hat             = data.hat;
            d.background      = data.background;
            d.clothesColor    = data.clothesColor;
            d.skinColor       = data.skinColor;
            d.beardColor      = data.beardColor;
            d.hairColor       = data.hairColor;
            d.hatColor        = data.hatColor;
            d.glassesColor    = data.glassesColor;
            d.backgroundColor = data.backgroundColor;
            d.eyeColor        = data.eyeColor;
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        /// <summary>
        /// Apply avatar data received from the server.
        /// Called by <see cref="Spiro.Shared.ServerBackup"/> after a successful
        /// Google login restore. Mirrors loadDataFromServer() in AvatarManager.ts.
        /// </summary>
        /// <summary>
        /// Reset in-memory avatar to defaults. PlayerPrefs are wiped by
        /// SaveManager.DeleteAll() in RestartLoginFlow — no need to write here.
        /// Mirrors clearLocalData() in AvatarManager.ts (called on logout/kick).
        /// </summary>
        public void ResetState()
        {
            _current = UserAvatarData.Default();
            // Don't carry the old account's failed push into the new one.
            _hasPendingPush = false;
            OnAvatarChanged?.Invoke(_current);
        }

        /// <summary>
        /// Apply avatar data received from the server without pushing back.
        /// Mirrors saveData() path in AvatarManager.ts loadDataFromServer().
        /// Called by ServerBackup after a successful Google login restore.
        /// </summary>
        public void ApplyServerData(UserAvatarData data)
        {
            // If the server sent options the user is no longer entitled to (e.g. premium lapsed), snap
            // them back to free defaults before saving.
            bool sanitized = SanitizeLockedOptions(ref data);

            SaveToPrefs(data);
            OnAvatarChanged?.Invoke(_current);

            if (sanitized)
            {
                // Local avatar now differs from what the server holds — push the corrected version back.
                SetPendingPush(true);
                _ = PushToServerAsync();
            }
            else
            {
                // Came *from* the server, so nothing is owed to it — drop any pending retry inherited
                // from the previous account.
                SetPendingPush(false);
            }
            LogManager.Log($"[AvatarManager] ApplyServerData – avatar loaded from server{(sanitized ? " (locked options reset)" : "")}.");
        }

        // ── Locked-option sanitize ───────────────────────────────────────────────

        /// <summary>
        /// Snaps any premium-locked option (an index not in the part's freeIds) back to the free
        /// default (index 0) when the user has no subscription benefit. Only the option-index parts
        /// (<see cref="GatedParts"/>) are checked — colors and background aren't gated. Returns true
        /// if any part was changed. Called on both load paths (internal <see cref="LoadFromPrefs"/> and
        /// server <see cref="ApplyServerData"/>) so an entitlement change is corrected wherever the
        /// avatar comes from.
        /// </summary>
        private bool SanitizeLockedOptions(ref UserAvatarData data)
        {
            if (_config == null || HasSubscriptionBenefit()) return false;

            bool changed = false;
            foreach (var part in GatedParts)
            {
                int index = GetOption(data, part);
                if (index != 0 && !_config.IsFreeOption(part, index))
                {
                    SetOption(ref data, part, 0);
                    changed = true;
                }
            }
            return changed;
        }

        // Whether the user is entitled to premium options right now. Prefers SubscriptionService (which
        // also respects the cheat override + reconciled store/server state), but falls back to the
        // persisted UserService flags: the internal load path runs at boot before SubscriptionService
        // exists, and treating a premium user as free there would wrongly wipe their options and push
        // that loss to the server.
        private static bool HasSubscriptionBenefit()
        {
            if (SubscriptionService.Instance != null) return SubscriptionService.HasBenefit();
            var user = UserService.Instance;
            return user != null && (user.GetHasActiveSubs() || user.GetIsPremium());
        }

        private static int GetOption(UserAvatarData d, Part part) => part switch
        {
            Part.Body      => d.body,
            Part.Emotion   => d.emotion,
            Part.HairStyle => d.hair,
            Part.Glasses   => d.glasses,
            Part.Beard     => d.beard,
            Part.Hat       => d.hat,
            Part.Background => d.background,
            _              => 0,
        };

        private static void SetOption(ref UserAvatarData d, Part part, int value)
        {
            switch (part)
            {
                case Part.Body:      d.body    = value; break;
                case Part.Emotion:   d.emotion = value; break;
                case Part.HairStyle: d.hair    = value; break;
                case Part.Glasses:   d.glasses = value; break;
                case Part.Beard:     d.beard   = value; break;
                case Part.Hat:       d.hat     = value; break;
                case Part.Background: d.background = value; break;
            }
        }
    }
}
