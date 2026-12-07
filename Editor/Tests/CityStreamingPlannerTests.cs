using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using BSCCityBuilder.Streaming;

namespace BSCCityBuilder.Editor.Streaming.Tests
{
/// <summary>Fase 3 dello streaming: quali celle caricare e scaricare attorno al punto seguito.</summary>
public sealed class CityStreamingPlannerTests
{
    private CityStreamingIndex index;
    private CityStreamingSettings settings;
    private Dictionary<CityStreamingCell, CityStreamingCellState> states;

    [SetUp]
    public void SetUp()
    {
        index = ScriptableObject.CreateInstance<CityStreamingIndex>();
        states = new Dictionary<CityStreamingCell, CityStreamingCellState>();
        settings = new CityStreamingSettings
        {
            layers = new List<CityStreamingLayerSettings>
            {
                new CityStreamingLayerSettings(CityStreamingLayer.Base, 300f, 400f),
                new CityStreamingLayerSettings(CityStreamingLayer.Detail, 100f, 150f),
                new CityStreamingLayerSettings(CityStreamingLayer.Far, 0f, 0f, true),
            }
        };
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(index);

    /// <summary>Cella quadrata di 200 m con il contenuto esattamente nel suo quadrato.</summary>
    private CityStreamingCell Cell(CityStreamingLayer layer, int x, int z, CityStreamingCellState state = CityStreamingCellState.Unloaded)
    {
        var cell = new CityStreamingCell
        {
            layer = layer, coord = new Vector2Int(x, z),
            bounds = new Bounds(new Vector3(x * 200f + 100f, 0f, z * 200f + 100f), new Vector3(200f, 10f, 200f)),
            scenePath = "Assets/" + CityStreamingGrid.CellName(layer, new Vector2Int(x, z)) + ".unity"
        };
        index.cells.Add(cell);
        states[cell] = state;
        return cell;
    }

    private CityStreamingCellState StateOf(CityStreamingCell cell) =>
        states.TryGetValue(cell, out CityStreamingCellState state) ? state : CityStreamingCellState.Unloaded;

    private (List<CityStreamingRequest> load, List<CityStreamingCell> unload) Plan(Vector3 focus, Vector3 forward = default)
    {
        var load = new List<CityStreamingRequest>();
        var unload = new List<CityStreamingCell>();
        CityStreamingPlanner.Plan(index, settings, focus, forward, StateOf, load, unload);
        return (load, unload);
    }

    [Test]
    public void LoadsOnlyCellsWithinTheDistanceOfTheirLayer()
    {
        CityStreamingCell baseNear = Cell(CityStreamingLayer.Base, 0, 0);
        CityStreamingCell baseMid = Cell(CityStreamingLayer.Base, 2, 0);   // contenuto da x = 400: 250 m
        CityStreamingCell baseFar = Cell(CityStreamingLayer.Base, 4, 0);   // 650 m
        CityStreamingCell detailMid = Cell(CityStreamingLayer.Detail, 2, 0); // 250 m: oltre i 100 del dettaglio

        var (load, unload) = Plan(new Vector3(150f, 0f, 100f));

        var cells = load.ConvertAll(r => r.cell);
        Assert.That(cells, Is.EquivalentTo(new[] { baseNear, baseMid }));
        Assert.That(cells.Contains(baseFar), Is.False);
        Assert.That(cells.Contains(detailMid), Is.False);
        Assert.That(unload, Is.Empty);
    }

    [Test]
    public void LoadedCellsStayUntilTheUnloadDistance()
    {
        // Contenuto da x = 400. Punto a x = 50: 350 m, tra carico (300) e scarico (400).
        CityStreamingCell kept = Cell(CityStreamingLayer.Base, 2, 0, CityStreamingCellState.Loaded);
        CityStreamingCell notLoadedYet = Cell(CityStreamingLayer.Base, 2, 1);
        var (load, unload) = Plan(new Vector3(50f, 0f, 100f));
        Assert.That(unload, Is.Empty, "nel mezzo resta caricata");
        Assert.That(load.Exists(r => r.cell == notLoadedYet), Is.False, "nel mezzo non si carica");

        // Punto a x = -10: 410 m, oltre lo scarico.
        (load, unload) = Plan(new Vector3(-10f, 0f, 100f));
        Assert.That(unload, Is.EquivalentTo(new[] { kept }));
    }

    [Test]
    public void AlwaysLoadedLayersLoadFirstAndNeverUnload()
    {
        CityStreamingCell near = Cell(CityStreamingLayer.Base, 0, 0);
        CityStreamingCell far = Cell(CityStreamingLayer.Far, 20, 20);
        CityStreamingCell farLoaded = Cell(CityStreamingLayer.Far, -20, -20, CityStreamingCellState.Loaded);

        var (load, unload) = Plan(new Vector3(100f, 0f, 100f));

        Assert.That(load[0].cell, Is.SameAs(far), "prima dei livelli a distanza");
        Assert.That(load.ConvertAll(r => r.cell), Is.EquivalentTo(new[] { far, near }));
        Assert.That(unload.Contains(farLoaded), Is.False);
    }

    [Test]
    public void NearerCellsFirstAndCellsAheadBeforeThoseBehind()
    {
        CityStreamingCell east = Cell(CityStreamingLayer.Base, 1, 0);   // davanti, 100 m
        CityStreamingCell west = Cell(CityStreamingLayer.Base, -1, 0);  // dietro, 100 m
        CityStreamingCell under = Cell(CityStreamingLayer.Base, 0, 0);  // ci sta sopra: 0 m

        var (load, _) = Plan(new Vector3(100f, 0f, 100f), Vector3.right);

        Assert.That(load.ConvertAll(r => r.cell), Is.EqualTo(new[] { under, east, west }));
        Assert.That(load[1].score, Is.LessThan(load[2].score));
    }

    [Test]
    public void CellsAlreadyMovingOrWithoutSceneAreIgnored()
    {
        Cell(CityStreamingLayer.Base, 0, 0, CityStreamingCellState.Loading);
        Cell(CityStreamingLayer.Base, 1, 0, CityStreamingCellState.Unloading);
        CityStreamingCell noScene = Cell(CityStreamingLayer.Base, 0, 1);
        noScene.scenePath = null;

        var (load, unload) = Plan(new Vector3(100f, 0f, 100f));

        Assert.That(load, Is.Empty);
        Assert.That(unload, Is.Empty);
    }

    [Test]
    public void AreaIsReadyWhenEveryWantedCellIsLoaded()
    {
        CityStreamingCell near = Cell(CityStreamingLayer.Base, 0, 0);
        Cell(CityStreamingLayer.Base, 10, 0); // lontana: non conta
        CityStreamingCell always = Cell(CityStreamingLayer.Far, 30, 30);
        Vector3 focus = new Vector3(100f, 0f, 100f);

        Assert.That(CityStreamingPlanner.IsAreaReady(index, settings, focus, StateOf), Is.False);
        states[near] = CityStreamingCellState.Loaded;
        Assert.That(CityStreamingPlanner.IsAreaReady(index, settings, focus, StateOf), Is.False, "manca quella sempre caricata");
        states[always] = CityStreamingCellState.Loaded;
        Assert.That(CityStreamingPlanner.IsAreaReady(index, settings, focus, StateOf), Is.True);
    }

    [Test]
    public void HandlesMissingInput()
    {
        var load = new List<CityStreamingRequest>();
        CityStreamingPlanner.Plan(null, settings, Vector3.zero, Vector3.forward, StateOf, load, null);
        CityStreamingPlanner.Plan(index, null, Vector3.zero, Vector3.forward, StateOf, load, null);
        Assert.That(load, Is.Empty);
        Assert.That(CityStreamingPlanner.IsAreaReady(null, null, Vector3.zero, StateOf), Is.True);
    }
}
}
