using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Editor.Tools;

namespace BSCCityBuilder.Editor.Roads
{
public static class CityRoadMeshGenerationHost
{
    private const string DefaultOutputName = "Generated Roads";

    public static string GetActiveEngineId(CityManager manager)
    {
        CityStyleUtility.EnsureRoadMeshesInStyle(manager);
        string id = manager != null ? manager.GetRoadMeshEngineId() : null;
        return string.IsNullOrWhiteSpace(id) ? "bsc.default-road-mesh" : id;
    }

    public static void SetActiveEngineId(CityManager manager, string engineId)
    {
        if (manager == null)
        {
            return;
        }
        CityStyleUtility.EnsureRoadMeshesInStyle(manager);
        Object owner = manager.GetRoadMeshSettingsOwner();
        Undo.RecordObject(owner, "Set Road Mesh Engine");
        manager.SetRoadMeshEngineId(engineId);
        EditorUtility.SetDirty(owner);
    }

    public static RoadMeshBuildResult Build(CityManager manager)
    {
        RoadNetworkBuildRequest request = CreateRequest(manager);
        if (request == null)
        {
            return Failure("CityManager o CityData non validi.");
        }

        IRoadMeshGenerationEngine engine = CityRoadMeshEngineRegistry.Create(GetActiveEngineId(manager));
        if (engine == null)
        {
            return Failure("Nessun motore di generazione stradale disponibile.");
        }

        return engine.Build(request) ?? Failure("Il motore non ha restituito un risultato.");
    }

    public static bool Clear(CityManager manager)
    {
        RoadNetworkBuildRequest request = CreateRequest(manager);
        IRoadMeshGenerationEngine engine = CityRoadMeshEngineRegistry.Create(GetActiveEngineId(manager));
        // Il suolo degli isolati è generato con le strade ma vive in un oggetto a parte.
        BlockGroundBuilder.Clear(manager);
        return request != null && engine != null && engine.Clear(request);
    }

    public static RoadNetworkBuildRequest CreateRequest(CityManager manager)
    {
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null)
        {
            return null;
        }

        CityStyle style = manager.GetStyle();
        var paths = new List<RoadPathBuildData>();
        foreach (CitySegment segment in data.segments)
        {
            if (segment == null ||
                data.GetNode(segment.nodeA_ID) == null ||
                data.GetNode(segment.nodeB_ID) == null)
            {
                continue;
            }

            var points = new List<Vector3>();
            if (segment.IsCurved())
            {
                float tolerance = Mathf.Clamp(
                    CityRoadGeometry.GetRoadWidth(data, segment) * 0.025f,
                    0.02f,
                    0.25f);
                points.Add(CityRoadGeometry.EvaluatePoint(data, segment, 0f));
                AppendAdaptiveBezier(
                    points,
                    CityRoadGeometry.EvaluatePoint(data, segment, 0f),
                    segment.controlPointA,
                    segment.controlPointB,
                    CityRoadGeometry.EvaluatePoint(data, segment, 1f),
                    tolerance,
                    0);
            }
            else
            {
                points.Add(CityRoadGeometry.EvaluatePoint(data, segment, 0f));
                points.Add(CityRoadGeometry.EvaluatePoint(data, segment, 1f));
            }

            RoadProfile profile = segment.roadProfile != null
                ? segment.roadProfile
                : data.GetDefaultRoadProfile();
            paths.Add(new RoadPathBuildData
            {
                segmentId = segment.id,
                startNodeId = segment.nodeA_ID,
                endNodeId = segment.nodeB_ID,
                width = CityRoadGeometry.GetRoadWidth(data, segment),
                intersectionClearance = profile != null ? profile.intersectionClearanceRadius : 0f,
                profile = profile,
                material = profile != null ? profile.meshMaterial : null,
                points = points,
                hasBezierControls = segment.IsCurved(),
                controlPointA = segment.controlPointA,
                controlPointB = segment.controlPointB
            });
        }

        var junctions = new List<RoadJunctionBuildData>();
        foreach (CityNode node in data.nodes)
        {
            if (node == null)
            {
                continue;
            }
            CityRoundaboutSettings roundabout = node.roundabout ?? new CityRoundaboutSettings();
            // Con uno stile il materiale dell'isola viene solo dalla tavolozza; il campo del nodo vale per le città senza stile.
            Material islandMaterial = style != null ? style.roundaboutIslandMaterial : roundabout.islandMaterial;
            junctions.Add(new RoadJunctionBuildData
            {
                nodeId = node.id,
                position = node.position,
                connectedSegmentIds = node.connectedSegmentIDs != null
                    ? new List<int>(node.connectedSegmentIDs)
                    : new List<int>(),
                junctionType = node.junctionType,
                roundaboutIslandRadius = roundabout.islandRadius,
                roundaboutCarriagewayWidth = roundabout.carriagewayWidth,
                roundaboutResolution = roundabout.resolution,
                roundaboutIslandMaterial = islandMaterial,
                generateRoundaboutIsland = roundabout.generateIsland
            });
        }

        return new RoadNetworkBuildRequest
        {
            cityName = manager.name,
            outputRootName = DefaultOutputName,
            outputParent = manager.transform,
            sourceManager = manager,
            paths = paths,
            junctions = junctions
        };
    }

    private static void AppendAdaptiveBezier(
        List<Vector3> points,
        Vector3 p0,
        Vector3 p1,
        Vector3 p2,
        Vector3 p3,
        float tolerance,
        int depth)
    {
        const int maxDepth = 8;
        float flatness = Mathf.Max(
            DistanceToLineSegment(p1, p0, p3),
            DistanceToLineSegment(p2, p0, p3));
        if (depth >= maxDepth || flatness <= tolerance)
        {
            points.Add(p3);
            return;
        }

        Vector3 p01 = (p0 + p1) * 0.5f;
        Vector3 p12 = (p1 + p2) * 0.5f;
        Vector3 p23 = (p2 + p3) * 0.5f;
        Vector3 p012 = (p01 + p12) * 0.5f;
        Vector3 p123 = (p12 + p23) * 0.5f;
        Vector3 midpoint = (p012 + p123) * 0.5f;

        AppendAdaptiveBezier(points, p0, p01, p012, midpoint, tolerance, depth + 1);
        AppendAdaptiveBezier(points, midpoint, p123, p23, p3, tolerance, depth + 1);
    }

    private static float DistanceToLineSegment(Vector3 point, Vector3 start, Vector3 end)
    {
        Vector3 segment = end - start;
        float lengthSqr = segment.sqrMagnitude;
        if (lengthSqr <= 0.000001f)
        {
            return Vector3.Distance(point, start);
        }

        float t = Mathf.Clamp01(Vector3.Dot(point - start, segment) / lengthSqr);
        return Vector3.Distance(point, start + segment * t);
    }

    private static RoadMeshBuildResult Failure(string message)
    {
        var result = new RoadMeshBuildResult();
        result.messages.Add(message);
        return result;
    }
}
}
