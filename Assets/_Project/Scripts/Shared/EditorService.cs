#if UNITY_EDITOR
using UnityEngine;

namespace Spiro.Shared
{
    /// <summary>
    /// Editor-only store for the fake Google/Apple credentials used to exercise the login
    /// flows in the Unity Editor (the native Google/Apple SDKs don't run there). Backed by
    /// PlayerPrefs so values survive editor restarts; edit them via
    /// Tools ▸ Login ▸ Edit Editor Test Accounts (<see cref="Spiro.Editor.EditorTestAccountWindow"/>).
    /// Never compiled into device builds.
    /// </summary>
    public static class EditorService
    {
        private const string GoogleEmailKey = "EditorTestAccount_Google_Email";
        private const string GoogleIdKey    = "EditorTestAccount_Google_Id";
        private const string AppleEmailKey  = "EditorTestAccount_Apple_Email";
        private const string AppleIdKey     = "EditorTestAccount_Apple_Id";

        // Google's "jwt" and Apple's "identityToken" are kept as a single shared value on
        // purpose — the two services never need different fake tokens in the editor.
        private const string SharedJwtKey = "EditorTestAccount_SharedJwt";

        public static string GoogleEmail
        {
            get => PlayerPrefs.GetString(GoogleEmailKey, string.Empty);
            set => PlayerPrefs.SetString(GoogleEmailKey, value ?? string.Empty);
        }

        public static string GoogleId
        {
            get => PlayerPrefs.GetString(GoogleIdKey, string.Empty);
            set => PlayerPrefs.SetString(GoogleIdKey, value ?? string.Empty);
        }

        public static string AppleEmail
        {
            get => PlayerPrefs.GetString(AppleEmailKey, string.Empty);
            set => PlayerPrefs.SetString(AppleEmailKey, value ?? string.Empty);
        }

        public static string AppleId
        {
            get => PlayerPrefs.GetString(AppleIdKey, string.Empty);
            set => PlayerPrefs.SetString(AppleIdKey, value ?? string.Empty);
        }

        public static string SharedJwt
        {
            get => PlayerPrefs.GetString(SharedJwtKey, string.Empty);
            set => PlayerPrefs.SetString(SharedJwtKey, value ?? string.Empty);
        }

        public static bool HasGoogleTestAccount =>
            !string.IsNullOrEmpty(GoogleEmail) && !string.IsNullOrEmpty(GoogleId) && !string.IsNullOrEmpty(SharedJwt);

        public static bool HasAppleTestAccount =>
            !string.IsNullOrEmpty(AppleEmail) && !string.IsNullOrEmpty(AppleId) && !string.IsNullOrEmpty(SharedJwt);
    }
}
#endif
