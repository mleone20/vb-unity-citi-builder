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
    /// <summary>Nome leggibile dell'area (es. "Blocco 17 block"), usato per gli oggetti generati.</summary>
    public string label;
    /// <summary>Isolato a cui appartiene l'area (-1 se nessuno).</summary>
    public int blockId = -1;
}

public enum OpenSpaceSurfaceKind { Ground, Path }

/// <summary>Superficie triangolata (coordinate mondo).</summary>
public sealed class OpenSpaceSurface
{
    public int styleIndex;
    public OpenSpaceSurfaceKind kind;
    /// <summary>Indice dell'area (nella lista passata a <see cref="OpenSpacePlanner.Plan"/>) a cui appartiene.</summary>
    public int areaIndex;
    public readonly List<Vector3> vertices = new List<Vector3>();
    public readonly List<int> triangles = new List<int>();
}

public enum OpenSpaceItemRole { Scatter, Border, Centerpiece, Module, WholePark }

public struct OpenSpaceItem
{
    public int styleIndex;
    public OpenSpaceItemRole role;
    /// <summary>Indice in <see cref="OpenSpaceStyle.scatter"/> (solo per Scatter).</summary>
    public int scatterIndex;
    /// <summary>
    /// Indice in <see cref="OpenSpaceStyle.layouts"/> per Module, WholePark e per un Centerpiece del layout;
    /// -1 = prefab dello stile.
    /// </summary>
    public int layoutIndex;
    /// <summary>Indice in <see cref="OpenSpaceLayout.modules"/> (solo per Module).</summary>
    public int moduleIndex;
    /// <summary>Indice del prefab nella lista del ruolo.</summary>
    public int prefabIndex;
    /// <summary>Indice dell'area a cui appartiene.</summary>
    public int areaIndex;
    public Vector3 position;
    /// <summary>Rotazione attorno a Y in gradi (0 = +Z).</summary>
    public float yaw;
    public float scale;
}

/// <summary>Cosa è successo in un'area: stile e layout scelti, e perché qualcosa manca.</summary>
public sealed class OpenSpaceAreaReport
{
    public int areaIndex;
    public int blockId = -1;
    public string label;
    public string typeId;
    public string styleName;
    public string layoutName;
    public float surface;
    public Vector2 center;
    /// <summary>Quota del suolo al centro dell'area.</summary>
    public float height;
    public List<Vector2> polygon;
    public string pathLayout;
    public string wholePark;
    public int modules;
    public int items;
    public bool centerpiece;
    public readonly List<string> notes = new List<string>();

    public string Summary
    {
        get
        {
            if (string.IsNullOrEmpty(styleName)) return "nessuno stile per '" + typeId + "'";
            var text = new System.Text.StringBuilder();
            text.Append(styleName);
            if (!string.IsNullOrEmpty(layoutName)) text.Append(" · ").Append(layoutName);
            if (!string.IsNullOrEmpty(wholePark)) text.Append(" · parco '").Append(wholePark).Append('\'');
            else
            {
                if (!string.IsNullOrEmpty(pathLayout)) text.Append(" · vialetti ").Append(pathLayout);
                if (centerpiece) text.Append(" · centro");
                if (modules > 0) text.Append(" · ").Append(modules).Append(modules == 1 ? " modulo" : " moduli");
            }
            text.Append(" · ").Append(items).Append(" oggetti");
            return text.ToString();
        }
    }
}

public sealed class OpenSpacePlan
{
    public readonly List<OpenSpaceSurface> surfaces = new List<OpenSpaceSurface>();
    public readonly List<OpenSpaceItem> items = new List<OpenSpaceItem>();
    /// <summary>Un resoconto per ogni area passata a <see cref="OpenSpacePlanner.Plan"/> (anche senza stile).</summary>
    public readonly List<OpenSpaceAreaReport> reports = new List<OpenSpaceAreaReport>();
    public int areasFilled;
    public int areasWithoutStyle;
}

/// <summary>
/// Riempie le aree aperte secondo gli stili di un <see cref="OpenSpaceSet"/>: suolo, un layout scelto
/// tra le varianti dello stile (vialetti, centro, moduli prefab o un parco intero fatto a mano), bordo
/// e oggetti sparsi. Deterministico per seme e indipendente dall'editor.
/// </summary>
public static class OpenSpacePlanner
{
    private const float PathLift = 0.01f;
    private const float PlazaLift = 0.02f;
    private const int ModuleAttempts = 48;
    private const int WholeParkAttempts = 24;

    private struct Segment
    {
        public Vector2 a, b, direction;
        public float length;
    }

    /// <summary>Rettangolo ruotato in pianta (ingombro di un modulo o di un parco intero).</summary>
    private struct Quad
    {
        public Vector2 p0, p1, p2, p3;
        public Vector2 this[int i] => i == 0 ? p0 : i == 1 ? p1 : i == 2 ? p2 : p3;

        public bool Contains(Vector2 p)
        {
            float s0 = CityPolygon2D.Cross(p1 - p0, p - p0), s1 = CityPolygon2D.Cross(p2 - p1, p - p1);
            float s2 = CityPolygon2D.Cross(p3 - p2, p - p2), s3 = CityPolygon2D.Cross(p0 - p3, p - p3);
            return (s0 >= 0f && s1 >= 0f && s2 >= 0f && s3 >= 0f) || (s0 <= 0f && s1 <= 0f && s2 <= 0f && s3 <= 0f);
        }

        public float Distance(Vector2 p)
        {
            if (Contains(p)) return 0f;
            float best = float.MaxValue;
            for (int i = 0; i < 4; i++) best = Mathf.Min(best, CityPolygon2D.DistanceToSegment(p, this[i], this[(i + 1) % 4]));
            return best;
        }
    }

    private sealed class Occupancy
    {
        private const float Cell = 4f;
        private readonly Dictionary<Vector2Int, List<Vector3>> cells = new Dictionary<Vector2Int, List<Vector3>>();
        private float largest;
        /// <summary>Ingombri di moduli e parchi interi: nessun altro oggetto ci entra.</summary>
        public readonly List<Quad> quads = new List<Quad>();

        public bool IsFree(Vector2 p, float radius)
        {
            foreach (Quad quad in quads)
                if (quad.Distance(p) < radius) return false;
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

    /// <summary>Tutto ciò che serve per riempire un'area, condiviso dalle varie fasi.</summary>
    private sealed class Context
    {
        public OpenSpacePlan plan;
        public OpenSpaceArea area;
        public int areaIndex;
        public List<Vector2> polygon;
        public float surface;
        public OpenSpaceStyle style;
        public int styleIndex;
        public int seed;
        public CityBlockPlane ground;
        public Vector2 axis, normal, center;
        public bool centerInside;
        public float halfPath;
        public readonly List<Segment> paths = new List<Segment>();
        public readonly Occupancy occupancy = new Occupancy();
        public float plaza;
        public System.Func<GameObject, Rect> footprintOf;
        public OpenSpaceAreaReport report;

        public void AddItem(OpenSpaceItem item)
        {
            item.areaIndex = areaIndex;
            plan.items.Add(item);
            report.items++;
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

    /// <param name="footprintOf">
    /// Ingombro in pianta di un prefab (X, Z locali, già con la rotazione e la scala del prefab), per moduli e
    /// parchi interi; un rettangolo vuoto = sconosciuto. Senza, valgono solo gli ingombri scritti nei moduli.
    /// </param>
    public static OpenSpacePlan Plan(IList<OpenSpaceArea> areas, IList<OpenSpaceStyle> styles, int seed,
        System.Func<GameObject, Rect> footprintOf = null)
    {
        var plan = new OpenSpacePlan();
        if (areas == null) return plan;
        for (int i = 0; i < areas.Count; i++)
        {
            OpenSpaceArea area = areas[i];
            var report = new OpenSpaceAreaReport
            {
                areaIndex = i, blockId = area != null ? area.blockId : -1,
                label = area != null ? area.label : null, typeId = area != null ? area.typeId : null
            };
            plan.reports.Add(report);
            if (area == null || area.polygon == null || area.polygon.Count < 3)
            {
                report.notes.Add("Area senza contorno valido.");
                continue;
            }
            List<Vector2> polygon = CityPolygon2D.CounterClockwise(area.polygon);
            CityPolygon2D.RemoveNearDuplicates(polygon);
            report.polygon = polygon;
            if (polygon.Count < 3)
            {
                report.notes.Add("Area degenere.");
                continue;
            }
            float surface = Mathf.Abs(CityPolygon2D.SignedArea(polygon));
            report.surface = surface;
            report.center = Centroid(polygon);
            report.height = area.plane.HasValue ? area.plane.Value.HeightAt(report.center) : area.y;
            int styleIndex = FindStyle(styles, area.typeId, surface);
            if (styleIndex < 0)
            {
                plan.areasWithoutStyle++;
                report.notes.Add("Nessuno stile attivo per il tipo '" + area.typeId + "' (o area sotto la minima).");
                continue;
            }
            OpenSpaceStyle style = styles[styleIndex];
            report.styleName = string.IsNullOrWhiteSpace(style.name) ? "Stile " + styleIndex : style.name;
            int firstSurface = plan.surfaces.Count;
            // Seme stabile dell'area: non dipende dalla posizione nella lista (aggiungere un isolato non rimescola gli altri).
            FillArea(new Context
            {
                plan = plan, area = area, areaIndex = i, polygon = polygon, surface = surface,
                style = style, styleIndex = styleIndex, seed = Combine(seed, area.seed, 0x5EED),
                footprintOf = footprintOf, report = report
            });
            for (int k = firstSurface; k < plan.surfaces.Count; k++) plan.surfaces[k].areaIndex = i;
            plan.areasFilled++;
        }
        return plan;
    }

    /// <summary>
    /// Layout scelto per l'area: -1 = layout implicito dello stile (nessuna variante), -2 = nessuna variante adatta.
    /// </summary>
    private static int PickLayout(OpenSpaceStyle style, float surface, int seed, int salt, bool allowWholeParks)
    {
        if (style.layouts == null || style.layouts.Count == 0) return -1;
        float total = 0f;
        for (int i = 0; i < style.layouts.Count; i++)
            if (Usable(style.layouts[i], surface, allowWholeParks)) total += style.layouts[i].weight;
        if (total <= 0f) return -2;
        float r = Random01(seed, 7, salt) * total;
        int last = -2;
        for (int i = 0; i < style.layouts.Count; i++)
        {
            if (!Usable(style.layouts[i], surface, allowWholeParks)) continue;
            last = i;
            r -= style.layouts[i].weight;
            if (r < 0f) return i;
        }
        return last;
    }

    private static bool Usable(OpenSpaceLayout layout, float surface, bool allowWholeParks)
    {
        return layout != null && layout.enabled && layout.weight > 0f && surface >= layout.minArea
               && (allowWholeParks || !layout.HasWholeParks);
    }

    private static void FillArea(Context c)
    {
        OpenSpaceStyle style = c.style;
        c.ground = (c.area.plane ?? CityBlockPlane.Flat(c.area.y)).Offset(style.groundHeight);

        // Suolo.
        if (!c.area.skipGround)
        {
            var ground = new OpenSpaceSurface { styleIndex = c.styleIndex, kind = OpenSpaceSurfaceKind.Ground };
            foreach (Vector2 p in c.polygon) ground.vertices.Add(new Vector3(p.x, c.ground.HeightAt(p), p.y));
            ground.triangles.AddRange(Triangulate(c.polygon));
            c.plan.surfaces.Add(ground);
        }

        c.axis = LongestEdgeDirection(c.polygon);
        c.normal = CityPolygon2D.LeftNormal(c.axis);
        c.center = Centroid(c.polygon);
        c.centerInside = CityPolygon2D.ContainsPoint(c.polygon, c.center);
        c.halfPath = style.pathWidth * 0.5f;

        // Layout: uno tra le varianti dello stile, scelto dal seme dell'area e dai pesi.
        int layoutIndex = PickLayout(style, c.surface, c.seed, 0, true);
        if (layoutIndex == -2)
        {
            c.report.notes.Add("Nessun layout attivo adatto a " + c.surface.ToString("0") + " m²: uso vialetti e centro dello stile.");
            layoutIndex = -1;
        }
        OpenSpaceLayout layout = layoutIndex >= 0 ? style.layouts[layoutIndex] : style.DefaultLayout();

        bool wholePark = false;
        if (layout.HasWholeParks)
        {
            wholePark = TryWholePark(c, layout, layoutIndex);
            if (!wholePark)
            {
                // Il parco fatto a mano non entra: un altro layout, senza parchi interi.
                int other = PickLayout(style, c.surface, c.seed, 1, false);
                layoutIndex = other >= 0 ? other : -1;
                layout = layoutIndex >= 0 ? style.layouts[layoutIndex] : style.DefaultLayout();
                c.report.notes.Add("Ripiego sul layout '" + layout.name + "'.");
            }
        }
        c.report.layoutName = style.layouts != null && style.layouts.Count > 0 ? layout.name : null;

        if (!wholePark)
        {
            BuildPaths(c, layout);
            PlaceCenterpiece(c, layout, layoutIndex);
        }
        if (layout.border) PlaceBorder(c);
        else if (style.borderPrefabs.Count > 0) c.report.notes.Add("Bordo spento in questo layout.");
        if (!wholePark) PlaceModules(c, layout, layoutIndex);
        if (!wholePark || layout.wholeParkScatter) PlaceScatter(c, layout.scatterDensity);
    }

    // ── Vialetti ─────────────────────────────────────────────────────────────

    private static void BuildPaths(Context c, OpenSpaceLayout layout)
    {
        OpenSpaceStyle style = c.style;
        OpenSpacePathLayout kind = layout.pathLayout;
        if (kind == OpenSpacePathLayout.None) return;
        c.report.pathLayout = PathLabel(kind);
        if (c.surface < style.pathMinArea)
        {
            c.report.notes.Add($"Niente vialetti: area {c.surface:0} m² sotto la minima di {style.pathMinArea:0} m².");
            c.report.pathLayout = null;
            return;
        }
        if (!c.centerInside)
        {
            c.report.notes.Add("Niente vialetti: il centro dell'area cade fuori (forma molto concava).");
            c.report.pathLayout = null;
            return;
        }

        if (kind == OpenSpacePathLayout.Ring)
        {
            if (BuildRing(c)) return;
            c.report.notes.Add("Anello non possibile (area troppo stretta): vialetti a croce.");
            c.report.pathLayout = PathLabel(OpenSpacePathLayout.Cross);
            kind = OpenSpacePathLayout.Cross;
        }

        var directions = new List<Vector2>();
        if (kind == OpenSpacePathLayout.Single) directions.Add(c.axis);
        if (kind == OpenSpacePathLayout.Cross || kind == OpenSpacePathLayout.CrossAndDiagonal)
        {
            directions.Add(c.axis);
            directions.Add(c.normal);
        }
        if (kind == OpenSpacePathLayout.Diagonal || kind == OpenSpacePathLayout.CrossAndDiagonal)
        {
            directions.Add((c.axis + c.normal).normalized);
            directions.Add((c.axis - c.normal).normalized);
        }
        foreach (Vector2 direction in directions)
        {
            if (!ClipLine(c.polygon, c.center, direction, out float t0, out float t1)) continue;
            AddPath(c, c.center + direction * t0, c.center + direction * t1);
        }
    }

    private static void AddPath(Context c, Vector2 a, Vector2 b)
    {
        float length = Vector2.Distance(a, b);
        if (length < c.style.pathWidth * 2f) return;
        var segment = new Segment { a = a, b = b, direction = (b - a) / length, length = length };
        c.paths.Add(segment);
        AddQuad(c.plan, c.styleIndex, segment, c.halfPath, c.ground.Offset(PathLift));
    }

    /// <summary>Anello parallelo al bordo, con due ingressi lungo la normale al lato più lungo.</summary>
    private static bool BuildRing(Context c)
    {
        float inset = Mathf.Clamp(Mathf.Sqrt(c.surface) * 0.15f, c.style.pathWidth * 2f, 14f);
        var distances = new float[c.polygon.Count];
        for (int i = 0; i < distances.Length; i++) distances[i] = inset;
        List<Vector3> ring3 = CityBlockInset.Inset(CityPolygon2D.ToWorld(c.polygon, 0f), distances, c.surface * 0.15f);
        if (ring3 == null || ring3.Count < 3) return false;
        List<Vector2> ring = CityPolygon2D.ToXZ(ring3);
        if (!CityPolygon2D.ContainsPoint(ring, c.center)) return false;

        CityBlockPlane y = c.ground.Offset(PathLift);
        for (int i = 0; i < ring.Count; i++)
        {
            Vector2 a = ring[i], b = ring[(i + 1) % ring.Count];
            float length = Vector2.Distance(a, b);
            if (length < 0.05f) continue;
            var segment = new Segment { a = a, b = b, direction = (b - a) / length, length = length };
            c.paths.Add(segment);
            AddQuad(c.plan, c.styleIndex, segment, c.halfPath, y);
            // Giunti dell'anello: un disco copre lo spigolo tra due tratti.
            AddDisc(c.plan, c.styleIndex, a, c.halfPath, y, 12);
        }
        for (int side = -1; side <= 1; side += 2)
        {
            Vector2 direction = c.normal * side;
            if (!ClipLine(c.polygon, c.center, direction, out _, out float outer)) continue;
            if (!ClipLine(ring, c.center, direction, out _, out float inner)) continue;
            if (outer - inner > c.style.pathWidth) AddPath(c, c.center + direction * inner, c.center + direction * outer);
        }
        return true;
    }

    private static string PathLabel(OpenSpacePathLayout kind)
    {
        switch (kind)
        {
            case OpenSpacePathLayout.Cross: return "a croce";
            case OpenSpacePathLayout.Diagonal: return "diagonali";
            case OpenSpacePathLayout.CrossAndDiagonal: return "a stella";
            case OpenSpacePathLayout.Ring: return "ad anello";
            case OpenSpacePathLayout.Single: return "viale unico";
            default: return null;
        }
    }

    // ── Centro e bordo ───────────────────────────────────────────────────────

    private static void PlaceCenterpiece(Context c, OpenSpaceLayout layout, int layoutIndex)
    {
        OpenSpaceStyle style = c.style;
        bool own = layoutIndex >= 0 && layout.centerpieces.Count > 0;
        int count = own ? layout.centerpieces.Count : style.centerpieces.Count;
        if (count == 0) return;
        if (Random01(c.seed, 8, 0) >= layout.centerpieceChance)
        {
            if (layout.centerpieceChance > 0f) c.report.notes.Add("Centro lasciato a prato (estratto).");
            return;
        }
        if (c.surface < style.centerpieceMinArea)
        {
            c.report.notes.Add($"Niente centro: area sotto i {style.centerpieceMinArea:0} m².");
            return;
        }
        if (!c.centerInside || CityPolygon2D.DistanceToBoundary(c.polygon, c.center) <= style.plazaRadius + 1f
            || NearObstacle(c.area.obstacles, c.center, style.plazaRadius))
        {
            c.report.notes.Add("Niente centro: la piazza non entra al centro dell'area.");
            return;
        }
        c.plaza = style.plazaRadius;
        if (c.plaza > 0.1f) AddDisc(c.plan, c.styleIndex, c.center, c.plaza, c.ground.Offset(PlazaLift), 32);
        c.AddItem(new OpenSpaceItem
        {
            styleIndex = c.styleIndex, role = OpenSpaceItemRole.Centerpiece, layoutIndex = own ? layoutIndex : -1,
            prefabIndex = Pick(count, Random01(c.seed, 1, 0)),
            position = new Vector3(c.center.x, c.ground.HeightAt(c.center) + (c.plaza > 0.1f ? PlazaLift : 0f), c.center.y),
            yaw = Yaw(c.axis), scale = 1f
        });
        c.report.centerpiece = true;
        c.occupancy.Add(c.center, Mathf.Max(1f, c.plaza * 0.5f));
    }

    private static void PlaceBorder(Context c)
    {
        OpenSpaceStyle style = c.style;
        if (style.borderPrefabs.Count == 0) return;
        int index = 0;
        for (int e = 0; e < c.polygon.Count; e++)
        {
            Vector2 p0 = c.polygon[e], p1 = c.polygon[(e + 1) % c.polygon.Count];
            float length = Vector2.Distance(p0, p1);
            if (length < 1e-3f) continue;
            Vector2 direction = (p1 - p0) / length;
            Vector2 inward = CityPolygon2D.LeftNormal(direction);
            for (float s = style.borderSpacing * 0.5f; s <= length - style.borderSpacing * 0.5f + 1e-3f; s += style.borderSpacing)
            {
                index++;
                if (s < style.borderInset || s > length - style.borderInset) continue;
                Vector2 p = p0 + direction * s + inward * style.borderInset;
                if (DistanceToPaths(c.paths, p) < c.halfPath + style.borderGateMargin) continue;
                if (NearObstacle(c.area.obstacles, p, 0.2f)) continue;
                // Il bordo gira attorno a un parco fatto a mano invece di attraversarlo.
                if (!c.occupancy.IsFree(p, 0.2f)) continue;
                c.AddItem(new OpenSpaceItem
                {
                    styleIndex = c.styleIndex, role = OpenSpaceItemRole.Border, layoutIndex = -1,
                    prefabIndex = Pick(style.borderPrefabs.Count, Random01(c.seed, 2, index)),
                    position = new Vector3(p.x, c.ground.HeightAt(p), p.y), yaw = Yaw(-inward), scale = 1f
                });
                c.occupancy.Add(p, 0.4f);
            }
        }
    }

    // ── Asset tuoi: moduli e parchi interi ───────────────────────────────────

    /// <summary>Ingombro locale del prefab: quello scritto nel modulo o, se manca, quello calcolato dall'editor.</summary>
    private static bool Footprint(Context c, GameObject prefab, Vector2 writtenSize, out Rect rect)
    {
        rect = default;
        if (writtenSize.x > 0.01f && writtenSize.y > 0.01f)
        {
            rect = new Rect(-writtenSize * 0.5f, writtenSize);
            return true;
        }
        if (prefab == null || c.footprintOf == null) return false;
        rect = c.footprintOf(prefab);
        return rect.width > 0.01f && rect.height > 0.01f;
    }

    /// <summary>Ingombro in mondo con il centro del rettangolo in <paramref name="center"/>; restituisce il pivot del prefab.</summary>
    private static Quad PlaceRect(Rect local, Vector2 center, float yaw, float margin, out Vector2 pivot)
    {
        Vector2 half = local.size * 0.5f + new Vector2(margin, margin);
        pivot = center - Rotate(local.center, yaw);
        return new Quad
        {
            p0 = center + Rotate(new Vector2(-half.x, -half.y), yaw),
            p1 = center + Rotate(new Vector2(half.x, -half.y), yaw),
            p2 = center + Rotate(new Vector2(half.x, half.y), yaw),
            p3 = center + Rotate(new Vector2(-half.x, half.y), yaw)
        };
    }

    /// <summary>L'ingombro sta dentro l'area senza toccare edifici, vialetti, piazza e altri ingombri.</summary>
    private static bool Fits(Context c, Quad quad, bool avoidPaths)
    {
        for (int i = 0; i < 4; i++)
        {
            Vector2 corner = quad[i];
            if (!CityPolygon2D.ContainsPoint(c.polygon, corner)) return false;
            if (NearObstacle(c.area.obstacles, corner, 0f)) return false;
        }
        foreach (Vector2 p in c.polygon) if (quad.Contains(p)) return false;
        for (int e = 0; e < 4; e++)
        {
            Vector2 a = quad[e], b = quad[(e + 1) % 4];
            for (int i = 0; i < c.polygon.Count; i++)
                if (CityPolygon2D.SegmentsIntersect(a, b, c.polygon[i], c.polygon[(i + 1) % c.polygon.Count])) return false;
        }
        if (c.area.obstacles != null)
            foreach (List<Vector2> obstacle in c.area.obstacles)
            {
                if (obstacle == null) continue;
                foreach (Vector2 p in obstacle) if (quad.Contains(p)) return false;
            }
        if (avoidPaths)
        {
            foreach (Segment path in c.paths)
            {
                if (quad.Distance(path.a) < c.halfPath || quad.Distance(path.b) < c.halfPath) return false;
                for (int e = 0; e < 4; e++)
                {
                    Vector2 a = quad[e], b = quad[(e + 1) % 4];
                    if (CityPolygon2D.SegmentsIntersect(a, b, path.a, path.b)) return false;
                    if (CityPolygon2D.DistanceToSegment(a, path.a, path.b) < c.halfPath) return false;
                }
            }
            if (c.plaza > 0f && quad.Distance(c.center) < c.plaza) return false;
        }
        foreach (Quad other in c.occupancy.quads)
        {
            for (int i = 0; i < 4; i++)
                if (other.Contains(quad[i]) || quad.Contains(other[i])) return false;
            for (int e = 0; e < 4; e++)
            for (int f = 0; f < 4; f++)
                if (CityPolygon2D.SegmentsIntersect(quad[e], quad[(e + 1) % 4], other[f], other[(f + 1) % 4])) return false;
        }
        return true;
    }

    private static bool TryWholePark(Context c, OpenSpaceLayout layout, int layoutIndex)
    {
        var candidates = new List<int>();
        for (int i = 0; i < layout.wholeParks.Count; i++) if (layout.wholeParks[i] != null) candidates.Add(i);
        // Ordine estratto: con più parchi fatti a mano, aree diverse ne mostrano di diversi.
        int start = Pick(candidates.Count, Random01(c.seed, 9, 0));
        Bounds2(c.polygon, out Vector2 min, out Vector2 max);
        string tooBig = null;
        for (int n = 0; n < candidates.Count; n++)
        {
            int prefabIndex = candidates[(start + n) % candidates.Count];
            GameObject prefab = layout.wholeParks[prefabIndex];
            if (!Footprint(c, prefab, Vector2.zero, out Rect local))
            {
                c.report.notes.Add("Parco '" + prefab.name + "': ingombro non calcolabile (nessuna mesh).");
                continue;
            }
            for (int attempt = 0; attempt < WholeParkAttempts; attempt++)
            {
                // Prima il centro dell'area, poi punti a caso.
                Vector2 at = attempt == 0 ? c.center : new Vector2(
                    Mathf.Lerp(min.x, max.x, Random01(c.seed, 10, attempt * 2)),
                    Mathf.Lerp(min.y, max.y, Random01(c.seed, 10, attempt * 2 + 1)));
                for (int turn = 0; turn < 4; turn++)
                {
                    float yaw = Yaw(c.axis) + turn * 90f;
                    Quad quad = PlaceRect(local, at, yaw, 0.5f, out Vector2 pivot);
                    if (!Fits(c, quad, false)) continue;
                    c.AddItem(new OpenSpaceItem
                    {
                        styleIndex = c.styleIndex, role = OpenSpaceItemRole.WholePark, layoutIndex = layoutIndex,
                        prefabIndex = prefabIndex, position = new Vector3(pivot.x, c.ground.HeightAt(pivot), pivot.y),
                        yaw = yaw, scale = 1f
                    });
                    c.occupancy.quads.Add(quad);
                    c.report.wholePark = prefab.name;
                    return true;
                }
            }
            tooBig = prefab.name + $" ({local.width:0}×{local.height:0} m)";
        }
        if (tooBig != null) c.report.notes.Add("Parco intero " + tooBig + ": non entra nell'area.");
        return false;
    }

    private static void PlaceModules(Context c, OpenSpaceLayout layout, int layoutIndex)
    {
        if (layoutIndex < 0) return;
        Bounds2(c.polygon, out Vector2 min, out Vector2 max);
        for (int m = 0; m < layout.modules.Count; m++)
        {
            OpenSpaceModule module = layout.modules[m];
            if (module == null || !module.enabled) continue;
            var prefabs = new List<int>();
            for (int i = 0; i < module.prefabs.Count; i++) if (module.prefabs[i] != null) prefabs.Add(i);
            string name = string.IsNullOrWhiteSpace(module.name) ? "Modulo " + m : module.name;
            if (prefabs.Count == 0)
            {
                c.report.notes.Add($"Modulo '{name}': nessun prefab.");
                continue;
            }
            if (c.surface < module.minArea)
            {
                c.report.notes.Add($"Modulo '{name}': area sotto i {module.minArea:0} m².");
                continue;
            }
            if (Random01(c.seed, 600 + m, 0) >= module.probability)
            {
                c.report.notes.Add($"Modulo '{name}': non estratto in questo parco.");
                continue;
            }
            int high = Mathf.Max(module.minCount, module.maxCount);
            int span = high - module.minCount;
            int wanted = module.minCount + Mathf.Min(span, (int)(Random01(c.seed, 610 + m, 0) * (span + 1)));
            int placed = 0;
            for (int n = 0; n < wanted; n++)
            {
                int prefabIndex = prefabs[Pick(prefabs.Count, Random01(c.seed, 620 + m, n))];
                GameObject prefab = module.prefabs[prefabIndex];
                if (!Footprint(c, prefab, module.footprint, out Rect local))
                {
                    c.report.notes.Add($"Modulo '{name}': ingombro di '{prefab.name}' non calcolabile, scrivilo nel modulo.");
                    break;
                }
                for (int attempt = 0; attempt < ModuleAttempts; attempt++)
                {
                    int salt = n * ModuleAttempts + attempt;
                    var at = new Vector2(
                        Mathf.Lerp(min.x, max.x, Random01(c.seed, 630 + m, salt * 2)),
                        Mathf.Lerp(min.y, max.y, Random01(c.seed, 630 + m, salt * 2 + 1)));
                    // Il davanti guarda il vialetto più vicino, allineato agli assi dell'area.
                    float yaw = FacingYaw(c, at, Random01(c.seed, 640 + m, salt)) + PrefabForwardUtility.Yaw(module.forward);
                    Quad quad = PlaceRect(local, at, yaw, module.margin, out Vector2 pivot);
                    if (!Fits(c, quad, true)) continue;
                    c.AddItem(new OpenSpaceItem
                    {
                        styleIndex = c.styleIndex, role = OpenSpaceItemRole.Module, layoutIndex = layoutIndex,
                        moduleIndex = m, prefabIndex = prefabIndex,
                        position = new Vector3(pivot.x, c.ground.HeightAt(pivot), pivot.y), yaw = yaw, scale = 1f
                    });
                    c.occupancy.quads.Add(quad);
                    placed++;
                    break;
                }
            }
            c.report.modules += placed;
            if (placed < wanted)
                c.report.notes.Add($"Modulo '{name}': {placed} di {wanted} (non entra: spazio libero insufficiente).");
        }
    }

    /// <summary>Rotazione allineata agli assi dell'area che porta +Z verso il vialetto più vicino (a caso senza vialetti).</summary>
    private static float FacingYaw(Context c, Vector2 p, float random01)
    {
        float axisYaw = Yaw(c.axis);
        if (c.paths.Count == 0) return axisYaw + Mathf.Min(3, (int)(random01 * 4f)) * 90f;
        Vector2 nearest = p;
        float best = float.MaxValue;
        foreach (Segment path in c.paths)
        {
            Vector2 q = ClosestOnSegment(p, path.a, path.b);
            float d = (q - p).sqrMagnitude;
            if (d < best) { best = d; nearest = q; }
        }
        Vector2 toward = nearest - p;
        if (toward.sqrMagnitude < 1e-6f) return axisYaw;
        float bestDot = float.MinValue, result = axisYaw;
        for (int k = 0; k < 4; k++)
        {
            float yaw = axisYaw + k * 90f;
            float r = yaw * Mathf.Deg2Rad;
            float dot = Vector2.Dot(new Vector2(Mathf.Sin(r), Mathf.Cos(r)), toward);
            if (dot > bestDot) { bestDot = dot; result = yaw; }
        }
        return result;
    }

    // ── Oggetti sparsi ───────────────────────────────────────────────────────

    private static void PlaceScatter(Context c, float densityScale)
    {
        OpenSpaceStyle style = c.style;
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
                float offset = c.halfPath + scatter.pathOffset;
                for (int s = 0; s < c.paths.Count; s++)
                for (int side = -1; side <= 1; side += 2)
                {
                    Segment segment = c.paths[s];
                    Vector2 sideNormal = CityPolygon2D.LeftNormal(segment.direction) * side;
                    int step = 0;
                    for (float t = scatter.spacing * 0.5f; t < segment.length; t += scatter.spacing, step++)
                    {
                        Vector2 p = segment.a + segment.direction * t + sideNormal * offset;
                        int salt = (s * 2 + (side + 1) / 2) * 4096 + step;
                        if (Random01(c.seed, 100 + k, salt) >= scatter.probability) continue;
                        if (!Accept(c, scatter, p, radius, offset - 0.05f)) continue;
                        AddScatter(c, k, scatter, salt, p, Yaw(-sideNormal));
                        c.occupancy.Add(p, radius);
                    }
                }
            }
            else
            {
                int target = Mathf.RoundToInt(c.surface * scatter.density * densityScale / 1000f * scatter.probability);
                if (target <= 0) continue;
                Bounds2(c.polygon, out Vector2 min, out Vector2 max);
                int placed = 0;
                int attempts = target * 8 + 16;
                for (int n = 0; n < attempts && placed < target; n++)
                {
                    var p = new Vector2(
                        Mathf.Lerp(min.x, max.x, Random01(c.seed, 200 + k, n * 2)),
                        Mathf.Lerp(min.y, max.y, Random01(c.seed, 200 + k, n * 2 + 1)));
                    if (!Accept(c, scatter, p, radius, c.halfPath + scatter.pathClearance)) continue;
                    float yaw = scatter.randomYaw > 0f ? (Random01(c.seed, 300 + k, n) * 2f - 1f) * scatter.randomYaw : 0f;
                    AddScatter(c, k, scatter, n, p, yaw);
                    c.occupancy.Add(p, radius);
                    placed++;
                }
            }
        }
    }

    private static bool Accept(Context c, OpenSpaceScatter scatter, Vector2 p, float radius, float pathDistance)
    {
        if (!CityPolygon2D.ContainsPoint(c.polygon, p)) return false;
        if (CityPolygon2D.DistanceToBoundary(c.polygon, p) < scatter.edgeClearance) return false;
        if (c.paths.Count > 0 && DistanceToPaths(c.paths, p) < pathDistance) return false;
        if (c.plaza > 0f && Vector2.Distance(p, c.center) < c.plaza + scatter.pathClearance) return false;
        if (NearObstacle(c.area.obstacles, p, scatter.obstacleClearance)) return false;
        return c.occupancy.IsFree(p, radius);
    }

    private static void AddScatter(Context c, int scatterIndex, OpenSpaceScatter scatter, int salt, Vector2 p, float yaw)
    {
        float scale = Mathf.Lerp(scatter.scaleRange.x, scatter.scaleRange.y, Random01(c.seed, 400 + scatterIndex, salt));
        c.AddItem(new OpenSpaceItem
        {
            styleIndex = c.styleIndex, role = OpenSpaceItemRole.Scatter, scatterIndex = scatterIndex, layoutIndex = -1,
            prefabIndex = Pick(scatter.prefabs.Count, Random01(c.seed, 500 + scatterIndex, salt)),
            position = new Vector3(p.x, c.ground.HeightAt(p), p.y), yaw = yaw + PrefabForwardUtility.Yaw(scatter.forward), scale = scale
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

    private static void AddDisc(OpenSpacePlan plan, int styleIndex, Vector2 center, float radius, CityBlockPlane y, int segments)
    {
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

    private static Vector2 ClosestOnSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.sqrMagnitude > 1e-9f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return a + ab * t;
    }

    /// <summary>Ruota un vettore XZ come <c>Quaternion.Euler(0, yaw, 0)</c>.</summary>
    private static Vector2 Rotate(Vector2 v, float yawDegrees)
    {
        float r = yawDegrees * Mathf.Deg2Rad, cs = Mathf.Cos(r), sn = Mathf.Sin(r);
        return new Vector2(v.x * cs + v.y * sn, -v.x * sn + v.y * cs);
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
