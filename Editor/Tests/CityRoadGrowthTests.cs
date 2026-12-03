using NUnit.Framework;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using BSCCityBuilder.Config;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Plugins.Default;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Rete stradale a crescita (CityRoadGrowth) e modalità Growth del generatore americano.</summary>
public sealed class CityRoadGrowthTests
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

    [Test]
    public void Growth_ProducesPlanarConnectedNetwork()
    {
        var settings = new CityRoadGrowthSettings();
        CityRoadGrowthResult result = CityRoadGrowth.Generate(settings);

        Assert.That(result.Count(CityRoadGrowthLevel.Highway), Is.GreaterThan(0));
        Assert.That(result.Count(CityRoadGrowthLevel.Major), Is.GreaterThan(0));
        Assert.That(result.Count(CityRoadGrowthLevel.Local), Is.GreaterThan(100));
        Assert.That(CountCrossings(result), Is.EqualTo(0), "Le strade si incontrano solo nei nodi.");

        var pairs = new HashSet<(int, int)>();
        var degree = new int[result.nodes.Count];
        foreach (CityRoadGrowthResult.Edge edge in result.edges)
        {
            Assert.That(pairs.Add((Mathf.Min(edge.a, edge.b), Mathf.Max(edge.a, edge.b))), Is.True, "Nessun tratto duplicato.");
            degree[edge.a]++;
            degree[edge.b]++;
        }
        foreach (int d in degree) Assert.That(d, Is.GreaterThan(0), "Nessun nodo isolato.");
        foreach (Vector3 node in result.nodes)
            Assert.That(Flat(node - settings.center), Is.LessThanOrEqualTo(settings.radius + 0.5f));
    }

    [Test]
    public void Growth_IsDeterministicPerSeed()
    {
        var a = new CityRoadGrowthSettings { seed = 3 };
        var b = new CityRoadGrowthSettings { seed = 4 };
        Assert.That(Signature(CityRoadGrowth.Generate(a)), Is.EqualTo(Signature(CityRoadGrowth.Generate(a))));
        Assert.That(Signature(CityRoadGrowth.Generate(b)), Is.Not.EqualTo(Signature(CityRoadGrowth.Generate(a))));
    }

    [Test]
    public void Growth_BlocksAreSmallerNearDensityCentre()
    {
        CityRoadGrowthResult result = CityRoadGrowth.Generate(new CityRoadGrowthSettings());
        float inner = 0f, outer = 0f;
        int innerCount = 0, outerCount = 0;
        foreach (CityRoadGrowthResult.Edge edge in result.edges)
        {
            if (edge.level != CityRoadGrowthLevel.Local) continue;
            Vector3 a = result.nodes[edge.a], b = result.nodes[edge.b];
            float radius = Flat((a + b) * 0.5f);
            if (radius < 400f) { inner += Flat(a - b); innerCount++; }
            else if (radius > 900f) { outer += Flat(a - b); outerCount++; }
        }
        Assert.That(innerCount, Is.GreaterThan(0));
        Assert.That(outerCount, Is.GreaterThan(0));
        Assert.That(inner / innerCount, Is.LessThan(outer / outerCount));
    }

    [Test]
    public void Growth_LocalStreetsRespectSlopeLimit()
    {
        var settings = new CityRoadGrowthSettings { maxLocalGradeDegrees = 10f };
        // Collina a nord: pendio del 35% (≈ 19°).
        var hill = new FunctionTerrainSampler((x, z) => z > 300f ? (z - 300f) * 0.35f : 0f);
        CityRoadGrowthResult result = CityRoadGrowth.Generate(settings, null, hill);

        int onHill = 0;
        foreach (CityRoadGrowthResult.Edge edge in result.edges)
        {
            if (edge.level != CityRoadGrowthLevel.Local) continue;
            Vector3 a = result.nodes[edge.a], b = result.nodes[edge.b];
            if (Mathf.Min(a.z, b.z) < 320f) continue;
            onHill++;
            Assert.That(CityTerrain.MaxGradeDegrees(hill, a, b), Is.LessThanOrEqualTo(10.5f));
        }
        Assert.That(onHill, Is.GreaterThan(0), "Sul pendio le vie seguono le curve di livello invece di sparire.");
        Assert.That(CountCrossings(result), Is.EqualTo(0));
    }

    [Test]
    public void Growth_OnlyHighwaysCrossWater()
    {
        CityData data = Create<CityData>();
        data.useWaterLevel = true;
        data.waterLevel = 0f;
        // Fiume largo 80 m che attraversa la città da nord a sud.
        var river = new FunctionTerrainSampler((x, z) => x > 300f && x < 380f ? -3f : 1f);
        CityRoadGrowthResult result = CityRoadGrowth.Generate(new CityRoadGrowthSettings(), null, river, data);

        int bridges = 0;
        foreach (CityRoadGrowthResult.Edge edge in result.edges)
        {
            bool wet = CityTerrain.CrossesWater(data, river, result.nodes[edge.a], result.nodes[edge.b], 2f);
            if (!wet) continue;
            Assert.That(edge.level, Is.EqualTo(CityRoadGrowthLevel.Highway), "Solo le autostrade attraversano l'acqua.");
            bridges++;
        }
        Assert.That(bridges, Is.GreaterThan(0), "L'autostrada est attraversa il fiume.");
    }

    [Test]
    public void Growth_StopsAtSegmentLimit()
    {
        var settings = new CityRoadGrowthSettings();
        settings.tuning.maxSegments = 50;
        settings.tuning.removeDeadEnds = false;
        CityRoadGrowthResult result = CityRoadGrowth.Generate(settings);
        Assert.That(result.reachedSegmentLimit, Is.True);
        Assert.That(result.edges.Count, Is.EqualTo(50));
    }

    [Test]
    public void AmericanPlugin_GrowthLayoutWritesProfiledNetwork()
    {
        RoadProfile local = Profile(RoadHierarchyLevel.LocalStreet, 6f);
        RoadProfile major = Profile(RoadHierarchyLevel.MainRoad, 12f);
        RoadProfile highway = Profile(RoadHierarchyLevel.Highway, 20f);

        AmericanCityConfig config = Create<AmericanCityConfig>();
        config.ResetToAmericanDefaults();
        config.roadLayout = AmericanRoadLayout.Growth;
        config.maxGenerationRadius = 700f;
        config.highwayProfile = highway;
        config.majorGridProfile = major;
        config.localStreetProfile = local;
        CityTerrain.OverrideSampler = new FunctionTerrainSampler((x, z) => 0f);

        var managerObject = new GameObject("Growth Road Test");
        disposables.Add(managerObject);
        CityData data = Create<CityData>();
        CityManager manager = managerObject.AddComponent<CityManager>();
        manager.SetCityData(data);

        CityGenerationReport report = new AmericanRoadNetworkPlugin().GenerateRoadNetwork(
            new CityGenerationContext { manager = manager, cityData = data, config = config });

        Assert.That(report.segmentsCreated, Is.GreaterThan(20));
        Assert.That(data.segments.Count, Is.EqualTo(report.segmentsCreated));
        var profiles = new HashSet<RoadProfile>();
        foreach (CitySegment segment in data.segments)
        {
            Assert.That(segment.roadProfile, Is.Not.Null);
            Assert.That(segment.width, Is.EqualTo(segment.roadProfile.roadWidth));
            profiles.Add(segment.roadProfile);
        }
        Assert.That(profiles, Is.EquivalentTo(new[] { local, major, highway }));
    }

    // ── Helper ───────────────────────────────────────────────────────────────

    private RoadProfile Profile(RoadHierarchyLevel level, float width)
    {
        RoadProfile profile = Create<RoadProfile>();
        profile.hierarchyLevel = level;
        profile.roadWidth = width;
        return profile;
    }

    private static int CountCrossings(CityRoadGrowthResult result)
    {
        int crossings = 0;
        for (int i = 0; i < result.edges.Count; i++)
        for (int j = i + 1; j < result.edges.Count; j++)
        {
            CityRoadGrowthResult.Edge e = result.edges[i], f = result.edges[j];
            if (e.a == f.a || e.a == f.b || e.b == f.a || e.b == f.b) continue;
            Vector3 a = result.nodes[e.a], b = result.nodes[e.b], c = result.nodes[f.a], d = result.nodes[f.b];
            if (Orient(a, b, c) * Orient(a, b, d) < -1e-3f && Orient(c, d, a) * Orient(c, d, b) < -1e-3f) crossings++;
        }
        return crossings;
    }

    private static float Orient(Vector3 a, Vector3 b, Vector3 c) => (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);
    private static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

    private static string Signature(CityRoadGrowthResult result)
    {
        var builder = new StringBuilder();
        foreach (CityRoadGrowthResult.Edge edge in result.edges)
            builder.Append(result.nodes[edge.a].x.ToString("F1")).Append(',')
                .Append(result.nodes[edge.b].z.ToString("F1")).Append(';');
        return builder.ToString();
    }
}
}
