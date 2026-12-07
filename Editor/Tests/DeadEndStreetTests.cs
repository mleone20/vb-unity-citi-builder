using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Config;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Plugins.Default;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Rimozione dei tratti a fondo cieco dopo la generazione della griglia.</summary>
public sealed class DeadEndStreetTests
{
    private readonly List<Object> disposables = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        CityTerrain.OverrideSampler = null;
        for (int i = 0; i < disposables.Count; i++)
            if (disposables[i] != null) Object.DestroyImmediate(disposables[i]);
        disposables.Clear();
    }

    private T Create<T>() where T : ScriptableObject
    {
        T instance = ScriptableObject.CreateInstance<T>();
        disposables.Add(instance);
        return instance;
    }

    private CityManager CreateManager(out CityData data)
    {
        var managerObject = new GameObject("Dead End Test");
        disposables.Add(managerObject);
        data = Create<CityData>();
        data.terrainAwareGeneration = false;
        CityManager manager = managerObject.AddComponent<CityManager>();
        manager.SetCityData(data);
        return manager;
    }

    private RoadProfile Profile(RoadHierarchyLevel level)
    {
        RoadProfile profile = Create<RoadProfile>();
        profile.hierarchyLevel = level;
        profile.roadWidth = 10f;
        return profile;
    }

    [Test]
    public void Remove_PrunesChainsButKeepsLoopsAndHighways()
    {
        CityManager manager = CreateManager(out CityData data);
        RoadProfile street = Profile(RoadHierarchyLevel.LocalStreet);
        RoadProfile highway = Profile(RoadHierarchyLevel.Highway);

        // Quadrato chiuso.
        CityNode a = manager.AddNode(new Vector3(0f, 0f, 0f));
        CityNode b = manager.AddNode(new Vector3(100f, 0f, 0f));
        CityNode c = manager.AddNode(new Vector3(100f, 0f, 100f));
        CityNode d = manager.AddNode(new Vector3(0f, 0f, 100f));
        var loop = new List<CitySegment>
        {
            manager.AddSegment(a.id, b.id), manager.AddSegment(b.id, c.id),
            manager.AddSegment(c.id, d.id), manager.AddSegment(d.id, a.id)
        };
        foreach (CitySegment segment in loop) segment.roadProfile = street;

        // Moncone di due tratti: va tolto per intero, anche il tratto che non tocca l'estremo libero.
        CityNode s1 = manager.AddNode(new Vector3(200f, 0f, 0f));
        CityNode s2 = manager.AddNode(new Vector3(300f, 0f, 0f));
        manager.AddSegment(b.id, s1.id).roadProfile = street;
        manager.AddSegment(s1.id, s2.id).roadProfile = street;

        // Autostrada che esce dalla città: resta.
        CityNode h = manager.AddNode(new Vector3(0f, 0f, -300f));
        CitySegment exit = manager.AddSegment(a.id, h.id);
        exit.roadProfile = highway;

        int removed = AmericanRoadNetworkPlugin.RemoveDeadEndStreets(manager, data);

        Assert.That(removed, Is.EqualTo(2));
        Assert.That(data.segments.Count, Is.EqualTo(5));
        foreach (CitySegment segment in loop) Assert.That(data.segments.Contains(segment), Is.True);
        Assert.That(data.segments.Contains(exit), Is.True, "Le autostrade non vengono toccate.");
        Assert.That(s1.connectedSegmentIDs.Count, Is.EqualTo(0));
        Assert.That(b.connectedSegmentIDs.Count, Is.EqualTo(2));
        Assert.That(AmericanRoadNetworkPlugin.RemoveDeadEndStreets(manager, data), Is.EqualTo(0), "Niente da togliere la seconda volta.");
    }

    [Test]
    public void Remove_KeepsStreetsEndingOnAnotherRoad()
    {
        CityManager manager = CreateManager(out CityData data);
        RoadProfile street = Profile(RoadHierarchyLevel.LocalStreet);

        // Quadrato con una strada interna che finisce a metà del lato opposto, senza nodo comune:
        // un incrocio a T che la riparazione degli incroci crea dopo. Divide il quadrato in due isolati.
        CityNode a = manager.AddNode(new Vector3(0f, 0f, 0f));
        CityNode b = manager.AddNode(new Vector3(100f, 0f, 0f));
        CityNode c = manager.AddNode(new Vector3(100f, 0f, 100f));
        CityNode d = manager.AddNode(new Vector3(0f, 0f, 100f));
        CityNode m = manager.AddNode(new Vector3(50f, 0f, 0f));
        manager.AddSegment(a.id, m.id).roadProfile = street;
        manager.AddSegment(m.id, b.id).roadProfile = street;
        manager.AddSegment(b.id, c.id).roadProfile = street;
        manager.AddSegment(c.id, d.id).roadProfile = street;
        manager.AddSegment(d.id, a.id).roadProfile = street;
        CityNode top = manager.AddNode(new Vector3(50f, 0f, 100.4f));
        CitySegment divider = manager.AddSegment(m.id, top.id);
        divider.roadProfile = street;

        Assert.That(AmericanRoadNetworkPlugin.RemoveDeadEndStreets(manager, data), Is.EqualTo(0));
        Assert.That(data.segments.Contains(divider), Is.True);
    }

    [Test]
    public void Remove_CutsOnlyTheOuterPartOfALongStreet()
    {
        CityManager manager = CreateManager(out CityData data);
        RoadProfile street = Profile(RoadHierarchyLevel.MainRoad);

        // Quadrato con un nodo a metà del lato ovest.
        CityNode a = manager.AddNode(new Vector3(0f, 0f, 0f));
        CityNode b = manager.AddNode(new Vector3(100f, 0f, 0f));
        CityNode c = manager.AddNode(new Vector3(100f, 0f, 100f));
        CityNode d = manager.AddNode(new Vector3(0f, 0f, 100f));
        CityNode g = manager.AddNode(new Vector3(0f, 0f, 50f));
        manager.AddSegment(a.id, b.id).roadProfile = street;
        manager.AddSegment(b.id, c.id).roadProfile = street;
        manager.AddSegment(c.id, d.id).roadProfile = street;
        manager.AddSegment(d.id, g.id).roadProfile = street;
        manager.AddSegment(g.id, a.id).roadProfile = street;

        // Un unico tratto da fuori città (x = -100) al lato est: passa sul nodo g senza esserne collegato,
        // come fa il generatore prima della riparazione degli incroci. Il pezzo dentro il quadrato lo divide
        // in due isolati e deve restare.
        CityNode outside = manager.AddNode(new Vector3(-100f, 0f, 50f));
        CityNode east = manager.AddNode(new Vector3(100f, 0f, 50f));
        manager.AddSegment(outside.id, east.id).roadProfile = street;

        int removed = AmericanRoadNetworkPlugin.RemoveDeadEndStreets(manager, data);

        Assert.That(removed, Is.EqualTo(1), "Solo il pezzo esterno.");
        Assert.That(outside.connectedSegmentIDs.Count, Is.EqualTo(0));
        Assert.That(g.connectedSegmentIDs.Count, Is.EqualTo(3), "Il nodo g ora è un incrocio.");
        Assert.That(data.segments.Exists(s =>
            (s.nodeA_ID == g.id && s.nodeB_ID == east.id) || (s.nodeA_ID == east.id && s.nodeB_ID == g.id)), Is.True,
            "Il pezzo interno resta.");
    }

    [Test]
    public void Remove_HandlesEmptyOrMissingData()
    {
        CityManager manager = CreateManager(out CityData data);
        Assert.That(AmericanRoadNetworkPlugin.RemoveDeadEndStreets(manager, data), Is.EqualTo(0));
        Assert.That(AmericanRoadNetworkPlugin.RemoveDeadEndStreets(null, data), Is.EqualTo(0));
        Assert.That(AmericanRoadNetworkPlugin.RemoveDeadEndStreets(manager, null), Is.EqualTo(0));
    }

    [Test]
    public void Grid_WithOpenCells_HasNoDeadEndsWhenEnabled()
    {
        int withOption = DeadEndsAfterGrid(true, out int segmentsWith);
        int withoutOption = DeadEndsAfterGrid(false, out int segmentsWithout);

        Assert.That(withoutOption, Is.GreaterThan(0), "Con le celle aperte il bordo ha strade a fondo cieco.");
        Assert.That(withOption, Is.EqualTo(0));
        Assert.That(segmentsWith, Is.LessThan(segmentsWithout));
        Assert.That(segmentsWith, Is.GreaterThan(0), "La città resta.");
    }

    /// <summary>Griglia Manhattan con celle aperte; restituisce i nodi con un solo tratto (autostrade escluse).</summary>
    private int DeadEndsAfterGrid(bool removeDeadEnds, out int segments)
    {
        RoadProfile avenue = Profile(RoadHierarchyLevel.MainRoad);
        RoadProfile street = Profile(RoadHierarchyLevel.LocalStreet);
        AmericanCityConfig config = Create<AmericanCityConfig>();
        config.ResetToManhattanDefaults();
        config.maxGenerationRadius = 900f;
        config.localStreetMaxRadius = 900f;
        config.onlyClosedCells = false;
        config.removeDeadEndStreets = removeDeadEnds;
        config.majorGridProfile = avenue;
        config.localAvenueProfile = avenue;
        config.localStreetProfile = street;
        CityTerrain.OverrideSampler = new FunctionTerrainSampler((x, z) => 0f);

        CityManager manager = CreateManager(out CityData data);
        new AmericanRoadNetworkPlugin().GenerateRoadNetwork(
            new CityGenerationContext { manager = manager, cityData = data, config = config });

        segments = data.segments.Count;
        int deadEnds = 0;
        foreach (CityNode node in data.nodes)
        {
            if (node.connectedSegmentIDs.Count != 1) continue;
            CitySegment only = data.GetSegment(node.connectedSegmentIDs[0]);
            if (only != null && only.roadProfile != null && only.roadProfile.hierarchyLevel == RoadHierarchyLevel.Highway) continue;
            if (TouchesAnotherRoad(data, node)) continue; // Incrocio a T: lo crea la riparazione degli incroci.
            deadEnds++;
        }
        return deadEnds;
    }

    private static bool TouchesAnotherRoad(CityData data, CityNode node)
    {
        var p = new Vector2(node.position.x, node.position.z);
        foreach (CitySegment segment in data.segments)
        {
            if (segment.nodeA_ID == node.id || segment.nodeB_ID == node.id) continue;
            Vector3 a = data.GetNode(segment.nodeA_ID).position, b = data.GetNode(segment.nodeB_ID).position;
            if (CityPolygon2D.DistanceToSegment(p, new Vector2(a.x, a.z), new Vector2(b.x, b.z)) <= 1f) return true;
        }
        return false;
    }
}
}
