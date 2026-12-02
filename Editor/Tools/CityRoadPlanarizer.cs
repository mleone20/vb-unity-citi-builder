using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Editor.Tools
{
/// <summary>Planarizzazione con broad-phase spaziale e supporto Bézier.</summary>
public static class CityRoadPlanarizer
{
    private sealed class Primitive
    {
        public CitySegment segment;
        public Vector3 a;
        public Vector3 b;
        public float t0;
        public float t1;
    }

    private struct SplitPoint
    {
        public float t;
        public Vector3 position;
    }

    public static int Planarize(CityManager manager, float mergeTolerance)
    {
        int result = 0;
        manager?.BeginBulkEdit("Planarize Road Network");
        try
        {
            IEnumerator routine = PlanarizeAsync(
                manager, mergeTolerance, null, count => result = count);
            while (routine.MoveNext()) { }
            return result;
        }
        finally
        {
            manager?.EndBulkEdit();
        }
    }

    public static IEnumerator PlanarizeAsync(
        CityManager manager,
        float mergeTolerance,
        Action<float, string> onProgress,
        Action<int> onCompleted = null)
    {
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null)
        {
            onCompleted?.Invoke(0);
            yield break;
        }

        mergeTolerance = Mathf.Max(0.05f, mergeTolerance);
        onProgress?.Invoke(0.01f, "Planarizzazione: costruzione indice spaziale...");

        var nodes = new Dictionary<int, CityNode>(data.nodes.Count);
        for (int i = 0; i < data.nodes.Count; i++)
            if (data.nodes[i] != null) nodes[data.nodes[i].id] = data.nodes[i];

        var originalSegments = new Dictionary<int, CitySegment>(data.segments.Count);
        var primitives = new List<Primitive>(data.segments.Count * 2);
        float totalChordLength = 0f;
        int validSegments = 0;
        for (int i = 0; i < data.segments.Count; i++)
        {
            CitySegment segment = data.segments[i];
            CityNode a;
            CityNode b;
            if (segment == null || !nodes.TryGetValue(segment.nodeA_ID, out a) ||
                !nodes.TryGetValue(segment.nodeB_ID, out b)) continue;
            originalSegments[segment.id] = segment;
            totalChordLength += FlatDistance(a.position, b.position);
            validSegments++;
            int samples = segment.IsCurved() ? CityRoadGeometry.DefaultCurveSamples : 1;
            Vector3 previous = a.position;
            for (int sample = 1; sample <= samples; sample++)
            {
                float t1 = sample / (float)samples;
                Vector3 current = segment.IsCurved()
                    ? EvaluateBezier(a.position, segment.controlPointA, segment.controlPointB, b.position, t1)
                    : b.position;
                primitives.Add(new Primitive
                {
                    segment = segment,
                    a = previous,
                    b = current,
                    t0 = (sample - 1) / (float)samples,
                    t1 = t1
                });
                previous = current;
            }
        }

        float averageLength = validSegments > 0 ? totalChordLength / validSegments : 100f;
        float cellSize = Mathf.Clamp(averageLength, 25f, 200f);
        var cells = new Dictionary<Vector2Int, List<int>>();
        for (int i = 0; i < primitives.Count; i++)
        {
            Primitive primitive = primitives[i];
            int minX = Mathf.FloorToInt(Mathf.Min(primitive.a.x, primitive.b.x) / cellSize);
            int maxX = Mathf.FloorToInt(Mathf.Max(primitive.a.x, primitive.b.x) / cellSize);
            int minZ = Mathf.FloorToInt(Mathf.Min(primitive.a.z, primitive.b.z) / cellSize);
            int maxZ = Mathf.FloorToInt(Mathf.Max(primitive.a.z, primitive.b.z) / cellSize);
            for (int x = minX; x <= maxX; x++)
            for (int z = minZ; z <= maxZ; z++)
            {
                Vector2Int key = new Vector2Int(x, z);
                List<int> bucket;
                if (!cells.TryGetValue(key, out bucket))
                {
                    bucket = new List<int>();
                    cells[key] = bucket;
                }
                bucket.Add(i);
            }
        }

        var splitMap = new Dictionary<int, List<SplitPoint>>();
        var testedPrimitivePairs = new HashSet<ulong>();
        int processedCells = 0;
        foreach (List<int> bucket in cells.Values)
        {
            for (int i = 0; i < bucket.Count; i++)
            for (int j = i + 1; j < bucket.Count; j++)
            {
                int ia = bucket[i];
                int ib = bucket[j];
                if (!testedPrimitivePairs.Add(PairKey(ia, ib))) continue;
                Primitive a = primitives[ia];
                Primitive b = primitives[ib];
                if (a.segment.id == b.segment.id || ShareEndpoint(a.segment, b.segment)) continue;

                float localA;
                float localB;
                Vector3 hit;
                if (!TryIntersectXZ(a.a, a.b, b.a, b.b, out localA, out localB, out hit)) continue;

                float yA = Mathf.Lerp(a.a.y, a.b.y, localA);
                float yB = Mathf.Lerp(b.a.y, b.b.y, localB);
                if (Mathf.Abs(yA - yB) > Mathf.Max(1.5f, mergeTolerance * 2f)) continue;

                float ta = Mathf.Lerp(a.t0, a.t1, localA);
                float tb = Mathf.Lerp(b.t0, b.t1, localB);
                float endpointEpsilonA = mergeTolerance / Mathf.Max(mergeTolerance, SegmentLength(a.segment, nodes));
                float endpointEpsilonB = mergeTolerance / Mathf.Max(mergeTolerance, SegmentLength(b.segment, nodes));
                bool internalA = ta > endpointEpsilonA && ta < 1f - endpointEpsilonA;
                bool internalB = tb > endpointEpsilonB && tb < 1f - endpointEpsilonB;
                if (!internalA && !internalB) continue;

                hit.y = (yA + yB) * 0.5f;
                if (internalA) AddSplit(splitMap, a.segment.id, ta, hit, mergeTolerance);
                if (internalB) AddSplit(splitMap, b.segment.id, tb, hit, mergeTolerance);
            }

            processedCells++;
            if ((processedCells & 63) == 0)
            {
                onProgress?.Invoke(
                    Mathf.Lerp(0.05f, 0.72f, processedCells / (float)Mathf.Max(1, cells.Count)),
                    $"Planarizzazione: celle {processedCells}/{cells.Count}");
                yield return null;
            }
        }

        int splitSegments = 0;
        int processedTargets = 0;
        foreach (KeyValuePair<int, List<SplitPoint>> entry in splitMap)
        {
            CitySegment current;
            if (!originalSegments.TryGetValue(entry.Key, out current) || data.GetSegment(current.id) == null) continue;
            entry.Value.Sort((x, y) => x.t.CompareTo(y.t));
            float previousGlobalT = 0f;
            int originalEndID = current.nodeB_ID;
            bool changed = false;
            for (int i = 0; i < entry.Value.Count; i++)
            {
                float globalT = entry.Value[i].t;
                float localT = (globalT - previousGlobalT) / Mathf.Max(0.0001f, 1f - previousGlobalT);
                if (localT <= 0.001f || localT >= 0.999f) continue;
                CityNode sharedNode = manager.FindNearestNode(entry.Value[i].position, mergeTolerance);
                if (sharedNode != null &&
                    (sharedNode.id == current.nodeA_ID || sharedNode.id == current.nodeB_ID))
                    sharedNode = null;
                CityNode inserted = manager.SplitSegment(
                    current.id,
                    localT,
                    sharedNode != null ? sharedNode.id : -1);
                if (inserted == null) continue;
                changed = true;
                previousGlobalT = globalT;
                current = FindSegmentToEndpoint(data, inserted, originalEndID);
                if (current == null) break;
            }
            if (changed) splitSegments++;

            processedTargets++;
            if ((processedTargets & 15) == 0)
            {
                onProgress?.Invoke(
                    Mathf.Lerp(0.75f, 0.99f, processedTargets / (float)Mathf.Max(1, splitMap.Count)),
                    $"Planarizzazione: split {processedTargets}/{splitMap.Count}");
                yield return null;
            }
        }

        onProgress?.Invoke(1f, "Planarizzazione completata");
        onCompleted?.Invoke(splitSegments);
    }

    private static CitySegment FindSegmentToEndpoint(CityData data, CityNode node, int endpointID)
    {
        for (int i = 0; i < node.connectedSegmentIDs.Count; i++)
        {
            CitySegment segment = data.GetSegment(node.connectedSegmentIDs[i]);
            if (segment != null && (segment.nodeA_ID == endpointID || segment.nodeB_ID == endpointID)) return segment;
        }
        return null;
    }

    private static void AddSplit(
        Dictionary<int, List<SplitPoint>> map, int segmentID,
        float t, Vector3 position, float tolerance)
    {
        List<SplitPoint> list;
        if (!map.TryGetValue(segmentID, out list))
        {
            list = new List<SplitPoint>();
            map[segmentID] = list;
        }
        float toleranceSquared = tolerance * tolerance;
        for (int i = 0; i < list.Count; i++)
        {
            Vector3 delta = list[i].position - position;
            delta.y = 0f;
            if (delta.sqrMagnitude <= toleranceSquared) return;
        }
        list.Add(new SplitPoint { t = Mathf.Clamp01(t), position = position });
    }

    private static bool TryIntersectXZ(
        Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1,
        out float t, out float u, out Vector3 hit)
    {
        float ax = a1.x - a0.x;
        float az = a1.z - a0.z;
        float bx = b1.x - b0.x;
        float bz = b1.z - b0.z;
        float cross = ax * bz - az * bx;
        if (Mathf.Abs(cross) < 0.000001f)
        {
            t = u = 0f;
            hit = Vector3.zero;
            return false;
        }
        float dx = b0.x - a0.x;
        float dz = b0.z - a0.z;
        t = (dx * bz - dz * bx) / cross;
        u = (dx * az - dz * ax) / cross;
        if (t < -0.0001f || t > 1.0001f || u < -0.0001f || u > 1.0001f)
        {
            hit = Vector3.zero;
            return false;
        }
        t = Mathf.Clamp01(t);
        u = Mathf.Clamp01(u);
        hit = new Vector3(a0.x + ax * t, 0f, a0.z + az * t);
        return true;
    }

    private static bool ShareEndpoint(CitySegment a, CitySegment b)
    {
        return a.nodeA_ID == b.nodeA_ID || a.nodeA_ID == b.nodeB_ID ||
               a.nodeB_ID == b.nodeA_ID || a.nodeB_ID == b.nodeB_ID;
    }

    private static float SegmentLength(CitySegment segment, IReadOnlyDictionary<int, CityNode> nodes)
    {
        return FlatDistance(nodes[segment.nodeA_ID].position, nodes[segment.nodeB_ID].position);
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x;
        float z = a.z - b.z;
        return Mathf.Sqrt(x * x + z * z);
    }

    private static Vector3 EvaluateBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float q = 1f - t;
        return q * q * q * p0 + 3f * q * q * t * p1 + 3f * q * t * t * p2 + t * t * t * p3;
    }

    private static ulong PairKey(int a, int b)
    {
        uint min = (uint)Mathf.Min(a, b);
        uint max = (uint)Mathf.Max(a, b);
        return ((ulong)min << 32) | max;
    }
}
}
