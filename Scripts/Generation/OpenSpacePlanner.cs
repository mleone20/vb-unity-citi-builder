using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Generation
{
/// <summary>Un'area aperta da riempire (piano XZ, qualsiasi verso).</summary>
public sealed class OpenSpaceArea
{
    public string typeId;
    public List<Vector2> polygon = new List<Vector2>();
    /// <summary>Quota del suolo dell'area (se non c'è un piano).</summary>
    public float y;
    /// <summary>Suolo inclinato: se presente, sostituisce <see cref="y"/> punto per punto.</summary>
    public CityBlockPlane? plane;
    /// <summary>Seme stabile dell'area (es. dal blocco).</summary>
    public int seed;
    /// <summary>Impronte da evitare (edifici, altre aree).</summary>
    public List<List<Vector2>> obstacles = new List<List<Vector2>>();
    /// <summary>Niente superficie di suolo (c'è già il suolo degli isolati): solo vialetti e oggetti.</summary>
    public bool skipGround;
}

public enum OpenSpaceSurfaceKind { Ground, Path }

/// <summary>Superficie triangolata (coordinate mondo).</summary>
public sealed class OpenSpaceSurface
{
    public int styleIndex;
    public OpenSpaceSurfaceKind kind;
    public readonly List<Vector3> vertices = new List<Vector3>();
    public readonly List<int> triangles = new List<int>();
}

public enum OpenSpaceItemRole { Scatter, Border, Centerpiece }

public struct OpenSpaceItem
{
    public int styleIndex;
    public OpenSpaceItemRole role;
    /// <summary>Indice in <see cref="OpenSpaceStyle.scatter"/> (solo per Scatter).</summary>
    public int scatterIndex;
    /// <summary>Indice del prefab nella lista del ruolo.</summary>
    public int prefabIndex;
    public Vector3 position;
    /// <summary>Rotazione attorno a Y in gradi (0 = +Z).</summary>
    public float yaw;
    public float scale;
}

public sealed class OpenSpacePlan
{
    public readonly List<OpenSpaceSurface> surfaces = new List<OpenSpaceSurface>();
    public readonly List<OpenSpaceItem> items = new List<OpenSpaceItem>();
    public int areasFilled;
    public int areasWithoutStyle;
}

/// <summary>
/// Riempie le aree aperte secondo gli stili di un <see cref="OpenSpaceSet"/>: suolo, vialetti con
/// piazza centrale, bordo (siepi), oggetti lungo i vialetti e sparsi. Deterministico per seme e
/// indipendente dall'editor.
/// </summary>
public static class OpenSpacePlanner
{
    private const float PathLift = 0.01f;
    private const float PlazaLift = 0.02f;

    private struct Segment
    {
        public Vector2 a, b, direction;
        public float length;
    }

    private sealed class Occupancy
    {
        private const float Cell = 4f;
        private readonly Dictionary<Vector2Int, List<Vector3>> cells = new Dictionary<Vector2Int, List<Vector3>>();
        private float largest;

        public bool IsFree(Vector2 p, float radius)
        {
            float reach = radius + largest;
            int x0 = Mathf.FloorToInt((p.x - reach) / Cell), x1 = Mathf.FloorToInt((p.x + reach) / Cell);
            int y0 = Mathf.FloorToInt((p.y - reach) / Cell), y1 = Mathf.FloorToInt((p.y + reach) / Cell);
            for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            {
                if (!cells.TryGetValue(new Vector2Int(x, y), out List<Vector3> list)) continue;
                foreach (Vector3 other in list)
                {
                    float min = radius + other.z;
                    if ((new Vector2(other.x, other.y) - p).sqrMagnitude < min * min) return false;
                }
            }
            return true;
        }

        public void Add(Vector2 p, float radius)
        {
            var key = new Vector2Int(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell));
            if (!cells.TryGetValue(key, out List<Vector3> list)) cells[key] = list = new List<Vector3>();
            list.Add(new Vector3(p.x, p.y, radius));
            largest = Mathf.Max(largest, radius);
        }
    }

    public static int FindStyle(IList<OpenSpaceStyle> styles, string typeId, float area)
    {
        if (styles == null) return -1;
        for (int i = 0; i < styles.Count; i++)
        {
            OpenSpaceStyle style = styles[i];
            if (style != null && style.enabled && style.Matches(typeId) && area >= style.minArea) return i;
        }
        return -1;
    }

    public static OpenSpacePlan Plan(IList<OpenSpaceArea> areas, IList<OpenSpaceStyle> styles, int seed)
    {
        var plan = new OpenSpacePlan();
        if (areas == null) return plan;
        for (int i = 0; i < areas.Count; i++)
        {
            OpenSpaceArea area = areas[i];
            if (area == null || area.polygon == null || area.polygon.Count < 3) continue;
            List<Vector2> polygon = CityPolygon2D.CounterClockwise(area.polygon);
            CityPolygon2D.RemoveNearDuplicates(polygon);
            if (polygon.Count < 3) continue;
            float surface = Mathf.Abs(CityPolygon2D.SignedArea(polygon));
            int styleIndex = FindStyle(styles, area.typeId, surface);
            if (styleIndex < 0)
            {
                plan.areasWithoutStyle++;
                continue;
            }
            FillArea(plan, area, polygon, surface, styles[styleIndex], styleIndex, Combine(seed, area.seed, i));
            plan.areasFilled++;
        }
        return plan;
    }

    private static void FillArea(OpenSpacePlan plan, OpenSpaceArea area, List<Vector2> polygon, float surface,
        OpenSpaceStyle style, int styleIndex, int seed)
    {
        CityBlockPlane ground0 = (area.plane ?? CityBlockPlane.Flat(area.y)).Offset(style.groundHeight);

        // Suolo.
        if (!area.skipGround)
        {
            var ground = new OpenSpaceSurface { styleIndex = styleIndex, kind = OpenSpaceSurfaceKind.Ground };
            foreach (Vector2 p in polygon) ground.vertices.Add(new Vector3(p.x, ground0.HeightAt(p), p.y));
            ground.triangles.AddRange(Triangulate(polygon));
            plan.surfaces.Add(ground);
        }

        Vector2 axis = LongestEdgeDirection(polygon);
        Vector2 normal = CityPolygon2D.LeftNormal(axis);
        Vector2 center = Centroid(polygon);
        bool centerInside = CityPolygon2D.ContainsPoint(polygon, center);
        float halfPath = style.pathWidth * 0.5f;

        // Vialetti.
        var paths = new List<Segment>();
        if (style.pathLayout != OpenSpacePathLayout.None && surface >= style.pathMinArea && centerInside)
        {
            var directions = new List<Vector2>();
            if (style.pathLayout == OpenSpacePathLayout.Cross || style.pathLayout == OpenSpacePathLayout.CrossAndDiagonal)
            {
                directions.Add(axis);
                directions.Add(normal);
            }
            if (style.pathLayout == OpenSpacePathLayout.Diagonal || style.pathLayout == OpenSpacePathLayout.CrossAndDiagonal)
            {
                directions.Add((axis + normal).normalized);
                directions.Add((axis - normal).normalized);
            }
            foreach (Vector2 direction in directions)
            {
                if (!ClipLine(polygon, center, direction, out float t0, out float t1)) continue;
                var segment = new Segment
                {
                    a = center + direction * t0, b = center + direction * t1, direction = direction, length = t1 - t0
                };
                if (segment.length < style.pathWidth * 2f) continue;
                paths.Add(segment);
                AddQuad(plan, styleIndex, segment, halfPath, ground0.Offset(PathLift));
            }
        }

        var occupancy = new Occupancy();

        // Piazza e oggetto centrale.
        float plaza = 0f;
        if (style.centerpieces.Count > 0 && surface >= style.centerpieceMinArea && centerInside
            && CityPolygon2D.DistanceToBoundary(polygon, center) > style.plazaRadius + 1f
            && !NearObstacle(area.obstacles, center, style.plazaRadius))
        {
            plaza = style.plazaRadius;
            if (plaza > 0.1f) AddDisc(plan, styleIndex, center, plaza, ground0.Offset(PlazaLift));
            plan.items.Add(new OpenSpaceItem
            {
                styleIndex = styleIndex, role = OpenSpaceItemRole.Centerpiece,
                prefabIndex = Pick(style.centerpieces.Count, Random01(seed, 1, 0)),
                position = new Vector3(center.x, ground0.HeightAt(center) + (plaza > 0.1f ? PlazaLift : 0f), center.y),
                yaw = Yaw(axis), scale = 1f
            });
            occupancy.Add(center, Mathf.Max(1f, plaza * 0.5f));
        }

        // Bordo, con varchi dove arrivano i vialetti.
        if (style.borderPrefabs.Count > 0)
        {
            int index = 0;
            for (int e = 0; e < polygon.Count; e++)
            {
                Vector2 p0 = polygon[e], p1 = polygon[(e + 1) % polygon.Count];
                float length = Vector2.Distance(p0, p1);
                if (length < 1e-3f) continue;
                Vector2 direction = (p1 - p0) / length;
                Vector2 inward = CityPolygon2D.LeftNormal(direction);
                for (float s = style.borderSpacing * 0.5f; s <= length - style.borderSpacing * 0.5f + 1e-3f; s += style.borderSpacing)
                {
                    index++;
                    if (s < style.borderInset || s > length - style.borderInset) continue;
                    Vector2 p = p0 + direction * s + inward * style.borderInset;
                    if (DistanceToPaths(paths, p) < halfPath + style.borderGateMargin) continue;
                    if (NearObstacle(area.obstacles, p, 0.2f)) continue;
                    plan.items.Add(new OpenSpaceItem
                    {
                        styleIndex = styleIndex, role = OpenSpaceItemRole.Border,
                        prefabIndex = Pick(style.borderPrefabs.Count, Random01(seed, 2, index)),
                        position = new Vector3(p.x, ground0.HeightAt(p), p.y), yaw = Yaw(-inward), scale = 1f
                    });
                    occupancy.Add(p, 0.4f);
                }
            }
        }

        // Prima gli oggetti lungo i vialetti, poi quelli sparsi.
        for (int pass = 0; pass < 2; pass++)
        for (int k = 0; k < style.scatter.Count; k++)
        {
            OpenSpaceScatter scatter = style.scatter[k];
            if (scatter == null || !scatter.enabled || scatter.prefabs.Count == 0) continue;
            bool along = scatter.placement == OpenSpaceScatterPlacement.AlongPaths;
            if (along != (pass == 0)) continue;
            float radius = scatter.minSpacing * 0.5f;

            if (along)
            {
                float offset = halfPath + scatter.pathOffset;
                for (int s = 0; s < paths.Count; s++)
                for (int side = -1; side <= 1; side += 2)
                {
                    Segment segment = paths[s];
                    Vector2 sideNormal = CityPolygon2D.LeftNormal(segment.direction) * side;
                    int step = 0;
                    for (float t = scatter.spacing * 0.5f; t < segment.length; t += scatter.spacing, step++)
                    {
                        Vector2 p = segment.a + segment.direction * t + sideNormal * offset;
                        int salt = (s * 2 + (side + 1) / 2) * 4096 + step;
                        if (Random01(seed, 100 + k, salt) >= scatter.probability) continue;
                        if (!Accept(polygon, area, paths, center, plaza, occupancy, scatter, p, radius, offset - 0.05f)) continue;
                        AddScatter(plan, styleIndex, k, scatter, seed, salt, p, ground0.HeightAt(p), Yaw(-sideNormal));
                        occupancy.Add(p, radius);
                    }
                }
            }
            else
            {
                int target = Mathf.RoundToInt(surface * scatter.density / 1000f * scatter.probability);
                if (target <= 0) continue;
                Bounds2(polygon, out Vector2 min, out Vector2 max);
                int placed = 0;
                int attempts = target * 8 + 16;
                for (int n = 0; n < attempts && placed < target; n++)
                {
                    var p = new Vector2(
                        Mathf.Lerp(min.x, max.x, Random01(seed, 200 + k, n * 2)),
                        Mathf.Lerp(min.y, max.y, Random01(seed, 200 + k, n * 2 + 1)));
                    if (!Accept(polygon, area, paths, center, plaza, occupancy, scatter, p, radius, halfPath + scatter.pathClearance)) continue;
                    float yaw = scatter.randomYaw > 0f ? (Random01(seed, 300 + k, n) * 2f - 1f) * scatter.randomYaw : 0f;
                    AddScatter(plan, styleIndex, k, scatter, seed, n, p, ground0.HeightAt(p), yaw);
                    occupancy.Add(p, radius);
                    placed++;
                }
            }
        }
    }

    private static bool Accept(List<Vector2> polygon, OpenSpaceArea area, List<Segment> paths, Vector2 center, float plaza,
        Occupancy occupancy, OpenSpaceScatter scatter, Vector2 p, float radius, float pathDistance)
    {
        if (!CityPolygon2D.ContainsPoint(polygon, p)) return false;
        if (CityPolygon2D.DistanceToBoundary(polygon, p) < scatter.edgeClearance) return false;
        if (paths.Count > 0 && DistanceToPaths(paths, p) < pathDistance) return false;
        if (plaza > 0f && Vector2.Distance(p, center) < plaza + scatter.pathClearance) return false;
        if (NearObstacle(area.obstacles, p, scatter.obstacleClearance)) return false;
        return occupancy.IsFree(p, radius);
    }

    private static void AddScatter(OpenSpacePlan plan, int styleIndex, int scatterIndex, OpenSpaceScatter scatter,
        int seed, int salt, Vector2 p, float y, float yaw)
    {
        float scale = Mathf.Lerp(scatter.scaleRange.x, scatter.scaleRange.y, Random01(seed, 400 + scatterIndex, salt));
        plan.items.Add(new OpenSpaceItem
        {
            styleIndex = styleIndex, role = OpenSpaceItemRole.Scatter, scatterIndex = scatterIndex,
            prefabIndex = Pick(scatter.prefabs.Count, Random01(seed, 500 + scatterIndex, salt)),
            position = new Vector3(p.x, y, p.y), yaw = yaw + PrefabForwardUtility.Yaw(scatter.forward), scale = scale
        });
    }

    // ── Geometria ─────────────────────────────────────────────────────────────

    /// <summary>Triangolazione a orecchie di un poligono semplice antiorario.</summary>
    public static List<int> Triangulate(IList<Vector2> polygon)
    {
        var result = new List<int>();
        int n = polygon.Count;
        if (n < 3) return result;
        var indices = new List<int>(n);
        for (int i = 0; i < n; i++) indices.Add(i);

        int guard = n * n + 10;
        while (indices.Count > 3 && guard-- > 0)
        {
            bool clipped = false;
            for (int i = 0; i < indices.Count; i++)
            {
                int ia = indices[(i + indices.Count - 1) % indices.Count], ib = indices[i], ic = indices[(i + 1) % indices.Count];
                Vector2 a = polygon[ia], b = polygon[ib], c = polygon[ic];
                if (CityPolygon2D.Cross(b - a, c - b) <= 1e-9f) continue;
                bool contains = false;
                for (int j = 0; j < indices.Count && !contains; j++)
                {
                    int k = indices[j];
                    if (k == ia || k == ib || k == ic) continue;
                    contains = InTriangle(polygon[k], a, b, c);
                }
                if (contains) continue;
                result.Add(ia); result.Add(ib); result.Add(ic);
                indices.RemoveAt(i);
                clipped = true;
                break;
            }
            if (!clipped) break;
        }
        if (indices.Count == 3)
        {
            result.Add(indices[0]); result.Add(indices[1]); result.Add(indices[2]);
        }
        else if (indices.Count > 3)
        {
            // Poligono degenere: ventaglio sul resto.
            for (int i = 1; i < indices.Count - 1; i++)
            {
                result.Add(indices[0]); result.Add(indices[i]); result.Add(indices[i + 1]);
            }
        }

        // Unity: triangoli in senso orario visti dall'alto (normale +Y).
        for (int i = 0; i < result.Count; i += 3)
        {
            int swap = result[i + 1];
            result[i + 1] = result[i + 2];
            result[i + 2] = swap;
        }
        return result;
    }

    private static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float d1 = CityPolygon2D.Cross(b - a, p - a);
        float d2 = CityPolygon2D.Cross(c - b, p - b);
        float d3 = CityPolygon2D.Cross(a - c, p - c);
        return d1 >= -1e-6f && d2 >= -1e-6f && d3 >= -1e-6f;
    }

    /// <summary>Tratto della retta per <paramref name="origin"/> che resta nel poligono attorno all'origine.</summary>
    public static bool ClipLine(IList<Vector2> polygon, Vector2 origin, Vector2 direction, out float t0, out float t1)
    {
        t0 = float.NegativeInfinity;
        t1 = float.PositiveInfinity;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 p = polygon[i], q = polygon[(i + 1) % polygon.Count];
            Vector2 e = q - p;
            float denominator = CityPolygon2D.Cross(direction, e);
            if (Mathf.Abs(denominator) < 1e-9f) continue;
            Vector2 w = p - origin;
            float t = CityPolygon2D.Cross(w, e) / denominator;
            float u = CityPolygon2D.Cross(w, direction) / denominator;
            if (u < -1e-6f || u > 1f + 1e-6f) continue;
            if (t <= 0f) t0 = Mathf.Max(t0, t);
            else t1 = Mathf.Min(t1, t);
        }
        return !float.IsInfinity(t0) && !float.IsInfinity(t1) && t1 > t0;
    }

    private static void AddQuad(OpenSpacePlan plan, int styleIndex, Segment segment, float half, CityBlockPlane y)
    {
        Vector2 side = CityPolygon2D.LeftNormal(segment.direction) * half;
        var quad = new OpenSpaceSurface { styleIndex = styleIndex, kind = OpenSpaceSurfaceKind.Path };
        Vector2[] corners = { segment.a - side, segment.b - side, segment.b + side, segment.a + side };
        foreach (Vector2 c in corners) quad.vertices.Add(new Vector3(c.x, y.HeightAt(c), c.y));
        quad.triangles.AddRange(new[] { 0, 2, 1, 0, 3, 2 });
        plan.surfaces.Add(quad);
    }

    private static void AddDisc(OpenSpacePlan plan, int styleIndex, Vector2 center, float radius, CityBlockPlane y)
    {
        const int segments = 32;
        var disc = new OpenSpaceSurface { styleIndex = styleIndex, kind = OpenSpaceSurfaceKind.Path };
        disc.vertices.Add(new Vector3(center.x, y.HeightAt(center), center.y));
        for (int i = 0; i < segments; i++)
        {
            float angle = i * Mathf.PI * 2f / segments;
            float x = center.x + Mathf.Cos(angle) * radius, z = center.y + Mathf.Sin(angle) * radius;
            disc.vertices.Add(new Vector3(x, y.HeightAt(x, z), z));
        }
        for (int i = 0; i < segments; i++)
        {
            disc.triangles.Add(0);
            disc.triangles.Add(1 + (i + 1) % segments);
            disc.triangles.Add(1 + i);
        }
        plan.surfaces.Add(disc);
    }

    private static float DistanceToPaths(List<Segment> paths, Vector2 p)
    {
        float best = float.MaxValue;
        foreach (Segment segment in paths)
            best = Mathf.Min(best, CityPolygon2D.DistanceToSegment(p, segment.a, segment.b));
        return best;
    }

    private static bool NearObstacle(List<List<Vector2>> obstacles, Vector2 p, float clearance)
    {
        if (obstacles == null) return false;
        foreach (List<Vector2> obstacle in obstacles)
        {
            if (obstacle == null || obstacle.Count < 3) continue;
            Bounds2(obstacle, out Vector2 min, out Vector2 max);
            if (p.x < min.x - clearance || p.x > max.x + clearance || p.y < min.y - clearance || p.y > max.y + clearance) continue;
            if (CityPolygon2D.ContainsPoint(obstacle, p)) return true;
            if (clearance > 0f && CityPolygon2D.DistanceToBoundary(obstacle, p) < clearance) return true;
        }
        return false;
    }

    private static Vector2 LongestEdgeDirection(List<Vector2> polygon)
    {
        Vector2 best = Vector2.right;
        float longest = 0f;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 e = polygon[(i + 1) % polygon.Count] - polygon[i];
            if (e.sqrMagnitude > longest) { longest = e.sqrMagnitude; best = e; }
        }
        return longest > 0f ? best.normalized : Vector2.right;
    }

    private static Vector2 Centroid(List<Vector2> polygon)
    {
        float area = 0f;
        Vector2 sum = Vector2.zero;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
            float cross = CityPolygon2D.Cross(a, b);
            area += cross;
            sum += (a + b) * cross;
        }
        if (Mathf.Abs(area) < 1e-6f)
        {
            Vector2 mean = Vector2.zero;
            foreach (Vector2 p in polygon) mean += p;
            return mean / polygon.Count;
        }
        return sum / (3f * area);
    }

    private static void Bounds2(IList<Vector2> polygon, out Vector2 min, out Vector2 max)
    {
        min = new Vector2(float.MaxValue, float.MaxValue);
        max = new Vector2(float.MinValue, float.MinValue);
        foreach (Vector2 p in polygon)
        {
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
    }

    /// <summary>Yaw (gradi) che porta +Z sulla direzione data.</summary>
    private static float Yaw(Vector2 forward) => Mathf.Atan2(forward.x, forward.y) * Mathf.Rad2Deg;

    private static int Pick(int count, float random01) => count <= 0 ? -1 : Mathf.Min(count - 1, (int)(random01 * count));

    private static int Combine(int a, int b, int c)
    {
        unchecked
        {
            uint h = 2166136261u;
            h = (h ^ (uint)a) * 16777619u;
            h = (h ^ (uint)b) * 16777619u;
            h = (h ^ (uint)c) * 16777619u;
            return (int)h;
        }
    }

    private static float Random01(int seed, int salt, int index)
    {
        unchecked
        {
            uint x = (uint)seed ^ ((uint)salt * 0x9E3779B9u) ^ ((uint)index * 0x85EBCA6Bu);
            x ^= x >> 16; x *= 0x7FEB352Du;
            x ^= x >> 15; x *= 0x846CA68Bu;
            x ^= x >> 16;
            return (x & 0x00FFFFFFu) / 16777216f;
        }
    }
}
}
