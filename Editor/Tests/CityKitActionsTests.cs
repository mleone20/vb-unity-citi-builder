using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using BSCCityBuilder.Editor.Kit;

namespace BSCCityBuilder.Editor.Kit.Tests
{
/// <summary>Misure e raggruppamenti della finestra New Kit.</summary>
public sealed class CityKitActionsTests
{
    private static void AddQuad(List<Vector3> vertices, List<int> triangles, float x0, float x1, float z0, float z1, float y)
    {
        int start = vertices.Count;
        vertices.Add(new Vector3(x0, y, z0));
        vertices.Add(new Vector3(x0, y, z1));
        vertices.Add(new Vector3(x1, y, z1));
        vertices.Add(new Vector3(x1, y, z0));
        triangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
    }

    private static Mesh RoadTile()
    {
        // Come Street_SideStreet di New Gen Urban: carreggiata 11.66 m a terra, marciapiedi 4.77 m alti 9 cm.
        var vertices = new List<Vector3>();
        var road = new List<int>();
        var sidewalk = new List<int>();
        AddQuad(vertices, road, -21.2f, 21.2f, -5.83f, 5.83f, 0f);
        AddQuad(vertices, sidewalk, -21.2f, 21.2f, 5.83f, 10.6f, 0.09f);
        AddQuad(vertices, sidewalk, -21.2f, 21.2f, -10.6f, -5.83f, 0.09f);
        var mesh = new Mesh { subMeshCount = 2 };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(road, 0);
        mesh.SetTriangles(sidewalk, 1);
        mesh.RecalculateBounds();
        return mesh;
    }

    [Test]
    public void RoadTile_MeasuresCarriagewaySidewalkAndCurb()
    {
        Mesh mesh = RoadTile();
        try
        {
            RoadTileMeasure m = CityKitActions.MeasureRoadTile(mesh, Vector3.one);
            Assert.IsTrue(m.valid);
            Assert.AreEqual(0, m.roadSubmesh);
            Assert.AreEqual(1, m.sidewalkSubmesh);
            Assert.AreEqual(11.66f, m.roadWidth, 0.01f);
            Assert.AreEqual(4.77f, m.sidewalkWidth, 0.01f);
            Assert.AreEqual(0.09f, m.curbHeight, 0.005f);
            Assert.AreEqual(42.4f, m.length, 0.01f);
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    [Test]
    public void ScaledTile_IsMeasuredInWorldMeters()
    {
        Mesh mesh = RoadTile();
        try
        {
            // Tessera scalata a metà: le misure sono in metri del mondo.
            RoadTileMeasure m = CityKitActions.MeasureRoadTile(mesh, new Vector3(0.5f, 1f, 0.5f));
            Assert.AreEqual(5.83f, m.roadWidth, 0.01f);
            Assert.AreEqual(2.385f, m.sidewalkWidth, 0.01f);
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    [Test]
    public void SingleMaterialTile_HasNoSidewalks()
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        AddQuad(vertices, triangles, 0f, 40f, 0f, 8f, 0f);
        var mesh = new Mesh();
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        try
        {
            RoadTileMeasure m = CityKitActions.MeasureRoadTile(mesh, Vector3.one);
            Assert.IsTrue(m.valid);
            Assert.AreEqual(8f, m.roadWidth, 0.01f);
            Assert.AreEqual(-1, m.sidewalkSubmesh);
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    [Test]
    public void TileSize_IsWidthOverUvSpan()
    {
        var mesh = new Mesh();
        mesh.SetVertices(new List<Vector3> { new Vector3(0, 0, 0), new Vector3(0, 0, 10), new Vector3(10, 0, 10), new Vector3(10, 0, 0) });
        mesh.SetUVs(0, new List<Vector2> { Vector2.zero, new Vector2(0, 2.5f), new Vector2(2.5f, 2.5f), new Vector2(2.5f, 0) });
        mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
        try
        {
            Assert.AreEqual(4f, CityKitActions.MeasureTileSize(mesh, Vector3.one), 0.001f);
            Assert.AreEqual(8f, CityKitActions.MeasureTileSize(mesh, new Vector3(2f, 1f, 2f)), 0.001f);
            Assert.AreEqual(4f, CityKitActions.MeasureTileSize(null, Vector3.one), 0.001f, "senza mesh, il valore di riserva");
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    private static Bounds Box(float x0, float x1, float y0, float y1, float z0, float z1)
    {
        var b = new Bounds();
        b.SetMinMax(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1));
        return b;
    }

    [Test]
    public void Grouping_JoinsStackedPartsButSeparatesAdjacentBuildingsOfDifferentHeight()
    {
        var parts = new List<Bounds>
        {
            Box(0, 10, 0, 10, 0, 10),   // 0: piano terra del palazzo A
            Box(0, 10, 10, 20, 0, 10),  // 1: piani alti di A
            Box(0, 10, 20, 21, 0, 10),  // 2: tetto di A
            Box(10, 20, 0, 12, 0, 10),  // 3: palazzo B, attaccato ad A ma più basso
            Box(20, 30, 0, 12, 0, 10),  // 4: secondo pezzo di B (stessa altezza, si toccano)
            Box(50, 60, 0, 21, 0, 10),  // 5: lontano
        };
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, CityKitActions.GroupBuildingParts(parts, 1));
        CollectionAssert.AreEqual(new[] { 3, 4 }, CityKitActions.GroupBuildingParts(parts, 3));
        CollectionAssert.AreEqual(new[] { 5 }, CityKitActions.GroupBuildingParts(parts, 5));
        Assert.IsEmpty(CityKitActions.GroupBuildingParts(parts, 9), "seme fuori dall'elenco");
    }

    [Test]
    public void Front_PointsToTheNearestEdgeOfThePlot()
    {
        Bounds plot = Box(0, 100, 0, 1, 0, 100);
        Assert.AreEqual(Vector3.back, CityKitActions.GuessFront(Box(40, 60, 0, 30, 2, 20), plot));
        Assert.AreEqual(Vector3.forward, CityKitActions.GuessFront(Box(40, 60, 0, 30, 80, 99), plot));
        Assert.AreEqual(Vector3.left, CityKitActions.GuessFront(Box(1, 20, 0, 30, 40, 60), plot));
        Assert.AreEqual(Vector3.right, CityKitActions.GuessFront(Box(85, 99, 0, 30, 40, 60), plot));
    }
}
}
