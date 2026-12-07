using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Config;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Generation
{
/// <summary>Dove sta la città: centro, raggio e scala della rete per le regole di zoning.</summary>
public sealed class CityZoningContext
{
    public Vector3 center;
    public float radius = 1000f;
    /// <summary>Passo tipico delle strade principali: regola il rumore e il raggio d'influenza delle arterie.</summary>
    public float gridSpacing = 200f;
    public int seed;
    public IList<ZoningPole> poles;

    /// <summary>
    /// Contesto per una rete disegnata a mano: centro = baricentro dei nodi, raggio = nodo più lontano,
    /// passo = lunghezza mediana delle strade principali (o di tutte, se non ce ne sono).
    /// </summary>
    public static CityZoningContext FromNetwork(CityData data, int seed)
    {
        var context = new CityZoningContext { seed = seed };
        if (data == null || data.nodes.Count == 0) return context;

        Vector3 sum = Vector3.zero;
        int count = 0;
        var positions = new Dictionary<int, Vector3>(data.nodes.Count);
        foreach (CityNode node in data.nodes)
        {
            if (node == null) continue;
            sum += node.position;
            count++;
            positions[node.id] = node.position;
        }
        if (count == 0) return context;
        context.center = sum / count;
        float radius = 0f;
        foreach (Vector3 position in positions.Values)
            radius = Mathf.Max(radius, Flat(position, context.center));
        context.radius = Mathf.Max(50f, radius);

        var main = new List<float>();
        var all = new List<float>();
        foreach (CitySegment segment in data.segments)
        {
            if (segment == null) continue;
            if (!positions.TryGetValue(segment.nodeA_ID, out Vector3 a) || !positions.TryGetValue(segment.nodeB_ID, out Vector3 b)) continue;
            float length = Flat(a, b);
            all.Add(length);
            if (segment.roadProfile != null && segment.roadProfile.hierarchyLevel >= RoadHierarchyLevel.MainRoad) main.Add(length);
        }
        List<float> source = main.Count > 0 ? main : all;
        if (source.Count > 0)
        {
            source.Sort();
            context.gridSpacing = Mathf.Clamp(source[source.Count / 2] * (main.Count > 0 ? 1f : 2f), 60f, 1000f);
        }
        return context;
    }

    internal static float Flat(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x, z = a.z - b.z;
        return Mathf.Sqrt(x * x + z * z);
    }
}

public sealed class CityZoningResult
{
    public int zoned;
    public int unmapped;
    public int poleZoned;
    public int arterialZoned;
    public int parkZoned;
    public int smoothed;
    public int conflicts;
    public int locked;

    public override string ToString()
    {
        string text = $"Zone: {zoned} isolati ({arterialZoned} lungo le arterie, {parkZoned} parchi, {poleZoned} dai poli, " +
                      $"{smoothed} smussati, {conflicts} corretti per conflitto)";
        if (locked > 0) text += $", {locked} bloccati lasciati com'erano";
        if (unmapped > 0) text += $"\n{unmapped} isolati senza zona: controlla le fasce dello stile.";
        return text;
    }
}

/// <summary>
/// Assegna le zone agli isolati secondo le regole di uno stile: fasce dal centro con rumore, attrazione e
/// zona delle arterie, poli, parchi, smussatura e conflitti di vicinato. Gli isolati bloccati
/// (<see cref="CityBlock.layoutLocked"/>) restano invariati. Deterministico per seme.
/// </summary>
public static class CityZoningEngine
{
    private sealed class Arterial
    {
        public Vector3 a;
        public Vector3 b;
        public float strength;
    }

    public static CityZoningResult Assign(CityData data, CityZoningRules rules, CityZoningContext context)
    {
        CityZoningResult result = Compute(data, rules, context, out ZoneType[] zones, out bool[] locked);
        if (zones == null) return result;
        for (int i = 0; i < zones.Length; i++)
        {
            CityBlock block = data.blocks[i];
            if (block == null || locked[i] || zones[i] == null) continue;
            block.zoning = zones[i];
            result.zoned++;
        }
        return result;
    }

    /// <summary>
    /// Zone che <see cref="Assign"/> darebbe agli isolati, senza cambiarli (indice = indice in data.blocks).
    /// Gli isolati bloccati tengono la loro zona.
    /// </summary>
    public static CityZoningResult Preview(CityData data, CityZoningRules rules, CityZoningContext context, out ZoneType[] zones)
    {
        CityZoningResult result = Compute(data, rules, context, out zones, out _);
        if (zones != null)
            foreach (ZoneType zone in zones) if (zone != null) result.zoned++;
        return result;
    }

    private static CityZoningResult Compute(CityData data, CityZoningRules rules, CityZoningContext context,
        out ZoneType[] zones, out bool[] locked)
    {
        var result = new CityZoningResult();
        zones = null;
        locked = null;
        if (data == null || rules == null || context == null) return result;

        float cellSize = Mathf.Max(50f, context.gridSpacing * 0.5f);
        Dictionary<Vector2Int, List<Arterial>> arterialGrid = BuildArterialGrid(data, cellSize);
        float radius = Mathf.Max(1f, context.radius);
        float frequency = 1f / Mathf.Max(200f, context.gridSpacing * 1.5f);
        float influenceRadius = Mathf.Max(80f, context.gridSpacing * 0.65f);

        int count = data.blocks.Count;
        zones = new ZoneType[count];
        var pinned = new bool[count];
        locked = new bool[count];
        bool parks = rules.parkZone != null && rules.parkBlockShare > 0f;
        var parkCandidates = new List<(int index, float draw)>();
        for (int i = 0; i < count; i++)
        {
            CityBlock block = data.blocks[i];
            if (block == null) { locked[i] = pinned[i] = true; continue; }
            if (block.layoutLocked)
            {
                zones[i] = block.zoning;
                locked[i] = pinned[i] = true;
                result.locked++;
                continue;
            }

            // Punto interno dell'isolato: per gli isolati concavi la media dei vertici può cadere in un altro isolato.
            Vector3 center = CityPolygonFill.InteriorPoint(block.vertices);
            float radialPercent = CityZoningContext.Flat(center, context.center) / radius * 100f;

            float basePercent = radialPercent;
            if (context.poles != null)
            {
                foreach (ZoningPole pole in context.poles)
                {
                    if (pole == null || pole.zone != null) continue;
                    float t = Mathf.Clamp01(CityZoningContext.Flat(center, pole.position) / Mathf.Max(1f, pole.radius));
                    basePercent = Mathf.Min(basePercent, Mathf.Lerp(pole.peakPercent, 100f, t));
                }
            }

            float noise = Mathf.PerlinNoise(
                (center.x + context.seed * 37.17f) * frequency,
                (center.z - context.seed * 19.73f) * frequency) * 2f - 1f;
            float arterialInfluence = ArterialInfluence(center, arterialGrid, cellSize, influenceRadius);

            float effectivePercent = Mathf.Max(0f, basePercent + noise * rules.noisePercent - arterialInfluence * rules.arterialPullPercent);
            ZoneType zone = rules.ZoneForPercent(effectivePercent);

            ZoneType poleZone = PoleZone(context, center);
            if (poleZone != null)
            {
                zone = poleZone;
                pinned[i] = true;
                result.poleZoned++;
            }
            else if (rules.arterialZone != null && arterialInfluence >= rules.arterialMinInfluence &&
                     radialPercent <= rules.arterialMaxRadiusPercent)
            {
                zone = rules.arterialZone;
                pinned[i] = true;
                result.arterialZoned++;
            }
            else if (parks && IsParkEligible(rules, block))
            {
                float draw = ParkDraw(block, context.seed);
                if (draw < rules.parkBlockShare)
                {
                    zone = rules.parkZone;
                    pinned[i] = true;
                    result.parkZoned++;
                }
                else parkCandidates.Add((i, draw));
            }

            if (zone == null) result.unmapped++;
            zones[i] = zone;
        }

        // Parchi garantiti: gli isolati adatti con l'estrazione più bassa, così il risultato resta stabile.
        if (parks && result.parkZoned < rules.parkMinCount && parkCandidates.Count > 0)
        {
            parkCandidates.Sort((a, b) => a.draw.CompareTo(b.draw));
            for (int c = 0; c < parkCandidates.Count && result.parkZoned < rules.parkMinCount; c++)
            {
                int i = parkCandidates[c].index;
                if (zones[i] == null) result.unmapped--;
                zones[i] = rules.parkZone;
                pinned[i] = true;
                result.parkZoned++;
            }
        }

        if (rules.smoothingIterations > 0 || (rules.conflictRules != null && rules.conflictRules.Count > 0))
        {
            List<List<CityBlockNeighbour>> adjacency = CityZoningUtility.BuildAdjacency(data.blocks);
            result.smoothed = CityZoningUtility.Smooth(zones, adjacency, pinned, rules.smoothingThreshold, rules.smoothingIterations);
            result.conflicts = CityZoningUtility.ApplyConflictRules(zones, adjacency, locked, rules.conflictRules);
        }

        return result;
    }

    /// <summary>Isolato-parco: estrazione stabile per isolato (non dipende dall'ordine dei blocchi).</summary>
    public static bool IsParkBlock(CityZoningRules rules, CityBlock block, int seed)
    {
        return IsParkEligible(rules, block) && ParkDraw(block, seed) < rules.parkBlockShare;
    }

    /// <summary>True se l'area dell'isolato rientra nei limiti dei parchi.</summary>
    public static bool IsParkEligible(CityZoningRules rules, CityBlock block)
    {
        float area = block.GetArea();
        if (area < rules.parkMinBlockArea) return false;
        return rules.parkMaxBlockArea <= 0f || area <= rules.parkMaxBlockArea;
    }

    /// <summary>Estrazione stabile in [0, 1) per isolato: sotto la quota dei parchi l'isolato diventa parco.</summary>
    public static float ParkDraw(CityBlock block, int seed)
    {
        Vector2Int key = block.GetStableKey();
        unchecked
        {
            uint x = (uint)key.x * 0x9E3779B9u ^ (uint)key.y * 0x85EBCA6Bu ^ (uint)seed * 0xC2B2AE35u ^ 0x7F4A7C15u;
            x ^= x >> 16; x *= 0x7FEB352Du;
            x ^= x >> 15; x *= 0x846CA68Bu;
            x ^= x >> 16;
            return (x & 0x00FFFFFFu) / 16777216f;
        }
    }

    private static ZoneType PoleZone(CityZoningContext context, Vector3 center)
    {
        if (context.poles == null) return null;
        for (int p = 0; p < context.poles.Count; p++)
        {
            ZoningPole pole = context.poles[p];
            if (pole == null || pole.zone == null) continue;
            float t = CityZoningContext.Flat(center, pole.position) / Mathf.Max(1f, pole.radius);
            if (t >= 1f) continue;
            // Bordo irregolare: il limite oscilla di ±15% del raggio in modo deterministico.
            float jitter = CitySeed.ValueSigned(context.seed, Mathf.RoundToInt(center.x), Mathf.RoundToInt(center.z), 51 + p);
            if (t <= Mathf.Clamp01(pole.strength + jitter * 0.15f)) return pole.zone;
        }
        return null;
    }

    private static Dictionary<Vector2Int, List<Arterial>> BuildArterialGrid(CityData data, float cellSize)
    {
        var nodes = new Dictionary<int, CityNode>(data.nodes.Count);
        foreach (CityNode node in data.nodes)
            if (node != null) nodes[node.id] = node;

        var grid = new Dictionary<Vector2Int, List<Arterial>>();
        foreach (CitySegment segment in data.segments)
        {
            RoadProfile profile = segment != null ? segment.roadProfile : null;
            if (profile == null || profile.hierarchyLevel < RoadHierarchyLevel.MainRoad) continue;
            if (!nodes.TryGetValue(segment.nodeA_ID, out CityNode a) || !nodes.TryGetValue(segment.nodeB_ID, out CityNode b)) continue;
            var arterial = new Arterial
            {
                a = a.position, b = b.position,
                strength = profile.hierarchyLevel == RoadHierarchyLevel.Highway ? 1f : 0.65f
            };
            int minX = Mathf.FloorToInt(Mathf.Min(arterial.a.x, arterial.b.x) / cellSize) - 1;
            int maxX = Mathf.FloorToInt(Mathf.Max(arterial.a.x, arterial.b.x) / cellSize) + 1;
            int minZ = Mathf.FloorToInt(Mathf.Min(arterial.a.z, arterial.b.z) / cellSize) - 1;
            int maxZ = Mathf.FloorToInt(Mathf.Max(arterial.a.z, arterial.b.z) / cellSize) + 1;
            for (int x = minX; x <= maxX; x++)
            for (int z = minZ; z <= maxZ; z++)
            {
                var key = new Vector2Int(x, z);
                if (!grid.TryGetValue(key, out List<Arterial> bucket)) grid[key] = bucket = new List<Arterial>();
                bucket.Add(arterial);
            }
        }
        return grid;
    }

    private static float ArterialInfluence(Vector3 point, Dictionary<Vector2Int, List<Arterial>> grid, float cellSize, float influenceRadius)
    {
        var cell = new Vector2Int(Mathf.FloorToInt(point.x / cellSize), Mathf.FloorToInt(point.z / cellSize));
        if (!grid.TryGetValue(cell, out List<Arterial> candidates)) return 0f;
        float best = 0f;
        foreach (Arterial arterial in candidates)
        {
            float distance = DistanceToSegmentXZ(point, arterial.a, arterial.b);
            best = Mathf.Max(best, (1f - Mathf.Clamp01(distance / influenceRadius)) * arterial.strength);
        }
        return best;
    }

    private static float DistanceToSegmentXZ(Vector3 point, Vector3 a, Vector3 b)
    {
        var p = new Vector2(point.x, point.z);
        var p0 = new Vector2(a.x, a.z);
        var delta = new Vector2(b.x - a.x, b.z - a.z);
        float t = delta.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector2.Dot(p - p0, delta) / delta.sqrMagnitude) : 0f;
        return Vector2.Distance(p, p0 + delta * t);
    }

    /// <summary>Regole equivalenti ai campi di zoning di una configurazione americana (per le città senza stile).</summary>
    public static CityZoningRules RulesFrom(AmericanCityConfig config)
    {
        var rules = new CityZoningRules
        {
            noisePercent = config.zoningNoisePercent,
            arterialPullPercent = config.arterialZoningPullPercent,
            arterialZone = config.arterialZone,
            arterialMinInfluence = config.arterialZoneMinInfluence,
            arterialMaxRadiusPercent = config.arterialZoneMaxRadiusPercent,
            parkZone = config.parkZone,
            parkBlockShare = config.parkBlockShare,
            parkMinBlockArea = config.parkMinBlockArea,
            parkMaxBlockArea = config.parkMaxBlockArea,
            smoothingIterations = config.zoningSmoothingIterations,
            smoothingThreshold = config.zoningSmoothingThreshold,
            conflictRules = config.zoneConflictRules ?? new List<ZoneConflictRule>()
        };
        if (config.zoneRings != null)
            foreach (ZoneRing ring in config.zoneRings)
                if (ring != null)
                    rules.bands.Add(new CityZoneBand { label = ring.label, maxRadiusPercent = ring.maxRadiusPercent, zone = ring.zoneType });
        return rules;
    }

    /// <summary>
    /// Contesto di zoning di una città: quello della configurazione americana se la città ne usa una (come in
    /// generazione), altrimenti ricavato dalla rete. Così generazione, "Costruisci città" e anteprima danno le stesse zone.
    /// </summary>
    public static CityZoningContext ContextFor(CityData data, CityConfig config)
    {
        if (config is AmericanCityConfig american) return ContextFrom(american);
        return CityZoningContext.FromNetwork(data, data != null ? data.lotLayoutSeed : 0);
    }

    public static CityZoningContext ContextFrom(AmericanCityConfig config)
    {
        return new CityZoningContext
        {
            center = config.centerWorldPosition,
            radius = Mathf.Max(1f, config.maxGenerationRadius),
            gridSpacing = config.majorGridSpacing,
            seed = config.randomSeed,
            poles = config.zoningPoles
        };
    }
}
}
