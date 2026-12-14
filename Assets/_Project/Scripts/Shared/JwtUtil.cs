using System;
using System.Text;
using Newtonsoft.Json;

namespace Spiro.Shared
{
    /// <summary>
    /// Shared helper for inspecting (without verifying the signature — that's the
    /// server's job) the "exp" claim of a JWT ID token. Used by both GoogleLoginService
    /// and AppleLoginService to detect a token the SDK handed back already expired or
    /// about to expire.
    /// </summary>
    public static class JwtUtil
    {
        private class JwtClaims
        {
            [JsonProperty("exp")]
            public long Exp;
        }

        /// <summary>
        /// Returns true if the JWT's "exp" claim is within <paramref name="safetyMarginSeconds"/>
        /// of now (or already past). Returns false (assume fresh) if the token can't be decoded,
        /// so decoding issues never block a legitimate login.
        /// </summary>
        public static bool IsStale(string jwt, long safetyMarginSeconds)
        {
            if (!TryGetExpiry(jwt, out var exp)) return false;

            var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return exp <= nowUnix + safetyMarginSeconds;
        }

        /// <summary>
        /// Decodes the JWT's "exp" claim without verifying the signature. Used for
        /// diagnostics (e.g. logging exp vs. device clock when a token is found stale) —
        /// callers that only need the stale/fresh verdict should use <see cref="IsStale"/>.
        /// </summary>
        public static bool TryGetExpiry(string jwt, out long exp)
        {
            exp = 0;
            try
            {
                var parts = jwt.Split('.');
                if (parts.Length < 2) return false;

                var payload = parts[1].Replace('-', '+').Replace('_', '/');
                switch (payload.Length % 4)
                {
                    case 2: payload += "=="; break;
                    case 3: payload += "="; break;
                }

                var json   = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
                var claims = JsonConvert.DeserializeObject<JwtClaims>(json);
                if (claims == null || claims.Exp <= 0) return false;

                exp = claims.Exp;
                return true;
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[JwtUtil] Failed to decode JWT expiry: {ex.Message}");
                return false;
            }
        }
    }
}
