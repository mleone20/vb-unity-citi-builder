using UnityEngine;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Components;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Rendering
{
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Utility statico per disegnare la città tramite Gizmos e Handles.
/// Visualizza strade, blocchi ed edifici direttamente nella Scene View.
/// </summary>
public static class CityRenderer
{
    private const float NODE_BASE_SIZE = 0.35f;
    private const float NODE_MIN_SIZE = 0.12f;
    private const float NODE_MAX_SIZE = 3.5f;
    private const float ROAD_THICKNESS = 8f;
    private const float BUILDING_WIREFRAME_THICKNESS = 2f;

    // ── LOD thresholds ─────────────────────────────────────────────────────
    // Oltre queste distanze dalla camera alcuni elementi vengono nascosti.
    private const float SEG_DETAIL_MAX_DIST  = 400f;   // outline doppio + curve sampling
    private const float SEG_LABEL_MAX_DIST   = 120f;   // ID e RoadProfile del segmento
    private const float NODE_LABEL_MAX_DIST  = 80f;    // label ID visibili
    private const float BLOCK_LABEL_MAX_DIST = 200f;   // label blocco visibili
    private const float ERROR_CHECK_MAX_DIST = 300f;   // controllo broken link
    private static readonly Dictionary<int, CityNode> NodeLookup =
        new Dictionary<int, CityNode>();
    private static readonly Dictionary<int, CitySegment> SegmentLookup =
        new Dictionary<int, CitySegment>();
    private static readonly Dictionary<int, CityBlock> BlockLookup =
        new Dictionary<int, CityBlock>();
    private static readonly Dictionary<ZoneType, List<CityBuilderPrefab>> PrefabMetadataLookup =
        new Dictionary<ZoneType, List<CityBuilderPrefab>>();
    private static readonly HashSet<ZoneType> PreparedPrefabMetadataZones =
        new HashSet<ZoneType>();
    private sealed class RoadDrawBuffers
    {
        public readonly Vector3[] center;
        public readonly Vector3[] left;
        public readonly Vector3[] right;

        public RoadDrawBuffers(int pointCount)
        {
            center = new Vector3[pointCount];
            left = new Vector3[pointCount];
            right = new Vector3[pointCount];
        }
    }
    private static readonly Dictionary<int, RoadDrawBuffers> RoadBuffersByPointCount =
        new Dictionary<int, RoadDrawBuffers>();

    // ========== DISEGNO STRADE ==========

    public static void DrawRoads(CityData cityData, int selectedNodeID = -1, int selectedSegmentID = -1)
    {
        if (cityData == null) return;

        NodeLookup.Clear();
        for (int i = 0; i < cityData.nodes.Count; i++)
        {
            CityNode node = cityData.nodes[i];
            if (node != null) NodeLookup[node.id] = node;
        }
        SegmentLookup.Clear();
        for (int i = 0; i < cityData.segments.Count; i++)
        {
            CitySegment segment = cityData.segments[i];
            if (segment != null) SegmentLookup[segment.id] = segment;
        }

        // Disegna segmenti (strade)
        DrawSegments(cityData, selectedSegmentID, NodeLookup);

        // Disegna nodi
        DrawNodes(cityData, selectedNodeID, SegmentLookup);
    }

    private static void DrawSegments(
        CityData cityData,
        int selectedSegmentID,
        IReadOnlyDictionary<int, CityNode> nodesById)
    {
#if UNITY_EDITOR
        Camera cam = Camera.current;
        Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
        Plane[] frustum = cam != null ? GeometryUtility.CalculateFrustumPlanes(cam) : null;

        // Raccolta batch: linee centrali per tutti i segmenti lontani/normali
        // Usiamo liste separate per colore per ridurre i cambio-stato.
        var batchCenterLines = new System.Collections.Generic.Dictionary<Color, List<Vector3>>();

        int segmentCount = cityData.segments.Count;
        float detailDistance = segmentCount > 1500 ? 120f : segmentCount > 500 ? 220f : SEG_DETAIL_MAX_DIST;
        float labelDistance = segmentCount > 1000 ? 45f : SEG_LABEL_MAX_DIST;
        int curveSamples = segmentCount > 1500 ? 6 : segmentCount > 500 ? 10 : CityRoadGeometry.DefaultCurveSamples;

        foreach (var segment in cityData.segments)
        {
            if (segment == null) continue;

            CityNode nodeA;
            CityNode nodeB;
            nodesById.TryGetValue(segment.nodeA_ID, out nodeA);
            nodesById.TryGetValue(segment.nodeB_ID, out nodeB);

            if (nodeA == null || nodeB == null)
            {
                // Errori: solo se vicini alla camera
                float errDist = cam != null ? Vector3.Distance(camPos, nodeA != null ? nodeA.position : (nodeB != null ? nodeB.position : Vector3.zero)) : 0f;
                if (errDist < ERROR_CHECK_MAX_DIST)
                    DrawBrokenSegmentError(segment, nodeA, nodeB);
                continue;
            }

            // Frustum culling rapido sull'AABB del segmento
            if (frustum != null)
            {
                Bounds segBounds = new Bounds((nodeA.position + nodeB.position) * 0.5f, Vector3.zero);
                segBounds.Encapsulate(nodeA.position);
                segBounds.Encapsulate(nodeB.position);
                if (segment.IsCurved())
                {
                    segBounds.Encapsulate(segment.controlPointA);
                    segBounds.Encapsulate(segment.controlPointB);
                }
                if (!GeometryUtility.TestPlanesAABB(frustum, segBounds)) continue;
            }

            bool isSelected = segment.id == selectedSegmentID;
            float midDist = cam != null
                ? Vector3.Distance(camPos, (nodeA.position + nodeB.position) * 0.5f)
                : 0f;

            if (isSelected || midDist < detailDistance)
            {
                // Modalità dettaglio: sample curva + outline doppio
                DrawRoadSegmentDetail(
                    cityData, segment, nodeA, nodeB, curveSamples,
                    isSelected, isSelected || midDist < labelDistance);
            }
            else
            {
                // Modalità LOD: semplice linea centrale, accumulata nel batch
                Color c = EnhanceRoadColor(CityRoadGeometry.GetRoadColor(segment));
                if (!batchCenterLines.TryGetValue(c, out var lst))
                {
                    lst = new List<Vector3>();
                    batchCenterLines[c] = lst;
                }
                lst.Add(nodeA.position);
                lst.Add(nodeB.position);
            }
        }

        // Flush batch (una sola chiamata Handles.DrawLines per colore)
        foreach (var kv in batchCenterLines)
        {
            Handles.color = kv.Key;
            Handles.DrawLines(kv.Value.ToArray());
        }
#else
        foreach (var segment in cityData.segments)
        {
            if (segment == null) continue;
            CityNode nodeA;
            CityNode nodeB;
            nodesById.TryGetValue(segment.nodeA_ID, out nodeA);
            nodesById.TryGetValue(segment.nodeB_ID, out nodeB);
            if (nodeA == null || nodeB == null) continue;
            bool isSelected = segment.id == selectedSegmentID;
            DrawRoadSegmentDetail(
                cityData, segment, nodeA, nodeB, CityRoadGeometry.DefaultCurveSamples,
                isSelected, isSelected);
        }
#endif
    }

    private static void DrawRoadSegmentDetail(
        CityData cityData,
        CitySegment segment,
        CityNode nodeA,
        CityNode nodeB,
        int curveSamples,
        bool isSelected,
        bool showLabel)
    {
        Vector3[] sampledPoints = SampleSegmentFast(segment, nodeA, nodeB, curveSamples);
        if (sampledPoints.Length < 2)
        {
            return;
        }

        float width = CityRoadGeometry.GetRoadWidth(cityData, segment);
        Color roadColor = EnhanceRoadColor(CityRoadGeometry.GetRoadColor(segment));
        Color borderColor = isSelected ? new Color(1f, 0.72f, 0.05f, 1f) : roadColor;

#if UNITY_EDITOR
        float strokeWidth = GetRoadStrokeWidth(segment, isSelected);
        Color previousHandleColor = Handles.color;
        UnityEngine.Rendering.CompareFunction roadZTest = Handles.zTest;
        Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;
        Handles.color = new Color(0.025f, 0.035f, 0.05f, 0.92f);
        Handles.DrawAAPolyLine(strokeWidth + 5f, sampledPoints);
        Handles.color = borderColor;
        Handles.DrawAAPolyLine(strokeWidth, sampledPoints);
        Handles.color = new Color(1f, 1f, 1f, isSelected ? 0.6f : 0.22f);
        Handles.DrawAAPolyLine(Mathf.Max(1f, strokeWidth * 0.16f), sampledPoints);

        RoadDrawBuffers buffers = GetRoadDrawBuffers(sampledPoints.Length);
        Vector3[] leftEdge = buffers.left;
        Vector3[] rightEdge = buffers.right;
        for (int i = 0; i < sampledPoints.Length; i++)
        {
            Vector3 tangent;
            if (i == 0)
                tangent = sampledPoints[1] - sampledPoints[0];
            else if (i == sampledPoints.Length - 1)
                tangent = sampledPoints[i] - sampledPoints[i - 1];
            else
                tangent = sampledPoints[i + 1] - sampledPoints[i - 1];
            tangent.y = 0f;
            tangent = tangent.sqrMagnitude > 0.0001f ? tangent.normalized : Vector3.forward;
            Vector3 perpendicular = new Vector3(-tangent.z, 0f, tangent.x) * (width * 0.5f);
            leftEdge[i] = sampledPoints[i] - perpendicular;
            rightEdge[i] = sampledPoints[i] + perpendicular;
        }
        Handles.color = new Color(borderColor.r, borderColor.g, borderColor.b, 0.42f);
        Handles.DrawAAPolyLine(2f, leftEdge);
        Handles.DrawAAPolyLine(2f, rightEdge);
        if (isSelected || showLabel)
        {
            DrawRoadDirectionIndicator(sampledPoints, borderColor, strokeWidth);
        }
        Handles.color = previousHandleColor;
        Handles.zTest = roadZTest;
#else
        for (int i = 1; i < sampledPoints.Length; i++)
        {
            Vector3 posA = sampledPoints[i - 1];
            Vector3 posB = sampledPoints[i];
            Vector3 direction = (posB - posA);
            if (direction.sqrMagnitude < 0.0001f)
            {
                continue;
            }

            direction.Normalize();
            Vector3 perpendicular = new Vector3(-direction.z, 0f, direction.x).normalized * (width / 2f);
            Vector3 leftA = posA - perpendicular;
            Vector3 rightA = posA + perpendicular;
            Vector3 leftB = posB - perpendicular;
            Vector3 rightB = posB + perpendicular;

            Gizmos.color = borderColor;
            Gizmos.DrawLine(leftA, leftB);
            Gizmos.DrawLine(rightA, rightB);

            if (i == 1)
            {
                Gizmos.DrawLine(leftA, rightA);
            }

            if (i == sampledPoints.Length - 1)
            {
                Gizmos.DrawLine(leftB, rightB);
            }

            Gizmos.color = Color.Lerp(roadColor, Color.black, 0.35f);
            Gizmos.DrawLine(posA, posB);
        }
#endif

#if UNITY_EDITOR
        if (showLabel)
        {
            RoadProfile effectiveProfile = segment.roadProfile != null
                ? segment.roadProfile
                : cityData.GetDefaultRoadProfile();
            string profileName = effectiveProfile != null
                ? effectiveProfile.GetDisplayName()
                : "Nessun profilo";
            string defaultSuffix = segment.roadProfile == null && effectiveProfile != null
                ? " (default)"
                : string.Empty;
            Vector3 labelPosition = sampledPoints[sampledPoints.Length / 2];
            labelPosition += Vector3.up * (HandleUtility.GetHandleSize(labelPosition) * 0.12f);

            Color previousColor = Handles.color;
            UnityEngine.Rendering.CompareFunction previousZTest = Handles.zTest;
            Handles.color = isSelected ? Color.yellow : Color.white;
            Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
            Handles.Label(labelPosition, $"ID {segment.id}  |  {profileName}{defaultSuffix}");
            Handles.color = previousColor;
            Handles.zTest = previousZTest;
        }
#endif
    }

    private static void DrawNodes(
        CityData cityData,
        int selectedNodeID,
        IReadOnlyDictionary<int, CitySegment> segmentsById)
    {
#if UNITY_EDITOR
        Camera cam = Camera.current;
        Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
        Plane[] frustum = cam != null ? GeometryUtility.CalculateFrustumPlanes(cam) : null;

        float labelDistance = cityData.nodes.Count > 1000 ? 35f : NODE_LABEL_MAX_DIST;
        float visibilityDistance = cityData.nodes.Count > 2000
            ? 250f
            : cityData.nodes.Count > 750 ? 500f : float.PositiveInfinity;
        foreach (var node in cityData.nodes)
        {
            float dist = cam != null ? Vector3.Distance(camPos, node.position) : 0f;
            if (node.id != selectedNodeID && dist > visibilityDistance) continue;

            // Frustum culling
            if (frustum != null)
            {
                Bounds nb = new Bounds(node.position, Vector3.one * 2f);
                if (!GeometryUtility.TestPlanesAABB(frustum, nb)) continue;
            }

            float adaptiveSize = GetAdaptiveNodeSize(node.position);
            Color nodeColor = GetNodeColor(node, node.id == selectedNodeID);

            if (node.id == selectedNodeID)
            {
                DrawNodeMarker(node, adaptiveSize, nodeColor, true);
                DrawNodeIdLabel(node.id, node.position, adaptiveSize, true);
                if (dist < ERROR_CHECK_MAX_DIST)
                    DrawNodeBrokenLinkError(node, segmentsById, adaptiveSize);
            }
            else if (dist < labelDistance)
            {
                DrawNodeMarker(node, adaptiveSize, nodeColor, false);
                DrawNodeIdLabel(node.id, node.position, adaptiveSize, false);
                if (dist < ERROR_CHECK_MAX_DIST)
                    DrawNodeBrokenLinkError(node, segmentsById, adaptiveSize);
            }
            else
            {
                // Lontano: dot a dimensione costante sullo schermo.
                // Non applica cutoff sulla distanza: ogni nodo nel frustum resta visibile.
                float dotSize = HandleUtility.GetHandleSize(node.position) * 0.055f;
                Handles.color = nodeColor;
                Handles.DotHandleCap(
                    node.id,
                    node.position,
                    Quaternion.identity,
                    dotSize,
                    EventType.Repaint);
            }
        }
#else
        foreach (var node in cityData.nodes)
        {
            float adaptiveSize = GetAdaptiveNodeSize(node.position);
            bool sel = node.id == selectedNodeID;
            Gizmos.color = sel ? Color.yellow : Color.white;
            Gizmos.DrawCube(node.position, Vector3.one * adaptiveSize);
        }
#endif
    }

    private static Vector3[] SampleSegmentFast(
        CitySegment segment,
        CityNode nodeA,
        CityNode nodeB,
        int curveSamples)
    {
        if (segment == null || nodeA == null || nodeB == null)
        {
            return System.Array.Empty<Vector3>();
        }
        int pointCount = segment.IsCurved() ? Mathf.Max(2, curveSamples) + 1 : 2;
        Vector3[] points = GetRoadDrawBuffers(pointCount).center;
        if (!segment.IsCurved())
        {
            points[0] = nodeA.position;
            points[1] = nodeB.position;
            return points;
        }

        curveSamples = Mathf.Max(2, curveSamples);
        for (int i = 0; i <= curveSamples; i++)
        {
            float t = i / (float)curveSamples;
            float inverse = 1f - t;
            points[i] =
                inverse * inverse * inverse * nodeA.position +
                3f * inverse * inverse * t * segment.controlPointA +
                3f * inverse * t * t * segment.controlPointB +
                t * t * t * nodeB.position;
        }
        return points;
    }

    private static RoadDrawBuffers GetRoadDrawBuffers(int pointCount)
    {
        RoadDrawBuffers buffers;
        if (!RoadBuffersByPointCount.TryGetValue(pointCount, out buffers))
        {
            buffers = new RoadDrawBuffers(pointCount);
            RoadBuffersByPointCount[pointCount] = buffers;
        }
        return buffers;
    }

#if UNITY_EDITOR
    private static void DrawNodeMarker(
        CityNode node,
        float adaptiveSize,
        Color color,
        bool selected)
    {
        Vector3 normal = Vector3.up;
        float outerRadius = adaptiveSize * (selected ? 1.15f : 0.85f);
        UnityEngine.Rendering.CompareFunction previousZTest = Handles.zTest;
        Color previousColor = Handles.color;
        Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;
        Handles.color = new Color(0.02f, 0.03f, 0.045f, 0.95f);
        Handles.DrawSolidDisc(node.position, normal, outerRadius);
        Handles.color = color;
        Handles.DrawSolidDisc(node.position + Vector3.up * 0.008f, normal, outerRadius * 0.68f);
        Handles.color = selected
            ? new Color(1f, 0.85f, 0.15f, 1f)
            : new Color(1f, 1f, 1f, 0.72f);
        Handles.DrawWireDisc(node.position + Vector3.up * 0.012f, normal, outerRadius);

        int degree = node.connectedSegmentIDs != null ? node.connectedSegmentIDs.Count : 0;
        if (degree >= 3)
        {
            Handles.color = new Color(color.r, color.g, color.b, 0.55f);
            Handles.DrawWireDisc(
                node.position + Vector3.up * 0.014f,
                normal,
                outerRadius * 1.38f);
        }
        Handles.color = previousColor;
        Handles.zTest = previousZTest;
    }

    private static Color GetNodeColor(CityNode node, bool selected)
    {
        if (selected)
            return new Color(1f, 0.62f, 0.04f, 1f);
        if (node.junctionType == CityJunctionType.Roundabout)
            return new Color(0.05f, 0.85f, 1f, 1f);
        if (node.junctionType == CityJunctionType.Auto)
            return new Color(0.55f, 0.45f, 1f, 1f);

        int degree = node.connectedSegmentIDs != null ? node.connectedSegmentIDs.Count : 0;
        if (degree <= 1)
            return new Color(0.25f, 0.78f, 1f, 1f);
        if (degree == 2)
            return new Color(0.15f, 0.68f, 0.92f, 1f);
        return new Color(0.25f, 0.9f, 0.65f, 1f);
    }

    private static float GetRoadStrokeWidth(CitySegment segment, bool selected)
    {
        float width = ROAD_THICKNESS;
        RoadProfile profile = segment.roadProfile;
        if (profile != null)
        {
            switch (profile.hierarchyLevel)
            {
                case RoadHierarchyLevel.Alley: width = 4.5f; break;
                case RoadHierarchyLevel.LocalStreet: width = 7f; break;
                case RoadHierarchyLevel.MainRoad: width = 10f; break;
                case RoadHierarchyLevel.Highway: width = 13f; break;
            }
        }
        return selected ? width + 3f : width;
    }

    private static void DrawRoadDirectionIndicator(
        Vector3[] points,
        Color color,
        float strokeWidth)
    {
        int middle = Mathf.Clamp(points.Length / 2, 1, points.Length - 1);
        Vector3 direction = points[middle] - points[middle - 1];
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
            return;
        direction.Normalize();

        Vector3 center = (points[middle] + points[middle - 1]) * 0.5f +
                         Vector3.up * 0.025f;
        float size = HandleUtility.GetHandleSize(center) * 0.16f;
        Vector3 side = Vector3.Cross(Vector3.up, direction).normalized;
        Vector3 tip = center + direction * size;
        Vector3 left = center - direction * size * 0.55f + side * size * 0.58f;
        Vector3 right = center - direction * size * 0.55f - side * size * 0.58f;
        Handles.color = new Color(0.02f, 0.03f, 0.04f, 0.9f);
        Handles.DrawAAPolyLine(strokeWidth * 0.42f, left, tip, right);
        Handles.color = Color.Lerp(color, Color.white, 0.55f);
        Handles.DrawAAPolyLine(Mathf.Max(2f, strokeWidth * 0.18f), left, tip, right);
    }
#endif

    private static void DrawBrokenSegmentError(CitySegment segment, CityNode nodeA, CityNode nodeB)
    {
        Vector3 markerPosition = Vector3.zero;

        if (nodeA != null)
        {
            markerPosition = nodeA.position;
        }
        else if (nodeB != null)
        {
            markerPosition = nodeB.position;
        }

        float markerSize = GetAdaptiveNodeSize(markerPosition) * 1.3f;
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(markerPosition, markerSize);

#if UNITY_EDITOR
        Handles.color = Color.red;
        Handles.Label(markerPosition + Vector3.up * (markerSize * 1.2f),
            $"ERR SEG {segment.id} (A:{segment.nodeA_ID} B:{segment.nodeB_ID})");
#endif
    }

    private static void DrawNodeBrokenLinkError(
        CityNode node,
        IReadOnlyDictionary<int, CitySegment> segmentsById,
        float adaptiveSize)
    {
        if (node == null || segmentsById == null)
        {
            return;
        }

        bool hasBrokenLinks = false;
        foreach (int segId in node.connectedSegmentIDs)
        {
            CitySegment seg;
            if (!segmentsById.TryGetValue(segId, out seg) || seg == null)
            {
                hasBrokenLinks = true;
                break;
            }

            bool nodeIsEndpoint = seg.nodeA_ID == node.id || seg.nodeB_ID == node.id;
            if (!nodeIsEndpoint)
            {
                hasBrokenLinks = true;
                break;
            }
        }

        if (!hasBrokenLinks)
        {
            return;
        }

        Gizmos.color = Color.red;
        Gizmos.DrawWireCube(node.position, Vector3.one * (adaptiveSize * 2.0f));

#if UNITY_EDITOR
        Handles.color = Color.red;
        Handles.Label(node.position + Vector3.up * (adaptiveSize * 2.0f), $"ERR NODE {node.id}");
#endif
    }

#if UNITY_EDITOR
    private static void DrawNodeIdLabel(int nodeId, Vector3 nodePosition, float adaptiveSize, bool isSelected)
    {
        Handles.color = isSelected ? Color.red : Color.white;
        Vector3 labelPos = nodePosition + Vector3.up * (adaptiveSize * 1.4f);
        Handles.Label(labelPos, nodeId.ToString());
    }
#else
    private static void DrawNodeIdLabel(int nodeId, Vector3 nodePosition, float adaptiveSize, bool isSelected) { }
#endif

    private static float GetAdaptiveNodeSize(Vector3 worldPosition)
    {
        Camera cam = Camera.current;
        if (cam == null)
        {
            return NODE_BASE_SIZE;
        }

        float distance = Vector3.Distance(cam.transform.position, worldPosition);
        float scaledSize = distance * 0.03f;
        return Mathf.Clamp(scaledSize, NODE_MIN_SIZE, NODE_MAX_SIZE);
    }

    // ========== DISEGNO BLOCCHI ==========

    public static void DrawBlocks(CityData cityData, int selectedBlockID = -1)
    {
        if (cityData == null) return;

#if UNITY_EDITOR
        Camera cam = Camera.current;
        Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
        Plane[] frustum = cam != null ? GeometryUtility.CalculateFrustumPlanes(cam) : null;
        float visibilityDistance = cityData.blocks.Count > 1000
            ? 180f
            : cityData.blocks.Count > 300 ? 350f : float.PositiveInfinity;

        foreach (var block in cityData.blocks)
        {
            if (block == null || block.vertices.Count < 3) continue;

            // Frustum culling sull'ingombro del blocco (gli isolati grandi restano visibili anche col centro fuori vista)
            Vector3 center = block.GetCenter();
            if (frustum != null)
            {
                Bounds bb = new Bounds(block.vertices[0], Vector3.one * 5f);
                for (int v = 1; v < block.vertices.Count; v++) bb.Encapsulate(block.vertices[v]);
                if (!GeometryUtility.TestPlanesAABB(frustum, bb)) continue;
            }

            float dist = cam != null ? Vector3.Distance(camPos, center) : 0f;
            bool isSelected = block.id == selectedBlockID;
            if (!isSelected && dist > visibilityDistance) continue;
            DrawSingleBlock(block, cityData, isSelected, dist);
        }
#else
        foreach (var block in cityData.blocks)
            DrawSingleBlock(block, cityData, block != null && block.id == selectedBlockID, 0f);
#endif
    }

    private static void DrawSingleBlock(CityBlock block, CityData cityData, bool isSelected, float distFromCamera = 0f)
    {
        if (block.vertices.Count < 3) return;

        Color blockColor = cityData.GetZoneColor(block.zoning);
        Color outlineColor = new Color(0, 0, 0, 0.5f);

        // Area edificabile calcolata in generazione (arretramento per lato); per i
        // blocchi ancora senza lotti ricade sull'inset approssimato.
        bool hasBuildable = block.buildableVertices != null && block.buildableVertices.Count >= 3;
        List<Vector3> insetVerts = isSelected
            ? (hasBuildable ? block.buildableVertices : ComputeInsetPolygon(block.vertices, cityData))
            : null;

        if (isSelected)
        {
            Color selectedFill = new Color(blockColor.r, blockColor.g, blockColor.b, 0.35f);
            DrawSolidBlockArea(insetVerts, selectedFill);
        }

        // Disegna outline del blocco (sul bordo delle strade)
        Gizmos.color = outlineColor;
        for (int i = 0; i < block.vertices.Count; i++)
        {
            Vector3 v1 = block.vertices[i];
            Vector3 v2 = block.vertices[(i + 1) % block.vertices.Count];
            Gizmos.DrawLine(v1, v2);
        }

        if (isSelected && insetVerts != null && insetVerts.Count >= 3)
        {
            Gizmos.color = Color.Lerp(blockColor, Color.white, 0.2f);
            for (int i = 0; i < insetVerts.Count; i++)
            {
                Vector3 v1 = insetVerts[i];
                Vector3 v2 = insetVerts[(i + 1) % insetVerts.Count];
                Gizmos.DrawLine(v1, v2);
            }
        }

        // Nelle città grandi mantieni l'outline ma limita overlay, aree e label
        // che moltiplicano le draw call per ogni blocco.
        bool showExtraDetails = isSelected ||
                                cityData.blocks.Count <= 300 ||
                                distFromCamera < (cityData.blocks.Count > 1000 ? 75f : 150f);
        if (showExtraDetails)
        {
            DrawFilledPolygon2D(block.vertices, blockColor * 0.4f);
            if (!isSelected && hasBuildable)
            {
                Gizmos.color = new Color(blockColor.r, blockColor.g, blockColor.b, 0.45f);
                for (int i = 0; i < block.buildableVertices.Count; i++)
                {
                    Gizmos.DrawLine(block.buildableVertices[i],
                        block.buildableVertices[(i + 1) % block.buildableVertices.Count]);
                }
            }
            DrawBlockOpenSpaces(block);
        }

        // Disegna centro blocco (un punto interno: per gli isolati a C la media dei vertici cade fuori)
        Vector3 center = block.vertices.Count > 4 ? CityPolygonFill.InteriorPoint(block.vertices) : block.GetCenter();
        Gizmos.color = blockColor;
        Gizmos.DrawCube(center, Vector3.one * 0.2f);
        if (isSelected || (showExtraDetails && distFromCamera < BLOCK_LABEL_MAX_DIST))
            DrawBlockIdLabel(block.id, center, isSelected);

        if (isSelected)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(center, 0.45f);
        }
    }

#if UNITY_EDITOR
    private static void DrawBlockIdLabel(int blockId, Vector3 center, bool isSelected)
    {
        Handles.color = isSelected ? Color.red : Color.white;
        Handles.Label(center + Vector3.up * 0.3f, "B" + blockId);
    }
#else
    private static void DrawBlockIdLabel(int blockId, Vector3 center, bool isSelected) { }
#endif

    /// <summary>
    /// Calcola un poligono inset spostando ogni lato verso l'interno di metà larghezza della strada.
    /// </summary>
    private static List<Vector3> ComputeInsetPolygon(List<Vector3> vertices, CityData cityData)
    {
        int n = vertices.Count;
        if (n < 3) return vertices;

        Vector3 center = Vector3.zero;
        foreach (var v in vertices) center += v;
        center /= n;

        float fallbackHalf = (cityData != null ? cityData.globalRoadWidth : 3f) * 0.5f;

        // Calcola la normale inward e il half-width per ogni lato
        Vector3[] edgeDirs    = new Vector3[n];
        Vector3[] edgeNormals = new Vector3[n];
        Vector3[] edgeOrigins = new Vector3[n]; // punto di partenza del lato offsettato

        for (int i = 0; i < n; i++)
        {
            Vector3 a   = vertices[i];
            Vector3 b   = vertices[(i + 1) % n];
            Vector3 dir = (b - a).normalized;
            Vector3 perp = new Vector3(-dir.z, 0f, dir.x);
            Vector3 mid  = (a + b) * 0.5f;
            if (Vector3.Dot(perp, center - mid) < 0f) perp = -perp;

            float halfW = fallbackHalf;
            if (cityData != null)
            {
                CitySegment seg = cityData.FindSegmentBetweenPositions(a, b, Mathf.Max(2f, cityData.globalRoadWidth));
                if (seg != null) halfW = seg.GetConfiguredWidth(cityData.globalRoadWidth) * 0.5f;
            }

            edgeDirs[i]    = dir;
            edgeNormals[i] = perp;
            edgeOrigins[i] = a + perp * halfW;
        }

        // Nuovo vertice = intersezione XZ dei due lati adiacenti offsettati
        List<Vector3> inset = new List<Vector3>(n);
        for (int i = 0; i < n; i++)
        {
            int prev = (i + n - 1) % n;
            Vector3 intersection;
            if (LineIntersectXZ(edgeOrigins[prev], edgeDirs[prev], edgeOrigins[i], edgeDirs[i], out intersection))
                inset.Add(new Vector3(intersection.x, vertices[i].y, intersection.z));
            else
                inset.Add(new Vector3(edgeOrigins[i].x, vertices[i].y, edgeOrigins[i].z));
        }
        return inset;
    }

    /// <summary>Intersezione XZ di due rette parametriche.</summary>
    private static bool LineIntersectXZ(Vector3 p, Vector3 d1, Vector3 q, Vector3 d2, out Vector3 intersection)
    {
        float cross = d1.x * d2.z - d1.z * d2.x;
        if (Mathf.Abs(cross) < 1e-6f) { intersection = p; return false; }
        float dx = q.x - p.x;
        float dz = q.z - p.z;
        float t  = (dx * d2.z - dz * d2.x) / cross;
        intersection = p + t * d1;
        return true;
    }

    private static void DrawFilledPolygon2D(List<Vector3> vertices, Color color)
    {
        // Riempimento triangolato (anche per isolati concavi o a ferro di cavallo).
        DrawSolidBlockArea(vertices, color);
    }

    // ========== DISEGNO EDIFICI ==========

    public static void DrawBuildings(CityData cityData, int selectedLotID = -1)
    {
        if (cityData == null) return;

        BlockLookup.Clear();
        for (int i = 0; i < cityData.blocks.Count; i++)
        {
            CityBlock block = cityData.blocks[i];
            if (block != null) BlockLookup[block.id] = block;
        }
        PreparedPrefabMetadataZones.Clear();
#if UNITY_EDITOR
        Camera camera = Camera.current;
        Vector3 cameraPosition = camera != null ? camera.transform.position : Vector3.zero;
        Plane[] frustum = camera != null ? GeometryUtility.CalculateFrustumPlanes(camera) : null;
        float detailDistance = cityData.lots.Count > 3000
            ? 120f
            : cityData.lots.Count > 1000 ? 220f : 500f;
#endif
        foreach (var lot in cityData.lots)
        {
            if (lot == null) continue;
            CityBlock block;
            if (!BlockLookup.TryGetValue(lot.blockID, out block) || block == null) continue;
            bool selected = lot.id == selectedLotID;
#if UNITY_EDITOR
            if (!selected && camera != null)
            {
                if (Vector3.Distance(cameraPosition, lot.buildingCenter) > detailDistance) continue;
                Bounds bounds = new Bounds(lot.buildingCenter, Vector3.one * 4f);
                if (frustum != null && !GeometryUtility.TestPlanesAABB(frustum, bounds)) continue;
            }
#endif
            DrawSingleBuilding(lot, block, selected, PrefabMetadataLookup);
        }
    }

    private static void DrawSingleBuilding(
        CityLot lot,
        CityBlock block,
        bool isSelected,
        Dictionary<ZoneType, List<CityBuilderPrefab>> prefabMetadataByZone)
    {
        Color buildingColor = block.zoning != null ? block.zoning.zoneColor : Color.white;
        float height = lot.buildingHeight;

        // Particella (forma libera) sotto l'impronta dell'edificio.
        bool hasParcel = lot.parcelVertices != null && lot.parcelVertices.Count >= 3;
        if (hasParcel)
        {
            if (isSelected)
            {
                DrawSolidLotArea(lot.parcelVertices,
                    new Color(buildingColor.r, buildingColor.g, buildingColor.b, 0.18f));
            }
            Gizmos.color = new Color(buildingColor.r, buildingColor.g, buildingColor.b, isSelected ? 0.9f : 0.55f);
            Vector3 lift = Vector3.up * 0.02f;
            for (int i = 0; i < lot.parcelVertices.Count; i++)
            {
                Gizmos.DrawLine(lot.parcelVertices[i] + lift,
                    lot.parcelVertices[(i + 1) % lot.parcelVertices.Count] + lift);
            }
        }

        // Disegna outline del lotto al suolo
        if (lot.vertices != null && lot.vertices.Count >= 4)
        {
            if (isSelected)
            {
                Color selectedFill = new Color(buildingColor.r, buildingColor.g, buildingColor.b, 0.35f);
                DrawSolidLotArea(lot.vertices, selectedFill);
            }

            Gizmos.color = buildingColor * 0.35f;
            for (int i = 0; i < lot.vertices.Count; i++)
            {
                Gizmos.DrawLine(lot.vertices[i], lot.vertices[(i + 1) % lot.vertices.Count]);
            }

            if (isSelected)
            {
                Gizmos.color = Color.Lerp(buildingColor, Color.white, 0.2f);
                for (int i = 0; i < lot.vertices.Count; i++)
                {
                    Gizmos.DrawLine(lot.vertices[i], lot.vertices[(i + 1) % lot.vertices.Count]);
                }
            }

            // Calcola frame locale dal lotto (frontSinistra[0], frontDestra[1], retroDestra[2], retroSinistra[3])
            Vector3 frontL = lot.vertices[0];
            Vector3 frontR = lot.vertices[1];
            Vector3 backR  = lot.vertices[2];
            Vector3 backL  = lot.vertices[3];

            float lotWidth = Vector3.Distance(frontL, frontR);
            float lotDepth = Vector3.Distance(frontL, backL);

            // Direzione forward = dall'asse frontale verso il retro
            Vector3 lotForward = ((backL + backR) * 0.5f - (frontL + frontR) * 0.5f).normalized;
            if (lotForward.sqrMagnitude < 0.001f) lotForward = Vector3.forward;

            Quaternion rotation = Quaternion.LookRotation(lotForward, Vector3.up);
            float buildingW = lotWidth;
            float buildingD = lotDepth;
            if (TryGetLotPrefabMetadata(
                    block.zoning,
                    lot,
                    prefabMetadataByZone,
                    out CityBuilderPrefab metadata))
            {
                Vector2 footprint = metadata.GetLayoutFootprintSize();
                buildingW = footprint.x;
                buildingD = footprint.y;
                if (lot.hasAssignedSpawnRotation)
                {
                    rotation = lot.assignedSpawnRotation;
                }
            }
            Vector3 buildingCenter3D = lot.buildingCenter + Vector3.up * (height * 0.5f);

            Matrix4x4 oldMatrix = Gizmos.matrix;
            Gizmos.matrix = Matrix4x4.TRS(buildingCenter3D, rotation, Vector3.one);

            Vector3 bSize = new Vector3(buildingW, height, buildingD);
            Gizmos.color = new Color(buildingColor.r, buildingColor.g, buildingColor.b, 0.25f);
            Gizmos.DrawWireCube(Vector3.zero, bSize);

            Gizmos.matrix = oldMatrix;
        }
    }

    private static void DrawBlockOpenSpaces(CityBlock block)
    {
        if (block.generatedLayoutAreas == null) return;
        for (int spaceIndex = 0; spaceIndex < block.generatedLayoutAreas.Count; spaceIndex++)
        {
            CityBlockLayoutArea space = block.generatedLayoutAreas[spaceIndex];
            if (space == null || space.vertices == null || space.vertices.Count < 3) continue;

            Gizmos.color = new Color(0.2f, 0.9f, 0.75f, 0.9f);
            Vector3 center = Vector3.zero;
            for (int i = 0; i < space.vertices.Count; i++)
            {
                Vector3 current = space.vertices[i] + Vector3.up * 0.04f;
                Vector3 next = space.vertices[(i + 1) % space.vertices.Count] + Vector3.up * 0.04f;
                Gizmos.DrawLine(current, next);
                center += space.vertices[i];
            }
            center /= space.vertices.Count;
#if UNITY_EDITOR
            Handles.color = new Color(0.2f, 1f, 0.8f, 1f);
            Handles.Label(center + Vector3.up * 0.15f,
                string.IsNullOrWhiteSpace(space.label) ? space.typeId : space.label);
#endif
        }
    }

    private static bool TryGetLotPrefabMetadata(
        ZoneType zone,
        CityLot lot,
        Dictionary<ZoneType, List<CityBuilderPrefab>> cache,
        out CityBuilderPrefab metadata)
    {
        metadata = null;
        if (lot != null && lot.assignedPrefab != null)
        {
            metadata = lot.assignedPrefab.GetComponent<CityBuilderPrefab>();
            return metadata != null;
        }
        if (zone == null || lot == null || lot.assignedPrefabIndex < 0)
        {
            return false;
        }

        List<CityBuilderPrefab> metadataEntries;
        if (!cache.TryGetValue(zone, out metadataEntries))
        {
            metadataEntries = new List<CityBuilderPrefab>();
            cache[zone] = metadataEntries;
        }
        if (PreparedPrefabMetadataZones.Add(zone))
        {
            metadataEntries.Clear();
            List<ZonePrefabSpawnEntry> entries = zone.GetLayoutPrefabEntries();
            for (int i = 0; i < entries.Count; i++)
            {
                metadataEntries.Add(entries[i].prefab.GetComponent<CityBuilderPrefab>());
            }
        }

        if (lot.assignedPrefabIndex < metadataEntries.Count)
        {
            metadata = metadataEntries[lot.assignedPrefabIndex];
            return metadata != null;
        }

        return false;
    }

#if UNITY_EDITOR
    private static void DrawSolidBlockArea(List<Vector3> vertices, Color color) => FillPolygon(vertices, color);

    private static void DrawSolidLotArea(List<Vector3> vertices, Color color) => FillPolygon(vertices, color);

    private sealed class FillEntry
    {
        public int count;
        public Vector3 first;
        public Vector3 last;
        public Vector3[] triangles;
    }

    private static readonly Dictionary<List<Vector3>, FillEntry> FillCache = new Dictionary<List<Vector3>, FillEntry>();
    private static readonly Vector3[] TriangleBuffer = new Vector3[3];

    /// <summary>
    /// Riempie un poligono qualsiasi (convesso o no) triangolandolo; DrawAAConvexPolygon da solo
    /// riempie male i poligoni concavi e li fa sembrare sovrapposti agli isolati vicini.
    /// </summary>
    private static void FillPolygon(List<Vector3> vertices, Color color)
    {
        if (vertices == null || vertices.Count < 3) return;
        if (!FillCache.TryGetValue(vertices, out FillEntry entry) || entry.count != vertices.Count ||
            entry.first != vertices[0] || entry.last != vertices[vertices.Count - 1])
        {
            if (FillCache.Count > 20000) FillCache.Clear();
            entry = new FillEntry
            {
                count = vertices.Count, first = vertices[0], last = vertices[vertices.Count - 1],
                triangles = CityPolygonFill.Triangles(vertices)
            };
            FillCache[vertices] = entry;
        }

        Color previous = Handles.color;
        Handles.color = color;
        Vector3[] triangles = entry.triangles;
        for (int i = 0; i + 2 < triangles.Length; i += 3)
        {
            TriangleBuffer[0] = triangles[i];
            TriangleBuffer[1] = triangles[i + 1];
            TriangleBuffer[2] = triangles[i + 2];
            Handles.DrawAAConvexPolygon(TriangleBuffer);
        }
        Handles.color = previous;
    }
#else
    // Nel player i Gizmos non vengono disegnati: le aree piene sono solo per l'Editor.
    private static void DrawSolidBlockArea(List<Vector3> vertices, Color color) { }
    private static void DrawSolidLotArea(List<Vector3> vertices, Color color) { }
#endif

    private static Color EnhanceRoadColor(Color color)
    {
        Color.RGBToHSV(color, out float hue, out float saturation, out float value);
        saturation = Mathf.Clamp01(Mathf.Max(0.38f, saturation * 1.2f));
        value = Mathf.Clamp(value * 1.15f, 0.48f, 1f);
        Color enhanced = Color.HSVToRGB(hue, saturation, value);
        enhanced.a = 1f;
        return enhanced;
    }

#if UNITY_EDITOR
    /// <summary>
    /// Disegna con Handles per scene view più ricca (usato negli Editor script).
    /// </summary>
    public static void DrawRoadsWithHandles(CityData cityData, int selectedNodeID = -1)
    {
        if (cityData == null) return;

        // Disegna segmenti con spessore via Handles
        Handles.color = Color.gray;
        foreach (var segment in cityData.segments)
        {
            CityNode nodeA = cityData.GetNode(segment.nodeA_ID);
            CityNode nodeB = cityData.GetNode(segment.nodeB_ID);

            if (nodeA == null || nodeB == null) continue;

            Vector3[] points = { nodeA.position, nodeB.position };
            Handles.DrawAAPolyLine(ROAD_THICKNESS, points);
        }

        // Disegna nodi
        foreach (var node in cityData.nodes)
        {
            float adaptiveSize = GetAdaptiveNodeSize(node.position);

            if (node.id == selectedNodeID)
            {
                Handles.color = Color.yellow;
            }
            else
            {
                Handles.color = Color.white;
            }
            Handles.DrawSolidDisc(node.position, Vector3.up, adaptiveSize * 0.5f);
        }
    }

    /// <summary>
    /// Disegna blocchi con Handles (più ricco, per editor window).
    /// </summary>
    public static void DrawBlocksWithHandles(CityData cityData)
    {
        if (cityData == null) return;

        foreach (var block in cityData.blocks)
        {
            if (block.vertices.Count < 3) continue;

            Color blockColor = cityData.GetZoneColor(block.zoning);
            Handles.color = blockColor;

            // Disegna outline
            for (int i = 0; i < block.vertices.Count; i++)
            {
                Vector3 v1 = block.vertices[i];
                Vector3 v2 = block.vertices[(i + 1) % block.vertices.Count];
                Handles.DrawLine(v1, v2);
            }

            // Disegna centro etichettato
            Vector3 center = CityPolygonFill.InteriorPoint(block.vertices);
            Handles.Label(center, $"Block {block.id} - {block.zoning}");
        }
    }
#endif
}

}
