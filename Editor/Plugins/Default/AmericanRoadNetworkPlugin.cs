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

        // I tipi di strada vengono dallo stile della città (ruoli assegnati), altrimenti dalla configurazione.
        AmericanCityConfig styled = WithStyleProfiles(config, cityData.GetPalette() as CityStyle);
        if (styled != config) config = styled;
        else styled = null;

        CityGenerationProgress.Report(0.08f, "Creazione del centro città...");
        currentTerrain = new RoadTerrainContext
        {
            data = cityData,
            sceneSampler = CityTerrain.GetSceneSampler(),
            sampler = CityTerrain.GetSampler(cityData)
        };
        try
        {
            if (config.roadLayout == AmericanRoadLayout.Growth)
                GenerateRoadNetworkGrowth(context.manager, config, cityData, ref report);
            else
            {
                GenerateRoadNetworkGrid(context.manager, config, ref report);
                if (config.removeDeadEndStreets)
                {
                    int removed = RemoveDeadEndStreets(context.manager, cityData);
                    if (removed > 0)
                    {
                        report.segmentsCreated = Mathf.Max(0, report.segmentsCreated - removed);
                        report.EnsureWarnings();
                        report.warnings.Add("Strade a fondo cieco rimosse: " + removed + " tratti.");
                    }
                }
            }
            currentTerrain.AppendWarnings(ref report);
        }
        finally
        {
            currentTerrain = null;
            if (styled != null) UnityEngine.Object.DestroyImmediate(styled);
        }
        int removedOrphans = RemoveOrphanNodes(cityData);
        if (removedOrphans > 0) context.manager.InvalidateBulkNodeSpatialIndex();
        report.nodesCreated = Mathf.Max(0, report.nodesCreated - removedOrphans);

        EditorUtility.SetDirty(cityData);
        SceneView.RepaintAll();
        return report;
    }

    /// <summary>Copia temporanea della configurazione con i tipi di strada dello stile (se ne assegna).</summary>
    internal static AmericanCityConfig WithStyleProfiles(AmericanCityConfig config, CityStyle style)
    {
        if (style == null || style.roadRoles == null) return config;
        CityStyleRoadRoles roles = style.roadRoles;
        if (roles.highway == null && roles.mainRoad == null && roles.localStreet == null && roles.alley == null) return config;
        AmericanCityConfig copy = UnityEngine.Object.Instantiate(config);
        copy.hideFlags = HideFlags.HideAndDontSave;
        copy.highwayProfile = style.RoadFor(RoadHierarchyLevel.Highway);
        copy.majorGridProfile = style.RoadFor(RoadHierarchyLevel.MainRoad);
        copy.localStreetProfile = style.RoadFor(RoadHierarchyLevel.LocalStreet);
        copy.localAvenueProfile = roles.localAvenue;
        copy.alleyProfile = roles.alley;
        return copy;
    }

    private static CityNode GetOrCreateNode(CityManager manager, Vector3 position, float mergeThreshold, ref CityGenerationReport report)
    {
        CityData data = manager != null ? manager.GetCityData() : null;
        ICityTerrainSampler scene = currentTerrain != null ? currentTerrain.sceneSampler : CityTerrain.GetSceneSampler();
        if (data != null && data.alignNodesToTerrain && scene != null &&
            scene.TryGetHeight(position.x, position.z, out float terrainHeight))
        {
            position.y = terrainHeight + data.nodeTerrainYOffset;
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

    /// <summary>Terreno e contatori della generazione in corso.</summary>
    private sealed class RoadTerrainContext
    {
        public CityData data;
        public ICityTerrainSampler sceneSampler;
        public ICityTerrainSampler sampler;
        public int droppedSteep;
        public int droppedWater;
        public int steepMain;
        public float steepestMain;

        public void AppendWarnings(ref CityGenerationReport report)
        {
            if (sampler == null) return;
            report.EnsureWarnings();
            if (droppedSteep > 0)
                report.warnings.Add($"Terreno: {droppedSteep} tratti di strade locali o vicoli non costruiti " +
                                    $"(pendenza oltre {data.maxLocalRoadGradeDegrees:F0}°).");
            if (droppedWater > 0)
                report.warnings.Add($"Terreno: {droppedWater} tratti non costruiti perché sull'acqua.");
            if (steepMain > 0)
                report.warnings.Add($"Terreno: {steepMain} tratti di strade principali oltre {data.maxMainRoadGradeDegrees:F0}° " +
                                    $"(massimo {steepestMain:F0}°).");
        }
    }

    [System.ThreadStatic] private static RoadTerrainContext currentTerrain;

    /// <summary>
    /// Collega due nodi tenendo conto del terreno: strade locali e vicoli non
    /// vengono costruiti oltre la pendenza massima o sull'acqua (le vie lungo le
    /// curve di livello restano, quelle in salita spariscono); le strade
    /// principali restano per la connettività e vengono segnalate, le autostrade
    /// attraversano l'acqua come ponti.
    /// </summary>
    private static void Connect(CityManager manager, CityNode a, CityNode b, RoadProfile profile, bool minor, ref CityGenerationReport report)
    {
        if (a == null || b == null || a.id == b.id) return;
        RoadTerrainContext terrain = currentTerrain;
        if (terrain != null && terrain.sampler != null)
        {
            bool water = CityTerrain.CrossesWater(terrain.data, terrain.sampler, a.position, b.position);
            bool highway = profile != null && profile.hierarchyLevel == RoadHierarchyLevel.Highway;
            if (water && !highway)
            {
                terrain.droppedWater++;
                return;
            }
            float grade = CityTerrain.MaxGradeDegrees(terrain.sampler, a.position, b.position);
            if (minor && grade > terrain.data.maxLocalRoadGradeDegrees)
            {
                terrain.droppedSteep++;
                return;
            }
            if (!minor && grade > terrain.data.maxMainRoadGradeDegrees)
            {
                terrain.steepMain++;
                terrain.steepestMain = Mathf.Max(terrain.steepestMain, grade);
            }
        }

        CitySegment seg = manager.AddSegment(a.id, b.id);
        if (seg != null)
        {
            ApplyProfile(seg, profile);
            report.segmentsCreated++;
        }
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

    /// <summary>
    /// Rete a crescita: il grafo viene calcolato da CityRoadGrowth (che gestisce
    /// già pendenze e acqua) e poi scritto nel CityData con i profili della config.
    /// </summary>
    private static void GenerateRoadNetworkGrowth(CityManager manager, AmericanCityConfig config, CityData data, ref CityGenerationReport report)
    {
        CityGenerationProgress.Report(0.2f, "Crescita della rete stradale...");
        CityRoadGrowthSettings settings = config.CreateGrowthSettings();
        settings.maxLocalGradeDegrees = data.maxLocalRoadGradeDegrees;
        settings.maxMainGradeDegrees = data.maxMainRoadGradeDegrees;
        RoadTerrainContext terrain = currentTerrain;
        CityRoadGrowthResult growth = CityRoadGrowth.Generate(
            settings, config.BuildDensityCenters(), terrain != null ? terrain.sampler : null, data);

        CityGenerationProgress.Report(0.7f, "Scrittura della rete stradale...");
        float merge = Mathf.Max(0.1f, config.mergeThreshold);
        var nodes = new CityNode[growth.nodes.Count];
        for (int i = 0; i < nodes.Length; i++)
            nodes[i] = GetOrCreateNode(manager, growth.nodes[i], merge, ref report);

        for (int i = 0; i < growth.edges.Count; i++)
        {
            CityRoadGrowthResult.Edge edge = growth.edges[i];
            CityNode a = nodes[edge.a], b = nodes[edge.b];
            if (a == null || b == null || a.id == b.id) continue;
            CitySegment segment = manager.AddSegment(a.id, b.id);
            if (segment == null) continue;
            ApplyProfile(segment, GetGrowthProfile(config, edge.level));
            report.segmentsCreated++;
        }

        if (terrain != null)
        {
            terrain.droppedSteep += growth.droppedSteep;
            terrain.droppedWater += growth.droppedWater;
            terrain.steepMain += growth.steepMain;
            terrain.steepestMain = Mathf.Max(terrain.steepestMain, growth.steepestMain);
        }
        if (growth.reachedSegmentLimit)
        {
            report.EnsureWarnings();
            report.warnings.Add($"Rete a crescita: raggiunto il limite di {settings.tuning.maxSegments} tratti.");
        }
        CityGenerationProgress.Report(0.95f, "Finalizzazione della rete stradale...");
    }

    private static RoadProfile GetGrowthProfile(AmericanCityConfig config, CityRoadGrowthLevel level)
    {
        switch (level)
        {
            case CityRoadGrowthLevel.Highway: return config.highwayProfile;
            case CityRoadGrowthLevel.Major: return config.majorGridProfile;
            default: return config.localStreetProfile;
        }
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
            (config.LocalSpacingX < config.MajorSpacingX * 0.95f ||
             config.LocalSpacingZ < config.MajorSpacingZ * 0.95f);

        if (localEnabled)
        {
            CityGenerationProgress.Report(0.68f, "Generazione delle strade locali...");
            GenerateLocalStreets(manager, config, p0, localCap, merge, ref report);
        }
        CityGenerationProgress.Report(0.95f, "Finalizzazione della rete stradale...");
    }

    private static void GenerateHighways(CityManager manager, AmericanCityConfig config, CityNode centerNode, Vector3 p0, float capRadius, float merge, ref CityGenerationReport report)
    {
        int hwCount = Mathf.Clamp(config.highwayCount, 0, 4);
        RoadProfile profile = config.highwayProfile;

        for (int i = 0; i < hwCount; i++)
        {
            float localDeg = i * (180f / hwCount);
            // Lungo gli assi il passo coincide con la cella principale, così i nodi
            // dell'autostrada cadono sugli incroci della griglia anche con celle rettangolari.
            float localRad = localDeg * Mathf.Deg2Rad;
            float step = Mathf.Abs(Mathf.Cos(localRad)) > 0.99f ? config.MajorSpacingZ
                : Mathf.Abs(Mathf.Sin(localRad)) > 0.99f ? config.MajorSpacingX
                : (config.MajorSpacingX + config.MajorSpacingZ) * 0.5f;
            float angleDeg = config.gridRotationDegrees + localDeg;
            float rad = angleDeg * Mathf.Deg2Rad;
            Vector3 dirA = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad)).normalized;

            GenerateHighwayArm(manager, config, centerNode, p0, dirA, step, capRadius, merge, profile, ref report);
            GenerateHighwayArm(manager, config, centerNode, p0, -dirA, step, capRadius, merge, profile, ref report);
        }
    }

    private static void GenerateHighwayArm(CityManager manager, AmericanCityConfig config, CityNode centerNode, Vector3 p0, Vector3 direction, float step, float capRadius, float merge, RoadProfile profile, ref CityGenerationReport report)
    {
        CityNode prevNode = centerNode;
        float dist = step;

        while (dist <= capRadius + step * 0.01f)
        {
            Vector3 pos = p0 + direction * dist;
            // Con le sole celle chiuse l'autostrada si ferma al bordo della città, come la griglia.
            if (config.onlyClosedCells && !InsideClosedCells(config, p0, pos, capRadius))
            {
                break;
            }
            CityNode node = GetOrCreateNode(manager, pos, merge, ref report);
            if (node == null)
            {
                break;
            }

            Connect(manager, prevNode, node, profile, false, ref report);

            prevNode = node;
            dist += step;
        }
    }

    private static void GenerateMajorGrid(CityManager manager, AmericanCityConfig config, Vector3 p0, float capRadius, float merge, ref CityGenerationReport report)
    {
        float spacingX = config.MajorSpacingX;
        float spacingZ = config.MajorSpacingZ;
        RoadProfile profile = config.majorGridProfile;
        int halfStepsX = Mathf.CeilToInt(capRadius / spacingX);
        int halfStepsZ = Mathf.CeilToInt(capRadius / spacingZ);
        var gridNodes = new Dictionary<(int, int), CityNode>();
        int closedCells = 0;
        if (config.onlyClosedCells)
            for (int cx = -halfStepsX; cx < halfStepsX; cx++)
                for (int cz = -halfStepsZ; cz < halfStepsZ; cz++)
                    if (IsClosedCell(config, cx, cz, capRadius)) closedCells++;
        if (config.onlyClosedCells && closedCells == 0)
        {
            report.warnings.Add($"Griglia: nessuna cella sta tutta nel raggio di {capRadius:0} m. " +
                                $"Serve un raggio di almeno {MinRadiusForOneRing(config):0} m.");
            return;
        }

        for (int ix = -halfStepsX; ix <= halfStepsX; ix++)
        {
            for (int iz = -halfStepsZ; iz <= halfStepsZ; iz++)
            {
                Vector3 world = ToWorldGrid(config, p0, ix * spacingX, iz * spacingZ);
                float x = world.x;
                float z = world.z;

                if (config.onlyClosedCells
                        ? !IsClosedCell(config, ix - 1, iz - 1, capRadius) && !IsClosedCell(config, ix, iz - 1, capRadius) &&
                          !IsClosedCell(config, ix - 1, iz, capRadius) && !IsClosedCell(config, ix, iz, capRadius)
                        : (x - p0.x) * (x - p0.x) + (z - p0.z) * (z - p0.z) > capRadius * capRadius)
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

        for (int iz = -halfStepsZ; iz <= halfStepsZ; iz++)
        {
            for (int ix = -halfStepsX; ix < halfStepsX; ix++)
            {
                if (!gridNodes.TryGetValue((ix, iz), out CityNode a) || !gridNodes.TryGetValue((ix + 1, iz), out CityNode b))
                {
                    continue;
                }
                if (config.onlyClosedCells && !IsClosedCell(config, ix, iz - 1, capRadius) && !IsClosedCell(config, ix, iz, capRadius))
                {
                    continue;
                }

                Connect(manager, a, b, profile, false, ref report);
            }
        }

        for (int ix = -halfStepsX; ix <= halfStepsX; ix++)
        {
            for (int iz = -halfStepsZ; iz < halfStepsZ; iz++)
            {
                if (!gridNodes.TryGetValue((ix, iz), out CityNode a) || !gridNodes.TryGetValue((ix, iz + 1), out CityNode b))
                {
                    continue;
                }
                if (config.onlyClosedCells && !IsClosedCell(config, ix - 1, iz, capRadius) && !IsClosedCell(config, ix, iz, capRadius))
                {
                    continue;
                }

                Connect(manager, a, b, profile, false, ref report);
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
        float majorX = config.MajorSpacingX;
        float majorZ = config.MajorSpacingZ;
        float localX = config.LocalSpacingX;
        float localZ = config.LocalSpacingZ;
        float variation = Mathf.Clamp01(config.blockSizeVariation);
        RoadProfile profile = config.localStreetProfile;
        // Le strade a X costante corrono lungo Z: sono le "avenue".
        RoadProfile avenueProfile = config.localAvenueProfile != null ? config.localAvenueProfile : profile;
        int halfMajorStepsX = Mathf.CeilToInt(localCap / majorX);
        int halfMajorStepsZ = Mathf.CeilToInt(localCap / majorZ);

        for (int cx = -halfMajorStepsX; cx < halfMajorStepsX; cx++)
        {
            for (int cz = -halfMajorStepsZ; cz < halfMajorStepsZ; cz++)
            {
                Vector3 cellCenter = ToWorldGrid(
                    config, p0, (cx + 0.5f) * majorX, (cz + 0.5f) * majorZ);
                float ccx = cellCenter.x;
                float ccz = cellCenter.z;
                if ((ccx - p0.x) * (ccx - p0.x) + (ccz - p0.z) * (ccz - p0.z) > localCap * localCap)
                {
                    continue;
                }
                // Senza i quattro lati della griglia principale le strade locali finirebbero nel vuoto.
                if (config.onlyClosedCells && !IsClosedCell(config, cx, cz, config.maxGenerationRadius))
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
                int stepsX = Mathf.Max(2, Mathf.RoundToInt(majorX / (localX * densityScale)));
                int stepsZ = Mathf.Max(2, Mathf.RoundToInt(majorZ / (localZ * densityScale)));
                if (stepsX < 2 && stepsZ < 2)
                {
                    continue;
                }

                var rng = new System.Random(config.randomSeed ^ (cx * 73856093) ^ (cz * 19349663));
                float[] xPos = GetJitteredPositions(stepsX, majorX, majorX / stepsX, variation, rng);
                float[] zPos = GetJitteredPositions(stepsZ, majorZ, majorZ / stepsZ, variation, rng);

                var localNodes = new Dictionary<(int, int), CityNode>();
                for (int lx = 0; lx <= stepsX; lx++)
                {
                    for (int lz = 0; lz <= stepsZ; lz++)
                    {
                        Vector3 world = ToWorldGrid(
                            config, p0,
                            cx * majorX + xPos[lx],
                            cz * majorZ + zPos[lz]);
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

                        Connect(manager, a, b, profile, true, ref report);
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

                        Connect(manager, a, b, avenueProfile, true, ref report);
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
                                cx * majorX + xPos[lx],
                                cz * majorZ + alleyZ);
                            CityNode node = GetOrCreateNode(manager, pos, merge, ref report);
                            if (node == null)
                            {
                                continue;
                            }

                            if (prevAlley != null && prevAlley.id != node.id)
                            {
                                Connect(manager, prevAlley, node, config.alleyProfile, true, ref report);
                            }

                            prevAlley = node;
                        }
                    }
                }
            }
        }
    }

    /// <summary>True se i quattro angoli della cella (cx, cz) della griglia principale stanno nel raggio.</summary>
    public static bool IsClosedCell(AmericanCityConfig config, int cx, int cz, float radius)
    {
        float r2 = radius * radius;
        for (int corner = 0; corner < 4; corner++)
        {
            float x = (cx + (corner & 1)) * config.MajorSpacingX;
            float z = (cz + (corner >> 1)) * config.MajorSpacingZ;
            // La rotazione della griglia non cambia la distanza dal centro.
            if (x * x + z * z > r2) return false;
        }
        return true;
    }

    /// <summary>True se il punto cade in una cella chiusa (sul bordo conta la cella verso il centro).</summary>
    private static bool InsideClosedCells(AmericanCityConfig config, Vector3 p0, Vector3 position, float radius)
    {
        float radians = -config.gridRotationDegrees * Mathf.Deg2Rad;
        float dx = (position.x - p0.x) * 0.9999f, dz = (position.z - p0.z) * 0.9999f;
        float localX = dx * Mathf.Cos(radians) - dz * Mathf.Sin(radians);
        float localZ = dx * Mathf.Sin(radians) + dz * Mathf.Cos(radians);
        return IsClosedCell(config, Mathf.FloorToInt(localX / config.MajorSpacingX), Mathf.FloorToInt(localZ / config.MajorSpacingZ), radius);
    }

    /// <summary>Raggio minimo per avere le 4 celle attorno al centro (diagonale di una cella).</summary>
    public static float MinRadiusForOneRing(AmericanCityConfig config)
    {
        return Mathf.Sqrt(config.MajorSpacingX * config.MajorSpacingX + config.MajorSpacingZ * config.MajorSpacingZ);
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

    /// <summary>Distanza (m) entro cui un nodo conta come appoggiato a un tratto.</summary>
    private const float DeadEndContactDistance = 1f;

    /// <summary>
    /// Toglie i tratti a fondo cieco, ripetendo finché non ne restano: non delimitano nessun isolato.
    /// La rete arriva qui prima della riparazione degli incroci, quindi:
    /// - un estremo appoggiato a un'altra strada non è libero (incrocio a T, il nodo arriva dopo);
    /// - un tratto con un estremo libero che passa sopra nodi di altre strade viene prima diviso in quei
    ///   nodi, così si toglie solo il pezzo esterno e non quello che separa due isolati;
    /// - un tratto che ne incrocia un altro senza nodo comune resta (non si sa ancora dove finisce).
    /// Le autostrade non vengono toccate (escono dalla città di proposito). Restituisce il numero di
    /// tratti rimossi; i nodi rimasti soli li toglie <see cref="RemoveOrphanNodes"/>.
    /// </summary>
    public static int RemoveDeadEndStreets(CityManager manager, CityData data)
    {
        if (manager == null || data == null || data.segments == null) return 0;
        int removed = 0;
        var doomed = new List<int>();
        int guard = data.segments.Count * 4 + 16;
        while (guard-- > 0)
        {
            doomed.Clear();
            bool split = false;
            foreach (CitySegment segment in data.segments)
            {
                if (segment == null) continue;
                if (segment.roadProfile != null && segment.roadProfile.hierarchyLevel == RoadHierarchyLevel.Highway) continue;
                CityNode a = data.GetNode(segment.nodeA_ID);
                CityNode b = data.GetNode(segment.nodeB_ID);
                bool freeA = IsFreeEnd(data, a), freeB = IsFreeEnd(data, b);
                if (!freeA && !freeB) continue;
                if (a == null || b == null)
                {
                    doomed.Add(segment.id);
                    continue;
                }

                // Nodo di un'altra strada sopra il tratto: si divide lì, il più vicino all'estremo libero.
                Vector3 free = freeA ? a.position : b.position;
                CityNode cut = ClosestNodeOnSegment(data, segment, a, b, free, out float t);
                if (cut != null)
                {
                    manager.SplitSegment(segment.id, t, cut.id);
                    split = true;
                    break;
                }
                if (CrossesAnotherSegment(data, segment, a, b)) continue;
                doomed.Add(segment.id);
            }
            if (split) continue;
            if (doomed.Count == 0) break;
            foreach (int id in doomed) manager.RemoveSegment(id);
            removed += doomed.Count;
        }
        if (removed > 0) manager.InvalidateBulkNodeSpatialIndex();
        return removed;
    }

    /// <summary>Estremo libero: nodo con al più un tratto e non appoggiato a nessun altro tratto.</summary>
    private static bool IsFreeEnd(CityData data, CityNode node)
    {
        if (node == null || node.connectedSegmentIDs == null || node.connectedSegmentIDs.Count == 0) return true;
        if (node.connectedSegmentIDs.Count > 1) return false;
        var p = new Vector2(node.position.x, node.position.z);
        foreach (CitySegment other in data.segments)
        {
            if (other == null || other.nodeA_ID == node.id || other.nodeB_ID == node.id) continue;
            CityNode a = data.GetNode(other.nodeA_ID);
            CityNode b = data.GetNode(other.nodeB_ID);
            if (a == null || b == null) continue;
            if (CityPolygon2D.DistanceToSegment(p, Flat(a.position), Flat(b.position)) <= DeadEndContactDistance)
                return false;
        }
        return true;
    }

    /// <summary>Nodo (di altre strade) che sta sul tratto, il più vicino a <paramref name="from"/>; t da A.</summary>
    private static CityNode ClosestNodeOnSegment(CityData data, CitySegment segment, CityNode a, CityNode b, Vector3 from, out float t)
    {
        t = 0f;
        Vector2 pa = Flat(a.position), pb = Flat(b.position), ab = pb - pa;
        float length2 = ab.sqrMagnitude;
        if (length2 < 1e-4f) return null;
        CityNode best = null;
        float bestDistance = float.MaxValue;
        foreach (CityNode node in data.nodes)
        {
            if (node == null || node.id == a.id || node.id == b.id) continue;
            if (node.connectedSegmentIDs == null || node.connectedSegmentIDs.Count == 0) continue;
            Vector2 p = Flat(node.position);
            float u = Vector2.Dot(p - pa, ab) / length2;
            if (u <= 0.001f || u >= 0.999f) continue;
            if ((pa + ab * u - p).magnitude > DeadEndContactDistance) continue;
            float distance = Vector2.Distance(p, Flat(from));
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = node;
            t = u;
        }
        return best;
    }

    private static bool CrossesAnotherSegment(CityData data, CitySegment segment, CityNode a, CityNode b)
    {
        Vector2 p = Flat(a.position), q = Flat(b.position);
        foreach (CitySegment other in data.segments)
        {
            if (other == null || other.id == segment.id) continue;
            if (other.nodeA_ID == a.id || other.nodeA_ID == b.id || other.nodeB_ID == a.id || other.nodeB_ID == b.id) continue;
            CityNode c = data.GetNode(other.nodeA_ID);
            CityNode d = data.GetNode(other.nodeB_ID);
            if (c == null || d == null) continue;
            Vector2 r = Flat(c.position), s2 = Flat(d.position);
            float d1 = CityPolygon2D.Cross(s2 - r, p - r), d2 = CityPolygon2D.Cross(s2 - r, q - r);
            float d3 = CityPolygon2D.Cross(q - p, r - p), d4 = CityPolygon2D.Cross(q - p, s2 - p);
            if (d1 * d2 < 0f && d3 * d4 < 0f) return true;
        }
        return false;
    }

    private static Vector2 Flat(Vector3 v) => new Vector2(v.x, v.z);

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
