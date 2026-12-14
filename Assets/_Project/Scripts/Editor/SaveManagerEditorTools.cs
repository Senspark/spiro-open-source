using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Spiro.Shared;
using UnityEditor;
using UnityEngine;

namespace Spiro.Editor
{
    /// <summary>
    /// Editor-only utility to wipe or hand-edit local save data, mirroring Unity's built-in
    /// "Edit → Clear All PlayerPrefs" but for <see cref="SaveManager"/>'s per-category files
    /// under Application.persistentDataPath/save/.
    /// </summary>
    internal static class SaveManagerEditorTools
    {
        [MenuItem("Tools/SaveManager/Clear Data")]
        private static void ClearData()
        {
            bool confirmed = EditorUtility.DisplayDialog(
                "Clear SaveManager Data",
                "This will permanently delete every SaveManager save file on this machine " +
                $"(under \"{Application.persistentDataPath}/save\"). This cannot be undone.",
                "Clear Data",
                "Cancel");

            if (!confirmed) return;

            SaveManager.DeleteAll();
            Debug.Log("[SaveManagerEditorTools] Cleared all SaveManager data.");
        }

        [MenuItem("Tools/SaveManager/Edit Data")]
        private static void EditData()
        {
            SaveFileEditorWindow.Open();
        }
    }

    /// <summary>
    /// Lists every existing SaveManager save file, decrypts whichever one is selected into an
    /// editable JSON text area, and re-encrypts it back to disk on Save. Purely a raw JSON editor —
    /// it does not validate field shapes against the target <see cref="SaveData"/> subclass, only
    /// that the text is well-formed JSON, so it's possible to save a file with wrong/missing fields
    /// (the same risk as hand-editing any save file). Intended for local debugging.
    /// </summary>
    internal sealed class SaveFileEditorWindow : EditorWindow
    {
        private List<SaveManager.SaveFileEntry> _entries = new();
        private SaveManager.SaveFileEntry? _selected;
        private string _loadedJson = string.Empty;
        private string _editedJson = string.Empty;
        private string _statusMessage = string.Empty;
        private MessageType _statusType = MessageType.None;

        private Vector2 _listScroll;
        private Vector2 _editScroll;

        public static void Open()
        {
            var window = GetWindow<SaveFileEditorWindow>("Save File Editor");
            window.minSize = new Vector2(640, 400);
            window.Refresh();
            window.Show();
        }

        private void Refresh()
        {
            _entries = SaveManager.GetSaveFileEntries();
            _entries.Sort((a, b) => string.CompareOrdinal(a.CategoryName, b.CategoryName));

            // Keep the current selection if its file still exists; otherwise clear the editor.
            if (_selected.HasValue)
            {
                var stillExists = _entries.Exists(e => e.FullPath == _selected.Value.FullPath);
                if (!stillExists) ClearSelection();
            }
        }

        private void ClearSelection()
        {
            _selected = null;
            _loadedJson = string.Empty;
            _editedJson = string.Empty;
            _statusMessage = string.Empty;
            _statusType = MessageType.None;
        }

        private void OnGUI()
        {
            DrawToolbar();

            EditorGUILayout.BeginHorizontal();
            DrawFileList();
            DrawEditor();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(70)))
                Refresh();
            if (GUILayout.Button("Open Save Folder", EditorStyles.toolbarButton, GUILayout.Width(120)))
                EditorUtility.RevealInFinder(SaveManager.GetSaveDirectory());
            GUILayout.FlexibleSpace();
            EditorGUILayout.LabelField(SaveManager.GetSaveDirectory(), EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        private void DrawFileList()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(220));
            EditorGUILayout.LabelField($"Save Files ({_entries.Count})", EditorStyles.boldLabel);

            _listScroll = EditorGUILayout.BeginScrollView(_listScroll);
            foreach (var entry in _entries)
            {
                bool isSelected = _selected.HasValue && _selected.Value.FullPath == entry.FullPath;
                GUI.backgroundColor = isSelected ? Color.cyan : Color.white;
                if (GUILayout.Button(entry.CategoryName, EditorStyles.miniButton))
                    SelectEntry(entry);
                GUI.backgroundColor = Color.white;
            }
            EditorGUILayout.EndScrollView();

            if (_entries.Count == 0)
                EditorGUILayout.HelpBox("No save files found on this machine yet.", MessageType.Info);

            EditorGUILayout.EndVertical();
        }

        private void SelectEntry(SaveManager.SaveFileEntry entry)
        {
            try
            {
                string json = SaveManager.DecryptSaveFile(entry.FullPath);
                string pretty = PrettyPrint(json);

                _selected = entry;
                _loadedJson = pretty;
                _editedJson = pretty;
                _statusMessage = $"Loaded {entry.CategoryName} ({Path.GetFileName(entry.FullPath)}).";
                _statusType = MessageType.Info;
            }
            catch (Exception ex)
            {
                ClearSelection();
                _statusMessage = $"Failed to decrypt '{entry.FullPath}': {ex.Message}";
                _statusType = MessageType.Error;
                Debug.LogError($"[SaveFileEditorWindow] {_statusMessage}");
            }
        }

        private void DrawEditor()
        {
            EditorGUILayout.BeginVertical();

            if (!_selected.HasValue)
            {
                EditorGUILayout.HelpBox("Select a save file on the left to preview and edit it.", MessageType.Info);
                EditorGUILayout.EndVertical();
                return;
            }

            var entry = _selected.Value;
            EditorGUILayout.LabelField(entry.CategoryName, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(entry.FullPath, EditorStyles.miniLabel);

            _editScroll = EditorGUILayout.BeginScrollView(_editScroll);
            _editedJson = EditorGUILayout.TextArea(_editedJson, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();

            bool isDirty = _editedJson != _loadedJson;

            EditorGUILayout.BeginHorizontal();
            GUI.enabled = isDirty;
            if (GUILayout.Button("Revert", GUILayout.Width(80)))
            {
                _editedJson = _loadedJson;
                _statusMessage = "Reverted unsaved changes.";
                _statusType = MessageType.Info;
            }
            if (GUILayout.Button("Save", GUILayout.Width(80)))
                SaveEdited(entry);
            GUI.enabled = true;
            if (isDirty) EditorGUILayout.LabelField("Unsaved changes", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_statusMessage))
                EditorGUILayout.HelpBox(_statusMessage, _statusType);

            EditorGUILayout.EndVertical();
        }

        private void SaveEdited(SaveManager.SaveFileEntry entry)
        {
            object parsed;
            try
            {
                parsed = JsonConvert.DeserializeObject(_editedJson);
            }
            catch (Exception ex)
            {
                _statusMessage = $"Invalid JSON, not saved: {ex.Message}";
                _statusType = MessageType.Error;
                return;
            }

            if (parsed == null)
            {
                _statusMessage = "Invalid JSON, not saved: content is empty/null.";
                _statusType = MessageType.Error;
                return;
            }

            bool confirmed = EditorUtility.DisplayDialog(
                "Save Edited Data",
                $"This will overwrite \"{Path.GetFileName(entry.FullPath)}\" with your edited content. " +
                "This cannot be undone.",
                "Save",
                "Cancel");
            if (!confirmed) return;

            try
            {
                // Re-serialize (rather than writing the raw text back) so the file matches the
                // compact format SaveStore normally writes, regardless of how the text area was formatted.
                string compact = JsonConvert.SerializeObject(parsed);
                SaveManager.EncryptSaveFile(entry.FullPath, compact, entry.CategoryType);

                string pretty = PrettyPrint(compact);
                _loadedJson = pretty;
                _editedJson = pretty;
                _statusMessage = $"Saved {entry.CategoryName}.";
                _statusType = MessageType.Info;
                Debug.Log($"[SaveFileEditorWindow] Saved edits to '{entry.FullPath}'.");
            }
            catch (Exception ex)
            {
                _statusMessage = $"Failed to save: {ex.Message}";
                _statusType = MessageType.Error;
                Debug.LogError($"[SaveFileEditorWindow] Failed to save '{entry.FullPath}': {ex}");
            }
        }

        private static string PrettyPrint(string json)
        {
            if (string.IsNullOrEmpty(json)) return json;
            try
            {
                object parsed = JsonConvert.DeserializeObject(json);
                return JsonConvert.SerializeObject(parsed, Formatting.Indented);
            }
            catch
            {
                return json;
            }
        }
    }
}
