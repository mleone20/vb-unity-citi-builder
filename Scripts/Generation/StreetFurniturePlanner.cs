using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Rendering;

namespace BSCCityBuilder.Generation
{
/// <summary>Un oggetto di arredo da istanziare.</summary>
public struct StreetFurnitureInstance
{
    public int ruleIndex;
    /// <summary>Indice in rule.prefabs; -1 se la regola non ha prefab.</summary>
    public int prefabIndex;
    public Vector3 position;
    public Quaternion rotation;
    public float scale;
    public int segmentId;
    /// <summary>Nodo dell'incrocio (angoli e rami), -1 lungo i marciapiedi.</summary>
    public int nodeId;
}

public sealed class StreetFurniturePlan
{
    public readonly List<StreetFurnitureInstance> placements = new List<StreetFurnitureInstance>();
    /// <summary>Oggetti piazzati per regola (stesso indice della lista di regole).</summary>
    public int[] placedPerRule = new int[0];
    /// <summary>Posizioni scartate perché troppo vicine a un oggetto già piazzato.</summary>
    public int rejectedByClearance;
}

/// <summary>
/// Calcola le posizioni dell'arredo urbano a partire dalla geometria dei marciapiedi
/// (<see cref="RoadDetailResult"/>). Deterministico: stesso seme e stessa rete danno
/// lo stesso risultato; non dipende dall'editor.
/// <para>
/// Ordine: prima le regole agli incroci (rami, poi angoli), poi quelle lungo i marciapiedi;
/// un oggetto non viene piazzato se dista meno della somma dei raggi da uno già piazzato.
/// </para>
/// </summary>
public static class StreetFurniturePlanner
{
    private const float CellSize = 4f;

    private sealed class Occupancy
    {
        private readonly Dictionary<long, List<Vector4>> cells = new Dictionary<long, List<Vector4>>();

        public bool IsFree(Vector3 p, float radius)
        {
            if (radius <= 0f) return true;
            int cx = Mathf.FloorToInt(p.x / CellSize), cz = Mathf.FloorToInt(p.z / CellSize);
            int reach = 1 + Mathf.CeilToInt(radius * 2f / CellSize);
            for (int x = cx - reach; x <= cx + reach; x++)
            for (int z = cz - reach; z <= cz + reach; z++)
            {
                if (!cells.TryGetValue(Key(x, z), out List<Vector4> list)) continue;
                foreach (Vector4 other in list)
                {
                    float dx = other.x - p.x, dz = other.z - p.z, limit = other.w + radius;
                    if (dx * dx + dz * dz < limit * limit) return false;
                }
            }
            return true;
        }

        public void Add(Vector3 p, float radius)
        {
            if (radius <= 0f) return;
            long key = Key(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));
            if (!cells.TryGetValue(key, out List<Vector4> list)) cells[key] = list = new List<Vector4>();
            list.Add(new Vector4(p.x, p.y, p.z, radius));
        }

        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
    }

    public static StreetFurniturePlan Plan(RoadDetailResult details, IReadOnlyList<StreetFurnitureRule> rules, int seed)
        => Plan(details, rules, seed, null);

    /// <summary>
    /// Come <see cref="Plan(RoadDetailResult, IReadOnlyList{StreetFurnitureRule}, int)"/>; <paramref name="zoneAt"/>
    /// restituisce la zona dell'isolato in un punto (null fuori dagli isolati) e serve al filtro
    /// <see cref="StreetFurnitureRule.onlyZones"/>. Senza, le regole con filtro di zona non piazzano nulla.
    /// </summary>
    public static StreetFurniturePlan Plan(RoadDetailResult details, IReadOnlyList<StreetFurnitureRule> rules, int seed,
        System.Func<Vector3, ZoneType> zoneAt) => Plan(details, rules, seed, zoneAt, null);

    /// <summary>
    /// Come sopra; <paramref name="junctions"/> dà il tipo di ogni incrocio per il filtro
    /// <see cref="StreetFurnitureRule.atJunctions"/>. Senza, il filtro è ignorato (le regole valgono ovunque).
    /// </summary>
    public static StreetFurniturePlan Plan(RoadDetailResult details, IReadOnlyList<StreetFurnitureRule> rules, int seed,
        System.Func<Vector3, ZoneType> zoneAt, JunctionControlMap junctions)
    {
        var plan = new StreetFurniturePlan();
        if (details == null || rules == null) return plan;
        plan.placedPerRule = new int[rules.Count];

        var order = new List<int>();
        for (int i = 0; i < rules.Count; i++)
            if (rules[i] != null && rules[i].enabled) order.Add(i);
        order.Sort((a, b) =>
        {
            int pa = Priority(rules[a].placement), pb = Priority(rules[b].placement);
            return pa != pb ? pa.CompareTo(pb) : a.CompareTo(b);
        });

        var occupancy = new Occupancy();
        foreach (int index in order)
        {
            StreetFurnitureRule rule = rules[index];
            switch (rule.placement)
            {
                case StreetFurniturePlacement.JunctionApproach:
                    PlanApproaches(plan, occupancy, details, rule, index, seed, junctions);
                    break;
                case StreetFurniturePlacement.BlockCorner:
                    PlanCorners(plan, occupancy, details, rule, index, seed, zoneAt, junctions);
                    break;
                default:
                    PlanSidewalks(plan, occupancy, details, rule, index, seed, zoneAt);
                    break;
            }
        }
        return plan;
    }

    private static int Priority(StreetFurniturePlacement placement)
    {
        switch (placement)
        {
            case StreetFurniturePlacement.JunctionApproach: return 0;
            case StreetFurniturePlacement.BlockCorner: return 1;
            default: return 2;
        }
    }

    // ── Lungo i marciapiedi ──────────────────────────────────────────────────

    private static void PlanSidewalks(StreetFurniturePlan plan, Occupancy occupancy, RoadDetailResult details,
        StreetFurnitureRule rule, int ruleIndex, int seed, System.Func<Vector3, ZoneType> zoneAt)
    {
        float spacing = Mathf.Max(1f, rule.spacing);
        foreach (RoadSidewalkSpan span in details.sidewalkSpans)
        {
            if (!Matches(rule, span.key, span.level, span.width)) continue;
            if (rule.side == StreetFurnitureSide.Left && span.side != 0) continue;
            if (rule.side == StreetFurnitureSide.Right && span.side != 1) continue;
            if (rule.streetShare < 1f &&
                Random01(Hash(seed, ruleIndex, span.segmentId, span.side, -1), 9) >= rule.streetShare) continue;
            float length = PolylineLength(span.curb);
            if (HasZoneFilter(rule))
            {
                SampleSpan(span, length * 0.5f, out Vector3 middle, out Vector3 inward, out _);
                if (!ZoneAllowed(rule, zoneAt, middle + inward * (span.width + 3f))) continue;
            }
            float clearance = Mathf.Max(0f, rule.endClearance);
            float usable = length - 2f * clearance;
            if (usable < 0f) continue;

            int count = Mathf.FloorToInt(usable / spacing) + 1;
            float first = clearance + (usable - (count - 1) * spacing) * 0.5f;
            if (rule.side == StreetFurnitureSide.Staggered && span.side == 1)
            {
                // Sfalsato di mezzo passo rispetto al lato opposto.
                first += spacing * 0.5f;
                if (first + (count - 1) * spacing > length - clearance + 1e-3f) count--;
            }

            float lateral = LateralDistance(rule, span.width);
            for (int i = 0; i < count; i++)
            {
                uint hash = Hash(seed, ruleIndex, span.segmentId, span.side, i);
                if (Random01(hash, 1) >= rule.probability) continue;
                float s = first + i * spacing;
                if (rule.spacingJitter > 0f)
                    s += (Random01(hash, 2) * 2f - 1f) * rule.spacingJitter * spacing;
                s = Mathf.Clamp(s + rule.alongOffset, clearance, length - clearance);

                SampleSpan(span, s, out Vector3 curb, out Vector3 toward, out Vector3 along);
                Vector3 position = curb + toward * lateral;
                Vector3 forward = Facing(rule.facing, toward, along, -toward);
                TryPlace(plan, occupancy, rule, ruleIndex, hash, position, forward, span.segmentId, -1);
            }
        }
    }

    // ── Angoli ───────────────────────────────────────────────────────────────

    private static void PlanCorners(StreetFurniturePlan plan, Occupancy occupancy, RoadDetailResult details,
        StreetFurnitureRule rule, int ruleIndex, int seed, System.Func<Vector3, ZoneType> zoneAt, JunctionControlMap junctions)
    {
        for (int i = 0; i < details.corners.Count; i++)
        {
            RoadCornerInfo corner = details.corners[i];
            if (corner.nodeDegree < rule.minNodeDegree) continue;
            if (!ControlAllowed(rule, junctions, corner.nodeId, out _)) continue;
            if (!Matches(rule, corner.key, corner.level, corner.sidewalkWidth)) continue;
            if (HasZoneFilter(rule) &&
                !ZoneAllowed(rule, zoneAt, corner.curbPoint + corner.towardBlock * (corner.sidewalkWidth + 3f))) continue;
            uint hash = Hash(seed, ruleIndex, corner.nodeId, i, 0);
            if (Random01(hash, 1) >= rule.probability) continue;

            Vector3 toward = corner.towardBlock;
            Vector3 along = new Vector3(-toward.z, 0f, toward.x);
            Vector3 position = corner.curbPoint + toward * LateralDistance(rule, corner.sidewalkWidth);
            Vector3 forward = Facing(rule.facing, toward, along, -toward);
            TryPlace(plan, occupancy, rule, ruleIndex, hash, position, forward, -1, corner.nodeId);
        }
    }

    // ── Rami d'incrocio ──────────────────────────────────────────────────────

    private static void PlanApproaches(StreetFurniturePlan plan, Occupancy occupancy, RoadDetailResult details,
        StreetFurnitureRule rule, int ruleIndex, int seed, JunctionControlMap junctions)
    {
        for (int i = 0; i < details.approaches.Count; i++)
        {
            RoadJunctionApproach approach = details.approaches[i];
            if (approach.nodeDegree < rule.minNodeDegree) continue;
            if (!ControlAllowed(rule, junctions, approach.nodeId, out JunctionControl control)) continue;
            // Con un filtro sul tipo, cartelli e semafori vanno solo sui rami che si fermano (lo stop sulla secondaria).
            if (junctions != null && rule.atJunctions != JunctionControlMask.None && control != JunctionControl.Free &&
                !junctions.ArmStops(approach.nodeId, approach.segmentId)) continue;
            if (!Matches(rule, approach.key, approach.level, approach.sidewalkWidth)) continue;

            for (int sideIndex = 0; sideIndex < 2; sideIndex++)
            {
                bool incoming = sideIndex == 0;
                if (incoming && rule.approachSide == JunctionApproachSide.Outgoing) continue;
                if (!incoming && rule.approachSide == JunctionApproachSide.Incoming) continue;
                if (incoming && !approach.hasIncomingTraffic) continue;

                uint hash = Hash(seed, ruleIndex, approach.segmentId, approach.nodeId, sideIndex);
                if (Random01(hash, 1) >= rule.probability) continue;

                Vector3 curb = incoming ? approach.incomingCurb : approach.outgoingCurb;
                Vector3 toward = curb - approach.stopPoint;
                toward.y = 0f;
                toward = toward.sqrMagnitude > 1e-6f ? toward.normalized : Vector3.right;
                Vector3 position = curb + toward * LateralDistance(rule, approach.sidewalkWidth) +
                                   approach.awayFromNode * rule.alongOffset;
                Vector3 forward = rule.facing == StreetFurnitureFacing.TowardIncomingTraffic
                    ? approach.awayFromNode
                    : Facing(rule.facing, toward, approach.awayFromNode, -toward);
                TryPlace(plan, occupancy, rule, ruleIndex, hash, position, forward, approach.segmentId, approach.nodeId);
            }
        }
    }

    // ── Comuni ───────────────────────────────────────────────────────────────

    /// <summary>Filtro sul tipo d'incrocio: vale senza filtro o senza mappa; altrimenti il nodo deve essere di un tipo scelto.</summary>
    private static bool ControlAllowed(StreetFurnitureRule rule, JunctionControlMap junctions, int nodeId, out JunctionControl control)
    {
        control = JunctionControl.Signal;
        if (rule.atJunctions == JunctionControlMask.None || junctions == null) return true;
        if (!junctions.TryGetControl(nodeId, out control)) control = JunctionControl.Free;
        return (rule.atJunctions & JunctionControlTable.MaskOf(control)) != 0;
    }

    private static bool HasZoneFilter(StreetFurnitureRule rule)
    {
        if (rule.onlyZones == null) return false;
        foreach (ZoneType zone in rule.onlyZones)
            if (zone != null) return true;
        return false;
    }

    private static bool ZoneAllowed(StreetFurnitureRule rule, System.Func<Vector3, ZoneType> zoneAt, Vector3 probe)
    {
        ZoneType zone = zoneAt != null ? zoneAt(probe) : null;
        return zone != null && rule.onlyZones.Contains(zone);
    }

    private static bool Matches(StreetFurnitureRule rule, object key, RoadHierarchyLevel level, float sidewalkWidth)
    {
        if (!rule.MatchesLevel(level)) return false;
        if (sidewalkWidth + 1e-4f < rule.minSidewalkWidth) return false;
        if (rule.onlyProfiles != null && rule.onlyProfiles.Count > 0)
        {
            RoadProfile profile = key as RoadProfile;
            if (profile == null || !rule.onlyProfiles.Contains(profile)) return false;
        }
        return true;
    }

    /// <summary>Distanza dal cordolo verso l'isolato, entro la larghezza del marciapiede.</summary>
    private static float LateralDistance(StreetFurnitureRule rule, float width)
    {
        float distance;
        switch (rule.lateral)
        {
            case StreetFurnitureLateral.Center: distance = width * 0.5f + rule.lateralOffset; break;
            case StreetFurnitureLateral.FromBuildingSide: distance = width - rule.lateralOffset; break;
            default: distance = rule.lateralOffset; break;
        }
        return width > 0.4f ? Mathf.Clamp(distance, 0.2f, width - 0.2f) : distance;
    }

    private static Vector3 Facing(StreetFurnitureFacing facing, Vector3 towardBlock, Vector3 along, Vector3 towardRoad)
    {
        switch (facing)
        {
            case StreetFurnitureFacing.TowardBlock: return towardBlock;
            case StreetFurnitureFacing.AlongRoad: return along;
            case StreetFurnitureFacing.Random: return Vector3.zero;
            default: return towardRoad;
        }
    }

    private static void TryPlace(StreetFurniturePlan plan, Occupancy occupancy, StreetFurnitureRule rule,
        int ruleIndex, uint hash, Vector3 position, Vector3 forward, int segmentId, int nodeId)
    {
        float radius = Mathf.Max(0f, rule.clearanceRadius);
        if (!occupancy.IsFree(position, radius))
        {
            plan.rejectedByClearance++;
            return;
        }
        occupancy.Add(position, radius);

        float yaw = forward.sqrMagnitude > 1e-6f
            ? Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg
            : Random01(hash, 3) * 360f;
        yaw += PrefabForwardUtility.Yaw(rule.forward) + rule.yawOffset + (Random01(hash, 4) * 2f - 1f) * rule.randomYaw;
        int prefabCount = rule.prefabs != null ? rule.prefabs.Count : 0;
        float minScale = Mathf.Min(rule.scaleRange.x, rule.scaleRange.y);
        float maxScale = Mathf.Max(rule.scaleRange.x, rule.scaleRange.y);

        plan.placements.Add(new StreetFurnitureInstance
        {
            ruleIndex = ruleIndex,
            prefabIndex = prefabCount > 0 ? Mathf.Min(prefabCount - 1, Mathf.FloorToInt(Random01(hash, 5) * prefabCount)) : -1,
            position = position,
            rotation = YawRotation(yaw),
            scale = Mathf.Max(0.01f, Mathf.Lerp(minScale, maxScale, Random01(hash, 6))),
            segmentId = segmentId,
            nodeId = nodeId
        });
        plan.placedPerRule[ruleIndex]++;
    }

    /// <summary>Rotazione attorno a Y (equivalente a Quaternion.Euler(0, yaw, 0), senza chiamate native).</summary>
    private static Quaternion YawRotation(float degrees)
    {
        float half = degrees * Mathf.Deg2Rad * 0.5f;
        return new Quaternion(0f, Mathf.Sin(half), 0f, Mathf.Cos(half));
    }

    private static void SampleSpan(RoadSidewalkSpan span, float distance, out Vector3 curb, out Vector3 toward, out Vector3 along)
    {
        float travelled = 0f;
        for (int i = 0; i < span.curb.Count - 1; i++)
        {
            Vector3 a = span.curb[i], b = span.curb[i + 1];
            float length = FlatDistance(a, b);
            if (length < 1e-5f) continue;
            if (travelled + length >= distance || i == span.curb.Count - 2)
            {
                float t = Mathf.Clamp01((distance - travelled) / length);
                curb = Vector3.Lerp(a, b, t);
                toward = Vector3.Lerp(span.towardBlock[i], span.towardBlock[i + 1], t);
                toward.y = 0f;
                toward = toward.sqrMagnitude > 1e-6f ? toward.normalized : span.towardBlock[i];
                along = new Vector3(b.x - a.x, 0f, b.z - a.z) / length;
                return;
            }
            travelled += length;
        }
        curb = span.curb.Count > 0 ? span.curb[0] : Vector3.zero;
        toward = span.towardBlock.Count > 0 ? span.towardBlock[0] : Vector3.right;
        along = new Vector3(-toward.z, 0f, toward.x);
    }

    private static float PolylineLength(List<Vector3> points)
    {
        float length = 0f;
        for (int i = 1; i < points.Count; i++) length += FlatDistance(points[i - 1], points[i]);
        return length;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        float dx = b.x - a.x, dz = b.z - a.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    private static uint Hash(int seed, int rule, int a, int b, int c)
    {
        unchecked
        {
            uint h = 2166136261u;
            h = (h ^ (uint)seed) * 16777619u;
            h = (h ^ (uint)rule) * 16777619u;
            h = (h ^ (uint)a) * 16777619u;
            h = (h ^ (uint)b) * 16777619u;
            h = (h ^ (uint)c) * 16777619u;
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
