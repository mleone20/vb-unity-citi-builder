using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Tools;
using BSCCityBuilder.Editor.Windows;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Kit
{
/// <summary>
/// Finestra New Kit: si parte da una scena già assemblata (la demo di un pacchetto), si clicca un oggetto e si
/// dice cos'è (un edificio di una zona, una strada, un materiale, un prop per le strade). Il risultato va nello
/// stile scelto e si ritrova nella tavolozza. La scena e i prefab del pacchetto non vengono modificati.
/// </summary>
public sealed partial class CityKitWindow : EditorWindow
{
    [Serializable]
    private sealed class Done
    {
        public string label;
        public Object asset;
        public Vector3 position;
    }

    [SerializeField] private CityStyle style;
    [SerializeField] private List<Done> done = new List<Done>();

    private string newStyleName = "Nuovo kit";
    private bool creatingStyle;
    private Vector2 scroll;

    // Selezione corrente
    private GameObject active;
    private GameObject[] selected = Array.Empty<GameObject>();
    private Bounds selectionBounds;
    private bool hasSelectionBounds;

    // Edificio
    private int zoneIndex;
    private string newZoneName = "Residenziale";
    private string buildingName = "";
    private Vector3 front = Vector3.back;

    // Strada
    private RoadTileMeasure roadMeasure;
    private string roadName = "";
    private RoadHierarchyLevel roadLevel = RoadHierarchyLevel.LocalStreet;

    // Materiale
    private int materialIndex;
    private int roadForMaterial;
    private CityKitActions.RoadMaterialRole materialRole = CityKitActions.RoadMaterialRole.Sidewalk;

    // Prop
    private int ruleIndex = -1;
    private StreetFurniturePlacement placement = StreetFurniturePlacement.AlongSidewalk;

    private static readonly string[] LevelLabels = { "Vicolo", "Strada locale", "Strada principale", "Autostrada" };
    private static readonly string[] RoleLabels = { "Carreggiata", "Marciapiede", "Cordolo", "Segnaletica" };
    private static readonly string[] PlacementLabels = { "Lungo il marciapiede", "Agli angoli degli isolati", "Agli incroci (linea di stop)" };

    [MenuItem("Tools/City Builder/New Kit", false, 2)]
    public static void Open()
    {
        var window = GetWindow<CityKitWindow>();
        window.titleContent = new GUIContent("New Kit", EditorGUIUtility.IconContent("d_Prefab Icon").image);
        window.minSize = new Vector2(360f, 420f);
        window.Show();
    }

    private void OnEnable()
    {
        SceneView.duringSceneGui += OnSceneGUI;
        Undo.undoRedoPerformed += Repaint;
        if (style == null)
        {
            List<CityStyle> styles = CityStyleUtility.FindAll();
            if (styles.Count > 0) style = styles[0];
        }
        OnSelectionChange();
    }

    private void OnDisable()
    {
        SceneView.duringSceneGui -= OnSceneGUI;
        Undo.undoRedoPerformed -= Repaint;
    }

    private void OnSelectionChange()
    {
        active = Selection.activeGameObject;
        if (active != null && !active.scene.IsValid()) active = null; // solo oggetti della scena
        var list = new List<GameObject>();
        foreach (GameObject go in Selection.gameObjects)
            if (go != null && go.scene.IsValid()) list.Add(go);
        selected = list.ToArray();

        hasSelectionBounds = false;
        foreach (GameObject go in selected)
        {
            if (!CityKitActions.TryGetBounds(go, out Bounds b)) continue;
            if (!hasSelectionBounds) { selectionBounds = b; hasSelectionBounds = true; }
            else selectionBounds.Encapsulate(b);
        }
        front = GuessFront();

        roadMeasure = default;
        MeshFilter filter = active != null ? active.GetComponent<MeshFilter>() : null;
        if (filter != null && filter.sharedMesh != null)
            roadMeasure = CityKitActions.MeasureRoadTile(filter.sharedMesh, active.transform.lossyScale);
        if (active != null)
        {
            roadName = active.name;
            materialIndex = 0;
        }
        ruleIndex = -1;
        ResetKitPiece();
        Repaint();
    }

    private Vector3 GuessFront()
    {
        if (!hasSelectionBounds || active == null) return Vector3.back;
        GameObject container = PrefabUtility.GetOutermostPrefabInstanceRoot(active);
        if (container == null || container == active) container = active.transform.parent != null ? active.transform.parent.gameObject : null;
        if (container == null || !CityKitActions.TryGetBounds(container, out Bounds outer)) return Vector3.back;
        return CityKitActions.GuessFront(selectionBounds, outer);
    }

    // ── GUI ──────────────────────────────────────────────────────────────────

    private void OnGUI()
    {
        DrawStyleBar();
        if (style == null)
        {
            EditorGUILayout.HelpBox("Scegli o crea lo stile in cui mettere il kit.", MessageType.Info);
            return;
        }

        scroll = EditorGUILayout.BeginScrollView(scroll);
        DrawSelection();
        if (active != null)
        {
            DrawBuilding();
            DrawKitPiece();
            DrawRoad();
            DrawMaterials();
            DrawStreetProp();
        }
        DrawDone();
        EditorGUILayout.EndScrollView();
    }

    private void DrawStyleBar()
    {
        EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
        List<CityStyle> styles = CityStyleUtility.FindAll();
        var names = new string[styles.Count];
        for (int i = 0; i < styles.Count; i++) names[i] = styles[i].name;
        GUILayout.Label("Stile", EditorStyles.miniLabel, GUILayout.Width(30));
        int index = style != null ? styles.IndexOf(style) : -1;
        int picked = EditorGUILayout.Popup(index, names, EditorStyles.toolbarPopup, GUILayout.Width(160));
        if (picked != index && picked >= 0) style = styles[picked];
        if (GUILayout.Button(new GUIContent("+ Nuovo", "Crea uno stile vuoto per questo kit"), EditorStyles.toolbarButton)) creatingStyle = !creatingStyle;
        using (new EditorGUI.DisabledScope(style == null))
        {
            if (GUILayout.Button(new GUIContent("Tavolozza", "Apre lo stile nella tavolozza"), EditorStyles.toolbarButton))
                CityStylePaletteWindow.Open(style);
        }
        GUILayout.FlexibleSpace();
        EditorGUILayout.EndHorizontal();

        if (!creatingStyle) return;
        EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
        newStyleName = EditorGUILayout.TextField("Nome", newStyleName);
        if (GUILayout.Button("Crea", GUILayout.Width(50)))
        {
            style = CityStyleUtility.CreateFromTemplate(CityStyleUtility.TemplateEmpty, newStyleName);
            creatingStyle = false;
            GUIUtility.ExitGUI();
        }
        EditorGUILayout.EndHorizontal();
    }

    private void DrawSelection()
    {
        EditorGUILayout.Space(4);
        if (active == null)
        {
            EditorGUILayout.HelpBox("Clicca un oggetto nella scena: un palazzo, una tessera di strada, una panchina, " +
                                    "il pavimento di un lotto. Qui compaiono le azioni possibili.", MessageType.None);
            return;
        }

        EditorGUILayout.LabelField(selected.Length > 1 ? $"{selected.Length} oggetti selezionati" : active.name, EditorStyles.boldLabel);
        if (hasSelectionBounds)
            EditorGUILayout.LabelField($"{selectionBounds.size.x:0.#} × {selectionBounds.size.z:0.#} m, alto {selectionBounds.size.y:0.#} m",
                EditorStyles.miniLabel);

        // Livelli: dall'oggetto cliccato su fino alla radice (pezzo › prefab › tessera).
        var chain = new List<Transform>();
        for (Transform t = active.transform; t != null; t = t.parent) chain.Add(t);
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label(new GUIContent("Livello", "Il clic colpisce spesso un pezzo annidato: scegli il livello giusto."),
            EditorStyles.miniLabel, GUILayout.Width(42));
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            Transform level = chain[i];
            bool prefabRoot = PrefabUtility.IsAnyPrefabInstanceRoot(level.gameObject);
            string label = (prefabRoot ? "◆ " : string.Empty) + level.name;
            bool current = level.gameObject == active;
            if (GUILayout.Toggle(current, new GUIContent(label, prefabRoot ? "Istanza di prefab" : "Oggetto"), EditorStyles.miniButton,
                    GUILayout.MaxWidth(150)) && !current)
            {
                Selection.activeGameObject = level.gameObject;
                EditorGUIUtility.PingObject(level.gameObject);
            }
            if (i > 0) GUILayout.Label("›", GUILayout.Width(8));
        }
        GUILayout.FlexibleSpace();
        EditorGUILayout.EndHorizontal();
    }

    // ── Edificio ─────────────────────────────────────────────────────────────

    private void DrawBuilding()
    {
        Card("È un edificio", () =>
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Pezzi: " + selected.Length, EditorStyles.miniLabel, GUILayout.Width(70));
            using (new EditorGUI.DisabledScope(active.transform.parent == null && selected.Length > 1))
            {
                if (GUILayout.Button(new GUIContent("Proponi palazzo",
                        "Seleziona i pezzi vicini che formano il palazzo (si toccano e hanno la stessa altezza). " +
                        "Correggi con Ctrl+clic nella scena."), EditorStyles.miniButton))
                {
                    Selection.objects = CityKitActions.ProposeBuilding(active).ToArray();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.EndHorizontal();

            string narrow = hasSelectionBounds ? CityKitActions.NarrowBuildingWarning(selectionBounds) : string.Empty;
            if (!string.IsNullOrEmpty(narrow))
            {
                EditorGUILayout.HelpBox(narrow + " Spesso succede quando si clicca un corpo più alto o più basso del resto.",
                    MessageType.Warning);
                if (GUILayout.Button(new GUIContent("Includi i pezzi attaccati di altezza diversa",
                        "Riprova 'Proponi palazzo' senza separare i corpi di altezza diversa"), EditorStyles.miniButton))
                {
                    Selection.objects = CityKitActions.ProposeBuilding(active, true).ToArray();
                    GUIUtility.ExitGUI();
                }
            }

            List<ZoneType> zones = BuildingZones();
            var names = new List<string>();
            foreach (ZoneType zone in zones) names.Add(zone.GetDisplayName());
            names.Add("+ Nuova zona…");
            zoneIndex = Mathf.Clamp(zoneIndex, 0, names.Count - 1);
            zoneIndex = EditorGUILayout.Popup("Zona", zoneIndex, names.ToArray());
            bool newZone = zoneIndex == zones.Count;
            if (newZone) newZoneName = EditorGUILayout.TextField("Nome zona", newZoneName);

            string defaultName = (newZone ? newZoneName : zones[zoneIndex].GetDisplayName()) + " " + (CountBuildings(newZone ? null : zones[zoneIndex]) + 1);
            buildingName = EditorGUILayout.TextField(new GUIContent("Nome", "Nome del prefab. Vuoto = " + defaultName), buildingName);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("Fronte su strada", "Lato con l'ingresso. Proposto: verso il bordo del lotto più vicino. " +
                                                                           "La freccia blu nella scena."));
            FrontButton("↑ N", Vector3.forward);
            FrontButton("→ E", Vector3.right);
            FrontButton("↓ S", Vector3.back);
            FrontButton("← O", Vector3.left);
            EditorGUILayout.EndHorizontal();

            using (new EditorGUI.DisabledScope(!hasSelectionBounds))
            {
                if (GUILayout.Button(new GUIContent("Crea edificio", "Copia i pezzi selezionati in un prefab nuovo nella cartella dello stile " +
                                                                    "e lo mette nella zona. La scena non cambia.")))
                {
                    ZoneType zone = newZone ? CityKitActions.CreateZone(style, newZoneName) : zones[zoneIndex];
                    string name = string.IsNullOrWhiteSpace(buildingName) ? defaultName : buildingName;
                    GameObject prefab = CityKitActions.CreateBuildingPrefab(style, selected, name, front);
                    CityKitActions.AddBuildingToZone(zone, prefab);
                    if (prefab != null)
                        Log($"Edificio '{prefab.name}' → {zone.GetDisplayName()}", prefab, selectionBounds.center + Vector3.up * selectionBounds.extents.y);
                    buildingName = "";
                    GUIUtility.ExitGUI();
                }
            }
        });
    }

    private List<ZoneType> BuildingZones()
    {
        var zones = new List<ZoneType>();
        foreach (ZoneType zone in style.ZoneTypes)
            if (zone != null && !zone.IsOpenSpace) zones.Add(zone);
        return zones;
    }

    private static int CountBuildings(ZoneType zone)
    {
        if (zone == null || zone.buildingPrefabEntries == null) return 0;
        int count = 0;
        foreach (ZonePrefabSpawnEntry entry in zone.buildingPrefabEntries)
            if (entry != null && entry.prefab != null) count++;
        return count;
    }

    private void FrontButton(string label, Vector3 direction)
    {
        bool on = Vector3.Dot(front, direction) > 0.9f;
        if (GUILayout.Toggle(on, label, EditorStyles.miniButton, GUILayout.Width(40)) && !on)
        {
            front = direction;
            SceneView.RepaintAll();
        }
    }

    // ── Strada ───────────────────────────────────────────────────────────────

    private void DrawRoad()
    {
        if (!roadMeasure.valid || roadMeasure.roadWidth < 2f) return;
        Card("È una strada", () =>
        {
            Sentence("Misure lette dalla tessera: " + roadMeasure + ".");
            roadName = EditorGUILayout.TextField("Nome", roadName);
            roadLevel = (RoadHierarchyLevel)EditorGUILayout.Popup("Livello", (int)roadLevel, LevelLabels);
            if (GUILayout.Button(new GUIContent("Crea tipo di strada", "Nuovo tipo di strada nello stile con queste misure e i materiali della tessera.")))
            {
                Material[] materials = active.GetComponent<Renderer>().sharedMaterials;
                Material Mat(int index) => index >= 0 && index < materials.Length ? materials[index] : null;
                RoadProfile profile = CityKitActions.CreateRoadProfile(style, roadName, roadLevel, roadMeasure,
                    Mat(roadMeasure.roadSubmesh), Mat(roadMeasure.sidewalkSubmesh));
                if (profile != null)
                    Log($"Strada '{profile.GetDisplayName()}' ({roadMeasure})", profile, active.transform.position);
                GUIUtility.ExitGUI();
            }
        });
    }

    // ── Materiali ────────────────────────────────────────────────────────────

    private void DrawMaterials()
    {
        Renderer renderer = active.GetComponent<Renderer>();
        if (renderer == null || renderer.sharedMaterials.Length == 0) return;
        Material[] materials = renderer.sharedMaterials;
        Card("È un materiale", () =>
        {
            var names = new string[materials.Length];
            for (int i = 0; i < materials.Length; i++) names[i] = materials[i] != null ? materials[i].name : "(vuoto)";
            materialIndex = Mathf.Clamp(materialIndex, 0, materials.Length - 1);
            EditorGUILayout.BeginHorizontal();
            materialIndex = EditorGUILayout.Popup("Materiale", materialIndex, names);
            Material material = materials[materialIndex];
            Texture preview = material != null ? AssetPreview.GetAssetPreview(material) : null;
            Rect thumb = GUILayoutUtility.GetRect(36, 36, GUILayout.Width(36));
            if (preview != null) GUI.DrawTexture(thumb, preview, ScaleMode.ScaleToFit);
            EditorGUILayout.EndHorizontal();

            var roads = new List<RoadProfile>();
            var roadNames = new List<string>();
            foreach (RoadProfile road in style.RoadProfiles)
                if (road != null) { roads.Add(road); roadNames.Add(road.GetDisplayName()); }
            if (roads.Count > 0)
            {
                EditorGUILayout.BeginHorizontal();
                roadForMaterial = Mathf.Clamp(roadForMaterial, 0, roads.Count - 1);
                roadForMaterial = EditorGUILayout.Popup(roadForMaterial, roadNames.ToArray());
                materialRole = (CityKitActions.RoadMaterialRole)EditorGUILayout.Popup((int)materialRole, RoleLabels, GUILayout.Width(100));
                if (GUILayout.Button("Assegna", GUILayout.Width(64)))
                {
                    CityKitActions.AssignRoadMaterial(roads[roadForMaterial], materialRole, material);
                    Log($"{RoleLabels[(int)materialRole]} di '{roadNames[roadForMaterial]}' = {names[materialIndex]}", material, active.transform.position);
                }
                EditorGUILayout.EndHorizontal();
            }

            MeshFilter filter = active.GetComponent<MeshFilter>();
            float tile = CityKitActions.MeasureTileSize(filter != null ? filter.sharedMesh : null, active.transform.lossyScale);
            if (GUILayout.Button(new GUIContent($"Suolo degli isolati (ripetizione {tile:0.##} m)",
                    "Usa questo materiale per il suolo che riempie gli isolati, con la ripetizione letta dalla mesh.")))
            {
                CityKitActions.SetBlockGround(style, material, tile);
                Log("Suolo degli isolati = " + names[materialIndex], material, active.transform.position);
            }
        });
    }

    // ── Prop per le strade ───────────────────────────────────────────────────

    private void DrawStreetProp()
    {
        GameObject prefab = CityKitActions.SourcePrefab(active);
        if (prefab == null) return;
        Card("È un prop per le strade", () =>
        {
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("Prefab", prefab, typeof(GameObject), false);
            var rules = new List<string> { "+ Nuova regola" };
            StreetFurnitureSet set = style.streetFurniture;
            if (set != null) foreach (StreetFurnitureRule rule in set.rules) rules.Add(rule.name);
            int shown = EditorGUILayout.Popup(new GUIContent("Regola", "Insieme agli altri prefab di una regola, o in una regola sua."),
                ruleIndex + 1, rules.ToArray());
            ruleIndex = shown - 1;
            if (ruleIndex < 0)
                placement = (StreetFurniturePlacement)EditorGUILayout.Popup("Dove", (int)placement, PlacementLabels);
            if (GUILayout.Button("Aggiungi all'arredo"))
            {
                StreetFurnitureRule rule = CityKitActions.AddStreetProp(style, prefab, ruleIndex, placement);
                if (rule != null) Log($"Arredo '{rule.name}' + {prefab.name}", prefab, active.transform.position);
                ruleIndex = -1;
            }
            Sentence("Passo, lato e orientamento si rifiniscono nella tavolozza, categoria Arredo.");
        });
    }

    // ── Fatti ────────────────────────────────────────────────────────────────

    private void DrawDone()
    {
        if (done.Count == 0) return;
        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField($"Fatto ({done.Count})", EditorStyles.boldLabel);
        int remove = -1;
        for (int i = done.Count - 1; i >= 0; i--)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(done[i].label, EditorStyles.miniLabel);
            if (done[i].asset != null && GUILayout.Button("•", EditorStyles.miniButton, GUILayout.Width(20)))
                EditorGUIUtility.PingObject(done[i].asset);
            if (GUILayout.Button(new GUIContent("×", "Toglie la riga (non annulla l'azione)"), EditorStyles.miniButton, GUILayout.Width(20))) remove = i;
            EditorGUILayout.EndHorizontal();
        }
        if (remove >= 0) done.RemoveAt(remove);
    }

    private void Log(string label, Object asset, Vector3 position)
    {
        done.Add(new Done { label = label, asset = asset, position = position });
        Debug.Log("[City Builder · New Kit] " + label, asset);
        SceneView.RepaintAll();
    }

    // ── Scena ────────────────────────────────────────────────────────────────

    private void OnSceneGUI(SceneView view)
    {
        if (hasSelectionBounds && selected.Length > 0)
        {
            Handles.color = new Color(1f, 0.75f, 0.2f, 0.9f);
            Handles.DrawWireCube(selectionBounds.center, selectionBounds.size);
            Vector3 start = new Vector3(selectionBounds.center.x + front.x * selectionBounds.extents.x, selectionBounds.min.y + 1f,
                selectionBounds.center.z + front.z * selectionBounds.extents.z);
            Handles.color = new Color(0.3f, 0.6f, 1f);
            float size = Mathf.Clamp(selectionBounds.size.magnitude * 0.15f, 2f, 12f);
            Handles.ArrowHandleCap(0, start, Quaternion.LookRotation(front), size, EventType.Repaint);
        }
        DrawOutwardInScene();
        foreach (Done entry in done)
            Handles.Label(entry.position, entry.label, LabelStyle);
    }

    // ── Utilità ──────────────────────────────────────────────────────────────

    private static void Card(string title, Action draw)
    {
        EditorGUILayout.Space(6);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        draw();
        EditorGUILayout.EndVertical();
    }

    private static void Sentence(string text) => EditorGUILayout.LabelField(text, EditorStyles.wordWrappedMiniLabel);

    private static GUIStyle labelStyle;
    private static GUIStyle LabelStyle => labelStyle ??= new GUIStyle(EditorStyles.miniBoldLabel)
    {
        normal = { textColor = Color.white, background = Texture2D.grayTexture }, padding = new RectOffset(4, 4, 2, 2)
    };
}
}
