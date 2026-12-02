using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Config;
using BSCCityBuilder.Plugins;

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
        int unmapped = 0;
        for (int i = 0; i < data.blocks.Count; i++)
        {
            CityBlock block = data.blocks[i];
            if (block == null) continue;
            Vector3 center = block.GetCenter();
            float radialPercent = FlatDistance(center, config.centerWorldPosition) /
                                  Mathf.Max(1f, config.maxGenerationRadius) * 100f;

            float frequency = 1f / Mathf.Max(200f, config.majorGridSpacing * 1.5f);
            float noise = Mathf.PerlinNoise(
                (center.x + config.randomSeed * 37.17f) * frequency,
                (center.z - config.randomSeed * 19.73f) * frequency) * 2f - 1f;
            float arterialInfluence = GetArterialInfluence(
                center, arterialGrid, cellSize, Mathf.Max(80f, config.majorGridSpacing * 0.65f));

            float effectivePercent = radialPercent + noise * config.zoningNoisePercent -
                                     arterialInfluence * config.arterialZoningPullPercent;
            float effectiveDistance = Mathf.Max(0f, effectivePercent) *
                                      Mathf.Max(1f, config.maxGenerationRadius) / 100f;
            ZoneType zone = config.GetZoneTypeForDistance(effectiveDistance);
            if (zone == null)
            {
                unmapped++;
                continue;
            }
            block.zoning = zone;
            report.blocksZoned++;
        }

        if (unmapped > 0)
            report.warnings.Add($"{unmapped} blocchi non hanno trovato una ZoneType nelle fasce configurate.");
        EditorUtility.SetDirty(data);
        SceneView.RepaintAll();
        return report;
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
