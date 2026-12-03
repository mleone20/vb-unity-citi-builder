using UnityEngine;
using System.Collections.Generic;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Generation
{
/// <summary>Estrae le facce interne dal grafo planare tramite half-edge orientati.</summary>
public static class CityBlockDetector
{
    private const float MinimumFaceArea = 1f;

    public static List<List<Vector3>> DetectBlocks(CityData data)
    {
        var result = new List<List<Vector3>>();
        if (data == null || data.nodes == null || data.nodes.Count < 3) return result;

        Dictionary<int, CityNode> nodes = BuildNodeLookup(data);
        Dictionary<ulong, CitySegment> segments = BuildSegmentLookup(data, nodes);
        Dictionary<int, List<int>> adjacency = BuildAdjacency(segments);
        SortNeighbors(adjacency, nodes, segments);

        var visited = new HashSet<ulong>();
        int safetyLimit = Mathf.Max(16, segments.Count * 2 + 1);
        foreach (KeyValuePair<int, List<int>> pair in adjacency)
        {
            for (int i = 0; i < pair.Value.Count; i++)
            {
                int from = pair.Key;
                int to = pair.Value[i];
                if (visited.Contains(DirectedKey(from, to))) continue;
                List<int> face = TraceFace(from, to, adjacency, visited, safetyLimit);
                if (face == null) continue;
                face = RemoveSpurs(face);
                if (face.Count < 3 || SignedArea(face, nodes) <= MinimumFaceArea) continue;

                List<Vector3> boundary = BuildBoundary(face, data, nodes, segments);
                if (boundary.Count >= 3 && Mathf.Abs(SignedArea(boundary)) > MinimumFaceArea)
                    result.Add(boundary);
            }
        }
        return result;
    }

    private static Dictionary<int, CityNode> BuildNodeLookup(CityData data)
    {
        var lookup = new Dictionary<int, CityNode>(data.nodes.Count);
        for (int i = 0; i < data.nodes.Count; i++)
            if (data.nodes[i] != null) lookup[data.nodes[i].id] = data.nodes[i];
        return lookup;
    }

    private static Dictionary<ulong, CitySegment> BuildSegmentLookup(
        CityData data, IReadOnlyDictionary<int, CityNode> nodes)
    {
        var lookup = new Dictionary<ulong, CitySegment>(data.segments.Count);
        for (int i = 0; i < data.segments.Count; i++)
        {
            CitySegment segment = data.segments[i];
            if (segment == null || segment.nodeA_ID == segment.nodeB_ID ||
                !nodes.ContainsKey(segment.nodeA_ID) || !nodes.ContainsKey(segment.nodeB_ID)) continue;
            lookup[UndirectedKey(segment.nodeA_ID, segment.nodeB_ID)] = segment;
        }
        return lookup;
    }

    private static Dictionary<int, List<int>> BuildAdjacency(
        IReadOnlyDictionary<ulong, CitySegment> segments)
    {
        var adjacency = new Dictionary<int, List<int>>();
        foreach (CitySegment segment in segments.Values)
        {
            AddNeighbor(adjacency, segment.nodeA_ID, segment.nodeB_ID);
            AddNeighbor(adjacency, segment.nodeB_ID, segment.nodeA_ID);
        }
        return adjacency;
    }

    private static void AddNeighbor(Dictionary<int, List<int>> adjacency, int from, int to)
    {
        List<int> neighbors;
        if (!adjacency.TryGetValue(from, out neighbors))
        {
            neighbors = new List<int>();
            adjacency[from] = neighbors;
        }
        if (!neighbors.Contains(to)) neighbors.Add(to);
    }

    private static void SortNeighbors(
        Dictionary<int, List<int>> adjacency,
        IReadOnlyDictionary<int, CityNode> nodes,
        IReadOnlyDictionary<ulong, CitySegment> segments)
    {
        foreach (KeyValuePair<int, List<int>> pair in adjacency)
        {
            int originID = pair.Key;
            CityNode origin = nodes[originID];
            pair.Value.Sort((a, b) =>
            {
                Vector3 da = OutgoingDirection(originID, a, origin, nodes, segments);
                Vector3 db = OutgoingDirection(originID, b, origin, nodes, segments);
                return Mathf.Atan2(da.z, da.x).CompareTo(Mathf.Atan2(db.z, db.x));
            });
        }
    }

    private static Vector3 OutgoingDirection(
        int originID, int neighborID, CityNode origin,
        IReadOnlyDictionary<int, CityNode> nodes,
        IReadOnlyDictionary<ulong, CitySegment> segments)
    {
        CitySegment segment;
        if (segments.TryGetValue(UndirectedKey(originID, neighborID), out segment) && segment.IsCurved())
        {
            Vector3 control = segment.nodeA_ID == originID ? segment.controlPointA : segment.controlPointB;
            Vector3 tangent = control - origin.position;
            tangent.y = 0f;
            if (tangent.sqrMagnitude > 0.0001f) return tangent;
        }
        Vector3 chord = nodes[neighborID].position - origin.position;
        chord.y = 0f;
        return chord;
    }

    private static List<int> TraceFace(
        int startFrom, int startTo,
        IReadOnlyDictionary<int, List<int>> adjacency,
        HashSet<ulong> visited, int safetyLimit)
    {
        var face = new List<int>();
        int from = startFrom;
        int to = startTo;
        for (int step = 0; step < safetyLimit; step++)
        {
            if (!visited.Add(DirectedKey(from, to))) return null;
            face.Add(from);
            // Un nodo con un solo vicino è un vicolo cieco: la faccia torna indietro
            // lungo la stessa strada (next == from) e lo sperone viene rimosso dopo.
            List<int> neighbors;
            if (!adjacency.TryGetValue(to, out neighbors) || neighbors.Count == 0) return null;
            int incoming = neighbors.IndexOf(from);
            if (incoming < 0) return null;
            int next = neighbors[(incoming - 1 + neighbors.Count) % neighbors.Count];
            from = to;
            to = next;
            if (from == startFrom && to == startTo) return face;
        }
        return null;
    }

    /// <summary>
    /// Rimuove dal ciclo gli speroni prodotti dalle strade senza uscita
    /// (sequenze A, B, A), anche annidati e a cavallo dell'inizio del ciclo.
    /// Gli speroni hanno area nulla, quindi la forma dell'isolato non cambia.
    /// </summary>
    private static List<int> RemoveSpurs(List<int> face)
    {
        var result = new List<int>(face.Count);
        for (int i = 0; i < face.Count; i++)
        {
            int id = face[i];
            if (result.Count >= 2 && result[result.Count - 2] == id) result.RemoveAt(result.Count - 1);
            else if (result.Count == 0 || result[result.Count - 1] != id) result.Add(id);
        }

        while (result.Count >= 3)
        {
            int n = result.Count;
            if (result[n - 1] == result[0]) { result.RemoveAt(n - 1); continue; }
            if (result[n - 1] == result[1]) { result.RemoveAt(n - 1); result.RemoveAt(0); continue; }
            if (result[n - 2] == result[0]) { result.RemoveAt(n - 1); result.RemoveAt(n - 2); continue; }
            break;
        }
        return result;
    }

    public static List<Vector3> BuildBoundaryForNodeCycle(
        IReadOnlyList<int> cycleNodeIds, CityData cityData)
    {
        Dictionary<int, CityNode> nodes = BuildNodeLookup(cityData);
        Dictionary<ulong, CitySegment> segments = BuildSegmentLookup(cityData, nodes);
        return BuildBoundary(cycleNodeIds, cityData, nodes, segments);
    }

    private static List<Vector3> BuildBoundary(
        IReadOnlyList<int> cycle, CityData data,
        IReadOnlyDictionary<int, CityNode> nodes,
        IReadOnlyDictionary<ulong, CitySegment> segments)
    {
        var points = new List<Vector3>();
        for (int i = 0; i < cycle.Count; i++)
        {
            CityNode current;
            CityNode previous;
            CityNode next;
            if (!nodes.TryGetValue(cycle[i], out current) ||
                !nodes.TryGetValue(cycle[(i - 1 + cycle.Count) % cycle.Count], out previous) ||
                !nodes.TryGetValue(cycle[(i + 1) % cycle.Count], out next)) return new List<Vector3>();

            if (IsRoundabout(current)) AppendRoundaboutArc(points, previous.position, current, next.position);
            else AppendUnique(points, current.position);

            CitySegment edge;
            if (!IsRoundabout(current) && !IsRoundabout(next) &&
                segments.TryGetValue(UndirectedKey(current.id, next.id), out edge) && edge.IsCurved())
            {
                bool forward = edge.nodeA_ID == current.id;
                for (int sample = 1; sample < CityRoadGeometry.DefaultCurveSamples; sample++)
                {
                    float t = sample / (float)CityRoadGeometry.DefaultCurveSamples;
                    AppendUnique(points, CityRoadGeometry.EvaluatePoint(data, edge, forward ? t : 1f - t));
                }
            }
        }
        return points;
    }

    private static bool IsRoundabout(CityNode node)
    {
        return node != null && node.junctionType != CityJunctionType.Standard && node.roundabout != null &&
               node.connectedSegmentIDs != null && node.connectedSegmentIDs.Count >= 3;
    }

    private static void AppendRoundaboutArc(List<Vector3> points, Vector3 previous, CityNode node, Vector3 next)
    {
        Vector3 from = previous - node.position;
        Vector3 to = next - node.position;
        from.y = to.y = 0f;
        if (from.sqrMagnitude < 0.0001f || to.sqrMagnitude < 0.0001f)
        {
            AppendUnique(points, node.position);
            return;
        }
        float radius = Mathf.Max(1f, node.roundabout.islandRadius) +
                       Mathf.Max(2f, node.roundabout.carriagewayWidth) * 0.5f;
        float start = Mathf.Atan2(from.z, from.x);
        float end = Mathf.Atan2(to.z, to.x);
        float delta = Mathf.DeltaAngle(start * Mathf.Rad2Deg, end * Mathf.Rad2Deg) * Mathf.Deg2Rad;
        int resolution = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(delta) / (Mathf.PI / 12f)), 2, 12);
        for (int i = 0; i <= resolution; i++)
        {
            float angle = start + delta * (i / (float)resolution);
            AppendUnique(points, node.position + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius));
        }
    }

    private static void AppendUnique(List<Vector3> points, Vector3 point)
    {
        if (points.Count == 0 || (points[points.Count - 1] - point).sqrMagnitude > 0.0001f) points.Add(point);
    }

    private static float SignedArea(IReadOnlyList<int> cycle, IReadOnlyDictionary<int, CityNode> nodes)
    {
        float area = 0f;
        for (int i = 0; i < cycle.Count; i++)
        {
            Vector3 a = nodes[cycle[i]].position;
            Vector3 b = nodes[cycle[(i + 1) % cycle.Count]].position;
            area += a.x * b.z - b.x * a.z;
        }
        return area * 0.5f;
    }

    private static float SignedArea(IReadOnlyList<Vector3> polygon)
    {
        float area = 0f;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector3 a = polygon[i];
            Vector3 b = polygon[(i + 1) % polygon.Count];
            area += a.x * b.z - b.x * a.z;
        }
        return area * 0.5f;
    }

    private static ulong DirectedKey(int from, int to) => ((ulong)(uint)from << 32) | (uint)to;
    private static ulong UndirectedKey(int a, int b)
    {
        uint min = (uint)Mathf.Min(a, b);
        uint max = (uint)Mathf.Max(a, b);
        return ((ulong)min << 32) | max;
    }
}
}
