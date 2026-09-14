using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Management;
using BSCCityBuilder.Editor.Windows;

namespace BSCCityBuilder.Editor.Inspectors
{
[CustomEditor(typeof(CityManager))]
public sealed class CityManagerEditor : UnityEditor.Editor
{
    public override void OnInspectorGUI()
    {
        GUILayout.Space(4f);
        if (GUILayout.Button("Apri City Builder", GUILayout.Height(34f)))
        {
            CityBuilderWindow.ShowWindow();
        }

        GUILayout.Space(8f);
        EditorGUILayout.LabelField("Visualizzazione Scene View", EditorStyles.boldLabel);

        serializedObject.Update();
        EditorGUILayout.PropertyField(serializedObject.FindProperty("showRoadVisualization"), new GUIContent("Rete stradale"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("showBlockVisualization"), new GUIContent("Blocchi"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("showLotVisualization"), new GUIContent("Lotti e volumi edifici"));
        if (serializedObject.ApplyModifiedProperties())
        {
            SceneView.RepaintAll();
        }

        EditorGUILayout.HelpBox(
            "Per città grandi, disattiva Blocchi e Lotti durante la modifica della rete stradale.",
            MessageType.Info);
    }
}
}
