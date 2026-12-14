using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Spiro.Shared;

namespace Spiro.Shop
{
    public class PackPurchaseItem
    {
        [JsonProperty("packKey")]       public string PackKey       { get; set; }
        [JsonProperty("alreadyBought")] public bool   AlreadyBought { get; set; }
    }

    /// <summary>
    /// Tracks consumable pack purchases (e.g. meditation_pack) with server sync.
    ///
    /// The server is the sole owner of the "bought today" reset — it resets a pack
    /// back to alreadyBought=false when its calendar day rolls over. The client never
    /// computes or runs a cooldown itself; it only ever mirrors the server's bool and,
    /// on purchase, asserts a one-way "bought now" event.
    ///
    /// Data is cached as a JSON array in PlayerPrefs (KEY_PACK_PURCHASES) and synced
    /// via ServerApiCall using two asymmetric types: pull "user_pack_purchases",
    /// push "push_pack_purchases" (same pattern as PushTutorialAsync/PullTutorialAsync
    /// in ServerApiCall).
    ///
    /// Boot sequence:
    ///   1. LoadFromPrefs() – synchronous, makes IsPurchased() available immediately.
    ///   2. SyncFromServer() – async pull; updates prefs if server responds, otherwise
    ///      keeps the cached prefs value (offline / server-error fallback).
    ///
    /// On purchase success:
    ///   MarkPurchased(key, days) – updates prefs immediately, then pushes "bought for
    ///   N calendar days" to server. If push fails, the prefs value acts as fallback on
    ///   next launch.
    /// </summary>
    public static class PackPurchaseService
    {
        public const string KeyMeditation = "meditation_pack";
        private const string PullType = "user_pack_purchases";
        private const string PushType = "push_pack_purchases";

        private static List<PackPurchaseItem> _items = new List<PackPurchaseItem>();
        private static bool _loaded;

        // ── Boot ───────────────────────────────────────────────────────────────────

        public static void LoadFromPrefs()
        {
            _items = SaveManager.Get<PackPurchasesSaveData>().items ?? new List<PackPurchaseItem>();
            _loaded = true;
            LogManager.Log("[PackPurchaseService] Loaded from prefs.");
        }

        /// <summary>
        /// Drop the in-memory cache and reload it from prefs. Must be called on an account switch
        /// (ServerBackup.LoadFromServerAsync, after SaveManager.DeleteAll wipes the persisted save):
        /// this static cache is session-long and otherwise survives the switch, so without this the
        /// previous account's "bought today" bool would leak into the new account and keep the pack
        /// hidden. Pair with SyncFromServer() to pull the new account's real state; this reset makes
        /// the offline/server-error fallback the cleared (not-bought) value instead of the stale one.
        /// </summary>
        public static void ResetState()
        {
            _loaded = false;
            LoadFromPrefs();
        }

        public static async Task SyncFromServer()
        {
            if (!_loaded) LoadFromPrefs();

            var api = ServerApiCall.Instance;
            if (api == null) return;

            var response = await api.Pull<List<PackPurchaseItem>>(PullType);
            if (response.Success && response.Data != null)
            {
                _items = response.Data;
                WriteToPrefs();
                LogManager.Log("[PackPurchaseService] Synced from server, prefs updated.");
            }
            else
            {
                LogManager.LogWarning($"[PackPurchaseService] Pull failed – using local prefs. {response.Error?.Message}");
            }
        }

        // ── Purchase result ────────────────────────────────────────────────────────

        /// <summary>
        /// Call on a successful purchase. Marks the pack bought locally (immediately,
        /// so it survives an offline push) and asserts the "bought now" event to the
        /// server. The client never sends alreadyBought=false itself — only the
        /// server resets a pack back to not-bought, on its own calendar-day rollover.
        ///
        /// <paramref name="days"/> tells the server how many calendar-day rollovers to
        /// block this pack for (server computes expiry as CURRENT_DATE + days, anchored
        /// to midnight — not a rolling 24h timer from the purchase moment). Defaults to
        /// 1 (the standard "blocked until tomorrow" behavior).
        /// </summary>
        public static async Task MarkPurchased(string packKey, int days = 1)
        {
            if (!_loaded) LoadFromPrefs();
            Upsert(packKey, true);
            WriteToPrefs();
            await PushToServer(packKey, days);
        }

        /// <summary>
        /// Dev/cheat-only local override to re-enable buying a pack for testing.
        /// Does not push to the server – there is no "unbuy" server operation, since
        /// the server alone owns resetting a pack back to not-bought. The next
        /// successful SyncFromServer() will overwrite this with the server's truth.
        /// </summary>
        public static void ResetLocalCheat(string packKey)
        {
            if (!_loaded) LoadFromPrefs();
            Upsert(packKey, false);
            WriteToPrefs();
        }

        /// <summary>
        /// Dev/cheat-only local override to mark a pack as already bought for testing, so
        /// <c>IsPurchased()</c> returns true without going through the real purchase flow.
        /// Does not push to the server – the next successful SyncFromServer() will overwrite
        /// this with the server's truth. Mirror of <see cref="ResetLocalCheat"/>.
        /// </summary>
        public static void SetPurchasedLocalCheat(string packKey)
        {
            if (!_loaded) LoadFromPrefs();
            Upsert(packKey, true);
            WriteToPrefs();
        }

        // ── Query ──────────────────────────────────────────────────────────────────

        public static bool IsPurchased(string packKey)
        {
            if (!_loaded) LoadFromPrefs();
            foreach (var item in _items)
                if (item.PackKey == packKey) return item.AlreadyBought;
            return false;
        }

        // ── Helpers ────────────────────────────────────────────────────────────────

        private static void Upsert(string key, bool value)
        {
            foreach (var item in _items)
            {
                if (item.PackKey != key) continue;
                item.AlreadyBought = value;
                return;
            }
            _items.Add(new PackPurchaseItem { PackKey = key, AlreadyBought = value });
        }

        private static void WriteToPrefs()
        {
            var d = SaveManager.Get<PackPurchasesSaveData>();
            d.items = _items;
            SaveManager.Save(d);
            SaveManager.Flush();
        }

        private static async Task PushToServer(string packKey, int days)
        {
            var api = ServerApiCall.Instance;
            if (api == null) return;

            var response = await api.Push<object>(PushType, new { packKey, days });
            if (response.Success)
                LogManager.Log("[PackPurchaseService] Pushed to server OK.");
            else
                LogManager.LogWarning($"[PackPurchaseService] Push failed – local prefs saved as fallback. {response.Error?.Message}");
        }

    }
}
