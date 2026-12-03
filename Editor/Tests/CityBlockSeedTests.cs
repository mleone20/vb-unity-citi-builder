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
/// <summary>Seed per blocco: stabilità, varianti e conservazione tra due rilevamenti.</summary>
public sealed class CityBlockSeedTests
{
    private GameObject managerObject;
    private CityData cityData;
    private CityManager manager;
    private ZoneType zone;
    private readonly List<Object> disposables = new List<Object>();

    [SetUp]
    public void SetUp()
    {
        managerObject = new GameObject("City Manager Seed Test");
        cityData = ScriptableObject.CreateInstance<CityData>();
        // I risultati non devono dipendere dal Terrain eventualmente aperto in scena.
        cityData.terrainAwareGeneration = false;
        cityData.globalRoadWidth = 2f;
        manager = managerObject.AddComponent<CityManager>();
        manager.SetCityData(cityData);

        zone = ScriptableObject.CreateInstance<ZoneType>();
        disposables.Add(zone);
        AddPrefab("Narrow", new Vector2(4f, 5f));
        AddPrefab("Medium", new Vector2(6f, 5f));
        AddPrefab("Wide", new Vector2(9f, 6f));
    }

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < disposables.Count; i++)
            if (disposables[i] != null) Object.DestroyImmediate(disposables[i]);
        disposables.Clear();
        Object.DestroyImmediate(managerObject);
        Object.DestroyImmediate(cityData);
    }

    [Test]
    public void StableKey_IgnoresStartVertexAndCollinearVertices()
    {
        var a = new CityBlock(1) { vertices = Square(new Vector3(100f, 0f, 40f), 30f) };
        var rotated = new CityBlock(2) { vertices = new List<Vector3>(a.vertices) };
        rotated.vertices.Add(rotated.vertices[0]);
        rotated.vertices.RemoveAt(0);
        var withMidpoint = new CityBlock(3) { vertices = new List<Vector3>(a.vertices) };
        withMidpoint.vertices.Insert(1, (a.vertices[0] + a.vertices[1]) * 0.5f);

        Assert.That(rotated.GetStableKey(), Is.EqualTo(a.GetStableKey()));
        Assert.That(withMidpoint.GetStableKey(), Is.EqualTo(a.GetStableKey()),
            "Un nodo aggiunto su un lato (es. planarizzazione) non deve cambiare il seed.");
        Assert.That(a.GetLayoutSeed(0), Is.EqualTo(withMidpoint.GetLayoutSeed(0)));
    }

    [Test]
    public void Lots_DoNotDependOnBlockOrder()
    {
        var block = new CityBlock(1) { zoning = zone, vertices = Square(Vector3.zero, 60f) };

        List<CityLot> first = CityLotGenerator.GenerateLotsForBlock(
            block, zone, 0, cityData, new DefaultLotSelectionPlugin());
        List<CityLot> moved = CityLotGenerator.GenerateLotsForBlock(
            block, zone, 37, cityData, new DefaultLotSelectionPlugin());

        Assert.That(first.Count, Is.GreaterThan(0));
        Assert.That(Signature(moved), Is.EqualTo(Signature(first)),
            "Lo stesso blocco in un'altra posizione della lista deve produrre gli stessi lotti.");
    }

    [Test]
    public void SeedOffset_ProducesDifferentVariants()
    {
        var block = new CityBlock(1) { zoning = zone, vertices = Square(Vector3.zero, 60f) };
        string baseline = Signature(CityLotGenerator.GenerateLotsForBlock(
            block, zone, 0, cityData, new DefaultLotSelectionPlugin()));

        bool anyDifferent = false;
        for (int offset = 1; offset <= 5 && !anyDifferent; offset++)
        {
            block.seedOffset = offset;
            anyDifferent = Signature(CityLotGenerator.GenerateLotsForBlock(
                block, zone, 0, cityData, new DefaultLotSelectionPlugin())) != baseline;
        }

        block.seedOffset = 0;
        string again = Signature(CityLotGenerator.GenerateLotsForBlock(
            block, zone, 0, cityData, new DefaultLotSelectionPlugin()));

        Assert.That(anyDifferent, Is.True, "Cambiare variante deve cambiare il layout.");
        Assert.That(again, Is.EqualTo(baseline), "Tornare alla variante 0 deve riprodurre il layout originale.");
    }

    [Test]
    public void CitySeed_ChangesLayoutOfAllBlocks()
    {
        var block = new CityBlock(1) { zoning = zone, vertices = Square(Vector3.zero, 60f) };
        int baselineSeed = block.GetLayoutSeed(cityData.lotLayoutSeed);
        cityData.lotLayoutSeed = 12345;
        Assert.That(block.GetLayoutSeed(cityData.lotLayoutSeed), Is.Not.EqualTo(baselineSeed));
    }

    [Test]
    public void ReplaceBlocks_KeepsSettingsOfBlocksInSamePosition()
    {
        BlockLayoutProfile profile = ScriptableObject.CreateInstance<BlockLayoutProfile>();
        disposables.Add(profile);
        CityBlock kept = manager.AddBlock(Square(Vector3.zero, 40f));
        kept.zoning = zone;
        kept.seedOffset = 3;
        kept.lotGapOverride = 1.5f;
        kept.layoutProfileOverride = profile;
        CityBlock removed = manager.AddBlock(Square(new Vector3(100f, 0f, 0f), 40f));
        removed.seedOffset = 9;

        // Nuovo rilevamento: stesso primo blocco (vertice iniziale diverso), il secondo sparisce.
        List<Vector3> sameShape = Square(Vector3.zero, 40f);
        sameShape.Add(sameShape[0]);
        sameShape.RemoveAt(0);
        List<CityBlock> created = manager.ReplaceBlocks(new List<List<Vector3>>
        {
            sameShape,
            Square(new Vector3(0f, 0f, 100f), 40f)
        });

        Assert.That(created.Count, Is.EqualTo(2));
        Assert.That(created[0].seedOffset, Is.EqualTo(3));
        Assert.That(created[0].zoning, Is.SameAs(zone));
        Assert.That(created[0].lotGapOverride, Is.EqualTo(1.5f));
        Assert.That(created[0].layoutProfileOverride, Is.SameAs(profile));
        Assert.That(created[1].seedOffset, Is.EqualTo(0), "Un blocco nuovo parte dalla variante base.");
        Assert.That(created[1].zoning, Is.Null);
    }

    [Test]
    public void ReplaceBlocks_KeepsLotsOnlyForLockedBlocks()
    {
        CityBlock locked = manager.AddBlock(Square(Vector3.zero, 40f));
        locked.layoutLocked = true;
        CityLot lockedLot = manager.AddLot(locked.id, Square(new Vector3(5f, 0f, 5f), 4f), new Vector3(7f, 0f, 7f), 5f);
        CityBlock unlocked = manager.AddBlock(Square(new Vector3(100f, 0f, 0f), 40f));
        manager.AddLot(unlocked.id, Square(new Vector3(105f, 0f, 5f), 4f), new Vector3(107f, 0f, 7f), 5f);

        List<CityBlock> created = manager.ReplaceBlocks(new List<List<Vector3>>
        {
            Square(Vector3.zero, 40f),
            Square(new Vector3(100f, 0f, 0f), 40f)
        });

        Assert.That(cityData.lots.Count, Is.EqualTo(1));
        Assert.That(cityData.lots[0], Is.SameAs(lockedLot));
        Assert.That(lockedLot.blockID, Is.EqualTo(created[0].id));
        Assert.That(created[0].lotIDs, Is.EqualTo(new List<int> { lockedLot.id }));
        Assert.That(created[0].layoutLocked, Is.True);
        Assert.That(created[1].lotIDs, Is.Empty);
    }

    [Test]
    public void StepBlockSeedOffset_ChangesOnlyTargetBlock()
    {
        CityBlock a = manager.AddBlock(Square(Vector3.zero, 40f));
        CityBlock b = manager.AddBlock(Square(new Vector3(100f, 0f, 0f), 40f));

        Assert.That(manager.StepBlockSeedOffset(a.id, +1), Is.True);
        Assert.That(manager.StepBlockSeedOffset(a.id, +1), Is.True);
        Assert.That(manager.StepBlockSeedOffset(b.id, 0), Is.False);

        Assert.That(a.seedOffset, Is.EqualTo(2));
        Assert.That(b.seedOffset, Is.EqualTo(0));
    }

    [Test]
    public void CitySeed_IsDeterministicAndInRange()
    {
        for (int i = 0; i < 200; i++)
        {
            float value = CitySeed.Value01(42, i, i * 3, 7);
            Assert.That(value, Is.GreaterThanOrEqualTo(0f).And.LessThan(1f));
            Assert.That(CitySeed.Value01(42, i, i * 3, 7), Is.EqualTo(value));
        }
        Assert.That(CitySeed.Hash(1, 2, 3), Is.Not.EqualTo(CitySeed.Hash(1, 2, 4)));
    }

    // ── Helper ───────────────────────────────────────────────────────────────

    private void AddPrefab(string name, Vector2 footprint)
    {
        GameObject go = new GameObject(name);
        disposables.Add(go);
        CityBuilderPrefab meta = go.AddComponent<CityBuilderPrefab>();
        meta.autoComputeFromRenderers = false;
        meta.footprintSize = footprint;
        zone.buildingPrefabEntries.Add(new ZonePrefabSpawnEntry { prefab = go, spawnProbability = 1f });
    }

    private static List<Vector3> Square(Vector3 origin, float size)
    {
        return new List<Vector3>
        {
            origin, origin + Vector3.right * size,
            origin + new Vector3(size, 0f, size), origin + Vector3.forward * size
        };
    }

    private static string Signature(List<CityLot> lots)
    {
        var parts = new List<string>(lots.Count);
        for (int i = 0; i < lots.Count; i++)
        {
            CityLot lot = lots[i];
            Vector3 c = lot.buildingCenter;
            parts.Add((lot.assignedPrefab != null ? lot.assignedPrefab.name : "-") +
                      "@" + c.x.ToString("F2") + "," + c.z.ToString("F2"));
        }
        return string.Join("|", parts);
    }
}
}
