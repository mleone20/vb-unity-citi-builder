using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Plugins;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Adiacenza e smussatura dello zoning, modello delle altezze e scelta per altezza.</summary>
public sealed class CityZoningHeightTests
{
    private readonly List<Object> disposables = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < disposables.Count; i++)
            if (disposables[i] != null) Object.DestroyImmediate(disposables[i]);
        disposables.Clear();
    }

    private T Create<T>(string name = null) where T : ScriptableObject
    {
        T instance = ScriptableObject.CreateInstance<T>();
        if (name != null) instance.name = name;
        disposables.Add(instance);
        return instance;
    }

    /// <summary>Griglia n×n di isolati quadrati che condividono i lati.</summary>
    private static List<CityBlock> Grid(int n, float size)
    {
        var blocks = new List<CityBlock>();
        for (int z = 0; z < n; z++)
        for (int x = 0; x < n; x++)
        {
            Vector3 o = new Vector3(x * size, 0f, z * size);
            blocks.Add(new CityBlock(blocks.Count)
            {
                vertices = new List<Vector3>
                {
                    o, o + new Vector3(size, 0f, 0f), o + new Vector3(size, 0f, size), o + new Vector3(0f, 0f, size)
                }
            });
        }
        return blocks;
    }

    // ── Zoning ───────────────────────────────────────────────────────────────

    [Test]
    public void Adjacency_FindsSharedEdgesOnly()
    {
        List<List<CityBlockNeighbour>> adjacency = CityZoningUtility.BuildAdjacency(Grid(3, 50f));
        Assert.That(adjacency[4].Count, Is.EqualTo(4), "L'isolato centrale ha 4 vicini (non conta gli angoli).");
        Assert.That(adjacency[0].Count, Is.EqualTo(2));
        Assert.That(adjacency[4][0].sharedLength, Is.EqualTo(50f).Within(0.01f));
    }

    [Test]
    public void Smooth_RemovesIsolatedZonesButKeepsPinned()
    {
        ZoneType a = Create<ZoneType>("A");
        ZoneType b = Create<ZoneType>("B");
        List<List<CityBlockNeighbour>> adjacency = CityZoningUtility.BuildAdjacency(Grid(3, 50f));

        var zones = new[] { a, a, a, a, b, a, a, a, a };
        Assert.That(CityZoningUtility.Smooth(zones, adjacency, null, 0.6f, 1), Is.EqualTo(1));
        Assert.That(zones[4], Is.SameAs(a));

        zones = new[] { a, a, a, a, b, a, a, a, a };
        var pinned = new bool[9];
        pinned[4] = true;
        Assert.That(CityZoningUtility.Smooth(zones, adjacency, pinned, 0.6f, 1), Is.EqualTo(0));
        Assert.That(zones[4], Is.SameAs(b));
    }

    [Test]
    public void Smooth_KeepsBalancedBorders()
    {
        ZoneType a = Create<ZoneType>("A");
        ZoneType b = Create<ZoneType>("B");
        List<List<CityBlockNeighbour>> adjacency = CityZoningUtility.BuildAdjacency(Grid(4, 50f));
        // Metà sinistra A, metà destra B: nessun isolato è in minoranza netta.
        var zones = new ZoneType[16];
        for (int i = 0; i < 16; i++) zones[i] = (i % 4) < 2 ? a : b;
        Assert.That(CityZoningUtility.Smooth(zones, adjacency, null, 0.6f, 3), Is.EqualTo(0));
    }

    [Test]
    public void ConflictRules_ReplaceOnlyTheConfiguredSide()
    {
        ZoneType residential = Create<ZoneType>("Residential");
        ZoneType industrial = Create<ZoneType>("Industrial");
        ZoneType park = Create<ZoneType>("Park");
        List<List<CityBlockNeighbour>> adjacency = CityZoningUtility.BuildAdjacency(Grid(3, 50f));
        var zones = new[]
        {
            residential, residential, residential,
            residential, industrial, residential,
            residential, residential, residential
        };
        var rules = new List<ZoneConflictRule>
        {
            new ZoneConflictRule { zone = residential, neighbour = industrial, replaceWith = park }
        };

        int changed = CityZoningUtility.ApplyConflictRules(zones, adjacency, null, rules);

        Assert.That(changed, Is.EqualTo(4), "Solo i 4 isolati che confinano con l'industria.");
        Assert.That(zones[1], Is.SameAs(park));
        Assert.That(zones[0], Is.SameAs(residential), "Gli angoli non confinano: restano residenziali.");
        Assert.That(zones[4], Is.SameAs(industrial));
    }

    // ── Altezze ──────────────────────────────────────────────────────────────

    private CityData HeightData()
    {
        CityData data = Create<CityData>();
        data.globalRoadWidth = 6f;
        data.heightNoise = 0f;
        data.densityCenters.Add(new CityDensityCenter { position = Vector3.zero, radius = 1000f, peak01 = 0f });
        return data;
    }

    [Test]
    public void Heights_RiseTowardCentreWideRoadsAndLargeLots()
    {
        CityData data = HeightData();
        ZoneType zone = Create<ZoneType>();
        zone.buildingHeight = 10f;

        float centre = CityBuildingHeights.ComputeTarget(data, zone, 1, Vector3.zero, 6f, 0f);
        float edge = CityBuildingHeights.ComputeTarget(data, zone, 1, new Vector3(1200f, 0f, 0f), 6f, 0f);
        float wide = CityBuildingHeights.ComputeTarget(data, zone, 1, new Vector3(500f, 0f, 0f), 18f, 0f);
        float narrow = CityBuildingHeights.ComputeTarget(data, zone, 1, new Vector3(500f, 0f, 0f), 4f, 0f);
        float big = CityBuildingHeights.ComputeTarget(data, zone, 1, new Vector3(500f, 0f, 0f), 6f, 1200f);
        float small = CityBuildingHeights.ComputeTarget(data, zone, 1, new Vector3(500f, 0f, 0f), 6f, 40f);

        Assert.That(centre, Is.EqualTo(10f * data.centerHeightMultiplier).Within(0.01f));
        Assert.That(edge, Is.EqualTo(10f * data.edgeHeightMultiplier).Within(0.01f));
        Assert.That(wide, Is.GreaterThan(narrow));
        Assert.That(big, Is.GreaterThan(small));
    }

    [Test]
    public void Heights_SecondaryCentreRaisesItsDistrict()
    {
        CityData data = HeightData();
        ZoneType zone = Create<ZoneType>();
        zone.buildingHeight = 10f;
        Vector3 station = new Vector3(900f, 0f, 0f);
        float before = CityBuildingHeights.ComputeTarget(data, zone, 1, station, 0f, 0f);
        data.densityCenters.Add(new CityDensityCenter { position = station, radius = 300f, peak01 = 0.3f });
        float after = CityBuildingHeights.ComputeTarget(data, zone, 1, station, 0f, 0f);
        Assert.That(after, Is.GreaterThan(before));
    }

    [Test]
    public void Heights_DisabledUsesZoneHeightAndNoiseIsDeterministic()
    {
        CityData data = HeightData();
        ZoneType zone = Create<ZoneType>();
        zone.buildingHeight = 12f;
        data.heightNoise = 0.3f;
        Vector3 p = new Vector3(321f, 0f, -77f);
        Assert.That(CityBuildingHeights.ComputeTarget(data, zone, 9, p, 6f, 200f),
            Is.EqualTo(CityBuildingHeights.ComputeTarget(data, zone, 9, p, 6f, 200f)));

        data.variableBuildingHeights = false;
        Assert.That(CityBuildingHeights.ComputeTarget(data, zone, 9, p, 30f, 5000f), Is.EqualTo(12f));
    }

    [Test]
    public void Selection_PrefersPrefabsNearTargetHeight()
    {
        ZoneType zone = Create<ZoneType>();
        zone.deterministicPrefabSelection = true;
        var candidates = new List<CityLotCandidate>
        {
            new CityLotCandidate { weight = 1f, height = 8f },
            new CityLotCandidate { weight = 1f, height = 60f }
        };
        var plugin = new DefaultLotSelectionPlugin();

        int tall = 0, tallWithoutInfluence = 0;
        for (int lot = 0; lot < 200; lot++)
        {
            var context = new CityLotSelectionContext
            {
                blockSeed = 77, lotIndex = lot, zoneType = zone, candidates = candidates,
                targetHeight = 55f, heightInfluence = 1f
            };
            if (plugin.PickCandidateIndex(context) == 1) tall++;
            context.heightInfluence = 0f;
            if (plugin.PickCandidateIndex(context) == 1) tallWithoutInfluence++;
        }

        Assert.That(tall, Is.GreaterThan(180), "Con influenza piena vince quasi sempre il prefab dell'altezza giusta.");
        Assert.That(tallWithoutInfluence, Is.InRange(60, 140), "Senza influenza restano i pesi della zona.");
    }

    [Test]
    public void HeightAffinity_PeaksAtTarget()
    {
        Assert.That(CityBuildingHeights.HeightAffinity(20f, 20f), Is.EqualTo(1f).Within(1e-4f));
        Assert.That(CityBuildingHeights.HeightAffinity(40f, 20f), Is.LessThan(0.5f));
        Assert.That(CityBuildingHeights.HeightAffinity(10f, 20f),
            Is.EqualTo(CityBuildingHeights.HeightAffinity(40f, 20f)).Within(1e-4f), "Simmetrica in scala logaritmica.");
        Assert.That(CityBuildingHeights.HeightAffinity(0f, 20f), Is.EqualTo(1f), "Altezza ignota: nessuna penalità.");
    }
}
}
