using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Generation
{
public enum ModularPieceRole
{
    GroundFloor,
    Entrance,
    Facade,
    Parapet,
    RoofTile,
    RoofProp
}

/// <summary>Un pezzo da istanziare, nel sistema locale dell'edificio.</summary>
public struct ModularPiecePlacement
{
    public ModularPieceRole role;
    /// <summary>Indice nella lista del ruolo nello stile (per GroundFloor ricaduto su Facade: lista facade).</summary>
    public int pieceIndex;
    /// <summary>True se il pezzo viene dalla lista facade anche se il ruolo è GroundFloor.</summary>
    public bool fromFacadeList;
    public Vector3 localPosition;
    public float localYaw;
}

/// <summary>Griglia del kit: larghezza del modulo e altezze dei piani.</summary>
public struct ModularGrid
{
    public float moduleWidth;
    public float groundFloorHeight;
    public float floorHeight;

    public static ModularGrid From(ModularBuildingKit kit)
    {
        return new ModularGrid
        {
            moduleWidth = Mathf.Max(0.5f, kit.moduleWidth),
            groundFloorHeight = Mathf.Max(1f, kit.groundFloorHeight),
            floorHeight = Mathf.Max(1f, kit.floorHeight)
        };
    }

    public float FloorBase(int floor) => floor <= 0 ? 0f : groundFloorHeight + (floor - 1) * floorHeight;
    public float FloorHeight(int floor) => floor <= 0 ? groundFloorHeight : floorHeight;
}

public sealed class ModularBuildingPlan
{
    public readonly List<ModularPiecePlacement> pieces = new List<ModularPiecePlacement>();
    public int styleIndex = -1;
    public int floors;
    public int modulesX;
    public int modulesZ;
    /// <summary>Quota del tetto più alto (parapetti esclusi).</summary>
    public float height;
    public float width;
    public float depth;
}

/// <summary>
/// Composizione di un edificio modulare. Sistema locale: origine al centro dell'impronta,
/// a terra; il fronte su strada è il lato -Z; larghezza lungo X.
/// <para>
/// I piani sono 1 + round((altezza obiettivo − piano terra) / interpiano), entro i limiti dello
/// stile. Ogni piano ha un anello di moduli di facciata sul perimetro della sua sagoma; i
/// gradoni (<see cref="ModularSetback"/>) restringono la sagoma oltre una quota e la parte
/// scoperta del piano sottostante diventa terrazza con tegole e parapetti. Ogni edificio usa un
/// modulo di facciata principale, con variazioni per colonna. I pezzi possono occupare più moduli in
/// larghezza e (le facciate) più piani: ogni fila si riempie con i pezzi che entrano nello spazio libero e,
/// se nessun pezzo occupa un solo modulo o un solo piano, impronta e piani si arrotondano a multipli del
/// pezzo più piccolo. Deterministico per seme.
/// </para>
/// </summary>
public static class ModularBuildingPlanner
{
    private struct Rect
    {
        public int x0, x1, z0, z1;
        public bool Contains(int x, int z) => x >= x0 && x < x1 && z >= z0 && z < z1;
    }

    /// <summary>Stile adatto all'altezza (pesato); se nessuno la copre, quello con l'intervallo più vicino.</summary>
    public static int PickStyle(IList<ModularBuildingStyle> styles, float targetHeight, int seed)
    {
        if (styles == null || styles.Count == 0) return -1;
        float total = 0f;
        for (int i = 0; i < styles.Count; i++)
            if (styles[i] != null && InRange(styles[i], targetHeight)) total += Mathf.Max(0f, styles[i].weight);
        if (total > 0f)
        {
            float r = Random01(Hash(seed, 11, 0, 0), 1) * total;
            int last = -1;
            for (int i = 0; i < styles.Count; i++)
            {
                if (styles[i] == null || !InRange(styles[i], targetHeight) || styles[i].weight <= 0f) continue;
                last = i;
                r -= styles[i].weight;
                if (r < 0f) return i;
            }
            return last;
        }

        int best = -1;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < styles.Count; i++)
        {
            if (styles[i] == null) continue;
            float distance = Mathf.Max(styles[i].heightRange.x - targetHeight, targetHeight - styles[i].heightRange.y);
            if (distance < bestDistance) { bestDistance = distance; best = i; }
        }
        return best;
    }

    /// <summary>
    /// Altezza massima di un edificio del kit su un'impronta di <paramref name="modulesX"/> × <paramref name="modulesZ"/>
    /// moduli: <see cref="ModularBuildingKit.maxSlenderness"/> volte il lato corto (infinita se il limite è 0).
    /// </summary>
    public static float MaxHeightFor(ModularBuildingKit kit, int modulesX, int modulesZ)
    {
        if (kit == null || kit.maxSlenderness <= 0f || modulesX < 1 || modulesZ < 1) return float.MaxValue;
        return kit.maxSlenderness * Mathf.Min(modulesX, modulesZ) * Mathf.Max(0.5f, kit.moduleWidth);
    }

    public static int FloorsFor(ModularGrid grid, ModularBuildingStyle style, float targetHeight)
    {
        int floors = 1 + Mathf.Max(0, Mathf.RoundToInt((targetHeight - grid.groundFloorHeight) / grid.floorHeight));
        int min = style != null ? Mathf.Max(1, style.minFloors) : 1;
        int max = style != null ? Mathf.Max(min, style.maxFloors) : 200;
        return Mathf.Clamp(floors, min, max);
    }

    /// <summary>
    /// Passo della griglia richiesto dai pezzi: se nessun pezzo occupa un solo modulo (o un solo piano), le misure
    /// dell'edificio si arrotondano a multipli del pezzo più piccolo, così le facciate si chiudono senza buchi.
    /// </summary>
    public static int ModuleStep(ModularBuildingStyle style)
    {
        if (style == null) return 1;
        int step = MinModules(style.facade);
        int ground = MinModules(style.groundFloor);
        if (ground > 0) step = step > 0 ? Mathf.Max(step, ground) : ground;
        return Mathf.Max(1, step);
    }

    public static int FloorStep(ModularBuildingStyle style)
    {
        if (style == null || style.facade == null) return 1;
        int min = int.MaxValue;
        foreach (ModularPiece piece in style.facade)
            if (piece != null && piece.weight > 0f) min = Mathf.Min(min, piece.Floors);
        return min == int.MaxValue ? 1 : min;
    }

    private static int MinModules(List<ModularPiece> pieces)
    {
        if (pieces == null) return 0;
        int min = int.MaxValue;
        foreach (ModularPiece piece in pieces)
            if (piece != null && piece.weight > 0f) min = Mathf.Min(min, piece.Modules);
        return min == int.MaxValue ? 0 : min;
    }

    public static ModularBuildingPlan Plan(ModularGrid grid, ModularBuildingStyle style,
        int modulesX, int modulesZ, float targetHeight, int seed)
    {
        var plan = new ModularBuildingPlan();
        if (style == null || modulesX < 1 || modulesZ < 1) return plan;

        // Pezzi larghi più moduli: impronta a multipli del pezzo più stretto (l'edificio resta centrato nel lotto).
        int step = ModuleStep(style);
        if (step > 1)
        {
            if (modulesX < step || modulesZ < step) return plan;
            modulesX -= modulesX % step;
            modulesZ -= modulesZ % step;
        }

        float m = grid.moduleWidth;
        plan.modulesX = modulesX;
        plan.modulesZ = modulesZ;
        plan.width = modulesX * m;
        plan.depth = modulesZ * m;
        plan.floors = FloorsFor(grid, style, targetHeight);
        int floorStep = FloorStep(style);
        if (floorStep > 1 && plan.floors > 1)
        {
            int upper = plan.floors - 1;
            upper = Mathf.Max(floorStep, upper - upper % floorStep);
            plan.floors = 1 + upper;
        }

        var rects = new Rect[plan.floors];
        for (int k = 0; k < plan.floors; k++) rects[k] = Footprint(grid, style, modulesX, modulesZ, k, step);

        uint buildingHash = Hash(seed, 1, modulesX, modulesZ);
        int mainFacade = PickPiece(style.facade, Random01(buildingHash, 1));

        // Celle di facciata già occupate da un pezzo alto più piani: [lato][piano][colonna].
        var covered = new bool[4][,];
        for (int s = 0; s < 4; s++) covered[s] = new bool[plan.floors, s < 2 ? modulesX : modulesZ];

        for (int k = 0; k < plan.floors; k++)
        {
            Rect r = rects[k];
            float y = grid.FloorBase(k);
            bool ground = k == 0;

            // Piani sopra con la stessa sagoma: quanti piani può occupare un pezzo che parte da qui.
            int sameShape = 1;
            while (!ground && k + sameShape < plan.floors && rects[k + sameShape].Equals(r)) sameShape++;

            // Fronte (-Z), retro (+Z), sinistra (-X), destra (+X).
            var walls = new WallRow { plan = plan, style = style, grid = grid, ground = ground, mainFacade = mainFacade, seed = seed,
                floor = k, maxFloors = ground ? 1 : sameShape, y = y };
            walls.Fill(0, covered[0], r.x0, r.x1, -plan.depth * 0.5f + r.z0 * m, 180f, true, ground);
            walls.Fill(1, covered[1], r.x0, r.x1, -plan.depth * 0.5f + r.z1 * m, 0f, true, false);
            walls.Fill(2, covered[2], r.z0, r.z1, -plan.width * 0.5f + r.x0 * m, -90f, false, false);
            walls.Fill(3, covered[3], r.z0, r.z1, -plan.width * 0.5f + r.x1 * m, 90f, false, false);

            // Tetti: celle della sagoma non coperte dal piano superiore.
            bool top = k == plan.floors - 1;
            float roofY = y + grid.FloorHeight(k);
            var edges = new List<Vector3Int>(); // (lato, colonna lungo il bordo, fila)
            for (int i = r.x0; i < r.x1; i++)
            for (int j = r.z0; j < r.z1; j++)
            {
                if (!top && rects[k + 1].Contains(i, j)) continue;
                float cx = CellX(grid, modulesX, i), cz = CellZ(grid, modulesZ, j);
                uint cellHash = Hash(seed, 2, k * 4096 + i, j);
                int tile = PickPiece(style.roofTiles, Random01(cellHash, 1));
                if (tile >= 0) Add(plan, ModularPieceRole.RoofTile, tile, new Vector3(cx, roofY, cz), 0f);

                if (!r.Contains(i, j - 1)) edges.Add(new Vector3Int(0, i, j));
                if (!r.Contains(i, j + 1)) edges.Add(new Vector3Int(1, i, j));
                if (!r.Contains(i - 1, j)) edges.Add(new Vector3Int(2, j, i));
                if (!r.Contains(i + 1, j)) edges.Add(new Vector3Int(3, j, i));

                if (style.roofProps.Count > 0 && Random01(cellHash, 5) < style.roofPropDensity)
                {
                    int prop = PickPiece(style.roofProps, Random01(cellHash, 6));
                    if (prop >= 0)
                        Add(plan, ModularPieceRole.RoofProp, prop, new Vector3(cx, roofY, cz),
                            Mathf.Floor(Random01(cellHash, 7) * 4f) * 90f);
                }
            }
            AddParapets(plan, style, grid, seed, k, roofY, edges);
            if (top) plan.height = roofY;
        }
        return plan;
    }

    private static Rect Footprint(ModularGrid grid, ModularBuildingStyle style, int nx, int nz, int floor, int step)
    {
        float baseY = grid.FloorBase(floor);
        int inset = 0;
        if (style.setbacks != null)
            foreach (ModularSetback setback in style.setbacks)
                if (setback != null && baseY >= setback.aboveHeight - 1e-3f)
                    inset = Mathf.Max(inset, setback.insetModules);
        // Con pezzi larghi più moduli il rientro resta un multiplo del passo, e la sagoma almeno un passo per lato.
        int maxInset = Mathf.Max(0, Mathf.Min((nx - step) / 2, (nz - step) / 2));
        inset = Mathf.Max(0, Mathf.Min(inset, maxInset));
        if (step > 1) inset -= inset % step;
        return new Rect { x0 = inset, x1 = nx - inset, z0 = inset, z1 = nz - inset };
    }

    /// <summary>Riempie una fila di facciata con pezzi che occupano uno o più moduli (e uno o più piani).</summary>
    private struct WallRow
    {
        public ModularBuildingPlan plan;
        public ModularBuildingStyle style;
        public ModularGrid grid;
        public bool ground;
        public int mainFacade;
        public int seed;
        public int floor;
        public int maxFloors;
        public float y;

        public void Fill(int side, bool[,] covered, int from, int to, float line, float yaw, bool alongX, bool front)
        {
            int count = alongX ? plan.modulesX : plan.modulesZ;
            if (front && ground && style.entrances.Count > 0)
            {
                // Ingresso al centro del fronte, allineato al passo così i lati si chiudono.
                int door = PickPiece(style.entrances, Random01(Hash(seed, 3, side, (from + to - 1) / 2), 1));
                if (door >= 0)
                {
                    int width = Mathf.Min(style.entrances[door].Modules, to - from);
                    int step = Mathf.Max(1, ModuleStep(style));
                    int start = from + (to - from - width) / 2;
                    if (step > 1) start = from + ((start - from) / step) * step;
                    Place(ModularPieceRole.Entrance, door, false, side, covered, start, width, 1, count, line, yaw, alongX);
                }
            }

            for (int c = from; c < to; c++)
            {
                if (covered[floor, c]) continue;
                int run = 0;
                while (c + run < to && !covered[floor, c + run]) run++;
                uint columnHash = Hash(seed, 3, side, c);

                List<ModularPiece> list;
                ModularPieceRole role;
                bool fromFacade = false;
                int preferred;
                if (ground && style.groundFloor.Count > 0)
                {
                    list = style.groundFloor;
                    role = ModularPieceRole.GroundFloor;
                    preferred = PickPiece(list, Random01(columnHash, 2));
                }
                else
                {
                    list = style.facade;
                    role = ground ? ModularPieceRole.GroundFloor : ModularPieceRole.Facade;
                    fromFacade = true;
                    preferred = mainFacade;
                    if (list.Count > 1 && Random01(columnHash, 3) < style.facadeVariation)
                        preferred = PickPiece(list, Random01(columnHash, 4));
                }

                int piece = Fit(list, preferred, run, maxFloors, Random01(columnHash, 8));
                if (piece < 0) continue;
                int modules = Mathf.Min(list[piece].Modules, run);
                int floors = Mathf.Min(list[piece].Floors, maxFloors);
                Place(role, piece, fromFacade, side, covered, c, modules, floors, count, line, yaw, alongX);
                c += modules - 1;
            }
        }

        private void Place(ModularPieceRole role, int piece, bool fromFacade, int side, bool[,] covered, int start, int modules,
            int floors, int count, float line, float yaw, bool alongX)
        {
            for (int f = 0; f < floors && floor + f < covered.GetLength(0); f++)
            for (int c = start; c < start + modules && c < covered.GetLength(1); c++)
                covered[floor + f, c] = true;
            float center = alongX
                ? (CellX(grid, count, start) + CellX(grid, count, start + modules - 1)) * 0.5f
                : (CellZ(grid, count, start) + CellZ(grid, count, start + modules - 1)) * 0.5f;
            Vector3 position = alongX ? new Vector3(center, y, line) : new Vector3(line, y, center);
            plan.pieces.Add(new ModularPiecePlacement
            {
                role = role, fromFacadeList = fromFacade, pieceIndex = piece, localPosition = position, localYaw = yaw
            });
        }
    }

    /// <summary>
    /// Il pezzo preferito se entra nello spazio (moduli liberi e piani disponibili); altrimenti uno a caso tra
    /// quelli che entrano; se nessuno entra, il più piccolo.
    /// </summary>
    private static int Fit(List<ModularPiece> pieces, int preferred, int freeModules, int freeFloors, float random01)
    {
        if (pieces == null || pieces.Count == 0) return -1;
        bool Fits(int i) => pieces[i] != null && pieces[i].weight > 0f && pieces[i].Modules <= freeModules && pieces[i].Floors <= freeFloors;
        if (preferred >= 0 && preferred < pieces.Count && Fits(preferred)) return preferred;

        float total = 0f;
        for (int i = 0; i < pieces.Count; i++) if (Fits(i)) total += pieces[i].weight;
        if (total > 0f)
        {
            float r = random01 * total;
            int last = -1;
            for (int i = 0; i < pieces.Count; i++)
            {
                if (!Fits(i)) continue;
                last = i;
                r -= pieces[i].weight;
                if (r < 0f) return i;
            }
            return last;
        }

        int smallest = -1;
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i] == null || pieces[i].weight <= 0f) continue;
            if (smallest < 0 || pieces[i].Modules * pieces[i].Floors < pieces[smallest].Modules * pieces[smallest].Floors) smallest = i;
        }
        return smallest;
    }

    /// <summary>Parapetti lungo i bordi del tetto: tratti consecutivi riempiti con pezzi di uno o più moduli.</summary>
    private static void AddParapets(ModularBuildingPlan plan, ModularBuildingStyle style, ModularGrid grid, int seed, int floor,
        float roofY, List<Vector3Int> edges)
    {
        if (style.parapets.Count == 0 || edges.Count == 0) return;
        // Ordina per lato, fila, colonna: i tratti consecutivi diventano contigui.
        edges.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.z != b.z ? a.z.CompareTo(b.z) : a.y.CompareTo(b.y));
        float m = grid.moduleWidth;
        for (int e = 0; e < edges.Count;)
        {
            int run = 1;
            while (e + run < edges.Count && edges[e + run].x == edges[e].x && edges[e + run].z == edges[e].z &&
                   edges[e + run].y == edges[e].y + run) run++;
            int side = edges[e].x, row = edges[e].z;
            for (int done = 0; done < run;)
            {
                int column = edges[e].y + done;
                uint cellHash = side < 2 ? Hash(seed, 2, floor * 4096 + column, row) : Hash(seed, 2, floor * 4096 + row, column);
                int preferred = PickPiece(style.parapets, Random01(cellHash, 10 + side));
                int piece = Fit(style.parapets, preferred, run - done, 1, Random01(cellHash, 14));
                if (piece < 0) break;
                int modules = Mathf.Min(style.parapets[piece].Modules, run - done);
                float along = side < 2
                    ? (CellX(grid, plan.modulesX, column) + CellX(grid, plan.modulesX, column + modules - 1)) * 0.5f
                    : (CellZ(grid, plan.modulesZ, column) + CellZ(grid, plan.modulesZ, column + modules - 1)) * 0.5f;
                Vector3 position;
                float yaw;
                switch (side)
                {
                    case 0: position = new Vector3(along, roofY, CellZ(grid, plan.modulesZ, row) - m * 0.5f); yaw = 180f; break;
                    case 1: position = new Vector3(along, roofY, CellZ(grid, plan.modulesZ, row) + m * 0.5f); yaw = 0f; break;
                    case 2: position = new Vector3(CellX(grid, plan.modulesX, row) - m * 0.5f, roofY, along); yaw = -90f; break;
                    default: position = new Vector3(CellX(grid, plan.modulesX, row) + m * 0.5f, roofY, along); yaw = 90f; break;
                }
                Add(plan, ModularPieceRole.Parapet, piece, position, yaw);
                done += modules;
            }
            e += run;
        }
    }

    private static void Add(ModularBuildingPlan plan, ModularPieceRole role, int index, Vector3 position, float yaw)
    {
        plan.pieces.Add(new ModularPiecePlacement
        {
            role = role, pieceIndex = index, localPosition = position, localYaw = yaw
        });
    }

    /// <summary>Lista dei pezzi dello stile per un posizionamento.</summary>
    public static List<ModularPiece> ListFor(ModularBuildingStyle style, ModularPiecePlacement placement)
    {
        if (placement.fromFacadeList) return style.facade;
        switch (placement.role)
        {
            case ModularPieceRole.GroundFloor: return style.groundFloor;
            case ModularPieceRole.Entrance: return style.entrances;
            case ModularPieceRole.Parapet: return style.parapets;
            case ModularPieceRole.RoofTile: return style.roofTiles;
            case ModularPieceRole.RoofProp: return style.roofProps;
            default: return style.facade;
        }
    }

    private static bool InRange(ModularBuildingStyle style, float height)
    {
        return height >= style.heightRange.x - 1e-3f && height <= style.heightRange.y + 1e-3f;
    }

    private static float CellX(ModularGrid grid, int nx, int i) => (i + 0.5f - nx * 0.5f) * grid.moduleWidth;
    private static float CellZ(ModularGrid grid, int nz, int j) => (j + 0.5f - nz * 0.5f) * grid.moduleWidth;

    /// <summary>Scelta pesata; -1 se la lista è vuota o tutti i pesi sono nulli.</summary>
    private static int PickPiece(List<ModularPiece> pieces, float random01)
    {
        if (pieces == null || pieces.Count == 0) return -1;
        float total = 0f;
        for (int i = 0; i < pieces.Count; i++) if (pieces[i] != null) total += Mathf.Max(0f, pieces[i].weight);
        if (total <= 0f) return -1;
        float r = random01 * total;
        int last = -1;
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i] == null || pieces[i].weight <= 0f) continue;
            last = i;
            r -= pieces[i].weight;
            if (r < 0f) return i;
        }
        return last;
    }

    private static uint Hash(int seed, int salt, int a, int b)
    {
        unchecked
        {
            uint h = 2166136261u;
            h = (h ^ (uint)seed) * 16777619u;
            h = (h ^ (uint)salt) * 16777619u;
            h = (h ^ (uint)a) * 16777619u;
            h = (h ^ (uint)b) * 16777619u;
            return h;
        }
    }

    private static float Random01(uint hash, int salt)
    {
        unchecked
        {
            uint x = hash ^ ((uint)salt * 0x9E3779B9u);
            x ^= x >> 16; x *= 0x7FEB352Du;
            x ^= x >> 15; x *= 0x846CA68Bu;
            x ^= x >> 16;
            return (x & 0x00FFFFFFu) / 16777216f;
        }
    }
}
}
