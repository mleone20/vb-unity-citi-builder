using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using BSCCityBuilder.Streaming;
using BSCCityBuilder.Editor.Streaming;

namespace BSCCityBuilder.Editor.Streaming.Tests
{
/// <summary>Fase 1 dello streaming: griglia, impostazioni, indice e divisione degli oggetti generati in celle.</summary>
public sealed class CityStreamingTests
{
    private readonly List<Object> disposables = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < disposables.Count; i++)
            if (disposables[i] != null) Object.DestroyImmediate(disposables[i]);
        disposables.Clear();
    }

    private GameObject Root(string name)
    {
        var go = new GameObject(name);
        disposables.Add(go);
        return go;
    }

    private static GameObject Group(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go;
    }

    private static GameObject Cube(string name, Transform parent, Vector3 position, Vector3 size)
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = name;
        cube.transform.SetParent(parent, false);
        cube.transform.position = position;
        cube.transform.localScale = size;
        return cube;
    }

    // ── Griglia ──────────────────────────────────────────────────────────────

    [Test]
    public void Grid_CellOf_IsAlignedToTheWorldAndFloorsNegatives()
    {
        Assert.That(CityStreamingGrid.CellOf(new Vector3(0f, 50f, 0f), 200f), Is.EqualTo(new Vector2Int(0, 0)));
        Assert.That(CityStreamingGrid.CellOf(new Vector3(199.9f, 0f, 399.9f), 200f), Is.EqualTo(new Vector2Int(0, 1)));
        Assert.That(CityStreamingGrid.CellOf(new Vector3(200f, 0f, 0f), 200f), Is.EqualTo(new Vector2Int(1, 0)));
        Assert.That(CityStreamingGrid.CellOf(new Vector3(-0.1f, 0f, -200.1f), 200f), Is.EqualTo(new Vector2Int(-1, -2)));
        Assert.That(CityStreamingGrid.CellRect(new Vector2Int(-1, 2), 200f), Is.EqualTo(new Rect(-200f, 400f, 200f, 200f)));
    }

    [Test]
    public void Grid_DistanceXZ_IgnoresHeightAndIsZeroInside()
    {
        var bounds = new Bounds(new Vector3(100f, 0f, 100f), new Vector3(200f, 2f, 200f));
        Assert.That(CityStreamingGrid.DistanceXZ(new Vector3(50f, 500f, 50f), bounds), Is.EqualTo(0f));
        Assert.That(CityStreamingGrid.DistanceXZ(new Vector3(230f, 0f, 100f), bounds), Is.EqualTo(30f).Within(1e-3f));
        Assert.That(CityStreamingGrid.DistanceXZ(new Vector3(-30f, -80f, -40f), bounds), Is.EqualTo(50f).Within(1e-3f));
    }

    [Test]
    public void Grid_CellName_IsStable()
    {
        Assert.That(CityStreamingGrid.CellName(CityStreamingLayer.Buildings, new Vector2Int(3, -6)), Is.EqualTo("Buildings_3_-6"));
    }

    // ── Impostazioni ─────────────────────────────────────────────────────────

    [Test]
    public void Settings_Defaults_HaveEveryLayerWithHysteresis()
    {
        var settings = new CityStreamingSettings();
        Assert.That(settings.enabled, Is.False, "lo streaming si attiva a mano");
        Assert.That(settings.cellSize, Is.EqualTo(200f));
        foreach (CityStreamingLayer layer in System.Enum.GetValues(typeof(CityStreamingLayer)))
        {
            CityStreamingLayerSettings layerSettings = settings.Get(layer);
            Assert.That(layerSettings.layer, Is.EqualTo(layer));
            if (!layerSettings.alwaysLoaded)
                Assert.That(layerSettings.unloadDistance, Is.GreaterThan(layerSettings.loadDistance), layer.ToString());
        }
        Assert.That(settings.Get(CityStreamingLayer.Far).alwaysLoaded, Is.True);
        Assert.That(settings.Get(CityStreamingLayer.Detail).loadDistance,
            Is.LessThan(settings.Get(CityStreamingLayer.Buildings).loadDistance));
    }

    [Test]
    public void Settings_Validate_RepairsBrokenValues()
    {
        var settings = new CityStreamingSettings
        {
            cellSize = 0f,
            layers = new List<CityStreamingLayerSettings>
            {
                null,
                new CityStreamingLayerSettings(CityStreamingLayer.Detail, 100f, 50f),
                new CityStreamingLayerSettings(CityStreamingLayer.Detail, 999f, 1999f),
                new CityStreamingLayerSettings(CityStreamingLayer.Traffic, -5f, float.NaN),
            }
        };

        settings.Validate();

        Assert.That(settings.cellSize, Is.EqualTo(CityStreamingSettings.MinCellSize));
        Assert.That(settings.layers.Count, Is.EqualTo(System.Enum.GetValues(typeof(CityStreamingLayer)).Length));
        Assert.That(settings.layers.FindAll(l => l.layer == CityStreamingLayer.Detail).Count, Is.EqualTo(1));
        Assert.That(settings.Get(CityStreamingLayer.Detail).loadDistance, Is.EqualTo(100f), "resta la prima, non il doppione");
        Assert.That(settings.Get(CityStreamingLayer.Detail).unloadDistance, Is.EqualTo(100f + CityStreamingSettings.MinHysteresis));
        Assert.That(settings.Get(CityStreamingLayer.Traffic).loadDistance, Is.EqualTo(0f));
        Assert.That(settings.Get(CityStreamingLayer.Traffic).unloadDistance, Is.EqualTo(CityStreamingSettings.MinHysteresis));
        for (int i = 1; i < settings.layers.Count; i++)
            Assert.That(settings.layers[i].layer, Is.GreaterThan(settings.layers[i - 1].layer), "ordinati per livello");
    }

    [Test]
    public void Settings_Get_FallsBackToDefaultsWhenMissing()
    {
        var settings = new CityStreamingSettings { layers = null };
        Assert.That(settings.Get(CityStreamingLayer.Base).loadDistance, Is.EqualTo(600f));
    }

    // ── Indice ───────────────────────────────────────────────────────────────

    [Test]
    public void Index_FindsCellsAndCollectsByDistanceFromTheirContent()
    {
        var index = ScriptableObject.CreateInstance<CityStreamingIndex>();
        disposables.Add(index);
        index.cells.Add(new CityStreamingCell
        {
            layer = CityStreamingLayer.Base, coord = new Vector2Int(0, 0),
            bounds = new Bounds(new Vector3(100f, 0f, 100f), new Vector3(200f, 1f, 200f))
        });
        // Contenuto che sporge: la cella (2,0) ha un tratto lungo fino a x = 250.
        index.cells.Add(new CityStreamingCell
        {
            layer = CityStreamingLayer.Base, coord = new Vector2Int(2, 0),
            bounds = new Bounds(new Vector3(400f, 0f, 100f), new Vector3(300f, 1f, 50f))
        });
        index.cells.Add(new CityStreamingCell
        {
            layer = CityStreamingLayer.Detail, coord = new Vector2Int(0, 0),
            bounds = new Bounds(new Vector3(100f, 0f, 100f), new Vector3(200f, 1f, 200f))
        });

        Assert.That(index.Find(CityStreamingLayer.Base, new Vector2Int(2, 0)), Is.Not.Null);
        Assert.That(index.Find(CityStreamingLayer.Traffic, new Vector2Int(0, 0)), Is.Null);

        var near = new List<CityStreamingCell>();
        index.CollectWithin(CityStreamingLayer.Base, new Vector3(220f, 0f, 100f), 40f, near);
        Assert.That(near.Count, Is.EqualTo(2), "la cella (2,0) è vicina per il contenuto che sporge, non per il suo quadrato");

        index.SortCells();
        Assert.That(index.cells[0].layer, Is.EqualTo(CityStreamingLayer.Base));
        Assert.That(index.cells[1].coord, Is.EqualTo(new Vector2Int(2, 0)));
        Assert.That(index.cells[2].layer, Is.EqualTo(CityStreamingLayer.Detail));
    }

    // ── Divisione in celle ───────────────────────────────────────────────────

    [Test]
    public void Partition_BuildingsGoWholeIntoTheCellOfTheirRendererCenter()
    {
        GameObject buildings = Root("CitySpawnedBuildings");
        GameObject block = Group("Block_1", buildings.transform);
        // Edificio con il pivot all'origine e la geometria a x = 450: conta la geometria.
        GameObject offset = Group("Offset", block.transform);
        Cube("Walls", offset.transform, new Vector3(450f, 5f, 50f), new Vector3(20f, 10f, 20f));
        // Edificio senza renderer sulla radice, fatto di pezzi: resta un oggetto solo.
        GameObject kit = Group("Kit", block.transform);
        Cube("A", kit.transform, new Vector3(-10f, 3f, -10f), Vector3.one * 6f);
        Cube("B", kit.transform, new Vector3(-30f, 3f, -10f), Vector3.one * 6f);

        CityStreamingPartition partition = CityStreamingPartitioner.Partition(
            new[] { buildings.transform }, 200f, CityStreamingPartitioner.DefaultRules(), false);

        Assert.That(partition.units.Count, Is.EqualTo(2));
        CityStreamingUnit first = partition.units.Find(u => u.gameObject == offset);
        Assert.That(first.layer, Is.EqualTo(CityStreamingLayer.Buildings));
        Assert.That(first.cell, Is.EqualTo(new Vector2Int(2, 0)));
        CityStreamingUnit second = partition.units.Find(u => u.gameObject == kit);
        Assert.That(second.cell, Is.EqualTo(new Vector2Int(-1, -1)));
        Assert.That(second.bounds.size.x, Is.EqualTo(26f).Within(1e-3f), "ingombro di tutti i pezzi");
    }

    [Test]
    public void Partition_AutoRule_TakesTheFirstRenderableObjectOfEachBranch()
    {
        GameObject furniture = Root("Generated Street Furniture");
        GameObject lamps = Group("Lampioni", furniture.transform);
        GameObject lamp = Cube("Lamp", lamps.transform, new Vector3(10f, 3f, 10f), new Vector3(0.3f, 6f, 0.3f));
        Cube("Head", lamp.transform, new Vector3(10f, 6f, 10f), Vector3.one * 0.5f);
        GameObject empty = Group("Empty", lamps.transform);
        Group("Nothing", empty.transform);

        CityStreamingPartition partition = CityStreamingPartitioner.Partition(
            new[] { furniture.transform }, 200f, CityStreamingPartitioner.DefaultRules(), false);

        Assert.That(partition.units.Count, Is.EqualTo(1), "il lampione con la sua testa, niente oggetti vuoti");
        Assert.That(partition.units[0].gameObject, Is.SameAs(lamp));
        Assert.That(partition.units[0].layer, Is.EqualTo(CityStreamingLayer.Detail));
    }

    [Test]
    public void Partition_SpecificRuleWinsOverTheGenericOne()
    {
        GameObject openSpace = Root("Generated Open Space");
        GameObject ground = Group("Suolo", openSpace.transform);
        GameObject grass = Cube("Grass", ground.transform, new Vector3(50f, 0f, 50f), new Vector3(80f, 0.1f, 80f));
        GameObject park = Group("Parco", openSpace.transform);
        GameObject bench = Cube("Bench", park.transform, new Vector3(60f, 0.5f, 60f), Vector3.one);

        CityStreamingPartition partition = CityStreamingPartitioner.Partition(
            new[] { openSpace.transform }, 200f, CityStreamingPartitioner.DefaultRules(), false);

        Assert.That(partition.units.Count, Is.EqualTo(2), "nessun oggetto preso due volte");
        Assert.That(partition.units.Find(u => u.gameObject == grass).layer, Is.EqualTo(CityStreamingLayer.Base));
        Assert.That(partition.units.Find(u => u.gameObject == bench).layer, Is.EqualTo(CityStreamingLayer.Detail));
    }

    [Test]
    public void Partition_RoadsPrefixMatchesEveryRoadRootAndChildrenOfTheCity()
    {
        // Come nella scena: il manager ha le radici generate come figli diretti.
        GameObject city = Root("Città");
        GameObject gena = Group("Generated Roads (GeNa Pro)", city.transform);
        GameObject road = Cube("Road Mesh_1", Group("Road Meshes", gena.transform).transform,
            new Vector3(150f, 0f, 20f), new Vector3(300f, 0.2f, 10f));
        GameObject other = Group("Generated Roads", city.transform);
        GameObject junction = Cube("Junction_1", other.transform, new Vector3(-50f, 0f, -50f), new Vector3(20f, 0.2f, 20f));
        GameObject unrelated = Group("Altro", city.transform);
        Cube("Prop", unrelated.transform, Vector3.zero, Vector3.one);

        var searchRoots = new List<Transform> { city.transform };
        foreach (Transform child in city.transform) searchRoots.Add(child);
        CityStreamingPartition partition = CityStreamingPartitioner.Partition(
            searchRoots, 200f, CityStreamingPartitioner.DefaultRules(), false);

        Assert.That(partition.units.ConvertAll(u => u.gameObject), Is.EquivalentTo(new[] { road, junction }),
            "solo ciò che sta sotto le radici generate");
        Assert.That(partition.missingRoots, Does.Contain("Generated Traffic"));
        Assert.That(partition.missingRoots, Does.Not.Contain("Generated Roads"));

        CityStreamingCellContent cell = partition.GetCell(CityStreamingLayer.Base, new Vector2Int(0, 0));
        Assert.That(cell.units.Count, Is.EqualTo(1));
        Assert.That(partition.Overhang(cell), Is.EqualTo(100f).Within(0.01f), "il tratto di 300 m sporge di 100 m");
    }

    [Test]
    public void Partition_ToIndex_HasOneSortedCellPerLayerAndCoordinate()
    {
        GameObject traffic = Root("Generated Traffic");
        GameObject cars = Group("Auto", traffic.transform);
        Cube("Car1", cars.transform, new Vector3(10f, 1f, 10f), new Vector3(2f, 1.5f, 4f));
        Cube("Car2", cars.transform, new Vector3(30f, 1f, 10f), new Vector3(2f, 1.5f, 4f));
        Cube("Car3", cars.transform, new Vector3(-30f, 1f, 10f), new Vector3(2f, 1.5f, 4f));

        CityStreamingPartition partition = CityStreamingPartitioner.Partition(
            new[] { traffic.transform }, 200f, CityStreamingPartitioner.DefaultRules(), false);
        CityStreamingIndex index = partition.ToIndex();
        disposables.Add(index);

        Assert.That(index.cellSize, Is.EqualTo(200f));
        Assert.That(index.Count, Is.EqualTo(2));
        Assert.That(index.cells[0].coord, Is.EqualTo(new Vector2Int(-1, 0)));
        CityStreamingCell cell = index.Find(CityStreamingLayer.Traffic, new Vector2Int(0, 0));
        Assert.That(cell.objectCount, Is.EqualTo(2));
        Assert.That(cell.bounds.min.x, Is.EqualTo(9f).Within(1e-3f));
        Assert.That(cell.bounds.max.x, Is.EqualTo(31f).Within(1e-3f));
        Assert.That(string.IsNullOrEmpty(cell.scenePath), Is.True, "le scene arrivano con la cottura");
        StringAssert.Contains("Traffic: 3 oggetti in 2 celle", partition.ToReport());
    }

    [Test]
    public void Partition_HandlesEmptyInput()
    {
        Assert.That(CityStreamingPartitioner.Partition(null, 200f, CityStreamingPartitioner.DefaultRules()).units, Is.Empty);
        Assert.That(CityStreamingPartitioner.Partition(new Transform[0], 200f, null).units, Is.Empty);
        Assert.That(CityStreamingPartitioner.Partition((BSCCityBuilder.Management.CityManager)null).units, Is.Empty);
    }
}
}
