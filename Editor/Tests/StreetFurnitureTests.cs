using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Editor.Roads;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Arredo urbano: pianificazione lungo marciapiedi, angoli e rami d'incrocio.</summary>
public sealed class StreetFurnitureTests
{
    private readonly List<Object> disposables = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < disposables.Count; i++)
            if (disposables[i] != null) Object.DestroyImmediate(disposables[i]);
        disposables.Clear();
    }

    [Test]
    public void JunctionApproach_PlacesSignalsOnIncomingTrafficSide()
    {
        List<RoadDetailPath> paths = Crossing();
        RoadDetailResult details = RoadDetailGeometry.Build(paths);
        var rule = new StreetFurnitureRule
        {
            placement = StreetFurniturePlacement.JunctionApproach, roadLevels = RoadLevelMask.All,
            lateralOffset = 0.5f, facing = StreetFurnitureFacing.TowardIncomingTraffic
        };

        StreetFurniturePlan plan = StreetFurniturePlanner.Plan(details, new[] { rule }, 1);

        Assert.That(plan.placements.Count, Is.EqualTo(4));
        foreach (StreetFurnitureInstance instance in plan.placements)
        {
            RoadDetailPath path = paths.Find(p => p.segmentId == instance.segmentId);
            Vector3 away = Away(path, instance.nodeId);
            // Circolazione a destra: chi arriva all'incrocio ha il cordolo alla propria destra,
            // cioè a sinistra della direzione in uscita dal nodo.
            var incomingSide = new Vector3(-away.z, 0f, away.x);
            Assert.That(Vector3.Dot(instance.position, incomingSide), Is.GreaterThan(path.section.roadWidth * 0.5f));
            Vector3 forward = instance.rotation * Vector3.forward;
            Assert.That(Vector3.Dot(forward, away), Is.GreaterThan(0.99f), "il semaforo guarda i veicoli in arrivo");
        }
    }

    [Test]
    public void AlongSidewalk_StaysOnTheSidewalkAndRespectsSpacing()
    {
        List<RoadDetailPath> paths = Crossing();
        RoadDetailResult details = RoadDetailGeometry.Build(paths);
        var rule = new StreetFurnitureRule
        {
            placement = StreetFurniturePlacement.AlongSidewalk, roadLevels = RoadLevelMask.All,
            spacing = 20f, endClearance = 5f, lateralOffset = 0.6f, clearanceRadius = 0f
        };

        StreetFurniturePlan plan = StreetFurniturePlanner.Plan(details, new[] { rule }, 1);

        Assert.That(plan.placements.Count, Is.GreaterThan(16));
        foreach (StreetFurnitureInstance instance in plan.placements)
        {
            RoadDetailPath path = paths.Find(p => p.segmentId == instance.segmentId);
            float distance = DistanceToPolyline(instance.position, path.points);
            float half = path.section.roadWidth * 0.5f;
            Assert.That(distance, Is.InRange(half + 0.5f, half + 0.7f));
            Assert.That(instance.position.y, Is.EqualTo(path.section.curbHeight).Within(1e-3f));
        }
    }

    [Test]
    public void AlongSidewalk_ZoneFilterUsesTheBlockBehindTheSidewalk()
    {
        RoadDetailResult details = RoadDetailGeometry.Build(Crossing());
        var green = ScriptableObject.CreateInstance<ZoneType>();
        var other = ScriptableObject.CreateInstance<ZoneType>();
        disposables.Add(green);
        disposables.Add(other);
        var rule = new StreetFurnitureRule
        {
            placement = StreetFurniturePlacement.AlongSidewalk, roadLevels = RoadLevelMask.All,
            spacing = 20f, endClearance = 5f, clearanceRadius = 0f, onlyZones = new List<ZoneType> { green }
        };

        // Isolato "verde" solo nel quadrante x > 0, z > 0.
        StreetFurniturePlan plan = StreetFurniturePlanner.Plan(details, new[] { rule }, 1,
            p => p.x > 0f && p.z > 0f ? green : other);
        Assert.That(plan.placements.Count, Is.GreaterThan(0));
        foreach (StreetFurnitureInstance instance in plan.placements)
            Assert.That(instance.position.x > 0f && instance.position.z > 0f, Is.True,
                "solo davanti all'isolato della zona scelta");

        Assert.That(StreetFurniturePlanner.Plan(details, new[] { rule }, 1).placements.Count, Is.EqualTo(0),
            "senza la zona degli isolati il filtro non piazza nulla");
    }

    [Test]
    public void AlongSidewalk_StreetShareDecidesPerSpan()
    {
        RoadDetailResult details = RoadDetailGeometry.Build(Crossing());
        var rule = new StreetFurnitureRule
        {
            placement = StreetFurniturePlacement.AlongSidewalk, roadLevels = RoadLevelMask.All,
            spacing = 10f, endClearance = 5f, clearanceRadius = 0f, streetShare = 0.5f
        };

        int total = 0;
        for (int seed = 1; seed <= 20; seed++) total += StreetFurniturePlanner.Plan(details, new[] { rule }, seed).placements.Count;
        rule.streetShare = 1f;
        int full = 0;
        for (int seed = 1; seed <= 20; seed++) full += StreetFurniturePlanner.Plan(details, new[] { rule }, seed).placements.Count;

        Assert.That(total, Is.GreaterThan(full / 5).And.LessThan(full * 4 / 5),
            "con quota 0,5 compare circa su metà dei tratti");
        rule.streetShare = 0f;
        Assert.That(StreetFurniturePlanner.Plan(details, new[] { rule }, 1).placements.Count, Is.EqualTo(0));
    }

    [Test]
    public void Plan_IsDeterministicAndRespectsClearance()
    {
        RoadDetailResult details = RoadDetailGeometry.Build(Crossing());
        var lamp = new StreetFurnitureRule
        {
            placement = StreetFurniturePlacement.AlongSidewalk, roadLevels = RoadLevelMask.All,
            spacing = 15f, lateralOffset = 0.6f, clearanceRadius = 1f
        };
        // Regola identica: tutte le sue posizioni coincidono con quelle già occupate.
        var sameSpot = new StreetFurnitureRule
        {
            placement = StreetFurniturePlacement.AlongSidewalk, roadLevels = RoadLevelMask.All,
            spacing = 15f, lateralOffset = 0.6f, clearanceRadius = 1f
        };

        StreetFurniturePlan a = StreetFurniturePlanner.Plan(details, new[] { lamp, sameSpot }, 5);
        StreetFurniturePlan b = StreetFurniturePlanner.Plan(details, new[] { lamp, sameSpot }, 5);

        Assert.That(a.placements.Count, Is.EqualTo(b.placements.Count));
        for (int i = 0; i < a.placements.Count; i++)
            Assert.That(a.placements[i].position, Is.EqualTo(b.placements[i].position));
        Assert.That(a.placedPerRule[0], Is.GreaterThan(0));
        Assert.That(a.placedPerRule[1], Is.EqualTo(0));
        Assert.That(a.rejectedByClearance, Is.EqualTo(a.placedPerRule[0]));
        for (int i = 0; i < a.placements.Count; i++)
        for (int j = i + 1; j < a.placements.Count; j++)
            Assert.That(Vector3.Distance(a.placements[i].position, a.placements[j].position), Is.GreaterThanOrEqualTo(2f - 1e-3f));
    }

    [Test]
    public void Filters_LevelAndSidewalkWidth()
    {
        RoadDetailResult details = RoadDetailGeometry.Build(Crossing());
        var onlyHighway = new StreetFurnitureRule
        {
            placement = StreetFurniturePlacement.AlongSidewalk, roadLevels = RoadLevelMask.Highway, spacing = 10f
        };
        var wideOnly = new StreetFurnitureRule
        {
            placement = StreetFurniturePlacement.BlockCorner, roadLevels = RoadLevelMask.All, minSidewalkWidth = 10f
        };
        var corners = new StreetFurnitureRule
        {
            placement = StreetFurniturePlacement.BlockCorner, roadLevels = RoadLevelMask.All, lateralOffset = 1f
        };

        StreetFurniturePlan plan = StreetFurniturePlanner.Plan(details, new[] { onlyHighway, wideOnly, corners }, 1);

        Assert.That(plan.placedPerRule[0], Is.EqualTo(0));
        Assert.That(plan.placedPerRule[1], Is.EqualTo(0));
        Assert.That(plan.placedPerRule[2], Is.EqualTo(4));
    }

    [Test]
    public void Host_InstantiatesFurnitureFromTheCityNetwork()
    {
        RoadProfile profile = Create<RoadProfile>();
        profile.hierarchyLevel = RoadHierarchyLevel.LocalStreet;
        profile.roadWidth = 10f;
        profile.sidewalkWidth = 4f;

        var prop = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        disposables.Add(prop);
        StreetFurnitureSet set = Create<StreetFurnitureSet>();
        set.rules.Add(new StreetFurnitureRule
        {
            name = "Pali", prefabs = { prop }, placement = StreetFurniturePlacement.AlongSidewalk,
            roadLevels = RoadLevelMask.All, spacing = 20f, endClearance = 4f
        });

        var managerObject = new GameObject("Street Furniture Test");
        disposables.Add(managerObject);
        CityData data = Create<CityData>();
        CityManager manager = managerObject.AddComponent<CityManager>();
        manager.SetCityData(data);
        manager.SetStreetFurnitureSet(set);
        CityNode centre = manager.AddNode(Vector3.zero);
        foreach (Vector3 end in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
        {
            CityNode node = manager.AddNode(end * 60f);
            CitySegment segment = manager.AddSegment(centre.id, node.id);
            segment.roadProfile = profile;
            segment.width = profile.roadWidth;
        }

        StreetFurnitureHost.Result result = StreetFurnitureHost.Build(manager);
        Transform root = managerObject.transform.Find(StreetFurnitureHost.OutputRootName);

        Assert.That(result.placed, Is.GreaterThan(8));
        Assert.That(root, Is.Not.Null);
        Assert.That(root.GetComponentsInChildren<MeshRenderer>().Length, Is.EqualTo(result.placed));
        Assert.That(StreetFurnitureHost.Clear(manager), Is.True);
        Assert.That(managerObject.transform.Find(StreetFurnitureHost.OutputRootName), Is.Null);
    }

    // ── Helper ───────────────────────────────────────────────────────────────

    private T Create<T>() where T : ScriptableObject
    {
        T instance = ScriptableObject.CreateInstance<T>();
        disposables.Add(instance);
        return instance;
    }

    private static List<RoadDetailPath> Crossing()
    {
        var section = new RoadCrossSection
        {
            roadWidth = 11.3f, sidewalkWidth = 4f, curbHeight = 0.15f, curbRadius = 4f, lanesPerDirection = 1,
            laneWidth = 3.25f, parkingLaneWidth = 2.4f, laneMarkings = true, crosswalks = true, crosswalkWidth = 3f
        };
        return new List<RoadDetailPath>
        {
            Path(1, 0, 1, section, Vector3.zero, new Vector3(0, 0, 70)),
            Path(2, 0, 2, section, Vector3.zero, new Vector3(0, 0, -70)),
            Path(3, 0, 3, section, Vector3.zero, new Vector3(70, 0, 0)),
            Path(4, 4, 0, section, new Vector3(-70, 0, 0), Vector3.zero),
        };
    }

    private static RoadDetailPath Path(int id, int start, int end, RoadCrossSection section, params Vector3[] points)
    {
        return new RoadDetailPath
        {
            segmentId = id, startNodeId = start, endNodeId = end, points = points, section = section,
            key = "test", level = RoadHierarchyLevel.LocalStreet
        };
    }

    private static Vector3 Away(RoadDetailPath path, int nodeId)
    {
        IReadOnlyList<Vector3> p = path.points;
        Vector3 d = nodeId == path.startNodeId ? p[1] - p[0] : p[p.Count - 2] - p[p.Count - 1];
        d.y = 0f;
        return d.normalized;
    }

    private static float DistanceToPolyline(Vector3 p, IReadOnlyList<Vector3> points)
    {
        float best = float.MaxValue;
        var q = new Vector2(p.x, p.z);
        for (int i = 0; i < points.Count - 1; i++)
        {
            var a = new Vector2(points[i].x, points[i].z);
            var b = new Vector2(points[i + 1].x, points[i + 1].z);
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            best = Mathf.Min(best, (a + ab * t - q).magnitude);
        }
        return best;
    }
}
}
