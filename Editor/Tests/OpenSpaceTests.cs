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
            typeIds = { OpenSpaceStyle.BlockTypeId },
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
        Assert.That(result.meshes, Is.EqualTo(2), "una mesh per materiale e cella (prato, ghiaia: una cella sola)");
        Assert.That(result.items, Is.GreaterThan(30));
        Assert.That(root, Is.Not.Null);
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh.name.StartsWith("OpenSpace_Grass"))
                Assert.That(filter.sharedMesh.bounds.size.x, Is.EqualTo(100f).Within(0.01f));
        }
        Assert.That(OpenSpaceHost.Clear(manager), Is.True);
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
            typeIds = { "park" }, pathLayout = OpenSpacePathLayout.Cross, pathWidth = 3f, pathMinArea = 1000f,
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
