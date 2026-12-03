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
/// <summary>Traffico statico: corsie, code agli incroci e auto in sosta.</summary>
public sealed class TrafficTests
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
    public void Lanes_FollowTheCrossSection()
    {
        List<TrafficLane> lanes = TrafficPlanner.Lanes(Section());
        // half 5.65, parcheggio 2.4 → marcia fino a 3.25: una corsia per senso centrata a 1.625.
        Assert.That(lanes.Count, Is.EqualTo(4));
        Assert.That(lanes.Exists(l => !l.parking && l.direction == 1 && Mathf.Abs(l.lateral + 1.625f) < 1e-4f), Is.True,
            "chi va nel verso del percorso tiene la destra (laterale negativo)");
        Assert.That(lanes.Exists(l => !l.parking && l.direction == -1 && Mathf.Abs(l.lateral - 1.625f) < 1e-4f), Is.True);
        Assert.That(lanes.FindAll(l => l.parking).TrueForAll(l => Mathf.Abs(Mathf.Abs(l.lateral) - 4.45f) < 1e-4f), Is.True);

        RoadCrossSection oneWay = Section();
        oneWay.oneWay = true;
        oneWay.lanesPerDirection = 2;
        Assert.That(TrafficPlanner.Lanes(oneWay).FindAll(l => !l.parking).TrueForAll(l => l.direction == 1), Is.True);
    }

    [Test]
    public void Queues_StopBeforeTheJunctionOnTheIncomingSide()
    {
        List<RoadDetailPath> paths = Crossing();
        RoadDetailResult details = RoadDetailGeometry.Build(paths);
        var rule = new TrafficRule { prefabs = { null }, roadLevels = RoadLevelMask.All, density = 0f, queueProbability = 1f, maxQueue = 3 };

        TrafficPlan plan = TrafficPlanner.Plan(details, new[] { rule }, 1);

        Assert.That(plan.vehicles.Count, Is.GreaterThanOrEqualTo(4), "almeno un veicolo in coda per ramo");
        foreach (TrafficInstance vehicle in plan.vehicles)
        {
            Assert.That(vehicle.queued, Is.True);
            RoadDetailPath path = paths.Find(p => p.segmentId == vehicle.segmentId);
            RoadJunctionApproach approach = details.approaches.Find(a => a.segmentId == vehicle.segmentId && a.nodeId == 0);
            Vector3 away = approach.awayFromNode;
            Vector3 forward = vehicle.rotation * Vector3.forward;
            Assert.That(Vector3.Dot(forward, away), Is.LessThan(-0.95f), "in coda verso l'incrocio");
            // Circolazione a destra: chi arriva ha a destra il lato Left(away).
            var incomingSide = new Vector3(-away.z, 0f, away.x);
            Assert.That(Vector3.Dot(vehicle.position, incomingSide), Is.GreaterThan(0f));
            float fromNode = Vector3.Dot(vehicle.position, away);
            Assert.That(fromNode - rule.vehicleLength * 0.5f, Is.GreaterThanOrEqualTo(approach.distanceFromNode - 0.5f),
                "il muso resta dietro la linea di stop");
            Assert.That(fromNode, Is.LessThan(path.section.roadWidth + 40f));
        }
    }

    [Test]
    public void ParkedCars_UseParkingLanesWithoutOverlapAndAreDeterministic()
    {
        RoadDetailResult details = RoadDetailGeometry.Build(Crossing());
        var parked = new TrafficRule
        {
            prefabs = { null }, placement = TrafficPlacement.ParkingLanes, roadLevels = RoadLevelMask.All,
            occupancy = 1f, vehicleLength = 4.8f, gap = 1.2f, lateralJitter = 0f, yawJitter = 0f
        };
        var moving = new TrafficRule { prefabs = { null }, roadLevels = RoadLevelMask.All, density = 3f, queueProbability = 0.5f };

        TrafficPlan a = TrafficPlanner.Plan(details, new[] { parked, moving }, 4);
        TrafficPlan b = TrafficPlanner.Plan(details, new[] { parked, moving }, 4);

        Assert.That(a.vehicles.Count, Is.EqualTo(b.vehicles.Count));
        for (int i = 0; i < a.vehicles.Count; i++) Assert.That(a.vehicles[i].position, Is.EqualTo(b.vehicles[i].position));
        Assert.That(a.placedPerRule[0], Is.GreaterThan(30));
        Assert.That(a.placedPerRule[1], Is.GreaterThan(4));

        var byLane = new Dictionary<string, List<Vector3>>();
        foreach (TrafficInstance vehicle in a.vehicles)
        {
            if (vehicle.parked) Assert.That(Mathf.Abs(vehicle.laneOffset), Is.EqualTo(4.45f).Within(1e-4f));
            string key = vehicle.segmentId + "/" + vehicle.laneOffset;
            if (!byLane.TryGetValue(key, out List<Vector3> list)) byLane[key] = list = new List<Vector3>();
            list.Add(vehicle.position);
        }
        foreach (List<Vector3> lane in byLane.Values)
            for (int i = 0; i < lane.Count; i++)
            for (int j = i + 1; j < lane.Count; j++)
                Assert.That(Vector3.Distance(lane[i], lane[j]), Is.GreaterThanOrEqualTo(4.8f - 0.01f), "nessuna sovrapposizione");
    }

    [Test]
    public void Host_InstantiatesVehiclesFromTheCityNetwork()
    {
        RoadProfile profile = Create<RoadProfile>();
        profile.hierarchyLevel = RoadHierarchyLevel.LocalStreet;
        profile.roadWidth = 11.3f;
        profile.sidewalkWidth = 3f;
        profile.parkingLaneWidth = 2.4f;
        profile.lanesPerDirection = 1;

        var car = GameObject.CreatePrimitive(PrimitiveType.Cube);
        disposables.Add(car);
        TrafficSet set = Create<TrafficSet>();
        set.rules.Add(new TrafficRule { name = "Auto", prefabs = { car }, roadLevels = RoadLevelMask.All, density = 2f });
        set.rules.Add(new TrafficRule
        {
            name = "Sosta", prefabs = { car }, placement = TrafficPlacement.ParkingLanes, roadLevels = RoadLevelMask.All, occupancy = 1f
        });

        var managerObject = new GameObject("Traffic Test");
        disposables.Add(managerObject);
        CityData data = Create<CityData>();
        CityManager manager = managerObject.AddComponent<CityManager>();
        manager.SetCityData(data);
        manager.SetTrafficSet(set);
        CityNode centre = manager.AddNode(Vector3.zero);
        foreach (Vector3 end in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
        {
            CityNode node = manager.AddNode(end * 80f);
            CitySegment segment = manager.AddSegment(centre.id, node.id);
            segment.roadProfile = profile;
            segment.width = profile.roadWidth;
        }

        TrafficHost.Result result = TrafficHost.Build(manager);
        Transform root = managerObject.transform.Find(TrafficHost.OutputRootName);

        Assert.That(result.parked, Is.GreaterThan(20));
        Assert.That(result.moving, Is.GreaterThan(0));
        Assert.That(root, Is.Not.Null);
        Assert.That(root.GetComponentsInChildren<MeshRenderer>().Length, Is.EqualTo(result.parked + result.moving));
        Assert.That(TrafficHost.Clear(manager), Is.True);
    }

    // ── Helper ───────────────────────────────────────────────────────────────

    private T Create<T>() where T : ScriptableObject
    {
        T instance = ScriptableObject.CreateInstance<T>();
        disposables.Add(instance);
        return instance;
    }

    private static RoadCrossSection Section()
    {
        return new RoadCrossSection
        {
            roadWidth = 11.3f, sidewalkWidth = 4f, curbHeight = 0.15f, curbRadius = 4f, lanesPerDirection = 1,
            laneWidth = 3.25f, parkingLaneWidth = 2.4f, laneMarkings = true, crosswalks = true, crosswalkWidth = 3f
        };
    }

    private static List<RoadDetailPath> Crossing()
    {
        RoadCrossSection section = Section();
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
}
}
