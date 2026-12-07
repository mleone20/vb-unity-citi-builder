using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Tools;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Controllo dei prefab nella tavolozza: un segnale sulle miniature con problemi e un riquadro nel gruppo, così i
/// prefab dei pacchetti che danno avvisi o escono girati si vedono prima di costruire.
/// </summary>
public sealed partial class CityStylePaletteWindow
{
    private readonly Dictionary<(Object prefab, CityPrefabRole role, PrefabForward forward), List<CityPrefabIssue>> prefabIssues =
        new Dictionary<(Object, CityPrefabRole, PrefabForward), List<CityPrefabIssue>>();

    private void OnFocus()
    {
        // I prefab possono essere cambiati altrove: si ricontrollano quando la finestra torna in primo piano.
        prefabIssues.Clear();
        CityPrefabCheck.ClearCache();
    }

    private static bool TryRole(Slot slot, out CityPrefabRole role, out PrefabForward forward)
    {
        forward = PrefabForward.PlusZ;
        role = CityPrefabRole.Building;
        switch (slot.key)
        {
            case TrafficRule rule: role = CityPrefabRole.Vehicle; forward = rule.forward; return true;
            case StreetFurnitureRule rule: role = CityPrefabRole.Furniture; forward = rule.forward; return true;
            case OpenSpaceScatter scatter: role = CityPrefabRole.ParkObject; forward = scatter.forward; return true;
        }
        if (slot.category == Category.Parks) { role = CityPrefabRole.ParkObject; return true; }
        if (slot.category == Category.Buildings) { role = CityPrefabRole.Building; return true; }
        return false;
    }

    private List<CityPrefabIssue> IssuesOf(Slot slot, Object item)
    {
        if (!(item is GameObject prefab) || !TryRole(slot, out CityPrefabRole role, out PrefabForward forward)) return null;
        var key = (item, role, forward);
        if (!prefabIssues.TryGetValue(key, out List<CityPrefabIssue> issues))
            prefabIssues[key] = issues = CityPrefabCheck.Check(prefab, role, forward);
        return issues;
    }

    /// <summary>Segnale in alto a sinistra della miniatura: rosso se il prefab dà problemi, giallo per i consigli.</summary>
    private void DrawTileIssues(Slot slot, Object prefab, Rect image)
    {
        List<CityPrefabIssue> issues = IssuesOf(slot, prefab);
        if (issues == null || issues.Count == 0) return;
        bool severe = issues.Exists(i => i.severe);
        var lines = new List<string>();
        foreach (CityPrefabIssue issue in issues) lines.Add("• " + issue.message);
        var badge = new Rect(image.x + 3f, image.yMax - 21f, 18f, 18f);
        GUI.Label(badge, new GUIContent(EditorGUIUtility.IconContent(severe ? "console.erroricon.sml" : "console.warnicon.sml").image,
            string.Join("\n", lines)));
    }

    /// <summary>Riepilogo dei problemi dei prefab del gruppo, sotto le impostazioni.</summary>
    private void DrawSlotIssues(Slot slot)
    {
        if (!TryRole(slot, out _, out _)) return;
        var severe = new List<string>();
        int minor = 0;
        foreach (Object item in slot.get())
        {
            List<CityPrefabIssue> issues = IssuesOf(slot, item);
            if (issues == null) continue;
            foreach (CityPrefabIssue issue in issues)
                if (issue.severe) severe.Add(item.name + ": " + issue.message);
                else minor++;
        }
        if (severe.Count == 0) return;
        const int shown = 3;
        string text = string.Join("\n", severe.GetRange(0, Mathf.Min(shown, severe.Count)));
        if (severe.Count > shown) text += $"\n…e altri {severe.Count - shown} (passa sopra i segnali delle miniature)";
        if (minor > 0) text += $"\n{minor} consigli minori sulle miniature.";
        EditorGUILayout.HelpBox(text, MessageType.Warning);
    }

    /// <summary>Dopo un'aggiunta: se tra i nuovi prefab ce n'è qualcuno con problemi gravi, lo si dice subito.</summary>
    private void NotifyIssues(Slot slot, IEnumerable<Object> added)
    {
        int bad = 0;
        foreach (Object item in added)
        {
            List<CityPrefabIssue> issues = IssuesOf(slot, item);
            if (issues != null && issues.Exists(i => i.severe)) bad++;
        }
        if (bad > 0)
            ShowNotification(new GUIContent(bad == 1 ? "1 prefab ha problemi: vedi il segnale rosso" : $"{bad} prefab hanno problemi: vedi i segnali rossi"));
    }
}
}
