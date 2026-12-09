using System;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Plugins;

namespace BSCCityBuilder.Generation
{
/// <summary>Parametri della suddivisione ricorsiva dell'area edificabile.</summary>
[Serializable]
public class CityLotSubdivisionSettings
{
    [Tooltip("Larghezza tipica del fronte di una particella (m).")]
    [Min(1f)] public float lotWidth = 12f;
    [Tooltip("Profondità tipica di una particella dalla strada (m).")]
    [Min(1f)] public float lotDepth = 25f;
    [Tooltip("Una particella più larga di lotWidth × questo valore viene divisa.")]
    [Min(1.05f)] public float widthTolerance = 1.6f;
    [Tooltip("Una particella più profonda di lotDepth × questo valore viene divisa.")]
    [Min(1.05f)] public float depthTolerance = 1.5f;
    [Tooltip("Irregolarità dei tagli (frazione di lotWidth).")]
    [Range(0f, 0.45f)] public float splitJitter = 0.15f;
    [Tooltip("Preferisce i prefab il cui fronte copre almeno questa frazione del fronte della particella.")]
    [Range(0f, 1f)] public float minimumFill = 0.6f;
    [Tooltip("Area minima di una particella (m²): tagli che producono pezzi più piccoli vengono scartati.")]
    [Min(0.1f)] public float minimumParcelArea = 4f;
}

/// <summary>Particella prodotta dalla suddivisione (piano XZ, verso antiorario).</summary>
public sealed class CityLotParcel
{
    public List<Vector2> polygon;
    /// <summary>False per le particelle interne senza accesso a una strada (cortili).</summary>
    public bool hasFrontage;
    public Vector2 frontageStart;
    public Vector2 frontageEnd;
}

/// <summary>
/// Suddivisione "catastale" di un blocco: l'area edificabile viene tagliata
/// ricorsivamente in strisce parallele alla strada (profondità) e poi in
/// particelle perpendicolari (larghezza), come nei piani di lottizzazione reali.
/// Ogni particella con accesso alla strada riceve il prefab più adatto alla sua forma;
/// i pezzi interni diventano cortili e quelli troppo piccoli restano liberi.
/// </summary>
public static class CityLotSubdivider
{
    private const float BoundaryTolerance = 0.05f;
    private const float MinimumFrontageLength = 2f;
    private const float AlignedDot = 0.95f;
    private const int MaxPieces = 4096;
    private const int MaxDepth = 64;

    private struct Piece
    {
        public List<Vector2> polygon;
        public Vector2 inheritedDirection;
        public bool hasInheritedDirection;
        public int depth;
    }

    /// <summary>
    /// Suddivide un poligono (qualsiasi verso) e restituisce particelle che lo
    /// coprono senza sovrapposizioni. Deterministico per <paramref name="seed"/>.
    /// </summary>
    public static List<CityLotParcel> Subdivide(IList<Vector2> buildable, CityLotSubdivisionSettings settings, int seed)
    {
        var result = new List<CityLotParcel>();
        if (buildable == null || buildable.Count < 3) return result;
        if (settings == null) settings = new CityLotSubdivisionSettings();

        List<Vector2> outer = CityPolygon2D.CounterClockwise(buildable);
        float maxDepth = settings.lotDepth * settings.depthTolerance;
        float maxWidth = settings.lotWidth * settings.widthTolerance;

        var stack = new Stack<Piece>();
        stack.Push(new Piece { polygon = outer });
        int pieceCounter = 0;

        while (stack.Count > 0)
        {
            Piece piece = stack.Pop();
            int pieceId = pieceCounter++;

            if (!TryFindFrontage(piece, outer, out Vector2 a, out Vector2 b))
            {
                result.Add(new CityLotParcel { polygon = piece.polygon, hasFrontage = false });
                continue;
            }

            Vector2 direction = (b - a).normalized;
            Vector2 inward = CityPolygon2D.LeftNormal(direction);
            Measure(piece.polygon, a, direction, inward, out float tMin, out float tMax, out float depth);
            float width = tMax - tMin;

            bool canSplit = piece.depth < MaxDepth && pieceCounter + stack.Count < MaxPieces;
            List<Vector2> first = null, second = null;
            bool split = false;

            if (canSplit && depth > maxDepth)
            {
                float cut = Mathf.Min(settings.lotDepth, depth * 0.5f);
                cut *= 1f + settings.splitJitter * 0.5f * CitySeed.ValueSigned(seed, pieceId, 0, 31);
                cut = Mathf.Clamp(cut, 1f, depth - 1f);
                split = CityPolygon2D.TrySplitByLine(
                    piece.polygon, a + inward * cut, direction, settings.minimumParcelArea, out first, out second);
            }
            if (!split && canSplit && width > maxWidth)
            {
                float offset = width < settings.lotWidth * 2f
                    ? width * 0.5f
                    : Mathf.Max(1, Mathf.Round(width / settings.lotWidth * 0.5f)) * settings.lotWidth;
                offset += settings.splitJitter * settings.lotWidth * CitySeed.ValueSigned(seed, pieceId, 1, 32);
                float margin = Mathf.Min(settings.lotWidth * 0.5f, width * 0.25f);
                offset = Mathf.Clamp(offset, margin, width - margin);
                split = CityPolygon2D.TrySplitByLine(
                    piece.polygon, a + direction * (tMin + offset), inward, settings.minimumParcelArea,
                    out first, out second);
            }

            if (split)
            {
                // Ordine fisso: second prima, così first viene elaborato per primo.
                stack.Push(new Piece
                {
                    polygon = CityPolygon2D.CounterClockwise(second),
                    inheritedDirection = direction, hasInheritedDirection = true, depth = piece.depth + 1
                });
                stack.Push(new Piece
                {
                    polygon = CityPolygon2D.CounterClockwise(first),
                    inheritedDirection = direction, hasInheritedDirection = true, depth = piece.depth + 1
                });
                continue;
            }

            result.Add(new CityLotParcel
            {
                polygon = piece.polygon, hasFrontage = true, frontageStart = a, frontageEnd = b
            });
        }
        return result;
    }

    /// <summary>
    /// Esegue la suddivisione sul blocco del contesto: aggiunge lotti con
    /// particella, cortili e particelle libere come aree riservate.
    /// </summary>
    public static void Apply(
        BlockLayoutOperationContext context,
        CityLotSubdivisionSettings settings,
        string interiorTypeId,
        string vacantTypeId)
    {
        if (context == null || context.block == null || context.cityData == null) return;
        if (settings == null) settings = new CityLotSubdivisionSettings();

        if (context.buildableArea == null || context.buildableArea.Count < 3)
        {
            // Area edificabile non calcolabile (blocco troppo piccolo o forma
            // degenere): ricade sul frontage con verifica per lato.
            CityLotGenerator.AppendNonOverlappingLots(context, CityLotGenerator.GenerateFrontageLotsForBlock(
                context.block, context.zoneType, context.blockIndex, context.cityData,
                false, context.lotSelectionPlugin));
            return;
        }

        float y = context.block.GetCenter().y;
        float buildingHeight = context.cityData.GetZoneHeight(context.zoneType);
        List<CityLotCandidate> candidates = CityLotGenerator.CollectCandidates(context.zoneType);
        List<CityLotParcel> parcels = Subdivide(
            CityPolygon2D.ToXZ(context.buildableArea), settings, context.seed);
        CityHeightEvaluator heights = CityHeightEvaluator.ForBlock(context.cityData, context.block);

        var existingAreas = new List<List<Vector2>>();
        for (int i = 0; i < context.reservedAreas.Count; i++)
        {
            CityBlockLayoutArea area = context.reservedAreas[i];
            if (area != null && area.vertices != null && area.vertices.Count >= 3)
                existingAreas.Add(CityPolygon2D.ToXZ(area.vertices));
        }

        var lots = new List<CityLot>();
        var newAreas = new List<CityBlockLayoutArea>();
        for (int i = 0; i < parcels.Count; i++)
        {
            CityLotParcel parcel = parcels[i];
            if (InsideAny(existingAreas, Centroid(parcel.polygon))) continue;

            if (!parcel.hasFrontage)
            {
                if (!string.IsNullOrWhiteSpace(interiorTypeId))
                    newAreas.Add(MakeArea(interiorTypeId, "Cortile", parcel.polygon, y));
                continue;
            }

            CityLot lot = TryBuildLot(context, parcel, candidates, settings, i, y, buildingHeight, heights);
            if (lot != null)
            {
                lots.Add(lot);
            }
            else if (!string.IsNullOrWhiteSpace(vacantTypeId))
            {
                newAreas.Add(MakeArea(vacantTypeId, "Lotto libero", parcel.polygon, y));
            }
        }

        // Prima i lotti (verifica collisioni con le aree già presenti), poi le
        // nuove aree: non si sovrappongono ai lotti per costruzione.
        CityLotGenerator.AppendNonOverlappingLots(context, lots);
        context.reservedAreas.AddRange(newAreas);
    }

    // ── Scelta del prefab nella particella ───────────────────────────────────

    internal static CityLot TryBuildLot(
        BlockLayoutOperationContext context, CityLotParcel parcel, List<CityLotCandidate> candidates,
        CityLotSubdivisionSettings settings, int parcelIndex, float y, float buildingHeight,
        CityHeightEvaluator heights)
    {
        // Kit modulari e prefab interi sono edifici della zona: si sceglie in proporzione ai pesi,
        // tra i kit e i prefab che entrano nella particella.
        ZoneType zone = context.zoneType;
        ModularBuildingKit kit = zone != null && zone.HasModularKits
            ? zone.PickModularKit(Hash01(context.seed ^ 0x5bd1e995, parcelIndex))
            : null;
        if (kit == null && candidates.Count == 0) return null;

        Vector2 a = parcel.frontageStart;
        Vector2 b = parcel.frontageEnd;
        float frontLength = Vector2.Distance(a, b);
        if (frontLength < 1e-3f) return null;
        Vector2 direction = (b - a) / frontLength;
        Vector2 inward = CityPolygon2D.LeftNormal(direction);

        var fitting = new List<int>();
        var offsets = new List<float>();
        var preferred = new List<int>();
        float fittingWeight = 0f;
        for (int c = 0; c < candidates.Count; c++)
        {
            if (candidates[c].meta == null) continue;
            Vector2 footprint = candidates[c].meta.GetAlignedFootprintSize();
            if (!TryFit(parcel.polygon, a, direction, inward, frontLength, footprint, out float offset)) continue;
            fitting.Add(c);
            offsets.Add(offset);
            fittingWeight += Mathf.Max(0f, candidates[c].weight);
            if (footprint.x >= settings.minimumFill * frontLength) preferred.Add(fitting.Count - 1);
        }

        if (kit != null)
        {
            float kitWeight = zone.TotalModularKitWeight;
            bool modularFirst = fitting.Count == 0 || fittingWeight <= 0f ||
                                Hash01(context.seed, parcelIndex) * (kitWeight + fittingWeight) < kitWeight;
            if (modularFirst)
            {
                CityLot modular = TryBuildModularLot(context, parcel, kit, parcelIndex, y, buildingHeight);
                if (modular != null || fitting.Count == 0) return modular;
            }
        }
        if (fitting.Count == 0) return null;

        // Pool: prefab che riempiono bene il fronte, altrimenti tutti quelli che entrano.
        var pool = new List<int>();
        if (preferred.Count > 0) pool.AddRange(preferred);
        else for (int i = 0; i < fitting.Count; i++) pool.Add(i);

        var poolCandidates = new List<CityLotCandidate>(pool.Count);
        for (int i = 0; i < pool.Count; i++) poolCandidates.Add(candidates[fitting[pool[i]]]);
        Vector2 centroid = Vector2.zero;
        for (int i = 0; i < parcel.polygon.Count; i++) centroid += parcel.polygon[i];
        centroid /= parcel.polygon.Count;
        float targetHeight = heights.Target(
            context.zoneType, new Vector3(centroid.x, y, centroid.y),
            Mathf.Abs(CityPolygon2D.SignedArea(parcel.polygon)));
        int picked = CityLotGenerator.PickCandidateIndex(
            context.blockIndex, context.seed, 0, parcelIndex, poolCandidates, context.zoneType,
            context.lotSelectionPlugin, targetHeight, heights.HeightInfluence);
        if (picked < 0 || picked >= pool.Count) picked = 0;

        int fitIndex = pool[picked];
        int candidateIndex = fitting[fitIndex];
        CityLotCandidate candidate = candidates[candidateIndex];
        Vector2 size = candidate.meta.GetAlignedFootprintSize();
        Vector2 fl = a + direction * offsets[fitIndex];
        Vector2 fr = fl + direction * size.x;
        Vector2 br = fr + inward * size.y;
        Vector2 bl = fl + inward * size.y;

        Vector3 inward3 = new Vector3(inward.x, 0f, inward.y);
        var vertices = new List<Vector3>
        {
            new Vector3(fl.x, y, fl.y), new Vector3(fr.x, y, fr.y),
            new Vector3(br.x, y, br.y), new Vector3(bl.x, y, bl.y)
        };
        return new CityLot(context.blockIndex * 1000 + parcelIndex, context.block.id)
        {
            vertices = vertices,
            parcelVertices = CityPolygon2D.ToWorld(parcel.polygon, y),
            buildingCenter = (vertices[0] + vertices[1] + vertices[2] + vertices[3]) * 0.25f,
            buildingHeight = buildingHeight,
            lotGap = 0f,
            assignedPrefab = candidate.prefab,
            assignedPrefabIndex = candidateIndex,
            assignedSpawnRotation = Quaternion.FromToRotation(candidate.meta.GetFrontageDirectionLocal(), -inward3),
            hasAssignedSpawnRotation = true
        };
    }

    /// <summary>
    /// Lotto per un edificio modulare: il rettangolo più grande, in moduli interi, che entra nella
    /// particella (prima il fronte, poi la profondità), entro i limiti del kit.
    /// </summary>
    internal static CityLot TryBuildModularLot(
        BlockLayoutOperationContext context, CityLotParcel parcel, ModularBuildingKit kit,
        int parcelIndex, float y, float buildingHeight)
    {
        Vector2 a = parcel.frontageStart;
        Vector2 b = parcel.frontageEnd;
        float frontLength = Vector2.Distance(a, b);
        if (frontLength < 1e-3f) return null;
        Vector2 direction = (b - a) / frontLength;
        Vector2 inward = CityPolygon2D.LeftNormal(direction);

        float m = Mathf.Max(0.5f, kit.moduleWidth);
        int minFront = Mathf.Max(1, kit.minFrontModules);
        int maxFront = Mathf.Min(Mathf.Max(minFront, kit.maxFrontModules), Mathf.FloorToInt(frontLength / m + 1e-3f));
        int minDepth = Mathf.Max(1, kit.minDepthModules);
        int maxDepth = Mathf.Max(minDepth, kit.maxDepthModules);
        for (int nx = maxFront; nx >= minFront; nx--)
        for (int nz = maxDepth; nz >= minDepth; nz--)
        {
            var footprint = new Vector2(nx * m, nz * m);
            if (!TryFit(parcel.polygon, a, direction, inward, frontLength, footprint, out float offset)) continue;

            Vector2 fl = a + direction * offset;
            Vector2 fr = fl + direction * footprint.x;
            Vector2 br = fr + inward * footprint.y;
            Vector2 bl = fl + inward * footprint.y;
            var vertices = new List<Vector3>
            {
                new Vector3(fl.x, y, fl.y), new Vector3(fr.x, y, fr.y),
                new Vector3(br.x, y, br.y), new Vector3(bl.x, y, bl.y)
            };
            return new CityLot(context.blockIndex * 1000 + parcelIndex, context.block.id)
            {
                vertices = vertices,
                parcelVertices = CityPolygon2D.ToWorld(parcel.polygon, y),
                buildingCenter = (vertices[0] + vertices[1] + vertices[2] + vertices[3]) * 0.25f,
                buildingHeight = buildingHeight,
                lotGap = 0f,
                assignedSpawnRotation = Quaternion.LookRotation(new Vector3(inward.x, 0f, inward.y), Vector3.up),
                hasAssignedSpawnRotation = true,
                modularKit = kit,
                modularFrontModules = nx,
                modularDepthModules = nz
            };
        }
        return null;
    }

    /// <summary>Impostazioni di suddivisione adatte a un kit: particelle larghe al più il fronte massimo.</summary>
    public static CityLotSubdivisionSettings SettingsFor(ModularBuildingKit kit)
    {
        float m = Mathf.Max(0.5f, kit.moduleWidth);
        int minFront = Mathf.Max(1, kit.minFrontModules);
        int maxFront = Mathf.Max(minFront, kit.maxFrontModules);
        float average = (minFront + maxFront) * 0.5f;
        return new CityLotSubdivisionSettings
        {
            lotWidth = average * m,
            lotDepth = Mathf.Max(1, Mathf.Max(kit.minDepthModules, kit.maxDepthModules)) * m,
            widthTolerance = Mathf.Max(1.05f, maxFront / average),
            depthTolerance = 1.5f,
            splitJitter = 0.15f,
            minimumFill = 0.6f,
            minimumParcelArea = Mathf.Max(4f, minFront * m * Mathf.Max(1, kit.minDepthModules) * m * 0.5f)
        };
    }

    private static float Hash01(int seed, int index)
    {
        unchecked
        {
            uint x = (uint)seed * 0x9E3779B9u ^ (uint)index * 0x85EBCA6Bu ^ 0x5BD1E995u;
            x ^= x >> 16; x *= 0x7FEB352Du;
            x ^= x >> 15; x *= 0x846CA68Bu;
            x ^= x >> 16;
            return (x & 0x00FFFFFFu) / 16777216f;
        }
    }

    /// <summary>Cerca una posizione lungo il fronte (centro, poi estremi) in cui il rettangolo entra nella particella.</summary>
    private static bool TryFit(
        List<Vector2> polygon, Vector2 a, Vector2 direction, Vector2 inward,
        float frontLength, Vector2 footprint, out float offset)
    {
        offset = 0f;
        float width = footprint.x;
        float depth = footprint.y;
        if (width <= 0f || depth <= 0f || width > frontLength + 1e-3f) return false;

        float slack = Mathf.Max(0f, frontLength - width);
        float[] attempts = { slack * 0.5f, 0f, slack };
        for (int i = 0; i < attempts.Length; i++)
        {
            if (RectangleFits(polygon, a, direction, inward, attempts[i], width, depth))
            {
                offset = attempts[i];
                return true;
            }
        }
        return false;
    }

    internal static bool RectangleFits(
        List<Vector2> polygon, Vector2 a, Vector2 direction, Vector2 inward,
        float start, float width, float depth)
    {
        const float nudge = 0.02f;
        Vector2 fl = a + direction * start;
        Vector2 center = fl + direction * (width * 0.5f) + inward * (depth * 0.5f);
        Vector2[] corners =
        {
            fl, fl + direction * width, fl + direction * width + inward * depth, fl + inward * depth
        };
        for (int i = 0; i < corners.Length; i++)
        {
            Vector2 probe = corners[i] + (center - corners[i]).normalized * nudge;
            if (!CityPolygon2D.ContainsPoint(polygon, probe)) return false;
        }
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 local = polygon[i] - a;
            float t = Vector2.Dot(local, direction) - start;
            float d = Vector2.Dot(local, inward);
            if (t > nudge && t < width - nudge && d > nudge && d < depth - nudge) return false;
        }
        return true;
    }

    // ── Geometria dei pezzi ──────────────────────────────────────────────────

    /// <summary>
    /// Il fronte di un pezzo è un suo lato che giace sul contorno dell'area
    /// edificabile, cioè lungo una strada. Preferisce la direzione ereditata
    /// dal pezzo padre (stessa strada), altrimenti il lato più lungo.
    /// </summary>
    private static bool TryFindFrontage(Piece piece, List<Vector2> outer, out Vector2 start, out Vector2 end)
    {
        start = end = Vector2.zero;
        float bestScore = 0f;
        List<Vector2> polygon = piece.polygon;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 a = polygon[i];
            Vector2 b = polygon[(i + 1) % polygon.Count];
            float length = Vector2.Distance(a, b);
            if (length < MinimumFrontageLength || !LiesOnBoundary(outer, a, b)) continue;
            float score = length;
            if (piece.hasInheritedDirection &&
                Mathf.Abs(Vector2.Dot((b - a) / length, piece.inheritedDirection)) > AlignedDot)
            {
                score += 1e6f;
            }
            if (score > bestScore)
            {
                bestScore = score;
                start = a;
                end = b;
            }
        }
        return bestScore > 0f;
    }

    private static bool LiesOnBoundary(List<Vector2> outer, Vector2 a, Vector2 b)
    {
        Vector2 middle = (a + b) * 0.5f;
        for (int j = 0; j < outer.Count; j++)
        {
            Vector2 p = outer[j];
            Vector2 q = outer[(j + 1) % outer.Count];
            if (CityPolygon2D.DistanceToSegment(a, p, q) <= BoundaryTolerance &&
                CityPolygon2D.DistanceToSegment(b, p, q) <= BoundaryTolerance &&
                CityPolygon2D.DistanceToSegment(middle, p, q) <= BoundaryTolerance)
            {
                return true;
            }
        }
        return false;
    }

    private static void Measure(
        List<Vector2> polygon, Vector2 origin, Vector2 direction, Vector2 inward,
        out float tMin, out float tMax, out float depth)
    {
        tMin = float.MaxValue;
        tMax = float.MinValue;
        depth = 0f;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 local = polygon[i] - origin;
            float t = Vector2.Dot(local, direction);
            tMin = Mathf.Min(tMin, t);
            tMax = Mathf.Max(tMax, t);
            depth = Mathf.Max(depth, Vector2.Dot(local, inward));
        }
    }

    private static Vector2 Centroid(List<Vector2> polygon)
    {
        Vector2 sum = Vector2.zero;
        for (int i = 0; i < polygon.Count; i++) sum += polygon[i];
        return polygon.Count > 0 ? sum / polygon.Count : sum;
    }

    private static bool InsideAny(List<List<Vector2>> areas, Vector2 point)
    {
        for (int i = 0; i < areas.Count; i++)
            if (CityPolygon2D.ContainsPoint(areas[i], point)) return true;
        return false;
    }

    private static CityBlockLayoutArea MakeArea(string typeId, string label, List<Vector2> polygon, float y)
    {
        return new CityBlockLayoutArea
        {
            typeId = typeId,
            label = label,
            vertices = CityPolygon2D.ToWorld(polygon, y)
        };
    }
}
}
