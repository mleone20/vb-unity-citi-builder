using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Config;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Plugins;
using BSCCityBuilder.Editor.Roads;
using BSCCityBuilder.Editor.Tools;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Finestra unica del City Builder. Città: scegli lo stile, disegna o genera le strade, costruisci.
/// Stile: tipi di strada, zone, regole e dettagli. Avanzate: strumenti di dettaglio e manutenzione.
/// </summary>
public sealed partial class CityBuilderStudioWindow : EditorWindow
{
    private enum Tab { City, Style, Advanced }

    private static readonly string[] TabLabels = { "Città", "Stile", "Avanzate" };
    private const string PrefsPrefix = "BSCCityBuilder.Studio.";

    [SerializeField] private Tab tab = Tab.City;
    [SerializeField] private Vector2 scroll;
    [SerializeField] private string newCityName = "Nuova città";
    [SerializeField] private int newCityStyleIndex;
    [SerializeField] private string lastReport = string.Empty;
    [SerializeField] private bool generateFoldout;
    [SerializeField] private bool generateParamsFoldout;
    [SerializeField] private bool paintFoldout;
    [SerializeField] private bool buildAfterGenerate = true;
    [SerializeField] private bool checklistFoldout = true;

    private CityManager manager;
    private readonly CityStylePanel stylePanel = new CityStylePanel();

    // Checklist: ricalcolata al massimo ogni mezzo secondo, sempre nell'evento Layout.
    private List<CityChecklistLine> checklist;
    private CityManager checklistManager;
    private double checklistAt = -1;
    private static GUIStyle checkIcon;

    // Aggiornamento automatico delle strade mentre si disegna.
    private int lastNetworkHash;
    private double networkChangedAt = -1;

    private static GUIStyle bigButton;
    private static GUIStyle sectionTitle;
    private static GUIStyle roadButton;

    [MenuItem("Tools/City Builder/City Builder", false, 0)]
    public static void Open()
    {
        var window = GetWindow<CityBuilderStudioWindow>();
        window.titleContent = new GUIContent("City Builder");
        window.minSize = new Vector2(360f, 420f);
        window.Show();
    }

    public static void OpenStyle(CityStyle style)
    {
        Open();
        var window = GetWindow<CityBuilderStudioWindow>();
        window.tab = Tab.Style;
        window.stylePanel.Select(style);
    }

    private CityBuildStage Stages
    {
        get
        {
            int stages = EditorPrefs.GetInt(PrefsPrefix + "Stages", (int)CityBuildStage.All);
            // Fasi aggiunte dopo che l'utente ha salvato la sua scelta: accese, come tutte le fasi nuove.
            if (!EditorPrefs.GetBool(PrefsPrefix + "StagesOuterGround", false))
            {
                stages |= (int)CityBuildStage.OuterGround;
                EditorPrefs.SetInt(PrefsPrefix + "Stages", stages);
                EditorPrefs.SetBool(PrefsPrefix + "StagesOuterGround", true);
            }
            if (!EditorPrefs.GetBool(PrefsPrefix + "StagesTerrain", false))
            {
                stages |= (int)CityBuildStage.Terrain;
                EditorPrefs.SetInt(PrefsPrefix + "Stages", stages);
                EditorPrefs.SetBool(PrefsPrefix + "StagesTerrain", true);
            }
            if (!EditorPrefs.GetBool(PrefsPrefix + "StagesStreaming", false))
            {
                // Non cambia niente finché lo streaming è spento nella config.
                stages |= (int)CityBuildStage.Streaming;
                EditorPrefs.SetInt(PrefsPrefix + "Stages", stages);
                EditorPrefs.SetBool(PrefsPrefix + "StagesStreaming", true);
            }
            return (CityBuildStage)stages;
        }
        set => EditorPrefs.SetInt(PrefsPrefix + "Stages", (int)value);
    }

    private static bool AutoRoads
    {
        get => EditorPrefs.GetBool(PrefsPrefix + "AutoRoads", false);
        set => EditorPrefs.SetBool(PrefsPrefix + "AutoRoads", value);
    }

    private void OnEnable()
    {
        EditorApplication.delayCall += () => CityStyleUtility.MigrateLegacyFolders();
        FindManager();
        EditorApplication.update += Tick;
        EditorApplication.hierarchyChanged += OnHierarchyChanged;
    }

    private void OnDisable()
    {
        HookParksOverlay(false);
        EditorApplication.update -= Tick;
        EditorApplication.hierarchyChanged -= OnHierarchyChanged;
    }

    private void OnHierarchyChanged()
    {
        if (manager == null) FindManager();
        Repaint();
    }

    private void FindManager()
    {
        SetManager(manager != null ? manager : CityManagerSceneUtility.Find());
    }

    private void SetManager(CityManager value)
    {
        manager = value;
        CitySceneHandle.SetActiveManager(manager);
        CityStyle style = manager != null ? manager.GetStyle() : null;
        if (style != null) stylePanel.Select(style);
        if (CitySceneHandle.ActiveDrawingProfile != null && style != null && !style.Contains(CitySceneHandle.ActiveDrawingProfile))
            CitySceneHandle.ActiveDrawingProfile = null;
        lastNetworkHash = NetworkHash();
    }

    // ── GUI ──────────────────────────────────────────────────────────────────

    private void OnGUI()
    {
        InitStyles();
        EditorGUILayout.Space(4);
        tab = (Tab)GUILayout.Toolbar((int)tab, TabLabels, GUILayout.Height(26));
        EditorGUILayout.Space(4);

        scroll = EditorGUILayout.BeginScrollView(scroll);
        switch (tab)
        {
            case Tab.City: DrawCityTab(); break;
            case Tab.Style:
                stylePanel.Draw(manager, this);
                break;
            case Tab.Advanced: DrawAdvancedTab(); break;
        }
        EditorGUILayout.Space(10);
        EditorGUILayout.EndScrollView();
    }

    private static void InitStyles()
    {
        if (bigButton != null) return;
        bigButton = new GUIStyle(GUI.skin.button) { fontSize = 13, fontStyle = FontStyle.Bold, fixedHeight = 34f };
        sectionTitle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 12 };
        roadButton = new GUIStyle(GUI.skin.button) { alignment = TextAnchor.MiddleLeft, fixedHeight = 26f, richText = true };
    }

    internal static void Section(string title)
    {
        InitStyles();
        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField(title, sectionTitle);
        Rect line = GUILayoutUtility.GetRect(0f, 1f, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(line, new Color(0.5f, 0.5f, 0.5f, 0.35f));
        EditorGUILayout.Space(3);
    }

    // ── Scheda Città ─────────────────────────────────────────────────────────

    private void DrawCityTab()
    {
        CityManager[] all = CityManagerSceneUtility.FindAll();
        if (manager == null && all.Length > 0) SetManager(all[0]);

        if (manager == null)
        {
            EditorGUILayout.HelpBox("Nessuna città nella scena. Scegli un nome e uno stile e crea la città: " +
                                    "poi disegna le strade o generale, e premi Costruisci.", MessageType.Info);
            DrawNewCity();
            return;
        }

        DrawCityHeader(all);
        CityData data = manager.GetCityData();
        if (data == null)
        {
            EditorGUILayout.HelpBox("Questa città non ha dati (CityData).", MessageType.Warning);
            if (GUILayout.Button("Crea i dati della città"))
            {
                string folder = CityStyleUtility.UniqueFolder(CityStyleUtility.DataRoot, manager.name);
                CityManagerSceneUtility.CreateAndAssignData(manager, manager.name, folder + "/" + System.IO.Path.GetFileName(folder) + ".asset");
            }
            return;
        }

        DrawChecklist();
        DrawStyleRow(data);
        DrawDraw(data);
        DrawGenerate(data);
        DrawBuild(data);
        DrawParks(data);
    }

    private void DrawCityHeader(CityManager[] all)
    {
        EditorGUILayout.BeginHorizontal();
        if (all.Length > 1)
        {
            int index = Mathf.Max(0, Array.IndexOf(all, manager));
            var names = new string[all.Length];
            for (int i = 0; i < all.Length; i++) names[i] = all[i].name;
            int picked = EditorGUILayout.Popup("Città", index, names);
            if (picked != index) SetManager(all[picked]);
        }
        else
        {
            EditorGUILayout.LabelField("Città", manager.name, EditorStyles.boldLabel);
        }
        if (GUILayout.Button(new GUIContent("Seleziona", "Seleziona l'oggetto della città nella scena"), GUILayout.Width(72)))
            Selection.activeGameObject = manager.gameObject;
        if (GUILayout.Button(new GUIContent("+ Nuova", "Crea un'altra città"), GUILayout.Width(64)))
            manager = null;
        EditorGUILayout.EndHorizontal();
    }

    private void DrawNewCity()
    {
        Section("NUOVA CITTÀ");
        newCityName = EditorGUILayout.TextField("Nome", newCityName);
        List<CityStyle> styles = CityStyleUtility.FindAll();
        var options = new List<string>();
        foreach (CityStyle style in styles) options.Add(style.name);
        foreach (string template in CityStyleUtility.Templates) options.Add("Nuovo stile: " + template);
        newCityStyleIndex = Mathf.Clamp(newCityStyleIndex, 0, options.Count - 1);
        newCityStyleIndex = EditorGUILayout.Popup(new GUIContent("Stile", "Lo stile decide strade, zone, edifici e dettagli. Si può cambiare dopo."),
            newCityStyleIndex, options.ToArray());

        EditorGUILayout.Space(4);
        if (GUILayout.Button("Crea città", bigButton))
        {
            CityStyle style = newCityStyleIndex < styles.Count
                ? styles[newCityStyleIndex]
                : CityStyleUtility.CreateFromTemplate(CityStyleUtility.Templates[newCityStyleIndex - styles.Count], newCityName);
            SetManager(CityStyleUtility.CreateCity(newCityName, style));
            CitySceneHandle.IsEnabled = true;
            manager.SetMode(CityManager.BuildMode.AddNodes);
            GUIUtility.ExitGUI();
        }
    }

    private void DrawStyleRow(CityData data)
    {
        Section("STILE");
        CityPalette palette = data.GetPalette();
        CityStyle style = palette as CityStyle;
        if (style == null)
        {
            EditorGUILayout.HelpBox(palette != null
                ? "Questa città usa una palette del vecchio formato. Convertila in uno stile per gestire tutto da qui " +
                  "(strade e zone restano quelle di adesso)."
                : "Questa città non ha uno stile: scegline uno.", MessageType.Warning);
            if (palette != null && GUILayout.Button("Converti in stile"))
            {
                CityStyle converted = CityStyleMigration.Convert(manager);
                if (converted != null) stylePanel.Select(converted);
                GUIUtility.ExitGUI();
            }
        }

        List<CityStyle> styles = CityStyleUtility.FindAll();
        int index = style != null ? styles.IndexOf(style) : -1;
        var names = new string[styles.Count];
        for (int i = 0; i < styles.Count; i++) names[i] = styles[i].name;

        EditorGUILayout.BeginHorizontal();
        int picked = EditorGUILayout.Popup(new GUIContent("Stile in uso", "Cambiare stile non tocca le strade disegnate: ricostruisci per vedere il risultato."),
            index, names);
        if (picked != index && picked >= 0)
        {
            CityStyleUtility.AssignStyle(manager, styles[picked]);
            stylePanel.Select(styles[picked]);
        }
        using (new EditorGUI.DisabledScope(style == null))
        {
            if (GUILayout.Button(new GUIContent("Modifica", "Apre la scheda Stile"), GUILayout.Width(66)))
            {
                tab = Tab.Style;
                stylePanel.Select(style);
            }
            if (GUILayout.Button(new GUIContent("Cartella", "Mostra la cartella dello stile nella finestra Project"), GUILayout.Width(62)))
                CityStylePanel.PingFolder(style);
        }
        EditorGUILayout.EndHorizontal();
        if (style != null && !string.IsNullOrWhiteSpace(style.description))
            EditorGUILayout.LabelField(style.description, EditorStyles.wordWrappedMiniLabel);
    }

    // ── Stato della città ────────────────────────────────────────────────────

    private void DrawChecklist()
    {
        EditorGUILayout.Space(6);
        checklistFoldout = EditorGUILayout.BeginFoldoutHeaderGroup(checklistFoldout, "STATO DELLA CITTÀ");
        if (checklistFoldout)
        {
            if (Event.current.type == EventType.Layout &&
                (checklist == null || checklistManager != manager || EditorApplication.timeSinceStartup - checklistAt > 0.5))
            {
                checklist = CityChecklist.Build(manager);
                checklistManager = manager;
                checklistAt = EditorApplication.timeSinceStartup;
            }
            if (checklist != null)
                foreach (CityChecklistLine line in checklist) DrawChecklistLine(line);
        }
        EditorGUILayout.EndFoldoutHeaderGroup();
    }

    private void DrawChecklistLine(CityChecklistLine line)
    {
        checkIcon ??= new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter };
        string symbol;
        Color color;
        switch (line.state)
        {
            case CityChecklistState.Done: symbol = "✓"; color = new Color(0.35f, 0.75f, 0.4f); break;
            case CityChecklistState.Warning: symbol = "!"; color = new Color(0.95f, 0.7f, 0.2f); break;
            case CityChecklistState.Missing: symbol = "✗"; color = new Color(0.9f, 0.35f, 0.3f); break;
            default: symbol = "○"; color = new Color(0.6f, 0.6f, 0.6f); break;
        }
        EditorGUILayout.BeginHorizontal();
        Color previous = GUI.contentColor;
        GUI.contentColor = color;
        GUILayout.Label(symbol, checkIcon, GUILayout.Width(16));
        GUI.contentColor = previous;
        GUILayout.Label(line.label, EditorStyles.miniBoldLabel, GUILayout.Width(62));
        GUILayout.Label(line.text, EditorStyles.wordWrappedMiniLabel);
        if (!string.IsNullOrEmpty(line.button))
        {
            if (GUILayout.Button(line.button, EditorStyles.miniButton, GUILayout.Width(72)))
            {
                RunChecklistAction(line.target);
                checklist = null;
                GUIUtility.ExitGUI();
            }
        }
        else
        {
            GUILayout.Space(76);
        }
        EditorGUILayout.EndHorizontal();
    }

    private void RunChecklistAction(CityChecklistTarget target)
    {
        CityStyle style = manager.GetStyle();
        switch (target)
        {
            case CityChecklistTarget.Style:
                tab = Tab.Style;
                if (style != null) stylePanel.Select(style);
                break;
            case CityChecklistTarget.Draw:
                CitySceneHandle.IsEnabled = true;
                manager.SetMode(CityManager.BuildMode.AddNodes);
                SceneView.RepaintAll();
                break;
            case CityChecklistTarget.PaletteZoning: CityStylePaletteWindow.Open(style, CityStylePaletteWindow.Category.Zoning); break;
            case CityChecklistTarget.PaletteBuildings: CityStylePaletteWindow.Open(style, CityStylePaletteWindow.Category.Buildings); break;
            case CityChecklistTarget.PaletteParks: CityStylePaletteWindow.Open(style, CityStylePaletteWindow.Category.Parks); break;
            case CityChecklistTarget.PaletteFurniture: CityStylePaletteWindow.Open(style, CityStylePaletteWindow.Category.Furniture); break;
            case CityChecklistTarget.PaletteTraffic: CityStylePaletteWindow.Open(style, CityStylePaletteWindow.Category.Traffic); break;
            case CityChecklistTarget.PaletteRoads: CityStylePaletteWindow.Open(style, CityStylePaletteWindow.Category.Roads); break;
            case CityChecklistTarget.Build:
                lastReport = CityBuildRunner.Run(manager, Stages).ToMultilineString();
                lastNetworkHash = NetworkHash();
                break;
            case CityChecklistTarget.Verify:
                CityVerifyWindow.Open(manager);
                break;
        }
    }

    // ── Disegna ──────────────────────────────────────────────────────────────

    private void DrawDraw(CityData data)
    {
        Section("DISEGNA LE STRADE");
        CityManager.BuildMode mode = manager.GetCurrentMode();
        bool drawing = CitySceneHandle.IsEnabled;

        EditorGUILayout.BeginHorizontal();
        DrawModeButton("Seleziona", "Clic su un punto o una strada per modificarli; trascina per spostare. Canc elimina.",
            CityManager.BuildMode.Idle, mode, drawing);
        DrawModeButton("Disegna", "Clic nella Scene View per aggiungere punti; tieni Shift per tracciare una strada continua.",
            CityManager.BuildMode.AddNodes, mode, drawing);
        DrawModeButton("Collega", "Clic su due punti esistenti per unirli con una strada.",
            CityManager.BuildMode.ConnectNodes, mode, drawing);
        GUI.backgroundColor = Color.white;
        if (drawing && GUILayout.Button(new GUIContent("Stop", "Smetti di disegnare: la Scene View torna normale."), GUILayout.Width(46), GUILayout.Height(28)))
        {
            CitySceneHandle.IsEnabled = false;
            manager.SetMode(CityManager.BuildMode.Idle);
            SceneView.RepaintAll();
        }
        EditorGUILayout.EndHorizontal();

        CityStyle style = manager.GetStyle();
        IReadOnlyList<RoadProfile> roads = style != null ? (IReadOnlyList<RoadProfile>)style.RoadProfiles : RoadProfileEditorUtility.LoadRoadProfiles(data);
        if (roads.Count == 0)
        {
            EditorGUILayout.HelpBox("Lo stile non ha tipi di strada: aggiungine uno nella scheda Stile.", MessageType.Warning);
        }
        else
        {
            EditorGUILayout.LabelField("Tipo di strada", EditorStyles.miniBoldLabel);
            RoadProfile active = CitySceneHandle.ActiveDrawingProfile != null ? CitySceneHandle.ActiveDrawingProfile : data.GetDefaultRoadProfile();
            foreach (RoadProfile road in roads)
            {
                if (road == null) continue;
                bool selected = road == active;
                Rect rect = GUILayoutUtility.GetRect(GUIContent.none, roadButton, GUILayout.ExpandWidth(true));
                GUI.backgroundColor = selected ? new Color(0.55f, 0.8f, 1f) : Color.white;
                string label = "      " + (selected ? "<b>" + road.GetDisplayName() + "</b>" : road.GetDisplayName()) +
                               "   <size=10>" + RoadSummary(road) + "</size>";
                if (GUI.Button(rect, label, roadButton))
                {
                    CitySceneHandle.ActiveDrawingProfile = road;
                    if (!CitySceneHandle.IsEnabled || manager.GetCurrentMode() == CityManager.BuildMode.Idle)
                    {
                        CitySceneHandle.IsEnabled = true;
                        manager.SetMode(CityManager.BuildMode.AddNodes);
                    }
                    ApplyToSelectedSegment(road);
                    SceneView.RepaintAll();
                }
                GUI.backgroundColor = Color.white;
                EditorGUI.DrawRect(new Rect(rect.x + 6f, rect.y + 7f, 12f, 12f), road.debugColor);
            }
            EditorGUILayout.LabelField("Con una strada selezionata, cliccare un tipo la converte.", EditorStyles.wordWrappedMiniLabel);
        }

        EditorGUILayout.BeginHorizontal();
        CitySceneHandle.SnapToGridEnabled = EditorGUILayout.ToggleLeft("Griglia", CitySceneHandle.SnapToGridEnabled, GUILayout.Width(70));
        using (new EditorGUI.DisabledScope(!CitySceneHandle.SnapToGridEnabled))
            CitySceneHandle.GridSize = Mathf.Max(0.5f, EditorGUILayout.FloatField(CitySceneHandle.GridSize, GUILayout.Width(50)));
        GUILayout.FlexibleSpace();
        AutoRoads = EditorGUILayout.ToggleLeft(new GUIContent("Aggiorna strade mentre disegno",
            "Rigenera le mesh stradali un secondo dopo ogni modifica alla rete."), AutoRoads, GUILayout.Width(205));
        EditorGUILayout.EndHorizontal();

        Section("ISOLATI E ZONE");
        EditorGUILayout.LabelField(
            "Non si disegnano: ogni anello chiuso di strade diventa un isolato, e la sua zona la scelgono le regole dello stile " +
            "(fasce dal centro, arterie, parchi). Lo fanno le fasi 'Isolati' e 'Zone' di Costruisci città.",
            EditorStyles.wordWrappedMiniLabel);
        using (new EditorGUI.DisabledScope(data.segments.Count == 0))
        {
            if (GUILayout.Button(new GUIContent(data.blocks.Count == 0 ? "Trova isolati e assegna zone" : "Ritrova isolati e riassegna zone",
                    "Esegue solo Incroci, Isolati e Zone: utile per vedere e ritoccare le zone prima di costruire.")))
            {
                lastReport = CityBuildRunner.Run(manager,
                    CityBuildStage.RepairJunctions | CityBuildStage.Blocks | CityBuildStage.Zoning).ToMultilineString();
                GUIUtility.ExitGUI();
            }
        }

        paintFoldout = EditorGUILayout.Foldout(paintFoldout, "Ritocca le zone a mano", true);
        if (paintFoldout && data.blocks.Count == 0)
        {
            EditorGUILayout.HelpBox("Non ci sono ancora isolati: disegna strade che formino anelli chiusi e premi " +
                                    "'Trova isolati e assegna zone' (o Costruisci città).", MessageType.Info);
        }
        else if (paintFoldout)
        {
            EditorGUILayout.HelpBox("Scegli una zona e clicca gli isolati nella Scene View. Per non farle sovrascrivere alla " +
                                    "prossima costruzione, togli la fase 'Zone' da Costruisci.", MessageType.None);
            if (GUILayout.Button(mode == CityManager.BuildMode.AssignZoning && drawing ? "Dipingo… (clic per smettere)" : "Inizia a dipingere"))
            {
                bool painting = mode == CityManager.BuildMode.AssignZoning && drawing;
                CitySceneHandle.IsEnabled = !painting;
                manager.SetMode(painting ? CityManager.BuildMode.Idle : CityManager.BuildMode.AssignZoning);
                SceneView.RepaintAll();
            }
            CityZoningEditor.DrawZoningEditorUI(manager);
        }

        EditorGUILayout.LabelField($"{data.nodes.Count} punti, {data.segments.Count} strade, {data.blocks.Count} isolati, {data.lots.Count} lotti",
            EditorStyles.miniLabel);
    }

    private void DrawModeButton(string label, string tooltip, CityManager.BuildMode mode, CityManager.BuildMode current, bool drawing)
    {
        bool active = drawing && current == mode;
        GUI.backgroundColor = active ? new Color(0.55f, 0.8f, 1f) : Color.white;
        if (GUILayout.Button(new GUIContent(label, tooltip), GUILayout.Height(28)))
        {
            CitySceneHandle.IsEnabled = true;
            manager.SetMode(mode);
            SceneView.RepaintAll();
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Focus();
        }
    }

    private void ApplyToSelectedSegment(RoadProfile road)
    {
        int segmentId = manager.GetSelectedSegmentID();
        CityData data = manager.GetCityData();
        if (segmentId < 0 || data == null || data.GetSegment(segmentId) == null) return;
        Undo.RecordObject(data, "Cambia tipo di strada");
        manager.SetSegmentRoadProfile(segmentId, road);
        EditorUtility.SetDirty(data);
    }

    internal static string RoadSummary(RoadProfile road)
    {
        string lanes = road.oneWay ? $"{road.lanesPerDirection} corsie senso unico" : $"{road.lanesPerDirection}+{road.lanesPerDirection} corsie";
        string text = $"{road.roadWidth:0.#} m · {lanes}";
        if (road.parkingLaneWidth > 0f) text += " · sosta";
        if (road.bikeLaneWidth > 0f) text += " · bici";
        if (road.sidewalkWidth > 0f) text += $" · marciapiede {road.sidewalkWidth:0.#} m";
        return text;
    }

    // ── Genera ───────────────────────────────────────────────────────────────

    private void DrawGenerate(CityData data)
    {
        EditorGUILayout.Space(6);
        generateFoldout = EditorGUILayout.BeginFoldoutHeaderGroup(generateFoldout, "GENERA CON UN PLUGIN PROCEDURALE");
        if (generateFoldout)
        {
            CityPluginSettings settings = CityPluginSettingsEditorUtility.GetOrCreateSettings();
            IReadOnlyList<CityPluginDescriptor> plugins = CityPluginRegistry.GetPlugins(CityPluginCategory.Process);
            if (plugins.Count == 0)
            {
                EditorGUILayout.HelpBox("Nessun generatore disponibile.", MessageType.Warning);
            }
            else
            {
                string activeId = settings.GetActivePluginId(CityPluginCategory.Process);
                int index = 0;
                var labels = new string[plugins.Count];
                for (int i = 0; i < plugins.Count; i++)
                {
                    labels[i] = plugins[i].displayName;
                    if (string.Equals(plugins[i].id, activeId, StringComparison.OrdinalIgnoreCase)) index = i;
                }
                int picked = EditorGUILayout.Popup("Generatore", index, labels);
                if (picked != index)
                {
                    settings.SetActivePluginId(CityPluginCategory.Process, plugins[picked].id);
                    EditorUtility.SetDirty(settings);
                    AssetDatabase.SaveAssets();
                }
                if (!string.IsNullOrWhiteSpace(plugins[picked].description))
                    EditorGUILayout.LabelField(plugins[picked].description, EditorStyles.wordWrappedMiniLabel);

                var process = CityPluginRegistry.Create<ICityProcessPlugin>(CityPluginCategory.Process, plugins[picked].id);
                DrawGeneratorConfig(process as ICityProcessPluginEditorUI);

                EditorGUILayout.HelpBox("Tipi di strada e regole delle zone vengono dallo stile; il generatore decide la forma della rete.",
                    MessageType.None);
                buildAfterGenerate = EditorGUILayout.ToggleLeft("Poi costruisci tutto (strade, edifici, parchi, arredo, traffico)", buildAfterGenerate);
                if (GUILayout.Button("Genera", bigButton))
                {
                    if (data.segments.Count == 0 || EditorUtility.DisplayDialog("Genera",
                            "La generazione sostituisce la rete stradale attuale della città. La rete si può annullare con Ctrl+Z; " +
                            "strade, edifici e arredo costruiti invece si rigenerano.", "Genera", "Annulla"))
                    {
                        CityGenerationReport generation = CityGenerationPipelineHost.GenerateAll(manager, manager.GetCityConfig());
                        string text = $"Generazione: {generation.nodesCreated} punti, {generation.segmentsCreated} strade, " +
                                      $"{generation.blocksDetected} isolati, {generation.lotsGenerated} lotti";
                        if (buildAfterGenerate)
                            text += "\n" + CityBuildRunner.Run(manager, CityBuildStage.AfterGeneration & Stages).ToMultilineString();
                        lastReport = text;
                        SceneView.RepaintAll();
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }
        EditorGUILayout.EndFoldoutHeaderGroup();
    }

    private void DrawGeneratorConfig(ICityProcessPluginEditorUI ui)
    {
        if (ui == null) return;
        CityConfig config = manager.GetCityConfig();
        EditorGUILayout.BeginHorizontal();
        EditorGUI.BeginChangeCheck();
        string label = string.IsNullOrWhiteSpace(ui.ConfigurationLabel) ? "Parametri" : ui.ConfigurationLabel;
        config = (CityConfig)EditorGUILayout.ObjectField(label, config, ui.ConfigurationType, false);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(manager, "Parametri generatore");
            manager.SetCityConfig(config);
            EditorUtility.SetDirty(manager);
        }
        if (config == null && GUILayout.Button("Crea", GUILayout.Width(50)))
        {
            config = ui.CreateDefaultConfigurationAsset();
            Undo.RecordObject(manager, "Parametri generatore");
            manager.SetCityConfig(config);
            EditorUtility.SetDirty(manager);
        }
        EditorGUILayout.EndHorizontal();
        if (config == null || !ui.ConfigurationType.IsInstanceOfType(config)) return;

        generateParamsFoldout = EditorGUILayout.Foldout(generateParamsFoldout, "Parametri del generatore", true);
        if (generateParamsFoldout)
        {
            EditorGUI.indentLevel++;
            ui.DrawConfigurationGUI(config);
            EditorGUI.indentLevel--;
        }
    }

    // ── Costruisci ───────────────────────────────────────────────────────────

    private void DrawBuild(CityData data)
    {
        Section("COSTRUISCI");
        CityBuildStage stages = Stages;
        const int perRow = 5;
        for (int row = 0; row * perRow < CityBuildRunner.Order.Length; row++)
        {
            EditorGUILayout.BeginHorizontal();
            for (int i = row * perRow; i < Mathf.Min(CityBuildRunner.Order.Length, (row + 1) * perRow); i++)
            {
                CityBuildStage stage = CityBuildRunner.Order[i];
                bool on = (stages & stage) != 0;
                bool now = GUILayout.Toggle(on, new GUIContent(CityBuildRunner.Label(stage), CityBuildRunner.Tooltip(stage)),
                    EditorStyles.miniButton, GUILayout.Height(20));
                if (now != on) stages = now ? stages | stage : stages & ~stage;
            }
            EditorGUILayout.EndHorizontal();
        }
        Stages = stages;

        EditorGUILayout.Space(4);
        GUI.backgroundColor = new Color(0.55f, 0.9f, 0.6f);
        using (new EditorGUI.DisabledScope(stages == CityBuildStage.None || data.segments.Count == 0))
        {
            if (GUILayout.Button("Costruisci città", bigButton))
            {
                lastReport = CityBuildRunner.Run(manager, stages).ToMultilineString();
                lastNetworkHash = NetworkHash();
                GUIUtility.ExitGUI();
            }
        }
        GUI.backgroundColor = Color.white;
        if (data.segments.Count == 0)
            EditorGUILayout.LabelField("Disegna o genera qualche strada per poter costruire.", EditorStyles.centeredGreyMiniLabel);

        if (!string.IsNullOrEmpty(lastReport))
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.HelpBox(lastReport, MessageType.None);
        }

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Verifica città", "Controlla la città costruita: strade aperte, isolati vuoti, prefab che danno " +
                                                              "avvisi, buchi senza collider, oggetti in mezzo alla strada."),
                EditorStyles.miniButton, GUILayout.Width(110)))
        {
            CityVerifyWindow.Open(manager);
        }
        GUILayout.FlexibleSpace();
        if (GUILayout.Button(new GUIContent("Cancella il costruito", "Rimuove mesh stradali, suolo degli isolati, suolo esterno, edifici, parchi, arredo e traffico. Strade e isolati restano."),
                EditorStyles.miniButton, GUILayout.Width(140)))
        {
            ClearBuilt();
        }
        EditorGUILayout.EndHorizontal();
    }

    private void ClearBuilt()
    {
        if (!EditorUtility.DisplayDialog("Cancella il costruito",
                "Rimuovo mesh stradali, suolo degli isolati, suolo esterno, edifici, parchi, arredo e traffico generati? Strade, isolati e lotti restano.", "Cancella", "Annulla"))
            return;
        CityRoadMeshGenerationHost.Clear(manager);
        CityBuildingSpawner.ClearSpawnedBuildings();
        OpenSpaceHost.Clear(manager);
        StreetFurnitureHost.Clear(manager);
        TrafficHost.Clear(manager);
        OuterGroundBuilder.Clear(manager);
        lastReport = "Output generato rimosso.";
        SceneView.RepaintAll();
    }

    // ── Avanzate ─────────────────────────────────────────────────────────────

    private void DrawAdvancedTab()
    {
        Section("STRUMENTI DI DETTAGLIO");
        EditorGUILayout.LabelField("Isolati creati a mano, layout per isolato, sezione di una singola strada, terreno, " +
                                   "plugin e passi singoli della pipeline sono nella finestra completa.", EditorStyles.wordWrappedMiniLabel);
        if (GUILayout.Button("Apri strumenti avanzati")) CityBuilderWindow.ShowWindow();
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Ispettore strade") && manager != null) CityRoadElementInspectorWindow.ShowForManager(manager);
        if (GUILayout.Button("Asset")) CityBuilderAssetsWindow.ShowWindow();
        if (GUILayout.Button("Plugin")) CityPluginBrowserWindow.ShowWindow();
        if (GUILayout.Button("Esempi")) CityBuilderSetupWindow.ShowWindow();
        EditorGUILayout.EndHorizontal();

        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null) return;

        Section("MANUTENZIONE DELLA RETE");
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Salda punti vicini", "Unisce i punti a meno di 1 m.")))
            Report("Salda punti", () => manager.WeldCloseNodes(1f), data);
        if (GUILayout.Button(new GUIContent("Ripara collegamenti", "Rimuove strade doppie o senza estremi.")))
            Report("Ripara collegamenti", manager.RepairConnections, data);
        if (GUILayout.Button(new GUIContent("Semplifica", "Riduce i punti lungo le curve (deviazione massima 8°).")))
            Report("Semplifica", () => manager.SimplifyPaths(8f), data);
        EditorGUILayout.EndHorizontal();

        Section("TERRENO");
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Spiana sotto le strade"))
            lastReport = CityBuildingSpawner.FlattenTerrainUnderRoads(manager).ToMultilineString();
        if (GUILayout.Button("Spiana sotto isolati e lotti"))
            lastReport = CityBuildingSpawner.FlattenTerrainUnderBlocksConsolidated(manager).ToMultilineString();
        EditorGUILayout.EndHorizontal();

        Section("STATISTICHE");
        EditorGUILayout.LabelField("Punti", data.nodes.Count.ToString());
        EditorGUILayout.LabelField("Strade", data.segments.Count.ToString());
        EditorGUILayout.LabelField("Isolati", data.blocks.Count.ToString());
        EditorGUILayout.LabelField("Lotti", data.lots.Count.ToString());
        CityZoningEditor.DrawZoningStats(data);
        if (!string.IsNullOrEmpty(lastReport)) EditorGUILayout.HelpBox(lastReport, MessageType.None);
    }

    private void Report(string title, Func<string> action, CityData data)
    {
        Undo.RecordObject(data, title);
        lastReport = action();
        EditorUtility.SetDirty(data);
        SceneView.RepaintAll();
    }

    // ── Aggiornamento automatico ─────────────────────────────────────────────

    private void Tick()
    {
        if (!AutoRoads || manager == null || manager.GetCityData() == null) return;
        if (EditorApplication.timeSinceStartup < networkChangedAt) return;
        int hash = NetworkHash();
        if (hash != lastNetworkHash)
        {
            lastNetworkHash = hash;
            networkChangedAt = EditorApplication.timeSinceStartup + 1.0;
            pendingRebuild = true;
            return;
        }
        if (pendingRebuild && GUIUtility.hotControl == 0)
        {
            pendingRebuild = false;
            if (manager.GetCityData().segments.Count > 0) CityRoadMeshGenerationHost.Build(manager);
        }
        networkChangedAt = EditorApplication.timeSinceStartup + 0.25;
    }

    [NonSerialized] private bool pendingRebuild;

    private int NetworkHash()
    {
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null) return 0;
        unchecked
        {
            int hash = data.nodes.Count * 31 + data.segments.Count;
            foreach (CityNode node in data.nodes)
                if (node != null) hash = hash * 17 + node.position.GetHashCode();
            foreach (CitySegment segment in data.segments)
                if (segment != null)
                    hash = hash * 23 + segment.nodeA_ID * 7 + segment.nodeB_ID * 13 +
                           (segment.roadProfile != null ? segment.roadProfile.GetHashCode() : 0);
            return hash;
        }
    }
}
}
