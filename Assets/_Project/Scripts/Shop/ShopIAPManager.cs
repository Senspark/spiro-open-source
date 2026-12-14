using Spiro.Shared;

namespace Spiro.Shop
{
    /// <summary>
    /// Product IDs and price-fallback helpers.
    ///
    /// Store-specific product IDs for consumables can be overridden via
    /// <c>Assets/_Project/Resources/AppSecrets.json</c> (<c>iapDiamondPack1..4</c>,
    /// <c>iapMeditationPack</c>); otherwise open-source defaults are used.
    /// </summary>
    public static class ShopIAPManager
    {
        // ── Product IDs ────────────────────────────────────────────────────────
        public const string FreePack        = "free_pack";
        public static string DiamondPack1   => AppSecrets.IapDiamondPack1;
        public static string DiamondPack2   => AppSecrets.IapDiamondPack2;
        public static string DiamondPack3   => AppSecrets.IapDiamondPack3;
        public static string DiamondPack4   => AppSecrets.IapDiamondPack4;
        public static string MeditationPack => AppSecrets.IapMeditationPack;
        public const string MonthlySubsPack = "sub_monthly";
        public const string YearlySubsPack  = "sub_yearly";

        // Free pack (index 0) grants this amount on the first, no-ad claim of the day.
        // Subsequent ad-reward claims grant the pack's full bonusAmount (50).
        public const int FreeNoAdBonusAmount = 20;

        // ── Diamond pack definitions ───────────────────────────────────────────
        public static DiamondPackData[] DiamondList => new[]
        {
            new DiamondPackData { bonusAmount = 50,   noBonusAmount = 0,    productId = FreePack     },
            new DiamondPackData { bonusAmount = 220,  noBonusAmount = 200,  productId = DiamondPack1 },
            new DiamondPackData { bonusAmount = 600,  noBonusAmount = 500,  productId = DiamondPack2 },
            new DiamondPackData { bonusAmount = 1300, noBonusAmount = 1000, productId = DiamondPack3 },
            new DiamondPackData { bonusAmount = 3000, noBonusAmount = 2000, productId = DiamondPack4 },
        };

        // ── Price fallbacks (shown when IAP catalogue is unavailable) ──────────
        public static string GetDiamondPriceFallback(int index)
        {
            switch (index)
            {
                case 0: return "Free";
                case 1: return "$1.99";
                case 2: return "$4.99";
                case 3: return "$9.99";
                case 4: return "$19.99";
                default: return "--";
            }
        }

        public static string GetPriceFallback(string productId)
        {
            if (productId == MeditationPack)  return "$2.99";
            if (productId == MonthlySubsPack) return "$1.99";
            if (productId == YearlySubsPack)  return "$19.99";
            return "--";
        }

        public static string GetNameFallback(string productId)
        {
            if (productId == MeditationPack) return "meditation_pack";
            return "--";
        }
    }
}
