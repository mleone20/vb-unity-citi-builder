using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Editor.Roads;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Studio › Parchi e spazi aperti: per ogni area mostra stile e layout scelti, cosa contiene e perché manca
/// qualcosa; cambia la variante di un isolato e disegna aree ed etichette nella Scene view.
/// </summary>
public sealed partial class CityBuilderStudioWindow
{
    private static readonly Color AreaColor = new Color(0.35f, 0.85f, 0.45f, 1f);
    private static readonly Color BlockAreaColor = new Color(0.6f, 0.6f, 0.6f, 0.8f);
    private static readonly Color SelectedAreaColor = new Color(1f, 0.85f, 0.2f, 1f);
    private static GUIStyle sceneLabel;

    private readonly HashSet<int> openAreas = new HashSet<int>();
    private int selectedArea = -1;
    private Vector2 parksScroll;
    private bool parksHooked;

    private static bool ParksOverlay
    {
        get => EditorPrefs.GetBool(PrefsPrefix + "ParksOverlay", true);
        set => EditorPrefs.SetBool(PrefsPrefix + "ParksOverlay", value);
    }

    private static bool ParksOnlyTyped
    {
        get => EditorPrefs.GetBool(PrefsPrefix + "ParksOnlyTyped", true);
        set => EditorPrefs.SetBool(PrefsPrefix + "ParksOnlyTyped", value);
    }

    private static bool ParksOpen
    {
        get => EditorPrefs.GetBool(PrefsPrefix + "ParksOpen", true);
        set => EditorPrefs.SetBool(PrefsPrefix + "ParksOpen", value);
    }

    private void HookParksOverlay(bool on)
    {
        if (on == parksHooked) return;
        parksHooked = on;
        if (on) SceneView.duringSceneGui += DrawParksInScene;
        else SceneView.duringSceneGui -= DrawParksInScene;
        SceneView.RepaintAll();
    }

    private void DrawParks(CityData data)
    {
        Section("PARCHI E SPAZI APERTI");
        OpenSpaceSet set = manager.GetOpenSpaceSet();
        if (set == null)
        {
            EditorGUILayout.HelpBox("Lo stile non ha parchi e spazi aperti: aggiungili dalla Tavolozza › Parchi.", MessageType.Info);
            if (GUILayout.Button("Apri Tavolozza › Parchi")) CityStylePaletteWindow.Open(manager.GetStyle(), CityStylePaletteWindow.Category.Parks);
            HookParksOverlay(false);
            return;
        }

        bool built = manager.transform.Find(OpenSpaceHost.OutputRootName) != null;
        List<OpenSpaceAreaReport> reports = OpenSpaceHost.Reports(manager, false);

        EditorGUILayout.BeginHorizontal();
        bool open = EditorGUILayout.Foldout(ParksOpen, built
            ? "Cosa c'è in ogni area (ultima costruzione)"
            : "Cosa verrebbe costruito in ogni area (anteprima)", true);
        if (open != ParksOpen) ParksOpen = open;
        GUILayout.FlexibleSpace();
        if (GUILayout.Button(new GUIContent("Aggiorna", "Ricalcola il resoconto con lo stile e i dati attuali, senza costruire."),
                EditorStyles.miniButtonLeft, GUILayout.Width(70)))
        {
            reports = OpenSpaceHost.Reports(manager, true);
        }
        if (GUILayout.Button(new GUIContent("Tavolozza", "Asset dei parchi: layout, moduli, parchi interi, oggetti sparsi."),
                EditorStyles.miniButtonRight, GUILayout.Width(70)))
        {
            CityStylePaletteWindow.Open(manager.GetStyle(), CityStylePaletteWindow.Category.Parks);
        }
        EditorGUILayout.EndHorizontal();

        HookParksOverlay(open && ParksOverlay);
        if (!open) return;

        EditorGUILayout.BeginHorizontal();
        bool overlay = EditorGUILayout.ToggleLeft(new GUIContent("Mostra nella Scene view", "Contorno ed etichetta di ogni area."), ParksOverlay, GUILayout.Width(170));
        if (overlay != ParksOverlay)
        {
            ParksOverlay = overlay;
            HookParksOverlay(overlay);
        }
        bool onlyTyped = EditorGUILayout.ToggleLeft(new GUIContent("Solo parchi e cortili", "Nasconde il suolo degli isolati (stile 'block')."), ParksOnlyTyped);
        if (onlyTyped != ParksOnlyTyped)
        {
            ParksOnlyTyped = onlyTyped;
            SceneView.RepaintAll();
        }
        EditorGUILayout.EndHorizontal();

        int shown = 0, withoutStyle = 0, withNotes = 0;
        foreach (OpenSpaceAreaReport report in reports)
        {
            if (!Visible(report)) continue;
            shown++;
            if (string.IsNullOrEmpty(report.styleName)) withoutStyle++;
            if (report.notes.Count > 0) withNotes++;
        }
        EditorGUILayout.LabelField($"{shown} aree" + (withoutStyle > 0 ? $", {withoutStyle} senza stile" : string.Empty) +
                                   (withNotes > 0 ? $", {withNotes} con note" : string.Empty), EditorStyles.miniLabel);
        if (shown == 0)
        {
            EditorGUILayout.LabelField(reports.Count == 0
                ? "Nessuna area: genera i lotti (le zone parco diventano aree) o premi Aggiorna."
                : "Solo suolo degli isolati: togli 'Solo parchi e cortili' per vederlo.", EditorStyles.wordWrappedMiniLabel);
            return;
        }

        parksScroll = EditorGUILayout.BeginScrollView(parksScroll, GUILayout.MaxHeight(320));
        foreach (OpenSpaceAreaReport report in reports)
        {
            if (Visible(report)) DrawAreaRow(data, report, built);
        }
        EditorGUILayout.EndScrollView();
    }

    private static bool Visible(OpenSpaceAreaReport report)
    {
        return !ParksOnlyTyped || report.typeId != OpenSpaceStyle.BlockTypeId;
    }

    private void DrawAreaRow(CityData data, OpenSpaceAreaReport report, bool built)
    {
        bool selected = report.areaIndex == selectedArea;
        var box = new GUIStyle(EditorStyles.helpBox);
        if (selected) GUI.backgroundColor = new Color(1f, 0.92f, 0.6f);
        EditorGUILayout.BeginVertical(box);
        GUI.backgroundColor = Color.white;

        EditorGUILayout.BeginHorizontal();
        bool open = openAreas.Contains(report.areaIndex);
        string title = (string.IsNullOrEmpty(report.label) ? "Area " + report.areaIndex : report.label) +
                       (report.surface > 0f ? $"  ·  {report.surface:0} m²" : string.Empty);
        bool nowOpen = EditorGUILayout.Foldout(open, title, true);
        if (nowOpen != open)
        {
            if (nowOpen) openAreas.Add(report.areaIndex);
            else openAreas.Remove(report.areaIndex);
        }
        GUILayout.FlexibleSpace();
        if (GUILayout.Button(new GUIContent("Inquadra", "Seleziona l'area e la inquadra nella Scene view."), EditorStyles.miniButtonLeft, GUILayout.Width(62)))
        {
            selectedArea = report.areaIndex;
            Frame(report);
        }
        CityBlock block = report.blockId >= 0 ? data.GetBlock(report.blockId) : null;
        using (new EditorGUI.DisabledScope(block == null))
        {
            if (GUILayout.Button(new GUIContent("◀", "Variante precedente di parchi e cortili di questo isolato."), EditorStyles.miniButtonMid, GUILayout.Width(24)))
                StepOpenSpaceVariant(data, block, -1, built);
            if (GUILayout.Button(new GUIContent("Variante ▶", "Un altro layout e un'altra disposizione per parchi e cortili di questo isolato " +
                                                              "(i lotti restano). Se i parchi sono costruiti, si ricostruiscono subito."),
                    EditorStyles.miniButtonRight, GUILayout.Width(72)))
                StepOpenSpaceVariant(data, block, +1, built);
        }
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.LabelField(report.Summary + (block != null && block.openSpaceVariant != 0 ? $"  ·  variante {block.openSpaceVariant}" : string.Empty),
            EditorStyles.wordWrappedMiniLabel);
        if (nowOpen)
        {
            if (report.notes.Count == 0)
                EditorGUILayout.LabelField("Tutto quello che lo stile prevede è stato messo.", EditorStyles.wordWrappedMiniLabel);
            foreach (string note in report.notes)
                EditorGUILayout.LabelField("• " + note, EditorStyles.wordWrappedMiniLabel);
        }
        else if (report.notes.Count > 0)
        {
            EditorGUILayout.LabelField($"{report.notes.Count} note (apri per leggerle)", EditorStyles.miniLabel);
        }
        EditorGUILayout.EndVertical();
    }

    private void StepOpenSpaceVariant(CityData data, CityBlock block, int delta, bool built)
    {
        Undo.RecordObject(data, "Variante spazi aperti");
        block.openSpaceVariant += delta;
        EditorUtility.SetDirty(data);
        if (built)
        {
            using (CityGeneratedUndo.Suspend())
                lastReport = OpenSpaceHost.Build(manager).ToMultilineString();
        }
        else
        {
            OpenSpaceHost.Reports(manager, true);
        }
        SceneView.RepaintAll();
        GUIUtility.ExitGUI();
    }

    private static void Frame(OpenSpaceAreaReport report)
    {
        if (report.polygon == null || report.polygon.Count == 0) return;
        var bounds = new Bounds(new Vector3(report.center.x, report.height, report.center.y), Vector3.zero);
        foreach (Vector2 p in report.polygon) bounds.Encapsulate(new Vector3(p.x, report.height, p.y));
        SceneView view = SceneView.lastActiveSceneView;
        if (view == null) return;
        view.Frame(bounds, false);
        SceneView.RepaintAll();
    }

    private void DrawParksInScene(SceneView view)
    {
        if (manager == null) return;
        List<OpenSpaceAreaReport> reports = OpenSpaceHost.Reports(manager, false);
        if (sceneLabel == null)
        {
            sceneLabel = new GUIStyle(EditorStyles.helpBox) { fontSize = 11, richText = true, alignment = TextAnchor.MiddleCenter };
        }
        foreach (OpenSpaceAreaReport report in reports)
        {
            if (!Visible(report) || report.polygon == null || report.polygon.Count < 3) continue;
            bool selected = report.areaIndex == selectedArea;
            bool typed = report.typeId != OpenSpaceStyle.BlockTypeId;
            Handles.color = selected ? SelectedAreaColor : typed ? AreaColor : BlockAreaColor;
            float y = report.height + 0.3f;
            var points = new Vector3[report.polygon.Count + 1];
            for (int i = 0; i < report.polygon.Count; i++) points[i] = new Vector3(report.polygon[i].x, y, report.polygon[i].y);
            points[points.Length - 1] = points[0];
            Handles.DrawAAPolyLine(selected ? 5f : 3f, points);

            // Etichette solo da vicino o per l'area selezionata: da lontano sarebbero illeggibili.
            var anchor = new Vector3(report.center.x, y + 2f, report.center.y);
            float distance = Vector3.Distance(view.camera.transform.position, anchor);
            if (!selected && distance > 600f) continue;
            string name = string.IsNullOrEmpty(report.label) ? "Area " + report.areaIndex : report.label;
            string text = "<b>" + name + "</b>\n" + report.Summary;
            if (report.notes.Count > 0) text += "\n<color=#c08000>" + report.notes.Count + " note</color>";
            Handles.Label(anchor, text, sceneLabel);
        }
    }
}
}
