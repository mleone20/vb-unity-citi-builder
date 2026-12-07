using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Config;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Stile città: ruoli delle strade, fasce delle zone e motore di zoning condiviso.</summary>
public sealed class CityStyleTests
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

    [Test]
    public void ModularKit_LimitsTowerSlenderness()
    {
        ModularBuildingKit kit = Create<ModularBuildingKit>();
        kit.moduleWidth = 4f;
        kit.maxSlenderness = 7f;
        // Impronta 6 × 3 moduli: lato corto 12 m, altezza massima 84 m.
        Assert.That(ModularBuildingPlanner.MaxHeightFor(kit, 6, 3), Is.EqualTo(84f).Within(1e-4f));
        Assert.That(ModularBuildingPlanner.MaxHeightFor(kit, 3, 6), Is.EqualTo(84f).Within(1e-4f));
        kit.maxSlenderness = 0f;
        Assert.That(ModularBuildingPlanner.MaxHeightFor(kit, 6, 3), Is.EqualTo(float.MaxValue));
    }

    [Test]
    public void ZoneModularShare_BecomesKitWeights()
    {
        ZoneType zone = Create<ZoneType>();
        ModularBuildingKit kit = Create<ModularBuildingKit>();
        kit.styles.Add(new ModularBuildingStyle());
        var prefabs = new List<GameObject>();
        try
        {
            for (int i = 0; i < 4; i++)
            {
                prefabs.Add(new GameObject("Building" + i));
                zone.TryAddPrefab(prefabs[i]);
            }
            zone.TryAddModularKit(kit);
            Assert.That(zone.EstimatedModularShare, Is.EqualTo(0.2f).Within(1e-4f));

            // Vecchia quota del 60% con 4 prefab di peso 1: il kit vale 6 edifici.
            zone.SetModularShare(0.6f);
            Assert.That(zone.TotalModularKitWeight, Is.EqualTo(6f).Within(1e-3f));
            Assert.That(zone.EstimatedModularShare, Is.EqualTo(0.6f).Within(1e-3f));

            // Quota piena: peso massimo.
            zone.SetModularShare(1f);
            Assert.That(zone.TotalModularKitWeight, Is.EqualTo(ZoneType.MaxBuildingWeight));

            // Pesi oltre 1 restano tali anche per i prefab.
            zone.buildingPrefabEntries[0].spawnProbability = 5f;
            Assert.That(zone.GetValidPrefabEntries()[0].spawnProbability, Is.EqualTo(5f));
        }
        finally
        {
            foreach (GameObject prefab in prefabs) Object.DestroyImmediate(prefab);
        }
    }

    [Test]
    public void ZoneModularKits_AreBuildingEntries()
    {
        ZoneType zone = Create<ZoneType>();
        ModularBuildingKit towers = Create<ModularBuildingKit>();
        towers.styles.Add(new ModularBuildingStyle());
        ModularBuildingKit houses = Create<ModularBuildingKit>();
        houses.styles.Add(new ModularBuildingStyle());
        ModularBuildingKit empty = Create<ModularBuildingKit>();
        var prefab = new GameObject("Building");
        try
        {
            zone.buildingPrefabEntries.Add(new ZonePrefabSpawnEntry { prefab = prefab, spawnProbability = 1f });
            Assert.That(zone.TryAddModularKit(towers, 1f), Is.True);
            Assert.That(zone.TryAddModularKit(towers), Is.False);
            zone.TryAddModularKit(houses, 0.25f);
            zone.TryAddModularKit(empty);

            // Un kit senza stili non produce edifici; i kit non entrano tra i prefab interi.
            Assert.That(zone.GetModularKits(), Is.EqualTo(new[] { towers, houses }));
            Assert.That(zone.GetValidPrefabEntries().Count, Is.EqualTo(1));
            Assert.That(zone.GetPrimaryModularKit(), Is.SameAs(towers));

            // Scelta pesata: 1 contro 0.25.
            Assert.That(zone.PickModularKit(0.1f), Is.SameAs(towers));
            Assert.That(zone.PickModularKit(0.95f), Is.SameAs(houses));

            // Sostituire i prefab lascia i kit.
            zone.SetPrefabs(new GameObject[0]);
            Assert.That(zone.GetModularKits().Count, Is.EqualTo(2));
            Assert.That(zone.GetValidPrefabEntries().Count, Is.EqualTo(0));
        }
        finally
        {
            Object.DestroyImmediate(prefab);
        }
    }

    [Test]
    public void RoadFor_UsesRolesWithFallbacks()
    {
        CityStyle style = Create<CityStyle>();
        RoadProfile street = Create<RoadProfile>("Street");
        RoadProfile avenue = Create<RoadProfile>("Avenue");
        avenue.hierarchyLevel = RoadHierarchyLevel.MainRoad;
        style.AddRoadProfile(street);
        style.AddRoadProfile(avenue);
        style.SetDefaultRoadProfile(street);

        // Nessun ruolo: il primo tipo con quel livello, poi il predefinito.
        Assert.That(style.RoadFor(RoadHierarchyLevel.MainRoad), Is.SameAs(avenue));
        Assert.That(style.RoadFor(RoadHierarchyLevel.Highway), Is.SameAs(street));

        style.roadRoles.localStreet = street;
        Assert.That(style.RoadFor(RoadHierarchyLevel.Alley), Is.SameAs(street), "vicolo assente → strada locale");
        style.roadRoles.mainRoad = avenue;
        Assert.That(style.RoadFor(RoadHierarchyLevel.Highway), Is.SameAs(avenue), "autostrada assente → strada principale");
    }

    [Test]
    public void ZoneForPercent_PicksTheInnermostBandThatContainsIt()
    {
        ZoneType inner = Create<ZoneType>("Inner"), middle = Create<ZoneType>("Middle"), outer = Create<ZoneType>("Outer");
        var rules = new CityZoningRules();
        rules.bands.Add(new CityZoneBand { maxRadiusPercent = 60f, zone = middle });
        rules.bands.Add(new CityZoneBand { maxRadiusPercent = 20f, zone = inner });
        rules.bands.Add(new CityZoneBand { maxRadiusPercent = 90f, zone = outer });

        Assert.That(rules.ZoneForPercent(5f), Is.SameAs(inner));
        Assert.That(rules.ZoneForPercent(20f), Is.SameAs(inner));
        Assert.That(rules.ZoneForPercent(45f), Is.SameAs(middle));
        Assert.That(rules.ZoneForPercent(150f), Is.SameAs(outer), "oltre l'ultima fascia vale la più esterna");
    }

    [Test]
    public void Engine_ZonesByDistanceAndRespectsLockedBlocks()
    {
        ZoneType inner = Create<ZoneType>("Inner"), outer = Create<ZoneType>("Outer"), painted = Create<ZoneType>("Painted");
        CityData data = Create<CityData>();
        data.blocks.AddRange(Grid(9, 50f));
        CityBlock locked = data.blocks[0];
        locked.zoning = painted;
        locked.layoutLocked = true;

        var rules = new CityZoningRules { noisePercent = 0f, arterialPullPercent = 0f, smoothingIterations = 0, parkBlockShare = 0f };
        rules.bands.Add(new CityZoneBand { maxRadiusPercent = 40f, zone = inner });
        rules.bands.Add(new CityZoneBand { maxRadiusPercent = 100f, zone = outer });
        var context = new CityZoningContext { center = new Vector3(225f, 0f, 225f), radius = 300f, gridSpacing = 200f };

        CityZoningResult result = CityZoningEngine.Assign(data, rules, context);

        Assert.That(result.locked, Is.EqualTo(1));
        Assert.That(locked.zoning, Is.SameAs(painted), "l'isolato bloccato tiene la zona dipinta");
        Assert.That(data.blocks[4 * 9 + 4].zoning, Is.SameAs(inner), "centro");
        Assert.That(data.blocks[8].zoning, Is.SameAs(outer), "angolo");
        Assert.That(result.zoned, Is.EqualTo(80));
        Assert.That(result.unmapped, Is.EqualTo(0));
    }

    [Test]
    public void Engine_ArterialZoneAndParksAreDeterministic()
    {
        ZoneType housing = Create<ZoneType>("Housing"), shops = Create<ZoneType>("Shops"), park = Create<ZoneType>("Park");
        park.openSpaceTypeId = "park";
        RoadProfile main = Create<RoadProfile>("Main");
        main.hierarchyLevel = RoadHierarchyLevel.MainRoad;

        CityData data = Create<CityData>();
        data.blocks.AddRange(Grid(8, 60f));
        // Arteria lungo x = 240 (in mezzo alla griglia).
        data.nodes.Add(new CityNode(1, new Vector3(240f, 0f, 0f)));
        data.nodes.Add(new CityNode(2, new Vector3(240f, 0f, 480f)));
        data.segments.Add(new CitySegment(1, 1, 2) { roadProfile = main });

        var rules = new CityZoningRules
        {
            noisePercent = 0f, arterialPullPercent = 0f, smoothingIterations = 0,
            arterialZone = shops, arterialMinInfluence = 0.5f, arterialMaxRadiusPercent = 100f,
            parkZone = park, parkBlockShare = 0.25f, parkMinBlockArea = 100f
        };
        rules.bands.Add(new CityZoneBand { maxRadiusPercent = 100f, zone = housing });
        CityZoningContext context = CityZoningContext.FromNetwork(data, 7);
        context.radius = 400f;
        context.center = new Vector3(240f, 0f, 240f);

        CityZoningResult first = CityZoningEngine.Assign(data, rules, context);
        var zones = new List<ZoneType>();
        foreach (CityBlock block in data.blocks) zones.Add(block.zoning);
        CityZoningResult second = CityZoningEngine.Assign(data, rules, context);

        Assert.That(first.arterialZoned, Is.GreaterThan(0));
        Assert.That(first.parkZoned, Is.GreaterThan(0));
        Assert.That(second.parkZoned, Is.EqualTo(first.parkZoned));
        for (int i = 0; i < zones.Count; i++) Assert.That(data.blocks[i].zoning, Is.SameAs(zones[i]));
        foreach (CityBlock block in data.blocks)
        {
            float distance = Mathf.Abs(block.GetCenter().x - 240f);
            if (block.zoning == shops) Assert.That(distance, Is.LessThan(60f), "la zona delle arterie sta vicino all'arteria");
        }
    }

    [Test]
    public void Engine_GuaranteesMinimumParks_AndPreviewLeavesBlocksUntouched()
    {
        ZoneType housing = Create<ZoneType>("Housing"), park = Create<ZoneType>("Park");
        park.openSpaceTypeId = "park";
        CityData data = Create<CityData>();
        data.blocks.AddRange(Grid(3, 60f));

        // Quota minuscola: l'estrazione da sola non dà parchi su 9 isolati.
        var rules = new CityZoningRules
        {
            noisePercent = 0f, arterialPullPercent = 0f, smoothingIterations = 0,
            parkZone = park, parkBlockShare = 0.0001f, parkMinBlockArea = 100f, parkMinCount = 2
        };
        rules.bands.Add(new CityZoneBand { maxRadiusPercent = 100f, zone = housing });
        var context = new CityZoningContext { center = new Vector3(90f, 0f, 90f), radius = 200f, gridSpacing = 200f, seed = 3 };

        CityZoningEngine.Preview(data, rules, context, out ZoneType[] preview);
        foreach (CityBlock block in data.blocks) Assert.That(block.zoning, Is.Null, "l'anteprima non cambia gli isolati");
        int previewParks = 0;
        foreach (ZoneType zone in preview) if (zone == park) previewParks++;
        Assert.That(previewParks, Is.EqualTo(2));

        CityZoningResult result = CityZoningEngine.Assign(data, rules, context);
        Assert.That(result.parkZoned, Is.EqualTo(2));
        for (int i = 0; i < data.blocks.Count; i++) Assert.That(data.blocks[i].zoning, Is.SameAs(preview[i]), "anteprima = risultato");

        rules.parkMinCount = 0;
        Assert.That(CityZoningEngine.Assign(data, rules, context).parkZoned, Is.EqualTo(0), "senza minimo vale solo la quota");
    }

    [Test]
    public void AmericanGrid_ClosedCellsNeedAllFourCornersInsideTheRadius()
    {
        AmericanCityConfig config = Create<AmericanCityConfig>();
        config.majorGridSpacing = 360f;
        config.majorGridSpacingZ = 360f;
        Assert.That(BSCCityBuilder.Editor.Plugins.Default.AmericanRoadNetworkPlugin.MinRadiusForOneRing(config),
            Is.EqualTo(509.1f).Within(0.1f));
        Assert.That(BSCCityBuilder.Editor.Plugins.Default.AmericanRoadNetworkPlugin.IsClosedCell(config, 0, 0, 515f), Is.True);
        Assert.That(BSCCityBuilder.Editor.Plugins.Default.AmericanRoadNetworkPlugin.IsClosedCell(config, -1, -1, 515f), Is.True);
        Assert.That(BSCCityBuilder.Editor.Plugins.Default.AmericanRoadNetworkPlugin.IsClosedCell(config, 0, 0, 420f), Is.False,
            "con 420 m l'angolo (360, 360) è fuori");
        Assert.That(BSCCityBuilder.Editor.Plugins.Default.AmericanRoadNetworkPlugin.IsClosedCell(config, 1, 0, 800f), Is.False,
            "l'angolo (720, 360) dista 805 m");
    }

    [Test]
    public void FromNetwork_UsesCentroidAndFarthestNode()
    {
        CityData data = Create<CityData>();
        data.nodes.Add(new CityNode(1, new Vector3(-100f, 0f, 0f)));
        data.nodes.Add(new CityNode(2, new Vector3(100f, 0f, 0f)));
        data.nodes.Add(new CityNode(3, new Vector3(0f, 0f, 300f)));
        data.segments.Add(new CitySegment(1, 1, 2));

        CityZoningContext context = CityZoningContext.FromNetwork(data, 3);

        Assert.That(context.center.x, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(context.center.z, Is.EqualTo(100f).Within(1e-3f));
        Assert.That(context.radius, Is.EqualTo(200f).Within(1e-3f));
        Assert.That(context.seed, Is.EqualTo(3));
    }

    [Test]
    public void RulesFromAmericanConfig_CopiesRingsAndFields()
    {
        AmericanCityConfig config = Create<AmericanCityConfig>();
        ZoneType a = Create<ZoneType>("A"), b = Create<ZoneType>("B");
        config.zoneRings = new List<ZoneRing>
        {
            new ZoneRing { label = "A", maxRadiusPercent = 30f, zoneType = a },
            new ZoneRing { label = "B", maxRadiusPercent = 100f, zoneType = b }
        };
        config.parkBlockShare = 0.12f;
        config.arterialZone = b;

        CityZoningRules rules = CityZoningEngine.RulesFrom(config);

        Assert.That(rules.bands.Count, Is.EqualTo(2));
        Assert.That(rules.ZoneForPercent(10f), Is.SameAs(a));
        Assert.That(rules.parkBlockShare, Is.EqualTo(0.12f));
        Assert.That(rules.arterialZone, Is.SameAs(b));
    }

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
}
}
