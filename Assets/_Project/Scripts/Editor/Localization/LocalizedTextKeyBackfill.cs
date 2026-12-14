#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Spiro.Localization;

// One-time migration tool: backfills LocalizedText.localizationKey on every already-attached
// LocalizedText component by matching its sibling TMP_Text's current (design-time) English
// content back to a key, via LocalizationService.TryFindKeyForEnglishContent — the same
// exact/fuzzy matching Resolve used to do at runtime before it became a pure key lookup (see
// docs/localization.md). Mirrors LocalizedTextAttacher's dry-run/apply safety pattern
// closely (same scene/prefab scan-and-write plumbing). User-invoked via Tools/Localization/...
// menu items only — see LocalizationEditorWindow. Never run automatically.
public static class LocalizedTextKeyBackfill
{
    public static List<LocalizedTextKeyBackfillEntry> Run(bool applyFix, out string abortReason)
    {
        abortReason = null;
        var results = new List<LocalizedTextKeyBackfillEntry>();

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

    private static void ScanPrefabs(List<LocalizedTextKeyBackfillEntry> results, bool applyFix)
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" });
        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (EditorUtility.DisplayCancelableProgressBar(
                    "Scanning Prefabs for LocalizedText Keys", path, (float)i / guids.Length))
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
                results.Add(new LocalizedTextKeyBackfillEntry { assetPath = path, sourceType = TmpAssetSourceType.Prefab, notes = $"ERROR: {e.Message}" });
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }

    private static void ScanScenes(List<LocalizedTextKeyBackfillEntry> results, bool applyFix)
    {
        var guids = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" });
        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            EditorUtility.DisplayProgressBar("Scanning Scenes for LocalizedText Keys", path, (float)i / guids.Length);

            Scene scene;
            try
            {
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            }
            catch (Exception e)
            {
                results.Add(new LocalizedTextKeyBackfillEntry { assetPath = path, sourceType = TmpAssetSourceType.Scene, notes = $"ERROR opening scene: {e.Message}" });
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
        List<LocalizedTextKeyBackfillEntry> results, bool applyFix)
    {
        bool anyModified = false;
        var components = root.GetComponentsInChildren<LocalizedText>(true);

        foreach (var localizedText in components)
        {
            var entry = new LocalizedTextKeyBackfillEntry
            {
                assetPath = assetPath,
                sourceType = src,
                hierarchyPath = TmpProjectScanUtility.GetHierarchyPath(localizedText.transform),
                objectName = localizedText.gameObject.name,
            };

            var tmpText = localizedText.GetComponent<TMP_Text>();
            entry.text = tmpText != null ? tmpText.text : null;

            bool isNestedInstance = PrefabUtility.IsPartOfPrefabInstance(localizedText)
                                     && PrefabUtility.GetNearestPrefabInstanceRoot(localizedText.gameObject) != root;

            // A nested instance whose TMP_Text content is untouched from its source prefab gets
            // backfilled once when that source prefab is scanned directly — skip it here. But if this
            // instance overrides the text (e.g. a shared header prefab reused with a different title
            // per screen, like BGLine's TitleText), the source-prefab scan will never see this content,
            // so match against it and apply the key as a per-instance override too, same as the text.
            bool textOverridden = false;
            if (isNestedInstance && tmpText != null)
            {
                var tmpTextProp = new SerializedObject(tmpText).FindProperty("m_text");
                textOverridden = tmpTextProp != null && tmpTextProp.prefabOverride;
            }

            entry.isNestedPrefabInstance = isNestedInstance && !textOverridden;

            if (entry.isNestedPrefabInstance)
            {
                entry.notes = "Skipped — lives inside a nested prefab instance with no text override; backfill on its source prefab instead.";
                results.Add(entry);
                continue;
            }

            var serializedComponent = new SerializedObject(localizedText);
            var keyProperty = serializedComponent.FindProperty("localizationKey");

            if (!string.IsNullOrEmpty(keyProperty.stringValue))
            {
                entry.notes = $"Already has key '{keyProperty.stringValue}'.";
                results.Add(entry);
                continue;
            }

            if (tmpText == null)
            {
                entry.notes = "Skipped — no sibling TMP_Text component to read content from.";
                results.Add(entry);
                continue;
            }

            if (!LocalizationService.TryFindKeyForEnglishContent(tmpText.text, out var key))
            {
                entry.notes = $"No key match found for \"{tmpText.text}\" — needs a manually-typed key.";
                results.Add(entry);
                continue;
            }

            if (applyFix)
            {
                keyProperty.stringValue = key;
                serializedComponent.ApplyModifiedProperties();
                EditorUtility.SetDirty(localizedText);
                if (PrefabUtility.IsPartOfPrefabInstance(localizedText))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(localizedText);

                entry.notes = isNestedInstance
                    ? $"Backfilled key '{key}' as a per-instance override (text overridden from source prefab)."
                    : $"Backfilled key '{key}'.";
                anyModified = true;
            }
            else
            {
                entry.notes = isNestedInstance
                    ? $"Would backfill key '{key}' as a per-instance override (text overridden from source prefab)."
                    : $"Would backfill key '{key}'.";
            }

            results.Add(entry);
        }
        return anyModified;
    }
}

public class LocalizedTextKeyBackfillEntry
{
    public string assetPath;
    public TmpAssetSourceType sourceType;
    public string hierarchyPath;
    public string objectName;
    public string text;
    public bool isNestedPrefabInstance;
    public string notes;
}
#endif
