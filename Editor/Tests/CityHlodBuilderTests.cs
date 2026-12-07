using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Management;
using BSCCityBuilder.Streaming;
using BSCCityBuilder.Editor.Streaming;

namespace BSCCityBuilder.Editor.Streaming.Tests
{
/// <summary>Fase 4 dello streaming: sagome semplificate degli edifici (HLOD).</summary>
public sealed class CityHlodBuilderTests
{
    private static Bounds Box(float minX, float maxX, float minY, float maxY, float minZ, float maxZ)
    {
        var b = new Bounds();
        b.SetMinMax(new Vector3(minX, minY, minZ), new Vector3(maxX, maxY, maxZ));
        return b;
    }

    private static float Area(List<CityHlodBlock> blocks, float top)
    {
        float area = 0f;
        foreach (CityHlodBlock b in blocks) if (Mathf.Approximately(b.top, top)) area += b.Area;
        return area;
    }

    [Test]
    public void SingleBoxBecomesOneBlock()
    {
        List<CityHlodBlock> blocks = CityHlodBuilder.Massing(new[] { Box(0, 20, 0, 30, 0, 10) }, 2f, out float baseY);
        Assert.That(baseY, Is.EqualTo(0f));
        Assert.That(blocks.Count, Is.EqualTo(1));
        Assert.That(blocks[0].minX, Is.EqualTo(0f).Within(1e-4f));
        Assert.That(blocks[0].maxX, Is.EqualTo(20f).Within(1e-4f));
        Assert.That(blocks[0].maxZ, Is.EqualTo(10f).Within(1e-4f));
        Assert.That(blocks[0].top, Is.EqualTo(30f));
    }

    [Test]
    public void TowerOnPodiumKeepsBothHeights()
    {
        // Basamento 40 × 40 alto 8, torre 10 × 10 alta 60 al centro.
        var parts = new[] { Box(0, 40, 0, 8, 0, 40), Box(15, 25, 8, 60, 15, 25) };
        List<CityHlodBlock> blocks = CityHlodBuilder.Massing(parts, 1f, out _);

        Assert.That(Area(blocks, 60f), Is.EqualTo(100f).Within(1e-3f), "la torre");
        Assert.That(Area(blocks, 8f), Is.EqualTo(1500f).Within(1e-3f), "il basamento attorno");
        Assert.That(blocks.Count, Is.LessThanOrEqualTo(5), "pochi rettangoli");
    }

    [Test]
    public void LShapeLeavesTheCornerEmpty()
    {
        var parts = new[] { Box(0, 30, 0, 12, 0, 10), Box(0, 10, 0, 12, 10, 30) };
        List<CityHlodBlock> blocks = CityHlodBuilder.Massing(parts, 2f, out _);

        Assert.That(Area(blocks, 12f), Is.EqualTo(500f).Within(1e-3f));
        foreach (CityHlodBlock b in blocks)
            Assert.That(b.minX >= 10f - 1e-4f && b.minZ >= 10f - 1e-4f, Is.False, "nell'angolo vuoto non c'è niente");
    }

    [Test]
    public void SmallPartsStillCountAndHeightsAreRounded()
    {
        // Antenna di 0,5 m su un tetto a 20,2 m.
        var parts = new[] { Box(0, 10, 0, 20.2f, 0, 10), Box(4.8f, 5.3f, 20.2f, 31f, 4.8f, 5.3f) };
        List<CityHlodBlock> blocks = CityHlodBuilder.Massing(parts, 2f, out _);

        Assert.That(blocks.Exists(b => Mathf.Approximately(b.top, 31f)), Is.True, "l'antenna resta");
        Assert.That(blocks.Exists(b => Mathf.Approximately(b.top, 20f)), Is.True, "20,2 arrotondato a 20");
    }

    [Test]
    public void LargeBuildingsAreCappedToTheMaximumGrid()
    {
        List<CityHlodBlock> blocks = CityHlodBuilder.Massing(
            new[] { Box(0, 1000, 0, 5, 0, 1000), Box(0, 1, 0, 9, 0, 1) }, 0.5f, out _);
        float cell = 1000f / CityHlodBuilder.MaxGrid;
        foreach (CityHlodBlock b in blocks)
            Assert.That(b.maxX - b.minX, Is.GreaterThanOrEqualTo(cell - 1e-3f));
    }

    [Test]
    public void EmptyInputGivesNoBlocks()
    {
        Assert.That(CityHlodBuilder.Massing(null, 2f, out _), Is.Empty);
        Assert.That(CityHlodBuilder.Massing(new Bounds[0], 2f, out _), Is.Empty);
    }

    [Test]
    public void BlocksBecomeOutwardFacingBoxesWithoutBottom()
    {
        var blocks = new List<CityHlodBlock> { new CityHlodBlock(0, 10, 0, 4, 6) };
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();
        Vector2 wall = new Vector2(0.1f, 0.1f), roof = new Vector2(0.9f, 0.9f);

        CityHlodBuilder.AppendBlocks(blocks, 0f, Matrix4x4.identity, wall, roof, vertices, normals, uvs, triangles);

        Assert.That(vertices.Count, Is.EqualTo(20));
        Assert.That(triangles.Count, Is.EqualTo(30));
        Vector3 center = new Vector3(5f, 3f, 2f);
        for (int t = 0; t < triangles.Count; t += 3)
        {
            Vector3 a = vertices[triangles[t]], b = vertices[triangles[t + 1]], c = vertices[triangles[t + 2]];
            Vector3 faceNormal = Vector3.Cross(b - a, c - a);
            Assert.That(Vector3.Dot(faceNormal, (a + b + c) / 3f - center), Is.GreaterThan(0f), "triangolo rivolto in fuori");
        }
        Assert.That(normals.FindAll(n => n == Vector3.up).Count, Is.EqualTo(4), "solo il tetto guarda in alto");
        Assert.That(normals.Exists(n => n == Vector3.down), Is.False, "niente fondo");
        for (int i = 0; i < vertices.Count; i++)
            Assert.That(uvs[i], Is.EqualTo(normals[i] == Vector3.up ? roof : wall));
    }
}

/// <summary>Sagome di una piccola città: create per cella, sfoltite, nascoste quando la cella è caricata, tolte.</summary>
public sealed class CityHlodBuildTests
{
    private const string Folder = "Assets/__BSCHlodTest";
    private readonly List<GameObject> created = new List<GameObject>();
    private CityManager manager;
    private GameObject buildings;

    [SetUp]
    public void SetUp()
    {
        AssetDatabase.DeleteAsset(Folder);
        AssetDatabase.CreateFolder("Assets", "__BSCHlodTest");
        var city = new GameObject("Città HLOD di prova");
        created.Add(city);
        manager = city.AddComponent<CityManager>();
        buildings = new GameObject("CitySpawnedBuildings");
        created.Add(buildings);
        var block = new GameObject("Block_0");
        block.transform.SetParent(buildings.transform, false);
        Building(block.transform, new Vector3(50f, 10f, 50f), 30f);    // cella 0,0
        Building(block.transform, new Vector3(450f, 15f, 50f), 45f);   // cella 2,0
    }

    [TearDown]
    public void TearDown()
    {
        foreach (GameObject go in created) if (go != null) Object.DestroyImmediate(go);
        created.Clear();
        AssetDatabase.DeleteAsset(Folder);
    }

    private static void Building(Transform parent, Vector3 center, float yaw)
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = "Building";
        cube.transform.SetParent(parent, false);
        cube.transform.SetPositionAndRotation(center, Quaternion.Euler(0f, yaw, 0f));
        cube.transform.localScale = new Vector3(20f, center.y * 2f, 12f);
    }

    private CityStreamingPartition Partition() =>
        CityStreamingPartitioner.Partition(new List<Transform> { buildings.transform }, 200f, CityStreamingPartitioner.DefaultRules(), false);

    [Test]
    public void BuildsOneProxyPerBuildingCellAndRemovesThem()
    {
        int count = CityHlodBuilder.Build(manager, Partition(), Folder, 2f);

        Assert.That(count, Is.EqualTo(2));
        CityHlod hlod = CityHlodBuilder.Find(manager);
        Assert.That(hlod, Is.Not.Null);
        Assert.That(hlod.transform.parent, Is.SameAs(manager.transform));
        var paths = hlod.proxies.ConvertAll(p => p.scenePath);
        Assert.That(paths, Is.EquivalentTo(new[] { Folder + "/Città HLOD di prova_Buildings_0_0.unity", Folder + "/Città HLOD di prova_Buildings_2_0.unity" }));
        foreach (CityHlod.Proxy proxy in hlod.proxies)
        {
            Mesh mesh = proxy.renderer.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(mesh, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath(mesh), Is.EqualTo(Folder + "/" + CityHlodBuilder.AssetFileName));
            Assert.That(proxy.renderer.sharedMaterial, Is.Not.Null);
            Assert.That(proxy.renderer.forceRenderingOff, Is.False, "cella non caricata: sagoma visibile");
        }

        // La sagoma copre l'edificio ruotato (alto il doppio del centro).
        Bounds b0 = hlod.proxies.Find(p => p.coord == new Vector2Int(0, 0)).renderer.bounds;
        Assert.That(b0.max.y, Is.EqualTo(20f).Within(0.5f));
        Assert.That(b0.min.y, Is.EqualTo(0f).Within(0.5f));
        Assert.That(b0.Contains(new Vector3(50f, 10f, 50f)), Is.True);

        Assert.That(CityHlodBuilder.Remove(manager, Folder), Is.True);
        Assert.That(CityHlodBuilder.Find(manager), Is.Null);
        Assert.That(AssetDatabase.LoadMainAssetAtPath(Folder + "/" + CityHlodBuilder.AssetFileName), Is.Null);
    }

    [Test]
    public void PruneDropsProxiesOfCellsMissingFromTheIndex()
    {
        CityHlodBuilder.Build(manager, Partition(), Folder, 2f);
        CityStreamingIndex index = ScriptableObject.CreateInstance<CityStreamingIndex>();
        try
        {
            index.cells.Add(new CityStreamingCell
            {
                layer = CityStreamingLayer.Buildings, coord = Vector2Int.zero, scenePath = Folder + "/Città HLOD di prova_Buildings_0_0.unity"
            });
            Assert.That(CityHlodBuilder.Prune(manager, index), Is.EqualTo(1));
            CityHlod hlod = CityHlodBuilder.Find(manager);
            Assert.That(hlod.proxies.Count, Is.EqualTo(1));
            Assert.That(hlod.transform.childCount, Is.EqualTo(1));
        }
        finally
        {
            Object.DestroyImmediate(index);
        }
    }

    [Test]
    public void ProxyHidesWhileItsCellIsLoaded()
    {
        CityHlodBuilder.Build(manager, Partition(), Folder, 2f);
        CityHlod hlod = CityHlodBuilder.Find(manager);
        string path = Folder + "/Città HLOD di prova_Buildings_2_0.unity";

        hlod.SetReplaced(path, true);
        Assert.That(hlod.IsReplaced(path), Is.True);
        Assert.That(hlod.IsReplaced(Folder + "/Città HLOD di prova_Buildings_0_0.unity"), Is.False);
        hlod.SetReplaced(path, false);
        Assert.That(hlod.IsReplaced(path), Is.False);

        hlod.SetReplaced(path, true);
        hlod.RefreshFromScenes(); // la scena non è aperta davvero: torna visibile
        Assert.That(hlod.IsReplaced(path), Is.False);
    }
}

/// <summary>Strade e suolo da lontano: area della foto, UV e unione delle mesh.</summary>
public sealed class CityHlodGroundBuilderTests
{
    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created) if (o != null) Object.DestroyImmediate(o);
        created.Clear();
    }

    [Test]
    public void CaptureAreaIsSquareAroundTheContentWithPowerOfTwoSize()
    {
        var bounds = new Bounds(new Vector3(100f, 5f, 300f), new Vector3(200f, 10f, 120f));
        Rect area = CityHlodGroundBuilder.CaptureArea(bounds, 0.5f, out int size);

        Assert.That(area.width, Is.EqualTo(area.height));
        Assert.That(area.width, Is.EqualTo(201f).Within(1e-3f), "lato più lungo e un pixel di margine per parte");
        Assert.That(area.center.x, Is.EqualTo(100f).Within(1e-3f));
        Assert.That(area.center.y, Is.EqualTo(300f).Within(1e-3f));
        Assert.That(Mathf.IsPowerOfTwo(size), Is.True);
        Assert.That(size, Is.EqualTo(512));

        CityHlodGroundBuilder.CaptureArea(new Bounds(Vector3.zero, Vector3.one * 5000f), 0.5f, out size);
        Assert.That(size, Is.EqualTo(CityHlodGroundBuilder.MaxTextureSize));
        CityHlodGroundBuilder.CaptureArea(new Bounds(Vector3.zero, Vector3.one), 0.5f, out size);
        Assert.That(size, Is.EqualTo(CityHlodGroundBuilder.MinTextureSize));
    }

    [Test]
    public void GroundUVMapsTheAreaCornersToTheTextureCorners()
    {
        var area = new Rect(-50f, 20f, 100f, 100f);
        Assert.That(CityHlodGroundBuilder.GroundUV(new Vector3(-50f, 7f, 20f), area), Is.EqualTo(Vector2.zero));
        Assert.That(CityHlodGroundBuilder.GroundUV(new Vector3(50f, -3f, 120f), area), Is.EqualTo(Vector2.one));
        Assert.That(CityHlodGroundBuilder.GroundUV(new Vector3(0f, 0f, 70f), area), Is.EqualTo(new Vector2(0.5f, 0.5f)));
    }

    private MeshRenderer Plane(Vector3 position, Vector3 scale)
    {
        GameObject plane = GameObject.CreatePrimitive(PrimitiveType.Quad);
        created.Add(plane);
        plane.transform.SetPositionAndRotation(position, Quaternion.Euler(90f, 0f, 0f)); // a terra, rivolto in alto
        plane.transform.localScale = scale;
        return plane.GetComponent<MeshRenderer>();
    }

    [Test]
    public void CombineMergesMeshesInPlaceWithGroundUVsAndKeepsFacesUp()
    {
        MeshRenderer a = Plane(new Vector3(10f, 2f, 10f), new Vector3(10f, 10f, 1f));
        MeshRenderer b = Plane(new Vector3(30f, 3f, 10f), new Vector3(-10f, 10f, 1f)); // specchiato
        var area = new Rect(0f, 0f, 40f, 40f);
        Matrix4x4 toMesh = Matrix4x4.Translate(new Vector3(-20f, 0f, -20f));

        Mesh mesh = CityHlodGroundBuilder.Combine(new[] { a, b }, toMesh, area, out int skipped);
        created.Add(mesh);

        Assert.That(skipped, Is.EqualTo(0));
        Assert.That(mesh.subMeshCount, Is.EqualTo(1));
        Assert.That(mesh.vertexCount, Is.EqualTo(8));
        Assert.That(mesh.triangles.Length, Is.EqualTo(12));
        Assert.That(mesh.bounds.min.x, Is.EqualTo(-15f).Within(1e-3f));
        Assert.That(mesh.bounds.max.x, Is.EqualTo(15f).Within(1e-3f));
        Assert.That(mesh.bounds.max.y, Is.EqualTo(3f).Within(1e-3f));

        Vector3[] v = mesh.vertices;
        Vector2[] uv = mesh.uv;
        int[] t = mesh.triangles;
        for (int i = 0; i < v.Length; i++)
            Assert.That(Vector2.Distance(uv[i], new Vector2((v[i].x + 20f) / 40f, (v[i].z + 20f) / 40f)), Is.LessThan(1e-4f));
        for (int i = 0; i < t.Length; i += 3)
            Assert.That(Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).y, Is.GreaterThan(0f), "rivolto in alto");
        foreach (Vector3 n in mesh.normals) Assert.That(n.y, Is.GreaterThan(0.99f));
    }

    [Test]
    public void CombineWithNothingGivesNull()
    {
        Assert.That(CityHlodGroundBuilder.Combine(new MeshRenderer[0], Matrix4x4.identity, new Rect(0, 0, 1, 1), out _), Is.Null);
    }
}
}
