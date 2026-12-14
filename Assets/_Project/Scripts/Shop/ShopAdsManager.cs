using System;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using UnityEngine;

namespace Spiro.Shop
{
    /// <summary>
    /// Tracks remaining ad-reward uses per shop tab.
    /// Mirrors services.shopAdsManager from React (ShopAdsManager service).
    ///
    /// Constants ADS_COUNT_DIAMOND and ADS_COUNT_ITEM mirror
    /// GameDefinitions.ts: ADS_COUNT_DIAMOND / ADS_COUNT_ITEM.
    /// </summary>
    public class ShopAdsManager
    {
        public static ShopAdsManager Instance { get; private set; }

        // ── Configurable ad limits (mirror GameDefinitions.ts) ─────────────────
        // Source: app/Utilities/GameDefinitions.ts  ADS_COUNT_DIAMOND = 5
        // NOTE: ADS_COUNT_ITEM is defined in React but ShopAdsManager.getShopAdsData()
        //       returns 0 for all non-diamond tabs — fish/fishTank/landscape have NO
        //       rewarded-ad free option. Only diamond packs use ads.
        public const int AdsCountDiamond = 5;
        public const int AdsCountItem    = 0; // intentionally 0 — items are never free via ads

        /// <summary>True only when the last push attempt failed and the current ad-usage state is
        /// still unsynced. Gates the PendingSyncCoordinator flush so it only retries a real,
        /// known-failed push (safe to resend as-is here since PushToServerAsync always sends the
        /// full current state, not a delta). Mirrored to
        /// <see cref="ShopAdsSaveData.hasPendingPush"/> so the retry survives the app being killed.</summary>
        private bool _hasPendingPush;

        /// <summary>Set the pending flag and persist it, so a failed push is still known about after
        /// a restart. Skips the write when the value hasn't changed — this runs on every successful
        /// push, and the common case is false → false.</summary>
        private void SetPendingPush(bool pending)
        {
            _hasPendingPush = pending;
            var d = SaveManager.Get<ShopAdsSaveData>();
            if (d.hasPendingPush == pending) return;
            d.hasPendingPush = pending;
            SaveManager.Save(d);
        }

        public ShopAdsManager()
        {
            Instance = this;
            PendingSyncCoordinator.Register(() => _hasPendingPush ? PushToServerAsync() : Task.CompletedTask);
        }

        public async UniTask InitAsync()
        {
            // A push that failed in a previous run left this set. PendingSyncCoordinator retries it
            // once login succeeds (ServerApiCall.RunLogin notifies it), so no push is fired here —
            // at this point in boot we may not be authenticated yet.
            _hasPendingPush = SaveManager.Get<ShopAdsSaveData>().hasPendingPush;
        }

        // ── Remaining ads for a tab ────────────────────────────────────────────
        /// <summary>
        /// Returns the number of remaining ad-reward uses for the given tab.
        /// Mirrors: services.shopAdsManager.getShopAdsData(tab) in ShopAdsManager.ts.
        ///
        /// React source (ShopAdsManager.ts getShopAdsData):
        ///   case "diamond": return Math.max(ADS_COUNT_DIAMOND - stored.diamond, 0);
        ///   default:        return 0;   ← fish / fishTank / landscape always 0
        /// </summary>
        public int GetShopAdsData(string tab)
        {
            if (tab != "diamond") return 0;

            // Reset the used count when the calendar day has changed.
            string today = System.DateTime.Now.ToString("yyyy-MM-dd");
            var d = SaveManager.Get<ShopAdsSaveData>();
            if (d.diamondAdsDate != today)
            {
                d.diamondAdsUsed = 0;
                d.diamondAdsDate = today;
                SaveManager.Save(d);
                SaveManager.Flush();
            }

            return Mathf.Max(AdsCountDiamond - d.diamondAdsUsed, 0);
        }

        // ── Decrement / reset ──────────────────────────────────────────────────
        /// <summary>
        /// Increments the used-ad count for a tab by 1 (use count, not remaining count,
        /// mirroring the React pattern: stored.diamond counts HOW MANY have been used).
        /// Only "diamond" is tracked; all other tabs are no-ops.
        /// Mirrors: services.shopAdsManager.updateShopAdsData(tab)
        /// </summary>
        public void UpdateShopAdsData(string tab)
        {
            if (tab != "diamond") return;
            var d = SaveManager.Get<ShopAdsSaveData>();
            if (d.diamondAdsUsed < AdsCountDiamond)
            {
                d.diamondAdsUsed += 1;
                SaveManager.Save(d);
                SaveManager.Flush();
            }
            // Mirror React: updateShopAdsData calls pushStorageToServer after each use
            _ = PushToServerAsync();
            EventManager.Instance.Emit(EventKey.RefreshShopRedDot);
        }

        /// <summary>
        /// Resets the diamond rewarded-ad quota back to full (remaining = <see cref="AdsCountDiamond"/>,
        /// i.e. 5/5) for today. Cheat / reset use only.
        /// </summary>
        public void ResetDiamondAds()
        {
            var d = SaveManager.Get<ShopAdsSaveData>();
            d.diamondAdsUsed = 0;
            d.diamondAdsDate = System.DateTime.Now.ToString("yyyy-MM-dd");
            SaveManager.Save(d);
            SaveManager.Flush();
            _ = PushToServerAsync();
            EventManager.Instance.Emit(EventKey.RefreshShopRedDot);
        }

        // ── Meditation enable/disable ──────────────────────────────────────────
        /// <summary>Mirrors: services.shopAdsManager.getEnableMeditation()</summary>
        public bool GetEnableMeditation()
        {
            return SaveManager.Get<ShopAdsSaveData>().meditationEnabled;
        }

        /// <summary>Mirrors: services.shopAdsManager.disableMeditation()</summary>
        public void DisableMeditation()
        {
            var d = SaveManager.Get<ShopAdsSaveData>();
            d.meditationEnabled = false;
            SaveManager.Save(d);
            SaveManager.Flush();
            _ = PushToServerAsync();
        }

        /// <summary>Re-enables the meditation pack in the shop (cheat / reset use only).</summary>
        public void EnableMeditation()
        {
            var d = SaveManager.Get<ShopAdsSaveData>();
            d.meditationEnabled = true;
            SaveManager.Save(d);
            SaveManager.Flush();
            _ = PushToServerAsync();
        }

        // ── Helpers ────────────────────────────────────────────────────────────
        // GetMaxAds removed — only diamond uses ads; others always return 0.

        // ── Server backup ──────────────────────────────────────────────────────

        /// <summary>
        /// Apply ad-usage data received from the server after a Google login restore.
        /// Mirrors loadShopAdsDataFromServer() in ShopAdsManager.ts:
        ///   • If server lastUpdate is the same UTC day as now → use the diamond count.
        ///   • Otherwise (different day) → reset to 0 (new day, new quota).
        /// Meditation flag is also applied (server: 0=enabled, 1=disabled; C#: 1=enabled, 0=disabled).
        /// </summary>
        public void ApplyServerData(ServerRewardAdsData data)
        {
            var serverDate = DateTimeOffset.FromUnixTimeMilliseconds(data.LastUpdate).UtcDateTime;
            var today      = DateTime.UtcNow;
            bool sameDay   = IsSameUtcDate(serverDate, today);

            int diamondUsed = sameDay ? Mathf.Min(data.Diamond, AdsCountDiamond) : 0;
            string todayStr = today.ToString("yyyy-MM-dd");

            var d = SaveManager.Get<ShopAdsSaveData>();
            d.diamondAdsUsed = diamondUsed;
            d.diamondAdsDate = todayStr;
            // Convert React convention (0=enabled, 1=disabled) to C# convention (true=enabled, false=disabled)
            d.meditationEnabled = Mathf.Clamp(data.Meditation, 0, 1) == 0;
            SaveManager.Save(d);
            // Came *from* the server, so nothing is owed to it — drop any pending retry inherited
            // from the previous account.
            SetPendingPush(false);
            SaveManager.Flush();

            LogManager.Log($"[ShopAdsManager] ApplyServerData – diamond={diamondUsed} meditation={data.Meditation} sameDay={sameDay}");
            EventManager.Instance.Emit(EventKey.RefreshShopRedDot);
        }

        /// <summary>
        /// Push current local ad-usage state to the server.
        /// Mirrors pushStorageToServer() in ShopAdsManager.ts.
        /// Called automatically after UpdateShopAdsData and DisableMeditation.
        /// </summary>
        public async Task PushToServerAsync()
        {
            if (ServerApiCall.Instance == null)
            {
                LogManager.LogWarning("[ShopAdsManager] ServerApiCall not available – skipping push.");
                return;
            }

            // Respect daily reset: if stored date doesn't match today, diamond used = 0
            string today = DateTime.UtcNow.ToString("yyyy-MM-dd");
            var d = SaveManager.Get<ShopAdsSaveData>();
            int diamondUsed = (d.diamondAdsDate == today)
                ? Mathf.Min(d.diamondAdsUsed, AdsCountDiamond)
                : 0;

            // C# (enabled=true,disabled=false) → React (0=enabled,1=disabled)
            int meditationServer = d.meditationEnabled ? 0 : 1;

            var payload = new ServerRewardAdsData
            {
                Diamond    = diamondUsed,
                Meditation = meditationServer,
                Fish       = 0,   // not tracked in Unity — kept to match server schema
                FishTank   = 0,
                Landscape  = 0,
                LastUpdate = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };

            try
            {
                var resp = await ServerApiCall.Instance.Push<object>("push_user_reward_ads", payload);
                SetPendingPush(!resp.Success);
                LogManager.Log($"[ShopAdsManager] PushToServerAsync – success={resp.Success}");
            }
            catch (Exception ex)
            {
                SetPendingPush(true);
                LogManager.LogError($"[ShopAdsManager] PushToServerAsync failed: {ex}");
            }
        }

        private static bool IsSameUtcDate(DateTime a, DateTime b)
            => a.Year == b.Year && a.Month == b.Month && a.Day == b.Day;
    }
}
