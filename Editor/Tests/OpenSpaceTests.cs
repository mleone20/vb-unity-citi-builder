using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Roads;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Spazi aperti: suolo, vialetti, bordo e oggetti di parchi e cortili.</summary>
public sealed class OpenSpaceTests
{
    private readonly List<Object> disposables = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < disposables.Count; i++)
            if (disposables[i] != null) Object.DestroyImmediate(disposables[i]);
        disposables.Clear();
    }

    [Test]
    public void Triangulate_ConcavePolygonCoversItsAreaFacingUp()
    {
        var l = new List<Vector2>
        {
            new Vector2(0, 0), new Vector2(120, 0), new Vector2(120, 50),
            new Vector2(60, 50), new Vector2(60, 80), new Vector2(0, 80)
        };
        List<int> triangles = OpenSpacePlanner.Triangulate(l);

        Assert.That(triangles.Count, Is.EqualTo((l.Count - 2) * 3));
        float area = 0f;
        for (int i = 0; i < triangles.Count; i += 3)
        {
            Vector2 a = l[triangles[i]], b = l[triangles[i + 1]], c = l[triangles[i + 2]];
            float cross = CityPolygon2D.Cross(b - a, c - a);
            Assert.That(cross, Is.LessThan(0f), "triangoli in senso orario: normale verso +Y in Unity");
            area += -cross * 0.5f;
        }
        Assert.That(area, Is.EqualTo(120f * 50f + 60f * 30f).Within(0.5f));
    }

    [Test]
    public void Park_HasPathsPlazaGatesAndScatterAwayFromPaths()
    {
        OpenSpaceStyle park = ParkStyle();
        var area = new OpenSpaceArea { typeId = "park", polygon = Rect(0f, 0f, 100f, 80f), seed = 3 };

        OpenSpacePlan plan = OpenSpacePlanner.Plan(new[] { area }, new[] { park }, 1);

        Assert.That(plan.areasFilled, Is.EqualTo(1));
        Assert.That(plan.surfaces.FindAll(s => s.kind == OpenSpaceSurfaceKind.Path).Count, Is.EqualTo(3), "2 vialetti + piazza");
        Assert.That(plan.items.FindAll(i => i.role == OpenSpaceItemRole.Centerpiece).Count, Is.EqualTo(1));

        List<OpenSpaceItem> border = plan.items.FindAll(i => i.role == OpenSpaceItemRole.Border);
        Assert.That(border.Count, Is.GreaterThan(80));
        foreach (OpenSpaceItem item in border)
        {
            // Varchi: nessun elemento del bordo sui due vialetti (x = 50 e z = 40), più il margine.
            float toPath = Mathf.Min(Mathf.Abs(item.position.x - 50f), Mathf.Abs(item.position.z - 40f));
            Assert.That(toPath, Is.GreaterThanOrEqualTo(1.5f + 1f - 1e-3f));
        }

        List<OpenSpaceItem> trees = plan.items.FindAll(i => i.role == OpenSpaceItemRole.Scatter && i.scatterIndex == 1);
        Assert.That(trees.Count, Is.InRange(40, 48), "8000 m² × 6 / 1000");
        foreach (OpenSpaceItem tree in trees)
        {
            var p = new Vector2(tree.position.x, tree.position.z);
            Assert.That(Mathf.Min(Mathf.Abs(p.x - 50f), Mathf.Abs(p.y - 40f)), Is.GreaterThanOrEqualTo(1.5f + 2f - 1e-3f));
            Assert.That(CityPolygon2D.DistanceToBoundary(area.polygon, p), Is.GreaterThanOrEqualTo(3f - 1e-3f));
            Assert.That(Vector2.Distance(p, new Vector2(50f, 40f)), Is.GreaterThanOrEqualTo(8f - 1e-3f));
        }

        List<OpenSpaceItem> benches = plan.items.FindAll(i => i.role == OpenSpaceItemRole.Scatter && i.scatterIndex == 0);
        Assert.That(benches.Count, Is.GreaterThan(4));
        foreach (OpenSpaceItem bench in benches)
        {
            var p = new Vector2(bench.position.x, bench.position.z);
            float toPath = Mathf.Min(Mathf.Abs(p.x - 50f), Mathf.Abs(p.y - 40f));
            Assert.That(toPath, Is.EqualTo(1.5f + 0.6f).Within(1e-3f));
            Vector3 forward = Quaternion.Euler(0f, bench.yaw, 0f) * Vector3.forward;
            Vector2 towardPath = Mathf.Abs(p.x - 50f) < Mathf.Abs(p.y - 40f)
                ? new Vector2(Mathf.Sign(50f - p.x), 0f) : new Vector2(0f, Mathf.Sign(40f - p.y));
            Assert.That(Vector2.Dot(new Vector2(forward.x, forward.z), towardPath), Is.GreaterThan(0.99f), "la panchina guarda il vialetto");
        }
    }

    [Test]
    public void BlockGround_ScatterAvoidsObstaclesAndIsDeterministic()
    {
        var style = new OpenSpaceStyle
        {
            typeIds = new List<string> { OpenSpaceStyle.BlockTypeId },
            scatter = { new OpenSpaceScatter { prefabs = { null }, density = 10f, minSpacing = 3f, edgeClearance = 1f, obstacleClearance = 2f } }
        };
        var area = new OpenSpaceArea { typeId = "block", polygon = Rect(0f, 0f, 80f, 60f), seed = 9 };
        area.obstacles.Add(Rect(10f, 10f, 40f, 50f));

        OpenSpacePlan a = OpenSpacePlanner.Plan(new[] { area }, new[] { style }, 2);
        OpenSpacePlan b = OpenSpacePlanner.Plan(new[] { area }, new[] { style }, 2);

        Assert.That(a.items.Count, Is.GreaterThan(10));
        Assert.That(a.items.Count, Is.EqualTo(b.items.Count));
        for (int i = 0; i < a.items.Count; i++)
        {
            Assert.That(a.items[i].position, Is.EqualTo(b.items[i].position));
            var p = new Vector2(a.items[i].position.x, a.items[i].position.z);
            bool clear = p.x < 8f || p.x > 42f || p.y < 8f || p.y > 52f;
            Assert.That(clear, Is.True, "nessun oggetto sopra o a ridosso dell'edificio");
        }
        Assert.That(OpenSpacePlanner.Plan(new[] { area }, new OpenSpaceStyle[0], 2).areasWithoutStyle, Is.EqualTo(1));
    }

    [Test]
    public void ParkZone_TurnsTheBlockIntoAnOpenSpaceArea()
    {
        CityData cityData = Create<CityData>();
        cityData.terrainAwareGeneration = false;
        cityData.globalRoadWidth = 6f;
        ZoneType park = Create<ZoneType>();
        park.openSpaceTypeId = "park";

        var block = new CityBlock(1) { zoning = park, vertices = ToWorld(Rect(0f, 0f, 120f, 90f)) };
        List<CityLot> lots = CityLotGenerator.GenerateLotsForBlock(block, park, 0, cityData, new DefaultLotSelectionPlugin());

        Assert.That(lots, Is.Empty);
        Assert.That(block.generatedLayoutAreas.Count, Is.EqualTo(1));
        Assert.That(block.generatedLayoutAreas[0].typeId, Is.EqualTo("park"));
        Assert.That(block.generatedLayoutAreas[0].vertices.Count, Is.GreaterThanOrEqualTo(3));
    }

    [Test]
    public void Host_BuildsGroundMeshesAndItems()
    {
        var grass = new Material(Shader.Find("Hidden/InternalErrorShader")) { name = "Grass" };
        var gravel = new Material(Shader.Find("Hidden/InternalErrorShader")) { name = "Gravel" };
        disposables.Add(grass);
        disposables.Add(gravel);
        var tree = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        disposables.Add(tree);

        OpenSpaceSet set = Create<OpenSpaceSet>();
        OpenSpaceStyle style = ParkStyle();
        style.groundMaterial = grass;
        style.pathMaterial = gravel;
        style.centerpieces.Clear();
        style.borderPrefabs.Clear();
        style.scatter.RemoveAt(0);
        style.scatter[0].prefabs[0] = tree;
        set.styles.Add(style);

        var managerObject = new GameObject("Open Space Test");
        disposables.Add(managerObject);
        CityData data = Create<CityData>();
        CityManager manager = managerObject.AddComponent<CityManager>();
        manager.SetCityData(data);
        manager.SetOpenSpaceSet(set);
        var block = new CityBlock(1) { vertices = ToWorld(Rect(0f, 0f, 100f, 80f)) };
        block.generatedLayoutAreas.Add(new CityBlockLayoutArea { typeId = "park", vertices = ToWorld(Rect(0f, 0f, 100f, 80f)) });
        data.blocks.Add(block);

        OpenSpaceHost.Result result = OpenSpaceHost.Build(manager);
        Transform root = managerObject.transform.Find(OpenSpaceHost.OutputRootName);

        Assert.That(result.areas, Is.EqualTo(1));
        Assert.That(result.meshes, Is.EqualTo(2), "una mesh per area e materiale (prato, ghiaia)");
        Assert.That(result.items, Is.GreaterThan(30));
        Assert.That(root, Is.Not.Null);
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh.name.StartsWith("OpenSpace_Grass"))
                Assert.That(filter.sharedMesh.bounds.size.x, Is.EqualTo(100f).Within(0.01f));
        }
        Assert.That(OpenSpaceHost.Clear(manager), Is.True);
    }

    [Test]
    public void Host_GroundMeshCoversOnlyItsOwnArea()
    {
        // Due blocchi vicini, nella stessa cella da 100 m: prima finivano in un'unica mesh "a celle".
        var grass = new Material(Shader.Find("Hidden/InternalErrorShader")) { name = "Grass" };
        disposables.Add(grass);
        OpenSpaceSet set = Create<OpenSpaceSet>();
        OpenSpaceStyle style = ParkStyle();
        style.groundMaterial = grass;
        style.pathMaterial = null;
        style.pathMinArea = 1e6f;
        set.styles.Add(style);

        var managerObject = new GameObject("Open Space Areas Test");
        disposables.Add(managerObject);
        CityData data = Create<CityData>();
        CityManager manager = managerObject.AddComponent<CityManager>();
        manager.SetCityData(data);
        manager.SetOpenSpaceSet(set);
        for (int i = 0; i < 2; i++)
        {
            var block = new CityBlock(i + 1) { vertices = ToWorld(Rect(i * 45f, 0f, i * 45f + 40f, 30f)) };
            block.generatedLayoutAreas.Add(new CityBlockLayoutArea { typeId = "park", vertices = ToWorld(Rect(i * 45f, 0f, i * 45f + 40f, 30f)) });
            data.blocks.Add(block);
        }

        OpenSpaceHost.Result result = OpenSpaceHost.Build(manager);
        Transform root = managerObject.transform.Find(OpenSpaceHost.OutputRootName);

        Assert.That(result.meshes, Is.EqualTo(2), "una mesh per area");
        var minX = new List<float>();
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>())
        {
            Bounds bounds = filter.sharedMesh.bounds;
            Assert.That(bounds.size.x, Is.EqualTo(40f).Within(0.01f), "la mesh copre solo la sua area");
            minX.Add(bounds.min.x);
        }
        minX.Sort();
        Assert.That(minX, Is.EqualTo(new List<float> { 0f, 45f }).Within(0.01f));
        Assert.That(OpenSpaceHost.Clear(manager), Is.True);
    }

    [Test]
    public void Layouts_AreChosenPerAreaByWeight()
    {
        OpenSpaceStyle park = ParkStyle();
        park.layouts.Add(new OpenSpaceLayout { name = "Croce", pathLayout = OpenSpacePathLayout.Cross, weight = 1f });
        park.layouts.Add(new OpenSpaceLayout { name = "Prato", pathLayout = OpenSpacePathLayout.None, centerpieceChance = 0f, weight = 1f });
        park.layouts.Add(new OpenSpaceLayout { name = "Mai", weight = 0f });
        var areas = new List<OpenSpaceArea>();
        for (int i = 0; i < 40; i++)
            areas.Add(new OpenSpaceArea { typeId = "park", polygon = Rect(i * 200f, 0f, i * 200f + 100f, 80f), seed = i * 7919 });

        OpenSpacePlan plan = OpenSpacePlanner.Plan(areas, new[] { park }, 1);

        int cross = 0, lawn = 0;
        foreach (OpenSpaceAreaReport report in plan.reports)
        {
            Assert.That(report.layoutName, Is.Not.EqualTo("Mai"), "peso 0: mai scelto");
            if (report.layoutName == "Croce") cross++;
            if (report.layoutName == "Prato")
            {
                lawn++;
                Assert.That(report.pathLayout, Is.Null, "prato libero: niente vialetti");
                Assert.That(report.centerpiece, Is.False);
            }
        }
        Assert.That(cross, Is.GreaterThan(5), "varietà: entrambi i layout compaiono");
        Assert.That(lawn, Is.GreaterThan(5));
        Assert.That(cross + lawn, Is.EqualTo(40));
    }

    [Test]
    public void Module_IsPlacedWholeInsideTheParkAwayFromPaths()
    {
        OpenSpaceStyle park = ParkStyle();
        var playground = new GameObject("Giochi");
        disposables.Add(playground);
        // Ingombro scritto nel modulo: 10 × 6 m attorno al pivot.
        var module = new OpenSpaceModule { name = "Giochi", prefabs = { playground }, footprint = new Vector2(10f, 6f), minCount = 2, maxCount = 2, minArea = 0f, margin = 1f };
        park.layouts.Add(new OpenSpaceLayout { name = "Con giochi", pathLayout = OpenSpacePathLayout.Cross, modules = { module } });
        var area = new OpenSpaceArea { typeId = "park", polygon = Rect(0f, 0f, 100f, 80f), seed = 5 };

        OpenSpacePlan plan = OpenSpacePlanner.Plan(new[] { area }, new[] { park }, 1);

        List<OpenSpaceItem> modules = plan.items.FindAll(i => i.role == OpenSpaceItemRole.Module);
        Assert.That(modules.Count, Is.EqualTo(2));
        Assert.That(plan.reports[0].modules, Is.EqualTo(2));
        foreach (OpenSpaceItem item in modules)
        {
            Assert.That(item.layoutIndex, Is.EqualTo(0));
            foreach (Vector2 corner in Corners(item, new Vector2(10f, 6f)))
            {
                Assert.That(CityPolygon2D.ContainsPoint(area.polygon, corner), Is.True, "il modulo sta tutto nel parco");
                Assert.That(Mathf.Abs(corner.x - 50f), Is.GreaterThanOrEqualTo(1.5f - 1e-3f), "non sul vialetto x = 50");
                Assert.That(Mathf.Abs(corner.y - 40f), Is.GreaterThanOrEqualTo(1.5f - 1e-3f), "non sul vialetto z = 40");
            }
            foreach (OpenSpaceItem tree in plan.items.FindAll(i => i.role == OpenSpaceItemRole.Scatter))
            {
                var p = new Vector2(tree.position.x, tree.position.z);
                var c = new Vector2(item.position.x, item.position.z);
                Assert.That(Mathf.Abs(Rotate(p - c, -item.yaw).x) < 5f && Mathf.Abs(Rotate(p - c, -item.yaw).y) < 3f, Is.False,
                    "nessun oggetto sparso dentro il modulo");
            }
        }
    }

    [Test]
    public void WholePark_IsPlacedWhenItFitsAndFallsBackOtherwise()
    {
        OpenSpaceStyle park = ParkStyle();
        var handmade = new GameObject("Parco a mano");
        disposables.Add(handmade);
        park.layouts.Add(new OpenSpaceLayout { name = "A mano", wholeParks = { handmade }, weight = 1000f });
        park.layouts.Add(new OpenSpaceLayout { name = "Croce", pathLayout = OpenSpacePathLayout.Cross, weight = 0.001f });
        var area = new OpenSpaceArea { typeId = "park", polygon = Rect(0f, 0f, 100f, 80f), seed = 11 };

        // Ingombro 40 × 30 con il pivot spostato di (5, 0): il centro dell'ingombro va al centro dell'area.
        OpenSpacePlan fits = OpenSpacePlanner.Plan(new[] { area }, new[] { park }, 1, _ => new Rect(-15f, -15f, 40f, 30f));
        List<OpenSpaceItem> whole = fits.items.FindAll(i => i.role == OpenSpaceItemRole.WholePark);
        Assert.That(whole.Count, Is.EqualTo(1));
        Assert.That(fits.reports[0].wholePark, Is.EqualTo("Parco a mano"));
        Assert.That(fits.surfaces.FindAll(s => s.kind == OpenSpaceSurfaceKind.Path).Count, Is.EqualTo(0), "niente vialetti procedurali");
        Assert.That(fits.items.FindAll(i => i.role == OpenSpaceItemRole.Centerpiece).Count, Is.EqualTo(0));
        Vector2 center = new Vector2(whole[0].position.x, whole[0].position.z) + Rotate(new Vector2(5f, 0f), whole[0].yaw);
        Assert.That(Vector2.Distance(center, new Vector2(50f, 40f)), Is.LessThan(0.01f));

        OpenSpacePlan tooBig = OpenSpacePlanner.Plan(new[] { area }, new[] { park }, 1, _ => new Rect(-100f, -100f, 200f, 200f));
        Assert.That(tooBig.items.FindAll(i => i.role == OpenSpaceItemRole.WholePark).Count, Is.EqualTo(0));
        Assert.That(tooBig.reports[0].layoutName, Is.EqualTo("Croce"), "ripiego su un layout senza parchi interi");
        Assert.That(tooBig.reports[0].notes.Exists(n => n.Contains("non entra")), Is.True, "lo Studio dice perché");
    }

    [Test]
    public void RingLayout_MakesALoopWithEntrances()
    {
        OpenSpaceStyle park = ParkStyle();
        park.layouts.Add(new OpenSpaceLayout { name = "Anello", pathLayout = OpenSpacePathLayout.Ring, centerpieceChance = 0f });
        var area = new OpenSpaceArea { typeId = "park", polygon = Rect(0f, 0f, 100f, 80f), seed = 2 };

        OpenSpacePlan plan = OpenSpacePlanner.Plan(new[] { area }, new[] { park }, 1);

        Assert.That(plan.reports[0].pathLayout, Is.EqualTo("ad anello"));
        List<OpenSpaceSurface> paths = plan.surfaces.FindAll(s => s.kind == OpenSpaceSurfaceKind.Path);
        Assert.That(paths.Count, Is.GreaterThanOrEqualTo(4 + 4 + 2), "4 lati, 4 giunti, 2 ingressi");
        foreach (OpenSpaceItem tree in plan.items.FindAll(i => i.role == OpenSpaceItemRole.Scatter && i.scatterIndex == 1))
            Assert.That(CityPolygon2D.ContainsPoint(area.polygon, new Vector2(tree.position.x, tree.position.z)), Is.True);
    }

    private static Vector2 Rotate(Vector2 v, float yawDegrees)
    {
        Vector3 r = Quaternion.Euler(0f, yawDegrees, 0f) * new Vector3(v.x, 0f, v.y);
        return new Vector2(r.x, r.z);
    }

    private static List<Vector2> Corners(OpenSpaceItem item, Vector2 size)
    {
        var center = new Vector2(item.position.x, item.position.z);
        var corners = new List<Vector2>();
        for (int sx = -1; sx <= 1; sx += 2)
        for (int sz = -1; sz <= 1; sz += 2)
            corners.Add(center + Rotate(new Vector2(sx * size.x * 0.5f, sz * size.y * 0.5f), item.yaw));
        return corners;
    }

    // ── Helper ───────────────────────────────────────────────────────────────

    private T Create<T>() where T : ScriptableObject
    {
        T instance = ScriptableObject.CreateInstance<T>();
        disposables.Add(instance);
        return instance;
    }

    private static OpenSpaceStyle ParkStyle()
    {
        return new OpenSpaceStyle
        {
            typeIds = new List<string> { "park" }, pathLayout = OpenSpacePathLayout.Cross, pathWidth = 3f, pathMinArea = 1000f,
            centerpieces = { null }, plazaRadius = 6f, centerpieceMinArea = 2000f,
            borderPrefabs = { null }, borderSpacing = 2f, borderInset = 0.5f, borderGateMargin = 1f,
            scatter =
            {
                new OpenSpaceScatter { prefabs = { null }, placement = OpenSpaceScatterPlacement.AlongPaths, spacing = 10f,
                    pathOffset = 0.6f, minSpacing = 1f, edgeClearance = 2f, randomYaw = 0f },
                new OpenSpaceScatter { prefabs = { null }, density = 6f, minSpacing = 5f, edgeClearance = 3f, pathClearance = 2f }
            }
        };
    }

    private static List<Vector2> Rect(float x0, float z0, float x1, float z1)
    {
        return new List<Vector2> { new Vector2(x0, z0), new Vector2(x1, z0), new Vector2(x1, z1), new Vector2(x0, z1) };
    }

    private static List<Vector3> ToWorld(List<Vector2> polygon) => CityPolygon2D.ToWorld(polygon, 0f);
}
}
