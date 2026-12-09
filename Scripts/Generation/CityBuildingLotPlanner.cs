using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Plugins;

namespace BSCCityBuilder.Generation
{
/// <summary>
/// Lotti di una zona con <see cref="ZoneBuildingRule"/>: suddivide l'area edificabile in particelle
/// dimensionate sulla zona e per ognuna sceglie la fonte dell'edificio in proporzione ai pesi
/// (geometria procedurale, kit modulari, prefab interi). L'impronta procedurale è il rettangolo più
/// grande che entra nella particella dopo arretramento dal fronte, distacchi laterali e spazio sul retro.
/// I piani seguono l'altezza obiettivo del lotto entro i limiti della zona. Non dipende dall'Editor.
/// </summary>
public static class CityBuildingLotPlanner
{
    /// <summary>Distacco minimo tra edifici "in cortina": evita che lotti adiacenti risultino sovrapposti.</summary>
    public const float MinimumSideGap = 0.1f;
    /// <summary>Altezza massima rispetto al lato corto dell'impronta (niente torri ad ago).</summary>
    public const float MaxSlenderness = 6f;
    public const string CourtyardTypeId = "courtyard";
    public const string VacantTypeId = "vacant";

    public static CityBuildingRules RulesFor(CityData data)
    {
        CityStyle style = data != null ? data.GetPalette() as CityStyle : null;
        return style != null ? style.buildingRules : null;
    }

    /// <summary>Regola attiva per la zona nello stile della città, oppure null.</summary>
    public static ZoneBuildingRule ActiveRule(CityData data, ZoneType zone)
    {
        CityBuildingRules rules = RulesFor(data);
        return rules != null ? rules.RuleFor(zone) : null;
    }

    public static CityLotSubdivisionSettings SubdivisionFor(ZoneBuildingRule rule)
    {
        return new CityLotSubdivisionSettings
        {
            lotWidth = Mathf.Max(4f, rule.parcelWidth),
            lotDepth = Mathf.Max(4f, rule.parcelDepth),
            widthTolerance = Mathf.Max(1.05f, rule.widthTolerance),
            depthTolerance = 1.5f,
            splitJitter = 0.15f,
            minimumFill = 0.6f,
            minimumParcelArea = Mathf.Max(4f, rule.minWidth * rule.minDepth * 0.5f)
        };
    }

    /// <summary>Particelle, lotti e aree libere del blocco del contesto.</summary>
    public static void Apply(BlockLayoutOperationContext context, ZoneBuildingRule rule)
    {
        if (context == null || context.block == null || context.cityData == null || rule == null) return;
        if (context.buildableArea == null || context.buildableArea.Count < 3) return;

        float y = context.block.GetCenter().y;
        CityLotSubdivisionSettings settings = SubdivisionFor(rule);
        List<CityLotParcel> parcels = CityLotSubdivider.Subdivide(CityPolygon2D.ToXZ(context.buildableArea), settings, context.seed);
        List<CityLotCandidate> candidates = rule.prefabWeight > 0f
            ? CityLotGenerator.CollectCandidates(context.zoneType)
            : new List<CityLotCandidate>();
        CityHeightEvaluator heights = CityHeightEvaluator.ForBlock(context.cityData, context.block);
        float zoneHeight = context.cityData.GetZoneHeight(context.zoneType);

        var lots = new List<CityLot>();
        var areas = new List<CityBlockLayoutArea>();
        for (int i = 0; i < parcels.Count; i++)
        {
            CityLotParcel parcel = parcels[i];
            if (!parcel.hasFrontage)
            {
                areas.Add(Area(CourtyardTypeId, "Cortile", parcel.polygon, y));
                continue;
            }
            CityLot lot = BuildLot(context, rule, parcel, i, y, candidates, settings, zoneHeight, heights);
            if (lot != null) lots.Add(lot);
            else areas.Add(Area(VacantTypeId, "Lotto libero", parcel.polygon, y));
        }
        CityLotGenerator.AppendNonOverlappingLots(context, lots);
        context.reservedAreas.AddRange(areas);
    }

    private static CityLot BuildLot(BlockLayoutOperationContext context, ZoneBuildingRule rule, CityLotParcel parcel, int index,
        float y, List<CityLotCandidate> candidates, CityLotSubdivisionSettings settings, float zoneHeight, CityHeightEvaluator heights)
    {
        int seed = context.seed;
        if (CitySeed.Value01(seed, index, 0, 71) >= rule.occupancy) return null;

        float procedural = Mathf.Max(0f, rule.proceduralWeight);
        float kits = rule.TotalKitWeight;
        float prefabs = candidates.Count > 0 ? Mathf.Max(0f, rule.prefabWeight) : 0f;
        float total = procedural + kits + prefabs;
        if (total <= 0f) return null;

        float pick = CitySeed.Value01(seed, index, 0, 72) * total;
        if (pick < kits)
        {
            ModularBuildingKit kit = rule.PickKit(CitySeed.Value01(seed, index, 0, 73));
            CityLot modular = kit != null ? CityLotSubdivider.TryBuildModularLot(context, parcel, kit, index, y, zoneHeight) : null;
            if (modular != null) return modular;
        }
        else if (pick < kits + prefabs)
        {
            CityLot whole = CityLotSubdivider.TryBuildLot(context, parcel, candidates, settings, index, y, zoneHeight, heights);
            if (whole != null) return whole;
        }
        // La geometria procedurale entra sempre (se la zona la usa): è anche il ripiego di kit e prefab.
        return procedural > 0f ? BuildProceduralLot(context, rule, parcel, index, y) : null;
    }

    /// <summary>Lotto procedurale: il rettangolo più grande che entra nella particella con arretramenti e distacchi.</summary>
    public static CityLot BuildProceduralLot(BlockLayoutOperationContext context, ZoneBuildingRule rule, CityLotParcel parcel, int index, float y)
    {
        Vector2 a = parcel.frontageStart, b = parcel.frontageEnd;
        float frontLength = Vector2.Distance(a, b);
        if (frontLength < 1e-3f) return null;
        Vector2 direction = (b - a) / frontLength;
        Vector2 inward = CityPolygon2D.LeftNormal(direction);
        if (!TryFitFootprint(parcel.polygon, a, direction, inward, frontLength, rule, out float start, out float width, out float depth))
            return null;

        Vector2 fl = a + direction * start + inward * rule.frontSetback;
        Vector2 fr = fl + direction * width;
        Vector2 br = fr + inward * depth;
        Vector2 bl = fl + inward * depth;
        var vertices = new List<Vector3>
        {
            new Vector3(fl.x, y, fl.y), new Vector3(fr.x, y, fr.y),
            new Vector3(br.x, y, br.y), new Vector3(bl.x, y, bl.y)
        };
        return new CityLot(context.blockIndex * 1000 + index, context.block.id)
        {
            vertices = vertices,
            parcelVertices = CityPolygon2D.ToWorld(parcel.polygon, y),
            buildingCenter = (vertices[0] + vertices[1] + vertices[2] + vertices[3]) * 0.25f,
            lotGap = 0f,
            assignedSpawnRotation = Quaternion.LookRotation(new Vector3(inward.x, 0f, inward.y), Vector3.up),
            hasAssignedSpawnRotation = true,
            buildingSource = CityBuildingSource.Procedural
        };
    }

    /// <summary>
    /// Cerca l'impronta più larga (poi più profonda) che entra nella particella: parte dal fronte arretrato di
    /// <see cref="ZoneBuildingRule.frontSetback"/>, lascia <see cref="ZoneBuildingRule.sideGap"/> per lato e
    /// <see cref="ZoneBuildingRule.rearSetback"/> sul retro. <paramref name="start"/> è la distanza da
    /// <paramref name="a"/> lungo il fronte.
    /// </summary>
    public static bool TryFitFootprint(List<Vector2> polygon, Vector2 a, Vector2 direction, Vector2 inward, float frontLength,
        ZoneBuildingRule rule, out float start, out float width, out float depth)
    {
        start = width = depth = 0f;
        if (polygon == null || polygon.Count < 3 || rule == null) return false;
        float gap = Mathf.Max(rule.sideGap, MinimumSideGap);
        float maxWidth = frontLength - 2f * gap;
        if (maxWidth < rule.minWidth) return false;

        float available = 0f;
        for (int i = 0; i < polygon.Count; i++) available = Mathf.Max(available, Vector2.Dot(polygon[i] - a, inward));
        float maxDepth = Mathf.Min(rule.maxDepth, available - rule.frontSetback - rule.rearSetback);
        if (maxDepth < rule.minDepth) return false;

        Vector2 origin = a + inward * rule.frontSetback;
        foreach (float w in Steps(maxWidth, rule.minWidth))
        {
            float slack = maxWidth - w;
            float centered = gap + slack * 0.5f, left = gap, right = gap + slack;
            foreach (float d in Steps(maxDepth, rule.minDepth))
            {
                if (CityLotSubdivider.RectangleFits(polygon, origin, direction, inward, centered, w, d)) { start = centered; width = w; depth = d; return true; }
                if (slack <= 1e-3f) continue;
                if (CityLotSubdivider.RectangleFits(polygon, origin, direction, inward, left, w, d)) { start = left; width = w; depth = d; return true; }
                if (CityLotSubdivider.RectangleFits(polygon, origin, direction, inward, right, w, d)) { start = right; width = w; depth = d; return true; }
            }
        }
        return false;
    }

    /// <summary>Il massimo, poi i metri interi sotto di esso fino al minimo.</summary>
    private static IEnumerable<float> Steps(float max, float min)
    {
        if (max < min - 1e-3f) yield break;
        yield return max;
        for (float v = Mathf.Ceil(max) - 1f; v >= min - 1e-3f; v -= 1f)
            if (v < max - 1e-3f) yield return Mathf.Max(v, min);
    }

    /// <summary>
    /// Dopo il calcolo delle altezze: piani e altezza degli edifici procedurali, altezza obiettivo dei kit
    /// entro i limiti di piani della zona.
    /// </summary>
    public static void FinishLots(ZoneBuildingRule rule, List<CityLot> lots)
    {
        if (rule == null || lots == null) return;
        foreach (CityLot lot in lots)
        {
            if (lot == null) continue;
            if (lot.IsProcedural)
            {
                int floors = FloorsFor(rule, lot);
                lot.buildingFloors = floors;
                lot.buildingHeight = rule.HeightFor(floors);
            }
            else if (lot.IsModular)
            {
                ModularBuildingKit kit = lot.modularKit;
                float min = kit.groundFloorHeight + (Mathf.Max(1, rule.minFloors) - 1) * kit.floorHeight;
                float max = kit.groundFloorHeight + (Mathf.Max(rule.minFloors, rule.maxFloors) - 1) * kit.floorHeight;
                lot.targetHeight = Mathf.Clamp(lot.targetHeight, min, max);
                lot.buildingHeight = lot.targetHeight;
            }
        }
    }

    /// <summary>Piani di un lotto procedurale: altezza obiettivo, limiti della zona e snellezza massima.</summary>
    public static int FloorsFor(ZoneBuildingRule rule, CityLot lot)
    {
        int floors = rule.FloorsFor(lot.targetHeight > 0f ? lot.targetHeight : rule.HeightFor(rule.minFloors));
        if (lot.vertices != null && lot.vertices.Count >= 4)
        {
            float shortSide = Mathf.Min(Vector3.Distance(lot.vertices[0], lot.vertices[1]), Vector3.Distance(lot.vertices[1], lot.vertices[2]));
            float limit = MaxSlenderness * shortSide;
            while (floors > Mathf.Max(1, rule.minFloors) && rule.HeightFor(floors) > limit) floors--;
        }
        return floors;
    }

    /// <summary>Seme dell'edificio: dipende dalla posizione del lotto, non dagli id (stabile tra rigenerazioni).</summary>
    public static int SeedFor(CityLot lot)
    {
        Vector3 c = lot.vertices != null && lot.vertices.Count >= 4
            ? (lot.vertices[0] + lot.vertices[1] + lot.vertices[2] + lot.vertices[3]) * 0.25f
            : lot.buildingCenter;
        return CitySeed.Hash(Mathf.RoundToInt(c.x * 10f), Mathf.RoundToInt(c.z * 10f), 0x5EED);
    }

    /// <summary>Descrizione dell'edificio procedurale di un lotto (impronta = vertices, fronte = lato 0-1).</summary>
    public static ProceduralBuildingSpec SpecFor(CityLot lot, CityBuildingRules rules, ZoneBuildingRule rule)
    {
        int seed = SeedFor(lot);
        float windowWidth = rules != null ? rules.windowWidth : 1.4f;
        ProceduralRoof roof = rule != null ? rule.roof : ProceduralRoof.Flat;
        if (roof == ProceduralRoof.GableOrHip)
            roof = CitySeed.Value01(seed, 3, 0, 1) < 0.5f ? ProceduralRoof.Gable : ProceduralRoof.Hip;
        int floors = lot.buildingFloors > 0 ? lot.buildingFloors : rule != null ? FloorsFor(rule, lot) : 3;
        return new ProceduralBuildingSpec
        {
            width = Vector3.Distance(lot.vertices[0], lot.vertices[1]),
            depth = Vector3.Distance(lot.vertices[1], lot.vertices[2]),
            floors = floors,
            groundFloorHeight = rule != null ? rule.groundFloorHeight : 4f,
            floorHeight = rule != null ? rule.floorHeight : 3.2f,
            bayWidth = (rule != null ? rule.bayWidth : 3.2f) * Mathf.Lerp(0.92f, 1.08f, CitySeed.Value01(seed, 3, 0, 2)),
            windowWidth = windowWidth * Mathf.Lerp(0.85f, 1.15f, CitySeed.Value01(seed, 3, 0, 3)),
            windowHeight = rules != null ? rules.windowHeight : 1.6f,
            sillHeight = rules != null ? rules.sillHeight : 0.9f,
            windowDepth = rules != null ? rules.windowDepth : 0.18f,
            groundFloor = rule != null ? rule.groundFloor : ProceduralGroundFloor.Entrance,
            roof = roof,
            setbackAboveFloors = rule != null ? rule.setbackAboveFloors : 0,
            setbackInset = rule != null ? rule.setbackInset : 0f,
            annex = rule != null && CitySeed.Value01(seed, 3, 0, 4) < rule.annexChance,
            seed = seed
        };
    }

    private static CityBlockLayoutArea Area(string typeId, string label, List<Vector2> polygon, float y)
    {
        return new CityBlockLayoutArea { typeId = typeId, label = label, vertices = CityPolygon2D.ToWorld(polygon, y) };
    }
}
}
