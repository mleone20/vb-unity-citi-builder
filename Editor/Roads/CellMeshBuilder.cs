using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace BSCCityBuilder.Editor.Roads
{
/// <summary>
/// Divide la geometria generata (marciapiedi, cordoli, suolo...) in celle quadrate della città: un oggetto
/// per cella invece di una mesh unica grande quanto la città. Una mesh unica ha un ingombro che contiene
/// sempre la camera, quindi non viene mai esclusa da frustum e occlusion culling e si disegna tutta;
/// a celle si disegnano solo quelle visibili.
/// </summary>
public sealed class CellMeshBuilder
{
    /// <summary>Lato della cella in metri: circa un isolato, compromesso tra culling e draw call.</summary>
    public const float DefaultCellSize = 100f;

    private sealed class Cell
    {
        public readonly List<Vector3> vertices = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<int> triangles = new List<int>();
    }

    private readonly float cellSize;
    private readonly Dictionary<Vector2Int, Cell> cells = new Dictionary<Vector2Int, Cell>();

    public CellMeshBuilder(float cellSize = DefaultCellSize)
    {
        this.cellSize = Mathf.Max(1f, cellSize);
    }

    public bool IsEmpty => cells.Count == 0;

    /// <summary>
    /// Aggiunge triangoli. Quelli dentro una cella ci vanno interi (vertici condivisi); quelli a cavallo
    /// di più celle vengono tagliati sui bordi delle celle, così un marciapiede rettilineo di 600 m non
    /// resta un pezzo unico.
    /// </summary>
    public void Add(IList<Vector3> vertices, IList<Vector2> uvs, IList<int> triangles)
    {
        if (vertices == null || triangles == null) return;
        var remap = new Dictionary<(Vector2Int, int), int>();
        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            int ia = triangles[t], ib = triangles[t + 1], ic = triangles[t + 2];
            Vector3 a = vertices[ia], b = vertices[ib], c = vertices[ic];
            Vector2Int min = CellOf(Vector3.Min(Vector3.Min(a, b), c));
            Vector2Int max = CellOf(Vector3.Max(Vector3.Max(a, b), c));
            if (min == max)
            {
                if (!cells.TryGetValue(min, out Cell cell)) cells[min] = cell = new Cell();
                foreach (int source in new[] { ia, ib, ic })
                {
                    if (!remap.TryGetValue((min, source), out int index))
                    {
                        index = cell.vertices.Count;
                        cell.vertices.Add(vertices[source]);
                        cell.uvs.Add(Uv(uvs, source));
                        remap[(min, source)] = index;
                    }
                    cell.triangles.Add(index);
                }
                continue;
            }

            var polygon = new List<(Vector3 p, Vector2 uv)> { (a, Uv(uvs, ia)), (b, Uv(uvs, ib)), (c, Uv(uvs, ic)) };
            for (int x = min.x; x <= max.x; x++)
            {
                for (int z = min.y; z <= max.y; z++)
                {
                    List<(Vector3 p, Vector2 uv)> piece = polygon;
                    piece = Clip(piece, 0, x * cellSize, true);
                    piece = Clip(piece, 0, (x + 1) * cellSize, false);
                    piece = Clip(piece, 2, z * cellSize, true);
                    piece = Clip(piece, 2, (z + 1) * cellSize, false);
                    // Un triangolo che tocca soltanto il bordo lascia nella cella vicina un pezzo di area nulla.
                    // Area vera (3D), non in pianta: le pareti verticali (cordoli) in pianta hanno area nulla
                    // e verrebbero scartate a ogni bordo di cella.
                    if (piece.Count < 3 || Area(piece) < MinPieceArea) continue;
                    var key = new Vector2Int(x, z);
                    if (!cells.TryGetValue(key, out Cell cell)) cells[key] = cell = new Cell();
                    int first = cell.vertices.Count;
                    foreach ((Vector3 p, Vector2 uv) in piece)
                    {
                        cell.vertices.Add(p);
                        cell.uvs.Add(uv);
                    }
                    for (int k = 1; k + 1 < piece.Count; k++)
                    {
                        cell.triangles.Add(first);
                        cell.triangles.Add(first + k);
                        cell.triangles.Add(first + k + 1);
                    }
                }
            }
        }
    }

    /// <summary>Area minima (m²) di un pezzo tagliato per entrare in una cella.</summary>
    private const float MinPieceArea = 1e-4f;

    /// <summary>Area del poligono piano (anche verticale): metà del modulo della somma dei prodotti vettoriali.</summary>
    private static float Area(List<(Vector3 p, Vector2 uv)> polygon)
    {
        Vector3 twice = Vector3.zero;
        Vector3 origin = polygon[0].p;
        for (int i = 1; i + 1 < polygon.Count; i++)
            twice += Vector3.Cross(polygon[i].p - origin, polygon[i + 1].p - origin);
        return twice.magnitude * 0.5f;
    }

    private Vector2Int CellOf(Vector3 p) =>
        new Vector2Int(Mathf.FloorToInt(p.x / cellSize), Mathf.FloorToInt(p.z / cellSize));

    private static Vector2 Uv(IList<Vector2> uvs, int index) =>
        uvs != null && index < uvs.Count ? uvs[index] : Vector2.zero;

    /// <summary>Sutherland-Hodgman su un piano verticale (asse X o Z); mantiene l'ordine dei vertici.</summary>
    private static List<(Vector3 p, Vector2 uv)> Clip(List<(Vector3 p, Vector2 uv)> polygon, int axis, float limit,
        bool keepAbove)
    {
        var output = new List<(Vector3 p, Vector2 uv)>(polygon.Count + 2);
        if (polygon.Count == 0) return output;
        for (int i = 0; i < polygon.Count; i++)
        {
            (Vector3 p, Vector2 uv) current = polygon[i];
            (Vector3 p, Vector2 uv) next = polygon[(i + 1) % polygon.Count];
            float dc = (current.p[axis] - limit) * (keepAbove ? 1f : -1f);
            float dn = (next.p[axis] - limit) * (keepAbove ? 1f : -1f);
            if (dc >= 0f) output.Add(current);
            if ((dc >= 0f) != (dn >= 0f))
            {
                float t = dc / (dc - dn);
                output.Add((Vector3.Lerp(current.p, next.p, t), Vector2.Lerp(current.uv, next.uv, t)));
            }
        }
        return output;
    }

    /// <summary>Crea un oggetto per cella sotto <paramref name="parent"/>; restituisce quanti.</summary>
    /// <param name="collider">Aggiunge un MeshCollider: per le superfici su cui si cammina (suolo, marciapiedi).</param>
    public int Emit(string baseName, Material material, Transform parent, bool upNormals, string undoName, bool collider = false)
    {
        var keys = new List<Vector2Int>(cells.Keys);
        keys.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
        int created = 0;
        foreach (Vector2Int key in keys)
        {
            Cell cell = cells[key];
            if (cell.triangles.Count == 0) continue;
            string name = baseName + "_" + key.x + "_" + key.y;
            var mesh = new Mesh
            {
                name = name,
                indexFormat = cell.vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            mesh.SetVertices(cell.vertices);
            mesh.SetUVs(0, cell.uvs);
            mesh.SetTriangles(cell.triangles, 0);
            if (upNormals)
            {
                var normals = new Vector3[cell.vertices.Count];
                for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
                mesh.normals = normals;
            }
            else
            {
                mesh.RecalculateNormals();
            }
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();

            var go = new GameObject(name);
            go.transform.SetParent(parent, true);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            if (collider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            // Superfici sottili: possono essere nascoste dagli edifici, non nascondono nulla.
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.OccludeeStatic);
            CityGeneratedUndo.RegisterCreated(go, undoName);
            created++;
        }
        return created;
    }
}
}
