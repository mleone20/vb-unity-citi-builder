using NUnit.Framework;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.TestTools;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Roads;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Editor.Tools;
using BSCCityBuilder.Config;
using BSCCityBuilder.Components;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Plugins.Default;

namespace BSCCityBuilder.Editor.Roads.Tests
{
public sealed class CityRoadMeshGenerationHostTests
{
    private GameObject managerObject;
    private CityData cityData;

    [SetUp]
    public void SetUp()
    {
        managerObject = new GameObject("City Manager Test");
        cityData = ScriptableObject.CreateInstance<CityData>();
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(managerObject);
        Object.DestroyImmediate(cityData);
    }

    [Test]
    public void CreateRequest_StraightSegmentProducesOneGeNaCurvePath()
    {
        CityManager manager = CreateManagerWithNodes();
        cityData.segments.Add(new CitySegment(10, 1, 2, 6f));

        RoadNetworkBuildRequest request = CityRoadMeshGenerationHost.CreateRequest(manager);

        Assert.That(request, Is.Not.Null);
        Assert.That(request.paths.Count, Is.EqualTo(1));
        Assert.That(request.paths[0].points.Count, Is.EqualTo(2));
        Assert.That(request.paths[0].hasBezierControls, Is.False);
    }

    [Test]
    public void CreateRequest_BezierSegmentPreservesControlPoints()
    {
        CityManager manager = CreateManagerWithNodes();
        var segment = new CitySegment(10, 1, 2, 6f)
        {
            geometryType = CitySegmentGeometryType.Bezier,
            controlPointA = new Vector3(3f, 0f, 8f),
            controlPointB = new Vector3(7f, 0f, -4f)
        };
        cityData.segments.Add(segment);

        RoadNetworkBuildRequest request = CityRoadMeshGenerationHost.CreateRequest(manager);
        RoadPathBuildData path = request.paths[0];

        Assert.That(path.hasBezierControls, Is.True);
        Assert.That(path.controlPointA, Is.EqualTo(segment.controlPointA));
        Assert.That(path.controlPointB, Is.EqualTo(segment.controlPointB));
        Assert.That(path.points.Count, Is.GreaterThan(2));
    }

    [Test]
    public void CreateRequest_PreservesDifferentRoadProfilesPerSegment()
    {
        CityManager manager = AddCityManager();
        manager.SetCityData(cityData);
        CityNode a = manager.AddNode(Vector3.zero);
        CityNode b = manager.AddNode(Vector3.right * 10f);
        CityNode c = manager.AddNode(Vector3.right * 20f);
        RoadProfile local = ScriptableObject.CreateInstance<RoadProfile>();
        RoadProfile highway = ScriptableObject.CreateInstance<RoadProfile>();
        try
        {
            CitySegment first = manager.AddSegment(a.id, b.id);
            CitySegment second = manager.AddSegment(b.id, c.id);
            first.roadProfile = local;
            second.roadProfile = highway;

            RoadNetworkBuildRequest request = CityRoadMeshGenerationHost.CreateRequest(manager);

            Assert.That(request.paths.Count, Is.EqualTo(2));
            Assert.That(request.paths[0].profile, Is.SameAs(local));
            Assert.That(request.paths[1].profile, Is.SameAs(highway));
        }
        finally
        {
            Object.DestroyImmediate(local);
            Object.DestroyImmediate(highway);
        }
    }

    [Test]
    public void GeNaMixedProfileJunction_CreatesPatchWithoutSplittingRoads()
    {
        RoadProfile main = ScriptableObject.CreateInstance<RoadProfile>();
        RoadProfile local = ScriptableObject.CreateInstance<RoadProfile>();
        GameObject patchParent = new GameObject("Patch Parent");
        Material material = new Material(Shader.Find("Hidden/InternalErrorShader"));
        try
        {
            main.hierarchyLevel = RoadHierarchyLevel.MainRoad;
            main.roadWidth = 13f;
            main.intersectionClearanceRadius = 9f;
            main.meshMaterial = material;
            local.hierarchyLevel = RoadHierarchyLevel.LocalStreet;
            local.roadWidth = 8f;
            local.intersectionClearanceRadius = 6f;

            const int junctionId = 10;
            var paths = new List<RoadPathBuildData>
            {
                CreateTestPath(1, junctionId, 11, Vector3.zero, Vector3.forward * 20f, main),
                CreateTestPath(2, 12, junctionId, Vector3.back * 20f, Vector3.zero, main),
                CreateTestPath(3, junctionId, 13, Vector3.zero, Vector3.right * 20f, local),
                CreateTestPath(4, 14, junctionId, Vector3.left * 20f, Vector3.zero, local)
            };
            var request = new RoadNetworkBuildRequest
            {
                paths = paths,
                junctions = new[]
                {
                    new RoadJunctionBuildData
                    {
                        nodeId = junctionId,
                        position = Vector3.zero,
                        connectedSegmentIds = new[] { 1, 2, 3, 4 }
                    }
                }
            };

            // Pianificazione, taglio delle strade e superficie d'incrocio sono tre passi distinti.
            const BindingFlags Private = BindingFlags.Static | BindingFlags.NonPublic;
            System.Type engine = typeof(BSCCityBuilder.Editor.Roads.GeNa.GeNaRoadMeshGenerationEngine);
            MethodInfo plan = engine.GetMethod("PlanMixedJunctions", Private);
            MethodInfo trim = engine.GetMethod("TrimPathsAtMixedJunctions", Private);
            MethodInfo build = engine.GetMethod("BuildMixedJunctionSurfaces", Private);
            Assert.That(plan, Is.Not.Null);
            Assert.That(trim, Is.Not.Null);
            Assert.That(build, Is.Not.Null);

            var report = new RoadMeshBuildResult();
            var plans = (System.Collections.IList)plan.Invoke(null, new object[] { request, paths, new GeNaRoadMeshSettings(), true });
            Assert.That(plans.Count, Is.EqualTo(1), "Un incrocio tra due tipi di strada.");

            var trimmed = (List<RoadPathBuildData>)trim.Invoke(null, new object[] { paths, plans, report });
            // Le strade non vengono spezzate: stessi tratti, solo accorciati prima dell'incrocio.
            Assert.That(trimmed.Count, Is.EqualTo(4));
            for (int i = 0; i < trimmed.Count; i++)
            {
                Assert.That(trimmed[i].segmentId, Is.EqualTo(i + 1));
                Assert.That(trimmed[i].startNodeId == junctionId || trimmed[i].endNodeId == junctionId, Is.False,
                    "Il tratto tagliato non è più collegato al nodo dell'incrocio.");
                float closest = Mathf.Min(trimmed[i].points[0].magnitude,
                    trimmed[i].points[trimmed[i].points.Count - 1].magnitude);
                Assert.That(closest, Is.GreaterThan(0.25f), "La strada si ferma al bordo dell'incrocio.");
            }
            Assert.That(paths[0].points[0], Is.EqualTo(Vector3.zero), "I tratti originali restano intatti.");

            int generated = (int)build.Invoke(null, new object[] { plans, patchParent.transform, report });
            Assert.That(generated, Is.EqualTo(1));
            Assert.That(patchParent.transform.childCount, Is.EqualTo(1));
            Transform patchRoot = patchParent.transform.GetChild(0);
            Assert.That(patchRoot.childCount, Is.EqualTo(1));
            MeshFilter filter = patchRoot.GetChild(0).GetComponent<MeshFilter>();
            Assert.That(filter, Is.Not.Null);
            Assert.That(filter.sharedMesh, Is.Not.Null);
            Assert.That(filter.sharedMesh.vertexCount, Is.GreaterThanOrEqualTo(5));
        }
        finally
        {
            Object.DestroyImmediate(patchParent);
            Object.DestroyImmediate(material);
            Object.DestroyImmediate(main);
            Object.DestroyImmediate(local);
        }
    }

    [Test]
    public void GeNaSettings_AreStoredOnCityManager()
    {
        CityManager manager = AddCityManager();

        GeNaRoadMeshSettings settings = manager.GetGeNaRoadMeshSettings();
        settings.smoothStrength = 0.42f;
        settings.profileMappings.Add(new GeNaRoadProfileMapping());

        Assert.That(manager.GetGeNaRoadMeshSettings(), Is.SameAs(settings));
        Assert.That(manager.GetGeNaRoadMeshSettings().smoothStrength, Is.EqualTo(0.42f));
        Assert.That(manager.GetGeNaRoadMeshSettings().profileMappings.Count, Is.EqualTo(1));
    }

    [Test]
    public void SplitStraightSegment_CreatesSelectedNodeAndTwoSegments()
    {
        CityManager manager = AddCityManager();
        manager.SetCityData(cityData);
        CityNode a = manager.AddNode(Vector3.zero);
        CityNode b = manager.AddNode(new Vector3(10f, 0f, 0f));
        CitySegment source = manager.AddSegment(a.id, b.id);

        CityNode inserted = manager.SplitSegment(source.id, 0.25f);

        Assert.That(inserted, Is.Not.Null);
        Assert.That(inserted.position, Is.EqualTo(new Vector3(2.5f, 0f, 0f)));
        Assert.That(cityData.nodes.Count, Is.EqualTo(3));
        Assert.That(cityData.segments.Count, Is.EqualTo(2));
        Assert.That(inserted.connectedSegmentIDs.Count, Is.EqualTo(2));
        Assert.That(manager.GetSelectedNodeID(), Is.EqualTo(inserted.id));
    }

    [Test]
    public void SplitBezierSegment_PreservesOriginalCurve()
    {
        CityManager manager = AddCityManager();
        manager.SetCityData(cityData);
        CityNode a = manager.AddNode(Vector3.zero);
        CityNode b = manager.AddNode(new Vector3(12f, 0f, 2f));
        CitySegment source = manager.AddSegment(a.id, b.id);
        source.geometryType = CitySegmentGeometryType.Bezier;
        source.controlPointA = new Vector3(2f, 0f, 8f);
        source.controlPointB = new Vector3(9f, 0f, -5f);
        Vector3 p0 = a.position;
        Vector3 p1 = source.controlPointA;
        Vector3 p2 = source.controlPointB;
        Vector3 p3 = b.position;

        const float splitT = 0.4f;
        CityNode inserted = manager.SplitSegment(source.id, splitT);
        CitySegment left = cityData.GetSegment(a.connectedSegmentIDs[0]);
        CitySegment right = cityData.GetSegment(b.connectedSegmentIDs[0]);

        Assert.That(
            Vector3.Distance(inserted.position, EvaluateBezier(p0, p1, p2, p3, splitT)),
            Is.LessThan(0.0001f));
        Assert.That(left.IsCurved(), Is.True);
        Assert.That(right.IsCurved(), Is.True);
        Assert.That(
            Vector3.Distance(
                CityRoadGeometry.EvaluatePoint(cityData, left, 0.5f),
                EvaluateBezier(p0, p1, p2, p3, splitT * 0.5f)),
            Is.LessThan(0.0001f));
        Assert.That(
            Vector3.Distance(
                CityRoadGeometry.EvaluatePoint(cityData, right, 0.5f),
                EvaluateBezier(p0, p1, p2, p3, splitT + (1f - splitT) * 0.5f)),
            Is.LessThan(0.0001f));
    }

    [Test]
    public void IdGeneration_SkipsIdsAlreadyPresentInLoadedData()
    {
        CityManager manager = AddCityManager();
        manager.SetCityData(cityData);
        cityData.nodes.Add(new CityNode(0, Vector3.zero));
        cityData.nodes.Add(new CityNode(1, Vector3.one));

        CityNode added = manager.AddNode(Vector3.right);

        Assert.That(added.id, Is.EqualTo(2));
    }

    [Test]
    public void BulkEdit_SpatialLookupFindsNodesAddedDuringGeneration()
    {
        CityManager manager = AddCityManager();
        manager.SetCityData(cityData);
        manager.BeginBulkEdit("Bulk test");
        try
        {
            CityNode first = manager.AddNode(new Vector3(10f, 3f, 20f));
            CityNode found = manager.FindNearestNode(new Vector3(10.3f, 30f, 20.2f), 0.5f);

            Assert.That(found, Is.SameAs(first));
        }
        finally
        {
            manager.EndBulkEdit();
        }
    }

    [Test]
    public void BulkEdit_DuplicateSegmentUsesPairIndexInBothDirections()
    {
        CityManager manager = AddCityManager();
        manager.SetCityData(cityData);
        manager.BeginBulkEdit("Bulk test");
        try
        {
            CityNode a = manager.AddNode(Vector3.zero);
            CityNode b = manager.AddNode(Vector3.right * 10f);
            CitySegment first = manager.AddSegment(a.id, b.id);
            // Il doppione restituisce il tratto esistente, senza avvisi (durante il bulk edit è normale).
            CitySegment duplicate = manager.AddSegment(b.id, a.id);

            Assert.That(duplicate, Is.SameAs(first));
            Assert.That(cityData.segments.Count, Is.EqualTo(1));
            LogAssert.NoUnexpectedReceived();
        }
        finally
        {
            manager.EndBulkEdit();
        }
    }

    [Test]
    public void BlockDetector_FindsOneInteriorFacePerDisconnectedComponent()
    {
        CityManager manager = AddCityManager();
        manager.SetCityData(cityData);
        AddSquare(manager, Vector3.zero, 10f);
        AddSquare(manager, Vector3.right * 30f, 10f);

        var blocks = CityBlockDetector.DetectBlocks(cityData);

        Assert.That(blocks.Count, Is.EqualTo(2));
    }

    [Test]
    public void BlockDetector_PreservesBezierGeometryInBoundary()
    {
        CityManager manager = AddCityManager();
        manager.SetCityData(cityData);
        CityNode a = manager.AddNode(new Vector3(0f, 0f, 0f));
        CityNode b = manager.AddNode(new Vector3(10f, 0f, 0f));
        CityNode c = manager.AddNode(new Vector3(10f, 0f, 10f));
        CityNode d = manager.AddNode(new Vector3(0f, 0f, 10f));
        CitySegment curved = manager.AddSegment(a.id, b.id);
        curved.geometryType = CitySegmentGeometryType.Bezier;
        curved.controlPointA = new Vector3(3f, 0f, -3f);
        curved.controlPointB = new Vector3(7f, 0f, -3f);
        manager.AddSegment(b.id, c.id);
        manager.AddSegment(c.id, d.id);
        manager.AddSegment(d.id, a.id);

        var blocks = CityBlockDetector.DetectBlocks(cityData);

        Assert.That(blocks.Count, Is.EqualTo(1));
        Assert.That(blocks[0].Count, Is.GreaterThan(4));
    }

    [Test]
    public void Planarizer_SplitsCrossingRoadsIntoSharedIntersection()
    {
        CityManager manager = AddCityManager();
        manager.SetCityData(cityData);
        CityNode left = manager.AddNode(new Vector3(-10f, 0f, 0f));
        CityNode right = manager.AddNode(new Vector3(10f, 0f, 0f));
        CityNode down = manager.AddNode(new Vector3(0f, 0f, -10f));
        CityNode up = manager.AddNode(new Vector3(0f, 0f, 10f));
        manager.AddSegment(left.id, right.id);
        manager.AddSegment(down.id, up.id);

        int splitRoads = CityRoadPlanarizer.Planarize(manager, 0.25f);

        Assert.That(splitRoads, Is.EqualTo(2));
        Assert.That(cityData.nodes.Count, Is.EqualTo(5));
        Assert.That(cityData.segments.Count, Is.EqualTo(4));
        Assert.That(manager.FindNearestNode(Vector3.zero, 0.1f), Is.Not.Null);
    }

    [Test]
    public void Planarizer_DoesNotJoinGradeSeparatedRoads()
    {
        CityManager manager = AddCityManager();
        manager.SetCityData(cityData);
        CityNode left = manager.AddNode(new Vector3(-10f, 0f, 0f));
        CityNode right = manager.AddNode(new Vector3(10f, 0f, 0f));
        CityNode down = manager.AddNode(new Vector3(0f, 8f, -10f));
        CityNode up = manager.AddNode(new Vector3(0f, 8f, 10f));
        manager.AddSegment(left.id, right.id);
        manager.AddSegment(down.id, up.id);

        int splitRoads = CityRoadPlanarizer.Planarize(manager, 0.25f);

        Assert.That(splitRoads, Is.EqualTo(0));
        Assert.That(cityData.nodes.Count, Is.EqualTo(4));
        Assert.That(cityData.segments.Count, Is.EqualTo(2));
    }

    [Test]
    public void AmericanRoadNetwork_UsesRotationAndLeavesNoOrphanNodes()
    {
        CityManager manager = AddCityManager();
        manager.SetCityData(cityData);
        AmericanCityConfig config = ScriptableObject.CreateInstance<AmericanCityConfig>();
        try
        {
            config.maxGenerationRadius = 260f;
            config.majorGridSpacing = 130f;
            config.localStreetSpacing = 55f;
            config.localStreetMaxRadius = 240f;
            config.gridRotationDegrees = 27f;
            config.localStreetContinuity = 0.72f;
            config.alleyEnabled = false;
            config.highwayCount = 1;
            config.mergeThreshold = 1f;
            config.snapRadius = 2f;

            manager.BeginBulkEdit("Generate test city");
            try
            {
                new AmericanRoadNetworkPlugin().GenerateRoadNetwork(new CityGenerationContext
                {
                    manager = manager,
                    cityData = cityData,
                    config = config
                });
            }
            finally
            {
                manager.EndBulkEdit();
            }

            Assert.That(cityData.nodes.Count, Is.GreaterThan(4));
            Assert.That(cityData.segments.Count, Is.GreaterThan(2));
            Assert.That(cityData.nodes, Has.All.Matches<CityNode>(
                node => node != null && node.connectedSegmentIDs.Count > 0));
            Assert.That(cityData.nodes, Has.Some.Matches<CityNode>(
                node => Mathf.Abs(node.position.x) > 1f && Mathf.Abs(node.position.z) > 1f));
        }
        finally
        {
            Object.DestroyImmediate(config);
        }
    }

    [Test]
    public void FrontageLots_AlwaysContainAssignedPrefabFootprint()
    {
        ZoneType zone = ScriptableObject.CreateInstance<ZoneType>();
        GameObject largeObject = new GameObject("Large Lot Prefab");
        GameObject smallObject = new GameObject("Small Lot Prefab");
        try
        {
            CityBuilderPrefab large = largeObject.AddComponent<CityBuilderPrefab>();
            large.autoComputeFromRenderers = false;
            large.footprintSize = new Vector2(13f, 8f);
            CityBuilderPrefab small = smallObject.AddComponent<CityBuilderPrefab>();
            small.autoComputeFromRenderers = false;
            small.footprintSize = new Vector2(7f, 6f);
            zone.buildingPrefabEntries.Add(new ZonePrefabSpawnEntry { prefab = largeObject, spawnProbability = 1f });
            zone.buildingPrefabEntries.Add(new ZonePrefabSpawnEntry { prefab = smallObject, spawnProbability = 1f });
            var block = new CityBlock(1)
            {
                vertices = new System.Collections.Generic.List<Vector3>
                {
                    new Vector3(0f, 0f, 0f), new Vector3(30f, 0f, 0f),
                    new Vector3(30f, 0f, 30f), new Vector3(0f, 0f, 30f)
                }
            };
            cityData.globalRoadWidth = 2f;

            var lots = CityLotGenerator.GenerateFrontageLotsForBlock(
                block, zone, 0, cityData, false, new DefaultLotSelectionPlugin());

            Assert.That(lots.Count, Is.GreaterThan(0));
            for (int i = 0; i < lots.Count; i++)
            {
                Vector2 expected = lots[i].assignedPrefabIndex == 0
                    ? large.GetAlignedFootprintSize()
                    : small.GetAlignedFootprintSize();
                Assert.That(Vector3.Distance(lots[i].vertices[0], lots[i].vertices[1]),
                    Is.GreaterThanOrEqualTo(expected.x * 0.98f));
                Assert.That(Vector3.Distance(lots[i].vertices[0], lots[i].vertices[3]),
                    Is.GreaterThanOrEqualTo(expected.y * 0.98f));
            }
        }
        finally
        {
            Object.DestroyImmediate(largeObject);
            Object.DestroyImmediate(smallObject);
            Object.DestroyImmediate(zone);
        }
    }

    private static void AddSquare(CityManager manager, Vector3 origin, float size)
    {
        CityNode a = manager.AddNode(origin);
        CityNode b = manager.AddNode(origin + Vector3.right * size);
        CityNode c = manager.AddNode(origin + new Vector3(size, 0f, size));
        CityNode d = manager.AddNode(origin + Vector3.forward * size);
        manager.AddSegment(a.id, b.id);
        manager.AddSegment(b.id, c.id);
        manager.AddSegment(c.id, d.id);
        manager.AddSegment(d.id, a.id);
    }

    private static RoadPathBuildData CreateTestPath(
        int segmentId,
        int startNodeId,
        int endNodeId,
        Vector3 start,
        Vector3 end,
        RoadProfile profile)
    {
        return new RoadPathBuildData
        {
            segmentId = segmentId,
            startNodeId = startNodeId,
            endNodeId = endNodeId,
            width = profile.roadWidth,
            intersectionClearance = profile.intersectionClearanceRadius,
            profile = profile,
            material = profile.meshMaterial,
            points = new[] { start, end }
        };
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

    private CityManager CreateManagerWithNodes()
    {
        CityManager manager = AddCityManager();
        manager.SetCityData(cityData);
        cityData.nodes.Add(new CityNode(1, Vector3.zero));
        cityData.nodes.Add(new CityNode(2, new Vector3(10f, 0f, 0f)));
        return manager;
    }

    private CityManager AddCityManager()
    {
        return managerObject.AddComponent<CityManager>();
    }
}
}
