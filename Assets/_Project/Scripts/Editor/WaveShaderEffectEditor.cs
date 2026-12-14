using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(WaveShaderEffect))]
public class WaveShaderEffectEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        EditorGUILayout.Space();

        if (GUILayout.Button("Reset to Default"))
        {
            foreach (var t in targets)
            {
                var effect = (WaveShaderEffect)t;
                Undo.RecordObject(effect, "Reset Wave Effect to Default");
                effect.ResetToDefault();
                EditorUtility.SetDirty(effect);
            }
        }
    }
}
