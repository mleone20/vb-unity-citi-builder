using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Config;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Plugins;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Sezione "Procedurale" della finestra: pipeline passo per passo (stato, tempi,
/// conteggi, riesecuzione da un passo), anteprima dal vivo e controlli di
/// qualità cliccabili.
/// </summary>
[Serializable]
public class CityPipelinePanel
{
    private const double PollInterval = 0.25;
    private const double PreviewDelay = 0.3;

    [SerializeField] private CityPipelineSession session = new CityPipelineSession();
    [SerializeField] private bool livePreview;
    [SerializeField] private bool previewIncludeLots;
    [SerializeField] private bool hideCityDuringPreview = true;
    [SerializeField] private bool visibilitySaved;
    [SerializeField] private bool savedShowRoads = true;
    [SerializeField] private bool savedShowBlocks = true;
    [SerializeField] private bool savedShowLots = true;
    [SerializeField] private string lastSummary;

    [NonSerialized] private EditorWindow owner;
    [NonSerialized] private CityManager manager;
    [NonSerialized] private CityConfig config;
    [NonSerialized] private CityLivePreview preview;
    [NonSerialized] private bool monolithic;
    [NonSerialized] private string syncKey;
    [NonSerialized] private CityConfig syncedConfig;
    [NonSerialized] private double nextPollTime;
    [NonSerialized] private double previewDueTime = -1;
    [NonSerialized] private int previewRequestHash;
    [NonSerialized] private readonly Dictionary<int, int> issueCursor = new Dictionary<int, int>();
    [NonSerialized] private GUIStyle statusStyle;

    public void Enable(EditorWindow window)
    {
        owner = window;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        SceneView.duringSceneGui -= OnSceneGUI;
        SceneView.duringSceneGui += OnSceneGUI;
    }

    public void Disable()
    {
        EditorApplication.update -= Tick;
        SceneView.duringSceneGui -= OnSceneGUI;
        DisposePreview();
    }

    // ── GUI ──────────────────────────────────────────────────────────────────

    public void Draw(
        CityManager cityManager,
        CityConfig processConfig,
        CityProcessCapabilities capabilities,
        Action<string> drawSubHeader,
        Func<string, Color?, bool> drawActionButton)
    {
        if (cityManager != manager)
        {
            DisposePreview();
            issueCursor.Clear();
            syncKey = null;
        }
        manager = cityManager;
        config = processConfig;
        if (manager == null || manager.GetCityData() == null)
        {
            EditorGUILayout.HelpBox("Assegna un CityManager con CityData per usare la pipeline.", MessageType.Info);
            return;
        }

        string key = CityPluginSettingsEditorUtility.GetOrCreateSettings().GetActivePluginId(CityPluginCategory.Process);
        if (key != syncKey || config != syncedConfig)
        {
            syncKey = key;
            syncedConfig = config;
            monolithic = CityPipelineRunner.SyncSession(manager, config, session);
            if (livePreview) RequestPreview(0);
        }

        DrawPipeline(capabilities, drawSubHeader, drawActionButton);
        DrawPreview(drawSubHeader, drawActionButton);
        DrawIssues(drawSubHeader);
    }

    private void DrawPipeline(
        CityProcessCapabilities capabilities,
        Action<string> drawSubHeader,
        Func<string, Color?, bool> drawActionButton)
    {
        drawSubHeader("PIPELINE");
        if (statusStyle == null)
            statusStyle = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fixedWidth = 18f };

        bool canRun = config != null;
        int runFrom = -1;
        int runOnly = -1;
        for (int i = 0; i < session.records.Count; i++)
        {
            CityPipelineStepRecord record = session.records[i];
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                Color previous = GUI.contentColor;
                GUI.contentColor = StatusColor(record.status);
                GUILayout.Label(new GUIContent("●", StatusLabel(record.status)), statusStyle, GUILayout.Width(18f));
                GUI.contentColor = previous;

                bool hasDetails = (record.warnings != null && record.warnings.Count > 0) || !string.IsNullOrEmpty(record.error);
                string title = (i + 1) + ". " + record.displayName;
                if (hasDetails)
                    record.expanded = EditorGUILayout.Foldout(record.expanded, title, true);
                else
                    GUILayout.Label(title, GUILayout.MinWidth(120f));

                GUILayout.FlexibleSpace();
                if (record.status != CityPipelineStepStatus.NotRun)
                {
                    GUILayout.Label(Counts(record), EditorStyles.miniLabel);
                    GUILayout.Label(record.durationMs.ToString("F0") + " ms", EditorStyles.miniLabel, GUILayout.Width(56f));
                }
                using (new EditorGUI.DisabledScope(!canRun))
                {
                    if (GUILayout.Button(new GUIContent("▶ da qui", "Esegue questo passo e tutti i successivi."),
                            EditorStyles.miniButtonLeft, GUILayout.Width(62f))) runFrom = i;
                    if (GUILayout.Button(new GUIContent("solo", "Esegue solo questo passo; i successivi diventano da rifare."),
                            EditorStyles.miniButtonRight, GUILayout.Width(40f))) runOnly = i;
                }
            }
            if (record.expanded)
            {
                EditorGUI.indentLevel++;
                if (!string.IsNullOrEmpty(record.error))
                    EditorGUILayout.HelpBox(record.error, MessageType.Error);
                if (record.warnings != null)
                    for (int w = 0; w < record.warnings.Count; w++)
                        EditorGUILayout.LabelField("• " + record.warnings[w], EditorStyles.wordWrappedMiniLabel);
                EditorGUI.indentLevel--;
            }
        }

        EditorGUILayout.Space(4);
        bool fullAllowed = canRun && (capabilities & CityProcessCapabilities.FullGeneration) != 0;
        using (new EditorGUI.DisabledScope(!fullAllowed))
        {
            if (drawActionButton("▶  ESEGUI TUTTA LA PIPELINE", new Color(0.3f, 0.85f, 0.5f))) runFrom = 0;
        }
        if (!canRun)
            EditorGUILayout.HelpBox("Assegna la configurazione richiesta dal plugin per eseguire la pipeline.", MessageType.None);

        if (!string.IsNullOrEmpty(lastSummary))
            EditorGUILayout.HelpBox(lastSummary, MessageType.Info);

        // Le esecuzioni partono dopo il layout per non interrompere l'OnGUI corrente.
        if (runFrom >= 0) Execute(runFrom, -1);
        else if (runOnly >= 0) Execute(runOnly, runOnly);
    }

    private void Execute(int from, int to)
    {
        if (from == 0 && manager.GetCityData().nodes.Count > 0 &&
            !EditorUtility.DisplayDialog("Pipeline città",
                "Il primo passo aggiunge nodi e segmenti alla rete stradale esistente. Continuare?",
                "Esegui", "Annulla"))
        {
            GUIUtility.ExitGUI();
            return;
        }

        CityGenerationReport report = CityPipelineRunner.Run(manager, config, session, from, to);
        lastSummary = report.ToMultilineString();
        owner?.Repaint();
        GUIUtility.ExitGUI();
    }

    private void DrawPreview(Action<string> drawSubHeader, Func<string, Color?, bool> drawActionButton)
    {
        drawSubHeader("ANTEPRIMA DAL VIVO");
        if (monolithic)
        {
            EditorGUILayout.HelpBox(
                "Il plugin process attivo non dichiara i suoi passi (ICityPipelineContributor): anteprima non disponibile.",
                MessageType.Info);
            return;
        }

        EditorGUI.BeginChangeCheck();
        bool live = EditorGUILayout.ToggleLeft(
            new GUIContent("Anteprima dal vivo",
                "Rigenera strade, isolati e zoning in una città temporanea a ogni modifica della configurazione."),
            livePreview);
        bool lots = EditorGUILayout.ToggleLeft("Includi i lotti (più lento)", previewIncludeLots);
        bool hide = EditorGUILayout.ToggleLeft("Nascondi la città attuale durante l'anteprima", hideCityDuringPreview);
        if (EditorGUI.EndChangeCheck())
        {
            bool lotsChanged = lots != previewIncludeLots;
            previewIncludeLots = lots;
            hideCityDuringPreview = hide;
            if (live != livePreview)
            {
                livePreview = live;
                if (live) RequestPreview(0); else DisposePreview();
            }
            else if (lotsChanged && livePreview)
            {
                RequestPreview(0);
            }
            UpdateCityVisibility();
        }

        if (!livePreview) return;
        if (preview != null && preview.HasResult)
            EditorGUILayout.LabelField("Anteprima: " + preview.Summary, EditorStyles.miniBoldLabel);
        else
            EditorGUILayout.LabelField(previewDueTime > 0 ? "Generazione anteprima..." : "Nessuna anteprima.", EditorStyles.miniLabel);
        if (preview != null && !string.IsNullOrEmpty(preview.Error))
            EditorGUILayout.HelpBox(preview.Error, MessageType.Warning);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Aggiorna ora")) RequestPreview(0);
            using (new EditorGUI.DisabledScope(preview == null || !preview.HasResult || preview.BlocksStepIndex < 0 || config == null))
            {
                if (GUILayout.Button(new GUIContent("Applica alla città",
                        "Sostituisce la rete stradale con quella dell'anteprima e riesegue isolati, zoning e lotti.")))
                {
                    ApplyPreview();
                }
            }
            if (GUILayout.Button("Chiudi"))
            {
                livePreview = false;
                DisposePreview();
            }
        }
    }

    private void ApplyPreview()
    {
        CityData data = manager.GetCityData();
        if (!EditorUtility.DisplayDialog("Applica anteprima",
                "La rete stradale di '" + data.name + "' verrà sostituita da quella dell'anteprima; poi verranno " +
                "rieseguiti isolati, zoning e lotti. Gli isolati bloccati nella stessa posizione conservano i lotti.\n\n" +
                "L'operazione si può annullare con Ctrl+Z.",
                "Applica", "Annulla"))
        {
            GUIUtility.ExitGUI();
            return;
        }

        CityData previewData = preview.Data;
        int blocksIndex = preview.BlocksStepIndex;
        CityPipelineRunner.SyncSession(manager, config, session);
        CityGenerationReport report = CityPipelineRunner.Run(manager, config, session, blocksIndex, -1,
            new CityPipelineRunOptions
            {
                undoName = "Apply City Preview",
                beforeSteps = target => target.CopyRoadNetworkFrom(previewData)
            });

        // I passi stradali risultano eseguiti con i tempi dell'anteprima.
        for (int i = 0; i < blocksIndex && i < session.records.Count && i < preview.Session.records.Count; i++)
        {
            CityPipelineStepRecord source = preview.Session.records[i];
            CityPipelineStepRecord target = session.records[i];
            target.status = source.status;
            target.durationMs = source.durationMs;
            target.nodes = source.nodes;
            target.segments = source.segments;
            target.blocks = source.blocks;
            target.lots = source.lots;
            target.warnings = new List<string>(source.warnings);
            target.error = source.error;
        }
        session.configHash = preview.ConfigHash;
        session.configHashValid = true;
        lastSummary = report.ToMultilineString();

        livePreview = false;
        DisposePreview();
        owner?.Repaint();
        GUIUtility.ExitGUI();
    }

    private void DrawIssues(Action<string> drawSubHeader)
    {
        drawSubHeader("CONTROLLI QUALITÀ");
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label(session.hasValidated
                ? (session.issues.Count == 0 ? "Nessun problema rilevato." : session.issues.Count + " tipi di problema")
                : "Non ancora controllato.", EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Ricontrolla", EditorStyles.miniButton, GUILayout.Width(80f)))
            {
                session.issues = CityGenerationValidator.Collect(manager.GetCityData());
                session.hasValidated = true;
                issueCursor.Clear();
            }
        }

        for (int i = 0; i < session.issues.Count; i++)
        {
            CityValidationIssue issue = session.issues[i];
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                GUILayout.Label(EditorGUIUtility.IconContent("console.warnicon.sml"), GUILayout.Width(18f));
                GUILayout.Label(issue.message, EditorStyles.wordWrappedLabel);
                GUILayout.FlexibleSpace();
                issueCursor.TryGetValue(i, out int cursor);
                string label = issue.ids.Count > 1 ? "Mostra " + (cursor % issue.ids.Count + 1) + "/" + issue.ids.Count : "Mostra";
                if (GUILayout.Button(new GUIContent(label, "Seleziona l'elemento e lo inquadra nella Scene View; clic successivi passano al seguente."),
                        EditorStyles.miniButton, GUILayout.Width(84f)))
                {
                    FocusIssue(issue, cursor);
                    issueCursor[i] = cursor + 1;
                }
            }
        }
    }

    private void FocusIssue(CityValidationIssue issue, int cursor)
    {
        if (issue.ids == null || issue.ids.Count == 0) return;
        CityData data = manager.GetCityData();
        int id = issue.ids[cursor % issue.ids.Count];
        Bounds bounds;
        bool found = false;
        bounds = new Bounds();
        switch (issue.kind)
        {
            case CityElementKind.Node:
                CityNode node = data.GetNode(id);
                if (node != null) { bounds = new Bounds(node.position, Vector3.one * 20f); found = true; }
                manager.SetSelectedNodeID(id);
                break;
            case CityElementKind.Segment:
                CitySegment segment = data.GetSegment(id);
                CityNode a = segment != null ? data.GetNode(segment.nodeA_ID) : null;
                CityNode b = segment != null ? data.GetNode(segment.nodeB_ID) : null;
                if (a != null || b != null)
                {
                    bounds = new Bounds(a != null ? a.position : b.position, Vector3.one * 20f);
                    if (a != null && b != null) bounds.Encapsulate(b.position);
                    found = true;
                }
                manager.SetSelectedSegmentID(id);
                break;
            case CityElementKind.Block:
                CityBlock block = data.GetBlock(id);
                if (block != null && block.vertices.Count > 0) { bounds = Encapsulate(block.vertices); found = true; }
                manager.SetSelectedBlockID(id);
                break;
            case CityElementKind.Lot:
                CityLot lot = data.GetLot(id);
                if (lot != null) { bounds = new Bounds(lot.buildingCenter, Vector3.one * 20f); found = true; }
                manager.SetSelectedLotID(id);
                break;
        }

        SceneView view = SceneView.lastActiveSceneView;
        if (found && view != null)
        {
            bounds.Expand(10f);
            view.Frame(bounds, false);
        }
        SceneView.RepaintAll();
    }

    private static Bounds Encapsulate(List<Vector3> points)
    {
        var bounds = new Bounds(points[0], Vector3.zero);
        for (int i = 1; i < points.Count; i++) bounds.Encapsulate(points[i]);
        return bounds;
    }

    // ── Aggiornamento e anteprima ────────────────────────────────────────────

    private void Tick()
    {
        double now = EditorApplication.timeSinceStartup;
        if (now < nextPollTime) return;
        nextPollTime = now + PollInterval;
        if (manager == null || config == null || EditorApplication.isPlayingOrWillChangePlaymode) return;

        int hash = CityPipelineRunner.ComputeConfigHash(config);
        if (session.configHashValid && hash != session.configHash)
        {
            // La configurazione è cambiata: tutto ciò che è stato generato va rifatto.
            session.MarkStaleFrom(0);
            session.configHash = hash;
            owner?.Repaint();
        }

        if (!livePreview || monolithic) return;
        if (hash != previewRequestHash)
        {
            // Ogni nuova modifica sposta in avanti la rigenerazione (debounce).
            previewRequestHash = hash;
            previewDueTime = now + PreviewDelay;
        }
        if (previewDueTime > 0 && now >= previewDueTime)
        {
            previewDueTime = -1;
            RefreshPreview();
        }
    }

    private void RequestPreview(double delay)
    {
        previewRequestHash = CityPipelineRunner.ComputeConfigHash(config);
        previewDueTime = EditorApplication.timeSinceStartup + delay;
        nextPollTime = 0;
    }

    private void RefreshPreview()
    {
        if (!livePreview || manager == null || config == null) return;
        if (preview == null) preview = new CityLivePreview();
        try
        {
            preview.Generate(manager, config, previewIncludeLots);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
        UpdateCityVisibility();
        SceneView.RepaintAll();
        owner?.Repaint();
    }

    private void DisposePreview()
    {
        previewDueTime = -1;
        if (preview != null)
        {
            preview.Dispose();
            preview = null;
        }
        UpdateCityVisibility();
        SceneView.RepaintAll();
    }

    /// <summary>Nasconde i gizmo della città reale mentre l'anteprima è visibile e li ripristina dopo.</summary>
    private void UpdateCityVisibility()
    {
        bool shouldHide = livePreview && hideCityDuringPreview && preview != null && preview.HasResult;
        if (manager == null) return;
        if (shouldHide && !visibilitySaved)
        {
            savedShowRoads = manager.GetShowRoadVisualization();
            savedShowBlocks = manager.GetShowBlockVisualization();
            savedShowLots = manager.GetShowLotVisualization();
            visibilitySaved = true;
            manager.SetSceneVisualization(false, false, false);
        }
        else if (!shouldHide && visibilitySaved)
        {
            manager.SetSceneVisualization(savedShowRoads, savedShowBlocks, savedShowLots);
            visibilitySaved = false;
        }
    }

    private void OnSceneGUI(SceneView view)
    {
        if (!livePreview || preview == null || !preview.HasResult) return;
        preview.Draw();
        Handles.BeginGUI();
        GUI.Label(new Rect(10f, 10f, 420f, 20f), "Anteprima città — " + preview.Summary, EditorStyles.whiteBoldLabel);
        Handles.EndGUI();
    }

    // ── Helper ───────────────────────────────────────────────────────────────

    private static string Counts(CityPipelineStepRecord record)
    {
        return "N " + record.nodes + " · S " + record.segments + " · I " + record.blocks + " · L " + record.lots;
    }

    private static Color StatusColor(CityPipelineStepStatus status)
    {
        switch (status)
        {
            case CityPipelineStepStatus.Done: return new Color(0.35f, 0.85f, 0.4f);
            case CityPipelineStepStatus.Stale: return new Color(0.95f, 0.75f, 0.2f);
            case CityPipelineStepStatus.Skipped: return new Color(0.6f, 0.6f, 0.6f);
            case CityPipelineStepStatus.Failed: return new Color(0.95f, 0.3f, 0.3f);
            default: return new Color(0.4f, 0.4f, 0.4f);
        }
    }

    private static string StatusLabel(CityPipelineStepStatus status)
    {
        switch (status)
        {
            case CityPipelineStepStatus.Done: return "Eseguito";
            case CityPipelineStepStatus.Stale: return "Da rifare: è cambiato qualcosa prima di questo passo";
            case CityPipelineStepStatus.Skipped: return "Saltato";
            case CityPipelineStepStatus.Failed: return "Errore";
            default: return "Non eseguito";
        }
    }
}
}
