using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Config;
using BSCCityBuilder.Core;
using BSCCityBuilder.Components;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Plugins.Default;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Terreno nella generazione: pendenze, acqua, strade e lotti.</summary>
public sealed class CityTerrainTests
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

    /// <summary>Pendio che sale lungo Z con la pendenza data (0,3 = 30% ≈ 16,7°).</summary>
    private static ICityTerrainSampler SlopeZ(float grade) => new FunctionTerrainSampler((x, z) => z * grade);

    [Test]
    public void MaxGrade_MeasuresAlongTheRoad()
    {
        ICityTerrainSampler slope = SlopeZ(0.2f);
        float uphill = CityTerrain.MaxGradeDegrees(slope, Vector3.zero, new Vector3(0f, 0f, 100f));
        float across = CityTerrain.MaxGradeDegrees(slope, Vector3.zero, new Vector3(100f, 0f, 0f));
        Assert.That(uphill, Is.EqualTo(Mathf.Atan(0.2f) * Mathf.Rad2Deg).Within(0.1f));
        Assert.That(across, Is.EqualTo(0f).Within(0.01f), "Lungo la curva di livello la pendenza è nulla.");
        Assert.That(CityTerrain.MaxGradeDegrees(null, Vector3.zero, Vector3.forward * 100f), Is.EqualTo(0f));
    }

    [Test]
    public void Water_IsDetectedOnlyWhenEnabled()
    {
        CityData data = Create<CityData>();
        ICityTerrainSampler lake = new FunctionTerrainSampler((x, z) => x > 50f && x < 80f ? -5f : 2f);
        Vector3 a = Vector3.zero, b = new Vector3(120f, 0f, 0f);
        Assert.That(CityTerrain.CrossesWater(data, lake, a, b), Is.False, "Livello dell'acqua disattivato.");
        data.useWaterLevel = true;
        data.waterLevel = 0f;
        Assert.That(CityTerrain.CrossesWater(data, lake, a, b), Is.True);
        Assert.That(CityTerrain.CrossesWater(data, lake, a, new Vector3(40f, 0f, 0f)), Is.False);
    }

    [Test]
    public void FilterLots_DiscardsSteepAndKeepsGentleLots()
    {
        CityData data = Create<CityData>();
        data.maxBuildableSlopeDegrees = 15f;
        CityTerrain.OverrideSampler = new FunctionTerrainSampler((x, z) => x < 100f ? 0f : (x - 100f) * 0.5f);
        var block = new CityBlock(1);
        var lots = new List<CityLot> { Lot(new Vector3(20f, 0f, 20f)), Lot(new Vector3(150f, 0f, 20f)) };

        int removed = CityTerrain.FilterLots(data, block, lots);

        Assert.That(removed, Is.EqualTo(1));
        Assert.That(lots.Count, Is.EqualTo(1));
        Assert.That(lots[0].buildingCenter.x, Is.LessThan(100f));
        Assert.That(block.generatedLayoutAreas.Exists(a => a.typeId == "steep"), Is.True);

        data.steepLotMode = CitySteepLotMode.Keep;
        var kept = new List<CityLot> { Lot(new Vector3(150f, 0f, 20f)) };
        Assert.That(CityTerrain.FilterLots(data, null, kept), Is.EqualTo(0));
        Assert.That(kept[0].groundSlopeDegrees, Is.GreaterThan(20f), "In modalità Keep la pendenza resta annotata.");

        data.terrainAwareGeneration = false;
        var ignored = new List<CityLot> { Lot(new Vector3(150f, 0f, 20f)) };
        Assert.That(CityTerrain.FilterLots(data, null, ignored), Is.EqualTo(0));
    }

    [Test]
    public void LotGeneration_SkipsSteepPartOfBlock()
    {
        CityData data = Create<CityData>();
        data.globalRoadWidth = 4f;
        data.maxBuildableSlopeDegrees = 15f;
        ZoneType zone = Create<ZoneType>();
        GameObject prefab = new GameObject("Building");
        disposables.Add(prefab);
        CityBuilderPrefab meta = prefab.AddComponent<CityBuilderPrefab>();
        meta.autoComputeFromRenderers = false;
        meta.footprintSize = new Vector2(8f, 8f);
        zone.buildingPrefabEntries.Add(new ZonePrefabSpawnEntry { prefab = prefab, spawnProbability = 1f });
        var block = new CityBlock(1)
        {
            zoning = zone,
            vertices = new List<Vector3>
            {
                Vector3.zero, new Vector3(80f, 0f, 0f), new Vector3(80f, 0f, 80f), new Vector3(0f, 0f, 80f)
            }
        };

        CityTerrain.OverrideSampler = new FunctionTerrainSampler((x, z) => 0f);
        int flat = CityLotGenerator.GenerateLotsForBlock(block, zone, 0, data, new DefaultLotSelectionPlugin()).Count;
        // Metà est del blocco su un pendio del 60% (≈ 31°).
        CityTerrain.OverrideSampler = new FunctionTerrainSampler((x, z) => x < 40f ? 0f : (x - 40f) * 0.6f);
        List<CityLot> steep = CityLotGenerator.GenerateLotsForBlock(block, zone, 0, data, new DefaultLotSelectionPlugin());

        Assert.That(flat, Is.GreaterThan(0));
        Assert.That(steep.Count, Is.LessThan(flat));
        foreach (CityLot lot in steep)
            Assert.That(lot.groundSlopeDegrees, Is.LessThanOrEqualTo(15f));
        Assert.That(block.generatedLayoutAreas.Exists(a => a.typeId == "steep"), Is.True);
    }

    [Test]
    public void AmericanRoads_FollowContoursOnSteepSlope()
    {
        RoadProfile local = Create<RoadProfile>();
        local.hierarchyLevel = RoadHierarchyLevel.LocalStreet;
        RoadProfile major = Create<RoadProfile>();
        major.hierarchyLevel = RoadHierarchyLevel.MainRoad;
        RoadProfile highway = Create<RoadProfile>();
        highway.hierarchyLevel = RoadHierarchyLevel.Highway;

        AmericanCityConfig config = Create<AmericanCityConfig>();
        config.ResetToAmericanDefaults();
        config.maxGenerationRadius = 600f;
        config.majorGridSpacing = 300f;
        config.localStreetSpacing = 100f;
        config.localStreetMaxRadius = 600f;
        config.blockSizeVariation = 0f;
        config.localStreetContinuity = 1f;
        config.alleyEnabled = false;
        config.highwayProfile = highway;
        config.majorGridProfile = major;
        config.localStreetProfile = local;

        // Pendio del 30% (≈ 17°) lungo Z: oltre il limite di 10° delle strade locali.
        CityTerrain.OverrideSampler = SlopeZ(0.3f);
        CountLocalStreets(config, out int alongContour, out int uphill, out CityGenerationReport report);

        Assert.That(alongContour, Is.GreaterThan(0), "Le vie lungo le curve di livello restano.");
        Assert.That(uphill, Is.EqualTo(0), "Le vie in salita oltre il limite non vengono costruite.");
        Assert.That(report.warnings, Has.Some.Contains("Terreno"));

        CityTerrain.OverrideSampler = SlopeZ(0f);
        CountLocalStreets(config, out _, out int uphillFlat, out _);
        Assert.That(uphillFlat, Is.GreaterThan(0), "In piano la griglia locale è completa.");
    }

    private void CountLocalStreets(AmericanCityConfig config, out int alongX, out int alongZ, out CityGenerationReport report)
    {
        var managerObject = new GameObject("Terrain Road Test");
        CityData data = Create<CityData>();
        disposables.Add(managerObject);
        CityManager manager = managerObject.AddComponent<CityManager>();
        manager.SetCityData(data);

        report = new AmericanRoadNetworkPlugin().GenerateRoadNetwork(
            new CityGenerationContext { manager = manager, cityData = data, config = config });

        alongX = 0;
        alongZ = 0;
        foreach (CitySegment segment in data.segments)
        {
            if (segment.roadProfile == null || segment.roadProfile.hierarchyLevel != RoadHierarchyLevel.LocalStreet) continue;
            Vector3 delta = data.GetNode(segment.nodeB_ID).position - data.GetNode(segment.nodeA_ID).position;
            if (Mathf.Abs(delta.x) > Mathf.Abs(delta.z)) alongX++; else alongZ++;
        }
    }

    private static CityLot Lot(Vector3 centre)
    {
        return new CityLot(0, 1)
        {
            buildingCenter = centre,
            vertices = new List<Vector3>
            {
                centre + new Vector3(-5f, 0f, -5f), centre + new Vector3(5f, 0f, -5f),
                centre + new Vector3(5f, 0f, 5f), centre + new Vector3(-5f, 0f, 5f)
            }
        };
    }
}
}
