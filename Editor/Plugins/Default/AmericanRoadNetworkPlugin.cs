using UnityEngine;
using UnityEditor;
using System;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Config;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Plugins;

namespace BSCCityBuilder.Editor.Plugins.Default
{
[CityPlugin("bsc.american.road-network", "American Road Network", CityPluginCategory.RoadNetwork, "Generazione rete stradale in stile americano.")]
public class AmericanRoadNetworkPlugin : IRoadNetworkGenerationPlugin
{
    public CityGenerationReport GenerateRoadNetwork(CityGenerationContext context)
    {
        CityGenerationReport report = new CityGenerationReport { warnings = new List<string>() };
        AmericanCityConfig config = context.GetConfig<AmericanCityConfig>();
        if (context.manager == null || config == null)
        {
            report.warnings.Add("CityManager o AmericanCityConfig non assegnati.");
            return report;
        }

        CityData cityData = context.cityData != null ? context.cityData : context.manager.GetCityData();
        if (cityData == null)
        {
            report.warnings.Add("CityData non assegnato nel CityManager.");
            return report;
        }

        CityGenerationProgress.Report(0.08f, "Creazione del centro città...");
        GenerateRoadNetworkGrid(context.manager, config, ref report);
        int removedOrphans = RemoveOrphanNodes(cityData);
        if (removedOrphans > 0) context.manager.InvalidateBulkNodeSpatialIndex();
        report.nodesCreated = Mathf.Max(0, report.nodesCreated - removedOrphans);

        EditorUtility.SetDirty(cityData);
        SceneView.RepaintAll();
        return report;
    }

    private static CityNode GetOrCreateNode(CityManager manager, Vector3 position, float mergeThreshold, ref CityGenerationReport report)
    {
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data != null && data.alignNodesToTerrain && Terrain.activeTerrain != null)
        {
            Terrain terrain = Terrain.activeTerrain;
            Vector3 terrainPosition = terrain.transform.position;
            position.y = terrain.SampleHeight(position) + terrainPosition.y + data.nodeTerrainYOffset;
        }
        CityNode existing = manager.FindNearestNode(position, mergeThreshold);
        if (existing != null)
        {
            return existing;
        }

        CityNode node = manager.AddNode(position);
        if (node != null)
        {
            report.nodesCreated++;
        }

        return node;
    }

    private static void ApplyProfile(CitySegment segment, RoadProfile profile)
    {
        if (segment == null || profile == null)
        {
            return;
        }

        segment.roadProfile = profile;
        segment.width = profile.roadWidth;
    }

    private static void GenerateRoadNetworkGrid(CityManager manager, AmericanCityConfig config, ref CityGenerationReport report)
    {
        Vector3 p0 = config.centerWorldPosition;
        float capRadius = config.maxGenerationRadius;
        float merge = Mathf.Max(0.1f, Mathf.Max(config.mergeThreshold, config.snapRadius));

        CityNode centerNode = GetOrCreateNode(manager, p0, merge, ref report);
        if (centerNode == null)
        {
            return;
        }

        CityGenerationProgress.Report(0.15f, "Generazione delle autostrade...");
        GenerateHighways(manager, config, centerNode, p0, capRadius, merge, ref report);
        CityGenerationProgress.Report(0.4f, "Generazione della griglia principale...");
        GenerateMajorGrid(manager, config, p0, capRadius, merge, ref report);

        float localCap = Mathf.Min(capRadius, config.localStreetMaxRadius);
        bool localEnabled = localCap > 0f &&
            config.localStreetSpacing > 0f &&
            config.localStreetSpacing < config.majorGridSpacing * 0.95f;

        if (localEnabled)
        {
            CityGenerationProgress.Report(0.68f, "Generazione delle strade locali...");
            GenerateLocalStreets(manager, config, p0, localCap, merge, ref report);
        }
        CityGenerationProgress.Report(0.95f, "Finalizzazione della rete stradale...");
    }

    private static void GenerateHighways(CityManager manager, AmericanCityConfig config, CityNode centerNode, Vector3 p0, float capRadius, float merge, ref CityGenerationReport report)
    {
        int hwCount = Mathf.Clamp(config.highwayCount, 1, 4);
        float step = Mathf.Max(50f, config.majorGridSpacing);
        RoadProfile profile = config.highwayProfile;

        for (int i = 0; i < hwCount; i++)
        {
            float angleDeg = config.gridRotationDegrees + i * (180f / hwCount);
            float rad = angleDeg * Mathf.Deg2Rad;
            Vector3 dirA = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad)).normalized;

            GenerateHighwayArm(manager, centerNode, p0, dirA, step, capRadius, merge, profile, ref report);
            GenerateHighwayArm(manager, centerNode, p0, -dirA, step, capRadius, merge, profile, ref report);
        }
    }

    private static void GenerateHighwayArm(CityManager manager, CityNode centerNode, Vector3 p0, Vector3 direction, float step, float capRadius, float merge, RoadProfile profile, ref CityGenerationReport report)
    {
        CityNode prevNode = centerNode;
        float dist = step;

        while (dist <= capRadius + step * 0.01f)
        {
            Vector3 pos = p0 + direction * dist;
            CityNode node = GetOrCreateNode(manager, pos, merge, ref report);
            if (node == null)
            {
                break;
            }

            CitySegment seg = manager.AddSegment(prevNode.id, node.id);
            if (seg != null)
            {
                ApplyProfile(seg, profile);
                report.segmentsCreated++;
            }

            prevNode = node;
            dist += step;
        }
    }

    private static void GenerateMajorGrid(CityManager manager, AmericanCityConfig config, Vector3 p0, float capRadius, float merge, ref CityGenerationReport report)
    {
        float spacing = Mathf.Max(50f, config.majorGridSpacing);
        RoadProfile profile = config.majorGridProfile;
        int halfSteps = Mathf.CeilToInt(capRadius / spacing);
        var gridNodes = new Dictionary<(int, int), CityNode>();

        for (int ix = -halfSteps; ix <= halfSteps; ix++)
        {
            for (int iz = -halfSteps; iz <= halfSteps; iz++)
            {
                Vector3 world = ToWorldGrid(config, p0, ix * spacing, iz * spacing);
                float x = world.x;
                float z = world.z;

                if ((x - p0.x) * (x - p0.x) + (z - p0.z) * (z - p0.z) > capRadius * capRadius)
                {
                    continue;
                }

                CityNode node = GetOrCreateNode(manager, new Vector3(x, p0.y, z), merge, ref report);
                if (node != null)
                {
                    gridNodes[(ix, iz)] = node;
                }
            }
        }

        for (int iz = -halfSteps; iz <= halfSteps; iz++)
        {
            for (int ix = -halfSteps; ix < halfSteps; ix++)
            {
                if (!gridNodes.TryGetValue((ix, iz), out CityNode a) || !gridNodes.TryGetValue((ix + 1, iz), out CityNode b))
                {
                    continue;
                }

                CitySegment seg = manager.AddSegment(a.id, b.id);
                if (seg != null)
                {
                    ApplyProfile(seg, profile);
                    report.segmentsCreated++;
                }
            }
        }

        for (int ix = -halfSteps; ix <= halfSteps; ix++)
        {
            for (int iz = -halfSteps; iz < halfSteps; iz++)
            {
                if (!gridNodes.TryGetValue((ix, iz), out CityNode a) || !gridNodes.TryGetValue((ix, iz + 1), out CityNode b))
                {
                    continue;
                }

                CitySegment seg = manager.AddSegment(a.id, b.id);
                if (seg != null)
                {
                    ApplyProfile(seg, profile);
                    report.segmentsCreated++;
                }
            }
        }
    }

    private static float[] GetJitteredPositions(int steps, float total, float nominal, float variation, System.Random rng)
    {
        float[] pos = new float[steps + 1];
        pos[0] = 0f;
        pos[steps] = total;
        float minGap = nominal * 0.20f;

        for (int i = 1; i < steps; i++)
        {
            float center = i * nominal;
            float delta = (float)(rng.NextDouble() * 2.0 - 1.0) * variation * nominal;
            float lo = pos[i - 1] + minGap;
            float hi = total - (steps - i) * minGap;
            pos[i] = Mathf.Clamp(center + delta, lo, hi);
        }

        return pos;
    }

    private static void GenerateLocalStreets(CityManager manager, AmericanCityConfig config, Vector3 p0, float localCap, float merge, ref CityGenerationReport report)
    {
        float majorSpacing = Mathf.Max(50f, config.majorGridSpacing);
        float localSpacing = Mathf.Max(20f, config.localStreetSpacing);
        float variation = Mathf.Clamp01(config.blockSizeVariation);
        RoadProfile profile = config.localStreetProfile;
        int halfMajorSteps = Mathf.CeilToInt(localCap / majorSpacing);

        for (int cx = -halfMajorSteps; cx < halfMajorSteps; cx++)
        {
            for (int cz = -halfMajorSteps; cz < halfMajorSteps; cz++)
            {
                Vector3 cellCenter = ToWorldGrid(
                    config, p0, (cx + 0.5f) * majorSpacing, (cz + 0.5f) * majorSpacing);
                float ccx = cellCenter.x;
                float ccz = cellCenter.z;
                if ((ccx - p0.x) * (ccx - p0.x) + (ccz - p0.z) * (ccz - p0.z) > localCap * localCap)
                {
                    continue;
                }

                float radial01 = Mathf.Clamp01(
                    Mathf.Sqrt((ccx - p0.x) * (ccx - p0.x) + (ccz - p0.z) * (ccz - p0.z)) /
                    Mathf.Max(1f, localCap));
                float densityScale = Mathf.Lerp(
                    config.centerStreetSpacingScale,
                    config.edgeStreetSpacingScale,
                    Mathf.SmoothStep(0f, 1f, radial01));
                float adaptiveSpacing = localSpacing * densityScale;
                int stepsX = Mathf.Max(2, Mathf.RoundToInt(majorSpacing / adaptiveSpacing));
                int stepsZ = Mathf.Max(2, Mathf.RoundToInt(majorSpacing / adaptiveSpacing));
                if (stepsX < 2 && stepsZ < 2)
                {
                    continue;
                }

                var rng = new System.Random(config.randomSeed ^ (cx * 73856093) ^ (cz * 19349663));
                float[] xPos = GetJitteredPositions(stepsX, majorSpacing, majorSpacing / stepsX, variation, rng);
                float[] zPos = GetJitteredPositions(stepsZ, majorSpacing, majorSpacing / stepsZ, variation, rng);

                var localNodes = new Dictionary<(int, int), CityNode>();
                for (int lx = 0; lx <= stepsX; lx++)
                {
                    for (int lz = 0; lz <= stepsZ; lz++)
                    {
                        Vector3 world = ToWorldGrid(
                            config, p0,
                            cx * majorSpacing + xPos[lx],
                            cz * majorSpacing + zPos[lz]);
                        CityNode node = GetOrCreateNode(manager, world, merge, ref report);
                        if (node != null)
                        {
                            localNodes[(lx, lz)] = node;
                        }
                    }
                }

                for (int lz = 1; lz < stepsZ; lz++)
                {
                    if (!KeepLocalStreet(config, cx, cz, lz, true)) continue;
                    for (int lx = 0; lx < stepsX; lx++)
                    {
                        if (!localNodes.TryGetValue((lx, lz), out CityNode a) || !localNodes.TryGetValue((lx + 1, lz), out CityNode b) || a.id == b.id)
                        {
                            continue;
                        }

                        CitySegment seg = manager.AddSegment(a.id, b.id);
                        if (seg != null)
                        {
                            ApplyProfile(seg, profile);
                            report.segmentsCreated++;
                        }
                    }
                }

                for (int lx = 1; lx < stepsX; lx++)
                {
                    if (!KeepLocalStreet(config, cx, cz, lx, false)) continue;
                    for (int lz = 0; lz < stepsZ; lz++)
                    {
                        if (!localNodes.TryGetValue((lx, lz), out CityNode a) || !localNodes.TryGetValue((lx, lz + 1), out CityNode b) || a.id == b.id)
                        {
                            continue;
                        }

                        CitySegment seg = manager.AddSegment(a.id, b.id);
                        if (seg != null)
                        {
                            ApplyProfile(seg, profile);
                            report.segmentsCreated++;
                        }
                    }
                }

                if (config.alleyEnabled && config.alleyProfile != null && config.alleyMaxRadius > 0f &&
                    Mathf.Sqrt((ccx - p0.x) * (ccx - p0.x) + (ccz - p0.z) * (ccz - p0.z)) <= config.alleyMaxRadius)
                {
                    float alleyFrac = Mathf.Clamp(config.alleyPositionFraction, 0.3f, 0.7f);
                    for (int lz = 0; lz < stepsZ; lz++)
                    {
                        float alleyZ = zPos[lz] + (zPos[lz + 1] - zPos[lz]) * alleyFrac;
                        CityNode prevAlley = null;

                        for (int lx = 0; lx <= stepsX; lx++)
                        {
                            Vector3 pos = ToWorldGrid(
                                config, p0,
                                cx * majorSpacing + xPos[lx],
                                cz * majorSpacing + alleyZ);
                            CityNode node = GetOrCreateNode(manager, pos, merge, ref report);
                            if (node == null)
                            {
                                continue;
                            }

                            if (prevAlley != null && prevAlley.id != node.id)
                            {
                                CitySegment seg = manager.AddSegment(prevAlley.id, node.id);
                                if (seg != null)
                                {
                                    ApplyProfile(seg, config.alleyProfile);
                                    report.segmentsCreated++;
                                }
                            }

                            prevAlley = node;
                        }
                    }
                }
            }
        }
    }

    private static Vector3 ToWorldGrid(
        AmericanCityConfig config,
        Vector3 origin,
        float localX,
        float localZ)
    {
        float radians = config.gridRotationDegrees * Mathf.Deg2Rad;
        float cosine = Mathf.Cos(radians);
        float sine = Mathf.Sin(radians);
        return new Vector3(
            origin.x + localX * cosine - localZ * sine,
            origin.y,
            origin.z + localX * sine + localZ * cosine);
    }

    private static bool KeepLocalStreet(
        AmericanCityConfig config,
        int cellX,
        int cellZ,
        int lineIndex,
        bool horizontal)
    {
        if (config.localStreetContinuity >= 0.999f) return true;
        unchecked
        {
            uint hash = 2166136261u;
            hash = (hash ^ (uint)config.randomSeed) * 16777619u;
            hash = (hash ^ (uint)cellX) * 16777619u;
            hash = (hash ^ (uint)cellZ) * 16777619u;
            hash = (hash ^ (uint)lineIndex) * 16777619u;
            hash = (hash ^ (horizontal ? 1u : 0u)) * 16777619u;
            float value = (hash & 0x00FFFFFFu) / 16777216f;
            return value <= config.localStreetContinuity;
        }
    }

    private static int RemoveOrphanNodes(CityData data)
    {
        int removed = 0;
        for (int i = data.nodes.Count - 1; i >= 0; i--)
        {
            CityNode node = data.nodes[i];
            if (node != null && (node.connectedSegmentIDs == null || node.connectedSegmentIDs.Count == 0))
            {
                data.nodes.RemoveAt(i);
                removed++;
            }
        }
        return removed;
    }
}

}
