using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Config;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Editor.Plugins.Default
{
[CityPlugin(
    "bsc.american.zoning",
    "American Zoning",
    CityPluginCategory.Zoning,
    "Zoning multicriterio per distanza, continuità spaziale e accesso alle arterie.")]
public class AmericanZoningPlugin : IZoningAssignmentPlugin
{
    private sealed class Arterial
    {
        public Vector3 a;
        public Vector3 b;
        public float strength;
    }

    public CityGenerationReport AssignZoning(CityGenerationContext context)
    {
        var report = new CityGenerationReport { warnings = new List<string>() };
        AmericanCityConfig config = context.GetConfig<AmericanCityConfig>();
        CityData data = context.cityData != null
            ? context.cityData
            : context.manager != null ? context.manager.GetCityData() : null;
        if (context.manager == null || config == null || data == null)
        {
            report.warnings.Add("CityManager, CityData o AmericanCityConfig non assegnato.");
            return report;
        }

        Undo.RecordObject(data, "Assign Procedural Zoning");
        float cellSize = Mathf.Max(50f, config.majorGridSpacing * 0.5f);
        Dictionary<Vector2Int, List<Arterial>> arterialGrid = BuildArterialGrid(data, cellSize);
        float radius = Mathf.Max(1f, config.maxGenerationRadius);
        UpdateDensityCenters(data, config);

        int count = data.blocks.Count;
        var zones = new ZoneType[count];
        var pinned = new bool[count];
        var locked = new bool[count];
        int unmapped = 0;
        int poleZoned = 0;
        int arterialZoned = 0;
        int parkZoned = 0;
        for (int i = 0; i < count; i++)
        {
            CityBlock block = data.blocks[i];
            if (block == null) { locked[i] = pinned[i] = true; continue; }
            // I blocchi bloccati conservano zona e lotti scelti a mano.
            if (block.layoutLocked)
            {
                zones[i] = block.zoning;
                locked[i] = pinned[i] = true;
                continue;
            }

            Vector3 center = block.GetCenter();
            float radialPercent = FlatDistance(center, config.centerWorldPosition) / radius * 100f;

            // Centri di quartiere: la fascia è la più centrale tra città e poli.
            float basePercent = radialPercent;
            if (config.zoningPoles != null)
            {
                for (int p = 0; p < config.zoningPoles.Count; p++)
                {
                    ZoningPole pole = config.zoningPoles[p];
                    if (pole == null || pole.zone != null) continue;
                    float t = Mathf.Clamp01(FlatDistance(center, pole.position) / Mathf.Max(1f, pole.radius));
                    basePercent = Mathf.Min(basePercent, Mathf.Lerp(pole.peakPercent, 100f, t));
                }
            }

            float frequency = 1f / Mathf.Max(200f, config.majorGridSpacing * 1.5f);
            float noise = Mathf.PerlinNoise(
                (center.x + config.randomSeed * 37.17f) * frequency,
                (center.z - config.randomSeed * 19.73f) * frequency) * 2f - 1f;
            float arterialInfluence = GetArterialInfluence(
                center, arterialGrid, cellSize, Mathf.Max(80f, config.majorGridSpacing * 0.65f));

            float effectivePercent = basePercent + noise * config.zoningNoisePercent -
                                     arterialInfluence * config.arterialZoningPullPercent;
            float effectiveDistance = Mathf.Max(0f, effectivePercent) * radius / 100f;
            ZoneType zone = config.GetZoneTypeForDistance(effectiveDistance);

            // Poli con zona imposta: vince il primo della lista che copre l'isolato.
            ZoneType poleZone = GetPoleZone(config, center);
            if (poleZone != null)
            {
                zone = poleZone;
                pinned[i] = true;
                poleZoned++;
            }
            else if (config.arterialZone != null &&
                     arterialInfluence >= config.arterialZoneMinInfluence &&
                     radialPercent <= config.arterialZoneMaxRadiusPercent)
            {
                zone = config.arterialZone;
                pinned[i] = true;
                arterialZoned++;
            }

            else if (config.parkZone != null && config.parkBlockShare > 0f && IsParkBlock(config, block))
            {
                zone = config.parkZone;
                pinned[i] = true;
                parkZoned++;
            }

            if (zone == null) unmapped++;
            zones[i] = zone;
        }

        // Vicinato: smussatura per maggioranza, poi le regole di conflitto.
        int smoothed = 0;
        int conflicts = 0;
        if (config.zoningSmoothingIterations > 0 ||
            (config.zoneConflictRules != null && config.zoneConflictRules.Count > 0))
        {
            List<List<CityBlockNeighbour>> adjacency = CityZoningUtility.BuildAdjacency(data.blocks);
            smoothed = CityZoningUtility.Smooth(
                zones, adjacency, pinned, config.zoningSmoothingThreshold, config.zoningSmoothingIterations);
            conflicts = CityZoningUtility.ApplyConflictRules(zones, adjacency, locked, config.zoneConflictRules);
        }

        for (int i = 0; i < count; i++)
        {
            CityBlock block = data.blocks[i];
            if (block == null || locked[i] || zones[i] == null) continue;
            block.zoning = zones[i];
            report.blocksZoned++;
        }

        if (unmapped > 0)
            report.warnings.Add($"{unmapped} blocchi non hanno trovato una ZoneType nelle fasce configurate.");
        if (poleZoned > 0 || arterialZoned > 0 || parkZoned > 0 || smoothed > 0 || conflicts > 0)
            report.warnings.Add($"Zoning: {poleZoned} isolati dai poli, {arterialZoned} lungo le arterie, " +
                                $"{parkZoned} parchi, {smoothed} smussati, {conflicts} corretti per conflitto.");
        EditorUtility.SetDirty(data);
        SceneView.RepaintAll();
        return report;
    }

    /// <summary>Isolato-parco: estrazione stabile per isolato (non dipende dall'ordine dei blocchi).</summary>
    private static bool IsParkBlock(AmericanCityConfig config, CityBlock block)
    {
        float area = block.GetArea();
        if (area < config.parkMinBlockArea) return false;
        if (config.parkMaxBlockArea > 0f && area > config.parkMaxBlockArea) return false;
        Vector2Int key = block.GetStableKey();
        unchecked
        {
            uint x = (uint)key.x * 0x9E3779B9u ^ (uint)key.y * 0x85EBCA6Bu ^ (uint)config.randomSeed * 0xC2B2AE35u ^ 0x7F4A7C15u;
            x ^= x >> 16; x *= 0x7FEB352Du;
            x ^= x >> 15; x *= 0x846CA68Bu;
            x ^= x >> 16;
            return (x & 0x00FFFFFFu) / 16777216f < config.parkBlockShare;
        }
    }

    /// <summary>Salva centro città e centri di quartiere per il modello delle altezze.</summary>
    private static void UpdateDensityCenters(CityData data, AmericanCityConfig config)
    {
        data.densityCenters = config.BuildDensityCenters();
    }

    private static ZoneType GetPoleZone(AmericanCityConfig config, Vector3 center)
    {
        if (config.zoningPoles == null) return null;
        for (int p = 0; p < config.zoningPoles.Count; p++)
        {
            ZoningPole pole = config.zoningPoles[p];
            if (pole == null || pole.zone == null) continue;
            float t = FlatDistance(center, pole.position) / Mathf.Max(1f, pole.radius);
            if (t >= 1f) continue;
            // Bordo irregolare: il limite oscilla di ±15% del raggio in modo deterministico.
            float jitter = CitySeed.ValueSigned(config.randomSeed, Mathf.RoundToInt(center.x), Mathf.RoundToInt(center.z), 51 + p);
            if (t <= Mathf.Clamp01(pole.strength + jitter * 0.15f)) return pole.zone;
        }
        return null;
    }

    private static Dictionary<Vector2Int, List<Arterial>> BuildArterialGrid(CityData data, float cellSize)
    {
        var nodes = new Dictionary<int, CityNode>(data.nodes.Count);
        for (int i = 0; i < data.nodes.Count; i++)
            if (data.nodes[i] != null) nodes[data.nodes[i].id] = data.nodes[i];

        var grid = new Dictionary<Vector2Int, List<Arterial>>();
        for (int i = 0; i < data.segments.Count; i++)
        {
            CitySegment segment = data.segments[i];
            RoadProfile profile = segment != null ? segment.roadProfile : null;
            if (profile == null || profile.hierarchyLevel < RoadHierarchyLevel.MainRoad) continue;
            CityNode a;
            CityNode b;
            if (!nodes.TryGetValue(segment.nodeA_ID, out a) || !nodes.TryGetValue(segment.nodeB_ID, out b)) continue;
            var arterial = new Arterial
            {
                a = a.position,
                b = b.position,
                strength = profile.hierarchyLevel == RoadHierarchyLevel.Highway ? 1f : 0.65f
            };
            int minX = Mathf.FloorToInt(Mathf.Min(arterial.a.x, arterial.b.x) / cellSize) - 1;
            int maxX = Mathf.FloorToInt(Mathf.Max(arterial.a.x, arterial.b.x) / cellSize) + 1;
            int minZ = Mathf.FloorToInt(Mathf.Min(arterial.a.z, arterial.b.z) / cellSize) - 1;
            int maxZ = Mathf.FloorToInt(Mathf.Max(arterial.a.z, arterial.b.z) / cellSize) + 1;
            for (int x = minX; x <= maxX; x++)
            for (int z = minZ; z <= maxZ; z++)
            {
                Vector2Int key = new Vector2Int(x, z);
                List<Arterial> bucket;
                if (!grid.TryGetValue(key, out bucket))
                {
                    bucket = new List<Arterial>();
                    grid[key] = bucket;
                }
                bucket.Add(arterial);
            }
        }
        return grid;
    }

    private static float GetArterialInfluence(
        Vector3 point,
        IReadOnlyDictionary<Vector2Int, List<Arterial>> grid,
        float cellSize,
        float influenceRadius)
    {
        Vector2Int cell = new Vector2Int(
            Mathf.FloorToInt(point.x / cellSize),
            Mathf.FloorToInt(point.z / cellSize));
        List<Arterial> candidates;
        if (!grid.TryGetValue(cell, out candidates)) return 0f;
        float best = 0f;
        for (int i = 0; i < candidates.Count; i++)
        {
            float distance = DistanceToSegmentXZ(point, candidates[i].a, candidates[i].b);
            float falloff = 1f - Mathf.Clamp01(distance / influenceRadius);
            best = Mathf.Max(best, falloff * candidates[i].strength);
        }
        return best;
    }

    private static float DistanceToSegmentXZ(Vector3 point, Vector3 a, Vector3 b)
    {
        Vector2 p = new Vector2(point.x, point.z);
        Vector2 p0 = new Vector2(a.x, a.z);
        Vector2 delta = new Vector2(b.x - a.x, b.z - a.z);
        float t = delta.sqrMagnitude > 0.0001f
            ? Mathf.Clamp01(Vector2.Dot(p - p0, delta) / delta.sqrMagnitude)
            : 0f;
        return Vector2.Distance(p, p0 + delta * t);
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x;
        float z = a.z - b.z;
        return Mathf.Sqrt(x * x + z * z);
    }
}
}
