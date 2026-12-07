using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using BSCCityBuilder.Editor.Roads;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Suddivisione a celle di marciapiedi e suolo (culling).</summary>
public sealed class CellMeshBuilderTests
{
    [Test]
    public void LongStrip_IsCutAtCellBordersWithoutLosingArea()
    {
        // Striscia di marciapiede 250 x 4 m: con celle di 100 m deve finire in 3 oggetti.
        var vertices = new List<Vector3> { new Vector3(0, 0, 0), new Vector3(0, 0, 4), new Vector3(250, 0, 4), new Vector3(250, 0, 0) };
        var uvs = new List<Vector2> { Vector2.zero, new Vector2(0, 1), new Vector2(62.5f, 1), new Vector2(62.5f, 0) };
        var triangles = new List<int> { 0, 1, 2, 0, 2, 3 };
        var builder = new CellMeshBuilder(100f);
        builder.Add(vertices, uvs, triangles);

        var root = new GameObject("test");
        try
        {
            int created = builder.Emit("Sidewalk", null, root.transform, true, "test");
            Assert.AreEqual(3, created);
            float area = 0f;
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>())
            {
                Mesh mesh = filter.sharedMesh;
                Assert.LessOrEqual(mesh.bounds.size.x, 100.001f, "nessun pezzo oltre la cella");
                Vector3[] v = mesh.vertices;
                int[] t = mesh.triangles;
                for (int i = 0; i < t.Length; i += 3)
                {
                    Vector3 cross = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                    area += cross.magnitude * 0.5f;
                    Assert.Greater(cross.y, 0f, "orientamento dei triangoli conservato");
                }
            }
            Assert.AreEqual(1000f, area, 0.01f);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void WalkableSurface_GetsAColliderOnItsOwnMesh()
    {
        var vertices = new List<Vector3> { new Vector3(0, 0, 0), new Vector3(0, 0, 10), new Vector3(10, 0, 10), new Vector3(10, 0, 0) };
        var uvs = new List<Vector2> { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
        var triangles = new List<int> { 0, 1, 2, 0, 2, 3 };

        var root = new GameObject("test");
        try
        {
            var walkable = new CellMeshBuilder();
            walkable.Add(vertices, uvs, triangles);
            walkable.Emit("Suolo", null, root.transform, true, "test", true);
            MeshCollider collider = root.GetComponentInChildren<MeshCollider>();
            Assert.IsNotNull(collider, "si può camminare sul suolo");
            Assert.AreSame(collider.GetComponent<MeshFilter>().sharedMesh, collider.sharedMesh);

            var markings = new CellMeshBuilder();
            markings.Add(vertices, uvs, triangles);
            var markingRoot = new GameObject("strisce");
            markingRoot.transform.SetParent(root.transform);
            markings.Emit("Strisce", null, markingRoot.transform, true, "test");
            Assert.IsNull(markingRoot.GetComponentInChildren<MeshCollider>(), "senza richiesta, nessun collider");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    /// Una parete verticale (cordolo) che attraversa il bordo di una cella ha area nulla in pianta:
    /// deve finire comunque nelle due celle, non sparire.
    /// </summary>
    [Test]
    public void VerticalWallAcrossCellBorder_IsKeptInBothCells()
    {
        var vertices = new List<Vector3>
        {
            new Vector3(-108f, 0f, -150f), new Vector3(-108f, 0f, -50f),
            new Vector3(-108f, 0.15f, -50f), new Vector3(-108f, 0.15f, -150f)
        };
        var builder = new CellMeshBuilder(100f);
        builder.Add(vertices, null, new List<int> { 0, 1, 2, 0, 2, 3 });

        var root = new GameObject("test");
        try
        {
            int created = builder.Emit("Curb", null, root.transform, false, "test");
            Assert.AreEqual(2, created, "la parete va divisa tra le due celle, non scartata");
            float area = 0f;
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>())
            {
                Mesh mesh = filter.sharedMesh;
                Vector3[] v = mesh.vertices;
                int[] t = mesh.triangles;
                for (int i = 0; i < t.Length; i += 3)
                    area += Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).magnitude * 0.5f;
            }
            Assert.AreEqual(100f * 0.15f, area, 1e-3f);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }
}
}
