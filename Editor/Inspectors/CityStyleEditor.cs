using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Windows;

namespace BSCCityBuilder.Editor.Inspectors
{
/// <summary>Inspector dello stile: rimanda alla tavolozza, dove si modifica tutto.</summary>
[CustomEditor(typeof(CityStyle))]
public sealed class CityStyleEditor : UnityEditor.Editor
{
    private bool raw;

    public override void OnInspectorGUI()
    {
        var style = (CityStyle)target;
        EditorGUILayout.HelpBox(
            $"{style.RoadProfiles.Count} tipi di strada, {style.ZoneTypes.Count} zone, {style.zoning.bands.Count} fasce.\n" +
            "Lo stile si modifica nella tavolozza.", MessageType.None);
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Apri la tavolozza", GUILayout.Height(30))) CityStylePaletteWindow.Open(style);
        if (GUILayout.Button(new GUIContent("Problemi e assegnazione", "City Builder, scheda Stile"), GUILayout.Height(30)))
            CityBuilderStudioWindow.OpenStyle(style);
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.Space(4);
        raw = EditorGUILayout.Foldout(raw, "Tutti i campi", true);
        if (raw) DrawDefaultInspector();
    }
}
}
