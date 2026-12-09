using UnityEditor;
using UnityEngine;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Config;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Components;

namespace BSCCityBuilder.Editor.Tools
{
/// <summary>
/// Utility editor-only per spawn e pulizia edifici prefab dai dati di zoning.
/// </summary>
public static class CityBuildingSpawner
{
    public const string SpawnRootName = "CitySpawnedBuildings";
    private const float FitTolerance = 0.05f;
    private const float SpawnCollisionCellSize = 32f;

    public enum ExistingBuildingsHandling
    {
        KeepExisting,
        ClearExisting
    }

    public struct SpawnReport
    {
        public int processedBlocks;
        public int processedLots;
        public int spawnedBuildings;
        public int clearedObjects;
        public int blocksWithoutZoning;
        public int blocksWithoutPrefabs;
        public int lotsInvalidGeometry;
        public int prefabMissingMetadata;
        public int lotsOutOfFit;
        public int overlapsPrevented;
        public int modularBuildings;
        public int modularPieces;
        public int modularMissingPieces;
        public int proceduralBuildings;
        public int proceduralVertices;
        public int proceduralMissingMaterials;

        public string ToMultilineString()
        {
            return
                "Blocchi processati: " + processedBlocks + "\n" +
                "Lotti processati: " + processedLots + "\n" +
                "Edifici spawnati: " + spawnedBuildings + "\n" +
                "Oggetti rimossi prima dello spawn: " + clearedObjects + "\n" +
                "Blocchi senza zoning: " + blocksWithoutZoning + "\n" +
                "Blocchi senza prefab zona: " + blocksWithoutPrefabs + "\n" +
                "Lotti con geometria non valida: " + lotsInvalidGeometry + "\n" +
                "Prefab senza CityBuilderPrefab: " + prefabMissingMetadata + "\n" +
                "Prefab fuori fit lotto (informativo): " + lotsOutOfFit + "\n" +
                "Sovrapposizioni prefab evitate: " + overlapsPrevented +
                (modularBuildings > 0 || modularMissingPieces > 0
                    ? "\nEdifici modulari: " + modularBuildings + " (" + modularPieces + " moduli"
                      + (modularMissingPieces > 0 ? ", " + modularMissingPieces + " senza prefab" : "") + ")"
                    : "") +
                (proceduralBuildings > 0
                    ? "\nEdifici procedurali: " + proceduralBuildings + " (" + proceduralVertices + " vertici"
                      + (proceduralMissingMaterials > 0 ? ", " + proceduralMissingMaterials + " parti senza materiale" : "") + ")"
                    : "");
        }
    }

    public struct TerrainFlattenReport
    {
        public int processedLots;
        public int modifiedLots;
        public int invalidLots;
        public int lotsOutsideTerrain;
        public int touchedHeightSamples;
        public bool noTerrainFound;

        public string ToMultilineString()
        {
            if (noTerrainFound)
            {
                return "Terrain attivo non trovato. Operazione annullata.";
            }

            return
                "Lotti processati: " + processedLots + "\n" +
                "Lotti modificati: " + modifiedLots + "\n" +
                "Lotti non validi: " + invalidLots + "\n" +
                "Lotti fuori area Terrain: " + lotsOutsideTerrain + "\n" +
                "Campioni heightmap modificati: " + touchedHeightSamples;
        }
    }

    public struct RoadFlattenReport
    {
        public int processedSegments;
        public int modifiedSegments;
        public int invalidSegments;
        public int touchedHeightSamples;
        public int adjustedNodes;
        public bool noTerrainFound;

        public string ToMultilineString()
        {
            if (noTerrainFound)
            {
                return "Terrain attivo non trovato. Operazione annullata.";
            }

            return
                "Segmenti processati: " + processedSegments + "\n" +
                "Segmenti modificati: " + modifiedSegments + "\n" +
                "Segmenti non validi: " + invalidSegments + "\n" +
                "Campioni heightmap modificati: " + touchedHeightSamples + "\n" +
                "Nodi assestati sul Terrain: " + adjustedNodes;
        }
    }

    public struct BlockFlattenReport
    {
        public int processedBlocks;
        public int modifiedBlocks;
        public int invalidBlocks;
        public int blocksOutsideTerrain;
        public int touchedHeightSamples;
        public bool noTerrainFound;

        public string ToMultilineString()
        {
            if (noTerrainFound)
            {
                return "Terrain attivo non trovato. Operazione annullata.";
            }

            return
                "Blocchi processati: " + processedBlocks + "\n" +
                "Blocchi modificati: " + modifiedBlocks + "\n" +
                "Blocchi non validi: " + invalidBlocks + "\n" +
                "Blocchi fuori area Terrain: " + blocksOutsideTerrain + "\n" +
                "Campioni heightmap modificati: " + touchedHeightSamples;
        }
    }

    /// <summary>
    /// Rappresenta un piano inclinato 2D (in XZ) che segue la pendenza del terreno.
    /// Usato per appiattire blocchi mantenendo la pendenza naturale del terreno.
    /// </summary>
    public struct TerrainPlane
    {
        public float baseHeight;        // Quota mondo (m) al centro del blocco
        public float slopeX;            // Pendenza in direzione X (m/m)
        public float slopeZ;            // Pendenza in direzione Z (m/m)
        public Vector3 blockCenter;     // Centro XZ del blocco (world space)

        /// <summary>Quota del piano nel punto, normalizzata sull'altezza del tile indicato.</summary>
        public float GetHeightAtXZ(float worldX, float worldZ, Vector3 terrainPosition, Vector3 terrainSize)
        {
            float dx = worldX - blockCenter.x;
            float dz = worldZ - blockCenter.z;
            float worldHeight = baseHeight + slopeX * dx + slopeZ * dz;
            return Mathf.Clamp01((worldHeight - terrainPosition.y) / Mathf.Max(0.0001f, terrainSize.y));
        }

        public override string ToString()
        {
            return $"TerrainPlane(base={baseHeight:F3}, slopeX={slopeX:F4}, slopeZ={slopeZ:F4})";
        }
    }

    public static SpawnReport SpawnBuildings(CityManager manager, ExistingBuildingsHandling handling)
    {
        return SpawnBuildings(manager, handling, null);
    }

    /// <summary>
    /// Costruisce gli edifici dei soli isolati scelti da <paramref name="blockFilter"/> (tutti se null).
    /// Con <see cref="ExistingBuildingsHandling.ClearExisting"/> e un filtro, toglie solo gli edifici di
    /// quegli isolati: gli altri restano come sono.
    /// </summary>
    public static SpawnReport SpawnBuildings(CityManager manager, ExistingBuildingsHandling handling,
        System.Func<CityBlock, bool> blockFilter)
    {
        SpawnReport report = new SpawnReport();
        if (manager == null)
        {
            Debug.LogWarning("[CityBuildingSpawner] CityManager nullo, spawn annullato.");
            return report;
        }

        CityData cityData = manager.GetCityData();
        if (cityData == null)
        {
            Debug.LogWarning("[CityBuildingSpawner] CityData nullo, spawn annullato.");
            return report;
        }

        Transform root = GetOrCreateRoot();
        if (handling == ExistingBuildingsHandling.ClearExisting)
        {
            if (blockFilter == null)
            {
                report.clearedObjects = ClearRoot(root);
                root = GetOrCreateRoot();
            }
            else
            {
                foreach (CityBlock block in cityData.blocks)
                {
                    if (block == null || !blockFilter(block)) continue;
                    Transform blockParent = root.Find("Block_" + block.id);
                    if (blockParent != null) report.clearedObjects += ClearRoot(blockParent);
                }
            }
        }
        var occupiedBuildingFootprints =
            new Dictionary<Vector2Int, List<Vector2[]>>();
        var modularSession = new ModularBuildingBuilder.Session();
        var proceduralStats = new ProceduralBuildingBuilder.BuildStats();
        CityBuildingRules buildingRules = CityBuildingLotPlanner.RulesFor(cityData);

        for (int i = 0; i < cityData.blocks.Count; i++)
        {
            CityBlock block = cityData.blocks[i];
            if (block == null || (blockFilter != null && !blockFilter(block)))
            {
                continue;
            }

            report.processedBlocks++;

            if (block.zoning == null)
            {
                report.blocksWithoutZoning++;
                continue;
            }
            if (block.zoning.IsOpenSpace) continue;

            List<GameObject> frontagePrefabs = CollectZonePrefabsWithMetadata(block.zoning);
            ZoneBuildingRule buildingRule = buildingRules != null ? buildingRules.RuleFor(block.zoning) : null;
            if (frontagePrefabs.Count == 0 && !block.zoning.HasModularKits && buildingRule == null)
            {
                report.blocksWithoutPrefabs++;
                report.prefabMissingMetadata++;
                continue;
            }

            Transform blockParent = GetOrCreateBlockParent(root, block.id);
            List<CityLot> lots = GetLotsForBlock(cityData, block.id);

            for (int lotIndex = 0; lotIndex < lots.Count; lotIndex++)
            {
                CityLot lot = lots[lotIndex];
                report.processedLots++;

                if (!TryGetLotPose(lot, out Vector3 lotCenter, out Quaternion lotRotation, out float lotWidth, out float lotDepth))
                {
                    report.lotsInvalidGeometry++;
                    continue;
                }

                if (lot.IsProcedural)
                {
                    Vector2[] proceduralFootprint = ModularBuildingBuilder.Footprint(lot);
                    if (OverlapsAnySpawnFootprint(proceduralFootprint, occupiedBuildingFootprints))
                    {
                        report.overlapsPrevented++;
                        continue;
                    }
                    GameObject procedural = ProceduralBuildingBuilder.Build(lot, buildingRules, buildingRule, blockParent, proceduralStats);
                    if (procedural == null)
                    {
                        report.lotsInvalidGeometry++;
                        continue;
                    }
                    RegisterSpawnFootprint(proceduralFootprint, occupiedBuildingFootprints);
                    CityGeneratedUndo.RegisterCreated(procedural, "Spawn Procedural Building");
                    report.spawnedBuildings++;
                    continue;
                }

                if (lot.IsModular)
                {
                    Vector2[] modularFootprint = ModularBuildingBuilder.Footprint(lot);
                    if (OverlapsAnySpawnFootprint(modularFootprint, occupiedBuildingFootprints))
                    {
                        report.overlapsPrevented++;
                        continue;
                    }
                    GameObject building = ModularBuildingBuilder.Build(lot, blockParent, modularSession);
                    if (building == null)
                    {
                        report.lotsOutOfFit++;
                        continue;
                    }
                    RegisterSpawnFootprint(modularFootprint, occupiedBuildingFootprints);
                    CityGeneratedUndo.RegisterCreated(building, "Spawn Modular Building");
                    report.spawnedBuildings++;
                    continue;
                }

                // Ogni lotto spawna esclusivamente il prefab scelto in fase di generazione.
                // Il riferimento diretto resta valido anche se la lista della zona
                // viene modificata dopo la generazione; l'indice serve solo ai dati legacy.
                GameObject prefab = lot.assignedPrefab != null
                    ? lot.assignedPrefab
                    : lot.assignedPrefabIndex >= 0 && lot.assignedPrefabIndex < frontagePrefabs.Count
                        ? frontagePrefabs[lot.assignedPrefabIndex]
                        : null;
                if (lot.assignedPrefab == null &&
                    (lot.assignedPrefabIndex < 0 || lot.assignedPrefabIndex >= frontagePrefabs.Count))
                {
                    report.lotsOutOfFit++;
                    continue;
                }

                if (prefab == null)
                {
                    report.blocksWithoutPrefabs++;
                    continue;
                }

                CityBuilderPrefab metadata = prefab.GetComponent<CityBuilderPrefab>();
                Vector3 spawnPosition = lotCenter;
                Quaternion spawnRotation = lotRotation;

                if (metadata != null)
                {
                    Vector2 footprint = metadata.GetAlignedFootprintSize();
                    if (footprint.x > lotWidth + FitTolerance || footprint.y > lotDepth + FitTolerance)
                    {
                        report.lotsOutOfFit++;
                        continue;
                    }

                    if (!lot.hasAssignedSpawnRotation)
                    {
                        report.lotsOutOfFit++;
                        continue;
                    }

                    spawnRotation = lot.assignedSpawnRotation;
                    Vector3 lotFrontCenter = (lot.vertices[0] + lot.vertices[1]) * 0.5f;
                    Vector3 lotBackCenter = (lot.vertices[2] + lot.vertices[3]) * 0.5f;
                    spawnPosition = ComputeLotMatchedSpawnPosition(
                        metadata,
                        lotCenter,
                        lotFrontCenter,
                        lotBackCenter,
                        spawnRotation);

                    if (TryBuildSpawnFootprint(
                            metadata,
                            spawnPosition,
                            spawnRotation,
                            out Vector2[] spawnFootprint) &&
                        OverlapsAnySpawnFootprint(
                            spawnFootprint,
                            occupiedBuildingFootprints))
                    {
                        report.overlapsPrevented++;
                        continue;
                    }
                    if (spawnFootprint != null)
                    {
                        RegisterSpawnFootprint(
                            spawnFootprint,
                            occupiedBuildingFootprints);
                    }
                }
                else
                {
                    report.prefabMissingMetadata++;
                }

                // Gli edifici devono ruotare solo in yaw (asse Y) per evitare capovolgimenti su lotti in pendenza.
                spawnRotation = ExtractYawOnlyRotation(spawnRotation);

                GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
                if (instance == null)
                {
                    instance = Object.Instantiate(prefab);
                }

                instance.name = prefab.name + "_B" + block.id + "_L" + lot.id;
                CityGeneratedUndo.RegisterCreated(instance, "Spawn Building");
                instance.transform.SetParent(blockParent, true);
                instance.transform.SetPositionAndRotation(spawnPosition, spawnRotation);
                CityGeneratedUndo.RecordPrefabInstance(instance);

                report.spawnedBuildings++;
            }
        }

        report.modularBuildings = modularSession.stats.buildings;
        report.modularPieces = modularSession.stats.pieces;
        report.modularMissingPieces = modularSession.stats.missingPieces;
        report.proceduralBuildings = proceduralStats.buildings;
        report.proceduralVertices = proceduralStats.vertices;
        report.proceduralMissingMaterials = proceduralStats.missingMaterials;
        Debug.Log("[CityBuildingSpawner] Spawn completato.\n" + report.ToMultilineString());
        return report;
    }

    public static int ClearSpawnedBuildings()
    {
        GameObject rootObject = GameObject.Find(SpawnRootName);
        if (rootObject == null)
        {
            return 0;
        }

        return ClearRoot(rootObject.transform);
    }

    /// <summary>
    /// Tutti i Terrain caricati. Una città può stare a cavallo di più tile (Gaia e i terreni a griglia
    /// ne creano diversi): ogni operazione sul terreno li tratta tutti, non solo Terrain.activeTerrain.
    /// </summary>
    public static Terrain[] GetCityTerrains()
    {
        var terrains = new List<Terrain>();
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            if (terrain != null && terrain.terrainData != null) terrains.Add(terrain);
        }
        return terrains.ToArray();
    }

    /// <summary>Heightmap di un tile in modifica: letta tutta una volta, riscritta solo se cambiata.</summary>
    private sealed class HeightmapEdit
    {
        public TerrainData data;
        public float[,] heights;
        public int resolution;
        public Vector3 position;
        public Vector3 size;
        public int touched;

        public static HeightmapEdit Begin(Terrain terrain, string undoName)
        {
            TerrainData data = terrain != null ? terrain.terrainData : null;
            if (data == null) return null;
            int resolution = data.heightmapResolution;
            Vector3 size = data.size;
            if (resolution < 2 || size.x <= 0f || size.y <= 0f || size.z <= 0f) return null;
            Undo.RecordObject(data, undoName);
            return new HeightmapEdit
            {
                data = data,
                heights = data.GetHeights(0, 0, resolution, resolution),
                resolution = resolution,
                position = terrain.GetPosition(),
                size = size
            };
        }

        /// <summary>True se il cerchio (centro, raggio) tocca il tile in pianta.</summary>
        public bool Overlaps(Vector3 center, float radius) =>
            center.x + radius >= position.x && center.x - radius <= position.x + size.x &&
            center.z + radius >= position.z && center.z - radius <= position.z + size.z;

        public void Commit()
        {
            if (touched <= 0) return;
            data.SetHeights(0, 0, heights);
            EditorUtility.SetDirty(data);
        }
    }

    public static TerrainFlattenReport FlattenTerrainUnderLots(CityManager manager)
    {
        TerrainFlattenReport report = new TerrainFlattenReport();
        CityData cityData = manager != null ? manager.GetCityData() : null;
        if (cityData == null)
        {
            return report;
        }

        Terrain[] terrains = GetCityTerrains();
        if (terrains.Length == 0)
        {
            report.noTerrainFound = true;
            return report;
        }

        if (cityData.lots == null || cityData.lots.Count == 0)
        {
            return report;
        }

        float lotFalloff = Mathf.Max(0.1f, cityData.lotTerrainFalloff);
        float lotBlendStrength = Mathf.Clamp01(cityData.lotTerrainBlendStrength);

        // I lotti seguono il piano del loro isolato (vedi CityBlockPlane.AlignLots): il terreno pure.
        var blockPlanes = new Dictionary<int, CityBlockPlane>();
        if (cityData.blocks != null)
        {
            foreach (CityBlock block in cityData.blocks)
            {
                if (block != null) blockPlanes[block.id] = CityBlockPlane.ForBlock(block);
            }
        }

        int count = cityData.lots.Count;
        var polygons = new List<Vector3>[count];
        for (int i = 0; i < count; i++)
        {
            report.processedLots++;
            if (!TryGetLotPolygon(cityData.lots[i], out List<Vector3> polygon))
            {
                report.invalidLots++;
                continue;
            }
            polygons[i] = polygon;
        }

        var onTerrain = new bool[count];
        var modified = new bool[count];
        foreach (Terrain terrain in terrains)
        {
            HeightmapEdit edit = HeightmapEdit.Begin(terrain, "Flatten Terrain Under Lots");
            if (edit == null)
            {
                continue;
            }

            for (int i = 0; i < count; i++)
            {
                List<Vector3> polygon = polygons[i];
                if (polygon == null ||
                    !TryGetHeightmapBounds(polygon, edit.position, edit.size, edit.resolution, lotFalloff, out int minX, out int maxX, out int minZ, out int maxZ))
                {
                    continue;
                }

                onTerrain[i] = true;
                int touchedByLot = ApplySoftFlattenPolygon(
                    edit.heights,
                    edit.resolution,
                    edit.position,
                    edit.size,
                    polygon,
                    minX,
                    maxX,
                    minZ,
                    maxZ,
                    blockPlanes.TryGetValue(cityData.lots[i].blockID, out CityBlockPlane lotPlane)
                        ? lotPlane.Offset(cityData.lots[i].buildingCenter.y - lotPlane.HeightAt(cityData.lots[i].buildingCenter))
                        : CityBlockPlane.Flat(cityData.lots[i].buildingCenter.y),
                    lotFalloff,
                    lotBlendStrength,
                    false
                );

                if (touchedByLot > 0)
                {
                    modified[i] = true;
                    edit.touched += touchedByLot;
                }
            }

            report.touchedHeightSamples += edit.touched;
            edit.Commit();
        }

        for (int i = 0; i < count; i++)
        {
            if (polygons[i] != null && !onTerrain[i]) report.lotsOutsideTerrain++;
            if (modified[i]) report.modifiedLots++;
        }

        return report;
    }

    public static RoadFlattenReport FlattenTerrainUnderRoads(CityManager manager)
    {
        return FlattenTerrainUnderRoads(manager, true);
    }

    /// <summary>
    /// Porta il terreno alla quota delle strade lungo ogni tratto, con una sfumatura ai lati.
    /// <paramref name="alignNodes"/>: dopo lo spianamento riallinea i nodi al terreno (uso manuale).
    /// Durante "Costruisci città" resta spento: le strade sono la quota di riferimento.
    /// </summary>
    public static RoadFlattenReport FlattenTerrainUnderRoads(CityManager manager, bool alignNodes)
    {
        RoadFlattenReport report = new RoadFlattenReport();
        CityData cityData = manager != null ? manager.GetCityData() : null;
        if (cityData == null)
        {
            return report;
        }

        Terrain[] terrains = GetCityTerrains();
        if (terrains.Length == 0)
        {
            report.noTerrainFound = true;
            return report;
        }

        if (cityData.segments == null || cityData.segments.Count == 0)
        {
            return report;
        }

        float roadFalloff = Mathf.Max(0.1f, cityData.roadTerrainFalloff);
        float widthMultiplier = Mathf.Max(0.5f, cityData.roadTerrainWidthMultiplier);
        float roadBlendStrength = Mathf.Clamp01(cityData.roadTerrainBlendStrength);

        int count = cityData.segments.Count;
        var stampCenters = new List<Vector3>[count];
        var innerRadii = new float[count];
        for (int i = 0; i < count; i++)
        {
            CitySegment segment = cityData.segments[i];
            if (segment == null)
            {
                report.invalidSegments++;
                continue;
            }

            report.processedSegments++;
            float roadWidth = Mathf.Max(0.5f, CityRoadGeometry.GetRoadWidth(cityData, segment) * widthMultiplier);
            float innerRadius = roadWidth * 0.5f;
            List<Vector3> sampledPoints = CityRoadGeometry.SampleSegment(cityData, segment, Mathf.Max(12, CityRoadGeometry.DefaultCurveSamples * 2));
            if (sampledPoints == null || sampledPoints.Count < 2)
            {
                report.invalidSegments++;
                continue;
            }

            var centers = new List<Vector3>();
            float stampStep = Mathf.Max(0.5f, innerRadius * 0.7f);
            for (int j = 1; j < sampledPoints.Count; j++)
            {
                Vector3 from = sampledPoints[j - 1];
                Vector3 to = sampledPoints[j];
                int stamps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / stampStep));
                for (int s = 0; s <= stamps; s++)
                {
                    centers.Add(Vector3.Lerp(from, to, s / (float)stamps));
                }
            }
            stampCenters[i] = centers;
            innerRadii[i] = innerRadius;
        }

        var modified = new bool[count];
        foreach (Terrain terrain in terrains)
        {
            HeightmapEdit edit = HeightmapEdit.Begin(terrain, "Flatten Terrain Under Roads");
            if (edit == null)
            {
                continue;
            }

            for (int i = 0; i < count; i++)
            {
                if (stampCenters[i] == null) continue;
                float innerRadius = innerRadii[i];
                float outerRadius = innerRadius + roadFalloff;
                int touchedBySegment = 0;
                foreach (Vector3 stampCenter in stampCenters[i])
                {
                    if (!edit.Overlaps(stampCenter, outerRadius)) continue;
                    float targetHeight = Mathf.Clamp01((stampCenter.y - edit.position.y) / edit.size.y);
                    touchedBySegment += ApplyRoadBrush(
                        edit.heights,
                        edit.resolution,
                        edit.position,
                        edit.size,
                        stampCenter,
                        innerRadius,
                        outerRadius,
                        targetHeight,
                        roadBlendStrength
                    );
                }

                if (touchedBySegment > 0)
                {
                    modified[i] = true;
                    edit.touched += touchedBySegment;
                }
            }

            report.touchedHeightSamples += edit.touched;
            edit.Commit();
        }

        for (int i = 0; i < count; i++)
        {
            if (modified[i]) report.modifiedSegments++;
        }

        if (report.touchedHeightSamples > 0 && alignNodes)
        {
            report.adjustedNodes = AlignAllNodesToTerrain(cityData, new UnityTerrainSampler(terrains));
            if (report.adjustedNodes > 0)
            {
                EditorUtility.SetDirty(cityData);
            }
        }

        return report;
    }

    public static BlockFlattenReport FlattenTerrainUnderBlocks(CityManager manager)
    {
        BlockFlattenReport report = new BlockFlattenReport();
        CityData cityData = manager != null ? manager.GetCityData() : null;
        if (cityData == null)
        {
            return report;
        }

        Terrain[] terrains = GetCityTerrains();
        if (terrains.Length == 0)
        {
            report.noTerrainFound = true;
            return report;
        }

        if (cityData.blocks == null || cityData.blocks.Count == 0)
        {
            return report;
        }

        float blockFalloff = Mathf.Max(0.1f, cityData.roadTerrainFalloff);
        float blockBlendStrength = Mathf.Clamp01(cityData.roadTerrainBlendStrength);

        int count = cityData.blocks.Count;
        // Piano inclinato dell'isolato, lo stesso di suolo, spazi aperti e lotti (CityBlockPlane).
        var planes = new CityBlockPlane[count];
        var valid = new bool[count];
        for (int i = 0; i < count; i++)
        {
            CityBlock block = cityData.blocks[i];
            report.processedBlocks++;
            if (block == null || block.vertices == null || block.vertices.Count < 3)
            {
                report.invalidBlocks++;
                continue;
            }

            planes[i] = CityBlockPlane.ForBlock(block);
            valid[i] = true;
        }

        var onTerrain = new bool[count];
        var modified = new bool[count];
        foreach (Terrain terrain in terrains)
        {
            HeightmapEdit edit = HeightmapEdit.Begin(terrain, "Flatten Terrain Under Blocks");
            if (edit == null)
            {
                continue;
            }

            for (int i = 0; i < count; i++)
            {
                if (!valid[i]) continue;
                List<Vector3> polygon = cityData.blocks[i].vertices;
                if (!TryGetHeightmapBounds(polygon, edit.position, edit.size, edit.resolution, blockFalloff, out int minX, out int maxX, out int minZ, out int maxZ))
                {
                    continue;
                }

                onTerrain[i] = true;
                int touchedByBlock = ApplySoftFlattenPolygon(
                    edit.heights,
                    edit.resolution,
                    edit.position,
                    edit.size,
                    polygon,
                    minX,
                    maxX,
                    minZ,
                    maxZ,
                    planes[i],
                    blockFalloff,
                    blockBlendStrength,
                    true
                );

                if (touchedByBlock > 0)
                {
                    modified[i] = true;
                    edit.touched += touchedByBlock;
                }
            }

            report.touchedHeightSamples += edit.touched;
            edit.Commit();
        }

        for (int i = 0; i < count; i++)
        {
            if (valid[i] && !onTerrain[i]) report.blocksOutsideTerrain++;
            if (modified[i]) report.modifiedBlocks++;
        }

        return report;
    }

    public struct VegetationClearReport
    {
        public int removedTrees;
        public int clearedDetailCells;
        public int terrains;

        public string ToMultilineString()
        {
            return "Alberi rimossi: " + removedTrees + "\n" +
                   "Celle di dettaglio (erba, rocce) svuotate: " + clearedDetailCells + "\n" +
                   "Terrain interessati: " + terrains;
        }
    }

    /// <summary>
    /// Toglie alberi e dettagli del terreno (erba, rocce: quelli di Gaia, GeNa o dipinti a mano) dentro
    /// gli isolati e lungo le strade, marciapiedi compresi. Lavora su tutti i tile del terreno.
    /// </summary>
    public static VegetationClearReport ClearTerrainVegetationUnderCity(CityManager manager)
    {
        VegetationClearReport report = new VegetationClearReport();
        CityData cityData = manager != null ? manager.GetCityData() : null;
        if (cityData == null) return report;
        Terrain[] terrains = GetCityTerrains();
        if (terrains.Length == 0) return report;

        var areas = new List<List<Vector3>>();
        if (cityData.blocks != null)
        {
            foreach (CityBlock block in cityData.blocks)
            {
                if (block != null && block.vertices != null && block.vertices.Count >= 3) areas.Add(block.vertices);
            }
        }

        var corridors = new List<(Vector3 a, Vector3 b, float radius)>();
        if (cityData.segments != null)
        {
            const float corridorMargin = 1.5f;
            foreach (CitySegment segment in cityData.segments)
            {
                if (segment == null) continue;
                List<Vector3> points = CityRoadGeometry.SampleSegment(cityData, segment, Mathf.Max(12, CityRoadGeometry.DefaultCurveSamples * 2));
                if (points == null || points.Count < 2) continue;
                float radius = CityRoadGeometry.GetRoadWidth(cityData, segment) * 0.5f + corridorMargin;
                for (int i = 1; i < points.Count; i++) corridors.Add((points[i - 1], points[i], radius));
            }
        }
        if (areas.Count == 0 && corridors.Count == 0) return report;

        // Indice a celle per non confrontare ogni albero con ogni isolato e ogni tratto.
        const float cell = 64f;
        var areaCells = new Dictionary<long, List<int>>();
        for (int i = 0; i < areas.Count; i++)
        {
            Bounds2D(areas[i], 0f, out Vector2 min, out Vector2 max);
            AddToCells(areaCells, min, max, cell, i);
        }
        var corridorCells = new Dictionary<long, List<int>>();
        for (int i = 0; i < corridors.Count; i++)
        {
            var c = corridors[i];
            Vector2 min = new Vector2(Mathf.Min(c.a.x, c.b.x) - c.radius, Mathf.Min(c.a.z, c.b.z) - c.radius);
            Vector2 max = new Vector2(Mathf.Max(c.a.x, c.b.x) + c.radius, Mathf.Max(c.a.z, c.b.z) + c.radius);
            AddToCells(corridorCells, min, max, cell, i);
        }

        bool IsCityGround(float x, float z)
        {
            long key = CellKey(Mathf.FloorToInt(x / cell), Mathf.FloorToInt(z / cell));
            if (corridorCells.TryGetValue(key, out List<int> nearCorridors))
            {
                Vector2 p = new Vector2(x, z);
                foreach (int index in nearCorridors)
                {
                    var c = corridors[index];
                    Vector2 a = new Vector2(c.a.x, c.a.z);
                    Vector2 ab = new Vector2(c.b.x, c.b.z) - a;
                    float lengthSq = ab.sqrMagnitude;
                    float t = lengthSq > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lengthSq) : 0f;
                    if (Vector2.Distance(p, a + ab * t) <= c.radius) return true;
                }
            }
            if (areaCells.TryGetValue(key, out List<int> nearAreas))
            {
                foreach (int index in nearAreas)
                {
                    if (PointInPolygonXZ(x, z, areas[index])) return true;
                }
            }
            return false;
        }

        foreach (Terrain terrain in terrains)
        {
            TerrainData data = terrain.terrainData;
            Vector3 origin = terrain.GetPosition();
            Vector3 size = data.size;
            bool changed = false;

            TreeInstance[] trees = data.treeInstances;
            var kept = new List<TreeInstance>(trees.Length);
            foreach (TreeInstance tree in trees)
            {
                float x = origin.x + tree.position.x * size.x;
                float z = origin.z + tree.position.z * size.z;
                if (IsCityGround(x, z)) report.removedTrees++;
                else kept.Add(tree);
            }
            if (kept.Count != trees.Length)
            {
                Undo.RecordObject(data, "Clear City Vegetation");
                data.SetTreeInstances(kept.ToArray(), true);
                changed = true;
            }

            int layers = data.detailPrototypes != null ? data.detailPrototypes.Length : 0;
            int detailResolution = data.detailResolution;
            if (layers > 0 && detailResolution > 0)
            {
                var mask = new bool[detailResolution, detailResolution];
                int masked = 0;
                for (int z = 0; z < detailResolution; z++)
                {
                    float worldZ = origin.z + (z + 0.5f) / detailResolution * size.z;
                    for (int x = 0; x < detailResolution; x++)
                    {
                        float worldX = origin.x + (x + 0.5f) / detailResolution * size.x;
                        if (!IsCityGround(worldX, worldZ)) continue;
                        mask[z, x] = true;
                        masked++;
                    }
                }
                if (masked > 0)
                {
                    if (!changed) Undo.RecordObject(data, "Clear City Vegetation");
                    for (int layer = 0; layer < layers; layer++)
                    {
                        int[,] detail = data.GetDetailLayer(0, 0, detailResolution, detailResolution, layer);
                        bool layerChanged = false;
                        for (int z = 0; z < detailResolution; z++)
                        for (int x = 0; x < detailResolution; x++)
                        {
                            if (!mask[z, x] || detail[z, x] == 0) continue;
                            detail[z, x] = 0;
                            report.clearedDetailCells++;
                            layerChanged = true;
                        }
                        if (layerChanged) data.SetDetailLayer(0, 0, layer, detail);
                    }
                    changed = true;
                }
            }

            if (changed)
            {
                report.terrains++;
                EditorUtility.SetDirty(data);
                terrain.Flush();
            }
        }

        return report;
    }

    private static long CellKey(int x, int z) => ((long)x << 32) ^ (uint)z;

    private static void AddToCells(Dictionary<long, List<int>> cells, Vector2 min, Vector2 max, float cell, int index)
    {
        for (int x = Mathf.FloorToInt(min.x / cell); x <= Mathf.FloorToInt(max.x / cell); x++)
        for (int z = Mathf.FloorToInt(min.y / cell); z <= Mathf.FloorToInt(max.y / cell); z++)
        {
            long key = CellKey(x, z);
            if (!cells.TryGetValue(key, out List<int> list)) cells[key] = list = new List<int>();
            list.Add(index);
        }
    }

    private static void Bounds2D(List<Vector3> polygon, float padding, out Vector2 min, out Vector2 max)
    {
        min = new Vector2(float.MaxValue, float.MaxValue);
        max = new Vector2(float.MinValue, float.MinValue);
        foreach (Vector3 p in polygon)
        {
            min = Vector2.Min(min, new Vector2(p.x, p.z));
            max = Vector2.Max(max, new Vector2(p.x, p.z));
        }
        min -= Vector2.one * padding;
        max += Vector2.one * padding;
    }

    /// <summary>
    /// Adatta il terreno alla città prima di posare gli edifici: isolati in piano alla quota del loro
    /// suolo, lotti alla quota dei loro edifici, strade alla quota della carreggiata (per ultime, così
    /// vincono sulle sfumature degli isolati), poi via alberi e dettagli da isolati e strade.
    /// Le quote della città non cambiano: è il terreno a seguirle.
    /// Le superfici generate dopo (suolo degli isolati) richiedono poi
    /// <see cref="LowerTerrainUnderCitySurfaces"/>, che "Costruisci città" esegue alla fine.
    /// </summary>
    public static string ShapeTerrainForCity(CityManager manager, out bool noTerrain)
    {
        noTerrain = GetCityTerrains().Length == 0;
        if (noTerrain) return "Terreno: nessun Terrain nella scena, saltato";
        // Lotti (e quindi edifici) sul piano del loro isolato: lo stesso del suolo e dello spianamento.
        CityData data = manager != null ? manager.GetCityData() : null;
        int alignedLots = CityBlockPlane.AlignLots(data);
        if (alignedLots > 0) EditorUtility.SetDirty(data);
        BlockFlattenReport blocks = FlattenTerrainUnderBlocks(manager);
        TerrainFlattenReport lots = FlattenTerrainUnderLots(manager);
        RoadFlattenReport roads = FlattenTerrainUnderRoads(manager, false);
        VegetationClearReport vegetation = ClearTerrainVegetationUnderCity(manager);
        return "Terreno: spianato sotto " + blocks.modifiedBlocks + " isolati, " + lots.modifiedLots + " lotti e " +
               roads.modifiedSegments + " tratti di strada; rimossi " + vegetation.removedTrees + " alberi" +
               (vegetation.clearedDetailCells > 0 ? " e " + vegetation.clearedDetailCells + " celle di erba/dettagli" : "");
    }

    /// <summary>Distanza minima (m) tra il terreno e le superfici calpestabili generate sopra di esso.</summary>
    public const float SurfaceTerrainClearance = 0.15f;

    /// <summary>
    /// Distanza (m) tra il terreno e le superfici lontano dai loro bordi. Da lontano Unity disegna il terreno
    /// semplificato (LOD) e i suoi triangoli possono salire di parecchio sopra la heightmap: con soli
    /// <see cref="SurfaceTerrainClearance"/> bucherebbero il suolo. Sotto la superficie il terreno non si vede.
    /// </summary>
    public const float InteriorTerrainClearance = 1f;

    /// <summary>Campioni dal bordo della superficie entro cui si passa da 0,15 m alla distanza interna.</summary>
    private const int InteriorClearanceRamp = 4;

    /// <summary>
    /// Abbassa il terreno dove spunterebbe attraverso le superfici già generate: carreggiate (bombate, quindi
    /// più basse ai bordi che sull'asse), incroci, marciapiedi, cordoli e suolo degli isolati. Per ogni campione
    /// della heightmap sotto (o a un passo da) una faccia orizzontale, il terreno scende a
    /// <see cref="SurfaceTerrainClearance"/> sotto la faccia; lontano dai bordi delle superfici scende fino a
    /// <see cref="InteriorTerrainClearance"/>, contro il terreno semplificato visto da lontano. Non viene mai alzato.
    /// Restituisce il numero di abbassamenti applicati (un campione può contare più volte).
    /// </summary>
    public static int LowerTerrainUnderCitySurfaces(CityManager manager)
    {
        if (manager == null) return 0;
        Terrain[] terrains = GetCityTerrains();
        if (terrains.Length == 0) return 0;

        var filters = new List<MeshFilter>();
        foreach (RoadMeshGeneratedOutput output in manager.GetComponentsInChildren<RoadMeshGeneratedOutput>(true))
        {
            if (output.transform.parent == manager.transform) filters.AddRange(output.GetComponentsInChildren<MeshFilter>(true));
        }
        Transform blockGround = manager.transform.Find(BSCCityBuilder.Editor.Roads.BlockGroundBuilder.RootName);
        if (blockGround != null) filters.AddRange(blockGround.GetComponentsInChildren<MeshFilter>(true));
        // Suolo e vialetti degli spazi aperti: stanno sul piano dell'isolato come lotti ed edifici, quindi
        // abbassare il terreno sotto di essi non lascia edifici sospesi. Gli oggetti (panchine, siepi) no.
        Transform openSpace = manager.transform.Find(BSCCityBuilder.Editor.Roads.OpenSpaceHost.OutputRootName);
        Transform openSpaceGround = openSpace != null ? openSpace.Find("Suolo") : null;
        if (openSpaceGround != null) filters.AddRange(openSpaceGround.GetComponentsInChildren<MeshFilter>(true));

        // Triangoli orizzontali in coordinate mondo: le pareti (cordoli, bordi) non sostengono nulla.
        var triangles = new List<Vector3>();
        foreach (MeshFilter filter in filters)
        {
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            Renderer renderer = filter != null ? filter.GetComponent<Renderer>() : null;
            if (mesh == null || renderer == null || !renderer.enabled) continue;
            Matrix4x4 toWorld = filter.transform.localToWorldMatrix;
            Vector3[] vertices = mesh.vertices;
            int[] indices = mesh.triangles;
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                Vector3 a = toWorld.MultiplyPoint3x4(vertices[indices[i]]);
                Vector3 b = toWorld.MultiplyPoint3x4(vertices[indices[i + 1]]);
                Vector3 c = toWorld.MultiplyPoint3x4(vertices[indices[i + 2]]);
                Vector3 normal = Vector3.Cross(b - a, c - a);
                float magnitude = normal.magnitude;
                // Solo facce rivolte verso l'alto: i fondi di cordoli e marciapiedi non sostengono nulla.
                if (magnitude < 1e-6f || normal.y / magnitude < 0.7f) continue;
                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(c);
            }
        }
        if (triangles.Count == 0) return 0;

        int lowered = 0;
        foreach (Terrain terrain in terrains)
        {
            HeightmapEdit edit = HeightmapEdit.Begin(terrain, "Lower Terrain Under City Surfaces");
            if (edit == null) continue;
            int last = edit.resolution - 1;
            float stepX = edit.size.x / last;
            float stepZ = edit.size.z / last;
            float reach = Mathf.Max(stepX, stepZ);
            // Quota della superficie sopra i campioni coperti (dentro un triangolo); NaN = scoperto.
            var surface = new float[edit.resolution, edit.resolution];
            for (int z = 0; z <= last; z++)
            for (int x = 0; x <= last; x++)
                surface[z, x] = float.NaN;
            int coverMinX = int.MaxValue, coverMaxX = -1, coverMinZ = int.MaxValue, coverMaxZ = -1;

            for (int t = 0; t < triangles.Count; t += 3)
            {
                Vector3 a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                float minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - reach;
                float maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + reach;
                float minZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - reach;
                float maxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z)) + reach;
                int x0 = Mathf.Max(0, Mathf.CeilToInt((minX - edit.position.x) / stepX));
                int x1 = Mathf.Min(last, Mathf.FloorToInt((maxX - edit.position.x) / stepX));
                int z0 = Mathf.Max(0, Mathf.CeilToInt((minZ - edit.position.z) / stepZ));
                int z1 = Mathf.Min(last, Mathf.FloorToInt((maxZ - edit.position.z) / stepZ));
                if (x0 > x1 || z0 > z1) continue;

                for (int z = z0; z <= z1; z++)
                {
                    float worldZ = edit.position.z + z * stepZ;
                    for (int x = x0; x <= x1; x++)
                    {
                        float worldX = edit.position.x + x * stepX;
                        float distance = ClosestPointOnTriangleXZ(worldX, worldZ, a, b, c, out float surfaceY);
                        if (distance > reach) continue;
                        if (distance <= 1e-3f)
                        {
                            float previousSurface = surface[z, x];
                            if (float.IsNaN(previousSurface) || surfaceY < previousSurface) surface[z, x] = surfaceY;
                            coverMinX = Mathf.Min(coverMinX, x);
                            coverMaxX = Mathf.Max(coverMaxX, x);
                            coverMinZ = Mathf.Min(coverMinZ, z);
                            coverMaxZ = Mathf.Max(coverMaxZ, z);
                        }
                        edit.touched += LowerSample(edit, x, z, surfaceY - SurfaceTerrainClearance);
                    }
                }
            }

            // Lontano dai bordi delle superfici il terreno scende di più (vedi InteriorTerrainClearance).
            if (coverMaxX >= 0)
            {
                int[,] depth = CoveredDepth(surface, coverMinX, coverMaxX, coverMinZ, coverMaxZ);
                for (int z = coverMinZ; z <= coverMaxZ; z++)
                for (int x = coverMinX; x <= coverMaxX; x++)
                {
                    int k = depth[z - coverMinZ, x - coverMinX];
                    if (k <= 1) continue;
                    float blend = Mathf.Clamp01((k - 1f) / (InteriorClearanceRamp - 1f));
                    float clearance = Mathf.Lerp(SurfaceTerrainClearance, InteriorTerrainClearance, blend);
                    edit.touched += LowerSample(edit, x, z, surface[z, x] - clearance);
                }
            }

            lowered += edit.touched;
            edit.Commit();
        }
        return lowered;
    }

    /// <summary>Porta il campione alla quota mondo indicata, se è più alto. Restituisce 1 se l'ha abbassato.</summary>
    private static int LowerSample(HeightmapEdit edit, int x, int z, float worldY)
    {
        float target = (worldY - edit.position.y) / edit.size.y;
        if (edit.heights[z, x] <= target) return 0;
        edit.heights[z, x] = Mathf.Clamp01(target);
        return 1;
    }

    /// <summary>
    /// Per ogni campione coperto nel riquadro, distanza (in campioni, a scacchiera) dal più vicino campione
    /// scoperto, fino a <see cref="InteriorClearanceRamp"/>: 1 = bordo della superficie. 0 = scoperto.
    /// </summary>
    private static int[,] CoveredDepth(float[,] surface, int minX, int maxX, int minZ, int maxZ)
    {
        int width = maxX - minX + 1, height = maxZ - minZ + 1;
        var depth = new int[height, width];
        for (int z = 0; z < height; z++)
        for (int x = 0; x < width; x++)
            depth[z, x] = float.IsNaN(surface[z + minZ, x + minX]) ? 0 : InteriorClearanceRamp;
        // Fuori dal riquadro è tutto scoperto: i campioni sul suo bordo valgono al massimo 1.
        for (int pass = 0; pass < 2; pass++)
        {
            bool forward = pass == 0;
            for (int i = 0; i < height; i++)
            {
                int z = forward ? i : height - 1 - i;
                for (int j = 0; j < width; j++)
                {
                    int x = forward ? j : width - 1 - j;
                    if (depth[z, x] == 0) continue;
                    int best = depth[z, x];
                    for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dz == 0 && dx == 0) continue;
                        int nz = z + dz, nx = x + dx;
                        int neighbour = nz < 0 || nz >= height || nx < 0 || nx >= width ? 0 : depth[nz, nx];
                        if (neighbour + 1 < best) best = neighbour + 1;
                    }
                    depth[z, x] = best;
                }
            }
        }
        return depth;
    }

    /// <summary>
    /// Distanza in pianta tra il punto (x, z) e il triangolo abc, e quota del triangolo nel suo punto
    /// più vicino (dentro il triangolo: la quota sopra il punto).
    /// </summary>
    private static float ClosestPointOnTriangleXZ(float x, float z, Vector3 a, Vector3 b, Vector3 c, out float height)
    {
        Vector2 p = new Vector2(x, z);
        Vector2 pa = new Vector2(a.x, a.z), pb = new Vector2(b.x, b.z), pc = new Vector2(c.x, c.z);
        Vector2 v0 = pb - pa, v1 = pc - pa, v2 = p - pa;
        float denominator = v0.x * v1.y - v1.x * v0.y;
        if (Mathf.Abs(denominator) > 1e-8f)
        {
            float u = (v2.x * v1.y - v1.x * v2.y) / denominator;
            float v = (v0.x * v2.y - v2.x * v0.y) / denominator;
            if (u >= 0f && v >= 0f && u + v <= 1f)
            {
                height = a.y + u * (b.y - a.y) + v * (c.y - a.y);
                return 0f;
            }
        }

        float best = float.MaxValue;
        height = a.y;
        ClosestOnEdge(p, a, b, ref best, ref height);
        ClosestOnEdge(p, b, c, ref best, ref height);
        ClosestOnEdge(p, c, a, ref best, ref height);
        return best;
    }

    private static void ClosestOnEdge(Vector2 p, Vector3 a, Vector3 b, ref float best, ref float height)
    {
        Vector2 pa = new Vector2(a.x, a.z);
        Vector2 ab = new Vector2(b.x, b.z) - pa;
        float lengthSq = ab.sqrMagnitude;
        float t = lengthSq > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - pa, ab) / lengthSq) : 0f;
        float distance = Vector2.Distance(p, pa + ab * t);
        if (distance >= best) return;
        best = distance;
        height = Mathf.Lerp(a.y, b.y, t);
    }

    private static int ClearRoot(Transform root)
    {
        if (root == null)
        {
            return 0;
        }

        int removedCount = CountHierarchyObjects(root);
        CityGeneratedUndo.Destroy(root.gameObject);
        return removedCount;
    }

    private static int CountHierarchyObjects(Transform root)
    {
        int count = 0;
        Queue<Transform> queue = new Queue<Transform>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            Transform current = queue.Dequeue();
            count++;
            for (int i = 0; i < current.childCount; i++)
            {
                queue.Enqueue(current.GetChild(i));
            }
        }

        return count;
    }

    /// <summary>True se nella scena ci sono già edifici costruiti dal City Builder.</summary>
    public static bool HasSpawnedBuildings()
    {
        GameObject rootObject = GameObject.Find(SpawnRootName);
        return rootObject != null && rootObject.transform.childCount > 0;
    }

    private static Transform GetOrCreateRoot()
    {
        GameObject rootObject = GameObject.Find(SpawnRootName);
        if (rootObject != null)
        {
            return rootObject.transform;
        }

        rootObject = new GameObject(SpawnRootName);
        CityGeneratedUndo.RegisterCreated(rootObject, "Create Building Spawn Root");
        return rootObject.transform;
    }

    private static Transform GetOrCreateBlockParent(Transform root, int blockId)
    {
        string blockName = "Block_" + blockId;
        Transform blockParent = root.Find(blockName);
        if (blockParent != null)
        {
            return blockParent;
        }

        GameObject blockObject = new GameObject(blockName);
        CityGeneratedUndo.RegisterCreated(blockObject, "Create Block Spawn Parent");
        blockObject.transform.SetParent(root, false);
        return blockObject.transform;
    }

    private static List<GameObject> CollectValidPrefabs(List<GameObject> prefabs)
    {
        List<GameObject> validPrefabs = new List<GameObject>();
        if (prefabs == null)
        {
            return validPrefabs;
        }

        for (int i = 0; i < prefabs.Count; i++)
        {
            if (prefabs[i] != null)
            {
                validPrefabs.Add(prefabs[i]);
            }
        }

        return validPrefabs;
    }

    private static List<GameObject> CollectPrefabsWithMetadata(List<GameObject> prefabs)
    {
        List<GameObject> result = new List<GameObject>();
        if (prefabs == null)
        {
            return result;
        }

        for (int i = 0; i < prefabs.Count; i++)
        {
            GameObject prefab = prefabs[i];
            if (prefab != null && prefab.GetComponent<CityBuilderPrefab>() != null)
            {
                result.Add(prefab);
            }
        }

        return result;
    }

    private static List<GameObject> CollectZonePrefabsWithMetadata(ZoneType zone)
    {
        List<GameObject> result = new List<GameObject>();
        if (zone == null)
        {
            return result;
        }

        List<ZonePrefabSpawnEntry> entries = zone.GetLayoutPrefabEntries();
        for (int i = 0; i < entries.Count; i++)
        {
            result.Add(entries[i].prefab);
        }

        return result;
    }

    private static List<CityLot> GetLotsForBlock(CityData cityData, int blockId)
    {
        List<CityLot> lots = new List<CityLot>();
        for (int i = 0; i < cityData.lots.Count; i++)
        {
            CityLot lot = cityData.lots[i];
            if (lot != null && lot.blockID == blockId)
            {
                lots.Add(lot);
            }
        }

        return lots;
    }
 
    // ─────────────────────────────────────────────────────────────────────────────

    private static bool TryGetLotPose(CityLot lot, out Vector3 center, out Quaternion rotation, out float width, out float depth)
    {
        center = lot != null ? lot.buildingCenter : Vector3.zero;
        rotation = Quaternion.identity;
        width = 0f;
        depth = 0f;

        if (lot == null || lot.vertices == null || lot.vertices.Count < 4)
        {
            return false;
        }

        Vector3 frontL = lot.vertices[0];
        Vector3 frontR = lot.vertices[1];
        Vector3 backR = lot.vertices[2];
        Vector3 backL = lot.vertices[3];

        width = Vector3.Distance(frontL, frontR);
        float depthL = Vector3.Distance(frontL, backL);
        float depthR = Vector3.Distance(frontR, backR);
        depth = (depthL + depthR) * 0.5f;

        if (width < 0.1f || depth < 0.1f)
        {
            return false;
        }

        Vector3 lotForward = ((backL + backR) * 0.5f - (frontL + frontR) * 0.5f).normalized;
        lotForward.y = 0f;
        if (lotForward.sqrMagnitude < 0.0001f)
        {
            lotForward = Vector3.forward;
        }

        rotation = Quaternion.LookRotation(lotForward, Vector3.up);
        center = lot.buildingCenter;

        return true;
    }

    private static Quaternion ExtractYawOnlyRotation(Quaternion inputRotation)
    {
        Vector3 flatForward = inputRotation * Vector3.forward;
        flatForward.y = 0f;
        if (flatForward.sqrMagnitude < 0.0001f)
        {
            return Quaternion.identity;
        }

        return Quaternion.LookRotation(flatForward.normalized, Vector3.up);
    }

    private static Vector3 ComputeLotMatchedSpawnPosition(
        CityBuilderPrefab metadata,
        Vector3 lotCenter,
        Vector3 lotFrontCenter,
        Vector3 lotBackCenter,
        Quaternion spawnRotation)
    {
        if (metadata.TryGetPlacementBounds(
            out Vector3 scaledBoundsCenter,
            out Vector2 alignedBoundsSize))
        {
            Vector3 inward = lotBackCenter - lotFrontCenter;
            inward.y = 0f;
            if (inward.sqrMagnitude > 0.0001f)
            {
                inward.Normalize();
                float margin = Mathf.Max(0f, metadata.separationMargin);
                Vector3 desiredBoundsCenter =
                    lotFrontCenter +
                    inward * (alignedBoundsSize.y * 0.5f + margin);
                Vector3 localCenterXZ = new Vector3(
                    scaledBoundsCenter.x, 0f, scaledBoundsCenter.z);
                Vector3 alignedSpawnPosition =
                    desiredBoundsCenter - spawnRotation * localCenterXZ;
                alignedSpawnPosition.y = lotCenter.y - metadata.pivotOffset.y;
                return alignedSpawnPosition;
            }
        }

        Vector3 pivotOffsetXZ = new Vector3(metadata.pivotOffset.x, 0f, metadata.pivotOffset.z);
        Vector3 worldPivotOffsetXZ = spawnRotation * pivotOffsetXZ;
        Vector3 spawnPosition = lotCenter - worldPivotOffsetXZ;

        // Mantiene il prefab centrato lateralmente nel lotto, ma sposta il suo
        // piano di facciata lungo la normale fino al fronte effettivo del lotto.
        Vector3 frontDirection = spawnRotation * metadata.GetFrontageDirectionLocal();
        frontDirection.y = 0f;
        if (frontDirection.sqrMagnitude > 0.0001f)
        {
            frontDirection.Normalize();
            Vector3 frontageOffsetXZ = new Vector3(
                metadata.frontageOffset.x, 0f, metadata.frontageOffset.z);
            Vector3 currentFrontage = spawnPosition + spawnRotation * frontageOffsetXZ;
            float normalCorrection = Vector3.Dot(
                lotFrontCenter - currentFrontage, frontDirection);
            spawnPosition += frontDirection * normalCorrection;
        }

        spawnPosition.y = lotCenter.y - metadata.pivotOffset.y;
        return spawnPosition;
    }

    private static bool TryBuildSpawnFootprint(
        CityBuilderPrefab metadata,
        Vector3 spawnPosition,
        Quaternion spawnRotation,
        out Vector2[] polygon)
    {
        polygon = null;
        if (metadata == null ||
            !metadata.TryGetPlacementBounds(
                out Vector3 localBoundsCenter,
                out Vector2 alignedSize))
        {
            return false;
        }

        Vector3 center = spawnPosition + spawnRotation * new Vector3(
            localBoundsCenter.x, 0f, localBoundsCenter.z);
        Vector3 outward = spawnRotation * metadata.GetFrontageDirectionLocal();
        outward.y = 0f;
        if (outward.sqrMagnitude < 0.0001f) return false;
        outward.Normalize();
        Vector3 inward = -outward;
        Vector3 tangent = new Vector3(-outward.z, 0f, outward.x).normalized;
        float margin = Mathf.Max(0f, metadata.separationMargin);
        float halfWidth = alignedSize.x * 0.5f + margin;
        float halfDepth = alignedSize.y * 0.5f + margin;

        Vector3 frontLeft = center - tangent * halfWidth - inward * halfDepth;
        Vector3 frontRight = center + tangent * halfWidth - inward * halfDepth;
        Vector3 backRight = center + tangent * halfWidth + inward * halfDepth;
        Vector3 backLeft = center - tangent * halfWidth + inward * halfDepth;
        polygon = new[]
        {
            new Vector2(frontLeft.x, frontLeft.z),
            new Vector2(frontRight.x, frontRight.z),
            new Vector2(backRight.x, backRight.z),
            new Vector2(backLeft.x, backLeft.z)
        };
        return true;
    }

    private static bool OverlapsAnySpawnFootprint(
        Vector2[] candidate,
        Dictionary<Vector2Int, List<Vector2[]>> occupied)
    {
        GetSpawnFootprintCellRange(
            candidate,
            out int minX,
            out int maxX,
            out int minY,
            out int maxY);
        var checkedPolygons = new HashSet<Vector2[]>();
        for (int x = minX; x <= maxX; x++)
        {
            for (int y = minY; y <= maxY; y++)
            {
                if (!occupied.TryGetValue(
                    new Vector2Int(x, y),
                    out List<Vector2[]> polygons))
                {
                    continue;
                }
                for (int i = 0; i < polygons.Count; i++)
                {
                    if (checkedPolygons.Add(polygons[i]) &&
                        SpawnFootprintsOverlap(candidate, polygons[i]))
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private static void RegisterSpawnFootprint(
        Vector2[] polygon,
        Dictionary<Vector2Int, List<Vector2[]>> occupied)
    {
        GetSpawnFootprintCellRange(
            polygon,
            out int minX,
            out int maxX,
            out int minY,
            out int maxY);
        for (int x = minX; x <= maxX; x++)
        {
            for (int y = minY; y <= maxY; y++)
            {
                Vector2Int key = new Vector2Int(x, y);
                if (!occupied.TryGetValue(key, out List<Vector2[]> polygons))
                {
                    polygons = new List<Vector2[]>();
                    occupied.Add(key, polygons);
                }
                polygons.Add(polygon);
            }
        }
    }

    private static void GetSpawnFootprintCellRange(
        Vector2[] polygon,
        out int minX,
        out int maxX,
        out int minY,
        out int maxY)
    {
        float rawMinX = float.MaxValue;
        float rawMaxX = float.MinValue;
        float rawMinY = float.MaxValue;
        float rawMaxY = float.MinValue;
        for (int i = 0; i < polygon.Length; i++)
        {
            rawMinX = Mathf.Min(rawMinX, polygon[i].x);
            rawMaxX = Mathf.Max(rawMaxX, polygon[i].x);
            rawMinY = Mathf.Min(rawMinY, polygon[i].y);
            rawMaxY = Mathf.Max(rawMaxY, polygon[i].y);
        }
        minX = Mathf.FloorToInt(rawMinX / SpawnCollisionCellSize);
        maxX = Mathf.FloorToInt(rawMaxX / SpawnCollisionCellSize);
        minY = Mathf.FloorToInt(rawMinY / SpawnCollisionCellSize);
        maxY = Mathf.FloorToInt(rawMaxY / SpawnCollisionCellSize);
    }

    private static bool SpawnFootprintsOverlap(Vector2[] left, Vector2[] right)
    {
        return !HasSpawnSeparator(left, right) &&
               !HasSpawnSeparator(right, left);
    }

    private static bool HasSpawnSeparator(Vector2[] source, Vector2[] other)
    {
        for (int edgeIndex = 0; edgeIndex < source.Length; edgeIndex++)
        {
            Vector2 edge =
                source[(edgeIndex + 1) % source.Length] - source[edgeIndex];
            Vector2 axis = new Vector2(-edge.y, edge.x).normalized;
            float sourceMin = float.MaxValue;
            float sourceMax = float.MinValue;
            float otherMin = float.MaxValue;
            float otherMax = float.MinValue;
            for (int i = 0; i < source.Length; i++)
            {
                float projection = Vector2.Dot(source[i], axis);
                sourceMin = Mathf.Min(sourceMin, projection);
                sourceMax = Mathf.Max(sourceMax, projection);
            }
            for (int i = 0; i < other.Length; i++)
            {
                float projection = Vector2.Dot(other[i], axis);
                otherMin = Mathf.Min(otherMin, projection);
                otherMax = Mathf.Max(otherMax, projection);
            }
            if (sourceMax <= otherMin || otherMax <= sourceMin) return true;
        }
        return false;
    }

    private static bool TryGetLotPolygon(CityLot lot, out List<Vector3> polygon)
    {
        polygon = null;
        if (lot == null || lot.vertices == null || lot.vertices.Count < 3)
        {
            return false;
        }

        polygon = lot.vertices;
        return true;
    }

    private static bool TryGetHeightmapBounds(
        List<Vector3> polygon,
        Vector3 terrainPosition,
        Vector3 terrainSize,
        int resolution,
        float paddingWorld,
        out int minX,
        out int maxX,
        out int minZ,
        out int maxZ)
    {
        minX = resolution - 1;
        minZ = resolution - 1;
        maxX = 0;
        maxZ = 0;

        int rawMinX = int.MaxValue;
        int rawMaxX = int.MinValue;
        int rawMinZ = int.MaxValue;
        int rawMaxZ = int.MinValue;

        for (int i = 0; i < polygon.Count; i++)
        {
            Vector3 point = polygon[i];
            float xNormalized = (point.x - terrainPosition.x) / terrainSize.x;
            float zNormalized = (point.z - terrainPosition.z) / terrainSize.z;
            float padX = paddingWorld / terrainSize.x;
            float padZ = paddingWorld / terrainSize.z;

            int xPixelMin = Mathf.FloorToInt((xNormalized - padX) * (resolution - 1));
            int xPixelMax = Mathf.CeilToInt((xNormalized + padX) * (resolution - 1));
            int zPixelMin = Mathf.FloorToInt((zNormalized - padZ) * (resolution - 1));
            int zPixelMax = Mathf.CeilToInt((zNormalized + padZ) * (resolution - 1));

            rawMinX = Mathf.Min(rawMinX, xPixelMin);
            rawMaxX = Mathf.Max(rawMaxX, xPixelMax);
            rawMinZ = Mathf.Min(rawMinZ, zPixelMin);
            rawMaxZ = Mathf.Max(rawMaxZ, zPixelMax);
        }

        if (rawMaxX < 0 || rawMinX >= resolution || rawMaxZ < 0 || rawMinZ >= resolution)
        {
            return false;
        }

        minX = Mathf.Clamp(rawMinX, 0, resolution - 1);
        maxX = Mathf.Clamp(rawMaxX, 0, resolution - 1);
        minZ = Mathf.Clamp(rawMinZ, 0, resolution - 1);
        maxZ = Mathf.Clamp(rawMaxZ, 0, resolution - 1);

        return minX <= maxX && minZ <= maxZ;
    }

    private static int ApplySoftFlattenPolygon(
        float[,] heights,
        int resolution,
        Vector3 terrainPosition,
        Vector3 terrainSize,
        List<Vector3> polygon,
        int minX,
        int maxX,
        int minZ,
        int maxZ,
        CityBlockPlane target,
        float falloffWorld,
        float blendStrength,
        bool forceInteriorFlat)
    {
        int touchedSamples = 0;
        const float epsilon = 0.0001f;

        float safeFalloff = Mathf.Max(0.0001f, falloffWorld);

        for (int z = minZ; z <= maxZ; z++)
        {
            float zT = (float)z / (resolution - 1);
            float worldZ = terrainPosition.z + zT * terrainSize.z;

            for (int x = minX; x <= maxX; x++)
            {
                float xT = (float)x / (resolution - 1);
                float worldX = terrainPosition.x + xT * terrainSize.x;

                bool insidePolygon = PointInPolygonXZ(worldX, worldZ, polygon);
                float distanceToEdge = DistancePointToPolygonEdgesXZ(worldX, worldZ, polygon);
                float blend = 0f;

                if (insidePolygon)
                {
                    blend = 1f;
                }
                else if (distanceToEdge <= safeFalloff)
                {
                    blend = 1f - Mathf.Clamp01(distanceToEdge / safeFalloff);
                }

                if (blend <= 0f)
                {
                    continue;
                }

                float previous = heights[z, x];
                float effectiveBlend;
                if (insidePolygon && forceInteriorFlat)
                {
                    effectiveBlend = 1f;
                }
                else if (insidePolygon)
                {
                    effectiveBlend = Mathf.Clamp01(blendStrength);
                }
                else
                {
                    effectiveBlend = Mathf.Clamp01(blend * blendStrength);
                }

                float targetHeightNormalized = Mathf.Clamp01((target.HeightAt(worldX, worldZ) - terrainPosition.y) / terrainSize.y);
                float blendedTarget = Mathf.Lerp(previous, targetHeightNormalized, effectiveBlend);
                if (Mathf.Abs(previous - blendedTarget) <= epsilon)
                {
                    continue;
                }

                heights[z, x] = blendedTarget;
                touchedSamples++;
            }
        }

        return touchedSamples;
    }

    private static int ApplyRoadBrush(
        float[,] heights,
        int resolution,
        Vector3 terrainPosition,
        Vector3 terrainSize,
        Vector3 center,
        float innerRadius,
        float outerRadius,
        float targetHeightNormalized,
        float blendStrength)
    {
        if (outerRadius <= 0f || outerRadius < innerRadius)
        {
            return 0;
        }

        float xNormalized = (center.x - terrainPosition.x) / terrainSize.x;
        float zNormalized = (center.z - terrainPosition.z) / terrainSize.z;
        float radiusNormX = outerRadius / terrainSize.x;
        float radiusNormZ = outerRadius / terrainSize.z;

        int minX = Mathf.Clamp(Mathf.FloorToInt((xNormalized - radiusNormX) * (resolution - 1)), 0, resolution - 1);
        int maxX = Mathf.Clamp(Mathf.CeilToInt((xNormalized + radiusNormX) * (resolution - 1)), 0, resolution - 1);
        int minZ = Mathf.Clamp(Mathf.FloorToInt((zNormalized - radiusNormZ) * (resolution - 1)), 0, resolution - 1);
        int maxZ = Mathf.Clamp(Mathf.CeilToInt((zNormalized + radiusNormZ) * (resolution - 1)), 0, resolution - 1);

        const float epsilon = 0.0001f;
        int touched = 0;
        float falloff = Mathf.Max(0.0001f, outerRadius - innerRadius);

        for (int z = minZ; z <= maxZ; z++)
        {
            float zT = (float)z / (resolution - 1);
            float worldZ = terrainPosition.z + zT * terrainSize.z;

            for (int x = minX; x <= maxX; x++)
            {
                float xT = (float)x / (resolution - 1);
                float worldX = terrainPosition.x + xT * terrainSize.x;
                float distance = Vector2.Distance(new Vector2(worldX, worldZ), new Vector2(center.x, center.z));

                float blend = 0f;
                if (distance <= innerRadius)
                {
                    blend = 1f;
                }
                else if (distance <= outerRadius)
                {
                    blend = 1f - Mathf.Clamp01((distance - innerRadius) / falloff);
                }

                if (blend <= 0f)
                {
                    continue;
                }

                float previous = heights[z, x];
                float effectiveBlend = Mathf.Clamp01(blend * blendStrength);
                float blendedTarget = Mathf.Lerp(previous, targetHeightNormalized, effectiveBlend);
                if (Mathf.Abs(previous - blendedTarget) <= epsilon)
                {
                    continue;
                }

                heights[z, x] = blendedTarget;
                touched++;
            }
        }

        return touched;
    }

    private static float DistancePointToPolygonEdgesXZ(float x, float z, List<Vector3> polygon)
    {
        float minDistance = float.MaxValue;
        Vector2 point = new Vector2(x, z);

        for (int i = 0; i < polygon.Count; i++)
        {
            Vector3 a = polygon[i];
            Vector3 b = polygon[(i + 1) % polygon.Count];
            Vector2 va = new Vector2(a.x, a.z);
            Vector2 vb = new Vector2(b.x, b.z);

            Vector2 ab = vb - va;
            float lengthSq = ab.sqrMagnitude;
            float t = lengthSq > 0.0001f ? Mathf.Clamp01(Vector2.Dot(point - va, ab) / lengthSq) : 0f;
            Vector2 projection = va + ab * t;
            float distance = Vector2.Distance(point, projection);
            if (distance < minDistance)
            {
                minDistance = distance;
            }
        }

        return minDistance;
    }

    private static int AlignAllNodesToTerrain(CityData cityData, ICityTerrainSampler sampler)
    {
        if (cityData == null || sampler == null || cityData.nodes == null)
        {
            return 0;
        }

        int adjusted = 0;
        float yOffset = cityData.nodeTerrainYOffset;
        const float epsilon = 0.0001f;

        for (int i = 0; i < cityData.nodes.Count; i++)
        {
            CityNode node = cityData.nodes[i];
            if (node == null || !sampler.TryGetHeight(node.position.x, node.position.z, out float terrainHeight))
            {
                continue;
            }

            float sampledHeight = terrainHeight + yOffset;
            if (Mathf.Abs(sampledHeight - node.position.y) <= epsilon)
            {
                continue;
            }

            Vector3 updatedPosition = node.position;
            updatedPosition.y = sampledHeight;
            node.position = updatedPosition;
            adjusted++;
        }

        return adjusted;
    }

    private static bool PointInPolygonXZ(float x, float z, List<Vector3> polygon)
    {
        bool inside = false;
        int count = polygon.Count;

        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            Vector3 a = polygon[i];
            Vector3 b = polygon[j];
            bool intersects = ((a.z > z) != (b.z > z)) &&
                              (x < (b.x - a.x) * (z - a.z) / (b.z - a.z + Mathf.Epsilon) + a.x);

            if (intersects)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>
    /// Calcola un piano inclinato per il blocco basato sulle altezze del terreno nei 4 corner.
    /// Il piano è in metri (quote mondo), così vale uguale su tutti i tile del terreno.
    /// </summary>
    private static bool TryCalculateBlockTerrainPlane(
        CityBlock block, ICityTerrainSampler sampler,
        out TerrainPlane plane)
    {
        plane = new TerrainPlane();

        if (block == null || block.vertices == null || block.vertices.Count < 3 || sampler == null)
        {
            return false;
        }

        Vector3 minPoint = block.vertices[0];
        Vector3 maxPoint = block.vertices[0];
        Vector3 blockCenter = Vector3.zero;

        for (int i = 0; i < block.vertices.Count; i++)
        {
            Vector3 v = block.vertices[i];
            minPoint = Vector3.Min(minPoint, v);
            maxPoint = Vector3.Max(maxPoint, v);
            blockCenter += v;
        }
        blockCenter /= block.vertices.Count;

        float rangeX = maxPoint.x - minPoint.x;
        float rangeZ = maxPoint.z - minPoint.z;
        if (rangeX < 0.01f || rangeZ < 0.01f)
        {
            return false;
        }

        if (!sampler.TryGetHeight(minPoint.x, minPoint.z, out float height00) ||
            !sampler.TryGetHeight(maxPoint.x, minPoint.z, out float height10) ||
            !sampler.TryGetHeight(minPoint.x, maxPoint.z, out float height01) ||
            !sampler.TryGetHeight(blockCenter.x, blockCenter.z, out float centerHeightWorld))
        {
            return false;
        }

        plane.baseHeight = centerHeightWorld;
        plane.slopeX = (height10 - height00) / rangeX;
        plane.slopeZ = (height01 - height00) / rangeZ;
        plane.blockCenter = blockCenter;

        return true;
    }

    /// <summary>
    /// Applica soft-flatten usando un piano inclinato come target.
    /// </summary>
    private static int ApplySoftFlattenPolygonWithPlane(
        float[,] heights,
        int resolution,
        Vector3 terrainPosition,
        Vector3 terrainSize,
        List<Vector3> polygon,
        int minX,
        int maxX,
        int minZ,
        int maxZ,
        TerrainPlane plane,
        float falloffWorld,
        float blendStrength)
    {
        int touchedSamples = 0;
        const float epsilon = 0.0001f;
        float safeFalloff = Mathf.Max(0.0001f, falloffWorld);

        for (int z = minZ; z <= maxZ; z++)
        {
            float zT = (float)z / (resolution - 1);
            float worldZ = terrainPosition.z + zT * terrainSize.z;

            for (int x = minX; x <= maxX; x++)
            {
                float xT = (float)x / (resolution - 1);
                float worldX = terrainPosition.x + xT * terrainSize.x;

                bool insidePolygon = PointInPolygonXZ(worldX, worldZ, polygon);
                float distanceToEdge = DistancePointToPolygonEdgesXZ(worldX, worldZ, polygon);
                float blend = 0f;

                if (insidePolygon)
                {
                    blend = 1f;
                }
                else if (distanceToEdge <= safeFalloff)
                {
                    blend = 1f - Mathf.Clamp01(distanceToEdge / safeFalloff);
                }

                if (blend <= 0f)
                {
                    continue;
                }

                float targetHeightNormalized = plane.GetHeightAtXZ(worldX, worldZ, terrainPosition, terrainSize);

                float previous = heights[z, x];
                float effectiveBlend;
                if (insidePolygon)
                {
                    effectiveBlend = Mathf.Clamp01(blendStrength * 0.8f);
                }
                else
                {
                    effectiveBlend = Mathf.Clamp01(blend * blendStrength);
                }

                float blendedTarget = Mathf.Lerp(previous, targetHeightNormalized, effectiveBlend);
                if (Mathf.Abs(previous - blendedTarget) <= epsilon)
                {
                    continue;
                }

                heights[z, x] = blendedTarget;
                touchedSamples++;
            }
        }

        return touchedSamples;
    }

    /// <summary>
    /// Algoritmo consolidato: appiattisce i blocchi seguendone la pendenza naturale,
    /// poi applica sfumatura ultra-dolce ai lotti.
    /// </summary>
    public static BlockFlattenReport FlattenTerrainUnderBlocksConsolidated(CityManager manager)
    {
        BlockFlattenReport report = new BlockFlattenReport();
        CityData cityData = manager != null ? manager.GetCityData() : null;
        if (cityData == null)
        {
            return report;
        }

        Terrain[] terrains = GetCityTerrains();
        if (terrains.Length == 0)
        {
            report.noTerrainFound = true;
            return report;
        }

        if (cityData.blocks == null || cityData.blocks.Count == 0)
        {
            return report;
        }

        float blockFalloff = Mathf.Max(0.1f, cityData.roadTerrainFalloff);
        float blockBlendStrength = Mathf.Clamp01(cityData.roadTerrainBlendStrength);
        float lotBlendStrength = Mathf.Clamp01(cityData.lotTerrainBlendStrength) * 0.3f;
        float lotFalloff = Mathf.Max(0.1f, cityData.lotTerrainFalloff) * 0.5f;

        // I piani si calcolano tutti prima di modificare un qualsiasi tile: un isolato a cavallo di
        // due tile deve usare lo stesso piano su entrambi, o il terreno si spacca sul confine.
        var sampler = new UnityTerrainSampler(terrains);
        int count = cityData.blocks.Count;
        var planes = new TerrainPlane?[count];
        var planeById = new Dictionary<int, TerrainPlane>();
        for (int i = 0; i < count; i++)
        {
            CityBlock block = cityData.blocks[i];
            report.processedBlocks++;
            if (block == null || block.vertices == null || block.vertices.Count < 3 ||
                !TryCalculateBlockTerrainPlane(block, sampler, out TerrainPlane plane))
            {
                report.invalidBlocks++;
                continue;
            }
            planes[i] = plane;
            planeById[block.id] = plane;
        }

        var onTerrain = new bool[count];
        var modified = new bool[count];
        foreach (Terrain terrain in terrains)
        {
            HeightmapEdit edit = HeightmapEdit.Begin(terrain, "Flatten Terrain Under Blocks (Consolidated)");
            if (edit == null)
            {
                continue;
            }

            // Fase 1: Applica plane-based flatten ai blocchi
            for (int i = 0; i < count; i++)
            {
                if (!planes[i].HasValue) continue;
                List<Vector3> polygon = cityData.blocks[i].vertices;
                if (!TryGetHeightmapBounds(polygon, edit.position, edit.size, edit.resolution, blockFalloff, out int minX, out int maxX, out int minZ, out int maxZ))
                {
                    continue;
                }

                onTerrain[i] = true;
                int touchedByBlock = ApplySoftFlattenPolygonWithPlane(
                    edit.heights,
                    edit.resolution,
                    edit.position,
                    edit.size,
                    polygon,
                    minX,
                    maxX,
                    minZ,
                    maxZ,
                    planes[i].Value,
                    blockFalloff,
                    blockBlendStrength
                );

                if (touchedByBlock > 0)
                {
                    modified[i] = true;
                    edit.touched += touchedByBlock;
                }
            }

            // Fase 2: Ultra-dolce flatten ai lotti (seguono il piano dei loro blocchi)
            if (cityData.lots != null)
            {
                foreach (CityLot lot in cityData.lots)
                {
                    if (lot == null || lot.vertices == null || lot.vertices.Count < 3 ||
                        !planeById.TryGetValue(lot.blockID, out TerrainPlane planeLot))
                    {
                        continue;
                    }

                    List<Vector3> lotPolygon = lot.vertices;
                    if (!TryGetHeightmapBounds(lotPolygon, edit.position, edit.size, edit.resolution, lotFalloff, out int lotMinX, out int lotMaxX, out int lotMinZ, out int lotMaxZ))
                    {
                        continue;
                    }

                    edit.touched += ApplySoftFlattenPolygonWithPlane(
                        edit.heights,
                        edit.resolution,
                        edit.position,
                        edit.size,
                        lotPolygon,
                        lotMinX,
                        lotMaxX,
                        lotMinZ,
                        lotMaxZ,
                        planeLot,
                        lotFalloff,
                        lotBlendStrength
                    );
                }
            }

            report.touchedHeightSamples += edit.touched;
            edit.Commit();
        }

        for (int i = 0; i < count; i++)
        {
            if (planes[i].HasValue && !onTerrain[i]) report.blocksOutsideTerrain++;
            if (modified[i]) report.modifiedBlocks++;
        }

        return report;
    }
}

}
