using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Roads;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Rendering;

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
            LogAssert.Expect(
                LogType.Warning,
                $"[CityManager] Segmento tra {b.id} e {a.id} già esiste!");
            CitySegment duplicate = manager.AddSegment(b.id, a.id);

            Assert.That(duplicate, Is.SameAs(first));
            Assert.That(cityData.segments.Count, Is.EqualTo(1));
        }
        finally
        {
            manager.EndBulkEdit();
        }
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
        LogAssert.Expect(
            LogType.Warning,
            "[CityManager] CityData non assegnato! Crea un asset CityData e assegnalo nell'Inspector.");
        return managerObject.AddComponent<CityManager>();
    }
}
}
