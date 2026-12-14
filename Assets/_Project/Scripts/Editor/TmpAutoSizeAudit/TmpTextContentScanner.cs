#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Scans every Scene and Prefab under Assets/ for TMP_Text components and records their text
// content plus where they live. Read-only — never modifies or saves any asset, so (unlike
// TmpAutoSizeScanner) there is no git-clean check, only the unsaved-open-scene guard shared via
// TmpProjectScanUtility (still needed since scanning opens scenes in Single mode).
public static class TmpTextContentScanner
{
    public static List<TmpTextContentEntry> Run(out string abortReason)
    {
        abortReason = null;
        var results = new List<TmpTextContentEntry>();

        if (TmpProjectScanUtility.HasUnsavedDirtyScenes())
        {
            abortReason = "One or more open scenes have unsaved changes. Save or discard them before " +
                           "scanning — the scan opens scenes in Single mode and unsaved edits would be lost.";
            return results;
        }

        var originalSetup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            ScanPrefabs(results);
            ScanScenes(results);
        }
        finally
        {
            if (originalSetup != null && originalSetup.Length > 0)
                EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
            EditorUtility.ClearProgressBar();
        }
        return results;
    }

    private static void ScanPrefabs(List<TmpTextContentEntry> results)
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" });
        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (EditorUtility.DisplayCancelableProgressBar(
                    "Scanning Prefabs for Text", path, (float)i / guids.Length))
                break;

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(path);
                CollectTexts(root, path, TmpAssetSourceType.Prefab, results);
            }
            catch (Exception e)
            {
                results.Add(new TmpTextContentEntry { assetPath = path, sourceType = TmpAssetSourceType.Prefab, notes = $"ERROR: {e.Message}" });
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }

    private static void ScanScenes(List<TmpTextContentEntry> results)
    {
        var guids = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" });
        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            EditorUtility.DisplayProgressBar("Scanning Scenes for Text", path, (float)i / guids.Length);

            Scene scene;
            try
            {
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            }
            catch (Exception e)
            {
                results.Add(new TmpTextContentEntry { assetPath = path, sourceType = TmpAssetSourceType.Scene, notes = $"ERROR opening scene: {e.Message}" });
                continue;
            }

            foreach (var root in scene.GetRootGameObjects())
                CollectTexts(root, path, TmpAssetSourceType.Scene, results);
        }
    }

    private static void CollectTexts(GameObject root, string assetPath, TmpAssetSourceType src, List<TmpTextContentEntry> results)
    {
        var texts = root.GetComponentsInChildren<TMP_Text>(true);
        foreach (var tmp in texts)
        {
            results.Add(new TmpTextContentEntry
            {
                assetPath = assetPath,
                sourceType = src,
                hierarchyPath = TmpProjectScanUtility.GetHierarchyPath(tmp.transform),
                objectName = tmp.gameObject.name,
                componentType = tmp.GetType().Name,
                text = tmp.text,
                // Same nested-prefab-instance reasoning as TmpAutoSizeScanner: a TMP_Text found
                // while scanning Prefab A that actually lives inside a nested Prefab B instance
                // is still reported here (with its real text), just flagged so it can be
                // deduplicated against the row that will also appear when B is scanned directly.
                isNestedPrefabInstance = PrefabUtility.IsPartOfPrefabInstance(tmp)
                                          && PrefabUtility.GetNearestPrefabInstanceRoot(tmp.gameObject) != root
            });
        }
    }
}
#endif
