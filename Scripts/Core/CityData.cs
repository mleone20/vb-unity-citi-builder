using UnityEngine;
using System.Collections.Generic;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Core
{
/// <summary>
/// ScriptableObject che memorizza tutti i dati della città (nodi, strade, blocchi, lotti).
/// Questo asset è versionabile e persistente per il progetto.
/// </summary>
[CreateAssetMenu(fileName = "CityData", menuName = "City Builder/Avanzate/New City Data", order = 1)]
public class CityData : ScriptableObject
{
    [Header("Palette")]
    [SerializeField] private CityPalette palette;

    [Header("Rete Stradale")]
    [SerializeField] public List<CityNode> nodes = new List<CityNode>();
    [SerializeField] public List<CitySegment> segments = new List<CitySegment>();
    [SerializeField, HideInInspector] private RoadProfile defaultRoadProfile;
    
    [Header("Blocchi e Zoning")]
    [SerializeField] public List<CityBlock> blocks = new List<CityBlock>();
    
    [Header("Lotti e Edifici")]
    [SerializeField] public List<CityLot> lots = new List<CityLot>();
    
    [Header("Seed")]
    [Tooltip("Seed globale del layout dei lotti. Ogni blocco ne deriva il proprio dalla sua posizione.")]
    [SerializeField] public int lotLayoutSeed = 0;

    [Header("Parametri Globali")]
    [Range(1f, 10f)] [SerializeField] public float globalRoadWidth = 3.0f;
    
    [Header("Parametri Lotti Variabili")]
    [Range(0.4f, 1.0f)] [SerializeField] public float minLotSizeFactor = 0.6f;    // Scala minima del lotto (60% della media)
    [Range(1.0f, 2.0f)] [SerializeField] public float maxLotSizeFactor = 1.4f;    // Scala massima del lotto (140% della media)
    [Range(0.0f, 20.0f)] [SerializeField] public float gapMinimum = 0.05f;        // Gap minimo tra lotti (in unità)
    [Range(0.0f, 20.0f)] [SerializeField] public float gapMaximum = 0.15f;        // Gap massimo tra lotti (in unità)
    [Range(0.0f, 1.0f)] [SerializeField] public float densityInfluence = 0.5f;    // Quanto la densità influenza la dimensione (0=nessun effetto, 1=massimo)

    [Header("Integrazione Terrain")]
    [SerializeField] public bool alignNodesToTerrain = false;
    [Range(-2.0f, 2.0f)] [SerializeField] public float nodeTerrainYOffset = 0.0f;

    [Header("Scolpitura Terrain")]
    [Range(0.1f, 10.0f)] [SerializeField] public float lotTerrainFalloff = 2.0f;
    [Range(0.05f, 1.0f)] [SerializeField] public float lotTerrainBlendStrength = 1.0f;
    [Range(0.1f, 12.0f)] [SerializeField] public float roadTerrainFalloff = 3.0f;
    [Range(0.5f, 3.0f)] [SerializeField] public float roadTerrainWidthMultiplier = 1.2f;
    [Range(0.05f, 1.0f)] [SerializeField] public float roadTerrainBlendStrength = 1.0f;
    // Counter per generare ID unici
    private int nextNodeID = 0;
    private int nextSegmentID = 0;
    private int nextBlockID = 0;
    private int nextLotID = 0;
    [System.NonSerialized] private bool idCountersInitialized;

    // Indici id -> posizione nella lista. Vengono validati a ogni accesso,
    // quindi restano corretti anche dopo Undo o modifiche dirette alle liste.
    [System.NonSerialized] private Dictionary<int, int> nodeIndexById;
    [System.NonSerialized] private Dictionary<int, int> segmentIndexById;
    [System.NonSerialized] private Dictionary<int, int> blockIndexById;
    [System.NonSerialized] private Dictionary<int, int> lotIndexById;

    [Header("Terreno nella generazione")]
    [Tooltip("Strade e lotti tengono conto di pendenze e acqua dei Terrain in scena (nessun effetto senza Terrain).")]
    public bool terrainAwareGeneration = true;

    [Tooltip("Pendenza massima di strade locali e vicoli: oltre non vengono costruite.")]
    [Range(1f, 45f)] public float maxLocalRoadGradeDegrees = 10f;

    [Tooltip("Pendenza oltre cui strade principali e autostrade vengono segnalate (restano per la connettività).")]
    [Range(1f, 45f)] public float maxMainRoadGradeDegrees = 7f;

    [Tooltip("Pendenza massima del terreno sotto un edificio.")]
    [Range(1f, 60f)] public float maxBuildableSlopeDegrees = 20f;

    [Tooltip("Cosa fare dei lotti più ripidi di maxBuildableSlopeDegrees.")]
    public BSCCityBuilder.Generation.CitySteepLotMode steepLotMode = BSCCityBuilder.Generation.CitySteepLotMode.Discard;

    [Tooltip("Considera sott'acqua i punti del terreno sotto waterLevel: niente strade locali né lotti.")]
    public bool useWaterLevel = false;
    public float waterLevel = 0f;

    [Header("Altezze edifici")]
    [Tooltip("Calcola un'altezza obiettivo per lotto (centri, strada di affaccio, area) invece di usare solo quella della zona.")]
    public bool variableBuildingHeights = true;

    [Tooltip("Centri di densità. Compilati dal plugin di zoning (centro città e centri di quartiere).")]
    public List<CityDensityCenter> densityCenters = new List<CityDensityCenter>();

    [Tooltip("Moltiplicatore dell'altezza al centro di densità.")]
    [Range(0.5f, 6f)] public float centerHeightMultiplier = 2.5f;

    [Tooltip("Moltiplicatore dell'altezza fuori dal raggio dei centri.")]
    [Range(0.2f, 2f)] public float edgeHeightMultiplier = 0.7f;

    [Tooltip("Quanto conta la larghezza della strada di affaccio (strade larghe → edifici più alti).")]
    [Range(0f, 1f)] public float roadWidthHeightInfluence = 0.35f;

    [Tooltip("Quanto conta l'area del lotto (lotti grandi → edifici più alti).")]
    [Range(0f, 1f)] public float lotAreaHeightInfluence = 0.25f;

    [Tooltip("Variazione casuale deterministica dell'altezza (frazione).")]
    [Range(0f, 0.5f)] public float heightNoise = 0.15f;

    [Tooltip("Quanto l'altezza obiettivo orienta la scelta dei prefab (0 = solo i pesi della zona).")]
    [Range(0f, 1f)] public float heightSelectionInfluence = 0.6f;

    /// <summary>
    /// Clona questo CityData (per salvataggi backup)
    /// </summary>
    public CityData Clone()
    {
        CityData clone = ScriptableObject.CreateInstance<CityData>();
        
        clone.palette = this.palette;
        clone.lotLayoutSeed = this.lotLayoutSeed;
        clone.globalRoadWidth = this.globalRoadWidth;
        clone.defaultRoadProfile = this.defaultRoadProfile;
        
        clone.minLotSizeFactor = this.minLotSizeFactor;
        clone.maxLotSizeFactor = this.maxLotSizeFactor;
        clone.gapMinimum = this.gapMinimum;
        clone.gapMaximum = this.gapMaximum;
        clone.densityInfluence = this.densityInfluence;
        clone.alignNodesToTerrain = this.alignNodesToTerrain;
        clone.nodeTerrainYOffset = this.nodeTerrainYOffset;
        clone.lotTerrainFalloff = this.lotTerrainFalloff;
        clone.lotTerrainBlendStrength = this.lotTerrainBlendStrength;
        clone.roadTerrainFalloff = this.roadTerrainFalloff;
        clone.roadTerrainWidthMultiplier = this.roadTerrainWidthMultiplier;
        clone.roadTerrainBlendStrength = this.roadTerrainBlendStrength;
        clone.terrainAwareGeneration = this.terrainAwareGeneration;
        clone.maxLocalRoadGradeDegrees = this.maxLocalRoadGradeDegrees;
        clone.maxMainRoadGradeDegrees = this.maxMainRoadGradeDegrees;
        clone.maxBuildableSlopeDegrees = this.maxBuildableSlopeDegrees;
        clone.steepLotMode = this.steepLotMode;
        clone.useWaterLevel = this.useWaterLevel;
        clone.waterLevel = this.waterLevel;
        clone.variableBuildingHeights = this.variableBuildingHeights;
        clone.densityCenters = new List<CityDensityCenter>(this.densityCenters ?? new List<CityDensityCenter>());
        clone.centerHeightMultiplier = this.centerHeightMultiplier;
        clone.edgeHeightMultiplier = this.edgeHeightMultiplier;
        clone.roadWidthHeightInfluence = this.roadWidthHeightInfluence;
        clone.lotAreaHeightInfluence = this.lotAreaHeightInfluence;
        clone.heightNoise = this.heightNoise;
        clone.heightSelectionInfluence = this.heightSelectionInfluence;
        
        // Deep clone collections
        foreach (var node in nodes)
        {
            CityRoundaboutSettings sourceRoundabout =
                node.roundabout ?? new CityRoundaboutSettings();
            clone.nodes.Add(new CityNode(node.id, node.position)
            {
                connectedSegmentIDs = new List<int>(node.connectedSegmentIDs),
                junctionType = node.junctionType,
                roundabout = new CityRoundaboutSettings
                {
                    islandRadius = sourceRoundabout.islandRadius,
                    carriagewayWidth = sourceRoundabout.carriagewayWidth,
                    resolution = sourceRoundabout.resolution,
                    islandMaterial = sourceRoundabout.islandMaterial,
                    generateIsland = sourceRoundabout.generateIsland
                }
            });
        }
        
        foreach (var seg in segments)
        {
            CitySegment clonedSegment = new CitySegment(seg.id, seg.nodeA_ID, seg.nodeB_ID, seg.width)
            {
                roadProfile = seg.roadProfile,
                geometryType = seg.geometryType,
                controlPointA = seg.controlPointA,
                controlPointB = seg.controlPointB
            };
            clone.segments.Add(clonedSegment);
        }
        
        foreach (var block in blocks)
        {
            CityBlock clonedBlock = new CityBlock(block.id)
            {
                zoning = block.zoning,
                vertices = new List<Vector3>(block.vertices),
                lotIDs = new List<int>(block.lotIDs),
                lotGapOverride = block.lotGapOverride,
                layoutProfileOverride = block.layoutProfileOverride,
                seedOffset = block.seedOffset,
                openSpaceVariant = block.openSpaceVariant,
                layoutLocked = block.layoutLocked,
                buildableVertices = block.buildableVertices != null
                    ? new List<Vector3>(block.buildableVertices)
                    : new List<Vector3>(),
                generatedLayoutAreas = CloneLayoutAreas(block.generatedLayoutAreas)
            };
            clone.blocks.Add(clonedBlock);
        }
        
        foreach (var lot in lots)
        {
            CityLot clonedLot = new CityLot(lot.id, lot.blockID)
            {
                vertices = new List<Vector3>(lot.vertices),
                buildingCenter = lot.buildingCenter,
                buildingHeight = lot.buildingHeight,
                sizeFactor = lot.sizeFactor,
                targetHeight = lot.targetHeight,
                groundSlopeDegrees = lot.groundSlopeDegrees,
                parcelVertices = lot.parcelVertices != null
                    ? new List<Vector3>(lot.parcelVertices)
                    : new List<Vector3>(),
                lotGap = lot.lotGap,
                assignedPrefab = lot.assignedPrefab,
                assignedPrefabIndex = lot.assignedPrefabIndex,
                assignedSpawnRotation = lot.assignedSpawnRotation,
                hasAssignedSpawnRotation = lot.hasAssignedSpawnRotation,
                modularKit = lot.modularKit,
                modularFrontModules = lot.modularFrontModules,
                modularDepthModules = lot.modularDepthModules
            };
            clone.lots.Add(clonedLot);
        }
        
        clone.nextNodeID = this.nextNodeID;
        clone.nextSegmentID = this.nextSegmentID;
        clone.nextBlockID = this.nextBlockID;
        clone.nextLotID = this.nextLotID;
        clone.idCountersInitialized = true;
        
        return clone;
    }

    private static List<CityBlockLayoutArea> CloneLayoutAreas(List<CityBlockLayoutArea> source)
    {
        List<CityBlockLayoutArea> result = new List<CityBlockLayoutArea>();
        if (source == null) return result;
        for (int i = 0; i < source.Count; i++)
        {
            CityBlockLayoutArea item = source[i];
            if (item == null) continue;
            result.Add(new CityBlockLayoutArea
            {
                typeId = item.typeId,
                label = item.label,
                vertices = item.vertices != null
                    ? new List<Vector3>(item.vertices)
                    : new List<Vector3>()
            });
        }
        return result;
    }

    /// <summary>
    /// Sostituisce nodi e segmenti con una copia profonda di quelli di
    /// <paramref name="source"/> (es. un'anteprima). Blocchi e lotti restano:
    /// vanno riallineati con un nuovo rilevamento dei blocchi.
    /// </summary>
    public void CopyRoadNetworkFrom(CityData source)
    {
        if (source == null || source == this) return;
        CityData copy = source.Clone();
        try
        {
            nodes.Clear();
            nodes.AddRange(copy.nodes);
            segments.Clear();
            segments.AddRange(copy.segments);
            // I contatori vengono ricalcolati dagli ID presenti al prossimo uso.
            idCountersInitialized = false;
            nodeIndexById = null;
            segmentIndexById = null;
        }
        finally
        {
            if (Application.isPlaying) Destroy(copy); else DestroyImmediate(copy);
        }
    }

    /// <summary>
    /// Cancella tutti i dati della città
    /// </summary>
    public void Clear()
    {
        nodes.Clear();
        segments.Clear();
        blocks.Clear();
        lots.Clear();
        nextNodeID = 0;
        nextSegmentID = 0;
        nextBlockID = 0;
        nextLotID = 0;
        idCountersInitialized = true;
    }

    // ========== GETTERS ==========
    
    public CityNode GetNode(int nodeID)
    {
        return IndexedLookup(nodes, ref nodeIndexById, nodeID, n => n.id);
    }

    public CitySegment GetSegment(int segmentID)
    {
        return IndexedLookup(segments, ref segmentIndexById, segmentID, s => s.id);
    }

    public CityBlock GetBlock(int blockID)
    {
        return IndexedLookup(blocks, ref blockIndexById, blockID, b => b.id);
    }

    public CityLot GetLot(int lotID)
    {
        return IndexedLookup(lots, ref lotIndexById, lotID, l => l.id);
    }

    /// <summary>
    /// Lookup O(1) ammortizzato. L'indice memorizza solo posizioni: un risultato
    /// viene restituito solo se l'elemento in quella posizione ha ancora l'id
    /// richiesto, altrimenti l'indice viene ricostruito. Non può quindi mai
    /// restituire un elemento rimosso dalla lista.
    /// </summary>
    private static T IndexedLookup<T>(List<T> list, ref Dictionary<int, int> index, int id, System.Func<T, int> getId)
        where T : class
    {
        if (list == null) return null;

        int position;
        if (index != null && index.TryGetValue(id, out position) &&
            position < list.Count && list[position] != null && getId(list[position]) == id)
        {
            return list[position];
        }

        if (index == null) index = new Dictionary<int, int>(list.Count);
        else index.Clear();
        T found = null;
        for (int i = 0; i < list.Count; i++)
        {
            T item = list[i];
            if (item == null) continue;
            int itemId = getId(item);
            if (!index.ContainsKey(itemId)) index[itemId] = i;
            if (found == null && itemId == id) found = item;
        }
        return found;
    }

    public CityPalette GetPalette()
    {
        return palette;
    }

    public void SetPalette(CityPalette value)
    {
        palette = value;
        if (palette != null && palette.DefaultRoadProfile == null && defaultRoadProfile != null)
        {
            palette.SetDefaultRoadProfile(defaultRoadProfile);
        }
    }

    public RoadProfile GetDefaultRoadProfile()
    {
        return palette != null && palette.DefaultRoadProfile != null
            ? palette.DefaultRoadProfile
            : defaultRoadProfile;
    }

    public float GetZoneHeight(ZoneType zone)
    {
        if (zone != null)
        {
            return Mathf.Max(0.1f, zone.buildingHeight);
        }

        return 5.0f;
    }

    public Color GetZoneColor(ZoneType zone)
    {
        return zone != null ? zone.zoneColor : Color.white;
    }

    // ========== ID GENERATION ==========
    
    public int GetNextNodeID()
    {
        EnsureIDCounters();
        return nextNodeID++;
    }

    public int GetNextSegmentID()
    {
        EnsureIDCounters();
        return nextSegmentID++;
    }

    public int GetNextBlockID()
    {
        EnsureIDCounters();
        return nextBlockID++;
    }

    public int GetNextLotID()
    {
        EnsureIDCounters();
        return nextLotID++;
    }

    private void EnsureIDCounters()
    {
        if (idCountersInitialized)
        {
            return;
        }

        nextNodeID = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] != null) nextNodeID = Mathf.Max(nextNodeID, nodes[i].id + 1);
        }
        nextSegmentID = 0;
        for (int i = 0; i < segments.Count; i++)
        {
            if (segments[i] != null) nextSegmentID = Mathf.Max(nextSegmentID, segments[i].id + 1);
        }
        nextBlockID = 0;
        for (int i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] != null) nextBlockID = Mathf.Max(nextBlockID, blocks[i].id + 1);
        }
        nextLotID = 0;
        for (int i = 0; i < lots.Count; i++)
        {
            if (lots[i] != null) nextLotID = Mathf.Max(nextLotID, lots[i].id + 1);
        }
        idCountersInitialized = true;
    }

    // ========== QUERY HELPER ==========
    
    public CityNode FindNearestNode(Vector3 position, float threshold = 1.0f)
    {
        CityNode nearest = null;
        float minDistance = threshold;
        Vector2 targetXZ = new Vector2(position.x, position.z);

        foreach (var node in nodes)
        {
            Vector2 nodeXZ = new Vector2(node.position.x, node.position.z);
            float dist = Vector2.Distance(nodeXZ, targetXZ);
            if (dist < minDistance)
            {
                minDistance = dist;
                nearest = node;
            }
        }

        return nearest;
    }

    /// <summary>
    /// Cerca il segmento stradale che collega i due nodi più vicini a posA e posB.
    /// Utile per recuperare la larghezza della strada su un edge di un blocco.
    /// </summary>
    public CitySegment FindSegmentBetweenPositions(Vector3 posA, Vector3 posB, float nodeThreshold = 2f)
    {
        CityNode nA = FindNearestNode(posA, nodeThreshold);
        CityNode nB = FindNearestNode(posB, nodeThreshold);
        if (nA == null || nB == null) return null;
        return segments.Find(s => s != null &&
            ((s.nodeA_ID == nA.id && s.nodeB_ID == nB.id) ||
             (s.nodeA_ID == nB.id && s.nodeB_ID == nA.id)));
    }

    public CitySegment FindNearestSegment(Vector3 position, float threshold = 1.5f, int curveSamples = CityRoadGeometry.DefaultCurveSamples)
    {
        CitySegment nearest = null;
        float minDistance = threshold;

        foreach (var segment in segments)
        {
            if (segment == null)
            {
                continue;
            }

            float distance = CityRoadGeometry.DistancePointToSegmentPathXZ(this, segment, position, curveSamples);
            if (distance < minDistance)
            {
                minDistance = distance;
                nearest = segment;
            }
        }

        return nearest;
    }

    public CityBlock FindBlockAtPosition(Vector3 position)
    {
        // Semplice check: punto interno al poligono 2D (proiezione XZ)
        foreach (var block in blocks)
        {
            if (IsPointInPolygon(position, block.vertices))
            {
                return block;
            }
        }
        return null;
    }

    public CityLot FindLotAtPosition(Vector3 position)
    {
        foreach (var lot in lots)
        {
            if (lot == null || lot.vertices == null || lot.vertices.Count < 3)
            {
                continue;
            }

            if (IsPointInPolygon(position, lot.vertices))
            {
                return lot;
            }
        }

        return null;
    }

    private bool IsPointInPolygon(Vector3 point, List<Vector3> polygon)
    {
        if (polygon.Count < 3) return false;

        int count = 0;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector3 v1 = polygon[i];
            Vector3 v2 = polygon[(i + 1) % polygon.Count];

            if ((v1.z <= point.z && point.z < v2.z) || (v2.z <= point.z && point.z < v1.z))
            {
                float xIntersect = v1.x + (point.z - v1.z) / (v2.z - v1.z) * (v2.x - v1.x);
                if (point.x < xIntersect)
                {
                    count++;
                }
            }
        }

        return count % 2 == 1;
    }
}

}
