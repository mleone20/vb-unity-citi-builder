using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Editor.Tools;
using BSCCityBuilder.Editor.Roads;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Scheda Stile: scelta, creazione e duplicazione dello stile, assegnazione alla città e problemi con la
/// correzione a un clic. Tutto ciò che lo stile contiene (strade, zone, regole, motore, arredo, parchi,
/// traffico) si modifica nella tavolozza: qui ci sono solo i rimandi alle sue pagine.
/// </summary>
internal sealed class CityStylePanel
{
    private sealed class Problem
    {
        public string message;
        public MessageType type;
        public string fixLabel;
        public Action fix;
    }

    private CityStyle style;
    private CityManager manager;
    private bool creating;
    private string newName = "Nuovo stile";
    private int newTemplate;


    public void Select(CityStyle value)
    {
        if (value != null) style = value;
    }

    public static void PingFolder(CityStyle style)
    {
        string folder = CityStyleUtility.FolderOf(style);
        Object folderAsset = string.IsNullOrEmpty(folder) ? style : AssetDatabase.LoadAssetAtPath<Object>(folder);
        EditorUtility.FocusProjectWindow();
        EditorGUIUtility.PingObject(folderAsset);
        Selection.activeObject = style;
    }

    // ── Pagina ───────────────────────────────────────────────────────────────

    public void Draw(CityManager manager, EditorWindow window)
    {
        this.manager = manager;
        if (style == null && manager != null) style = manager.GetStyle();
        DrawHeader(manager);
        DrawPaletteButton();
        if (style == null) return;

        EditorGUI.BeginChangeCheck();
        var serialized = new SerializedObject(style);
        serialized.Update();
        EditorGUILayout.PropertyField(serialized.FindProperty("description"), new GUIContent("Descrizione"));
        if (serialized.ApplyModifiedProperties()) EditorUtility.SetDirty(style);

        DrawProblems();
    }

    private void DrawHeader(CityManager manager)
    {
        List<CityStyle> styles = CityStyleUtility.FindAll();
        EditorGUILayout.BeginHorizontal();
        int index = style != null ? styles.IndexOf(style) : -1;
        var names = new string[styles.Count];
        for (int i = 0; i < styles.Count; i++) names[i] = styles[i].name;
        int picked = EditorGUILayout.Popup("Stile", index, names);
        if (picked != index && picked >= 0) style = styles[picked];
        if (GUILayout.Button(new GUIContent("Nuovo", "Crea un nuovo stile da un modello"), GUILayout.Width(52))) creating = !creating;
        using (new EditorGUI.DisabledScope(style == null))
        {
            if (GUILayout.Button(new GUIContent("Duplica", "Copia questo stile (con strade, zone e set) per farne una variante"), GUILayout.Width(58)))
            {
                newName = style.name + " variante";
                CityStyle copy = CityStyleUtility.Duplicate(style, newName);
                if (copy != null) style = copy;
                GUIUtility.ExitGUI();
            }
            if (GUILayout.Button(new GUIContent("Cartella", "Mostra la cartella dello stile nella finestra Project"), GUILayout.Width(62)))
                PingFolder(style);
        }
        EditorGUILayout.EndHorizontal();

        if (creating || style == null)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Nuovo stile", EditorStyles.boldLabel);
            newName = EditorGUILayout.TextField("Nome", newName);
            newTemplate = EditorGUILayout.Popup(new GUIContent("Parti da", "Americana: esempio completo con prefab segnaposto. Vuoto: una strada e una zona."),
                newTemplate, CityStyleUtility.Templates);
            EditorGUILayout.LabelField("Verrà creato in " + CityStyleUtility.StylesRoot + "/" + CityStyleUtility.SafeName(newName), EditorStyles.miniLabel);
            if (GUILayout.Button("Crea stile", GUILayout.Height(26)))
            {
                style = CityStyleUtility.CreateFromTemplate(CityStyleUtility.Templates[newTemplate], newName);
                creating = false;
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndVertical();
        }

        if (style != null && manager != null && manager.GetCityData() != null && manager.GetStyle() != style)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            EditorGUILayout.LabelField("La città '" + manager.name + "' usa un altro stile.", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("Usa per la città", GUILayout.Width(110))) CityStyleUtility.AssignStyle(manager, style);
            EditorGUILayout.EndHorizontal();
        }
    }

    // ── Tavolozza ────────────────────────────────────────────────────────────

    private void DrawPaletteButton()
    {
        if (style == null) return;
        EditorGUILayout.Space(6);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField("Il contenuto dello stile si modifica nella tavolozza: prefab trascinati nelle categorie, " +
                                   "materiali delle strade, sezioni, regole delle zone e motore delle strade.", EditorStyles.wordWrappedMiniLabel);
        if (GUILayout.Button(new GUIContent("Apri la tavolozza", "Tutto lo stile, per categoria"), GUILayout.Width(130), GUILayout.Height(30)))
            CityStylePaletteWindow.Open(style);
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.BeginHorizontal();
        PageButton("Edifici", CityStylePaletteWindow.Category.Buildings);
        PageButton("Arredo", CityStylePaletteWindow.Category.Furniture);
        PageButton("Parchi", CityStylePaletteWindow.Category.Parks);
        PageButton("Traffico", CityStylePaletteWindow.Category.Traffic);
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.BeginHorizontal();
        PageButton("Strade", CityStylePaletteWindow.Category.Roads);
        PageButton("Sezioni", CityStylePaletteWindow.Category.Sections);
        PageButton("Zone", CityStylePaletteWindow.Category.Zoning);
        PageButton("Motore", CityStylePaletteWindow.Category.Engine);
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.EndVertical();
    }

    private void PageButton(string label, CityStylePaletteWindow.Category page)
    {
        if (GUILayout.Button(label, EditorStyles.miniButton)) Palette(page);
    }

    private void Palette(CityStylePaletteWindow.Category page) => CityStylePaletteWindow.Open(style, page);

    // ── Problemi ─────────────────────────────────────────────────────────────

    private List<Problem> CollectProblems()
    {
        var problems = new List<Problem>();
        IReadOnlyList<RoadProfile> roads = style.RoadProfiles;
        IReadOnlyList<ZoneType> zones = style.ZoneTypes;
        CityZoningRules rules = style.zoning;

        int roadCount = 0;
        bool anySidewalk = false;
        foreach (RoadProfile road in roads)
        {
            if (road == null) continue;
            roadCount++;
            anySidewalk |= road.HasSidewalks;
            if (road.meshMaterial == null)
                problems.Add(new Problem
                {
                    message = $"La strada '{road.GetDisplayName()}' non ha il materiale dell'asfalto: le mesh resterebbero rosa.",
                    type = MessageType.Warning, fixLabel = "Materiali base",
                    fix = () => CityBuilderMenu.ApplyBaseRoadMaterials(road)
                });
        }
        if (roadCount == 0)
            problems.Add(new Problem { message = "Nessun tipo di strada: non si può disegnare.", type = MessageType.Error, fixLabel = "Aggiungi", fix = AddRoad });
        else if (style.DefaultRoadProfile == null || !style.Contains(style.DefaultRoadProfile))
            problems.Add(new Problem
            {
                message = "Manca il tipo di strada predefinito.", type = MessageType.Warning, fixLabel = "Usa il primo",
                fix = () => { Record("Strada predefinita"); style.SetDefaultRoadProfile(FirstRoad()); }
            });
        if (style.streetFurniture != null && roadCount > 0 && !anySidewalk)
            problems.Add(new Problem
            {
                message = "Nessuna strada ha marciapiedi: l'arredo urbano non avrà dove stare.", type = MessageType.Warning,
                fixLabel = "Aggiungi marciapiedi",
                fix = () => CityBuilderMenu.AddDefaultSidewalks(new List<RoadProfile>(style.RoadProfiles))
            });

        int buildingZones = 0;
        foreach (ZoneType zone in zones)
        {
            if (zone == null) continue;
            if (zone.IsOpenSpace)
            {
                if (style.openSpace == null)
                    problems.Add(new Problem
                    {
                        message = $"La zona '{zone.GetDisplayName()}' è uno spazio aperto ma lo stile non ha un set Parchi e spazi aperti.",
                        type = MessageType.Warning, fixLabel = "Crea esempio", fix = () => CreateExampleOpenSpace()
                    });
                continue;
            }
            buildingZones++;
            List<GameObject> placeholders = CityStyleUtility.PlaceholderPrefabs(zone);
            if (placeholders.Count > 0)
            {
                bool real = CityStyleUtility.HasRealBuildings(zone);
                problems.Add(new Problem
                {
                    message = real
                        ? $"La zona '{zone.GetDisplayName()}' usa ancora {placeholders.Count} segnaposto di esempio come edifici ({string.Join(", ", placeholders.ConvertAll(p => p.name))})."
                        : $"La zona '{zone.GetDisplayName()}' ha solo edifici segnaposto di esempio: aggiungi i tuoi nella tavolozza.",
                    type = real ? MessageType.Warning : MessageType.Info,
                    fixLabel = real ? "Togli segnaposto" : "Tavolozza",
                    fix = real
                        ? (Action)(() => { CityStyleUtility.RemovePlaceholders(zone); AssetDatabase.SaveAssets(); })
                        : () => CityStylePaletteWindow.Open(style)
                });
            }
            foreach (ModularBuildingKit kit in zone.GetModularKits())
                if (CityStyleUtility.IsPlaceholderKit(kit))
                    problems.Add(new Problem
                    {
                        message = $"La zona '{zone.GetDisplayName()}' usa il kit '{kit.name}' con moduli segnaposto (blocchi a tinta unita): " +
                                  "sostituisci i moduli con quelli del tuo kit, o abbassane il peso.",
                        type = MessageType.Info, fixLabel = "Tavolozza", fix = () => CityStylePaletteWindow.Open(style)
                    });
            if (!HasBuildings(zone))
                problems.Add(new Problem
                {
                    message = $"La zona '{zone.GetDisplayName()}' non ha edifici (né prefab né kit modulare).",
                    type = MessageType.Warning, fixLabel = "Tavolozza", fix = () => Palette(CityStylePaletteWindow.Category.Buildings)
                });
        }
        if (buildingZones == 0)
            problems.Add(new Problem { message = "Nessuna zona con edifici.", type = MessageType.Error, fixLabel = "Aggiungi", fix = AddZone });

        if (rules.enabled)
        {
            if (rules.bands.Count == 0)
                problems.Add(new Problem
                {
                    message = "Le regole delle zone sono attive ma non ci sono fasce.", type = MessageType.Warning,
                    fixLabel = "Crea fasce", fix = CreateBandsFromZones
                });
            foreach (CityZoneBand band in rules.bands)
            {
                if (band == null) continue;
                if (band.zone == null)
                    problems.Add(new Problem
                    {
                        message = $"La fascia '{band.label}' non ha una zona.", type = MessageType.Warning, fixLabel = "Zone",
                        fix = () => Palette(CityStylePaletteWindow.Category.Zoning)
                    });
                else if (!style.Contains(band.zone))
                    problems.Add(MissingZone(band.zone, "fascia '" + band.label + "'"));
            }
        }
        if (rules.arterialZone != null && !style.Contains(rules.arterialZone)) problems.Add(MissingZone(rules.arterialZone, "zona delle arterie"));
        if (rules.parkZone != null)
        {
            if (!style.Contains(rules.parkZone)) problems.Add(MissingZone(rules.parkZone, "zona dei parchi"));
            if (!rules.parkZone.IsOpenSpace)
                problems.Add(new Problem
                {
                    message = $"La zona dei parchi '{rules.parkZone.GetDisplayName()}' ha edifici: gli isolati-parco verrebbero costruiti.",
                    type = MessageType.Warning, fixLabel = "Rendila parco",
                    fix = () =>
                    {
                        Undo.RecordObject(rules.parkZone, "Zona parco");
                        rules.parkZone.openSpaceTypeId = "park";
                        EditorUtility.SetDirty(rules.parkZone);
                    }
                });
        }

        foreach (RoadProfile role in new[] { style.roadRoles.highway, style.roadRoles.mainRoad, style.roadRoles.localStreet,
                     style.roadRoles.localAvenue, style.roadRoles.alley })
            if (role != null && !style.Contains(role))
                problems.Add(new Problem
                {
                    message = $"Il generatore usa la strada '{role.GetDisplayName()}' che non è nello stile.", type = MessageType.Warning,
                    fixLabel = "Aggiungi", fix = () => { Record("Aggiungi strada"); style.AddRoadProfile(role); }
                });
        return problems;
    }

    private Problem MissingZone(ZoneType zone, string where)
    {
        return new Problem
        {
            message = $"La {where} usa '{zone.GetDisplayName()}', che non è tra le zone dello stile.", type = MessageType.Warning,
            fixLabel = "Aggiungi", fix = () => { Record("Aggiungi zona"); style.AddZoneType(zone); }
        };
    }

    private void DrawProblems()
    {
        List<Problem> problems = CollectProblems();
        CityBuilderStudioWindow.Section(problems.Count == 0 ? "PROBLEMI: nessuno ✓" : $"PROBLEMI ({problems.Count})");
        foreach (Problem problem in problems)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.HelpBox(problem.message, problem.type);
            if (problem.fix != null && GUILayout.Button(problem.fixLabel, GUILayout.Width(120), GUILayout.Height(38)))
            {
                problem.fix();
                EditorUtility.SetDirty(style);
                AssetDatabase.SaveAssets();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
        }
    }

    private void AddRoad()
    {
        var road = ScriptableObject.CreateInstance<RoadProfile>();
        road.displayName = "Nuova strada";
        road.useCrossSection = true;
        road.lanesPerDirection = 1;
        road.sidewalkWidth = 3f;
        road.intersectionClearanceRadius = 6f;
        road.debugColor = Color.HSVToRGB(UnityEngine.Random.value, 0.55f, 0.9f);
        road.ApplyCrossSection();
        AssetDatabase.CreateAsset(road, CityStyleUtility.NewAssetPath(style, typeof(RoadProfile), road.displayName));
        CityBuilderMenu.ApplyBaseRoadMaterials(road);
        Record("Aggiungi strada");
        style.AddRoadProfile(road);
        if (style.DefaultRoadProfile == null) style.SetDefaultRoadProfile(road);
        EditorUtility.SetDirty(style);
        AssetDatabase.SaveAssets();
    }

    private RoadProfile FirstRoad()
    {
        foreach (RoadProfile road in style.RoadProfiles) if (road != null) return road;
        return null;
    }

    private static bool HasBuildings(ZoneType zone)
    {
        if (zone.HasModularKits) return true;
        if (zone.buildingPrefabEntries != null)
            foreach (var entry in zone.buildingPrefabEntries)
                if (entry != null && entry.prefab != null) return true;
        return false;
    }

    private void AddZone()
    {
        var zone = ScriptableObject.CreateInstance<ZoneType>();
        zone.displayName = "Nuova zona";
        zone.zoneColor = Color.HSVToRGB(UnityEngine.Random.value, 0.5f, 0.85f);
        zone.buildingHeight = 10f;
        AssetDatabase.CreateAsset(zone, CityStyleUtility.NewAssetPath(style, typeof(ZoneType), zone.displayName));
        Record("Aggiungi zona");
        style.AddZoneType(zone);
        EditorUtility.SetDirty(style);
        AssetDatabase.SaveAssets();
    }

    private void CreateBandsFromZones()
    {
        var zones = new List<ZoneType>();
        foreach (ZoneType zone in style.ZoneTypes)
            if (zone != null && !zone.IsOpenSpace) zones.Add(zone);
        if (zones.Count == 0) return;
        zones.Sort((a, b) => b.buildingHeight.CompareTo(a.buildingHeight));
        Record("Crea fasce");
        style.zoning.bands.Clear();
        for (int i = 0; i < zones.Count; i++)
            style.zoning.bands.Add(new CityZoneBand
            {
                label = zones[i].GetDisplayName(), maxRadiusPercent = 100f * (i + 1) / zones.Count, zone = zones[i]
            });
    }

    private OpenSpaceSet CreateExampleOpenSpaceSet()
    {
        OpenSpaceSet set = CityBuilderMenu.CreateExampleOpenSpace(out ZoneType park);
        if (style.zoning.parkZone == null)
        {
            ZoneType localPark = CityStyleUtility.CopyIntoStyle(style, park);
            Record("Zona parco");
            style.AddZoneType(localPark);
            style.zoning.parkZone = localPark;
        }
        return set;
    }

    private void CreateExampleOpenSpace()
    {
        Record("Parchi");
        style.openSpace = CityStyleUtility.CopyIntoStyle(style, CreateExampleOpenSpaceSet());
    }

    private void Record(string action)
    {
        Undo.RecordObject(style, action);
        EditorUtility.SetDirty(style);
    }
}
}
