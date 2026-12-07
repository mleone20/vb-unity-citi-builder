using UnityEngine;
using UnityEditor;
using System;
using System.Collections;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Components;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Config;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Tools;
using BSCCityBuilder.Editor.Inspectors;
using BSCCityBuilder.Editor.Plugins;
using BSCCityBuilder.Editor.Roads;
using BSCCityBuilder.AI;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// EditorWindow principale per City Builder Studio.
/// Interfaccia a tab colorati per layout procedurale citta.
/// </summary>
public class CityBuilderWindow : EditorWindow
{
    private enum EditorSection
    {
        Config,
        Paths,
        Blocks,
        Zoning,
        Buildings,
        ProceduralGeneration,
        Tools,
        Statistics
    }

    private CityManager cityManager;
    private CityData cityData;
    private EditorSection currentSection = EditorSection.Paths;

    private Vector2 scrollPosition = Vector2.zero;
    private Vector2 inspectorScrollPos = Vector2.zero;

    private float weldNodesDistance = 1.0f;
    private float simplifyMaxDeviationDeg = 8f;
    private bool _terrainFoldout = false;
    private List<RoadProfile> _cachedRoadProfiles = null;
    private string[]          _cachedProfileNames  = null;

    private CityConfig proceduralConfig;
    private string _lastProceduralReport = "";
    [SerializeField] private CityPipelinePanel pipelinePanel = new CityPipelinePanel();

    // Async generation
    private bool _isGenerating = false;
    private float _generationProgress = 0f;
    private string _generationStatus = "";
    private IEnumerator _genCoroutine;
    private Action _onGenCompleted;

    private GUIStyle headerStyle;
    private GUIStyle buttonStyle;
    private GUIStyle tabButtonStyle;
    private GUIStyle activeTabStyle;
    private GUIStyle phaseHeaderStyle;
    private GUIStyle actionButtonStyle;
    private GUIStyle statusBarStyle;
    private GUIStyle modeButtonStyle;
    private GUIStyle activeModeButtonStyle;
    private bool _stylesInitialized = false;

    private static readonly Color ColPaths    = new Color(0.29f, 0.56f, 0.85f);
    private static readonly Color ColBlocks   = new Color(0.42f, 0.52f, 0.65f);
    private static readonly Color ColZoning   = new Color(0.36f, 0.72f, 0.36f);
    private static readonly Color ColBuildings= new Color(0.91f, 0.63f, 0.22f);
    private static readonly Color ColConfig   = new Color(0.55f, 0.55f, 0.55f);
    private static readonly Color ColProc     = new Color(0.35f, 0.75f, 0.55f);
    private static readonly Color ColTools    = new Color(0.75f, 0.45f, 0.45f);
    private static readonly Color ColStats    = new Color(0.65f, 0.55f, 0.75f);

    private Color GetSectionColor(EditorSection s)
    {
        switch (s)
        {
            case EditorSection.Config:              return ColConfig;
            case EditorSection.Paths:               return ColPaths;
            case EditorSection.Blocks:              return ColBlocks;
            case EditorSection.Zoning:              return ColZoning;
            case EditorSection.Buildings:           return ColBuildings;
            case EditorSection.ProceduralGeneration:return ColProc;
            case EditorSection.Tools:               return ColTools;
            case EditorSection.Statistics:          return ColStats;
            default:                                return Color.gray;
        }
    }

    [MenuItem("Tools/City Builder/Avanzate/Strumenti completi", false, 100)]
    public static void ShowWindow()
    {
        CityBuilderWindow window = GetWindow<CityBuilderWindow>("City Builder Studio");
        window.FindCityManager();
        window.Show();
        window.Focus();
    }

    private void OnEnable()
    {
        FindCityManager();
        if (pipelinePanel == null) pipelinePanel = new CityPipelinePanel();
        pipelinePanel.Enable(this);
    }

    private void OnDisable()
    {
        StopAsyncGeneration();
        pipelinePanel?.Disable();
    }

    // ── Async generation helpers ──────────────────────────────────────────────

    private void StartAsyncGeneration(IEnumerator coroutine, Action onDone)
    {
        StopAsyncGeneration();
        _genCoroutine   = coroutine;
        _onGenCompleted = onDone;
        _isGenerating   = true;
        _generationProgress = 0f;
        _generationStatus   = "Avvio...";
        EditorApplication.update += TickAsyncGeneration;
        Repaint();
    }

    private void StopAsyncGeneration()
    {
        if (!_isGenerating) return;
        EditorApplication.update -= TickAsyncGeneration;
        _isGenerating   = false;
        _genCoroutine   = null;
        EditorUtility.ClearProgressBar();
        Repaint();
    }

    private void TickAsyncGeneration()
    {
        if (_genCoroutine == null) { StopAsyncGeneration(); return; }
        const int stepsPerTick = 4;
        for (int i = 0; i < stepsPerTick; i++)
        {
            if (!_genCoroutine.MoveNext())
            {
                EditorApplication.update -= TickAsyncGeneration;
                _isGenerating = false;
                _genCoroutine = null;
                _onGenCompleted?.Invoke();
                EditorUtility.ClearProgressBar();
                Repaint();
                return;
            }
        }
        Repaint();
    }

    private void OnGUI()
    {
        InitializeStyles();
        DrawTopBar();

        if (cityManager == null)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.HelpBox(
                "CityManager non trovato nella scena. Puoi crearne uno già configurato con un nuovo asset CityData.",
                MessageType.Warning);
            if (GUILayout.Button("Crea City Manager", GUILayout.Height(34)))
            {
                CreateCityManager();
            }
            if (GUILayout.Button("Cerca City Manager", GUILayout.Height(24)))
            {
                FindCityManager();
            }
            return;
        }

        if (cityData == null)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.HelpBox(
                "Il City Manager non ha un asset CityData assegnato.",
                MessageType.Warning);
            if (GUILayout.Button("Crea e assegna CityData", GUILayout.Height(34)))
            {
                CreateAndAssignCityData(cityManager);
            }
            return;
        }
 

        DrawTabToolbar();

        EditorGUILayout.BeginHorizontal();

        scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
        DrawPhaseHeader();
        EditorGUILayout.Space(4);
        DrawCurrentSection();
        DrawPluginPanels();
        EditorGUILayout.Space(8);
        EditorGUILayout.EndScrollView();

        EditorGUILayout.EndHorizontal();
    }

    // ── Stili ─────────────────────────────────────────────────

    private void InitializeStyles()
    {
        if (_stylesInitialized) return;
        _stylesInitialized = true;

        headerStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13, fontStyle = FontStyle.Bold };

        buttonStyle = new GUIStyle(GUI.skin.button) { fixedHeight = 26, fontSize = 11 };

        actionButtonStyle = new GUIStyle(GUI.skin.button) { fixedHeight = 30, fontSize = 11, fontStyle = FontStyle.Bold };

        tabButtonStyle = new GUIStyle(GUI.skin.button)
        {
            fixedHeight = 34, fontSize = 10, fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter, wordWrap = true
        };

        activeTabStyle = new GUIStyle(tabButtonStyle);
        activeTabStyle.normal.textColor = Color.white;

        phaseHeaderStyle = new GUIStyle(EditorStyles.boldLabel)
        {
            fontSize = 13, fontStyle = FontStyle.Bold
        };
        phaseHeaderStyle.normal.textColor = Color.white;

        statusBarStyle = new GUIStyle(EditorStyles.miniLabel) { fontSize = 10 };
        statusBarStyle.normal.textColor = new Color(0.85f, 0.85f, 0.85f);

        modeButtonStyle = new GUIStyle(GUI.skin.button)
        {
            fixedHeight = 50, fixedWidth = 80, fontSize = 10,
            fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true
        };

        activeModeButtonStyle = new GUIStyle(modeButtonStyle);
        activeModeButtonStyle.normal.textColor = Color.white;
    }

    // ── Top Bar ────────────────────────────────────────────────

    /// <summary>
    /// Motore delle strade: con uno stile si sceglie nella tavolozza (pagina Motore strade). Le città senza stile
    /// (vecchia palette) lo scelgono qui.
    /// </summary>
    private void DrawRoadEngine(IReadOnlyList<RoadMeshEngineDescriptor> roadEngines)
    {
        CityStyle style = cityManager.GetStyle();
        string activeId = CityRoadMeshGenerationHost.GetActiveEngineId(cityManager);
        int engineIndex = 0;
        string[] engineNames = new string[roadEngines.Count];
        for (int i = 0; i < roadEngines.Count; i++)
        {
            engineNames[i] = roadEngines[i].displayName;
            if (string.Equals(roadEngines[i].id, activeId, StringComparison.OrdinalIgnoreCase)) engineIndex = i;
        }

        if (style == null)
        {
            int selectedEngine = EditorGUILayout.Popup("Motore strade", engineIndex, engineNames);
            if (selectedEngine != engineIndex)
                CityRoadMeshGenerationHost.SetActiveEngineId(cityManager, roadEngines[selectedEngine].id);
            (CityRoadMeshEngineRegistry.Create(roadEngines[selectedEngine].id) as IRoadMeshGenerationEngineEditorUI)?.DrawSettings(cityManager);
            return;
        }

        bool own = cityManager.GetOverrideStyleRoadMeshes();
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField(new GUIContent("Motore strade", "Si sceglie nella tavolozza dello stile, pagina Motore strade."),
            new GUIContent(engineNames[engineIndex] + (own ? "  (impostazioni della città)" : "  (dallo stile)")));
        if (GUILayout.Button(new GUIContent("Tavolozza…", "Motore e impostazioni delle strade dello stile '" + style.name + "'"), GUILayout.Width(90)))
            CityStylePaletteWindow.Open(style, CityStylePaletteWindow.Category.Engine);
        EditorGUILayout.EndHorizontal();

        if (own)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Questa città ha motore e impostazioni GeNa propri, salvati prima che passassero allo stile: " +
                                       "la tavolozza non li cambia.", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button(new GUIContent("Usa lo stile", "D'ora in poi motore e impostazioni vengono dallo stile '" + style.name + "'"),
                    GUILayout.Width(90)))
            {
                Undo.RecordObject(cityManager, "Impostazioni strade dallo stile");
                cityManager.SetOverrideStyleRoadMeshes(false);
                EditorUtility.SetDirty(cityManager);
            }
            EditorGUILayout.EndHorizontal();
        }
    }

    /// <summary>Set di dettaglio (arredo, traffico, parchi): con uno stile viene dallo stile e si cambia nella tavolozza.</summary>
    private T DrawDetailSet<T>(string label, string tooltip, T current, T fromStyle, Action<T> setLegacy, CityStylePaletteWindow.Category page)
        where T : UnityEngine.Object
    {
        CityStyle style = cityManager.GetStyle();
        if (style == null)
        {
            T picked = (T)EditorGUILayout.ObjectField(new GUIContent(label, tooltip), current, typeof(T), false);
            if (picked != current)
            {
                Undo.RecordObject(cityManager, label);
                setLegacy(picked);
                EditorUtility.SetDirty(cityManager);
            }
            return picked;
        }
        string text = current == null
            ? "nessuno"
            : current.name + (current == fromStyle ? "  (dallo stile)" : "  (della città: lo stile non ne ha)");
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField(new GUIContent(label, tooltip), new GUIContent(text));
        if (GUILayout.Button(new GUIContent("Tavolozza…", "Si cambia nella tavolozza dello stile '" + style.name + "'"), GUILayout.Width(90)))
            CityStylePaletteWindow.Open(style, page);
        EditorGUILayout.EndHorizontal();
        return current;
    }

    private void DrawTopBar()
    {
        Rect titleBarRect = EditorGUILayout.BeginHorizontal(GUILayout.Height(32));
        EditorGUI.DrawRect(titleBarRect, new Color(0.15f, 0.15f, 0.15f));
        GUILayout.Space(8);
        GUILayout.Label(
            "\U0001f3d9  CITY BUILDER STUDIO",
            phaseHeaderStyle,
            GUILayout.ExpandWidth(false),
            GUILayout.Height(24f));

        bool isActive = CitySceneHandle.IsEnabled;
        GUI.backgroundColor = isActive ? new Color(0.3f, 0.9f, 0.4f) : new Color(0.9f, 0.5f, 0.2f);
        string toggleLabel = isActive ? "\u25cf ATTIVO" : "\u25cb DISATTIVO";
        if (GUILayout.Button(toggleLabel, GUILayout.Width(90), GUILayout.Height(24)))
        {
            CitySceneHandle.IsEnabled = !CitySceneHandle.IsEnabled;
            SceneView.RepaintAll();
        }
        GUI.backgroundColor = Color.white;
        GUILayout.FlexibleSpace();
        GUILayout.Space(6);
        EditorGUILayout.EndHorizontal();

        Rect cityBarRect = EditorGUILayout.BeginHorizontal(GUILayout.Height(32));
        EditorGUI.DrawRect(cityBarRect, new Color(0.18f, 0.18f, 0.18f));
        GUILayout.Space(8);
        DrawCityManagerSelector();

        IReadOnlyList<ICityBuilderToolbarExtension> toolbarExtensions = CityEditorExtensionRegistry.Toolbar;
        for (int i = 0; i < toolbarExtensions.Count; i++)
        {
            toolbarExtensions[i].DrawToolbar(cityManager);
        }

        GUILayout.FlexibleSpace();
        if (cityData != null)
        {
            string counts = string.Format("nodi: {0}  seg: {1}  blocchi: {2}  lotti: {3}",
                cityData.nodes.Count, cityData.segments.Count, cityData.blocks.Count, cityData.lots.Count);
            GUILayout.Label(counts, statusBarStyle, GUILayout.ExpandWidth(false));
        }
        GUILayout.Space(6);
        EditorGUILayout.EndHorizontal();
    }

    private void DrawCityManagerSelector()
    {
        GUILayout.Label("Città selezionata:", GUILayout.ExpandWidth(false));
        CityManager[] managers = CityManagerSceneUtility.FindAll();
        Array.Sort(managers, (left, right) =>
            string.Compare(left.name, right.name, StringComparison.OrdinalIgnoreCase));
        if (managers.Length > 0)
        {
            string[] labels = new string[managers.Length];
            int selectedIndex = 0;
            for (int i = 0; i < managers.Length; i++)
            {
                CityData managerData = managers[i].GetCityData();
                labels[i] = managerData != null
                    ? managers[i].name + " · " + managerData.name
                    : managers[i].name + " · senza CityData";
                if (managers[i] == cityManager)
                {
                    selectedIndex = i;
                }
            }

            EditorGUI.BeginChangeCheck();
            int newIndex = EditorGUILayout.Popup(selectedIndex, labels, GUILayout.Width(190f));
            if (EditorGUI.EndChangeCheck())
            {
                SetActiveCityManager(managers[newIndex]);
            }
        }

        if (GUILayout.Button("+ Nuova città", GUILayout.Width(96f), GUILayout.Height(24f)))
        {
            CreateCityManager();
        }
    }

    // ── Tab Toolbar ────────────────────────────────────────────

    private void DrawTabToolbar()
    {
        string[] tabIcons   = new string[] { "\u2699",      "\U0001f6a7", "\U0001f3d8", "\U0001f7e9", "\U0001f3db", "\U0001f916", "\U0001f527", "\U0001f4ca" };
        string[] tabLabels  = new string[] { "CONFIG",      "STRADE",     "BLOCCHI",    "ZONE",       "EDIFICI",    "PROC",       "STRUM",      "STAT"       };
        EditorSection[] tabSections = new EditorSection[]
        {
            EditorSection.Config, EditorSection.Paths, EditorSection.Blocks, EditorSection.Zoning, EditorSection.Buildings,
            EditorSection.ProceduralGeneration, EditorSection.Tools, EditorSection.Statistics
        };

        EditorGUILayout.BeginHorizontal(GUILayout.Height(36));
        for (int i = 0; i < tabSections.Length; i++)
        {
            bool isActive = currentSection == tabSections[i];
            Color sectionColor = GetSectionColor(tabSections[i]);
            GUI.backgroundColor = isActive ? sectionColor : new Color(0.25f, 0.25f, 0.25f);
            GUIStyle style = isActive ? activeTabStyle : tabButtonStyle;
            string label = tabIcons[i] + "\n" + tabLabels[i];
            if (GUILayout.Button(label, style, GUILayout.ExpandWidth(true), GUILayout.Height(36)))
            {
                currentSection = tabSections[i];
                OnTabSelected(tabSections[i]);
            }
            GUI.backgroundColor = Color.white;
        }
        EditorGUILayout.EndHorizontal();

        Rect lineRect = GUILayoutUtility.GetRect(0, 3, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(lineRect, GetSectionColor(currentSection));
    }

    private void OnTabSelected(EditorSection section)
    {
        switch (section)
        {
            case EditorSection.Paths:  cityManager.SetMode(CityManager.BuildMode.Idle);         break;
            case EditorSection.Blocks: cityManager.SetMode(CityManager.BuildMode.CreateBlock);  break;
            case EditorSection.Zoning: cityManager.SetMode(CityManager.BuildMode.AssignZoning); break;
            default:                   cityManager.SetMode(CityManager.BuildMode.Idle);         break;
        }
        SceneView.RepaintAll();
    }

    // ── Phase Header ───────────────────────────────────────────

    private void DrawPhaseHeader()
    {
        string icon, title, subtitle;
        switch (currentSection)
        {
            case EditorSection.Config:              icon="\u2699";      title="CONFIG";          subtitle="Configura la palette della città"; break;
            case EditorSection.Paths:               icon="\U0001f6a7"; title="STRADE";         subtitle="Traccia nodi e segmenti stradali"; break;
            case EditorSection.Blocks:              icon="\U0001f3d8"; title="BLOCCHI";         subtitle="Definisci i blocchi urbani"; break;
            case EditorSection.Zoning:              icon="\U0001f7e9"; title="ZONE / LOTTI";    subtitle="Assegna zone e genera lotti"; break;
            case EditorSection.Buildings:           icon="\U0001f3db"; title="EDIFICI";         subtitle="Spawn edifici dai prefab di zona"; break;
            case EditorSection.ProceduralGeneration:icon="\U0001f916"; title="PROCEDURALE";     subtitle="Generazione citta automatica"; break;
            case EditorSection.Tools:               icon="\U0001f527"; title="STRUMENTI";       subtitle="Manutenzione e azioni correttive"; break;
            case EditorSection.Statistics:          icon="\U0001f4ca"; title="STATISTICHE";     subtitle="Dati metrici della citta corrente"; break;
            default:                                icon="";           title="";                subtitle=""; break;
        }
        Color sectionColor = GetSectionColor(currentSection);
        Rect headerRect = EditorGUILayout.BeginHorizontal(GUILayout.Height(32));
        EditorGUI.DrawRect(headerRect, new Color(sectionColor.r * 0.35f, sectionColor.g * 0.35f, sectionColor.b * 0.35f));
        GUILayout.Space(8);
        GUILayout.Label(icon + "  " + title, phaseHeaderStyle, GUILayout.ExpandWidth(false));
        GUILayout.Space(10);
        GUILayout.Label(subtitle, statusBarStyle, GUILayout.ExpandWidth(false));
        GUILayout.FlexibleSpace();
        EditorGUILayout.EndHorizontal();
    }

    private void DrawCurrentSection()
    {
        switch (currentSection)
        {
            case EditorSection.Config:              DrawConfigSection();            break;
            case EditorSection.Paths:               DrawPathsSection();             break;
            case EditorSection.Blocks:              DrawBlocksSection();            break;
            case EditorSection.Zoning:              DrawZoningSection();            break;
            case EditorSection.Buildings:           DrawBuildingsSection();         break;
            case EditorSection.ProceduralGeneration:DrawProceduralGenerationSection(); break;
            case EditorSection.Tools:               DrawToolsSection();             break;
            case EditorSection.Statistics:          DrawStatsSection();             break;
        }
    }

    // ── Helpers UI ─────────────────────────────────────────────

    private void DrawSubHeader(string label)
    {
        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
        Rect r = GUILayoutUtility.GetRect(0, 1, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(r, new Color(0.4f, 0.4f, 0.4f));
        EditorGUILayout.Space(3);
    }

    private bool DrawActionButton(string label, Color? tint = null)
    {
        if (tint.HasValue) GUI.backgroundColor = tint.Value;
        bool pressed = GUILayout.Button(label, actionButtonStyle, GUILayout.ExpandWidth(true));
        GUI.backgroundColor = Color.white;
        return pressed;
    }

    private void DrawModeButton(string label, CityManager.BuildMode mode, CityManager.BuildMode currentMode, Color sectionColor)
    {
        bool active = currentMode == mode;
        GUI.backgroundColor = active ? sectionColor : new Color(0.3f, 0.3f, 0.3f);
        GUIStyle style = active ? activeModeButtonStyle : modeButtonStyle;
        if (GUILayout.Button(label, style, GUILayout.Width(80), GUILayout.Height(50)))
            cityManager.SetMode(mode);
        GUI.backgroundColor = Color.white;
    }

    // ── STRADE ─────────────────────────────────────────────────

    private void DrawPathsSection()
    {
        DrawSubHeader("MODALITA");
        CityManager.BuildMode currentMode = cityManager.GetCurrentMode();
        EditorGUILayout.BeginHorizontal();
        DrawModeButton("\U0001f5b1\nSeleziona",  CityManager.BuildMode.Idle,         currentMode, ColPaths);
        DrawModeButton("\u2795\nAggiungi",        CityManager.BuildMode.AddNodes,     currentMode, ColPaths);
        DrawModeButton("\U0001f517\nConnetti",    CityManager.BuildMode.ConnectNodes, currentMode, ColPaths);
        EditorGUILayout.EndHorizontal();

        switch (currentMode)
        {
            case CityManager.BuildMode.Idle:
                EditorGUILayout.HelpBox(
                    "Clicca un punto per selezionarlo e trascina il gizmo per spostarlo. " +
                    "Clicca una strada per modificarla; Shift+click sulla strada inserisce un nuovo punto. " +
                    "Canc elimina la selezione, Esc annulla.",
                    MessageType.Info);
                break;
            case CityManager.BuildMode.AddNodes:
                EditorGUILayout.HelpBox(
                    "Clicca nella Scene View per aggiungere un punto. Tieni premuto Shift per creare " +
                    "e collegare più punti in sequenza. Cliccare un punto esistente lo seleziona.",
                    MessageType.Info);
                break;
            case CityManager.BuildMode.ConnectNodes:
                EditorGUILayout.HelpBox(
                    "Clicca il punto di partenza e poi quello di arrivo. Il punto di partenza resta " +
                    "evidenziato finché la connessione non è completata o annullata con Esc.",
                    MessageType.Info);
                break;
        }

        // ── Tipo strada attivo ──────────────────────────────────
        if (currentMode == CityManager.BuildMode.AddNodes || currentMode == CityManager.BuildMode.ConnectNodes)
        {
            EditorGUILayout.Space(4);

            // Ricarica la lista se necessario
            if (_cachedRoadProfiles == null)
            {
                _cachedRoadProfiles = RoadProfileEditorUtility.LoadRoadProfiles(cityData);
                var names = new string[_cachedRoadProfiles.Count + 1];
                names[0] = "— Default —";
                for (int i = 0; i < _cachedRoadProfiles.Count; i++)
                    names[i + 1] = _cachedRoadProfiles[i].GetDisplayName();
                _cachedProfileNames = names;
            }

            int currentIdx = CitySceneHandle.ActiveDrawingProfile == null
                ? 0
                : _cachedRoadProfiles.IndexOf(CitySceneHandle.ActiveDrawingProfile) + 1;
            if (currentIdx < 0) currentIdx = 0;

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel("Tipo strada");
            int newIdx = EditorGUILayout.Popup(currentIdx, _cachedProfileNames);
            if (GUILayout.Button("↺", GUILayout.Width(22)))
            {
                _cachedRoadProfiles = null;
                _cachedProfileNames = null;
                newIdx = 0;
            }
            EditorGUILayout.EndHorizontal();

            CitySceneHandle.ActiveDrawingProfile = newIdx == 0 ? null : _cachedRoadProfiles[newIdx - 1];

            if (CitySceneHandle.ActiveDrawingProfile != null)
            {
                var p = CitySceneHandle.ActiveDrawingProfile;
                EditorGUILayout.LabelField(
                    string.Format("{0}  |  {1} m  |  {2}", p.hierarchyLevel, p.roadWidth, p.GetDisplayName()),
                    EditorStyles.miniLabel);
            }
        }

        EditorGUILayout.Space(6);
        DrawSubHeader("GRIGLIA");
        CitySceneHandle.SnapToGridEnabled = EditorGUILayout.Toggle("Snap alla griglia", CitySceneHandle.SnapToGridEnabled);
        using (new EditorGUI.DisabledScope(!CitySceneHandle.SnapToGridEnabled))
        {
            CitySceneHandle.GridSize = Mathf.Max(0.1f, EditorGUILayout.FloatField("Passo griglia", CitySceneHandle.GridSize));
        }

        EditorGUILayout.Space(6);
        _terrainFoldout = EditorGUILayout.Foldout(_terrainFoldout, "TERRAIN", true, EditorStyles.foldoutHeader);
        if (_terrainFoldout)
        {
            EditorGUI.indentLevel++;

            bool alignNodesToTerrain = EditorGUILayout.Toggle("Allinea nodi al Terrain", cityData.alignNodesToTerrain);
            if (alignNodesToTerrain != cityData.alignNodesToTerrain)
            {
                Undo.RecordObject(cityData, "Toggle Terrain Node Alignment");
                cityData.alignNodesToTerrain = alignNodesToTerrain;
                EditorUtility.SetDirty(cityData);
            }
            using (new EditorGUI.DisabledScope(!cityData.alignNodesToTerrain))
            {
                float nyo = Mathf.Clamp(EditorGUILayout.FloatField("Offset Y nodi", cityData.nodeTerrainYOffset), -2f, 2f);
                if (!Mathf.Approximately(nyo, cityData.nodeTerrainYOffset))
                {
                    Undo.RecordObject(cityData, "Set Node Terrain Y Offset");
                    cityData.nodeTerrainYOffset = nyo;
                    EditorUtility.SetDirty(cityData);
                }
            }

            float rtw = EditorGUILayout.Slider("Sculpt Width Multiplier", cityData.roadTerrainWidthMultiplier, 0.5f, 3f);
            if (!Mathf.Approximately(rtw, cityData.roadTerrainWidthMultiplier))
            {
                Undo.RecordObject(cityData, "Set Road Terrain Width Multiplier");
                cityData.roadTerrainWidthMultiplier = rtw;
                EditorUtility.SetDirty(cityData);
            }
            float rtf = EditorGUILayout.Slider("Sculpt Falloff", cityData.roadTerrainFalloff, 0.1f, 12f);
            if (!Mathf.Approximately(rtf, cityData.roadTerrainFalloff))
            {
                Undo.RecordObject(cityData, "Set Road Terrain Falloff");
                cityData.roadTerrainFalloff = rtf;
                EditorUtility.SetDirty(cityData);
            }
            float rbs = EditorGUILayout.Slider("Sculpt Blend Strength", cityData.roadTerrainBlendStrength, 0.05f, 1f);
            if (!Mathf.Approximately(rbs, cityData.roadTerrainBlendStrength))
            {
                Undo.RecordObject(cityData, "Set Road Terrain Blend Strength");
                cityData.roadTerrainBlendStrength = rbs;
                EditorUtility.SetDirty(cityData);
            }
            if (DrawActionButton("Flatten Terrain Under Roads"))
                FlattenTerrainUnderRoads();

            EditorGUI.indentLevel--;
        }

        EditorGUILayout.Space(6);
        DrawSubHeader("PROFILI STRADALI");
        if (cityManager.GetStyle() is CityStyle roadStyle)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Tipi di strada, predefinito, misure e materiali: tavolozza dello stile '" + roadStyle.name + "'.",
                EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("Tavolozza…", GUILayout.Width(90)))
                CityStylePaletteWindow.Open(roadStyle, CityStylePaletteWindow.Category.Sections);
            EditorGUILayout.EndHorizontal();
        }
        else
        {
            EditorGUILayout.HelpBox(
                "I profili disponibili e quello predefinito si personalizzano nella tab CONFIG.",
                MessageType.Info);
        }

        float globalWidth = EditorGUILayout.Slider("Larghezza Globale (fallback)", cityData.globalRoadWidth, 1f, 10f);
        if (globalWidth != cityData.globalRoadWidth)
            cityManager.SetGlobalRoadWidth(globalWidth);

        EditorGUILayout.Space(6);
        DrawSubHeader("PERCORSI");
        simplifyMaxDeviationDeg = EditorGUILayout.Slider("Dev. max semplifica (gradi)", simplifyMaxDeviationDeg, 1f, 25f);
        if (DrawActionButton("Semplifica Percorsi"))
        {
            string report = cityManager.SimplifyPaths(simplifyMaxDeviationDeg);
            EditorUtility.SetDirty(cityData);
            SceneView.RepaintAll();
            ShowResultDialog("Semplifica Percorsi", report);
        }
        if (DrawActionButton("Ripara Collegamenti"))
        {
            Undo.RecordObject(cityData, "Ripara Collegamenti");
            string report = cityManager.RepairConnections();
            EditorUtility.SetDirty(cityData);
            SceneView.RepaintAll();
            ShowResultDialog("Ripara Collegamenti", report);
        }

        EditorGUILayout.Space(6);
        DrawSubHeader("NODI");
        EditorGUILayout.LabelField("Distanza massima di fusione:");
        weldNodesDistance = EditorGUILayout.Slider(weldNodesDistance, 0.1f, 10f);
        if (DrawActionButton("Salda Nodi Ravvicinati"))
        {
            Undo.RecordObject(cityData, "Salda Nodi Ravvicinati");
            string report = cityManager.WeldCloseNodes(weldNodesDistance);
            EditorUtility.SetDirty(cityData);
            SceneView.RepaintAll();
            ShowResultDialog("Salda Nodi", report);
        }

        EditorGUILayout.Space(6);
        DrawSubHeader("ANALISI E MESH");
        if (DrawActionButton("Analizza Intersezioni Geometriche"))
        {
            string report = cityManager.AnalyzeIntersections();
            ShowResultDialog("Analisi Intersezioni", report);
        }
        if (!_isGenerating && DrawActionButton("Planarizza Rete Stradale", ColProc * 0.7f))
        {
            float mergeTol = proceduralConfig != null
                ? proceduralConfig.PlanarizationMergeTolerance
                : 2f;
            Undo.RecordObject(cityData, "Planarizza Rete Stradale");

            int nodesBefore = cityData.nodes.Count;
            int segsBefore  = cityData.segments.Count;

            StartAsyncGeneration(
                CityRoadPlanarizer.PlanarizeAsync(
                    cityManager,
                    mergeTol,
                    (p, s) => { _generationProgress = p; _generationStatus = s; },
                    splitsDone =>
                    {
                        int nodesAdded = cityData.nodes.Count - nodesBefore;
                        int segsAdded  = cityData.segments.Count - segsBefore;

                        string report = $"Segmenti planarizzati: {splitsDone}\nNodi aggiunti: {nodesAdded}\nSegmenti delta: {segsAdded}";
                        _lastProceduralReport = report;

                        EditorUtility.SetDirty(cityData);
                        SceneView.RepaintAll();
                        Debug.Log($"[CityBuilder] Planarizzazione: {report}");
                        ShowResultDialog("Planarizza Rete", report);
                    }),
                null);
        }
        if (_isGenerating)
        {
            EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(GUILayout.Height(20)), _generationProgress, _generationStatus);
            if (GUILayout.Button("Annulla Operazione", GUILayout.Height(24)))
                StopAsyncGeneration();
            EditorGUILayout.Space(4);
        }
        IReadOnlyList<RoadMeshEngineDescriptor> roadEngines = CityRoadMeshEngineRegistry.GetEngines();
        if (roadEngines.Count == 0)
        {
            EditorGUILayout.HelpBox("Nessun motore di generazione stradale disponibile.", MessageType.Warning);
        }
        else
        {
            DrawRoadEngine(roadEngines);
        }

        using (new EditorGUI.DisabledScope(roadEngines.Count == 0))
        {
        if (DrawActionButton("Genera Mesh Strade", new Color(0.25f, 0.60f, 0.45f)))
        {
            RoadMeshBuildResult result = CityGenerationProgress.Run(
                "Generazione mesh stradali",
                "Costruzione delle superfici stradali e delle intersezioni...",
                () => CityRoadMeshGenerationHost.Build(cityManager));
            string message = result.ToMultilineString();
            // L'arredo dipende dalla geometria dei marciapiedi: lo si rigenera insieme alle strade.
            if (result.succeeded && cityManager.GetStreetFurnitureSet() != null)
            {
                StreetFurnitureHost.Result furniture = CityGenerationProgress.Run(
                    "Arredo urbano",
                    "Piazzamento dell'arredo lungo i marciapiedi...",
                    () => StreetFurnitureHost.Build(cityManager));
                message += "\n" + furniture.ToMultilineString();
            }
            if (result.succeeded && cityManager.GetTrafficSet() != null)
            {
                TrafficHost.Result traffic = CityGenerationProgress.Run(
                    "Traffico",
                    "Piazzamento dei veicoli sulle corsie...",
                    () => TrafficHost.Build(cityManager));
                message += "\n" + traffic.ToMultilineString();
            }
            ShowResultDialog("Genera Strade", message);
            SceneView.RepaintAll();
        }
        if (DrawActionButton("Cancella Mesh Strade", new Color(0.55f, 0.35f, 0.35f)))
        {
            bool removed = CityRoadMeshGenerationHost.Clear(cityManager);
            if (!removed)
                EditorUtility.DisplayDialog("Cancella Strade", "Nessun output del motore attivo trovato.", "OK");
            SceneView.RepaintAll();
        }
        }

        EditorGUILayout.Space(6);
        DrawSubHeader("ARREDO URBANO");
        StreetFurnitureSet furnitureSet = DrawDetailSet("Arredo urbano", "Regole di lampioni, semafori, alberi... lungo i marciapiedi.",
            cityManager.GetStreetFurnitureSet(), cityManager.GetStyle()?.streetFurniture, cityManager.SetStreetFurnitureSet,
            CityStylePaletteWindow.Category.Furniture);
        using (new EditorGUI.DisabledScope(furnitureSet == null))
        {
            if (DrawActionButton("Genera Arredo Urbano", new Color(0.35f, 0.55f, 0.30f)))
            {
                GenerateStreetFurniture();
            }
        }
        if (DrawActionButton("Cancella Arredo Urbano", new Color(0.55f, 0.35f, 0.35f)))
        {
            if (!StreetFurnitureHost.Clear(cityManager))
                EditorUtility.DisplayDialog("Arredo Urbano", "Nessun arredo generato trovato.", "OK");
            SceneView.RepaintAll();
        }

        EditorGUILayout.Space(6);
        DrawSubHeader("TRAFFICO");
        TrafficSet trafficSet = DrawDetailSet("Traffico", "Veicoli statici in marcia (con code agli incroci) e in sosta.",
            cityManager.GetTrafficSet(), cityManager.GetStyle()?.traffic, cityManager.SetTrafficSet,
            CityStylePaletteWindow.Category.Traffic);
        using (new EditorGUI.DisabledScope(trafficSet == null))
        {
            if (DrawActionButton("Genera Traffico", new Color(0.35f, 0.45f, 0.60f)))
            {
                TrafficHost.Result traffic = CityGenerationProgress.Run(
                    "Traffico",
                    "Piazzamento dei veicoli sulle corsie...",
                    () => TrafficHost.Build(cityManager));
                ShowResultDialog("Traffico", traffic.ToMultilineString());
                SceneView.RepaintAll();
            }
        }
        if (DrawActionButton("Cancella Traffico", new Color(0.55f, 0.35f, 0.35f)))
        {
            if (!TrafficHost.Clear(cityManager))
                EditorUtility.DisplayDialog("Traffico", "Nessun traffico generato trovato.", "OK");
            SceneView.RepaintAll();
        }

        EditorGUILayout.Space(6);
        DrawSubHeader("INFORMAZIONI");
        EditorGUILayout.LabelField(string.Format("Nodi: {0}   Segmenti: {1}", cityData.nodes.Count, cityData.segments.Count));
        EditorGUILayout.LabelField(string.Format("Nodo selezionato: {0}   Segmento: {1}", cityManager.GetSelectedNodeID(), cityManager.GetSelectedSegmentID()));
        if (GUILayout.Button("Apri Inspector Strade", buttonStyle))
        {
            CityRoadElementInspectorWindow.ShowForManager(cityManager);
        }
    }

    // ── BLOCCHI ────────────────────────────────────────────────

    private void DrawBlocksSection()
    {
        DrawSubHeader("MODALITA");
        CityManager.BuildMode currentMode = cityManager.GetCurrentMode();
        GUI.backgroundColor = currentMode == CityManager.BuildMode.CreateBlock ? ColBlocks : new Color(0.3f, 0.3f, 0.3f);
        if (GUILayout.Button("\U0001f3d8\nCrea Blocco", modeButtonStyle, GUILayout.Width(90), GUILayout.Height(50)))
            cityManager.SetMode(CityManager.BuildMode.CreateBlock);
        GUI.backgroundColor = Color.white;

        EditorGUILayout.Space(6);
        DrawSubHeader("AZIONI");
        if (DrawActionButton("Flatten Terrain sotto i Blocchi"))
            FlattenTerrainUnderBlocks();

        EditorGUILayout.Space(6);
        bool dummyBlockUiState = true;
        CityBlockEditor.DrawBlockEditorUI(cityManager, ref dummyBlockUiState);
    }

    // ── ZONE / LOTTI ───────────────────────────────────────────

    private void DrawZoningSection()
    {
        DrawSubHeader("MODALITA");
        CityManager.BuildMode currentMode = cityManager.GetCurrentMode();
        GUI.backgroundColor = currentMode == CityManager.BuildMode.AssignZoning ? ColZoning : new Color(0.3f, 0.3f, 0.3f);
        if (GUILayout.Button("\U0001f7e9\nAssegna Zoning", modeButtonStyle, GUILayout.Width(110), GUILayout.Height(50)))
            cityManager.SetMode(CityManager.BuildMode.AssignZoning);
        GUI.backgroundColor = Color.white;

        EditorGUILayout.Space(6);
        CityZoningEditor.DrawZoningEditorUI(cityManager);
        CityZoningEditor.DrawZoningStats(cityData);

        EditorGUILayout.Space(6);
        DrawSubHeader("LOTTI");
        EditorGUILayout.BeginHorizontal();
        EditorGUI.BeginChangeCheck();
        int newLayoutSeed = EditorGUILayout.IntField(
            new GUIContent("Seed layout", "Seed globale dei lotti. Ogni blocco ne deriva il proprio dalla sua posizione."),
            cityData.lotLayoutSeed);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(cityData, "Set Lot Layout Seed");
            cityData.lotLayoutSeed = newLayoutSeed;
            EditorUtility.SetDirty(cityData);
        }
        if (GUILayout.Button(new GUIContent("🎲", "Nuovo seed casuale"), GUILayout.Width(28f)))
        {
            Undo.RecordObject(cityData, "Randomize Lot Layout Seed");
            cityData.lotLayoutSeed = UnityEngine.Random.Range(int.MinValue, int.MaxValue);
            EditorUtility.SetDirty(cityData);
        }
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.LabelField(
            "I blocchi bloccati vengono saltati. Varianti e blocco per singolo blocco: pannello del blocco selezionato.",
            EditorStyles.wordWrappedMiniLabel);
        if (DrawActionButton("Genera Lotti per tutti i Blocchi", ColZoning * 0.7f))
            GenerateAllLots();
        if (DrawActionButton("Flatten Terrain sotto i Lotti"))
            FlattenTerrainUnderLots();

        EditorGUILayout.BeginHorizontal();
        if (DrawActionButton("Cancella tutti i Lotti", ColTools * 0.7f))
        {
            Undo.RecordObject(cityData, "Cancella Tutti i Lotti");
            int removedLots = cityManager.ClearAllLots();
            EditorUtility.SetDirty(cityData);
            SceneView.RepaintAll();
            EditorUtility.DisplayDialog("Cancella Lotti", "Lotti rimossi: " + removedLots, "OK");
        }
        int selectedBlockID = cityManager.GetSelectedBlockID();
        using (new EditorGUI.DisabledScope(selectedBlockID < 0 || cityData.GetBlock(selectedBlockID) == null))
        {
            if (DrawActionButton("Cancella Lotti Blocco Selezionato", ColTools * 0.7f))
            {
                Undo.RecordObject(cityData, "Cancella Lotti Blocco");
                int removedLots = cityManager.ClearLotsForBlock(selectedBlockID);
                EditorUtility.SetDirty(cityData);
                SceneView.RepaintAll();
                EditorUtility.DisplayDialog("Cancella Lotti", "Lotti rimossi dal blocco " + selectedBlockID + ": " + removedLots, "OK");
            }
        }
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Lotti totali: " + cityData.lots.Count, EditorStyles.miniLabel);
    }

    // ── EDIFICI ────────────────────────────────────────────────

    private void DrawBuildingsSection()
    {
        EditorGUILayout.HelpBox("Usa i prefab configurati in ZoneType. Ogni prefab dovrebbe avere il componente CityBuilderPrefab per il calcolo footprint.", MessageType.Info);
        EditorGUILayout.Space(4);

        DrawSubHeader("SPAWN");
        if (DrawActionButton("\U0001f3db  Spawn Edifici da ZoneType", ColBuildings * 0.8f))
            SpawnBuildingsFromZoneTypes();
        if (DrawActionButton("Cancella Edifici Spawnati", ColTools * 0.7f))
            ClearSpawnedBuildings();

        EditorGUILayout.Space(6);
        DrawSubHeader("SPAZI APERTI");
        OpenSpaceSet openSpaceSet = DrawDetailSet("Parchi e spazi aperti", "Parchi, cortili e lotti liberi.",
            cityManager.GetOpenSpaceSet(), cityManager.GetStyle()?.openSpace, cityManager.SetOpenSpaceSet,
            CityStylePaletteWindow.Category.Parks);
        using (new EditorGUI.DisabledScope(openSpaceSet == null))
        {
            if (DrawActionButton("Genera Spazi Aperti", new Color(0.30f, 0.55f, 0.30f)))
            {
                OpenSpaceHost.Result openSpace = CityGenerationProgress.Run(
                    "Spazi aperti",
                    "Suolo, vialetti, alberi e arredo di parchi e cortili...",
                    () => OpenSpaceHost.Build(cityManager));
                ShowResultDialog("Spazi Aperti", openSpace.ToMultilineString());
                SceneView.RepaintAll();
            }
        }
        if (DrawActionButton("Cancella Spazi Aperti", new Color(0.55f, 0.35f, 0.35f)))
        {
            if (!OpenSpaceHost.Clear(cityManager))
                EditorUtility.DisplayDialog("Spazi Aperti", "Nessuno spazio aperto generato trovato.", "OK");
            SceneView.RepaintAll();
        }

        EditorGUILayout.Space(6);
        DrawSubHeader("TERRAIN LOTTI");
        float ltf = EditorGUILayout.Slider("Falloff Lotti", cityData.lotTerrainFalloff, 0.1f, 10f);
        if (!Mathf.Approximately(ltf, cityData.lotTerrainFalloff))
        {
            Undo.RecordObject(cityData, "Set Lot Terrain Falloff");
            cityData.lotTerrainFalloff = ltf;
            EditorUtility.SetDirty(cityData);
        }
        float lbs = EditorGUILayout.Slider("Blend Strength Lotti", cityData.lotTerrainBlendStrength, 0.05f, 1f);
        if (!Mathf.Approximately(lbs, cityData.lotTerrainBlendStrength))
        {
            Undo.RecordObject(cityData, "Set Lot Terrain Blend Strength");
            cityData.lotTerrainBlendStrength = lbs;
            EditorUtility.SetDirty(cityData);
        }
        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Lotti totali: " + cityData.lots.Count, EditorStyles.miniLabel);
    }

    // ── STRUMENTI ──────────────────────────────────────────────

    private void DrawToolsSection()
    {
        EditorGUILayout.HelpBox("Utilita di manutenzione dati e azioni correttive sul city graph.", MessageType.Info);

        DrawSubHeader("PRESTAZIONI SCENE VIEW");
        EditorGUI.BeginChangeCheck();
        bool showRoads = EditorGUILayout.Toggle("Rete stradale", cityManager.GetShowRoadVisualization());
        bool showBlocks = EditorGUILayout.Toggle("Blocchi", cityManager.GetShowBlockVisualization());
        bool showLots = EditorGUILayout.Toggle("Lotti e volumi edifici", cityManager.GetShowLotVisualization());
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(cityManager, "Change Scene View Visualization");
            cityManager.SetSceneVisualization(showRoads, showBlocks, showLots);
            EditorUtility.SetDirty(cityManager);
            SceneView.RepaintAll();
        }

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Solo strade"))
        {
            Undo.RecordObject(cityManager, "Set Lightweight Scene View");
            cityManager.SetSceneVisualization(true, false, false);
            EditorUtility.SetDirty(cityManager);
            SceneView.RepaintAll();
        }
        if (GUILayout.Button("Mostra tutto"))
        {
            Undo.RecordObject(cityManager, "Show All City Visualizations");
            cityManager.SetSceneVisualization(true, true, true);
            EditorUtility.SetDirty(cityManager);
            SceneView.RepaintAll();
        }
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.HelpBox(
            "Il renderer riduce automaticamente dettagli e distanze nelle città grandi. " +
            "Usa Solo strade mentre modifichi reti molto estese.",
            MessageType.Info);

        EditorGUILayout.Space(8);

        CityConfigEditorToolsRegistry.DrawTools(proceduralConfig, cityManager);

        GUI.backgroundColor = new Color(0.3f, 0.8f, 0.8f);
        if (GUILayout.Button("\U0001f4ca  Esporta Statistiche (Console)", actionButtonStyle, GUILayout.ExpandWidth(true)))
            cityManager.LogStats();
        GUI.backgroundColor = Color.white;

        EditorGUILayout.Space(8);
        DrawSubHeader("PERICOLO");
        GUI.backgroundColor = new Color(0.85f, 0.25f, 0.2f);
        if (GUILayout.Button("\U0001f5d1  Cancella Tutto", actionButtonStyle, GUILayout.ExpandWidth(true)))
        {
            cityManager.ResetCity();
            CityBlockEditor.ClearPreview();
        }
        GUI.backgroundColor = Color.white;
    }

    // ── STATISTICHE ────────────────────────────────────────────

    private void DrawStatsSection()
    {
        DrawSubHeader("DATI CITTA");
        EditorGUILayout.LabelField("Nodi Stradali:      " + cityData.nodes.Count);
        EditorGUILayout.LabelField("Segmenti Stradali:  " + cityData.segments.Count);
        EditorGUILayout.LabelField("Blocchi:            " + cityData.blocks.Count);
        EditorGUILayout.LabelField("Lotti:              " + cityData.lots.Count);
        EditorGUILayout.Space(6);
        float totalArea = 0f;
        foreach (var block in cityData.blocks)
            totalArea += block.GetArea();
        EditorGUILayout.LabelField(string.Format("Area totale blocchi: {0:F2} m", totalArea));
    }

    // ── PROCEDURALE ────────────────────────────────────────────

    private void DrawProceduralGenerationSection()
    {
        CityPluginSettings pluginSettings = CityPluginSettingsEditorUtility.GetOrCreateSettings();
        IReadOnlyList<CityPluginDescriptor> processPlugins = CityPluginRegistry.GetPlugins(CityPluginCategory.Process);

        DrawSubHeader("PLUGIN PROCESS");
        if (processPlugins.Count == 0)
        {
            EditorGUILayout.HelpBox("Nessun plugin process disponibile.", MessageType.Warning);
            return;
        }

        int currentIndex = 0;
        string[] labels = new string[processPlugins.Count];
        for (int i = 0; i < processPlugins.Count; i++)
        {
            labels[i] = processPlugins[i].displayName + " (" + processPlugins[i].id + ")";
            if (string.Equals(processPlugins[i].id, pluginSettings.GetActivePluginId(CityPluginCategory.Process), StringComparison.OrdinalIgnoreCase))
                currentIndex = i;
        }

        int newIndex = EditorGUILayout.Popup("Plugin di Generazione", currentIndex, labels);
        if (newIndex != currentIndex)
        {
            pluginSettings.SetActivePluginId(CityPluginCategory.Process, processPlugins[newIndex].id);
            EditorUtility.SetDirty(pluginSettings);
            AssetDatabase.SaveAssets();
        }

        if (DrawActionButton("Apri Plugin Browser", ColProc * 0.9f))
            CityPluginBrowserWindow.ShowWindow();

        ICityProcessPlugin process = CityPluginRegistry.Create<ICityProcessPlugin>(
            CityPluginCategory.Process,
            pluginSettings.GetActivePluginId(CityPluginCategory.Process));
        ICityProcessPluginEditorUI processUi = process as ICityProcessPluginEditorUI;
        ICityProcessCapabilities capabilityProvider = process as ICityProcessCapabilities;
        CityProcessCapabilities capabilities = capabilityProvider != null
            ? capabilityProvider.Capabilities
            : CityProcessCapabilities.All;

        DrawSubHeader("CONFIGURAZIONE PLUGIN");
        if (processUi == null)
        {
            EditorGUILayout.HelpBox("Il plugin process attivo non espone una UI custom di configurazione.", MessageType.Info);
        }
        else
        {
            Type cfgType = processUi.ConfigurationType;
            if (!typeof(CityConfig).IsAssignableFrom(cfgType))
            {
                EditorGUILayout.HelpBox(
                    "Il plugin dichiara una configurazione che non deriva da CityConfig.",
                    MessageType.Error);
                return;
            }
            string cfgLabel = string.IsNullOrWhiteSpace(processUi.ConfigurationLabel) ? "Process Config" : processUi.ConfigurationLabel;

            EditorGUI.BeginChangeCheck();
            CityConfig newConfig = (CityConfig)EditorGUILayout.ObjectField(
                cfgLabel,
                proceduralConfig,
                cfgType,
                false);
            if (EditorGUI.EndChangeCheck())
            {
                proceduralConfig = newConfig;
                Undo.RecordObject(cityManager, "Set City Config");
                cityManager.SetCityConfig(newConfig);
                EditorUtility.SetDirty(cityManager);
            }

            if (proceduralConfig == null)
            {
                EditorGUILayout.HelpBox("Assegna un asset di configurazione oppure creane uno nuovo.", MessageType.Warning);
                if (DrawActionButton("Crea Configurazione", ColProc * 0.8f))
                {
                    proceduralConfig = processUi.CreateDefaultConfigurationAsset();
                    Undo.RecordObject(cityManager, "Set City Config");
                    cityManager.SetCityConfig(proceduralConfig);
                    EditorUtility.SetDirty(cityManager);
                }
                return;
            }

            if (!cfgType.IsInstanceOfType(proceduralConfig))
            {
                EditorGUILayout.HelpBox("La configurazione assegnata non è compatibile con il plugin selezionato.", MessageType.Error);
                return;
            }

            processUi.DrawConfigurationGUI(proceduralConfig);
        }

        DrawSubHeader("PLUGIN ATTIVI");
        foreach (CityPluginCategory category in Enum.GetValues(typeof(CityPluginCategory)))
        {
            EditorGUILayout.LabelField(
                ObjectNames.NicifyVariableName(category.ToString()),
                pluginSettings.GetActivePluginId(category),
                EditorStyles.miniLabel);
        }

        if (_isGenerating)
        {
            EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(GUILayout.Height(20)), _generationProgress, _generationStatus);
            if (GUILayout.Button("Annulla Generazione", GUILayout.Height(24)))
                StopAsyncGeneration();
            return;
        }

        pipelinePanel.Draw(cityManager, proceduralConfig, capabilities, DrawSubHeader, DrawActionButton);
    }

    // ── Inspector segmento (pannello destro) ───────────────────

    private void DrawSegmentInspectorPanel()
    {
        EditorGUILayout.BeginVertical(GUILayout.Width(220));
        Rect panelRect = EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Width(214), GUILayout.ExpandHeight(true));
        EditorGUI.DrawRect(panelRect, new Color(0.18f, 0.18f, 0.18f));

        CityNode selectedNode = cityData.GetNode(cityManager.GetSelectedNodeID());
        GUILayout.Label(
            selectedNode != null ? "\u2b55  NODO / GIUNZIONE" : "\U0001f6a7  SEGMENTO",
            phaseHeaderStyle);
        Rect lr = GUILayoutUtility.GetRect(0, 2, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(lr, ColPaths);

        inspectorScrollPos = EditorGUILayout.BeginScrollView(inspectorScrollPos, GUILayout.ExpandHeight(true));

        int selectedSegmentID = cityManager.GetSelectedSegmentID();
        CitySegment selectedSegment = cityData.GetSegment(selectedSegmentID);
        if (selectedSegment == null)
        {
            if (selectedNode != null)
            {
                DrawNodeJunctionInspector(selectedNode);
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "Clicca un nodo o un segmento in Idle per modificarne le proprietà.",
                    MessageType.None);
            }
        }
        else
        {
            CityNode nodeA = cityData.GetNode(selectedSegment.nodeA_ID);
            CityNode nodeB = cityData.GetNode(selectedSegment.nodeB_ID);

            EditorGUILayout.LabelField("ID: " + selectedSegment.id, EditorStyles.miniLabel);
            EditorGUILayout.LabelField("Nodi: " + selectedSegment.nodeA_ID + " > " + selectedSegment.nodeB_ID, EditorStyles.miniLabel);
            EditorGUILayout.LabelField("Lunghezza: " + CityRoadGeometry.EstimateLength(cityData, selectedSegment).ToString("F2") + " m", EditorStyles.miniLabel);
            EditorGUILayout.LabelField("Larghezza: " + CityRoadGeometry.GetRoadWidth(cityData, selectedSegment).ToString("F2") + " m", EditorStyles.miniLabel);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Seleziona A", buttonStyle) && nodeA != null)
            {
                cityManager.SetSelectedNodeID(nodeA.id);
                SceneView.RepaintAll();
            }
            if (GUILayout.Button("Seleziona B", buttonStyle) && nodeB != null)
            {
                cityManager.SetSelectedNodeID(nodeB.id);
                SceneView.RepaintAll();
            }
            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button("+ Inserisci punto al centro", actionButtonStyle))
            {
                CitySceneHandle.SplitSegment(cityManager, selectedSegment.id);
                GUIUtility.ExitGUI();
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Profilo:", EditorStyles.boldLabel);
            List<RoadProfile> roadProfiles = RoadProfileEditorUtility.LoadRoadProfiles(cityData);
            string[] profileLabels = new string[roadProfiles.Count + 1];
            profileLabels[0] = "None";
            int selectedProfileIndex = 0;
            for (int i = 0; i < roadProfiles.Count; i++)
            {
                profileLabels[i + 1] = RoadProfileEditorUtility.GetRoadProfileDisplayName(roadProfiles[i]);
                if (selectedSegment.roadProfile == roadProfiles[i])
                    selectedProfileIndex = i + 1;
            }
            int newProfileIndex = EditorGUILayout.Popup(selectedProfileIndex, profileLabels);
            RoadProfile newProfile = newProfileIndex > 0 ? roadProfiles[newProfileIndex - 1] : null;
            if (newProfile != selectedSegment.roadProfile)
            {
                Undo.RecordObject(cityData, "Set Segment Road Profile");
                cityManager.SetSegmentRoadProfile(selectedSegment.id, newProfile);
                EditorUtility.SetDirty(cityData);
            }

            EditorGUILayout.Space(2);
            CitySegmentGeometryType newGeomType = (CitySegmentGeometryType)EditorGUILayout.EnumPopup("Geometria", selectedSegment.geometryType);
            if (newGeomType != selectedSegment.geometryType)
            {
                Undo.RecordObject(cityData, "Set Segment Geometry");
                cityManager.SetSegmentGeometryType(selectedSegment.id, newGeomType);
                EditorUtility.SetDirty(cityData);
                SceneView.RepaintAll();
            }

            if (selectedSegment.geometryType == CitySegmentGeometryType.Bezier)
            {
                if (GUILayout.Button("Reset maniglie Bezier", buttonStyle))
                {
                    Undo.RecordObject(cityData, "Reset Segment Curve Handles");
                    cityManager.ResetSegmentBezierHandles(selectedSegment.id);
                    EditorUtility.SetDirty(cityData);
                    SceneView.RepaintAll();
                }
                if (nodeA != null) EditorGUILayout.Vector3Field("CP A", selectedSegment.controlPointA);
                if (nodeB != null) EditorGUILayout.Vector3Field("CP B", selectedSegment.controlPointB);
            }
            else
            {
                EditorGUILayout.HelpBox("Converti in Bezier per modificare le maniglie in Scene View.", MessageType.Info);
            }

            EditorGUILayout.Space(8);
            GUI.backgroundColor = new Color(1f, 0.45f, 0.4f);
            if (GUILayout.Button("Elimina segmento...", buttonStyle))
            {
                if (CitySceneHandle.DeleteSegmentWithConfirmation(cityManager, selectedSegment.id))
                {
                    GUIUtility.ExitGUI();
                }
            }
            GUI.backgroundColor = Color.white;
        }

        EditorGUILayout.EndScrollView();
        EditorGUILayout.EndVertical();
        EditorGUILayout.EndVertical();
    }

    private void DrawNodeJunctionInspector(CityNode node)
    {
        EditorGUILayout.LabelField("ID: " + node.id, EditorStyles.miniLabel);
        int connections = node.connectedSegmentIDs != null ? node.connectedSegmentIDs.Count : 0;
        EditorGUILayout.LabelField("Strade collegate: " + connections, EditorStyles.miniLabel);

        Vector3 newPosition = EditorGUILayout.Vector3Field("Posizione", node.position);
        if (newPosition != node.position)
        {
            Undo.RecordObject(cityData, "Move City Node");
            node.position = newPosition;
            EditorUtility.SetDirty(cityData);
            SceneView.RepaintAll();
        }

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Sposta in scena", buttonStyle))
        {
            cityManager.SetMode(CityManager.BuildMode.Idle);
            SceneView.RepaintAll();
        }
        if (GUILayout.Button("Connetti da qui", buttonStyle))
        {
            cityManager.SetMode(CityManager.BuildMode.ConnectNodes);
            SceneView.RepaintAll();
        }
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.Space(5);

        EditorGUI.BeginChangeCheck();
        CityJunctionType junctionType = (CityJunctionType)EditorGUILayout.EnumPopup(
            new GUIContent(
                "Tipo",
                "Standard usa una giunzione piena. Roundabout genera un anello. Auto genera un anello con almeno tre strade."),
            node.junctionType);

        CityRoundaboutSettings current = node.roundabout ?? new CityRoundaboutSettings();
        float islandRadius = current.islandRadius;
        float carriagewayWidth = current.carriagewayWidth;
        int resolution = current.resolution;
        Material islandMaterial = current.islandMaterial;
        bool generateIsland = current.generateIsland;

        if (junctionType != CityJunctionType.Standard)
        {
            EditorGUILayout.Space(5);
            EditorGUILayout.LabelField("Rotonda", EditorStyles.boldLabel);
            islandRadius = EditorGUILayout.FloatField(
                new GUIContent("Raggio isola", "Raggio libero al centro della rotonda."),
                islandRadius);
            carriagewayWidth = EditorGUILayout.FloatField(
                new GUIContent("Carreggiata", "Larghezza dell'anello percorribile."),
                carriagewayWidth);
            resolution = EditorGUILayout.IntSlider("Risoluzione", resolution, 12, 96);
            EditorGUILayout.HelpBox(
                "Il materiale dell'anello viene ricavato dal Road Profile della strada principale collegata.",
                MessageType.None);
            generateIsland = EditorGUILayout.Toggle("Genera isola", generateIsland);
            if (generateIsland)
                islandMaterial = RoundaboutIslandField(cityManager.GetStyle(), islandMaterial);

            float outerRadius = Mathf.Max(1f, islandRadius) + Mathf.Max(2f, carriagewayWidth);
            EditorGUILayout.LabelField(
                "Raggio esterno: " + outerRadius.ToString("F2") + " m",
                EditorStyles.miniLabel);
            if (connections < 3)
            {
                EditorGUILayout.HelpBox(
                    "Servono almeno 3 strade collegate. Finché il nodo non le possiede verrà generata una giunzione standard.",
                    MessageType.Warning);
            }
        }

        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(cityData, "Edit Road Junction");
            node.junctionType = junctionType;
            if (node.roundabout == null)
            {
                node.roundabout = new CityRoundaboutSettings();
            }
            node.roundabout.islandRadius = Mathf.Max(1f, islandRadius);
            node.roundabout.carriagewayWidth = Mathf.Max(2f, carriagewayWidth);
            node.roundabout.resolution = Mathf.Clamp(resolution, 12, 96);
            node.roundabout.islandMaterial = islandMaterial;
            node.roundabout.generateIsland = generateIsland;
            EditorUtility.SetDirty(cityData);
            SceneView.RepaintAll();
        }

        if (node.junctionType == CityJunctionType.Standard)
        {
            EditorGUILayout.HelpBox(
                "Seleziona Roundabout per forzare una rotonda, oppure Auto per attivarla automaticamente quando il nodo ha almeno tre strade.",
                MessageType.Info);
        }

        EditorGUILayout.Space(8);
        GUI.backgroundColor = new Color(1f, 0.45f, 0.4f);
        if (GUILayout.Button("Elimina punto...", buttonStyle))
        {
            if (CitySceneHandle.DeleteNodeWithConfirmation(cityManager, node.id))
            {
                GUIUtility.ExitGUI();
            }
        }
        GUI.backgroundColor = Color.white;
    }

    // ── Helper methods ─────────────────────────────────────────

    private string GetModeDisplayLabel(CityManager.BuildMode mode)
    {
        switch (mode)
        {
            case CityManager.BuildMode.Idle:          return "Seleziona/Sposta Nodi";
            case CityManager.BuildMode.AddNodes:       return "Aggiungi/Modifica Nodi";
            case CityManager.BuildMode.ConnectNodes:   return "Connetti Nodi";
            case CityManager.BuildMode.CreateBlock:    return "Crea Blocco";
            case CityManager.BuildMode.AssignZoning:   return "Assegna Zoning";
            default:                                   return mode.ToString();
        }
    }

    private void FindCityManager()
    {
        SetActiveCityManager(CityManagerSceneUtility.Find());
    }

    private void SetActiveCityManager(CityManager manager)
    {
        cityManager = manager;
        cityData = manager != null ? manager.GetCityData() : null;
        proceduralConfig = manager != null ? manager.GetCityConfig() : null;
        _cachedRoadProfiles = null;
        _cachedProfileNames = null;
        CityPalette palette = cityData != null ? cityData.GetPalette() : null;
        if (CitySceneHandle.ActiveDrawingProfile != null &&
            (palette == null || !palette.Contains(CitySceneHandle.ActiveDrawingProfile)))
        {
            CitySceneHandle.ActiveDrawingProfile = null;
        }
        CitySceneHandle.SetActiveManager(manager);
        Repaint();
    }

    /// <summary>
    /// Materiale dell'isola: con uno stile viene dalla tavolozza (Strade › Suolo e rotonde) e qui si vede soltanto;
    /// le città senza stile lo scelgono per nodo.
    /// </summary>
    internal static Material RoundaboutIslandField(CityStyle style, Material nodeMaterial)
    {
        if (style == null)
            return (Material)EditorGUILayout.ObjectField("Materiale isola", nodeMaterial, typeof(Material), false);
        EditorGUILayout.BeginHorizontal();
        Material material = style.roundaboutIslandMaterial;
        EditorGUILayout.LabelField(new GUIContent("Materiale isola", "Uguale per tutte le rotonde dello stile: si cambia nella tavolozza."),
            new GUIContent(material != null ? material.name + "  (dallo stile)" : "nessuno nello stile"));
        if (GUILayout.Button("Tavolozza…", GUILayout.Width(90)))
            CityStylePaletteWindow.Open(style, CityStylePaletteWindow.Category.Roads);
        EditorGUILayout.EndHorizontal();
        return nodeMaterial;
    }

    private void DrawPluginPanels()
    {
        IReadOnlyList<ICityBuilderPanelExtension> panels = CityEditorExtensionRegistry.PanelExtensions;
        for (int i = 0; i < panels.Count; i++)
        {
            EditorGUILayout.Space(8);
            DrawSubHeader(panels[i].Title);
            panels[i].DrawPanel(cityManager);
        }
    }

    private void DrawConfigSection()
    {
        DrawSubHeader("PALETTE DELLA CITTÀ");
        CityPalette currentPalette = cityData.GetPalette();
        EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
        EditorGUI.BeginChangeCheck();
        CityPalette newPalette = (CityPalette)EditorGUILayout.ObjectField(
            "Palette città", currentPalette, typeof(CityPalette), false);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(cityData, "Set City Palette");
            cityData.SetPalette(newPalette);
            EditorUtility.SetDirty(cityData);
            InvalidatePaletteCache();
            currentPalette = newPalette;
        }

        if (currentPalette == null)
        {
            if (GUILayout.Button("Crea", GUILayout.Width(54f)))
            {
                CityPalette created = CityManagerSceneUtility.CreatePaletteForData(cityData, cityManager.name);
                AssetDatabase.SaveAssets();
                InvalidatePaletteCache();
                EditorGUIUtility.PingObject(created);
            }
        }
        else if (GUILayout.Button("Modifica", GUILayout.Width(64f)))
        {
            Selection.activeObject = currentPalette;
            EditorGUIUtility.PingObject(currentPalette);
        }
        EditorGUILayout.EndHorizontal();

        if (cityData.GetPalette() == null)
        {
            EditorGUILayout.HelpBox(
                "Crea o assegna una City Palette per definire quali zone e profili stradali appartengono a questa città.",
                MessageType.Warning);
            return;
        }

        currentPalette = cityData.GetPalette();
        if (currentPalette is CityStyle paletteStyle)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField($"Stile '{paletteStyle.name}': {paletteStyle.ZoneTypes.Count} zone, " +
                                       $"{paletteStyle.RoadProfiles.Count} tipi di strada. Si modificano nella tavolozza.",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Zone ed edifici")) CityStylePaletteWindow.Open(paletteStyle, CityStylePaletteWindow.Category.Buildings);
            if (GUILayout.Button("Tipi di strada")) CityStylePaletteWindow.Open(paletteStyle, CityStylePaletteWindow.Category.Sections);
            if (GUILayout.Button("Regole delle zone")) CityStylePaletteWindow.Open(paletteStyle, CityStylePaletteWindow.Category.Zoning);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
            return;
        }
        EditorGUILayout.HelpBox(
            "Gli strumenti del City Builder mostreranno esclusivamente gli elementi configurati qui.",
            MessageType.Info);

        SerializedObject paletteObject = new SerializedObject(currentPalette);
        paletteObject.Update();
        SerializedProperty zonesProperty = paletteObject.FindProperty("zoneTypes");
        SerializedProperty profilesProperty = paletteObject.FindProperty("roadProfiles");
        SerializedProperty defaultProfileProperty = paletteObject.FindProperty("defaultRoadProfile");

        EditorGUI.BeginChangeCheck();
        DrawSubHeader("ZONE DISPONIBILI");
        EditorGUILayout.PropertyField(zonesProperty, new GUIContent("Zone"), true);

        DrawSubHeader("PROFILI STRADALI");
        EditorGUILayout.PropertyField(defaultProfileProperty, new GUIContent("Profilo predefinito"));
        EditorGUILayout.PropertyField(profilesProperty, new GUIContent("Profili disponibili"), true);

        if (EditorGUI.EndChangeCheck())
        {
            paletteObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(currentPalette);
            InvalidatePaletteCache();
        }
        else
        {
            paletteObject.ApplyModifiedProperties();
        }

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField(
            $"Contenuto palette: {currentPalette.ZoneTypes.Count} zone, {currentPalette.RoadProfiles.Count} profili stradali",
            EditorStyles.miniLabel);
    }

    private void InvalidatePaletteCache()
    {
        _cachedRoadProfiles = null;
        _cachedProfileNames = null;
        CityPalette palette = cityData != null ? cityData.GetPalette() : null;
        if (CitySceneHandle.ActiveDrawingProfile != null &&
            (palette == null || !palette.Contains(CitySceneHandle.ActiveDrawingProfile)))
        {
            CitySceneHandle.ActiveDrawingProfile = null;
        }
        Repaint();
        SceneView.RepaintAll();
    }

    private void CreateCityManager()
    {
        string assetPath = CityManagerSceneUtility.AskCityDataAssetPath("New City");
        if (string.IsNullOrEmpty(assetPath))
        {
            return;
        }

        string cityName = CityManagerSceneUtility.GetCityNameFromAssetPath(assetPath);
        CityManager manager = CityManagerSceneUtility.Create(cityName, assetPath);
        if (manager == null)
        {
            return;
        }

        SetActiveCityManager(manager);
        Selection.activeGameObject = manager.gameObject;
        EditorGUIUtility.PingObject(manager.GetCityData());
        SceneView.lastActiveSceneView?.FrameSelected();
    }

    private void CreateAndAssignCityData(CityManager manager)
    {
        if (manager == null)
        {
            return;
        }

        string assetPath = CityManagerSceneUtility.AskCityDataAssetPath(manager.name);
        if (string.IsNullOrEmpty(assetPath))
        {
            return;
        }

        string cityName = CityManagerSceneUtility.GetCityNameFromAssetPath(assetPath);
        CityData data = CityManagerSceneUtility.CreateAndAssignData(manager, cityName, assetPath);
        if (data == null)
        {
            return;
        }

        manager.name = cityName;
        SetActiveCityManager(manager);
        EditorGUIUtility.PingObject(data);
        Repaint();
    }

    private void GenerateAllLots()
    {
        if (cityData.blocks.Count == 0)
        {
            EditorUtility.DisplayDialog("Info", "Nessun blocco disponibile!", "OK");
            return;
        }
        int lotCount = RunLotGeneration();
        Debug.Log("[CityBuilderWindow] Generati " + lotCount + " lotti!");
        // Città già costruita: senza edifici nuovi i lotti nuovi (e il seed cambiato) non si vedrebbero.
        string rebuilt = CityBuildRunner.RebuildAfterLotsChanged(cityManager, null);
        EditorUtility.DisplayDialog("Successo", "Generati " + lotCount + " lotti!" +
            (rebuilt != null ? "\n\nEdifici e parchi ricostruiti:\n" + rebuilt : string.Empty), "OK");
    }

    private int RunLotGeneration()
    {
        return CityGenerationPipelineHost.GenerateLots(cityManager, proceduralConfig);
    }

    private void SpawnBuildingsFromZoneTypes()
    {
        int choice = EditorUtility.DisplayDialogComplex(
            "Spawn Edifici",
            "Come vuoi gestire gli edifici gia spawnati?",
            "Cancella precedenti e spawn",
            "Mantieni esistenti e spawn",
            "Annulla");
        if (choice == 2) return;
        CityBuildingSpawner.ExistingBuildingsHandling handling =
            choice == 0
                ? CityBuildingSpawner.ExistingBuildingsHandling.ClearExisting
                : CityBuildingSpawner.ExistingBuildingsHandling.KeepExisting;
        CityBuildingSpawner.SpawnReport report = CityGenerationProgress.Run(
            "Generazione edifici",
            "Posizionamento degli edifici sui lotti...",
            () => CityBuildingSpawner.SpawnBuildings(cityManager, handling));
        SceneView.RepaintAll();
        ShowResultDialog("Spawn Edifici", report.ToMultilineString());
    }

    private void ClearSpawnedBuildings()
    {
        int removedCount = CityBuildingSpawner.ClearSpawnedBuildings();
        SceneView.RepaintAll();
        EditorUtility.DisplayDialog("Cancella Edifici Spawnati", "Oggetti rimossi: " + removedCount, "OK");
    }

    private void FlattenTerrainUnderLots()
    {
        CityBuildingSpawner.TerrainFlattenReport report = CityBuildingSpawner.FlattenTerrainUnderLots(cityManager);
        SceneView.RepaintAll();
        ShowResultDialog("Flatten Terrain Under Lots", report.ToMultilineString());
    }

    private void FlattenTerrainUnderRoads()
    {
        CityBuildingSpawner.RoadFlattenReport report = CityBuildingSpawner.FlattenTerrainUnderRoads(cityManager);
        SceneView.RepaintAll();
        ShowResultDialog("Flatten Terrain Under Roads", report.ToMultilineString());
    }

    private void FlattenTerrainUnderBlocks()
    {
        CityBuildingSpawner.BlockFlattenReport report = CityBuildingSpawner.FlattenTerrainUnderBlocksConsolidated(cityManager);
        SceneView.RepaintAll();
        ShowResultDialog("Flatten Terrain - Blocchi & Lotti (Consolidato)", report.ToMultilineString());
    }

    /// <summary>
    /// L'arredo vive sui marciapiedi: se nessun profilo della città li ha, propone di
    /// aggiungerli ai profili usati e rigenera prima le mesh stradali.
    /// </summary>
    private void GenerateStreetFurniture()
    {
        string prefix = string.Empty;
        if (!StreetFurnitureHost.HasSidewalks(cityManager))
        {
            List<RoadProfile> profiles = StreetFurnitureHost.GetUsedProfiles(cityManager);
            var names = new List<string>();
            foreach (RoadProfile profile in profiles) names.Add(profile.GetDisplayName());
            bool add = EditorUtility.DisplayDialog(
                "Arredo urbano",
                "Le strade di questa città non hanno marciapiedi (sidewalkWidth = 0 nei profili " +
                string.Join(", ", names) + "), quindi l'arredo non ha dove essere piazzato.\n\n" +
                "Aggiungere marciapiedi e segnaletica a questi profili? (strade principali 4 m, locali 3 m, " +
                "vicoli e autostrade senza). Le mesh stradali verranno rigenerate; l'operazione si può annullare.\n\n" +
                "Nota: i lotti arretrano del marciapiede alla prossima rigenerazione degli isolati.",
                "Aggiungi marciapiedi e genera", "Annulla");
            if (!add) return;
            int changed = CityBuilderMenu.AddDefaultSidewalks(profiles);
            RoadMeshBuildResult roads = CityGenerationProgress.Run(
                "Generazione mesh stradali",
                "Costruzione di carreggiate, marciapiedi e segnaletica...",
                () => CityRoadMeshGenerationHost.Build(cityManager));
            prefix = "Profili aggiornati: " + changed + "\n" + roads.ToMultilineString() + "\n\n";
        }

        StreetFurnitureHost.Result furniture = CityGenerationProgress.Run(
            "Arredo urbano",
            "Piazzamento dell'arredo lungo i marciapiedi...",
            () => StreetFurnitureHost.Build(cityManager));
        ShowResultDialog("Arredo Urbano", prefix + furniture.ToMultilineString());
        SceneView.RepaintAll();
    }

    private static void ShowResultDialog(string title, string message)
    {
        string safeTitle = string.IsNullOrWhiteSpace(title) ? "City Builder" : title;
        string safeMessage = string.IsNullOrWhiteSpace(message)
            ? "Operazione completata. Nessun dettaglio aggiuntivo disponibile."
            : message;
        EditorUtility.DisplayDialog(safeTitle, safeMessage, "OK");
    }
}

}
