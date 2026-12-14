using System;

namespace Spiro.Shared
{
    /// <summary>
    /// Which server the app talks to. Only ever written by the dev-only
    /// "Change Server" cheat (Admin group) — a normal build never touches it and
    /// falls back to <see cref="ServerApiCall.DefaultBaseUrl"/>.
    ///
    /// Wiped by SaveManager.DeleteAll() like every other category, so a normal
    /// logout / kick / "Clear All Local Data" also resets the app to the build's own
    /// server. The cheat gets around that by saving the URL *after* running the clear
    /// (see CheatManagerApp.ChangeServerAsync).
    /// </summary>
    [Serializable]
    public class ServerSaveData : SaveData
    {
        public override string FileName => "server.sav";

        /// <summary>
        /// Cheat-selected base URL (scheme + host + optional port, no trailing slash),
        /// e.g. "http://localhost:8333". Null/empty = use the build's built-in URL.
        /// Dropped automatically at startup if it fails its /api/health probe.
        /// </summary>
        public string cheatBaseUrl;
    }
}
