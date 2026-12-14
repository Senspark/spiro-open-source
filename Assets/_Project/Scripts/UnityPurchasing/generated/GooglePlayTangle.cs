// Stubbed for open-source distribution.
// For production Android builds with local Google Play receipt verification, regenerate this file
// via Unity Editor: Services > In-App Purchasing > Receipt Validation Obfuscator.

namespace UnityEngine.Purchasing.Security {
    public class GooglePlayTangle
    {
        private static byte[] data = new byte[0];
        private static int[] order = new int[0];
        private static int key = 0;

        public static readonly bool IsPopulated = false;

        public static byte[] Data() {
            if (Application.isEditor)
                return null;
            if (IsPopulated == false)
                return null;
            return Obfuscator.DeObfuscate(data, order, key);
        }
    }
}
