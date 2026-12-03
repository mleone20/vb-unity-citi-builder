using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using BSCCityBuilder.Core;
using BSCCityBuilder.Rendering;

namespace BSCCityBuilder.Editor.Roads
{
[RoadMeshEngine(
    "bsc.default-road-mesh",
    "City Builder Surface Mesher",
    "Ribbon con giunti miter e intersezioni geometriche anche senza nodi planarizzati.",
    Order = 0)]
public sealed class DefaultRoadMeshGenerationEngine : IRoadMeshGenerationEngine
{
    private const float PointEpsilon = 0.01f;
    private const float CrossingMergeDistance = 0.15f;
    private const float CrossingHeightTolerance = 0.75f;
    private const float SurfaceOffset = 0.015f;
    private const float JunctionOffset = 0.025f;
    private const float MiterLimit = 4f;
    private const int MaxDetailVerticesPerMesh = 250000;

    private sealed class JunctionArm
    {
        public Vector3 direction;
        public float width;
        public float clearance;
        public Material material;
    }

    private sealed class Junction
    {
        public Vector3 center;
        public RoadJunctionBuildData source;
        public readonly List<JunctionArm> arms = new List<JunctionArm>();
    }

    private sealed class SegmentReference
    {
        public int id;
        public int pathIndex;
        public int segmentIndex;
    }

    public RoadMeshBuildResult Build(RoadNetworkBuildRequest request)
    {
        var result = new RoadMeshBuildResult();
        if (request == null || request.outputParent == null || request.paths == null)
        {
            result.messages.Add("Richiesta stradale incompleta.");
            return result;
        }

        Clear(request);

        GameObject root = new GameObject(request.outputRootName);
        root.transform.SetParent(request.outputParent, true);
        Undo.RegisterCreatedObjectUndo(root, "Generate Road Surfaces");

        Dictionary<int, RoadJunctionBuildData> roundaboutNodes =
            CollectRoundaboutNodes(request);
        List<RoadPathBuildData> validPaths = PreparePaths(request, roundaboutNodes, result.messages, true);
        for (int i = 0; i < validPaths.Count; i++)
        {
            if (BuildRoadRibbon(validPaths[i], root.transform))
            {
                result.roadsGenerated++;
            }
        }

        RoadDetailResult details = BuildDetailGeometry(validPaths, roundaboutNodes.Keys, true);

        List<Junction> junctions = CollectGraphJunctions(request, validPaths);
        CollectGeometricCrossings(validPaths, junctions);

        for (int i = 0; i < junctions.Count; i++)
        {
            Junction junction = junctions[i];
            bool built = junction.source != null && junction.source.IsRoundabout(junction.arms.Count)
                ? BuildRoundaboutSurface(junction, root.transform, i)
                : junction.arms.Count >= 2 && BuildJunctionSurface(
                    junction, root.transform, i, GetJunctionCoverage(details, junction));
            if (built)
            {
                result.junctionsGenerated++;
                if (junction.source != null && junction.source.IsRoundabout(junction.arms.Count))
                {
                    result.roundaboutsGenerated++;
                }
            }
        }

        CreateDetailObjects(details, root.transform, result);

        result.outputRoot = root;
        result.succeeded = result.roadsGenerated > 0;
        if (!result.succeeded)
        {
            result.messages.Add("Nessuna superficie stradale generata.");
        }
        return result;
    }

    public bool Clear(RoadNetworkBuildRequest request)
    {
        if (request == null || request.outputParent == null)
        {
            return false;
        }

        Transform existing = request.outputParent.Find(request.outputRootName);
        if (existing == null)
        {
            return false;
        }
        Undo.DestroyObjectImmediate(existing.gameObject);
        return true;
    }

    private static bool BuildRoadRibbon(RoadPathBuildData path, Transform parent)
    {
        IReadOnlyList<Vector3> points = path.points;
        int count = points.Count;
        float halfWidth = Mathf.Max(0.05f, path.width * 0.5f);
        var vertices = new Vector3[count * 2];
        var uvs = new Vector2[count * 2];
        var triangles = new int[(count - 1) * 6];

        float distance = 0f;
        for (int i = 0; i < count; i++)
        {
            Vector3 offset = CalculateMiterOffset(points, i, halfWidth);
            Vector3 center = points[i] + Vector3.up * SurfaceOffset;
            vertices[i * 2] = center - offset;
            vertices[i * 2 + 1] = center + offset;

            if (i > 0)
            {
                distance += Vector3.Distance(points[i - 1], points[i]);
            }
            float v = distance / Mathf.Max(1f, path.width);
            uvs[i * 2] = new Vector2(0f, v);
            uvs[i * 2 + 1] = new Vector2(1f, v);
        }

        int triangleIndex = 0;
        for (int i = 0; i < count - 1; i++)
        {
            int left = i * 2;
            int right = left + 1;
            int nextLeft = left + 2;
            int nextRight = left + 3;
            triangles[triangleIndex++] = left;
            triangles[triangleIndex++] = nextLeft;
            triangles[triangleIndex++] = right;
            triangles[triangleIndex++] = right;
            triangles[triangleIndex++] = nextLeft;
            triangles[triangleIndex++] = nextRight;
        }

        Mesh mesh = CreateMesh("RoadSurface_" + path.segmentId, vertices, triangles, uvs);
        GameObject road = new GameObject("Road_" + path.segmentId);
        road.transform.SetParent(parent, true);
        road.AddComponent<MeshFilter>().sharedMesh = mesh;
        road.AddComponent<MeshRenderer>().sharedMaterial = path.material;
        Undo.RegisterCreatedObjectUndo(road, "Generate Road Surface");
        return true;
    }

    private static Vector3 CalculateMiterOffset(IReadOnlyList<Vector3> points, int index, float halfWidth)
    {
        Vector3 nextDirection = index < points.Count - 1
            ? FlatDirection(points[index + 1] - points[index])
            : FlatDirection(points[index] - points[index - 1]);
        Vector3 previousDirection = index > 0
            ? FlatDirection(points[index] - points[index - 1])
            : nextDirection;

        Vector3 previousNormal = Vector3.Cross(Vector3.up, previousDirection).normalized;
        Vector3 nextNormal = Vector3.Cross(Vector3.up, nextDirection).normalized;
        Vector3 miter = previousNormal + nextNormal;
        if (miter.sqrMagnitude < 0.0001f)
        {
            return nextNormal * halfWidth;
        }

        miter.Normalize();
        float denominator = Vector3.Dot(miter, nextNormal);
        if (Mathf.Abs(denominator) < 0.1f)
        {
            return nextNormal * halfWidth;
        }

        float length = Mathf.Clamp(
            halfWidth / denominator,
            -halfWidth * MiterLimit,
            halfWidth * MiterLimit);
        return miter * length;
    }

    private static List<Junction> CollectGraphJunctions(
        RoadNetworkBuildRequest request,
        List<RoadPathBuildData> paths)
    {
        var result = new List<Junction>();
        if (request.junctions == null)
        {
            return result;
        }

        var pathsById = new Dictionary<int, RoadPathBuildData>();
        for (int i = 0; i < paths.Count; i++)
        {
            pathsById[paths[i].segmentId] = paths[i];
        }

        for (int i = 0; i < request.junctions.Count; i++)
        {
            RoadJunctionBuildData source = request.junctions[i];
            if (source.connectedSegmentIds == null || source.connectedSegmentIds.Count < 2)
            {
                continue;
            }

            var junction = new Junction { center = source.position, source = source };
            for (int s = 0; s < source.connectedSegmentIds.Count; s++)
            {
                RoadPathBuildData path;
                if (!pathsById.TryGetValue(source.connectedSegmentIds[s], out path))
                {
                    continue;
                }
                JunctionArm arm = CreateEndpointArm(path, source.nodeId);
                if (arm != null)
                {
                    junction.arms.Add(arm);
                }
            }
            if (junction.arms.Count >= 2)
            {
                result.Add(junction);
            }
        }
        return result;
    }

    private static JunctionArm CreateEndpointArm(RoadPathBuildData path, int nodeId)
    {
        if (path.points == null || path.points.Count < 2)
        {
            return null;
        }

        Vector3 direction;
        if (path.startNodeId == nodeId)
        {
            direction = FlatDirection(path.points[1] - path.points[0]);
        }
        else if (path.endNodeId == nodeId)
        {
            int last = path.points.Count - 1;
            direction = FlatDirection(path.points[last - 1] - path.points[last]);
        }
        else
        {
            return null;
        }

        return CreateArm(path, direction);
    }

    private static void CollectGeometricCrossings(
        List<RoadPathBuildData> paths,
        List<Junction> junctions)
    {
        float averageWidth = 0f;
        for (int i = 0; i < paths.Count; i++)
        {
            averageWidth += paths[i].width;
        }
        averageWidth = paths.Count > 0 ? averageWidth / paths.Count : 4f;
        float cellSize = Mathf.Max(10f, averageWidth * 4f);

        var cells = new Dictionary<Vector2Int, List<SegmentReference>>();
        int referenceId = 0;
        for (int pathIndex = 0; pathIndex < paths.Count; pathIndex++)
        {
            RoadPathBuildData path = paths[pathIndex];
            for (int segmentIndex = 0; segmentIndex < path.points.Count - 1; segmentIndex++)
            {
                Vector3 a = path.points[segmentIndex];
                Vector3 b = path.points[segmentIndex + 1];
                int minX = Mathf.FloorToInt(Mathf.Min(a.x, b.x) / cellSize);
                int maxX = Mathf.FloorToInt(Mathf.Max(a.x, b.x) / cellSize);
                int minZ = Mathf.FloorToInt(Mathf.Min(a.z, b.z) / cellSize);
                int maxZ = Mathf.FloorToInt(Mathf.Max(a.z, b.z) / cellSize);
                var reference = new SegmentReference
                {
                    id = referenceId++,
                    pathIndex = pathIndex,
                    segmentIndex = segmentIndex
                };

                for (int x = minX; x <= maxX; x++)
                {
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        var key = new Vector2Int(x, z);
                        List<SegmentReference> bucket;
                        if (!cells.TryGetValue(key, out bucket))
                        {
                            bucket = new List<SegmentReference>();
                            cells[key] = bucket;
                        }
                        bucket.Add(reference);
                    }
                }
            }
        }

        var testedPairs = new HashSet<ulong>();
        foreach (List<SegmentReference> bucket in cells.Values)
        {
            for (int a = 0; a < bucket.Count; a++)
            {
                SegmentReference segmentA = bucket[a];
                for (int b = a + 1; b < bucket.Count; b++)
                {
                    SegmentReference segmentB = bucket[b];
                    int minId = Mathf.Min(segmentA.id, segmentB.id);
                    int maxId = Mathf.Max(segmentA.id, segmentB.id);
                    ulong pairKey = ((ulong)(uint)minId << 32) | (uint)maxId;
                    if (!testedPairs.Add(pairKey) || AreAdjacent(paths, segmentA, segmentB))
                    {
                        continue;
                    }

                    RoadPathBuildData pathA = paths[segmentA.pathIndex];
                    RoadPathBuildData pathB = paths[segmentB.pathIndex];
                    Vector3 intersection;
                    if (!TrySegmentIntersectionXZ(
                        pathA.points[segmentA.segmentIndex],
                        pathA.points[segmentA.segmentIndex + 1],
                        pathB.points[segmentB.segmentIndex],
                        pathB.points[segmentB.segmentIndex + 1],
                        out intersection))
                    {
                        continue;
                    }

                    Junction junction = FindOrCreateJunction(junctions, intersection);
                    Vector3 directionA = FlatDirection(
                        pathA.points[segmentA.segmentIndex + 1] -
                        pathA.points[segmentA.segmentIndex]);
                    Vector3 directionB = FlatDirection(
                        pathB.points[segmentB.segmentIndex + 1] -
                        pathB.points[segmentB.segmentIndex]);
                    AddArmIfUnique(junction, CreateArm(pathA, directionA));
                    AddArmIfUnique(junction, CreateArm(pathA, -directionA));
                    AddArmIfUnique(junction, CreateArm(pathB, directionB));
                    AddArmIfUnique(junction, CreateArm(pathB, -directionB));
                }
            }
        }
    }

    private static bool AreAdjacent(
        List<RoadPathBuildData> paths,
        SegmentReference a,
        SegmentReference b)
    {
        if (a.pathIndex != b.pathIndex)
        {
            return false;
        }

        if (Mathf.Abs(a.segmentIndex - b.segmentIndex) <= 1)
        {
            return true;
        }

        int lastSegment = paths[a.pathIndex].points.Count - 2;
        return (a.segmentIndex == 0 && b.segmentIndex == lastSegment) ||
               (b.segmentIndex == 0 && a.segmentIndex == lastSegment);
    }

    private static bool TrySegmentIntersectionXZ(
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 d,
        out Vector3 intersection)
    {
        intersection = default;
        Vector2 p = new Vector2(a.x, a.z);
        Vector2 r = new Vector2(b.x - a.x, b.z - a.z);
        Vector2 q = new Vector2(c.x, c.z);
        Vector2 s = new Vector2(d.x - c.x, d.z - c.z);
        float cross = Cross(r, s);
        if (Mathf.Abs(cross) < 0.00001f)
        {
            return false;
        }

        Vector2 qp = q - p;
        float t = Cross(qp, s) / cross;
        float u = Cross(qp, r) / cross;
        const float endpointTolerance = 0.0005f;
        if (t < -endpointTolerance || t > 1f + endpointTolerance ||
            u < -endpointTolerance || u > 1f + endpointTolerance)
        {
            return false;
        }

        float yA = Mathf.Lerp(a.y, b.y, t);
        float yB = Mathf.Lerp(c.y, d.y, u);
        if (Mathf.Abs(yA - yB) > CrossingHeightTolerance)
        {
            return false;
        }

        Vector2 xz = p + r * t;
        intersection = new Vector3(xz.x, (yA + yB) * 0.5f, xz.y);
        return true;
    }

    private static Junction FindOrCreateJunction(List<Junction> junctions, Vector3 position)
    {
        float threshold = CrossingMergeDistance * CrossingMergeDistance;
        for (int i = 0; i < junctions.Count; i++)
        {
            Vector3 delta = junctions[i].center - position;
            delta.y = 0f;
            if (delta.sqrMagnitude <= threshold)
            {
                return junctions[i];
            }
        }

        var junction = new Junction { center = position };
        junctions.Add(junction);
        return junction;
    }

    private static bool BuildJunctionSurface(
        Junction junction, Transform parent, int index, List<Vector3> coverage = null)
    {
        var corners = new List<Vector3>();
        float extension = 0f;
        Material material = null;
        float materialWidth = -1f;

        for (int i = 0; i < junction.arms.Count; i++)
        {
            JunctionArm arm = junction.arms[i];
            extension = Mathf.Max(extension, Mathf.Max(arm.width * 0.75f, arm.clearance));
            if (arm.material != null && arm.width > materialWidth)
            {
                material = arm.material;
                materialWidth = arm.width;
            }
        }
        if (material == null)
        {
            return false;
        }
        extension = Mathf.Max(extension, 0.25f);

        for (int i = 0; i < junction.arms.Count; i++)
        {
            JunctionArm arm = junction.arms[i];
            Vector3 normal = Vector3.Cross(Vector3.up, arm.direction).normalized;
            float halfWidth = arm.width * 0.5f;
            Vector3 end = junction.center + arm.direction * extension;
            corners.Add(end - normal * halfWidth);
            corners.Add(end + normal * halfWidth);
        }
        if (coverage != null)
        {
            // Raccordi dei cordoli: la carreggiata deve arrivare fino all'angolo
            // dei marciapiedi, altrimenti resterebbe un buco sotto la curva.
            for (int i = 0; i < coverage.Count; i++)
            {
                Vector3 point = coverage[i];
                point.y = junction.center.y;
                corners.Add(point);
            }
        }

        List<Vector3> hull = ConvexHullXZ(corners);
        if (hull.Count < 3)
        {
            return false;
        }

        var vertices = new Vector3[hull.Count + 1];
        var uvs = new Vector2[vertices.Length];
        var triangles = new int[hull.Count * 3];
        vertices[0] = junction.center + Vector3.up * JunctionOffset;
        uvs[0] = new Vector2(0.5f, 0.5f);

        for (int i = 0; i < hull.Count; i++)
        {
            vertices[i + 1] = hull[i] + Vector3.up * JunctionOffset;
            Vector3 local = hull[i] - junction.center;
            uvs[i + 1] = new Vector2(
                0.5f + local.x / (extension * 2f),
                0.5f + local.z / (extension * 2f));

            int next = (i + 1) % hull.Count;
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = next + 1;
            triangles[i * 3 + 2] = i + 1;
        }

        Mesh mesh = CreateMesh("JunctionSurface_" + index, vertices, triangles, uvs);
        GameObject surface = new GameObject("Junction_" + index);
        surface.transform.SetParent(parent, true);
        surface.AddComponent<MeshFilter>().sharedMesh = mesh;
        surface.AddComponent<MeshRenderer>().sharedMaterial = material;
        Undo.RegisterCreatedObjectUndo(surface, "Generate Road Junction");
        return true;
    }

    private static bool BuildRoundaboutSurface(Junction junction, Transform parent, int index)
    {
        RoadJunctionBuildData settings = junction.source;
        if (settings == null || junction.arms.Count < 3)
        {
            return false;
        }

        Material roadMaterial = null;
        float widestArm = -1f;
        for (int i = 0; i < junction.arms.Count; i++)
        {
            if (junction.arms[i].material != null &&
                junction.arms[i].width > widestArm)
            {
                widestArm = junction.arms[i].width;
                roadMaterial = junction.arms[i].material;
            }
        }
        if (roadMaterial == null)
        {
            return false;
        }

        float innerRadius = Mathf.Max(1f, settings.roundaboutIslandRadius);
        float outerRadius = innerRadius + Mathf.Max(2f, settings.roundaboutCarriagewayWidth);
        int resolution = Mathf.Clamp(settings.roundaboutResolution, 12, 96);
        var vertices = new Vector3[(resolution + 1) * 2];
        var uvs = new Vector2[vertices.Length];
        var triangles = new int[resolution * 6];

        for (int i = 0; i <= resolution; i++)
        {
            float t = i / (float)resolution;
            float angle = t * Mathf.PI * 2f;
            Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            vertices[i * 2] = junction.center + radial * innerRadius + Vector3.up * JunctionOffset;
            vertices[i * 2 + 1] = junction.center + radial * outerRadius + Vector3.up * JunctionOffset;
            uvs[i * 2] = new Vector2(t, 0f);
            uvs[i * 2 + 1] = new Vector2(t, 1f);

            if (i < resolution)
            {
                int vertex = i * 2;
                int triangle = i * 6;
                triangles[triangle] = vertex;
                triangles[triangle + 1] = vertex + 3;
                triangles[triangle + 2] = vertex + 1;
                triangles[triangle + 3] = vertex;
                triangles[triangle + 4] = vertex + 2;
                triangles[triangle + 5] = vertex + 3;
            }
        }

        Mesh ringMesh = CreateMesh("RoundaboutRing_" + index, vertices, triangles, uvs);
        GameObject roundabout = new GameObject("Roundabout_" + settings.nodeId);
        roundabout.transform.SetParent(parent, true);
        roundabout.AddComponent<MeshFilter>().sharedMesh = ringMesh;
        roundabout.AddComponent<MeshRenderer>().sharedMaterial = roadMaterial;
        Undo.RegisterCreatedObjectUndo(roundabout, "Generate Roundabout");

        if (settings.generateRoundaboutIsland)
        {
            BuildRoundaboutIsland(
                junction,
                roundabout.transform,
                index,
                innerRadius,
                resolution,
                settings.roundaboutIslandMaterial != null
                    ? settings.roundaboutIslandMaterial
                    : roadMaterial);
        }
        return true;
    }

    private static void BuildRoundaboutIsland(
        Junction junction,
        Transform parent,
        int index,
        float radius,
        int resolution,
        Material material)
    {
        var vertices = new Vector3[resolution + 1];
        var uvs = new Vector2[vertices.Length];
        var triangles = new int[resolution * 3];
        vertices[0] = junction.center + Vector3.up * (JunctionOffset + 0.002f);
        uvs[0] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < resolution; i++)
        {
            float angle = i / (float)resolution * Mathf.PI * 2f;
            Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            vertices[i + 1] = junction.center + radial * radius +
                              Vector3.up * (JunctionOffset + 0.002f);
            uvs[i + 1] = new Vector2(
                0.5f + radial.x * 0.5f,
                0.5f + radial.z * 0.5f);
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = ((i + 1) % resolution) + 1;
            triangles[i * 3 + 2] = i + 1;
        }

        Mesh mesh = CreateMesh("RoundaboutIsland_" + index, vertices, triangles, uvs);
        GameObject island = new GameObject("Island");
        island.transform.SetParent(parent, true);
        island.AddComponent<MeshFilter>().sharedMesh = mesh;
        island.AddComponent<MeshRenderer>().sharedMaterial = material;
        Undo.RegisterCreatedObjectUndo(island, "Generate Roundabout Island");
    }

    // ── Marciapiedi e segnaletica ────────────────────────────────────────────

    /// <summary>
    /// Geometria di marciapiedi, angoli e rami d'incrocio della rete, senza creare mesh
    /// (usata dall'arredo urbano). Include tutti i tratti con un profilo.
    /// </summary>
    public static RoadDetailResult ComputeDetailGeometry(RoadNetworkBuildRequest request)
    {
        if (request == null || request.paths == null)
        {
            return new RoadDetailResult();
        }
        Dictionary<int, RoadJunctionBuildData> roundaboutNodes = CollectRoundaboutNodes(request);
        List<RoadPathBuildData> paths = PreparePaths(request, roundaboutNodes, new List<string>(), false);
        return BuildDetailGeometry(paths, roundaboutNodes.Keys, false);
    }

    /// <summary>Pulisce i punti e accorcia i tratti alle rotonde.</summary>
    private static List<RoadPathBuildData> PreparePaths(RoadNetworkBuildRequest request,
        Dictionary<int, RoadJunctionBuildData> roundaboutNodes, List<string> messages, bool requireMaterial)
    {
        var validPaths = new List<RoadPathBuildData>();
        for (int i = 0; i < request.paths.Count; i++)
        {
            RoadPathBuildData path = request.paths[i];
            List<Vector3> points = SanitizePoints(path.points);
            if (points.Count < 2)
            {
                messages.Add("Segmento " + path.segmentId + " ignorato: punti insufficienti.");
                continue;
            }
            if (requireMaterial && path.material == null)
            {
                messages.Add("Segmento " + path.segmentId + " ignorato: materiale assente.");
                continue;
            }

            RoadJunctionBuildData startRoundabout;
            RoadJunctionBuildData endRoundabout;
            float trimStart = roundaboutNodes.TryGetValue(path.startNodeId, out startRoundabout)
                ? startRoundabout.GetRoundaboutConnectionRadius(path.width)
                : 0f;
            float trimEnd = roundaboutNodes.TryGetValue(path.endNodeId, out endRoundabout)
                ? endRoundabout.GetRoundaboutConnectionRadius(path.width)
                : 0f;
            if (!TryTrimPath(points, trimStart, trimEnd, out points))
            {
                messages.Add(
                    "Segmento " + path.segmentId +
                    " ignorato: troppo corto per lo spazio richiesto dalla rotonda.");
                continue;
            }
            validPaths.Add(CopyWithPoints(path, points));
        }
        return validPaths;
    }

    private static RoadDetailResult BuildDetailGeometry(
        List<RoadPathBuildData> paths, ICollection<int> roundaboutNodes, bool onlyWithMaterials)
    {
        var detailPaths = new List<RoadDetailPath>();
        for (int i = 0; i < paths.Count; i++)
        {
            RoadPathBuildData path = paths[i];
            RoadProfile profile = path.profile;
            if (profile == null || (onlyWithMaterials && !NeedsDetails(profile)))
            {
                continue;
            }
            detailPaths.Add(new RoadDetailPath
            {
                segmentId = path.segmentId,
                startNodeId = path.startNodeId,
                endNodeId = path.endNodeId,
                points = path.points,
                section = RoadCrossSection.FromProfile(profile, path.width),
                key = profile,
                level = profile.hierarchyLevel
            });
        }
        return detailPaths.Count > 0
            ? RoadDetailGeometry.Build(detailPaths, roundaboutNodes)
            : new RoadDetailResult();
    }

    private static bool NeedsDetails(RoadProfile profile)
    {
        bool sidewalks = profile.HasSidewalks && profile.sidewalkMaterial != null;
        bool markings = profile.markingMaterial != null || profile.centerLineMaterial != null;
        return sidewalks || markings;
    }

    private static List<Vector3> GetJunctionCoverage(RoadDetailResult details, Junction junction)
    {
        if (details == null || junction.source == null)
        {
            return null;
        }
        List<Vector3> coverage;
        return details.junctionCoverage.TryGetValue(junction.source.nodeId, out coverage)
            ? coverage
            : null;
    }

    private static Material GetDetailMaterial(RoadDetailMesh detail)
    {
        RoadProfile profile = detail.key as RoadProfile;
        if (profile == null)
        {
            return null;
        }
        switch (detail.kind)
        {
            case RoadDetailKind.Sidewalk:
                return profile.HasSidewalks ? profile.sidewalkMaterial : null;
            case RoadDetailKind.Curb:
                return profile.HasSidewalks
                    ? (profile.curbMaterial != null ? profile.curbMaterial : profile.sidewalkMaterial)
                    : null;
            case RoadDetailKind.Marking:
                return profile.markingMaterial;
            case RoadDetailKind.CenterLine:
                return profile.centerLineMaterial != null
                    ? profile.centerLineMaterial
                    : profile.markingMaterial;
            default:
                return null;
        }
    }

    /// <summary>Unisce i pezzi per tipo e materiale e crea un oggetto per gruppo (a blocchi).</summary>
    private static void CreateDetailObjects(
        RoadDetailResult details, Transform parent, RoadMeshBuildResult result)
    {
        if (details == null || details.meshes.Count == 0)
        {
            return;
        }

        var groups = new Dictionary<KeyValuePair<RoadDetailKind, Material>, List<RoadDetailMesh>>();
        var order = new List<KeyValuePair<RoadDetailKind, Material>>();
        for (int i = 0; i < details.meshes.Count; i++)
        {
            RoadDetailMesh detail = details.meshes[i];
            if (detail.triangles.Count == 0)
            {
                continue;
            }
            Material material = GetDetailMaterial(detail);
            if (material == null)
            {
                continue;
            }
            var key = new KeyValuePair<RoadDetailKind, Material>(detail.kind, material);
            List<RoadDetailMesh> list;
            if (!groups.TryGetValue(key, out list))
            {
                list = new List<RoadDetailMesh>();
                groups.Add(key, list);
                order.Add(key);
            }
            list.Add(detail);
        }
        if (order.Count == 0)
        {
            return;
        }

        GameObject detailRoot = new GameObject("RoadDetails");
        detailRoot.transform.SetParent(parent, true);
        Undo.RegisterCreatedObjectUndo(detailRoot, "Generate Road Details");

        for (int g = 0; g < order.Count; g++)
        {
            KeyValuePair<RoadDetailKind, Material> key = order[g];
            List<RoadDetailMesh> pieces = groups[key];
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            int chunk = 0;
            for (int p = 0; p <= pieces.Count; p++)
            {
                bool flush = p == pieces.Count ||
                    (vertices.Count > 0 && vertices.Count + pieces[p].vertices.Count > MaxDetailVerticesPerMesh);
                if (flush && vertices.Count > 0)
                {
                    string name = key.Key + "_" + key.Value.name + (chunk > 0 ? "_" + chunk : string.Empty);
                    CreateDetailObject(name, vertices, triangles, uvs, key.Value, detailRoot.transform);
                    result.detailMeshesGenerated++;
                    chunk++;
                    vertices.Clear();
                    uvs.Clear();
                    triangles.Clear();
                }
                if (p == pieces.Count)
                {
                    break;
                }
                RoadDetailMesh piece = pieces[p];
                int offset = vertices.Count;
                vertices.AddRange(piece.vertices);
                for (int v = 0; v < piece.vertices.Count; v++)
                {
                    uvs.Add(v < piece.uvs.Count ? piece.uvs[v] : Vector2.zero);
                }
                for (int t = 0; t < piece.triangles.Count; t++)
                {
                    triangles.Add(piece.triangles[t] + offset);
                }
            }
        }

        result.sidewalkCornersGenerated += details.sidewalkCorners;
        result.crosswalksGenerated += details.crosswalks;
    }

    private static void CreateDetailObject(string name, List<Vector3> vertices, List<int> triangles,
        List<Vector2> uvs, Material material, Transform parent)
    {
        var mesh = new Mesh { name = name };
        if (vertices.Count > 65000)
        {
            mesh.indexFormat = IndexFormat.UInt32;
        }
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, true);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        Undo.RegisterCreatedObjectUndo(go, "Generate Road Details");
    }

    private static Dictionary<int, RoadJunctionBuildData> CollectRoundaboutNodes(
        RoadNetworkBuildRequest request)
    {
        var result = new Dictionary<int, RoadJunctionBuildData>();
        if (request.junctions == null)
        {
            return result;
        }
        for (int i = 0; i < request.junctions.Count; i++)
        {
            RoadJunctionBuildData junction = request.junctions[i];
            int connections = junction.connectedSegmentIds != null
                ? junction.connectedSegmentIds.Count
                : 0;
            if (junction.IsRoundabout(connections))
            {
                result[junction.nodeId] = junction;
            }
        }
        return result;
    }

    private static bool TryTrimPath(
        List<Vector3> source,
        float startDistance,
        float endDistance,
        out List<Vector3> result)
    {
        result = source;
        startDistance = Mathf.Max(0f, startDistance);
        endDistance = Mathf.Max(0f, endDistance);
        float totalLength = 0f;
        for (int i = 1; i < source.Count; i++)
        {
            totalLength += Vector3.Distance(source[i - 1], source[i]);
        }
        if (totalLength <= startDistance + endDistance + PointEpsilon)
        {
            return false;
        }

        List<Vector3> trimmed = TrimFromStart(source, startDistance);
        trimmed.Reverse();
        trimmed = TrimFromStart(trimmed, endDistance);
        trimmed.Reverse();
        result = SanitizePoints(trimmed);
        return result.Count >= 2;
    }

    private static List<Vector3> TrimFromStart(List<Vector3> source, float distance)
    {
        if (distance <= PointEpsilon)
        {
            return new List<Vector3>(source);
        }

        float remaining = distance;
        for (int i = 1; i < source.Count; i++)
        {
            Vector3 a = source[i - 1];
            Vector3 b = source[i];
            float length = Vector3.Distance(a, b);
            if (remaining < length)
            {
                var result = new List<Vector3>(source.Count - i + 1)
                {
                    Vector3.Lerp(a, b, remaining / length)
                };
                for (int p = i; p < source.Count; p++)
                {
                    result.Add(source[p]);
                }
                return result;
            }
            remaining -= length;
        }
        return new List<Vector3>();
    }

    private static JunctionArm CreateArm(RoadPathBuildData path, Vector3 direction)
    {
        return new JunctionArm
        {
            direction = direction,
            width = Mathf.Max(0.1f, path.width),
            clearance = Mathf.Max(0f, path.intersectionClearance),
            material = path.material
        };
    }

    private static void AddArmIfUnique(Junction junction, JunctionArm arm)
    {
        for (int i = 0; i < junction.arms.Count; i++)
        {
            if (Vector3.Dot(junction.arms[i].direction, arm.direction) > 0.995f &&
                Mathf.Abs(junction.arms[i].width - arm.width) < 0.05f)
            {
                return;
            }
        }
        junction.arms.Add(arm);
    }

    private static List<Vector3> SanitizePoints(IReadOnlyList<Vector3> source)
    {
        var result = new List<Vector3>();
        if (source == null)
        {
            return result;
        }

        float threshold = PointEpsilon * PointEpsilon;
        for (int i = 0; i < source.Count; i++)
        {
            if (result.Count == 0 || (source[i] - result[result.Count - 1]).sqrMagnitude > threshold)
            {
                result.Add(source[i]);
            }
        }
        return result;
    }

    private static RoadPathBuildData CopyWithPoints(RoadPathBuildData source, List<Vector3> points)
    {
        return new RoadPathBuildData
        {
            segmentId = source.segmentId,
            startNodeId = source.startNodeId,
            endNodeId = source.endNodeId,
            width = source.width,
            intersectionClearance = source.intersectionClearance,
            profile = source.profile,
            material = source.material,
            points = points
        };
    }

    private static Mesh CreateMesh(string name, Vector3[] vertices, int[] triangles, Vector2[] uvs)
    {
        var mesh = new Mesh
        {
            name = name,
            vertices = vertices,
            triangles = triangles,
            uv = uvs
        };
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Vector3 FlatDirection(Vector3 direction)
    {
        direction.y = 0f;
        return direction.sqrMagnitude > 0.000001f ? direction.normalized : Vector3.forward;
    }

    private static float Cross(Vector2 a, Vector2 b)
    {
        return a.x * b.y - a.y * b.x;
    }

    private static List<Vector3> ConvexHullXZ(List<Vector3> points)
    {
        points.Sort((left, right) =>
        {
            int x = left.x.CompareTo(right.x);
            return x != 0 ? x : left.z.CompareTo(right.z);
        });

        var hull = new List<Vector3>();
        for (int i = 0; i < points.Count; i++)
        {
            while (hull.Count >= 2 && HullCross(hull[hull.Count - 2], hull[hull.Count - 1], points[i]) <= 0f)
                hull.RemoveAt(hull.Count - 1);
            hull.Add(points[i]);
        }

        int lowerCount = hull.Count;
        for (int i = points.Count - 2; i >= 0; i--)
        {
            while (hull.Count > lowerCount &&
                   HullCross(hull[hull.Count - 2], hull[hull.Count - 1], points[i]) <= 0f)
                hull.RemoveAt(hull.Count - 1);
            hull.Add(points[i]);
        }
        if (hull.Count > 1)
            hull.RemoveAt(hull.Count - 1);
        return hull;
    }

    private static float HullCross(Vector3 a, Vector3 b, Vector3 c)
    {
        return (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);
    }
}
}
