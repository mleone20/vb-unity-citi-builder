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
/// modulo di facciata principale, con variazioni per colonna. Deterministico per seme.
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

    public static int FloorsFor(ModularGrid grid, ModularBuildingStyle style, float targetHeight)
    {
        int floors = 1 + Mathf.Max(0, Mathf.RoundToInt((targetHeight - grid.groundFloorHeight) / grid.floorHeight));
        int min = style != null ? Mathf.Max(1, style.minFloors) : 1;
        int max = style != null ? Mathf.Max(min, style.maxFloors) : 200;
        return Mathf.Clamp(floors, min, max);
    }

    public static ModularBuildingPlan Plan(ModularGrid grid, ModularBuildingStyle style,
        int modulesX, int modulesZ, float targetHeight, int seed)
    {
        var plan = new ModularBuildingPlan();
        if (style == null || modulesX < 1 || modulesZ < 1) return plan;

        float m = grid.moduleWidth;
        plan.modulesX = modulesX;
        plan.modulesZ = modulesZ;
        plan.width = modulesX * m;
        plan.depth = modulesZ * m;
        plan.floors = FloorsFor(grid, style, targetHeight);

        var rects = new Rect[plan.floors];
        for (int k = 0; k < plan.floors; k++) rects[k] = Footprint(grid, style, modulesX, modulesZ, k);

        uint buildingHash = Hash(seed, 1, modulesX, modulesZ);
        int mainFacade = PickPiece(style.facade, Random01(buildingHash, 1));

        for (int k = 0; k < plan.floors; k++)
        {
            Rect r = rects[k];
            float y = grid.FloorBase(k);
            bool ground = k == 0;
            int entranceColumn = (r.x0 + r.x1 - 1) / 2;

            // Fronte (-Z), retro (+Z), sinistra (-X), destra (+X).
            for (int i = r.x0; i < r.x1; i++)
            {
                AddWall(plan, style, grid, ground, mainFacade, seed, 0, i, CellX(grid, modulesX, i), y,
                    -plan.depth * 0.5f + r.z0 * m, 180f, true, ground && i == entranceColumn);
                AddWall(plan, style, grid, ground, mainFacade, seed, 1, i, CellX(grid, modulesX, i), y,
                    -plan.depth * 0.5f + r.z1 * m, 0f, true, false);
            }
            for (int j = r.z0; j < r.z1; j++)
            {
                AddWall(plan, style, grid, ground, mainFacade, seed, 2, j, -plan.width * 0.5f + r.x0 * m, y,
                    CellZ(grid, modulesZ, j), -90f, false, false);
                AddWall(plan, style, grid, ground, mainFacade, seed, 3, j, -plan.width * 0.5f + r.x1 * m, y,
                    CellZ(grid, modulesZ, j), 90f, false, false);
            }

            // Tetti: celle della sagoma non coperte dal piano superiore.
            bool top = k == plan.floors - 1;
            float roofY = y + grid.FloorHeight(k);
            for (int i = r.x0; i < r.x1; i++)
            for (int j = r.z0; j < r.z1; j++)
            {
                if (!top && rects[k + 1].Contains(i, j)) continue;
                float cx = CellX(grid, modulesX, i), cz = CellZ(grid, modulesZ, j);
                uint cellHash = Hash(seed, 2, k * 4096 + i, j);
                int tile = PickPiece(style.roofTiles, Random01(cellHash, 1));
                if (tile >= 0) Add(plan, ModularPieceRole.RoofTile, tile, new Vector3(cx, roofY, cz), 0f);

                if (!r.Contains(i, j - 1)) AddParapet(plan, style, cellHash, 0, new Vector3(cx, roofY, cz - m * 0.5f), 180f);
                if (!r.Contains(i, j + 1)) AddParapet(plan, style, cellHash, 1, new Vector3(cx, roofY, cz + m * 0.5f), 0f);
                if (!r.Contains(i - 1, j)) AddParapet(plan, style, cellHash, 2, new Vector3(cx - m * 0.5f, roofY, cz), -90f);
                if (!r.Contains(i + 1, j)) AddParapet(plan, style, cellHash, 3, new Vector3(cx + m * 0.5f, roofY, cz), 90f);

                if (style.roofProps.Count > 0 && Random01(cellHash, 5) < style.roofPropDensity)
                {
                    int prop = PickPiece(style.roofProps, Random01(cellHash, 6));
                    if (prop >= 0)
                        Add(plan, ModularPieceRole.RoofProp, prop, new Vector3(cx, roofY, cz),
                            Mathf.Floor(Random01(cellHash, 7) * 4f) * 90f);
                }
            }
            if (top) plan.height = roofY;
        }
        return plan;
    }

    private static Rect Footprint(ModularGrid grid, ModularBuildingStyle style, int nx, int nz, int floor)
    {
        float baseY = grid.FloorBase(floor);
        int inset = 0;
        if (style.setbacks != null)
            foreach (ModularSetback setback in style.setbacks)
                if (setback != null && baseY >= setback.aboveHeight - 1e-3f)
                    inset = Mathf.Max(inset, setback.insetModules);
        inset = Mathf.Max(0, Mathf.Min(inset, Mathf.Min((nx - 1) / 2, (nz - 1) / 2)));
        return new Rect { x0 = inset, x1 = nx - inset, z0 = inset, z1 = nz - inset };
    }

    private static void AddWall(ModularBuildingPlan plan, ModularBuildingStyle style, ModularGrid grid, bool ground,
        int mainFacade, int seed, int side, int column, float x, float y, float z, float yaw, bool alongX, bool entrance)
    {
        Vector3 position = new Vector3(x, y, z);
        uint columnHash = Hash(seed, 3, side, column);
        if (ground)
        {
            if (entrance && side == 0 && style.entrances.Count > 0)
            {
                int door = PickPiece(style.entrances, Random01(columnHash, 1));
                if (door >= 0) { Add(plan, ModularPieceRole.Entrance, door, position, yaw); return; }
            }
            if (style.groundFloor.Count > 0)
            {
                int shop = PickPiece(style.groundFloor, Random01(columnHash, 2));
                if (shop >= 0) { Add(plan, ModularPieceRole.GroundFloor, shop, position, yaw); return; }
            }
        }

        int piece = mainFacade;
        if (style.facade.Count > 1 && Random01(columnHash, 3) < style.facadeVariation)
            piece = PickPiece(style.facade, Random01(columnHash, 4));
        if (piece >= 0)
        {
            plan.pieces.Add(new ModularPiecePlacement
            {
                role = ground ? ModularPieceRole.GroundFloor : ModularPieceRole.Facade,
                fromFacadeList = true, pieceIndex = piece, localPosition = position, localYaw = yaw
            });
        }
    }

    private static void AddParapet(ModularBuildingPlan plan, ModularBuildingStyle style, uint cellHash, int side,
        Vector3 position, float yaw)
    {
        int piece = PickPiece(style.parapets, Random01(cellHash, 10 + side));
        if (piece >= 0) Add(plan, ModularPieceRole.Parapet, piece, position, yaw);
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
