using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Generation
{
/// <summary>Materiale di una parte dell'edificio procedurale (= submesh).</summary>
public enum ProceduralSlot
{
    Wall = 0,
    Glass = 1,
    Trim = 2,
    Roof = 3,
    Door = 4
}

/// <summary>Descrizione di un edificio procedurale: impronta, piani, finestre e forma.</summary>
[System.Serializable]
public struct ProceduralBuildingSpec
{
    /// <summary>Larghezza lungo X (il fronte su strada) e profondità lungo Z (m).</summary>
    public float width;
    public float depth;
    public int floors;
    public float groundFloorHeight;
    public float floorHeight;
    public float bayWidth;
    public float windowWidth;
    public float windowHeight;
    public float sillHeight;
    public float windowDepth;
    public ProceduralGroundFloor groundFloor;
    /// <summary>Flat, Gable o Hip (GableOrHip va risolto prima).</summary>
    public ProceduralRoof roof;
    public int setbackAboveFloors;
    public float setbackInset;
    public bool annex;
    public int seed;

    public float FloorBase(int floor) => floor <= 0 ? 0f : groundFloorHeight + (floor - 1) * floorHeight;
    public float FloorHeightAt(int floor) => floor <= 0 ? groundFloorHeight : floorHeight;
    /// <summary>Quota del tetto (gronda per i tetti a falde, solaio per quelli piani).</summary>
    public float WallHeight => FloorBase(Mathf.Max(1, floors) - 1) + FloorHeightAt(Mathf.Max(1, floors) - 1);
}

/// <summary>Geometria di un edificio procedurale, nel sistema locale (centro dell'impronta a terra, fronte su −Z).</summary>
public sealed class ProceduralBuildingMeshData
{
    public const int SlotCount = 5;
    public readonly List<Vector3> vertices = new List<Vector3>();
    public readonly List<Vector3> normals = new List<Vector3>();
    public readonly List<Vector2> uvs = new List<Vector2>();
    public readonly List<int>[] triangles = new List<int>[SlotCount];
    /// <summary>Quota più alta raggiunta (colmo, parapetti, volumi tecnici).</summary>
    public float height;

    public ProceduralBuildingMeshData()
    {
        for (int i = 0; i < SlotCount; i++) triangles[i] = new List<int>();
    }

    public int TriangleCount(ProceduralSlot slot) => triangles[(int)slot].Count / 3;

    public Bounds GetBounds()
    {
        if (vertices.Count == 0) return new Bounds();
        var bounds = new Bounds(vertices[0], Vector3.zero);
        for (int i = 1; i < vertices.Count; i++) bounds.Encapsulate(vertices[i]);
        return bounds;
    }
}

/// <summary>
/// Costruisce la mesh di un edificio senza prefab: volumi sovrapposti (gradoni), facciate con
/// finestre incassate, davanzali, vetrine o portone al piano terra, marcapiano e cornicione,
/// tetto piano con parapetto e volumi tecnici, oppure a falde / a padiglione con gronde.
/// Sistema locale: origine al centro dell'impronta a terra, fronte su strada verso −Z, larghezza
/// lungo X. Deterministico per <see cref="ProceduralBuildingSpec.seed"/>. Non dipende dall'Editor.
/// </summary>
public static class ProceduralBuildingMesher
{
    private const float Overhang = 0.45f;
    private const float RoofPitchDegrees = 32f;
    private const float ParapetHeight = 1f;
    private const float ParapetThickness = 0.25f;

    private struct Rect
    {
        public float x0, x1, z0, z1;
        public float Width => x1 - x0;
        public float Depth => z1 - z0;
    }

    public static ProceduralBuildingMeshData Build(ProceduralBuildingSpec spec)
    {
        var data = new ProceduralBuildingMeshData();
        spec.floors = Mathf.Max(1, spec.floors);
        spec.groundFloorHeight = Mathf.Max(2f, spec.groundFloorHeight);
        spec.floorHeight = Mathf.Max(2f, spec.floorHeight);
        spec.bayWidth = Mathf.Max(1.5f, spec.bayWidth);
        if (spec.width < 1f || spec.depth < 1f) return data;

        var builder = new Builder { data = data, spec = spec };
        var full = new Rect { x0 = -spec.width * 0.5f, x1 = spec.width * 0.5f, z0 = -spec.depth * 0.5f, z1 = spec.depth * 0.5f };

        if (spec.roof == ProceduralRoof.Flat) builder.Tower(full);
        else builder.House(full);
        return data;
    }

    /// <summary>Mesh Unity con un submesh per ogni parte che ha triangoli; <paramref name="slots"/> dice a quale parte corrisponde ognuno.</summary>
    public static Mesh ToMesh(ProceduralBuildingMeshData data, string name, out List<ProceduralSlot> slots)
    {
        slots = new List<ProceduralSlot>();
        var mesh = new Mesh
        {
            name = name,
            indexFormat = data.vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        mesh.SetVertices(data.vertices);
        mesh.SetNormals(data.normals);
        mesh.SetUVs(0, data.uvs);
        var used = new List<List<int>>();
        for (int i = 0; i < ProceduralBuildingMeshData.SlotCount; i++)
        {
            if (data.triangles[i].Count == 0) continue;
            used.Add(data.triangles[i]);
            slots.Add((ProceduralSlot)i);
        }
        mesh.subMeshCount = used.Count;
        for (int i = 0; i < used.Count; i++) mesh.SetTriangles(used[i], i, false);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return mesh;
    }

    private sealed class Builder
    {
        public ProceduralBuildingMeshData data;
        public ProceduralBuildingSpec spec;

        // ── Torri e palazzi a tetto piano ───────────────────────────────────────

        public void Tower(Rect full)
        {
            int floors = spec.floors;
            int split = floors;
            Rect upper = full;
            if (spec.setbackAboveFloors > 0 && floors > spec.setbackAboveFloors + 1 && spec.setbackInset > 0f)
            {
                float inset = Mathf.Min(spec.setbackInset, Mathf.Min(full.Width, full.Depth) * 0.25f);
                upper = new Rect { x0 = full.x0 + inset, x1 = full.x1 - inset, z0 = full.z0 + inset, z1 = full.z1 - inset };
                if (upper.Width >= 6f && upper.Depth >= 6f) split = spec.setbackAboveFloors;
                else upper = full;
            }

            Volume(full, 0, split, true);
            float lowerTop = spec.FloorBase(split - 1) + spec.FloorHeightAt(split - 1);
            FlatRoof(full, lowerTop, split == floors);
            if (split < floors)
            {
                Volume(upper, split, floors, false);
                FlatRoof(upper, spec.WallHeight, true);
            }
        }

        private void FlatRoof(Rect r, float top, bool isTop)
        {
            // Cornicione sporgente, parapetto e copertura.
            Ring(r, top - 0.35f, top + 0.05f, 0.22f, ProceduralSlot.Trim);
            Parapet(r, top + 0.05f);
            Quad(new Vector3(r.x0, top, r.z0), new Vector3(r.x0, top, r.z1), new Vector3(r.x1, top, r.z1), new Vector3(r.x1, top, r.z0),
                Vector3.up, ProceduralSlot.Roof);
            if (isTop) RoofEquipment(r, top);
        }

        private void Parapet(Rect r, float y)
        {
            float t = Mathf.Min(ParapetThickness, Mathf.Min(r.Width, r.Depth) * 0.2f);
            var inner = new Rect { x0 = r.x0 + t, x1 = r.x1 - t, z0 = r.z0 + t, z1 = r.z1 - t };
            float top = y + ParapetHeight;
            Shell(r, y, top, false, ProceduralSlot.Wall);
            Shell(inner, y - 0.05f, top, true, ProceduralSlot.Wall);
            // Copertina: quattro strisce tra il bordo esterno e quello interno.
            Quad(new Vector3(r.x0, top, r.z0), new Vector3(inner.x0, top, inner.z0), new Vector3(inner.x1, top, inner.z0), new Vector3(r.x1, top, r.z0), Vector3.up, ProceduralSlot.Trim);
            Quad(new Vector3(r.x1, top, r.z1), new Vector3(inner.x1, top, inner.z1), new Vector3(inner.x0, top, inner.z1), new Vector3(r.x0, top, r.z1), Vector3.up, ProceduralSlot.Trim);
            Quad(new Vector3(r.x0, top, r.z1), new Vector3(inner.x0, top, inner.z1), new Vector3(inner.x0, top, inner.z0), new Vector3(r.x0, top, r.z0), Vector3.up, ProceduralSlot.Trim);
            Quad(new Vector3(r.x1, top, r.z0), new Vector3(inner.x1, top, inner.z0), new Vector3(inner.x1, top, inner.z1), new Vector3(r.x1, top, r.z1), Vector3.up, ProceduralSlot.Trim);
            Track(top);
        }

        private void RoofEquipment(Rect r, float top)
        {
            const float margin = 1.5f;
            float freeX = r.Width - 2f * margin, freeZ = r.Depth - 2f * margin;
            if (freeX < 4f || freeZ < 4f) return;

            // Vano scala / ascensore.
            float coreW = Mathf.Min(4f, freeX * 0.4f), coreD = Mathf.Min(3.5f, freeZ * 0.4f);
            float cx = Mathf.Lerp(r.x0 + margin + coreW * 0.5f, r.x1 - margin - coreW * 0.5f, Rand(21));
            float cz = Mathf.Lerp(r.z0 + margin + coreD * 0.5f, r.z1 - margin - coreD * 0.5f, Rand(22));
            Box(new Vector3(cx - coreW * 0.5f, top, cz - coreD * 0.5f), new Vector3(cx + coreW * 0.5f, top + 3f, cz + coreD * 0.5f), ProceduralSlot.Wall);

            // Impianti: da 0 a 3 scatole.
            int units = Mathf.FloorToInt(Rand(23) * 4f);
            for (int i = 0; i < units; i++)
            {
                float uw = 1.6f, ud = 1.1f, uh = 1.2f;
                float ux = Mathf.Lerp(r.x0 + margin + uw, r.x1 - margin - uw, Rand(30 + i));
                float uz = Mathf.Lerp(r.z0 + margin + ud, r.z1 - margin - ud, Rand(40 + i));
                if (Mathf.Abs(ux - cx) < (coreW + uw) * 0.5f + 0.3f && Mathf.Abs(uz - cz) < (coreD + ud) * 0.5f + 0.3f) continue;
                Box(new Vector3(ux - uw * 0.5f, top, uz - ud * 0.5f), new Vector3(ux + uw * 0.5f, top + uh, uz + ud * 0.5f), ProceduralSlot.Trim);
            }
        }

        // ── Case a falde ─────────────────────────────────────────────────────────

        public void House(Rect full)
        {
            if (spec.annex && full.Depth >= 10f && full.Width >= 8f)
            {
                // Pianta a L: corpo principale sul fronte, ala bassa sul retro (a destra o a sinistra).
                float mainDepth = full.Depth * 0.6f;
                var main = new Rect { x0 = full.x0, x1 = full.x1, z0 = full.z0, z1 = full.z0 + mainDepth };
                float annexWidth = full.Width * 0.5f;
                bool left = Rand(5) < 0.5f;
                var wing = new Rect
                {
                    x0 = left ? full.x0 : full.x1 - annexWidth,
                    x1 = left ? full.x0 + annexWidth : full.x1,
                    z0 = main.z1,
                    z1 = full.z1
                };
                HouseBody(main, spec.floors, true);
                HouseBody(wing, 1, false);
            }
            else
            {
                HouseBody(full, spec.floors, true);
            }
        }

        private void HouseBody(Rect r, int floors, bool street)
        {
            Volume(r, 0, floors, street);
            float top = spec.FloorBase(floors - 1) + spec.FloorHeightAt(floors - 1);
            Ring(r, top - 0.25f, top, 0.12f, ProceduralSlot.Trim);
            float ridge = spec.roof == ProceduralRoof.Hip ? HipRoof(r, top) : GableRoof(r, top);
            if (street && Rand(7) < 0.7f)
            {
                // Comignolo vicino al colmo.
                float cx = Mathf.Lerp(r.x0 + 1.5f, r.x1 - 1.5f, Rand(8));
                float cz = (r.z0 + r.z1) * 0.5f + (Rand(9) - 0.5f) * Mathf.Min(2f, r.Depth * 0.2f);
                Box(new Vector3(cx - 0.35f, top, cz - 0.35f), new Vector3(cx + 0.35f, ridge + 0.6f, cz + 0.35f), ProceduralSlot.Trim);
            }
            if (street) Porch(r);
        }

        private void Porch(Rect r)
        {
            // Pensilina sopra il portone (al centro del fronte).
            float y = Mathf.Min(spec.groundFloorHeight - 0.2f, 2.9f);
            float half = 1.3f;
            Box(new Vector3(-half, y, r.z0 - 1.2f), new Vector3(half, y + 0.15f, r.z0), ProceduralSlot.Trim, true);
        }

        /// <summary>Tetto a due falde con il colmo lungo il lato lungo; restituisce la quota del colmo.</summary>
        private float GableRoof(Rect r, float top)
        {
            float tan = Mathf.Tan(RoofPitchDegrees * Mathf.Deg2Rad);
            bool alongX = r.Width >= r.Depth;
            float halfSpan = (alongX ? r.Depth : r.Width) * 0.5f;
            float ridgeY = top + halfSpan * tan;
            float eaveY = top - Overhang * tan;
            // Coordinate (lungo il colmo, di traverso).
            float a0 = (alongX ? r.x0 : r.z0) - Overhang, a1 = (alongX ? r.x1 : r.z1) + Overhang;
            float c0 = alongX ? r.z0 : r.x0, c1 = alongX ? r.z1 : r.x1, cm = (c0 + c1) * 0.5f;

            Vector3 P(float a, float c, float y) => alongX ? new Vector3(a, y, c) : new Vector3(c, y, a);
            // Falda verso c0 e falda verso c1, con il loro intradosso.
            RoofPlane(P(a0, c0 - Overhang, eaveY), P(a1, c0 - Overhang, eaveY), P(a1, cm, ridgeY), P(a0, cm, ridgeY));
            RoofPlane(P(a1, c1 + Overhang, eaveY), P(a0, c1 + Overhang, eaveY), P(a0, cm, ridgeY), P(a1, cm, ridgeY));

            // Timpani sulle due testate.
            float e0 = alongX ? r.x0 : r.z0, e1 = alongX ? r.x1 : r.z1;
            Vector3 n0 = alongX ? Vector3.left : Vector3.back, n1 = -n0;
            Tri(P(e0, c0, top), P(e0, c1, top), P(e0, cm, ridgeY), n0, ProceduralSlot.Wall);
            Tri(P(e1, c0, top), P(e1, c1, top), P(e1, cm, ridgeY), n1, ProceduralSlot.Wall);
            Track(ridgeY);
            return ridgeY;
        }

        /// <summary>Tetto a padiglione; restituisce la quota del colmo.</summary>
        private float HipRoof(Rect r, float top)
        {
            float tan = Mathf.Tan(RoofPitchDegrees * Mathf.Deg2Rad);
            bool alongX = r.Width >= r.Depth;
            float halfSpan = (alongX ? r.Depth : r.Width) * 0.5f;
            float ridgeY = top + halfSpan * tan;
            float eaveY = top - Overhang * tan;
            float a0 = alongX ? r.x0 : r.z0, a1 = alongX ? r.x1 : r.z1;
            float c0 = alongX ? r.z0 : r.x0, c1 = alongX ? r.z1 : r.x1, cm = (c0 + c1) * 0.5f;
            float r0 = a0 + halfSpan, r1 = a1 - halfSpan;
            if (r1 < r0) r0 = r1 = (a0 + a1) * 0.5f;
            float o = Overhang;

            Vector3 P(float a, float c, float y) => alongX ? new Vector3(a, y, c) : new Vector3(c, y, a);
            RoofPlane(P(a0 - o, c0 - o, eaveY), P(a1 + o, c0 - o, eaveY), P(r1, cm, ridgeY), P(r0, cm, ridgeY));
            RoofPlane(P(a1 + o, c1 + o, eaveY), P(a0 - o, c1 + o, eaveY), P(r0, cm, ridgeY), P(r1, cm, ridgeY));
            RoofTri(P(a0 - o, c1 + o, eaveY), P(a0 - o, c0 - o, eaveY), P(r0, cm, ridgeY));
            RoofTri(P(a1 + o, c0 - o, eaveY), P(a1 + o, c1 + o, eaveY), P(r1, cm, ridgeY));
            Track(ridgeY);
            return ridgeY;
        }

        private void RoofPlane(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Vector3 n = Vector3.Cross(c - a, b - a).normalized;
            if (n.y < 0f) n = -n;
            if ((c - d).sqrMagnitude < 1e-6f) { RoofTri(a, b, c); return; } // padiglione su pianta quadrata
            Quad(a, b, c, d, n, ProceduralSlot.Roof);
            Quad(a, b, c, d, -n, ProceduralSlot.Roof); // intradosso, visibile sotto la gronda
        }

        private void RoofTri(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 n = Vector3.Cross(c - a, b - a).normalized;
            if (n.y < 0f) n = -n;
            Tri(a, b, c, n, ProceduralSlot.Roof);
            Tri(a, b, c, -n, ProceduralSlot.Roof);
        }

        // ── Facciate ─────────────────────────────────────────────────────────────

        /// <summary>Pareti dei piani [from, to) sul perimetro del rettangolo. Il lato −Z è su strada se <paramref name="street"/>.</summary>
        private void Volume(Rect r, int from, int to, bool street)
        {
            for (int k = from; k < to; k++)
            {
                float y = spec.FloorBase(k), h = spec.FloorHeightAt(k);
                bool ground = k == 0;
                // Fronte (−Z), destra (+X), retro (+Z), sinistra (−X); "right" visto da fuori.
                Wall(new Vector3(r.x0, 0f, r.z0), Vector3.right, Vector3.back, r.Width, y, h, ground, ground && street);
                Wall(new Vector3(r.x1, 0f, r.z0), Vector3.forward, Vector3.right, r.Depth, y, h, ground, false);
                Wall(new Vector3(r.x1, 0f, r.z1), Vector3.left, Vector3.forward, r.Width, y, h, ground, false);
                Wall(new Vector3(r.x0, 0f, r.z1), Vector3.back, Vector3.left, r.Depth, y, h, ground, false);
            }
            // Marcapiano sopra il piano terra.
            if (from == 0 && to > 1)
                Ring(r, spec.groundFloorHeight - 0.18f, spec.groundFloorHeight + 0.08f, 0.1f, ProceduralSlot.Trim);
            Track(spec.FloorBase(to - 1) + spec.FloorHeightAt(to - 1));
        }

        private struct Opening
        {
            public float u0, u1, v0, v1;
            public ProceduralSlot slot;
            public bool sill;
        }

        /// <summary>Un piano di una parete: campate con una finestra (o vetrina, o portone) ciascuna.</summary>
        private void Wall(Vector3 origin, Vector3 right, Vector3 outward, float length, float y, float h, bool ground, bool front)
        {
            if (length < 0.5f) return;
            int bays = Mathf.Max(1, Mathf.FloorToInt(length / spec.bayWidth + 0.01f));
            float bay = length / bays;
            int doorBay = bays / 2;
            bool shops = ground && front && spec.groundFloor == ProceduralGroundFloor.Shops;
            var openings = new List<Opening>(bays);
            for (int i = 0; i < bays; i++)
            {
                float b0 = i * bay, b1 = b0 + bay, mid = (b0 + b1) * 0.5f;
                if (front && i == doorBay)
                {
                    float dw = Mathf.Min(shops ? bay - 0.6f : 1.6f, bay - 0.4f);
                    float dh = shops ? h - 0.9f : Mathf.Min(2.6f, h - 0.4f);
                    if (dw > 0.6f && dh > 1.8f)
                        openings.Add(new Opening { u0 = mid - dw * 0.5f, u1 = mid + dw * 0.5f, v0 = 0f, v1 = dh, slot = ProceduralSlot.Door });
                    continue;
                }
                if (shops)
                {
                    float sw = bay - 0.6f, top = h - 0.9f;
                    if (sw > 0.6f && top > 1.2f)
                        openings.Add(new Opening { u0 = mid - sw * 0.5f, u1 = mid + sw * 0.5f, v0 = 0.45f, v1 = top, slot = ProceduralSlot.Glass });
                    continue;
                }
                float ww = Mathf.Min(spec.windowWidth, bay - 0.6f);
                float sill = Mathf.Min(spec.sillHeight, h * 0.35f);
                float wh = Mathf.Min(spec.windowHeight, h - sill - 0.35f);
                if (ww >= 0.45f && wh >= 0.5f)
                    openings.Add(new Opening { u0 = mid - ww * 0.5f, u1 = mid + ww * 0.5f, v0 = sill, v1 = sill + wh, slot = ProceduralSlot.Glass, sill = true });
            }

            Vector3 P(float u, float v, float inset) => origin + right * u + Vector3.up * (y + v) - outward * inset;
            if (openings.Count == 0)
            {
                Quad(P(0f, 0f, 0f), P(0f, h, 0f), P(length, h, 0f), P(length, 0f, 0f), outward, ProceduralSlot.Wall);
                return;
            }

            // Muro: pilastri tra le aperture (a tutta altezza) e strisce sopra e sotto ogni apertura.
            float cursor = 0f;
            float d = spec.windowDepth;
            foreach (Opening o in openings)
            {
                if (o.u0 > cursor + 1e-4f) Quad(P(cursor, 0f, 0f), P(cursor, h, 0f), P(o.u0, h, 0f), P(o.u0, 0f, 0f), outward, ProceduralSlot.Wall);
                if (o.v0 > 1e-4f) Quad(P(o.u0, 0f, 0f), P(o.u0, o.v0, 0f), P(o.u1, o.v0, 0f), P(o.u1, 0f, 0f), outward, ProceduralSlot.Wall);
                if (o.v1 < h - 1e-4f) Quad(P(o.u0, o.v1, 0f), P(o.u0, h, 0f), P(o.u1, h, 0f), P(o.u1, o.v1, 0f), outward, ProceduralSlot.Wall);
                cursor = o.u1;

                // Mazzette, architrave e fondo dell'apertura; vetro (o porta) arretrato.
                Quad(P(o.u0, o.v0, 0f), P(o.u0, o.v0, d), P(o.u0, o.v1, d), P(o.u0, o.v1, 0f), right, ProceduralSlot.Wall);
                Quad(P(o.u1, o.v0, 0f), P(o.u1, o.v1, 0f), P(o.u1, o.v1, d), P(o.u1, o.v0, d), -right, ProceduralSlot.Wall);
                Quad(P(o.u0, o.v1, 0f), P(o.u0, o.v1, d), P(o.u1, o.v1, d), P(o.u1, o.v1, 0f), Vector3.down, ProceduralSlot.Wall);
                if (o.sill)
                {
                    // Davanzale sporgente.
                    const float lip = 0.06f, overhang = 0.08f;
                    Quad(P(o.u0 - overhang, o.v0, -lip), P(o.u0 - overhang, o.v0, d), P(o.u1 + overhang, o.v0, d), P(o.u1 + overhang, o.v0, -lip), Vector3.up, ProceduralSlot.Trim);
                    Quad(P(o.u0 - overhang, o.v0 - 0.06f, -lip), P(o.u0 - overhang, o.v0, -lip), P(o.u1 + overhang, o.v0, -lip), P(o.u1 + overhang, o.v0 - 0.06f, -lip), outward, ProceduralSlot.Trim);
                }
                else if (o.v0 > 1e-4f)
                {
                    Quad(P(o.u0, o.v0, 0f), P(o.u0, o.v0, d), P(o.u1, o.v0, d), P(o.u1, o.v0, 0f), Vector3.up, ProceduralSlot.Wall);
                }
                Quad(P(o.u0, o.v0, d), P(o.u0, o.v1, d), P(o.u1, o.v1, d), P(o.u1, o.v0, d), outward, o.slot);
            }
            if (cursor < length - 1e-4f) Quad(P(cursor, 0f, 0f), P(cursor, h, 0f), P(length, h, 0f), P(length, 0f, 0f), outward, ProceduralSlot.Wall);
        }

        // ── Primitive ────────────────────────────────────────────────────────────

        /// <summary>Fascia sporgente attorno al rettangolo (marcapiano, cornicione).</summary>
        private void Ring(Rect r, float y0, float y1, float protrusion, ProceduralSlot slot)
        {
            var o = new Rect { x0 = r.x0 - protrusion, x1 = r.x1 + protrusion, z0 = r.z0 - protrusion, z1 = r.z1 + protrusion };
            Shell(o, y0, y1, false, slot);
            // Sopra e sotto la sporgenza.
            foreach (float y in new[] { y0, y1 })
            {
                Vector3 n = y == y1 ? Vector3.up : Vector3.down;
                Quad(new Vector3(o.x0, y, o.z0), new Vector3(r.x0, y, r.z0), new Vector3(r.x1, y, r.z0), new Vector3(o.x1, y, o.z0), n, slot);
                Quad(new Vector3(o.x1, y, o.z1), new Vector3(r.x1, y, r.z1), new Vector3(r.x0, y, r.z1), new Vector3(o.x0, y, o.z1), n, slot);
                Quad(new Vector3(o.x0, y, o.z1), new Vector3(r.x0, y, r.z1), new Vector3(r.x0, y, r.z0), new Vector3(o.x0, y, o.z0), n, slot);
                Quad(new Vector3(o.x1, y, o.z0), new Vector3(r.x1, y, r.z0), new Vector3(r.x1, y, r.z1), new Vector3(o.x1, y, o.z1), n, slot);
            }
            Track(y1);
        }

        /// <summary>Le quattro pareti verticali del rettangolo; <paramref name="inward"/> le gira verso l'interno.</summary>
        private void Shell(Rect r, float y0, float y1, bool inward, ProceduralSlot slot)
        {
            float s = inward ? -1f : 1f;
            Quad(new Vector3(r.x0, y0, r.z0), new Vector3(r.x0, y1, r.z0), new Vector3(r.x1, y1, r.z0), new Vector3(r.x1, y0, r.z0), Vector3.back * s, slot);
            Quad(new Vector3(r.x1, y0, r.z0), new Vector3(r.x1, y1, r.z0), new Vector3(r.x1, y1, r.z1), new Vector3(r.x1, y0, r.z1), Vector3.right * s, slot);
            Quad(new Vector3(r.x1, y0, r.z1), new Vector3(r.x1, y1, r.z1), new Vector3(r.x0, y1, r.z1), new Vector3(r.x0, y0, r.z1), Vector3.forward * s, slot);
            Quad(new Vector3(r.x0, y0, r.z1), new Vector3(r.x0, y1, r.z1), new Vector3(r.x0, y1, r.z0), new Vector3(r.x0, y0, r.z0), Vector3.left * s, slot);
        }

        private void Box(Vector3 min, Vector3 max, ProceduralSlot slot, bool withBottom = false)
        {
            var r = new Rect { x0 = min.x, x1 = max.x, z0 = min.z, z1 = max.z };
            Shell(r, min.y, max.y, false, slot);
            Quad(new Vector3(r.x0, max.y, r.z0), new Vector3(r.x0, max.y, r.z1), new Vector3(r.x1, max.y, r.z1), new Vector3(r.x1, max.y, r.z0), Vector3.up, slot);
            if (withBottom)
                Quad(new Vector3(r.x0, min.y, r.z0), new Vector3(r.x0, min.y, r.z1), new Vector3(r.x1, min.y, r.z1), new Vector3(r.x1, min.y, r.z0), Vector3.down, slot);
            Track(max.y);
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, ProceduralSlot slot)
        {
            int i = data.vertices.Count;
            Add(a, normal); Add(b, normal); Add(c, normal); Add(d, normal);
            List<int> tris = data.triangles[(int)slot];
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) >= 0f)
            {
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
                tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
            }
            else
            {
                tris.Add(i); tris.Add(i + 2); tris.Add(i + 1);
                tris.Add(i); tris.Add(i + 3); tris.Add(i + 2);
            }
        }

        private void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, ProceduralSlot slot)
        {
            int i = data.vertices.Count;
            Add(a, normal); Add(b, normal); Add(c, normal);
            List<int> tris = data.triangles[(int)slot];
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) >= 0f) { tris.Add(i); tris.Add(i + 1); tris.Add(i + 2); }
            else { tris.Add(i); tris.Add(i + 2); tris.Add(i + 1); }
        }

        private void Add(Vector3 p, Vector3 n)
        {
            data.vertices.Add(p);
            data.normals.Add(n);
            // Proiezione planare in metri: facciate (lungo il muro, quota), coperture (x, z).
            if (Mathf.Abs(n.y) > 0.5f) data.uvs.Add(new Vector2(p.x, p.z));
            else
            {
                Vector3 t = Vector3.Cross(Vector3.up, n);
                t = t.sqrMagnitude > 1e-6f ? t.normalized : Vector3.right;
                data.uvs.Add(new Vector2(Vector3.Dot(p, t), p.y));
            }
        }

        private void Track(float y)
        {
            if (y > data.height) data.height = y;
        }

        private float Rand(int salt) => CitySeed.Value01(spec.seed, 17, 0, salt);
    }
}
}
