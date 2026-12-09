using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Rendering;

namespace BSCCityBuilder.Generation
{
public struct TrafficInstance
{
    public int ruleIndex;
    public int prefabIndex;
    public Vector3 position;
    public Quaternion rotation;
    public int segmentId;
    /// <summary>Laterale della corsia (positivo = sinistra del verso del percorso).</summary>
    public float laneOffset;
    public bool parked;
    public bool queued;
}

public sealed class TrafficPlan
{
    public readonly List<TrafficInstance> vehicles = new List<TrafficInstance>();
    public int[] placedPerRule = new int[0];
    public int drivingLanes;
    public int parkingLanes;
}

/// <summary>Una corsia di un tratto stradale: laterale e verso di marcia (+1 = come il percorso).</summary>
public struct TrafficLane
{
    public float lateral;
    public int direction;
    public bool parking;
}

/// <summary>
/// Traffico statico sulle corsie della rete (circolazione a destra): code alle linee di stop
/// degli incroci, veicoli sparsi in marcia e auto in sosta sulle corsie di parcheggio.
/// Deterministico per seme e indipendente dall'editor.
/// </summary>
public static class TrafficPlanner
{
    private const float StopMargin = 0.3f;

    /// <summary>Corsie di marcia e di sosta della sezione (stessa disposizione della segnaletica).</summary>
    public static List<TrafficLane> Lanes(RoadCrossSection section)
    {
        var lanes = new List<TrafficLane>();
        float half = section.roadWidth * 0.5f;
        float travel = half - section.parkingLaneWidth - section.bikeLaneWidth;
        int count = Mathf.Max(1, section.lanesPerDirection);
        if (travel > 0.5f)
        {
            if (section.oneWay)
            {
                float width = travel * 2f / count;
                for (int i = 0; i < count; i++)
                    lanes.Add(new TrafficLane { lateral = -travel + width * (i + 0.5f), direction = 1 });
            }
            else
            {
                float inner = Mathf.Max(0f, section.medianWidth * 0.5f);
                float width = (travel - inner) / count;
                for (int i = 0; i < count; i++)
                {
                    float lateral = inner + width * (i + 0.5f);
                    lanes.Add(new TrafficLane { lateral = -lateral, direction = 1 });
                    lanes.Add(new TrafficLane { lateral = lateral, direction = -1 });
                }
            }
        }
        if (section.parkingLaneWidth > 0.5f)
        {
            float lateral = half - section.parkingLaneWidth * 0.5f;
            lanes.Add(new TrafficLane { lateral = -lateral, direction = 1, parking = true });
            lanes.Add(new TrafficLane { lateral = lateral, direction = section.oneWay ? 1 : -1, parking = true });
        }
        return lanes;
    }

    public static TrafficPlan Plan(RoadDetailResult details, IList<TrafficRule> rules, int seed) => Plan(details, rules, seed, null);

    /// <summary>
    /// Come sopra; con <paramref name="junctions"/> le code si formano solo sui rami che si fermano (semaforo, stop,
    /// precedenza sulla secondaria; alla precedenza la coda è più rara). Senza, a ogni incrocio con tre o più rami.
    /// </summary>
    public static TrafficPlan Plan(RoadDetailResult details, IList<TrafficRule> rules, int seed, JunctionControlMap junctions)
    {
        var plan = new TrafficPlan();
        if (details == null || rules == null) return plan;
        plan.placedPerRule = new int[rules.Count];

        // Ingombri per corsia: (centro lungo il percorso, mezza lunghezza).
        var occupied = new Dictionary<long, List<Vector2>>();
        foreach (RoadLaneSpan span in details.laneSpans)
        {
            List<TrafficLane> lanes = Lanes(span.section);
            for (int l = 0; l < lanes.Count; l++)
            {
                TrafficLane lane = lanes[l];
                if (lane.parking) plan.parkingLanes++; else plan.drivingLanes++;
                long key = ((long)span.segmentId << 8) | (uint)l;
                if (!occupied.TryGetValue(key, out List<Vector2> taken)) occupied[key] = taken = new List<Vector2>();

                for (int r = 0; r < rules.Count; r++)
                {
                    TrafficRule rule = rules[r];
                    if (rule == null || !rule.enabled || rule.prefabs == null || rule.prefabs.Count == 0) continue;
                    if (!rule.MatchesLevel(span.level)) continue;
                    if (lane.parking != (rule.placement == TrafficPlacement.ParkingLanes)) continue;
                    int laneSeed = Hash(seed, r, span.segmentId, l);
                    if (lane.parking) PlaceParked(plan, span, lane, rule, r, laneSeed, taken);
                    else PlaceDriving(plan, span, lane, rule, r, laneSeed, taken, QueueChance(span, lane, junctions));
                }
            }
        }
        return plan;
    }

    private static void PlaceDriving(TrafficPlan plan, RoadLaneSpan span, TrafficLane lane, TrafficRule rule,
        int ruleIndex, int seed, List<Vector2> taken, float queueChance)
    {
        float halfLength = rule.vehicleLength * 0.5f;
        float min = span.from + halfLength, max = span.to - halfLength;
        if (max < min) return;

        // Coda alla linea di stop del nodo verso cui si viaggia.
        if (queueChance > 0f && Random01(seed, 1) < rule.queueProbability * queueChance)
        {
            int queue = 1 + Mathf.Min(rule.maxQueue - 1, (int)(Random01(seed, 2) * rule.maxQueue));
            for (int k = 0; k < queue; k++)
            {
                float back = StopMargin + halfLength + k * (rule.vehicleLength + rule.gap);
                float s = lane.direction > 0 ? span.to - back : span.from + back;
                if (s < min || s > max) break;
                if (!IsFree(taken, s, halfLength, rule.gap * 0.5f)) break;
                Add(plan, span, lane, rule, ruleIndex, seed, 100 + k, s, taken, halfLength, false, true);
            }
        }

        // Veicoli sparsi in marcia.
        int target = Mathf.RoundToInt((max - min) / 100f * rule.density + Random01(seed, 3) - 0.5f);
        int attempts = target * 6;
        int placed = 0;
        for (int n = 0; n < attempts && placed < target; n++)
        {
            float s = Mathf.Lerp(min, max, Random01(seed, 1000 + n));
            if (!IsFree(taken, s, halfLength, rule.movingGap * 0.5f)) continue;
            Add(plan, span, lane, rule, ruleIndex, seed, 2000 + n, s, taken, halfLength, false, false);
            placed++;
        }
    }

    /// <summary>Quanto è probabile una coda alla fine della corsia (1 = come la regola, 0 = mai).</summary>
    private static float QueueChance(RoadLaneSpan span, TrafficLane lane, JunctionControlMap junctions)
    {
        int node = lane.direction > 0 ? span.endNodeId : span.startNodeId;
        int degree = lane.direction > 0 ? span.endDegree : span.startDegree;
        if (degree < 3) return 0f;
        if (junctions == null) return 1f;
        if (!junctions.TryGetControl(node, out JunctionControl control)) return 1f;
        if (!junctions.ArmStops(node, span.segmentId)) return 0f;
        return control == JunctionControl.Yield ? 0.35f : control == JunctionControl.Signal ? 1f : 0.6f;
    }

    private static void PlaceParked(TrafficPlan plan, RoadLaneSpan span, TrafficLane lane, TrafficRule rule,
        int ruleIndex, int seed, List<Vector2> taken)
    {
        float halfLength = rule.vehicleLength * 0.5f;
        float pitch = rule.vehicleLength + rule.gap;
        float start = span.from + rule.endClearance + halfLength;
        float end = span.to - rule.endClearance - halfLength;
        int slot = 0;
        for (float s = start; s <= end + 1e-3f; s += pitch, slot++)
        {
            if (Random01(seed, 3000 + slot) >= rule.occupancy) continue;
            float jitter = (Random01(seed, 4000 + slot) - 0.5f) * Mathf.Min(rule.gap, 0.6f);
            float at = Mathf.Clamp(s + jitter, start, end);
            if (!IsFree(taken, at, halfLength, 0.2f)) continue;
            Add(plan, span, lane, rule, ruleIndex, seed, 5000 + slot, at, taken, halfLength, true, false);
        }
    }

    private static void Add(TrafficPlan plan, RoadLaneSpan span, TrafficLane lane, TrafficRule rule, int ruleIndex,
        int seed, int salt, float s, List<Vector2> taken, float halfLength, bool parked, bool queued)
    {
        RoadDetailGeometry.SampleAt(span.points, s, out Vector3 point, out Vector2 direction);
        var left = new Vector2(-direction.y, direction.x);
        float lateral = lane.lateral + (Random01(seed, salt * 3 + 1) - 0.5f) * 2f * rule.lateralJitter;
        Vector2 flat = new Vector2(point.x, point.z) + left * lateral;
        Vector2 forward = direction * lane.direction;
        float yaw = Mathf.Atan2(forward.x, forward.y) * Mathf.Rad2Deg
                    + (Random01(seed, salt * 3 + 2) - 0.5f) * 2f * rule.yawJitter;

        plan.vehicles.Add(new TrafficInstance
        {
            ruleIndex = ruleIndex,
            prefabIndex = Mathf.Min(rule.prefabs.Count - 1, (int)(Random01(seed, salt * 3) * rule.prefabs.Count)),
            position = new Vector3(flat.x, point.y, flat.y),
            rotation = YawRotation(yaw),
            segmentId = span.segmentId,
            laneOffset = lane.lateral,
            parked = parked,
            queued = queued
        });
        taken.Add(new Vector2(s, halfLength));
        plan.placedPerRule[ruleIndex]++;
    }

    private static bool IsFree(List<Vector2> taken, float s, float halfLength, float clearance)
    {
        foreach (Vector2 other in taken)
            if (Mathf.Abs(other.x - s) < other.y + halfLength + clearance) return false;
        return true;
    }

    private static Quaternion YawRotation(float degrees)
    {
        float half = degrees * Mathf.Deg2Rad * 0.5f;
        return new Quaternion(0f, Mathf.Sin(half), 0f, Mathf.Cos(half));
    }

    private static int Hash(int seed, int rule, int segment, int lane)
    {
        unchecked
        {
            uint h = 2166136261u;
            h = (h ^ (uint)seed) * 16777619u;
            h = (h ^ (uint)rule) * 16777619u;
            h = (h ^ (uint)segment) * 16777619u;
            h = (h ^ (uint)lane) * 16777619u;
            return (int)h;
        }
    }

    private static float Random01(int seed, int salt)
    {
        unchecked
        {
            uint x = (uint)seed ^ ((uint)salt * 0x9E3779B9u);
            x ^= x >> 16; x *= 0x7FEB352Du;
            x ^= x >> 15; x *= 0x846CA68Bu;
            x ^= x >> 16;
            return (x & 0x00FFFFFFu) / 16777216f;
        }
    }
}
}
