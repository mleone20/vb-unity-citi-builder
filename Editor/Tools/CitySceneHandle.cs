using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Config;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Inspectors;
using BSCCityBuilder.Editor.Plugins;

namespace BSCCityBuilder.Editor.Tools
{
/// <summary>
/// Editor script che cattura input dalla Scene View per la modalità City Builder.
/// Gestisce click su nodi, connessioni, e altre interazioni.
/// Si attacca al CityManager e coordina con il BuildMode.
/// </summary>
public class CitySceneHandle
{
    public static bool IsEnabled = false;
    public static bool SnapToGridEnabled = false;
    public static float GridSize = 5f;
    public static RoadProfile ActiveDrawingProfile = null;

    private static CityManager cachedCityManager;
    private static bool isInitialized = false;
    private static int lastAddedNodeID = -1;
    private static readonly Dictionary<int, CityNode> HitTestNodesById =
        new Dictionary<int, CityNode>();
    private static CityData hoverData;
    private static CityNode hoveredNode;
    private static CitySegment hoveredSegment;
    private static float hoveredSegmentT = 0.5f;
    private static Vector2 lastHoverMousePosition = new Vector2(float.NaN, float.NaN);
    private static int lastHoverNodeCount = -1;
    private static int lastHoverSegmentCount = -1;
    private static CityManager.BuildMode lastHoverMode = (CityManager.BuildMode)(-1);

    public static void SetActiveManager(CityManager manager)
    {
        cachedCityManager = manager;
        lastAddedNodeID = -1;
        SceneView.RepaintAll();
    }

    [InitializeOnLoadMethod]
    private static void Initialize()
    {
        if (isInitialized) return;
        isInitialized = true;
        
        // Registra callback per Scene View eventi
        SceneView.duringSceneGui += OnSceneGUIHandler;
        EditorSceneManager.sceneSaved += OnSceneSaved;
    }

    /// <summary>
    /// Callback per OnSceneGUI - attaccata a tutti gli sceneview
    /// </summary>
    private static void OnSceneGUIHandler(SceneView sceneView)
    {
        // Carica il CityManager dalla scena se non già caricato
        if (cachedCityManager == null)
        {
            cachedCityManager = Object.FindAnyObjectByType<CityManager>();
        }

        if (cachedCityManager == null) return;

        // Le anteprime sono output visivi: devono restare visibili anche quando gli
        // input del City Builder sono disattivati (per esempio dopo "Suggerisci Blocchi").
        CityBlockEditor.DrawManualSelectionPreview(cachedCityManager);
        CityBlockEditor.DrawSuggestedBlocksPreview();
        DrawRoundaboutPreviews(cachedCityManager);

        if (!IsEnabled) return;

        CityManager.BuildMode mode = cachedCityManager.GetCurrentMode();

        // Overlay in alto a sinistra della SceneView
        DrawSceneOverlay(sceneView, cachedCityManager, mode);

        UpdateInteractionHoverCache(cachedCityManager, mode);

        // Disegna prima l'handle: così Unity può assegnare il controllo al gizmo.
        DrawSelectedNodeMoveHandle(cachedCityManager);
        DrawSelectedSegmentHandles(cachedCityManager);
        DrawInteractionPreview(cachedCityManager, mode);

        IReadOnlyList<ICitySceneViewExtension> extensions = CityEditorExtensionRegistry.SceneViewExtensions;
        for (int i = 0; i < extensions.Count; i++)
        {
            extensions[i].OnSceneGUI(sceneView, cachedCityManager);
        }

        // Processa eventi keyboard/mouse
        ProcessSceneViewInput(sceneView, cachedCityManager, mode);
    }

    private static void DrawSceneOverlay(
        SceneView sceneView,
        CityManager manager,
        CityManager.BuildMode mode)
    {
        Handles.BeginGUI();
        float availableWidth = sceneView != null ? sceneView.position.width - 24f : 410f;
        float panelWidth = Mathf.Max(220f, Mathf.Min(560f, availableWidth));
        bool compactLayout = panelWidth < 380f;
        float panelHeight = compactLayout ? 230f : 190f;
        var wrappedLabel = new GUIStyle(EditorStyles.label) { wordWrap = true };
        var wrappedMiniLabel = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
        GUILayout.BeginArea(new Rect(8f, 8f, panelWidth, panelHeight), EditorStyles.helpBox);
        GUILayout.Label("CITY BUILDER - PUNTI STRADA", EditorStyles.boldLabel);

        GUILayout.BeginHorizontal();
        DrawOverlayModeButton(
            compactLayout ? "Sposta" : "Seleziona / Sposta",
            CityManager.BuildMode.Idle, mode, manager);
        DrawOverlayModeButton(
            compactLayout ? "+ Punto" : "+ Aggiungi",
            CityManager.BuildMode.AddNodes, mode, manager);
        DrawOverlayModeButton("Connetti", CityManager.BuildMode.ConnectNodes, mode, manager);
        GUILayout.EndHorizontal();

        CityNode selectedNode = manager.GetNode(manager.GetSelectedNodeID());
        CitySegment selectedSegment = manager.GetSegment(manager.GetSelectedSegmentID());
        if (selectedNode != null)
        {
            GUILayout.Label(
                $"Nodo {selectedNode.id} selezionato - trascina le frecce per spostarlo",
                wrappedLabel);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Connetti da qui"))
            {
                manager.SetMode(CityManager.BuildMode.ConnectNodes);
            }
            if (GUILayout.Button("Elimina nodo..."))
            {
                DeleteNodeWithConfirmation(manager, selectedNode.id);
            }
            GUILayout.EndHorizontal();
        }
        else if (selectedSegment != null)
        {
            GUILayout.Label($"Segmento {selectedSegment.id} selezionato", wrappedLabel);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Inserisci punto al centro"))
            {
                SplitSegment(manager, selectedSegment.id, 0.5f);
            }
            if (GUILayout.Button("Elimina segmento..."))
            {
                DeleteSegmentWithConfirmation(manager, selectedSegment.id);
            }
            GUILayout.EndHorizontal();
        }
        else
        {
            GUILayout.Label(GetModeHelp(mode), wrappedLabel);
        }

        GUILayout.Label(
            "Scorciatoie: Shift+click strada = inserisci punto  |  Canc = elimina  |  Esc = annulla",
            wrappedMiniLabel);
        GUILayout.EndArea();
        Handles.EndGUI();
    }

    private static void DrawOverlayModeButton(
        string label,
        CityManager.BuildMode buttonMode,
        CityManager.BuildMode currentMode,
        CityManager manager)
    {
        Color previous = GUI.backgroundColor;
        GUI.backgroundColor = buttonMode == currentMode
            ? new Color(0.25f, 0.75f, 1f)
            : Color.white;
        if (GUILayout.Button(label))
        {
            manager.SetMode(buttonMode);
            SceneView.RepaintAll();
        }
        GUI.backgroundColor = previous;
    }

    private static string GetModeHelp(CityManager.BuildMode mode)
    {
        switch (mode)
        {
            case CityManager.BuildMode.AddNodes:
                return "Click nel terreno: nuovo punto. Shift+click: aggiunge e collega in sequenza.";
            case CityManager.BuildMode.ConnectNodes:
                return "Click sul primo punto, poi sul secondo: crea la strada.";
            default:
                return "Click punto: seleziona/sposta. Click strada: seleziona. Shift+click strada: inserisce un punto.";
        }
    }

    /// <summary>
    /// Elabora input dalla Scene View in base alla modalità attiva
    /// </summary>
    private static void ProcessSceneViewInput(SceneView sceneView, CityManager manager, CityManager.BuildMode mode)
    {
        Event e = Event.current;

        if (e.type == EventType.KeyDown)
        {
            if (e.keyCode == KeyCode.Escape)
            {
                manager.SetMode(CityManager.BuildMode.Idle);
                manager.SetSelectedNodeID(-1);
                manager.SetSelectedSegmentID(-1);
                lastAddedNodeID = -1;
                e.Use();
                SceneView.RepaintAll();
                return;
            }
            if ((e.keyCode == KeyCode.Delete || e.keyCode == KeyCode.Backspace) &&
                mode == CityManager.BuildMode.Idle)
            {
                if (DeleteCurrentSelectionWithConfirmation(manager))
                {
                    e.Use();
                    return;
                }
            }
        }

        // Cast ray dalla mouse position nella Scene View
        if (e.type == EventType.MouseDown && e.button == 0) // Left click
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);

            // CTRL + click su nodo: rimozione rapida in qualsiasi modalità.
            if (e.control)
            {
                bool removed = HandleRemoveNodeClick(ray, manager);
                if (removed)
                {
                    e.Use();
                    return;
                }
            }

            if (mode == CityManager.BuildMode.Idle)
            {
                // Se un handle ha il controllo, non intercettare il click.
                if (GUIUtility.hotControl != 0)
                {
                    return;
                }

                if (e.shift && HandleInsertNodeOnSegmentClick(ray, manager))
                {
                    e.Use();
                    return;
                }

                HandleSelectNodeClick(ray, manager);
                e.Use();
                return;
            }

            if (mode == CityManager.BuildMode.AddNodes)
            {
                HandleAddNodeClick(ray, manager);
                e.Use();
            }
            else if (mode == CityManager.BuildMode.ConnectNodes)
            {
                HandleConnectNodeClick(ray, manager);
                e.Use();
            }
            else if (mode == CityManager.BuildMode.AssignZoning)
            {
                HandleAssignZoningClick(ray, manager);
                e.Use();
            }
            else if (mode == CityManager.BuildMode.CreateBlock)
            {
                HandleCreateBlockNodeClick(ray, manager);
                e.Use();
            }
        }

        // Disegna preview durante interazione
        DrawModePreview(manager, mode);
    }

    private static void HandleCreateBlockNodeClick(Ray ray, CityManager manager)
    {
        CityNode nearestNode = FindNodeUnderMouse(manager, Event.current.mousePosition);

        if (nearestNode == null)
        {
            Debug.LogWarning("[CreateBlock] Nessun nodo vicino al click.");
            return;
        }

        CityBlockEditor.AddNodeToManualSelection(manager, nearestNode.id);
    }

    /// <summary>
    /// In modalità Idle seleziona il nodo più vicino al click; click nel vuoto deseleziona.
    /// </summary>
    private static void HandleSelectNodeClick(Ray ray, CityManager manager)
    {
        CityData cityData = manager.GetCityData();
        Vector3 hitPoint = RaycastToSceneSurface(ray, cityData);
        hitPoint = ApplyTerrainHeightIfEnabled(cityData, hitPoint);
        CityNode nearestNode = FindNodeUnderMouse(manager, Event.current.mousePosition);

        if (nearestNode != null)
        {
            manager.SetSelectedNodeID(nearestNode.id);
            manager.SetSelectedLotID(-1);
            BSCCityBuilder.Editor.Windows.CityRoadElementInspectorWindow.ShowForManager(manager);
            Debug.Log($"Nodo selezionato: {nearestNode.id}");
        }
        else
        {
            float ignoredParameter;
            CitySegment nearestSegment = FindSegmentUnderMouse(
                cityData, Event.current.mousePosition, out ignoredParameter);
            if (nearestSegment != null)
            {
                manager.SetSelectedSegmentID(nearestSegment.id);
                BSCCityBuilder.Editor.Windows.CityRoadElementInspectorWindow.ShowForManager(manager);
                Debug.Log($"Segmento selezionato: {nearestSegment.id}");
                return;
            }

            manager.SetSelectedNodeID(-1);
            manager.SetSelectedSegmentID(-1);

            if (cityData != null)
            {
                CityLot selectedLot = cityData.FindLotAtPosition(hitPoint);
                manager.SetSelectedLotID(selectedLot != null ? selectedLot.id : -1);
            }
            else
            {
                manager.SetSelectedLotID(-1);
            }
        }
    }

    private static bool HandleInsertNodeOnSegmentClick(Ray ray, CityManager manager)
    {
        CityData data = manager.GetCityData();
        if (FindNodeUnderMouse(manager, Event.current.mousePosition) != null)
        {
            return false;
        }

        float t;
        CitySegment segment = FindSegmentUnderMouse(
            data, Event.current.mousePosition, out t);
        if (segment == null)
        {
            return false;
        }

        return SplitSegment(manager, segment.id, t) != null;
    }

    /// <summary>
    /// Selezione in pixel della Scene View: non dipende dalla quota Y del nodo
    /// né dal piano usato per posizionare nuovi elementi.
    /// </summary>
    private static CityNode FindNodeUnderMouse(
        CityManager manager,
        Vector2 mousePosition,
        float maximumDistancePixels = 16f)
    {
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null || data.nodes == null)
        {
            return null;
        }

        CityNode nearest = null;
        float nearestDistance = maximumDistancePixels;
        for (int i = 0; i < data.nodes.Count; i++)
        {
            CityNode candidate = data.nodes[i];
            if (candidate == null)
            {
                continue;
            }
            float distance = Vector2.Distance(
                mousePosition,
                HandleUtility.WorldToGUIPoint(candidate.position));
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = candidate;
            }
        }
        return nearest;
    }

    private static CitySegment FindSegmentUnderMouse(
        CityData data,
        Vector2 mousePosition,
        out float parameter,
        float maximumDistancePixels = 12f)
    {
        parameter = 0.5f;
        if (data == null || data.segments == null)
        {
            return null;
        }

        const int curveSamples = 16;
        HitTestNodesById.Clear();
        for (int i = 0; i < data.nodes.Count; i++)
        {
            CityNode node = data.nodes[i];
            if (node != null) HitTestNodesById[node.id] = node;
        }
        CitySegment nearest = null;
        float nearestDistance = maximumDistancePixels;
        for (int segmentIndex = 0; segmentIndex < data.segments.Count; segmentIndex++)
        {
            CitySegment candidate = data.segments[segmentIndex];
            CityNode nodeA;
            CityNode nodeB;
            if (candidate == null ||
                !HitTestNodesById.TryGetValue(candidate.nodeA_ID, out nodeA) ||
                !HitTestNodesById.TryGetValue(candidate.nodeB_ID, out nodeB))
            {
                continue;
            }

            Vector2 start = HandleUtility.WorldToGUIPoint(nodeA.position);
            Vector2 end = HandleUtility.WorldToGUIPoint(nodeB.position);
            if (!candidate.IsCurved())
            {
                float segmentT;
                float distance = DistanceToGuiSegment(mousePosition, start, end, out segmentT);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = candidate;
                    parameter = segmentT;
                }
                continue;
            }

            Vector2 controlA = HandleUtility.WorldToGUIPoint(candidate.controlPointA);
            Vector2 controlB = HandleUtility.WorldToGUIPoint(candidate.controlPointB);
            float minX = Mathf.Min(start.x, end.x, controlA.x, controlB.x) - maximumDistancePixels;
            float maxX = Mathf.Max(start.x, end.x, controlA.x, controlB.x) + maximumDistancePixels;
            float minY = Mathf.Min(start.y, end.y, controlA.y, controlB.y) - maximumDistancePixels;
            float maxY = Mathf.Max(start.y, end.y, controlA.y, controlB.y) + maximumDistancePixels;
            if (mousePosition.x < minX || mousePosition.x > maxX ||
                mousePosition.y < minY || mousePosition.y > maxY)
            {
                continue;
            }

            Vector2 previous = start;
            for (int sample = 1; sample <= curveSamples; sample++)
            {
                float endT = sample / (float)curveSamples;
                Vector2 current = HandleUtility.WorldToGUIPoint(EvaluateBezier(
                    nodeA.position,
                    candidate.controlPointA,
                    candidate.controlPointB,
                    nodeB.position,
                    endT));
                float localT;
                float distance = DistanceToGuiSegment(mousePosition, previous, current, out localT);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = candidate;
                    parameter = Mathf.Lerp(
                        (sample - 1) / (float)curveSamples, endT, localT);
                }
                previous = current;
            }
        }
        return nearest;
    }

    private static Vector3 EvaluateBezier(
        Vector3 p0,
        Vector3 p1,
        Vector3 p2,
        Vector3 p3,
        float t)
    {
        float inverse = 1f - t;
        return inverse * inverse * inverse * p0 +
               3f * inverse * inverse * t * p1 +
               3f * inverse * t * t * p2 +
               t * t * t * p3;
    }

    private static float DistanceToGuiSegment(
        Vector2 point,
        Vector2 start,
        Vector2 end,
        out float parameter)
    {
        Vector2 delta = end - start;
        float lengthSquared = delta.sqrMagnitude;
        parameter = lengthSquared > 0.0001f
            ? Mathf.Clamp01(Vector2.Dot(point - start, delta) / lengthSquared)
            : 0f;
        return Vector2.Distance(point, start + delta * parameter);
    }

    public static CityNode SplitSegment(CityManager manager, int segmentID, float t = 0.5f)
    {
        if (manager == null)
        {
            return null;
        }

        CityNode node = manager.SplitSegment(segmentID, t);
        if (node != null)
        {
            manager.SetMode(CityManager.BuildMode.Idle);
            lastAddedNodeID = node.id;
            EditorUtility.SetDirty(manager.GetCityData());
            SceneView.RepaintAll();
        }
        return node;
    }

    public static bool DeleteCurrentSelectionWithConfirmation(CityManager manager)
    {
        if (manager == null)
        {
            return false;
        }
        int nodeID = manager.GetSelectedNodeID();
        if (nodeID != -1)
        {
            return DeleteNodeWithConfirmation(manager, nodeID);
        }
        int segmentID = manager.GetSelectedSegmentID();
        return segmentID != -1 && DeleteSegmentWithConfirmation(manager, segmentID);
    }

    public static bool DeleteNodeWithConfirmation(CityManager manager, int nodeID)
    {
        CityNode node = manager != null ? manager.GetNode(nodeID) : null;
        if (node == null)
        {
            return false;
        }
        int connections = node.connectedSegmentIDs != null ? node.connectedSegmentIDs.Count : 0;
        string consequence = connections == 1
            ? "Verrà eliminata anche 1 strada collegata."
            : $"Verranno eliminate anche {connections} strade collegate.";
        if (!EditorUtility.DisplayDialog(
                "Elimina punto stradale",
                $"Eliminare il nodo {nodeID}?\n\n{consequence}\nL'operazione è annullabile con Ctrl+Z.",
                "Elimina",
                "Annulla"))
        {
            return false;
        }

        manager.RemoveNode(nodeID);
        manager.SetSelectedNodeID(-1);
        if (lastAddedNodeID == nodeID)
        {
            lastAddedNodeID = -1;
        }
        EditorUtility.SetDirty(manager.GetCityData());
        SceneView.RepaintAll();
        return true;
    }

    public static bool DeleteSegmentWithConfirmation(CityManager manager, int segmentID)
    {
        CitySegment segment = manager != null ? manager.GetSegment(segmentID) : null;
        if (segment == null || !EditorUtility.DisplayDialog(
                "Elimina strada",
                $"Eliminare il segmento {segmentID}? I due punti estremi resteranno disponibili.\n\n" +
                "L'operazione è annullabile con Ctrl+Z.",
                "Elimina",
                "Annulla"))
        {
            return false;
        }

        manager.RemoveSegment(segmentID);
        manager.SetSelectedSegmentID(-1);
        EditorUtility.SetDirty(manager.GetCityData());
        SceneView.RepaintAll();
        return true;
    }

    private static void DrawSelectedSegmentHandles(CityManager manager)
    {
        if (manager.GetCurrentMode() != CityManager.BuildMode.Idle || manager.GetSelectedNodeID() != -1)
        {
            return;
        }

        int selectedSegmentID = manager.GetSelectedSegmentID();
        if (selectedSegmentID == -1)
        {
            return;
        }

        CityData cityData = manager.GetCityData();
        CitySegment selectedSegment = manager.GetSegment(selectedSegmentID);
        if (cityData == null || selectedSegment == null)
        {
            return;
        }

        List<Vector3> sampledPoints = CityRoadGeometry.SampleSegment(cityData, selectedSegment, CityRoadGeometry.DefaultCurveSamples);
        if (sampledPoints.Count >= 2)
        {
            Handles.color = Color.yellow;
            Handles.DrawAAPolyLine(5f, sampledPoints.ToArray());
        }

        if (!selectedSegment.IsCurved())
        {
            return;
        }

        CityNode nodeA = cityData.GetNode(selectedSegment.nodeA_ID);
        CityNode nodeB = cityData.GetNode(selectedSegment.nodeB_ID);
        if (nodeA == null || nodeB == null)
        {
            return;
        }

        Handles.color = new Color(0.2f, 1f, 1f, 0.9f);
        Handles.DrawDottedLine(nodeA.position, selectedSegment.controlPointA, 4f);
        Handles.DrawDottedLine(nodeB.position, selectedSegment.controlPointB, 4f);
        Handles.SphereHandleCap(0, selectedSegment.controlPointA, Quaternion.identity, HandleUtility.GetHandleSize(selectedSegment.controlPointA) * 0.08f, EventType.Repaint);
        Handles.SphereHandleCap(0, selectedSegment.controlPointB, Quaternion.identity, HandleUtility.GetHandleSize(selectedSegment.controlPointB) * 0.08f, EventType.Repaint);

        EditorGUI.BeginChangeCheck();
        Vector3 newControlPointA = Handles.PositionHandle(selectedSegment.controlPointA, Quaternion.identity);
        Vector3 newControlPointB = Handles.PositionHandle(selectedSegment.controlPointB, Quaternion.identity);
        if (EditorGUI.EndChangeCheck())
        {
            if (SnapToGridEnabled)
            {
                newControlPointA = SnapToGrid(newControlPointA);
                newControlPointB = SnapToGrid(newControlPointB);
            }

            Undo.RecordObject(cityData, "Move Road Curve Handles");
            selectedSegment.controlPointA = newControlPointA;
            selectedSegment.controlPointB = newControlPointB;
            EditorUtility.SetDirty(cityData);
            SceneView.RepaintAll();
        }
    }

    /// <summary>
    /// Disegna il PositionHandle e aggiorna la posizione del nodo selezionato.
    /// </summary>
    private static void DrawSelectedNodeMoveHandle(CityManager manager)
    {
        if (manager.GetCurrentMode() != CityManager.BuildMode.Idle)
        {
            return;
        }

        int selectedNodeID = manager.GetSelectedNodeID();
        if (selectedNodeID == -1)
        {
            return;
        }

        CityNode selectedNode = manager.GetNode(selectedNodeID);
        CityData cityData = manager.GetCityData();
        if (selectedNode == null || cityData == null)
        {
            return;
        }

        float labelOffset = HandleUtility.GetHandleSize(selectedNode.position) * 0.22f;
        Handles.Label(
            selectedNode.position + Vector3.up * labelOffset,
            $"Nodo {selectedNode.id} - trascina per spostare");

        EditorGUI.BeginChangeCheck();
        Vector3 newPosition = Handles.PositionHandle(selectedNode.position, Quaternion.identity);
        if (EditorGUI.EndChangeCheck())
        {
            if (SnapToGridEnabled)
            {
                newPosition = SnapToGrid(newPosition);
            }

            newPosition = ApplyTerrainHeightIfEnabled(cityData, newPosition);

            Undo.RecordObject(cityData, "Move City Node");
            selectedNode.position = newPosition;
            EditorUtility.SetDirty(cityData);
            SceneView.RepaintAll();
        }
    }

    private static void DrawInteractionPreview(CityManager manager, CityManager.BuildMode mode)
    {
        Event current = Event.current;
        CityData data = manager.GetCityData();
        if (current == null || data == null || current.type != EventType.Repaint ||
            GUIUtility.hotControl != 0)
        {
            return;
        }

        CityNode node = hoveredNode;
        if (node != null)
        {
            float radius = HandleUtility.GetHandleSize(node.position) * 0.12f;
            Handles.color = current.control
                ? new Color(1f, 0.25f, 0.2f, 1f)
                : new Color(1f, 0.85f, 0.2f, 1f);
            Handles.DrawWireDisc(node.position, Vector3.up, radius);
            string action = current.control
                ? $"Elimina nodo {node.id}"
                : mode == CityManager.BuildMode.ConnectNodes
                    ? $"Usa nodo {node.id} per la connessione"
                    : mode == CityManager.BuildMode.AddNodes
                        ? $"Seleziona nodo esistente {node.id}"
                        : $"Seleziona nodo {node.id}";
            Handles.Label(node.position + Vector3.up * (radius * 1.8f), action);
            return;
        }

        if (mode != CityManager.BuildMode.Idle)
        {
            return;
        }

        CitySegment segment = hoveredSegment;
        if (segment == null)
        {
            return;
        }
        List<Vector3> points = CityRoadGeometry.SampleSegment(
            data, segment, CityRoadGeometry.DefaultCurveSamples);
        Handles.color = current.shift
            ? new Color(0.2f, 1f, 0.75f, 1f)
            : new Color(1f, 0.85f, 0.2f, 0.9f);
        Handles.DrawAAPolyLine(current.shift ? 7f : 5f, points.ToArray());
        Vector3 hoverPosition = CityRoadGeometry.EvaluatePoint(data, segment, hoveredSegmentT);
        Handles.Label(
            hoverPosition + Vector3.up * (HandleUtility.GetHandleSize(hoverPosition) * 0.15f),
            current.shift ? "Inserisci un punto qui" : $"Seleziona segmento {segment.id}");
    }

    private static void UpdateInteractionHoverCache(
        CityManager manager,
        CityManager.BuildMode mode)
    {
        Event current = Event.current;
        CityData data = manager != null ? manager.GetCityData() : null;
        if (current == null || data == null)
        {
            hoveredNode = null;
            hoveredSegment = null;
            hoverData = data;
            return;
        }

        bool dataChanged = hoverData != data ||
                           lastHoverNodeCount != data.nodes.Count ||
                           lastHoverSegmentCount != data.segments.Count;
        bool modeChanged = lastHoverMode != mode;
        bool pointerChanged = current.type == EventType.MouseMove ||
                              current.type == EventType.MouseUp ||
                              current.mousePosition != lastHoverMousePosition;
        if (!dataChanged && !modeChanged && !pointerChanged)
        {
            return;
        }

        hoverData = data;
        lastHoverNodeCount = data.nodes.Count;
        lastHoverSegmentCount = data.segments.Count;
        lastHoverMode = mode;
        lastHoverMousePosition = current.mousePosition;
        hoveredNode = FindNodeUnderMouse(manager, current.mousePosition);
        hoveredSegment = null;
        hoveredSegmentT = 0.5f;
        if (hoveredNode == null && mode == CityManager.BuildMode.Idle)
        {
            hoveredSegment = FindSegmentUnderMouse(
                data,
                current.mousePosition,
                out hoveredSegmentT);
        }
    }

    private static void DrawRoundaboutPreviews(CityManager manager)
    {
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null || data.nodes == null || !manager.GetShowRoadVisualization())
        {
            return;
        }

        Camera camera = Camera.current;
        Vector3 cameraPosition = camera != null ? camera.transform.position : Vector3.zero;
        Plane[] frustum = camera != null ? GeometryUtility.CalculateFrustumPlanes(camera) : null;
        float visibilityDistance = data.nodes.Count > 1000 ? 350f : float.PositiveInfinity;

        for (int i = 0; i < data.nodes.Count; i++)
        {
            CityNode node = data.nodes[i];
            if (node == null ||
                node.junctionType == CityJunctionType.Standard ||
                node.roundabout == null)
            {
                continue;
            }

            bool selected = manager.GetSelectedNodeID() == node.id;
            if (!selected && camera != null)
            {
                if (Vector3.Distance(cameraPosition, node.position) > visibilityDistance) continue;
                Bounds bounds = new Bounds(
                    node.position,
                    Vector3.one * Mathf.Max(2f, node.roundabout.GetOuterRadius() * 2f));
                if (frustum != null && !GeometryUtility.TestPlanesAABB(frustum, bounds)) continue;
            }
            Color islandColor = node.junctionType == CityJunctionType.Auto
                ? new Color(1f, 0.65f, 0.15f, selected ? 1f : 0.65f)
                : new Color(1f, 0.82f, 0.1f, selected ? 1f : 0.75f);
            Color outerColor = node.junctionType == CityJunctionType.Auto
                ? new Color(0.35f, 0.85f, 1f, selected ? 1f : 0.65f)
                : new Color(0.1f, 0.75f, 1f, selected ? 1f : 0.8f);

            Handles.color = new Color(
                islandColor.r,
                islandColor.g,
                islandColor.b,
                selected ? 0.2f : 0.1f);
            Handles.DrawSolidDisc(
                node.position,
                Vector3.up,
                Mathf.Max(1f, node.roundabout.islandRadius));
            DrawRoundaboutCircle(
                node.position,
                Mathf.Max(1f, node.roundabout.islandRadius),
                islandColor,
                selected ? 4f : 2.5f);
            DrawRoundaboutCircle(
                node.position,
                node.roundabout.GetOuterRadius(),
                outerColor,
                selected ? 5f : 3f);
        }
    }

    private static void DrawRoundaboutCircle(
        Vector3 center,
        float radius,
        Color color,
        float thickness)
    {
        const int resolution = 48;
        var points = new Vector3[resolution + 1];
        for (int i = 0; i <= resolution; i++)
        {
            float angle = i / (float)resolution * Mathf.PI * 2f;
            points[i] = center + new Vector3(
                Mathf.Cos(angle) * radius,
                0.025f,
                Mathf.Sin(angle) * radius);
        }
        Handles.color = new Color(0.015f, 0.025f, 0.04f, 0.9f);
        Handles.DrawAAPolyLine(thickness + 3f, points);
        Handles.color = color;
        Handles.DrawAAPolyLine(thickness, points);
    }

    /// <summary>
    /// CTRL + click su nodo: rimuove il nodo (e i segmenti collegati).
    /// </summary>
    private static bool HandleRemoveNodeClick(Ray ray, CityManager manager)
    {
        CityNode nearestNode = FindNodeUnderMouse(manager, Event.current.mousePosition);

        if (nearestNode == null)
        {
            return false;
        }

        return DeleteNodeWithConfirmation(manager, nearestNode.id);
    }

    /// <summary>
    /// Gestisce click in modalità AddNodes: aggiunge nodo alla posizione cliccata
    /// </summary>
    private static void HandleAddNodeClick(Ray ray, CityManager manager)
    {
        CityData cityData = manager.GetCityData();
        Vector3 hitPoint = RaycastToSceneSurface(ray, cityData);
        if (SnapToGridEnabled)
        {
            hitPoint = SnapToGrid(hitPoint);
        }

        hitPoint = ApplyTerrainHeightIfEnabled(cityData, hitPoint);

        bool shiftPressed = Event.current.shift;
        CityNode existingNode = FindNodeUnderMouse(manager, Event.current.mousePosition);

        // In AddNodes, cliccare vicino a un nodo esistente lo seleziona sempre:
        // evita duplicati e consente di ripartire subito da quel nodo.
        if (existingNode != null)
        {
            if (shiftPressed && lastAddedNodeID != -1 && lastAddedNodeID != existingNode.id)
            {
                manager.AddSegment(lastAddedNodeID, existingNode.id);
            }

            manager.SetSelectedNodeID(existingNode.id);
            BSCCityBuilder.Editor.Windows.CityRoadElementInspectorWindow.ShowForManager(manager);
            lastAddedNodeID = existingNode.id;
            Debug.Log($"Nodo selezionato in AddNodes: {existingNode.id}");
            return;
        }

        CityNode newNode = manager.AddNode(hitPoint);
        if (newNode != null)
        {
            if (shiftPressed)
            {
                // Con Shift premuto collega il nuovo nodo con l'ultimo nodo aggiunto.
                if (lastAddedNodeID != -1 && lastAddedNodeID != newNode.id)
                {
                    CitySegment addedSeg = manager.AddSegment(lastAddedNodeID, newNode.id);
                    if (addedSeg != null && ActiveDrawingProfile != null)
                        manager.SetSegmentRoadProfile(addedSeg.id, ActiveDrawingProfile);
                }
            }

            manager.SetSelectedNodeID(newNode.id);
            BSCCityBuilder.Editor.Windows.CityRoadElementInspectorWindow.ShowForManager(manager);
            lastAddedNodeID = newNode.id;
            Debug.Log($"Nodo aggiunto a {hitPoint}");
        }
    }

    private static Vector3 SnapToGrid(Vector3 position)
    {
        float grid = Mathf.Max(0.1f, GridSize);
        position.x = Mathf.Round(position.x / grid) * grid;
        position.z = Mathf.Round(position.z / grid) * grid;
        return position;
    }

    /// <summary>
    /// Gestisce click in modalità ConnectNodes: connette nodi
    /// Primo click = seleziona nodo sorgente
    /// Secondo click = crea segmento al nodo destinazione
    /// </summary>
    private static void HandleConnectNodeClick(Ray ray, CityManager manager)
    {
        CityNode nearestNode = FindNodeUnderMouse(manager, Event.current.mousePosition);

        if (nearestNode == null)
        {
            Debug.LogWarning("Nessun nodo trovato a questa posizione!");
            return;
        }

        int selectedID = manager.GetSelectedNodeID();

        if (selectedID == -1)
        {
            // Primo click: seleziona nodo sorgente
            manager.SetSelectedNodeID(nearestNode.id);
            BSCCityBuilder.Editor.Windows.CityRoadElementInspectorWindow.ShowForManager(manager);
            Debug.Log($"Nodo sorgente selezionato: {nearestNode.id}");
        }
        else if (selectedID == nearestNode.id)
        {
            // Click sullo stesso nodo: deseleziona
            manager.SetSelectedNodeID(-1);
            Debug.Log("Selezione clearata");
        }
        else
        {
            // Secondo click: crea segmento
            CitySegment seg = manager.AddSegment(selectedID, nearestNode.id);
            manager.SetSelectedNodeID(-1); // Reset selezione
            if (seg != null)
            {
                if (ActiveDrawingProfile != null)
                    manager.SetSegmentRoadProfile(seg.id, ActiveDrawingProfile);
                Debug.Log($"Segmento creato tra {selectedID} e {nearestNode.id}");
            }
        }
    }

    /// <summary>
    /// Gestisce click in modalità AssignZoning: seleziona blocco dalla scena
    /// </summary>
    private static void HandleAssignZoningClick(Ray ray, CityManager manager)
    {
        CityData cityData = manager.GetCityData();
        Vector3 hitPoint = RaycastToSceneSurface(ray, cityData);
        hitPoint = ApplyTerrainHeightIfEnabled(cityData, hitPoint);

        if (cityData == null) return;

        CityBlock block = cityData.FindBlockAtPosition(hitPoint);
        if (block == null)
        {
            Debug.LogWarning("Nessun blocco trovato a questa posizione!");
            return;
        }

        CityZoningEditor.SetSelectedBlockForZoning(manager, block.id);
        Debug.Log($"[AssignZoning] Blocco selezionato: {block.id}");
        SceneView.RepaintAll();
    }

    /// <summary>
    /// Mostra menu contestuale per selezionare zoning
    /// </summary>
    private static void ShowZoningMenu(CityBlock block, CityManager manager)
    {
        GenericMenu menu = new GenericMenu();

        CityData cityData = manager != null ? manager.GetCityData() : null;
        var zoneTypes = ZoneTypeEditorUtility.LoadZoneTypes(cityData);
        if (zoneTypes.Count == 0)
        {
            menu.AddDisabledItem(new GUIContent("Nessuna zona nella palette della città"));
        }
        else
        {
            foreach (ZoneType zoneType in zoneTypes)
            {
                ZoneType capturedZone = zoneType;
                string label = ZoneTypeEditorUtility.GetZoneDisplayName(capturedZone);
                menu.AddItem(new GUIContent(label), block.zoning == capturedZone,
                    () => manager.SetBlockZoning(block.id, capturedZone));
            }
        }

        menu.ShowAsContext();
    }

    /// <summary>
    /// Disegna preview della modalità attuale
    /// </summary>
    private static void DrawModePreview(CityManager manager, CityManager.BuildMode mode)
    {
        CityData cityData = manager.GetCityData();
        if (cityData == null) return;

        if (mode == CityManager.BuildMode.AddNodes)
        {
            DrawAddNodePreview(manager);
        }
        else if (mode == CityManager.BuildMode.ConnectNodes)
        {
            // Evidenzia nodo selezionato
            int selectedID = manager.GetSelectedNodeID();
            if (selectedID != -1)
            {
                CityNode node = manager.GetNode(selectedID);
                if (node != null)
                {
                    Handles.color = Color.yellow;
                    Handles.DrawWireDisc(node.position, Vector3.up, 0.5f);
                }
            }
        }
    }

    /// <summary>
    /// Utility fallback: interseca ray con piano Y=0.
    /// </summary>
    private static Vector3 RaycastToGroundPlane(Ray ray)
    {
        float t = -ray.origin.y / ray.direction.y;
        if (t > 0)
        {
            return ray.origin + ray.direction * t;
        }
        return ray.origin + ray.direction * 10f; // Fallback se non interseca correttamente
    }

    private static Vector3 RaycastToSceneSurface(Ray ray, CityData cityData)
    {
        if (cityData != null && cityData.alignNodesToTerrain)
        {
            Terrain terrain = Terrain.activeTerrain;
            if (terrain != null)
            {
                TerrainCollider terrainCollider = terrain.GetComponent<TerrainCollider>();
                RaycastHit hit;
                if (terrainCollider != null && terrainCollider.Raycast(ray, out hit, 10000f))
                {
                    return hit.point;
                }
            }
        }

        return RaycastToGroundPlane(ray);
    }

    private static Vector3 ApplyTerrainHeightIfEnabled(CityData cityData, Vector3 position)
    {
        if (cityData == null || !cityData.alignNodesToTerrain)
        {
            return position;
        }

        Terrain terrain = Terrain.activeTerrain;
        if (terrain == null)
        {
            return position;
        }

        float sampledHeight = terrain.SampleHeight(position) + terrain.GetPosition().y;
        position.y = sampledHeight + cityData.nodeTerrainYOffset;
        return position;
    }

    private static void DrawAddNodePreview(CityManager manager)
    {
        Event currentEvent = Event.current;
        if (currentEvent == null)
        {
            return;
        }

        Ray ray = HandleUtility.GUIPointToWorldRay(currentEvent.mousePosition);
        CityData cityData = manager.GetCityData();
        Vector3 previewPosition = RaycastToSceneSurface(ray, cityData);
        if (SnapToGridEnabled)
        {
            previewPosition = SnapToGrid(previewPosition);
        }

        previewPosition = ApplyTerrainHeightIfEnabled(cityData, previewPosition);

        float radius = HandleUtility.GetHandleSize(previewPosition) * 0.14f;

        Handles.color = new Color(0.2f, 1f, 0.9f, 0.25f);
        Handles.DrawSolidDisc(previewPosition, Vector3.up, radius);

        Handles.color = new Color(0.2f, 1f, 0.9f, 0.95f);
        Handles.DrawWireDisc(previewPosition, Vector3.up, radius * 1.15f);

        if (!currentEvent.shift)
        {
            Handles.Label(
                previewPosition + Vector3.up * (radius * 1.8f),
                "Click: aggiungi punto");
        }

        bool shiftPressed = currentEvent.shift;
        if (shiftPressed)
        {
            CityNode sourceNode = manager.GetNode(lastAddedNodeID);
            if (sourceNode != null)
            {
                CityNode existingNode = FindNodeUnderMouse(manager, currentEvent.mousePosition);
                bool willAttachToExisting = existingNode != null && existingNode.id != sourceNode.id;
                Vector3 targetPosition = willAttachToExisting ? existingNode.position : previewPosition;

                Handles.color = new Color(1f, 0.85f, 0.2f, 0.95f);
                Handles.DrawAAPolyLine(5f, sourceNode.position, targetPosition);

                float endpointRadius = HandleUtility.GetHandleSize(targetPosition) * 0.1f;
                Handles.DrawWireDisc(targetPosition, Vector3.up, endpointRadius);

                if (willAttachToExisting)
                {
                    Handles.Label(targetPosition + Vector3.up * (endpointRadius * 2f),
                        $"Connessione -> Nodo {existingNode.id}");
                }
            }
            else
            {
                Handles.color = new Color(1f, 0.75f, 0.2f, 0.95f);
                Handles.Label(previewPosition + Vector3.up * (radius * 2.1f),
                    "Shift: aggiungi prima un nodo sorgente");
            }
        }

        if (SnapToGridEnabled)
        {
            Handles.Label(previewPosition + Vector3.up * (radius * 1.8f),
                $"Snap ({previewPosition.x:F1}, {previewPosition.z:F1})");
        }
    }
     
    private static void OnSceneSaved(UnityEngine.SceneManagement.Scene scene)
    {
        // Auto-save CityManager data
        if (cachedCityManager != null && cachedCityManager.GetCityData() != null)
        {
            EditorUtility.SetDirty(cachedCityManager.GetCityData());
        }
    }
}

}
