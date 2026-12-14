using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(HierarchyMover))]
public class HierarchyMoverEditor : Editor
{
    private GameObject _prefabToSpawn;
    private string _newObjectName = "NewChild";

    public override void OnInspectorGUI()
    {
        HierarchyMover mover = (HierarchyMover)target;

        // ── Hierarchy Order ──────────────────────────────────────
        GUILayout.Space(4);
        GUILayout.Label("Hierarchy Order", EditorStyles.boldLabel);
        GUILayout.Space(2);

        GUILayout.BeginHorizontal();

        GUI.backgroundColor = new Color(0.6f, 0.8f, 1f);
        if (GUILayout.Button("▲  Up", GUILayout.Height(28)))
        {
            Undo.RecordObject(mover.transform, "Move Up in Hierarchy");
            mover.MoveUp();
        }

        GUI.backgroundColor = new Color(0.6f, 0.8f, 1f);
        if (GUILayout.Button("▼  Down", GUILayout.Height(28)))
        {
            Undo.RecordObject(mover.transform, "Move Down in Hierarchy");
            mover.MoveDown();
        }

        GUI.backgroundColor = Color.white;
        GUILayout.EndHorizontal();

        GUILayout.Space(4);

        int index = mover.transform.GetSiblingIndex();
        EditorGUILayout.HelpBox($"Current sibling index: {index}", MessageType.None);

        // ── Reparent to Selected ──────────────────────────────────
        GUILayout.Space(8);
        GUILayout.Label("Reparent to Selected", EditorStyles.boldLabel);
        GUILayout.Space(2);

        // Show the currently selected hierarchy object (excluding self)
        GameObject activeSelection = Selection.activeGameObject;
        bool isSelf        = activeSelection != null && activeSelection == mover.gameObject;
        bool isDescendant  = activeSelection != null && activeSelection.transform.IsChildOf(mover.transform);
        bool validTarget   = activeSelection != null && !isSelf && !isDescendant;

        if (activeSelection == null)
        {
            EditorGUILayout.HelpBox("No object selected in the Hierarchy.", MessageType.Info);
        }
        else if (isSelf)
        {
            EditorGUILayout.HelpBox("Cannot reparent an object to itself.", MessageType.Warning);
        }
        else if (isDescendant)
        {
            EditorGUILayout.HelpBox($"\"{activeSelection.name}\" is already a descendant — would create a cycle.", MessageType.Warning);
        }
        else
        {
            EditorGUILayout.HelpBox($"New parent: \"{activeSelection.name}\"", MessageType.None);
        }

        GUILayout.Space(4);

        GUI.enabled = validTarget;
        GUI.backgroundColor = new Color(1f, 0.85f, 0.5f); // light orange
        if (GUILayout.Button("⇗  Move as Child of Selected", GUILayout.Height(28)))
        {
            ReparentToSelected(mover.transform, activeSelection.transform);
        }
        GUI.backgroundColor = Color.white;
        GUI.enabled = true;

        // ── Add Child Object ──────────────────────────────────────
        GUILayout.Space(8);
        GUILayout.Label("Add Child Object", EditorStyles.boldLabel);
        GUILayout.Space(2);

        _prefabToSpawn = (GameObject)EditorGUILayout.ObjectField(
            "Prefab (optional)",
            _prefabToSpawn,
            typeof(GameObject),
            false
        );

        if (_prefabToSpawn == null)
        {
            _newObjectName = EditorGUILayout.TextField("Object Name", _newObjectName);
        }

        GUILayout.Space(4);

        GUI.backgroundColor = new Color(0.6f, 1f, 0.7f);
        if (GUILayout.Button("＋  Add as Child", GUILayout.Height(28)))
        {
            AddChildObject(mover.transform);
        }
        GUI.backgroundColor = Color.white;
    }

    private void ReparentToSelected(Transform subject, Transform newParent)
    {
        Undo.SetTransformParent(subject, newParent, "Reparent to Selected");

        // Keep the world position/rotation/scale intact after reparenting
        subject.SetParent(newParent, worldPositionStays: true);

        EditorGUIUtility.PingObject(subject.gameObject);
    }

    private void AddChildObject(Transform parent)
    {
        GameObject child;

        if (_prefabToSpawn != null)
        {
            child = (GameObject)PrefabUtility.InstantiatePrefab(_prefabToSpawn, parent);
            child.name = _prefabToSpawn.name;
        }
        else
        {
            child = new GameObject(string.IsNullOrWhiteSpace(_newObjectName)
                ? "NewChild"
                : _newObjectName);
            child.transform.SetParent(parent, false);
        }

        child.transform.localPosition = Vector3.zero;
        child.transform.localRotation = Quaternion.identity;
        child.transform.localScale    = Vector3.one;

        Undo.RegisterCreatedObjectUndo(child, "Add Child Object");
        Selection.activeGameObject = child;
        EditorGUIUtility.PingObject(child);
    }
}