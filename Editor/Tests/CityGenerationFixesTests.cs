using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Components;
using BSCCityBuilder.Plugins;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>
/// Regressioni per: vicoli ciechi nel rilevamento blocchi, lookup indicizzati,
/// clearance lungo strade curve, orientamento su blocchi concavi e riferimento
/// diretto al prefab assegnato.
/// </summary>
public sealed class CityGenerationFixesTests
{
    private GameObject managerObject;
    private CityData cityData;
    private CityManager manager;
    private readonly List<Object> disposables = new List<Object>();

    [SetUp]
    public void SetUp()
    {
        managerObject = new GameObject("City Manager Fixes Test");
        cityData = ScriptableObject.CreateInstance<CityData>();
        // I risultati non devono dipendere dal Terrain eventualmente aperto in scena.
        cityData.terrainAwareGeneration = false;
        manager = managerObject.AddComponent<CityManager>();
        manager.SetCityData(cityData);
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < disposables.Count; i++)
        {
            if (disposables[i] != null) Object.DestroyImmediate(disposables[i]);
        }
        disposables.Clear();
        Object.DestroyImmediate(managerObject);
        Object.DestroyImmediate(cityData);
    }

    // ── Rilevamento blocchi ──────────────────────────────────────────────────

    [Test]
    public void BlockDetector_KeepsBlockContainingDeadEndStreet()
    {
        CityNode[] square = AddSquare(Vector3.zero, 20f);
        CityNode tip = manager.AddNode(new Vector3(6f, 0f, 6f));
        manager.AddSegment(square[0].id, tip.id);

        var blocks = CityBlockDetector.DetectBlocks(cityData);

        Assert.That(blocks.Count, Is.EqualTo(1));
        Assert.That(blocks[0].Count, Is.EqualTo(4), "Lo sperone del vicolo cieco deve essere rimosso dal contorno.");
        Assert.That(Mathf.Abs(SignedArea(blocks[0])), Is.EqualTo(400f).Within(0.01f));
    }

    [Test]
    public void BlockDetector_KeepsBlockWithBranchingDeadEndTree()
    {
        CityNode[] square = AddSquare(Vector3.zero, 30f);
        CityNode mid = manager.AddNode(new Vector3(10f, 0f, 10f));
        CityNode leafA = manager.AddNode(new Vector3(15f, 0f, 12f));
        CityNode leafB = manager.AddNode(new Vector3(12f, 0f, 18f));
        manager.AddSegment(square[1].id, mid.id);
        manager.AddSegment(mid.id, leafA.id);
        manager.AddSegment(mid.id, leafB.id);

        var blocks = CityBlockDetector.DetectBlocks(cityData);

        Assert.That(blocks.Count, Is.EqualTo(1));
        Assert.That(blocks[0].Count, Is.EqualTo(4));
        Assert.That(Mathf.Abs(SignedArea(blocks[0])), Is.EqualTo(900f).Within(0.01f));
    }

    [Test]
    public void BlockDetector_DeadEndOutsideDoesNotCreateBlocks()
    {
        CityNode[] square = AddSquare(Vector3.zero, 20f);
        CityNode tip = manager.AddNode(new Vector3(-10f, 0f, -10f));
        manager.AddSegment(square[0].id, tip.id);

        var blocks = CityBlockDetector.DetectBlocks(cityData);

        Assert.That(blocks.Count, Is.EqualTo(1));
        Assert.That(blocks[0].Count, Is.EqualTo(4));
    }

    // ── Lookup indicizzati ───────────────────────────────────────────────────

    [Test]
    public void IndexedLookup_StaysCorrectAfterDirectListChanges()
    {
        CityNode a = manager.AddNode(Vector3.zero);
        CityNode b = manager.AddNode(Vector3.right);
        Assert.That(cityData.GetNode(b.id), Is.SameAs(b));

        cityData.nodes.Remove(a);
        Assert.That(cityData.GetNode(a.id), Is.Null, "Un nodo rimosso non deve essere restituito dall'indice.");
        Assert.That(cityData.GetNode(b.id), Is.SameAs(b));

        var replacement = new CityNode(b.id, Vector3.forward);
        cityData.nodes[0] = replacement;
        Assert.That(cityData.GetNode(b.id), Is.SameAs(replacement), "Dopo Undo gli oggetti vengono ricreati.");
        Assert.That(cityData.GetNode(999), Is.Null);
    }

    [Test]
    public void Clone_CopiesLotPrefabAndSizing()
    {
        GameObject prefab = CreatePrefab("Clone Prefab", new Vector2(4f, 4f));
        cityData.lots.Add(new CityLot(7, 1)
        {
            assignedPrefab = prefab,
            sizeFactor = 1.3f,
            lotGap = 0.4f
        });

        CityData clone = cityData.Clone();
        disposables.Add(clone);

        Assert.That(clone.lots[0].assignedPrefab, Is.SameAs(prefab));
        Assert.That(clone.lots[0].sizeFactor, Is.EqualTo(1.3f));
        Assert.That(clone.lots[0].lotGap, Is.EqualTo(0.4f));
    }

    // ── Layout lotti ─────────────────────────────────────────────────────────

    [Test]
    public void FrontageLots_RespectWidthOfCurvedRoad()
    {
        cityData.globalRoadWidth = 2f;
        RoadProfile wide = ScriptableObject.CreateInstance<RoadProfile>();
        disposables.Add(wide);
        wide.roadWidth = 12f;
        wide.blockInset = 0f;

        CityNode a = manager.AddNode(new Vector3(0f, 0f, 0f));
        CityNode b = manager.AddNode(new Vector3(60f, 0f, 0f));
        CityNode c = manager.AddNode(new Vector3(60f, 0f, 60f));
        CityNode d = manager.AddNode(new Vector3(0f, 0f, 60f));
        CitySegment curved = manager.AddSegment(a.id, b.id);
        curved.roadProfile = wide;
        curved.geometryType = CitySegmentGeometryType.Bezier;
        curved.controlPointA = new Vector3(20f, 0f, -8f);
        curved.controlPointB = new Vector3(40f, 0f, -8f);
        manager.AddSegment(b.id, c.id);
        manager.AddSegment(c.id, d.id);
        manager.AddSegment(d.id, a.id);

        var detected = CityBlockDetector.DetectBlocks(cityData);
        Assert.That(detected.Count, Is.EqualTo(1));
        var block = new CityBlock(1) { vertices = detected[0] };
        ZoneType zone = CreateZone(CreatePrefab("Small House", new Vector2(4f, 4f)));

        var lots = CityLotGenerator.GenerateFrontageLotsForBlock(
            block, zone, 0, cityData, false, new DefaultLotSelectionPlugin());

        Assert.That(lots.Count, Is.GreaterThan(0));
        float required = wide.roadWidth * 0.5f;
        for (int i = 0; i < lots.Count; i++)
        {
            for (int v = 0; v < lots[i].vertices.Count; v++)
            {
                float distance = CityRoadGeometry.DistancePointToSegmentPathXZ(
                    cityData, curved, lots[i].vertices[v], 64);
                Assert.That(distance, Is.GreaterThanOrEqualTo(required - 0.05f),
                    "Il lotto " + i + " invade la carreggiata della strada curva.");
            }
        }
    }

    [Test]
    public void FrontageLots_FaceInwardOnConcaveBlock()
    {
        cityData.globalRoadWidth = 2f;
        // Blocco a L: la media dei vertici (28, 28) cade fuori dal poligono. Bracci larghi 24 m: in uno
        // stretto i lotti dei due lati opposti si sovrapporrebbero e il generatore ne terrebbe uno solo.
        var block = new CityBlock(1)
        {
            vertices = new List<Vector3>
            {
                new Vector3(0f, 0f, 0f), new Vector3(60f, 0f, 0f), new Vector3(60f, 0f, 24f),
                new Vector3(24f, 0f, 24f), new Vector3(24f, 0f, 60f), new Vector3(0f, 0f, 60f)
            }
        };
        ZoneType zone = CreateZone(CreatePrefab("Small House", new Vector2(4f, 4f)));

        var lots = CityLotGenerator.GenerateFrontageLotsForBlock(
            block, zone, 0, cityData, false, new DefaultLotSelectionPlugin());

        bool alongInnerEdge = false;
        for (int i = 0; i < lots.Count; i++)
        {
            Vector3 center = lots[i].buildingCenter;
            Assert.That(PointInPolygonXZ(center, block.vertices), Is.True);
            // Lotti affacciati sul lato interno (60,24)->(24,24): stanno appena sotto z = 24.
            if (center.x > 26f && center.z > 14f && center.z < 24f) alongInnerEdge = true;
        }
        Assert.That(alongInnerEdge, Is.True, "Il lato concavo deve ricevere lotti orientati verso l'interno.");
    }

    [Test]
    public void Lots_StorePrefabReferenceThatSurvivesZoneReordering()
    {
        cityData.globalRoadWidth = 2f;
        GameObject first = CreatePrefab("First", new Vector2(5f, 5f));
        GameObject second = CreatePrefab("Second", new Vector2(6f, 5f));
        ZoneType zone = CreateZone(first, second);
        var block = new CityBlock(1)
        {
            vertices = new List<Vector3>
            {
                new Vector3(0f, 0f, 0f), new Vector3(40f, 0f, 0f),
                new Vector3(40f, 0f, 40f), new Vector3(0f, 0f, 40f)
            }
        };

        var lots = CityLotGenerator.GenerateFrontageLotsForBlock(
            block, zone, 0, cityData, false, new DefaultLotSelectionPlugin());
        Assert.That(lots.Count, Is.GreaterThan(0));
        var expected = new List<GameObject>();
        for (int i = 0; i < lots.Count; i++)
        {
            Assert.That(lots[i].assignedPrefab, Is.Not.Null);
            expected.Add(lots[i].assignedPrefab);
        }

        zone.buildingPrefabEntries.Reverse();

        for (int i = 0; i < lots.Count; i++)
        {
            Assert.That(lots[i].ResolveAssignedPrefab(zone), Is.SameAs(expected[i]));
        }
    }

    [Test]
    public void LegacyLotIndex_ResolvesThroughLayoutPrefabList()
    {
        GameObject withoutMetadata = new GameObject("No Metadata");
        disposables.Add(withoutMetadata);
        GameObject valid = CreatePrefab("Valid", new Vector2(4f, 4f));
        ZoneType zone = CreateZone(withoutMetadata, valid);
        var legacy = new CityLot(1, 1) { assignedPrefabIndex = 0 };

        Assert.That(legacy.ResolveAssignedPrefab(zone), Is.SameAs(valid));
    }

    // ── Helper ───────────────────────────────────────────────────────────────

    private CityNode[] AddSquare(Vector3 origin, float size)
    {
        CityNode a = manager.AddNode(origin);
        CityNode b = manager.AddNode(origin + Vector3.right * size);
        CityNode c = manager.AddNode(origin + new Vector3(size, 0f, size));
        CityNode d = manager.AddNode(origin + Vector3.forward * size);
        manager.AddSegment(a.id, b.id);
        manager.AddSegment(b.id, c.id);
        manager.AddSegment(c.id, d.id);
        manager.AddSegment(d.id, a.id);
        return new[] { a, b, c, d };
    }

    private GameObject CreatePrefab(string name, Vector2 footprint)
    {
        GameObject go = new GameObject(name);
        disposables.Add(go);
        CityBuilderPrefab meta = go.AddComponent<CityBuilderPrefab>();
        meta.autoComputeFromRenderers = false;
        meta.footprintSize = footprint;
        return go;
    }

    private ZoneType CreateZone(params GameObject[] prefabs)
    {
        ZoneType zone = ScriptableObject.CreateInstance<ZoneType>();
        disposables.Add(zone);
        for (int i = 0; i < prefabs.Length; i++)
        {
            zone.buildingPrefabEntries.Add(new ZonePrefabSpawnEntry { prefab = prefabs[i], spawnProbability = 1f });
        }
        return zone;
    }

    private static float SignedArea(IReadOnlyList<Vector3> polygon)
    {
        float area = 0f;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector3 a = polygon[i];
            Vector3 b = polygon[(i + 1) % polygon.Count];
            area += a.x * b.z - b.x * a.z;
        }
        return area * 0.5f;
    }

    private static bool PointInPolygonXZ(Vector3 point, List<Vector3> polygon)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            Vector3 pi = polygon[i];
            Vector3 pj = polygon[j];
            if (((pi.z > point.z) != (pj.z > point.z)) &&
                point.x < (pj.x - pi.x) * (point.z - pi.z) / (pj.z - pi.z) + pi.x)
            {
                inside = !inside;
            }
        }
        return inside;
    }
}
}
