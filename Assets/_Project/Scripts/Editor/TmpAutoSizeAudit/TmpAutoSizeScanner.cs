#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Whether to switch enableAutoSizing on for components that have it off, when applying the fix.
// Min/Max are inert while the checkbox is off, so the practical intent of "fix this component"
// is to enable it at the same time — see docs/tmp_auto_size_audit.md §3.
// [Serializable] + a real default guard against EditorWindow's field-reset-on-domain-reload
// behavior for plain (non-[SerializeField]) reference-type fields — see TmpAutoSizeAuditWindow.OnEnable.
[Serializable]
public class ScanOptions
{
    public bool AutoEnableWhenFixing = true;
}

// Core scan/fix logic for the TMP Auto-Size audit tool. No UI dependency so it can be invoked
// headlessly from a MenuItem as well as from TmpAutoSizeAuditWindow.
public static class TmpAutoSizeScanner
{
    public static List<TmpAuditEntry> Run(bool applyFix, ScanOptions options, out string abortReason)
    {
        abortReason = null;
        var results = new List<TmpAuditEntry>();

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
            ScanPrefabs(results, applyFix, options);
            ScanScenes(results, applyFix, options);
        }
        finally
        {
            // Always restore whatever scenes the user had open before we started.
            if (originalSetup != null && originalSetup.Length > 0)
                EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
            EditorUtility.ClearProgressBar();
        }
        return results;
    }

    private static void ScanPrefabs(List<TmpAuditEntry> results, bool applyFix, ScanOptions options)
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" });
        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (EditorUtility.DisplayCancelableProgressBar(
                    "Scanning Prefabs", path, (float)i / guids.Length))
                break;

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(path);
                bool modified = ProcessGameObject(root, path, TmpAssetSourceType.Prefab, results, applyFix, options);
                if (modified && applyFix)
                    PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            catch (Exception e)
            {
                results.Add(new TmpAuditEntry { assetPath = path, sourceType = TmpAssetSourceType.Prefab, notes = $"ERROR: {e.Message}" });
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }

    private static void ScanScenes(List<TmpAuditEntry> results, bool applyFix, ScanOptions options)
    {
        var guids = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" });
        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            EditorUtility.DisplayProgressBar("Scanning Scenes", path, (float)i / guids.Length);

            Scene scene;
            try
            {
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            }
            catch (Exception e)
            {
                results.Add(new TmpAuditEntry { assetPath = path, sourceType = TmpAssetSourceType.Scene, notes = $"ERROR opening scene: {e.Message}" });
                continue;
            }

            bool modified = false;
            foreach (var root in scene.GetRootGameObjects())
                modified |= ProcessGameObject(root, path, TmpAssetSourceType.Scene, results, applyFix, options);

            if (modified && applyFix)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
        }
    }

    private static bool ProcessGameObject(GameObject root, string assetPath, TmpAssetSourceType src,
        List<TmpAuditEntry> results, bool applyFix, ScanOptions options)
    {
        bool anyModified = false;
        var texts = root.GetComponentsInChildren<TMP_Text>(true);

        foreach (var tmp in texts)
        {
            var entry = new TmpAuditEntry
            {
                assetPath = assetPath,
                sourceType = src,
                hierarchyPath = TmpProjectScanUtility.GetHierarchyPath(tmp.transform),
                componentType = tmp.GetType().Name,
                autoSizeWasEnabled = tmp.enableAutoSizing,
                fontSizeAtScanTime = tmp.fontSize,
                fontSizeMin = tmp.fontSizeMin,
                fontSizeMax = tmp.fontSizeMax,
                // A TMP component found while scanning Prefab A that actually lives inside a
                // nested Prefab B instance — fixing it here would create a per-instance override
                // on A instead of editing the true source B. Skip fixing (still reported) so B
                // gets fixed once when it is scanned directly. See plan §10.
                // GetNearestPrefabInstanceRoot returns a GameObject, not a Transform — comparing
                // against root.transform would always be unequal (different underlying object)
                // even for the correct root, so compare GameObject-to-GameObject here.
                isNestedPrefabInstance = PrefabUtility.IsPartOfPrefabInstance(tmp)
                                          && PrefabUtility.GetNearestPrefabInstanceRoot(tmp.gameObject) != root
            };

            if (!tmp.enableAutoSizing && applyFix && !entry.isNestedPrefabInstance)
            {
                Undo.RecordObject(tmp, "Fix TMP Auto Size");

                tmp.fontSizeMax = tmp.fontSize;
                tmp.fontSizeMin = 1f;
                if (options.AutoEnableWhenFixing)
                    tmp.enableAutoSizing = true;

                EditorUtility.SetDirty(tmp);
                if (PrefabUtility.IsPartOfPrefabInstance(tmp))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(tmp);

                entry.wasFixed = true;
                entry.fontSizeMin = tmp.fontSizeMin;
                entry.fontSizeMax = tmp.fontSizeMax;
                if (!options.AutoEnableWhenFixing)
                    entry.notes = "Min/Max updated only — Auto Size left OFF (AutoEnableWhenFixing was disabled for this run).";
                anyModified = true;
            }

            results.Add(entry);
        }
        return anyModified;
    }
}
#endif
