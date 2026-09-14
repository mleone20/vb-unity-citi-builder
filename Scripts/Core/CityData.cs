using UnityEngine;
using System.Collections.Generic;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Core
{
/// <summary>
/// ScriptableObject che memorizza tutti i dati della città (nodi, strade, blocchi, lotti).
/// Questo asset è versionabile e persistente per il progetto.
/// </summary>
[CreateAssetMenu(fileName = "CityData", menuName = "City Builder/New City Data", order = 1)]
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

    /// <summary>
    /// Clona questo CityData (per salvataggi backup)
    /// </summary>
    public CityData Clone()
    {
        CityData clone = ScriptableObject.CreateInstance<CityData>();
        
        clone.palette = this.palette;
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
                assignedPrefabIndex = lot.assignedPrefabIndex,
                assignedSpawnRotation = lot.assignedSpawnRotation,
                hasAssignedSpawnRotation = lot.hasAssignedSpawnRotation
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
        return nodes.Find(n => n.id == nodeID);
    }

    public CitySegment GetSegment(int segmentID)
    {
        return segments.Find(s => s.id == segmentID);
    }

    public CityBlock GetBlock(int blockID)
    {
        return blocks.Find(b => b.id == blockID);
    }

    public CityLot GetLot(int lotID)
    {
        return lots.Find(l => l.id == lotID);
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
