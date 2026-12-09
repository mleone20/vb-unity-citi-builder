using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Tools;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>Arredo → Incroci: il tipo di ogni incrocio (semaforo, stop, precedenza...) per coppia di strade.</summary>
public sealed partial class CityStylePaletteWindow
{
    private const string JunctionsKey = "Arredo.Incroci";

    internal static readonly string[] ControlLabels = { "Libero", "Precedenza", "Stop", "Stop su tutti i rami", "Semaforo" };
    private static readonly string[] ControlHints =
    {
        "nessun ramo si ferma",
        "la strada secondaria cede il passo",
        "stop sulla strada secondaria",
        "tutti i rami si fermano",
        "tutti i rami hanno il semaforo"
    };

    private Slot JunctionSlot(StreetFurnitureSet set)
    {
        return new Slot
        {
            category = Category.Furniture,
            section = "Incroci",
            title = "Tipi d'incrocio",
            key = JunctionsKey,
            owner = set,
            get = () => new List<Object>(),
            set = _ => { },
            accepts = _ => false,
            countLabel = () => set.junctions == null || set.junctions.IsEmpty
                ? "non impostati: semafori ovunque"
                : "per coppia di strade",
            drawBody = () => DrawJunctionBody(set)
        };
    }

    private void DrawJunctionBody(StreetFurnitureSet set)
    {
        EditorGUILayout.LabelField(
            "Che cosa regola ogni incrocio, secondo le due strade più importanti che si incontrano. Decide quali regole " +
            "di arredo con il filtro 'Agli incroci' compaiono (semafori, stop, precedenze) e dove si formano le code del traffico. " +
            "La quota alternativa rende diversi incroci dello stesso tipo.",
            EditorStyles.wordWrappedMiniLabel);

        if (set.junctions == null || set.junctions.IsEmpty)
        {
            EditorGUILayout.HelpBox("Gli incroci non hanno ancora un tipo: le regole agli incroci valgono a ogni incrocio con tre o più " +
                                    "strade (oggi: un semaforo su ogni ramo).", MessageType.Info);
            if (GUILayout.Button(new GUIContent("Usa i tipi di una città americana",
                    "Semafori tra le strade principali, stop e precedenze sulle secondarie, stop su tutti i rami tra strade locali. " +
                    "Il semaforo vale solo agli incroci con semaforo; aggiunge le regole Stop e Precedenza con cartelli segnaposto."),
                    GUILayout.Width(260), GUILayout.Height(24)))
            {
                ApplyJunctionDefaults(set);
                GUIUtility.ExitGUI();
            }
            return;
        }

        List<RoadHierarchyLevel> levels = LevelsInUse();
        float labelWidth = 120f;
        for (int i = 0; i < levels.Count; i++)
        for (int j = i; j < levels.Count; j++)
            labelWidth = Mathf.Max(labelWidth, EditorStyles.boldLabel.CalcSize(PairLabel(levels[i], levels[j])).x + 8f);
        labelWidth = Mathf.Min(labelWidth, 360f);
        EditorGUILayout.Space(4);
        for (int i = 0; i < levels.Count; i++)
        for (int j = i; j < levels.Count; j++)
            DrawJunctionRow(set, levels[i], levels[j], labelWidth);

        EditorGUILayout.Space(4);
        EditorGUI.BeginChangeCheck();
        int fallback = EditorGUILayout.Popup(new GUIContent("Altre coppie", "Tipo per le coppie di strade non elencate sopra"),
            (int)set.junctions.fallback, ControlLabels);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(set, "Tipi d'incrocio");
            set.junctions.fallback = (JunctionControl)fallback;
            EditorUtility.SetDirty(set);
        }
        DrawJunctionRuleSummary(set);
    }

    private void DrawJunctionRow(StreetFurnitureSet set, RoadHierarchyLevel major, RoadHierarchyLevel minor, float labelWidth)
    {
        JunctionControlEntry entry = set.junctions.Find(major, minor);
        JunctionControl control = entry != null ? entry.control : set.junctions.fallback;
        JunctionControl alternative = entry != null ? entry.alternative : set.junctions.fallback;
        float share = entry != null ? entry.alternativeShare : 0f;

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label(PairLabel(major, minor), EditorStyles.boldLabel, GUILayout.Width(labelWidth));
        EditorGUI.BeginChangeCheck();
        int newControl = EditorGUILayout.Popup((int)control, ControlLabels, GUILayout.Width(150));
        GUILayout.Label(ControlHints[newControl], EditorStyles.miniLabel);
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.BeginHorizontal();
        GUILayout.Space(Mathf.Max(14f, labelWidth - 84f));
        GUILayout.Label("A volte invece", EditorStyles.miniLabel, GUILayout.Width(84));
        int newAlternative = EditorGUILayout.Popup((int)alternative, ControlLabels, GUILayout.Width(150));
        float newShare = EditorGUILayout.IntSlider(Mathf.RoundToInt(share * 100f), 0, 100) / 100f;
        GUILayout.Label("% degli incroci", EditorStyles.miniLabel, GUILayout.Width(90));
        EditorGUILayout.EndHorizontal();
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(set, "Tipi d'incrocio");
            entry = set.junctions.GetOrAdd(major, minor);
            entry.control = (JunctionControl)newControl;
            entry.alternative = (JunctionControl)newAlternative;
            entry.alternativeShare = newShare;
            EditorUtility.SetDirty(set);
        }
        EditorGUILayout.EndVertical();
    }

    /// <summary>Quali regole di arredo compaiono a ciascun tipo d'incrocio: si vede subito se un tipo non ha cartelli.</summary>
    private void DrawJunctionRuleSummary(StreetFurnitureSet set)
    {
        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("Cosa compare a ogni tipo", EditorStyles.miniBoldLabel);
        for (int c = ControlLabels.Length - 1; c >= 0; c--)
        {
            JunctionControlMask mask = JunctionControlTable.MaskOf((JunctionControl)c);
            var names = new List<string>();
            foreach (StreetFurnitureRule rule in set.rules)
            {
                if (rule == null || !rule.enabled) continue;
                if (rule.placement == StreetFurniturePlacement.AlongSidewalk) continue;
                if (rule.atJunctions != JunctionControlMask.None && (rule.atJunctions & mask) == 0) continue;
                names.Add(rule.name);
            }
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(14);
            GUILayout.Label(ControlLabels[c], EditorStyles.miniLabel, GUILayout.Width(120));
            GUILayout.Label(names.Count > 0 ? string.Join(", ", names) : "niente", names.Count > 0 ? EditorStyles.miniLabel : DisabledLabel);
            EditorGUILayout.EndHorizontal();
        }
    }

    /// <summary>Livelli delle strade dello stile, dal più importante.</summary>
    private List<RoadHierarchyLevel> LevelsInUse()
    {
        var levels = new List<RoadHierarchyLevel>();
        foreach (RoadProfile profile in style.RoadProfiles)
            if (profile != null && !levels.Contains(profile.hierarchyLevel)) levels.Add(profile.hierarchyLevel);
        if (levels.Count == 0) levels.Add(RoadHierarchyLevel.LocalStreet);
        levels.Sort((a, b) => b.CompareTo(a));
        return levels;
    }

    /// <summary>"Avenue × Street": i tipi di strada della coppia; i livelli nel tooltip.</summary>
    private GUIContent PairLabel(RoadHierarchyLevel major, RoadHierarchyLevel minor) =>
        new GUIContent(RoadNames(major) + "  ×  " + RoadNames(minor), LevelName(major) + " × " + LevelName(minor));

    /// <summary>Tipi di strada dello stile con quel livello ("Street / Bike Street"); il livello se non ce ne sono.</summary>
    private string RoadNames(RoadHierarchyLevel level)
    {
        var roads = new List<string>();
        foreach (RoadProfile profile in style.RoadProfiles)
            if (profile != null && profile.hierarchyLevel == level) roads.Add(profile.GetDisplayName());
        return roads.Count > 0 ? string.Join(" / ", roads) : LevelName(level);
    }

    private string LevelName(RoadHierarchyLevel level)
    {
        string name;
        switch (level)
        {
            case RoadHierarchyLevel.Highway: name = "Superstrada"; break;
            case RoadHierarchyLevel.MainRoad: name = "Principale"; break;
            case RoadHierarchyLevel.Alley: name = "Vicolo"; break;
            default: name = "Locale"; break;
        }
        return name;
    }

    /// <summary>Copia della regola subito sotto: per avere oggetti diversi in zone o incroci diversi.</summary>
    private void DrawDuplicateRule(StreetFurnitureSet set, StreetFurnitureRule rule)
    {
        EditorGUILayout.BeginHorizontal();
        GUILayout.Space(EditorGUI.indentLevel * 15f);
        if (GUILayout.Button(new GUIContent("Duplica regola",
                "Crea una copia della regola subito sotto: cambia i prefab e le zone (o gli incroci) della copia"),
                EditorStyles.miniButton, GUILayout.Width(110)))
        {
            Undo.RecordObject(set, "Duplica arredo");
            var copy = JsonUtility.FromJson<StreetFurnitureRule>(JsonUtility.ToJson(rule));
            copy.prefabs = new List<GameObject>(rule.prefabs);
            copy.onlyZones = new List<ZoneType>(rule.onlyZones ?? new List<ZoneType>());
            copy.onlyProfiles = new List<RoadProfile>(rule.onlyProfiles ?? new List<RoadProfile>());
            copy.name = rule.name + " 2";
            set.rules.Insert(set.rules.IndexOf(rule) + 1, copy);
            EditorUtility.SetDirty(set);
            selectedKey = copy;
            GUIUtility.ExitGUI();
        }
        EditorGUILayout.EndHorizontal();
    }

    private void ApplyJunctionDefaults(StreetFurnitureSet set)
    {
        Undo.RecordObject(set, "Tipi d'incrocio");
        set.junctions = JunctionControlTable.AmericanDefaults();

        // Semafori solo dove c'è il semaforo.
        foreach (StreetFurnitureRule rule in set.rules)
            if (rule != null && rule.atJunctions == JunctionControlMask.None && rule.placement == StreetFurniturePlacement.JunctionApproach &&
                CityStylePrefabUtility.SameKind(rule.name, "Semafori"))
                rule.atJunctions = JunctionControlMask.Signal;

        CityBuilderMenu.CreateExampleJunctionSigns(out GameObject stop, out GameObject yield);
        if (!set.rules.Exists(r => r != null && r.name == "Stop"))
            set.rules.Add(CityBuilderMenu.ExampleSignRule("Stop", stop, JunctionControlMask.Stop | JunctionControlMask.AllWayStop));
        if (!set.rules.Exists(r => r != null && r.name == "Precedenza"))
            set.rules.Add(CityBuilderMenu.ExampleSignRule("Precedenza", yield, JunctionControlMask.Yield));
        EditorUtility.SetDirty(set);
        AssetDatabase.SaveAssets();
    }
}
}
