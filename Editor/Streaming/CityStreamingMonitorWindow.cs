using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Streaming;

namespace BSCCityBuilder.Editor.Streaming
{
/// <summary>Monitor dello streaming in Play mode: celle caricate per livello, operazioni in corso, tempi.</summary>
public sealed class CityStreamingMonitorWindow : EditorWindow
{
    private Vector2 scroll;
    private double nextRepaint;

    [MenuItem("Tools/City Builder/Avanzate/Streaming/Monitor", false, 360)]
    private static void Open() => GetWindow<CityStreamingMonitorWindow>("Streaming");

    private void Update()
    {
        if (!Application.isPlaying || EditorApplication.timeSinceStartup < nextRepaint) return;
        nextRepaint = EditorApplication.timeSinceStartup + 0.25;
        Repaint();
    }

    private void OnGUI()
    {
        CityStreamer[] streamers = FindObjectsByType<CityStreamer>(FindObjectsInactive.Exclude);
        if (streamers.Length == 0)
        {
            EditorGUILayout.HelpBox("Nessun City Streamer nella scena: cuoci le celle (Tools › City Builder › Avanzate › Streaming).",
                MessageType.Info);
            return;
        }
        if (!Application.isPlaying)
            EditorGUILayout.HelpBox("Le celle si caricano in Play mode.", MessageType.Info);

        scroll = EditorGUILayout.BeginScrollView(scroll);
        foreach (CityStreamer streamer in streamers)
        {
            EditorGUILayout.LabelField(streamer.name, EditorStyles.boldLabel);
            using (new EditorGUI.IndentLevelScope())
            {
                Transform focus = streamer.Focus;
                EditorGUILayout.LabelField("Segue", focus != null
                    ? focus.name + (streamer.target == null ? " (camera principale)" : string.Empty)
                    : "—");
                if (streamer.index == null)
                {
                    EditorGUILayout.HelpBox("Nessun indice: la città non è cotta.", MessageType.Warning);
                    continue;
                }
                if (!Application.isPlaying)
                {
                    EditorGUILayout.LabelField("Celle", streamer.index.Count.ToString());
                    continue;
                }
                streamer.Count(out int loaded, out int loading, out int unloading, out int failed);
                EditorGUILayout.LabelField("Pronta", streamer.IsReady ? "sì" : "no");
                EditorGUILayout.LabelField("Caricate / in corso", $"{loaded} / {loading + unloading}");
                if (failed > 0) EditorGUILayout.LabelField("Non caricabili", failed.ToString());
                foreach (CityStreamingLayer layer in System.Enum.GetValues(typeof(CityStreamingLayer)))
                {
                    int total = streamer.CellCount(layer);
                    if (total > 0) EditorGUILayout.LabelField(layer.ToString(), $"{streamer.LoadedCount(layer)} di {total}");
                }
                EditorGUILayout.LabelField("Caricamento medio / massimo",
                    $"{streamer.AverageLoadSeconds:0.00} s / {streamer.MaxLoadSeconds:0.00} s");
            }
        }
        EditorGUILayout.EndScrollView();
    }
}
}
