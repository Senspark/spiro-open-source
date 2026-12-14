#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Spiro.Localization;

// Bulk-attaches Spiro.Localization.LocalizedText to every TMP_Text found across scenes/prefabs
// that doesn't already have it. Mirrors TmpAutoSizeScanner's safety pattern closely (dry-run
// first, git-clean check before Apply, unsaved-scene guard, restores the original scene setup)
// since this also rewrites .unity/.prefab files. User-invoked via Tools/Localization/... menu
// items only — see LocalizationEditorWindow. Never run automatically.
public static class LocalizedTextAttacher
{
    public static List<TmpTextContentEntry> Run(bool applyFix, out string abortReason)
    {
        abortReason = null;
        var results = new List<TmpTextContentEntry>();

        if (TmpProjectScanUtility.HasUnsavedDirtyScenes())
        {
            abortReason = "One or more open scenes have unsaved changes. Save or discard them before " +
                           "scanning — the scan opens scenes in Single mode and unsaved edits would be lost.";
            return results;
        }

        if (applyFix)
        {
            var gitReason = TmpProjectScanUtility.GetGitDirtyReason();
            if (gitReason != null)
            {
                abortReason = gitReason;
                return results;
            }
        }

        var originalSetup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            ScanPrefabs(results, applyFix);
            ScanScenes(results, applyFix);
        }
        finally
        {
            if (originalSetup != null && originalSetup.Length > 0)
                EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
            EditorUtility.ClearProgressBar();
        }
        return results;
    }

    private static void ScanPrefabs(List<TmpTextContentEntry> results, bool applyFix)
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" });
        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (EditorUtility.DisplayCancelableProgressBar(
                    "Scanning Prefabs for LocalizedText", path, (float)i / guids.Length))
                break;

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(path);
                bool modified = ProcessGameObject(root, path, TmpAssetSourceType.Prefab, results, applyFix);
                if (modified && applyFix)
                    PrefabUtility.SaveAsPrefabAsset(root, path);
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

    private static void ScanScenes(List<TmpTextContentEntry> results, bool applyFix)
    {
        var guids = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" });
        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            EditorUtility.DisplayProgressBar("Scanning Scenes for LocalizedText", path, (float)i / guids.Length);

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

            bool modified = false;
            foreach (var root in scene.GetRootGameObjects())
                modified |= ProcessGameObject(root, path, TmpAssetSourceType.Scene, results, applyFix);

            if (modified && applyFix)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
        }
    }

    private static bool ProcessGameObject(GameObject root, string assetPath, TmpAssetSourceType src,
        List<TmpTextContentEntry> results, bool applyFix)
    {
        bool anyModified = false;
        var texts = root.GetComponentsInChildren<TMP_Text>(true);

        foreach (var tmp in texts)
        {
            var entry = new TmpTextContentEntry
            {
                assetPath = assetPath,
                sourceType = src,
                hierarchyPath = TmpProjectScanUtility.GetHierarchyPath(tmp.transform),
                objectName = tmp.gameObject.name,
                componentType = tmp.GetType().Name,
                text = tmp.text,
                // Same nested-prefab-instance reasoning as TmpAutoSizeScanner: attaching here would
                // create a per-instance override on the wrong asset — skip, it gets attached once
                // when the true source prefab is scanned directly.
                isNestedPrefabInstance = PrefabUtility.IsPartOfPrefabInstance(tmp)
                                          && PrefabUtility.GetNearestPrefabInstanceRoot(tmp.gameObject) != root
            };

            var alreadyHasComponent = tmp.GetComponent<LocalizedText>() != null;

            if (entry.isNestedPrefabInstance)
            {
                entry.notes = "Skipped — lives inside a nested prefab instance; attach on its source prefab instead.";
            }
            else if (alreadyHasComponent)
            {
                entry.notes = "Already has LocalizedText.";
            }
            else if (applyFix)
            {
                tmp.gameObject.AddComponent<LocalizedText>();
                EditorUtility.SetDirty(tmp.gameObject);
                if (PrefabUtility.IsPartOfPrefabInstance(tmp))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(tmp);

                entry.notes = "Attached LocalizedText.";
                anyModified = true;
            }
            else
            {
                entry.notes = "Would attach LocalizedText.";
            }

            results.Add(entry);
        }
        return anyModified;
    }
}
#endif
