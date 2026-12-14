#if UNITY_EDITOR
using Spiro.Shared;
using UnityEditor;
using UnityEngine;

namespace Spiro.Editor
{
    /// <summary>
    /// Lets a developer type in and save the fake Google/Apple login credentials
    /// (<see cref="EditorService"/>) that <see cref="GoogleLoginService"/> and
    /// <see cref="AppleLoginService"/> use when signing in from the Unity Editor. Values are
    /// stored in PlayerPrefs and persist across editor sessions; open any time via
    /// Tools ▸ Login ▸ Edit Editor Test Accounts.
    /// </summary>
    internal sealed class EditorTestAccountWindow : EditorWindow
    {
        private string _googleEmail;
        private string _googleId;
        private string _appleEmail;
        private string _appleId;
        private string _sharedJwt;

        [MenuItem("Tools/Login/Edit Editor Test Accounts")]
        private static void Open()
        {
            var window = GetWindow<EditorTestAccountWindow>(utility: true, title: "Editor Test Accounts");
            window.minSize = new Vector2(420, 260);
            window.LoadFromPlayerPrefs();
            window.Show();
        }

        private void OnEnable() => LoadFromPlayerPrefs();

        private void LoadFromPlayerPrefs()
        {
            _googleEmail = EditorService.GoogleEmail;
            _googleId    = EditorService.GoogleId;
            _appleEmail  = EditorService.AppleEmail;
            _appleId     = EditorService.AppleId;
            _sharedJwt   = EditorService.SharedJwt;
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "These credentials are only used when GoogleLoginService/AppleLoginService run in the Unity Editor " +
                "(the native SDKs don't run there). They are sent to the server as-is, so they must be values the " +
                "backend accepts for test/dev logins.",
                MessageType.Info);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Google", EditorStyles.boldLabel);
            _googleEmail = EditorGUILayout.TextField("Email", _googleEmail);
            _googleId    = EditorGUILayout.TextField("Google ID", _googleId);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Apple", EditorStyles.boldLabel);
            _appleEmail = EditorGUILayout.TextField("Email", _appleEmail);
            _appleId    = EditorGUILayout.TextField("Apple ID", _appleId);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Shared", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Used as both Google's Jwt and Apple's IdentityToken. Hint: dev-test-jwt", MessageType.None);
            _sharedJwt = EditorGUILayout.TextField("Jwt / Identity Token", _sharedJwt);

            EditorGUILayout.Space();
            if (GUILayout.Button("Save"))
            {
                EditorService.GoogleEmail = _googleEmail;
                EditorService.GoogleId    = _googleId;
                EditorService.AppleEmail  = _appleEmail;
                EditorService.AppleId     = _appleId;
                EditorService.SharedJwt   = _sharedJwt;
                PlayerPrefs.Save();
                Debug.Log("[EditorTestAccountWindow] Saved editor test account credentials.");
            }
        }
    }
}
#endif
