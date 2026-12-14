using System;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Shared helper for delta-sync managers (FishTankManager, FishManager, LandscapeManager)
    /// to compute a short, deterministic signature for an item, used only to
    /// detect whether it changed since the last successful server push — never read back or
    /// deserialized. Not a security use case, so a cheap non-cryptographic-strength hash is fine;
    /// the only real requirement is that it be stable across app restarts, which rules out
    /// string.GetHashCode()/HashCode.Combine() (both randomized per process on .NET).
    /// </summary>
    public static class SyncSignatureUtil
    {
        /// <summary>Signature for a JsonUtility-serializable item: JSON it, then MD5-hash the
        /// bytes and return a short Base64 string.</summary>
        public static string Compute(object item)
        {
            var json = JsonUtility.ToJson(item);
            using var md5 = MD5.Create();
            var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(json));
            return Convert.ToBase64String(hash);
        }
    }
}
