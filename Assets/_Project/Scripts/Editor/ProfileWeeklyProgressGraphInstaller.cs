using UnityEditor;
using UnityEngine;
using Spiro.Home;

namespace Spiro.Editor
{
    /// <summary>
    /// Tools ▸ Profile ▸ Add Weekly Progress Graph To ProfileScene — inserts an empty
    /// "WeeklyProgressGraph" object (the component builds its own UI at runtime) right below
    /// FollowButton in ProfileScene.prefab. Safe to re-run: does nothing when one already exists.
    /// </summary>
    public static class ProfileWeeklyProgressGraphInstaller
    {
        private const string PrefabPath = "Assets/_Project/Resources/Prefabs/Scene/ProfileScene.prefab";

        [MenuItem("Tools/Profile/Add Weekly Progress Graph To ProfileScene")]
        public static void Install()
        {
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                if (root.GetComponentInChildren<WeeklyProgressGraph>(true) != null)
                {
                    Debug.Log("[ProfileWeeklyProgressGraphInstaller] WeeklyProgressGraph already in ProfileScene – nothing to do.");
                    return;
                }

                var followButton = FindByName(root.transform, "FollowButton");
                if (followButton == null)
                {
                    Debug.LogError("[ProfileWeeklyProgressGraphInstaller] FollowButton not found in ProfileScene.");
                    return;
                }

                var go = new GameObject("WeeklyProgressGraph", typeof(RectTransform), typeof(WeeklyProgressGraph));
                go.transform.SetParent(followButton.parent, false);
                go.transform.SetSiblingIndex(followButton.GetSiblingIndex() + 1);

                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log("[ProfileWeeklyProgressGraphInstaller] Added WeeklyProgressGraph below FollowButton.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static Transform FindByName(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
