using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Rendering;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Tipi d'incrocio: scelta per coppia di strade, rami che si fermano, arredo e code.</summary>
public sealed class JunctionControlTests
{
    [Test]
    public void StopOnTheSideStreet_OnlyItsArmsStop()
    {
        RoadDetailResult details = RoadDetailGeometry.Build(MainByLocal());
        JunctionControlMap map = JunctionControlPlanner.Plan(details, Table(JunctionControl.Stop), 1);

        Assert.That(map.TryGetControl(0, out JunctionControl control), Is.True);
        Assert.That(control, Is.EqualTo(JunctionControl.Stop));
        Assert.That(map.ArmStops(0, 1), Is.False, "la principale prosegue");
        Assert.That(map.ArmStops(0, 2), Is.False);
        Assert.That(map.ArmStops(0, 3), Is.True, "la locale si ferma");
        Assert.That(map.ArmStops(0, 4), Is.True);
        Assert.That(map.TryGetControl(1, out _), Is.False, "i nodi con un ramo non sono incroci");
    }

    [Test]
    public void SignalAndAllWayStop_StopEveryArm_FreeStopsNone()
    {
        RoadDetailResult details = RoadDetailGeometry.Build(MainByLocal());
        foreach (JunctionControl control in new[] { JunctionControl.Signal, JunctionControl.AllWayStop, JunctionControl.Free })
        {
            JunctionControlMap map = JunctionControlPlanner.Plan(details, Table(control), 1);
            for (int segment = 1; segment <= 4; segment++)
                Assert.That(map.ArmStops(0, segment), Is.EqualTo(control != JunctionControl.Free), control + " ramo " + segment);
        }
    }

    [Test]
    public void EmptyTable_IsASignalAsBefore_AndFallbackCoversMissingPairs()
    {
        RoadDetailResult details = RoadDetailGeometry.Build(MainByLocal());
        JunctionControlMap map = JunctionControlPlanner.Plan(details, new JunctionControlTable(), 1);
        Assert.That(map.TryGetControl(0, out JunctionControl control) && control == JunctionControl.Signal, Is.True);

        var other = new JunctionControlTable { fallback = JunctionControl.Yield };
        other.entries.Add(new JunctionControlEntry { major = RoadHierarchyLevel.Highway, minor = RoadHierarchyLevel.Highway });
        map = JunctionControlPlanner.Plan(details, other, 1);
        Assert.That(map.TryGetControl(0, out control) && control == JunctionControl.Yield, Is.True);
    }

    [Test]
    public void AlternativeShare_VariesJunctionsOfTheSamePair()
    {
        RoadDetailResult details = RoadDetailGeometry.Build(MainByLocal());
        JunctionControlTable table = Table(JunctionControl.Stop);
        table.entries[0].alternative = JunctionControl.Signal;
        table.entries[0].alternativeShare = 0.3f;

        int signals = 0;
        for (int seed = 1; seed <= 200; seed++)
        {
            JunctionControlMap map = JunctionControlPlanner.Plan(details, table, seed);
            if (map.TryGetControl(0, out JunctionControl control) && control == JunctionControl.Signal) signals++;
            Assert.That(JunctionControlPlanner.Plan(details, table, seed).Controls[0], Is.EqualTo(map.Controls[0]), "deterministico");
        }
        Assert.That(signals, Is.InRange(30, 90), "circa il 30% con il tipo alternativo");
    }

    [Test]
    public void Table_FindIgnoresTheOrderOfThePair()
    {
        JunctionControlTable table = Table(JunctionControl.Stop);
        Assert.That(table.Find(RoadHierarchyLevel.LocalStreet, RoadHierarchyLevel.MainRoad), Is.SameAs(table.entries[0]));
        Assert.That(table.GetOrAdd(RoadHierarchyLevel.LocalStreet, RoadHierarchyLevel.LocalStreet).control, Is.EqualTo(table.fallback));
        Assert.That(table.entries.Count, Is.EqualTo(2));
    }

    [Test]
    public void Furniture_SignsGoOnlyOnStoppingArmsOfTheirJunctionType()
    {
        RoadDetailResult details = RoadDetailGeometry.Build(MainByLocal());
        JunctionControlMap map = JunctionControlPlanner.Plan(details, Table(JunctionControl.Stop), 1);
        StreetFurnitureRule stop = Approach(JunctionControlMask.Stop | JunctionControlMask.AllWayStop);
        StreetFurnitureRule signal = Approach(JunctionControlMask.Signal);
        StreetFurnitureRule any = Approach(JunctionControlMask.None);
        var corner = new StreetFurnitureRule
        {
            placement = StreetFurniturePlacement.BlockCorner, roadLevels = RoadLevelMask.All, atJunctions = JunctionControlMask.Signal
        };
        var rules = new[] { stop, signal, any, corner };

        StreetFurniturePlan plan = StreetFurniturePlanner.Plan(details, rules, 1, null, map);

        Assert.That(plan.placedPerRule[0], Is.EqualTo(2), "uno stop per ramo della strada locale");
        foreach (StreetFurnitureInstance instance in plan.placements)
            if (instance.ruleIndex == 0) Assert.That(instance.segmentId, Is.EqualTo(3).Or.EqualTo(4));
        Assert.That(plan.placedPerRule[1], Is.EqualTo(0), "niente semafori a un incrocio con lo stop");
        Assert.That(plan.placedPerRule[2], Is.EqualTo(4), "senza filtro vale a ogni ramo, come prima");
        Assert.That(plan.placedPerRule[3], Is.EqualTo(0), "il filtro vale anche agli angoli");

        StreetFurniturePlan legacy = StreetFurniturePlanner.Plan(details, rules, 1, null, null);
        Assert.That(legacy.placedPerRule[1], Is.EqualTo(4), "senza tabella i filtri sono ignorati");
    }

    [Test]
    public void Traffic_QueuesOnlyWhereTheArmStops()
    {
        RoadDetailResult details = RoadDetailGeometry.Build(MainByLocal());
        JunctionControlMap map = JunctionControlPlanner.Plan(details, Table(JunctionControl.Stop), 1);
        var rule = new TrafficRule { prefabs = { null }, roadLevels = RoadLevelMask.All, density = 0f, queueProbability = 1f, maxQueue = 3 };

        int queuedOnMain = 0, queuedOnLocal = 0;
        for (int seed = 1; seed <= 20; seed++)
        {
            TrafficPlan plan = TrafficPlanner.Plan(details, new[] { rule }, seed, map);
            foreach (TrafficInstance vehicle in plan.vehicles)
            {
                if (!vehicle.queued) continue;
                if (vehicle.segmentId <= 2) queuedOnMain++; else queuedOnLocal++;
            }
        }
        Assert.That(queuedOnMain, Is.EqualTo(0), "la principale non si ferma allo stop della locale");
        Assert.That(queuedOnLocal, Is.GreaterThan(0));
    }

    private static StreetFurnitureRule Approach(JunctionControlMask at)
    {
        return new StreetFurnitureRule
        {
            placement = StreetFurniturePlacement.JunctionApproach, roadLevels = RoadLevelMask.All,
            lateralOffset = 0.5f, clearanceRadius = 0f, atJunctions = at
        };
    }

    private static JunctionControlTable Table(JunctionControl mainByLocal)
    {
        var table = new JunctionControlTable { fallback = JunctionControl.Free };
        table.entries.Add(new JunctionControlEntry
        {
            major = RoadHierarchyLevel.MainRoad, minor = RoadHierarchyLevel.LocalStreet, control = mainByLocal, alternative = mainByLocal
        });
        return table;
    }

    /// <summary>Incrocio a croce nel nodo 0: principale nord-sud (1, 2), locale est-ovest (3, 4).</summary>
    private static List<RoadDetailPath> MainByLocal()
    {
        var section = new RoadCrossSection
        {
            roadWidth = 11.3f, sidewalkWidth = 4f, curbHeight = 0.15f, curbRadius = 4f, lanesPerDirection = 1,
            laneWidth = 3.25f, parkingLaneWidth = 2.4f, laneMarkings = true, crosswalks = true, crosswalkWidth = 3f
        };
        return new List<RoadDetailPath>
        {
            Path(1, 0, 1, section, RoadHierarchyLevel.MainRoad, Vector3.zero, new Vector3(0, 0, 70)),
            Path(2, 0, 2, section, RoadHierarchyLevel.MainRoad, Vector3.zero, new Vector3(0, 0, -70)),
            Path(3, 0, 3, section, RoadHierarchyLevel.LocalStreet, Vector3.zero, new Vector3(70, 0, 0)),
            Path(4, 4, 0, section, RoadHierarchyLevel.LocalStreet, new Vector3(-70, 0, 0), Vector3.zero),
        };
    }

    private static RoadDetailPath Path(int id, int start, int end, RoadCrossSection section, RoadHierarchyLevel level,
        params Vector3[] points)
    {
        return new RoadDetailPath
        {
            segmentId = id, startNodeId = start, endNodeId = end, points = points, section = section,
            key = "test", level = level
        };
    }
}
}
