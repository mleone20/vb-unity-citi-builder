using UnityEngine;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Config;
using BSCCityBuilder.Streaming;

namespace BSCCityBuilder.Management
{
/// <summary>
/// MonoBehaviour che gestisce la città nella scena.
/// Detiene il riferimento a CityData e coordina le operazioni di costruzione.
/// Fornisce visualizzazione tramite Gizmos nei metodi OnDrawGizmos/OnDrawGizmosSelected.
/// </summary>
public class CityManager : MonoBehaviour
{
    [Header("Dati Persistenti")]
    [SerializeField] private CityData cityData;
    [SerializeField] private CityConfig cityConfig;
    [SerializeField] private string roadMeshEngineId = "bsc.default-road-mesh";
    [SerializeField] private GeNaRoadMeshSettings geNaRoadMeshSettings = new GeNaRoadMeshSettings();
    [Tooltip("Usa motore e impostazioni GeNa di questa città invece di quelli dello stile.")]
    [SerializeField] private bool overrideStyleRoadMeshes;
    [Tooltip("Regole dell'arredo urbano (lampioni, semafori, alberi...) piazzato lungo i marciapiedi.")]
    [SerializeField] private StreetFurnitureSet streetFurnitureSet;
    [SerializeField] private OpenSpaceSet openSpaceSet;
    [SerializeField] private TrafficSet trafficSet;
    [Tooltip("Celle di streaming della città (le scrive la cottura dello streaming).")]
    [SerializeField] private CityStreamingIndex streamingIndex;

    [Header("Stato Editor")]
    [SerializeField] private BuildMode currentMode = BuildMode.Idle;
    [SerializeField] private int selectedNodeID = -1;
    [SerializeField] private int selectedSegmentID = -1;
    [SerializeField] private int selectedBlockID = -1;
    [SerializeField] private int selectedLotID = -1;

    [Header("Visualizzazione Scene View")]
    [SerializeField] private bool showRoadVisualization = true;
    [SerializeField] private bool showBlockVisualization = true;
    [SerializeField] private bool showLotVisualization = true;

    [Header("Diagnostica")]
    [Tooltip("Scrive in Console un messaggio per ogni singola modifica (nodi, segmenti, blocchi, lotti).")]
    [SerializeField] private bool verboseLogging = false;

    [System.NonSerialized] private int bulkEditDepth;
    [System.NonSerialized] private Dictionary<ulong, CitySegment> bulkSegmentsByPair;
    [System.NonSerialized] private Dictionary<Vector3Int, List<CityNode>> bulkNodesByCell;
    [System.NonSerialized] private float bulkNodeCellSize;

    public enum BuildMode
    {
        Idle,           // Nessuna modalità attiva
        AddNodes,       // Cliccare per aggiungere nodi
        ConnectNodes,   // Cliccare due nodi per collegarli
        AssignZoning,   // Cliccare blocchi per assegnare zona
        CreateBlock     // Cliccare nodi per creare un blocco manualmente
    }

    // ========== LIFECYCLE ==========

    private void OnEnable()
    {
        if (cityData == null)
        {
            Debug.LogWarning("[CityManager] CityData non assegnato! Crea un asset CityData e assegnalo nell'Inspector.");
        }
    }

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        if (cityData == null) return;
        if (showRoadVisualization)
            CityRenderer.DrawRoads(cityData, selectedNodeID, selectedSegmentID);
        if (showBlockVisualization)
            CityRenderer.DrawBlocks(cityData, selectedBlockID);
        if (showLotVisualization)
            CityRenderer.DrawBuildings(cityData, selectedLotID);
    }
#endif

#if UNITY_EDITOR
    private void RecordCityDataUndo(string actionName)
    {
        if (cityData != null && bulkEditDepth == 0)
        {
            UnityEditor.Undo.RecordObject(cityData, actionName);
        }
    }
#endif

    private void MarkCityDataDirty()
    {
#if UNITY_EDITOR
        if (cityData != null && bulkEditDepth == 0) UnityEditor.EditorUtility.SetDirty(cityData);
#endif
    }

    private void LogVerbose(string message)
    {
        if (verboseLogging) Debug.Log(message);
    }

    public bool VerboseLogging
    {
        get => verboseLogging;
        set => verboseLogging = value;
    }

    // ========== PUBLIC API - Nodi ==========

    public CityNode AddNode(Vector3 position)
    {
        if (cityData == null)
        {
            Debug.LogError("[CityManager] CityData è null, non posso aggiungere nodo!");
            return null;
        }

#if UNITY_EDITOR
        RecordCityDataUndo("Add City Node");
#endif

        int nodeID = cityData.GetNextNodeID();
        CityNode newNode = new CityNode(nodeID, position);
        cityData.nodes.Add(newNode);
#if UNITY_EDITOR
        if (bulkEditDepth == 0) UnityEditor.EditorUtility.SetDirty(cityData);
#endif
        AddNodeToBulkSpatialIndex(newNode);

        return newNode;
    }

    public void RemoveNode(int nodeID)
    {
        if (cityData == null) return;

        CityNode node = cityData.GetNode(nodeID);
        if (node == null) return;

#if UNITY_EDITOR
        RecordCityDataUndo("Remove City Node");
#endif

        // Rimuovi tutti i segmenti collegati e pulisci i riferimenti sugli altri nodi.
        for (int i = cityData.segments.Count - 1; i >= 0; i--)
        {
            var seg = cityData.segments[i];
            if (seg.nodeA_ID == nodeID || seg.nodeB_ID == nodeID)
            {
                if (selectedSegmentID == seg.id)
                {
                    selectedSegmentID = -1;
                }
                CityNode otherA = cityData.GetNode(seg.nodeA_ID);
                CityNode otherB = cityData.GetNode(seg.nodeB_ID);

                if (otherA != null)
                {
                    otherA.connectedSegmentIDs.Remove(seg.id);
                }

                if (otherB != null)
                {
                    otherB.connectedSegmentIDs.Remove(seg.id);
                }

                if (bulkSegmentsByPair != null)
                    bulkSegmentsByPair.Remove(GetSegmentPairKey(seg.nodeA_ID, seg.nodeB_ID));
                cityData.segments.RemoveAt(i);
            }
        }

        cityData.nodes.Remove(node);
        if (bulkEditDepth > 0) InvalidateBulkNodeSpatialIndex();
        if (selectedNodeID == nodeID)
        {
            selectedNodeID = -1;
        }
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(cityData);
#endif
        LogVerbose($"[CityManager] Nodo rimosso: ID={nodeID}");
    }

    public CityNode GetNode(int nodeID)
    {
        return cityData?.GetNode(nodeID);
    }

    public CityNode FindNearestNode(Vector3 position, float threshold = 1.0f)
    {
        if (cityData == null) return null;
        return bulkEditDepth > 0
            ? FindNearestNodeBulk(position, threshold)
            : cityData.FindNearestNode(position, threshold);
    }

    public CitySegment FindNearestSegment(Vector3 position, float threshold = 1.5f)
    {
        return cityData?.FindNearestSegment(position, threshold);
    }

    // ========== PUBLIC API - Segmenti ==========

    public CitySegment AddSegment(int nodeA_ID, int nodeB_ID)
    {
        if (cityData == null)
        {
            Debug.LogError("[CityManager] CityData è null, non posso aggiungere segmento!");
            return null;
        }

        CityNode nodeA = cityData.GetNode(nodeA_ID);
        CityNode nodeB = cityData.GetNode(nodeB_ID);

        if (nodeA == null || nodeB == null)
        {
            Debug.LogError($"[CityManager] Uno dei nodi non esiste: A={nodeA_ID}, B={nodeB_ID}");
            return null;
        }

        // Evita segmenti duplicati. Durante la generazione bulk usa l'indice O(1).
        CitySegment existing;
        if (bulkSegmentsByPair != null)
        {
            bulkSegmentsByPair.TryGetValue(GetSegmentPairKey(nodeA_ID, nodeB_ID), out existing);
        }
        else
        {
            existing = cityData.segments.Find(s =>
                (s.nodeA_ID == nodeA_ID && s.nodeB_ID == nodeB_ID) ||
                (s.nodeA_ID == nodeB_ID && s.nodeB_ID == nodeA_ID));
        }

        if (existing != null)
        {
            if (bulkEditDepth == 0)
                LogVerbose($"[CityManager] Segmento tra {nodeA_ID} e {nodeB_ID} già esiste.");
            return existing;
        }

    #if UNITY_EDITOR
        RecordCityDataUndo("Add City Segment");
    #endif

        int segmentID = cityData.GetNextSegmentID();
        RoadProfile defaultProfile = cityData.GetDefaultRoadProfile();
        float width = defaultProfile != null
            ? Mathf.Max(0.5f, defaultProfile.roadWidth)
            : cityData.globalRoadWidth;
        CitySegment newSegment = new CitySegment(segmentID, nodeA_ID, nodeB_ID, width)
        {
            roadProfile = defaultProfile
        };
        CityRoadGeometry.ResetBezierHandles(cityData, newSegment);
        
        cityData.segments.Add(newSegment);
        if (bulkSegmentsByPair != null)
        {
            bulkSegmentsByPair[GetSegmentPairKey(nodeA_ID, nodeB_ID)] = newSegment;
        }
        nodeA.connectedSegmentIDs.Add(segmentID);
        nodeB.connectedSegmentIDs.Add(segmentID);
#if UNITY_EDITOR
        if (bulkEditDepth == 0) UnityEditor.EditorUtility.SetDirty(cityData);
#endif

        return newSegment;
    }

    public void RemoveSegment(int segmentID)
    {
        if (cityData == null) return;

        CitySegment segment = cityData.GetSegment(segmentID);
        if (segment == null) return;

#if UNITY_EDITOR
        RecordCityDataUndo("Remove City Segment");
#endif

        CityNode nodeA = cityData.GetNode(segment.nodeA_ID);
        CityNode nodeB = cityData.GetNode(segment.nodeB_ID);

        if (nodeA != null) nodeA.connectedSegmentIDs.Remove(segmentID);
        if (nodeB != null) nodeB.connectedSegmentIDs.Remove(segmentID);

        if (bulkSegmentsByPair != null)
            bulkSegmentsByPair.Remove(GetSegmentPairKey(segment.nodeA_ID, segment.nodeB_ID));

        if (selectedSegmentID == segmentID)
        {
            selectedSegmentID = -1;
        }

        cityData.segments.Remove(segment);
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(cityData);
#endif
        LogVerbose($"[CityManager] Segmento rimosso: ID={segmentID}");
    }

    /// <summary>
    /// Inserisce un nodo lungo un segmento e lo sostituisce con due segmenti.
    /// Per le curve Bezier usa de Casteljau, quindi la forma non cambia.
    /// </summary>
    public CityNode SplitSegment(int segmentID, float t = 0.5f, int existingNodeID = -1)
    {
        if (cityData == null)
        {
            return null;
        }

        CitySegment source = cityData.GetSegment(segmentID);
        CityNode nodeA = source != null ? cityData.GetNode(source.nodeA_ID) : null;
        CityNode nodeB = source != null ? cityData.GetNode(source.nodeB_ID) : null;
        if (source == null || nodeA == null || nodeB == null)
        {
            Debug.LogWarning($"[CityManager] Impossibile dividere il segmento {segmentID}: estremi non validi.");
            return null;
        }

        t = Mathf.Clamp(t, 0.05f, 0.95f);
#if UNITY_EDITOR
        RecordCityDataUndo("Insert Road Node");
#endif

        Vector3 splitPosition;
        Vector3 leftControlA = Vector3.zero;
        Vector3 leftControlB = Vector3.zero;
        Vector3 rightControlA = Vector3.zero;
        Vector3 rightControlB = Vector3.zero;
        if (source.IsCurved())
        {
            Vector3 p01 = Vector3.Lerp(nodeA.position, source.controlPointA, t);
            Vector3 p12 = Vector3.Lerp(source.controlPointA, source.controlPointB, t);
            Vector3 p23 = Vector3.Lerp(source.controlPointB, nodeB.position, t);
            Vector3 p012 = Vector3.Lerp(p01, p12, t);
            Vector3 p123 = Vector3.Lerp(p12, p23, t);
            splitPosition = Vector3.Lerp(p012, p123, t);
            leftControlA = p01;
            leftControlB = p012;
            rightControlA = p123;
            rightControlB = p23;
        }
        else
        {
            splitPosition = Vector3.Lerp(nodeA.position, nodeB.position, t);
        }

        CityNode newNode = existingNodeID >= 0 ? cityData.GetNode(existingNodeID) : null;
        bool reuseExistingNode = newNode != null &&
                                 newNode.id != nodeA.id && newNode.id != nodeB.id;
        if (!reuseExistingNode)
        {
            int newNodeID = cityData.GetNextNodeID();
            newNode = new CityNode(newNodeID, splitPosition);
        }
        int splitNodeID = newNode.id;
        int leftID = cityData.GetNextSegmentID();
        int rightID = cityData.GetNextSegmentID();
        var left = new CitySegment(leftID, nodeA.id, splitNodeID, source.width)
        {
            roadProfile = source.roadProfile,
            geometryType = source.geometryType
        };
        var right = new CitySegment(rightID, splitNodeID, nodeB.id, source.width)
        {
            roadProfile = source.roadProfile,
            geometryType = source.geometryType
        };

        if (source.IsCurved())
        {
            left.controlPointA = leftControlA;
            left.controlPointB = leftControlB;
            right.controlPointA = rightControlA;
            right.controlPointB = rightControlB;
        }
        else
        {
            left.ResetBezierHandles(nodeA.position, splitPosition);
            right.ResetBezierHandles(splitPosition, nodeB.position);
        }

        nodeA.connectedSegmentIDs.Remove(source.id);
        nodeB.connectedSegmentIDs.Remove(source.id);
        nodeA.connectedSegmentIDs.Add(left.id);
        nodeB.connectedSegmentIDs.Add(right.id);
        if (!newNode.connectedSegmentIDs.Contains(left.id)) newNode.connectedSegmentIDs.Add(left.id);
        if (!newNode.connectedSegmentIDs.Contains(right.id)) newNode.connectedSegmentIDs.Add(right.id);
        cityData.segments.Remove(source);
        if (!reuseExistingNode)
        {
            cityData.nodes.Add(newNode);
            AddNodeToBulkSpatialIndex(newNode);
        }
        cityData.segments.Add(left);
        cityData.segments.Add(right);
        if (bulkSegmentsByPair != null)
        {
            bulkSegmentsByPair.Remove(GetSegmentPairKey(source.nodeA_ID, source.nodeB_ID));
            bulkSegmentsByPair[GetSegmentPairKey(left.nodeA_ID, left.nodeB_ID)] = left;
            bulkSegmentsByPair[GetSegmentPairKey(right.nodeA_ID, right.nodeB_ID)] = right;
        }

        SetSelectedNodeID(newNode.id);
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(cityData);
#endif
        LogVerbose($"[CityManager] Nodo {newNode.id} inserito nel segmento {segmentID}.");
        return newNode;
    }

    public CitySegment GetSegment(int segmentID)
    {
        return cityData?.GetSegment(segmentID);
    }

    // ========== PUBLIC API - Blocchi ==========

    public CityBlock AddBlock(System.Collections.Generic.List<Vector3> vertices)
    {
        if (cityData == null)
        {
            Debug.LogError("[CityManager] CityData è null, non posso aggiungere blocco!");
            return null;
        }

        if (vertices == null || vertices.Count < 3)
        {
            Debug.LogError("[CityManager] Un blocco deve avere almeno 3 vertici!");
            return null;
        }

#if UNITY_EDITOR
        RecordCityDataUndo("Add City Block");
#endif
        int blockID = cityData.GetNextBlockID();
        CityBlock newBlock = new CityBlock(blockID);
        newBlock.vertices.AddRange(vertices);

        cityData.blocks.Add(newBlock);
        MarkCityDataDirty();
        LogVerbose($"[CityManager] Blocco aggiunto: ID={blockID}, Area={newBlock.GetArea():F2}");
        return newBlock;
    }

    /// <summary>
    /// Sostituisce tutti i blocchi con quelli appena rilevati. I blocchi che
    /// ricompaiono nella stessa posizione (stessa CityBlock.GetStableKey)
    /// conservano zoning, override, variante del seed e blocco; i blocchi
    /// bloccati conservano anche i loro lotti. Tutti gli altri lotti vengono
    /// rimossi, perché appartenevano a una geometria che non esiste più.
    /// </summary>
    public List<CityBlock> ReplaceBlocks(IList<List<Vector3>> polygons)
    {
        var created = new List<CityBlock>();
        if (cityData == null) return created;

#if UNITY_EDITOR
        RecordCityDataUndo("Replace City Blocks");
#endif
        var previousByKey = new Dictionary<Vector2Int, CityBlock>();
        for (int i = 0; i < cityData.blocks.Count; i++)
        {
            CityBlock previous = cityData.blocks[i];
            if (previous == null || previous.vertices == null || previous.vertices.Count < 3) continue;
            Vector2Int key = previous.GetStableKey();
            if (!previousByKey.ContainsKey(key)) previousByKey[key] = previous;
        }

        var lotsById = new Dictionary<int, CityLot>(cityData.lots.Count);
        for (int i = 0; i < cityData.lots.Count; i++)
        {
            CityLot lot = cityData.lots[i];
            if (lot != null && !lotsById.ContainsKey(lot.id)) lotsById[lot.id] = lot;
        }

        cityData.blocks.Clear();
        cityData.lots.Clear();

        if (polygons != null)
        {
            for (int i = 0; i < polygons.Count; i++)
            {
                List<Vector3> polygon = polygons[i];
                if (polygon == null || polygon.Count < 3) continue;

                var block = new CityBlock(cityData.GetNextBlockID());
                block.vertices.AddRange(polygon);
                CityBlock previous;
                if (previousByKey.TryGetValue(block.GetStableKey(), out previous))
                {
                    previousByKey.Remove(block.GetStableKey());
                    CopyBlockSettings(previous, block, lotsById);
                }
                cityData.blocks.Add(block);
                created.Add(block);
            }
        }

        MarkCityDataDirty();
        LogVerbose($"[CityManager] Blocchi sostituiti: {created.Count}");
        return created;
    }

    private void CopyBlockSettings(CityBlock source, CityBlock target, Dictionary<int, CityLot> lotsById)
    {
        target.zoning = source.zoning;
        target.layoutProfileOverride = source.layoutProfileOverride;
        target.lotGapOverride = source.lotGapOverride;
        target.seedOffset = source.seedOffset;
        target.openSpaceVariant = source.openSpaceVariant;
        target.layoutLocked = source.layoutLocked;
        if (!source.layoutLocked) return;

        if (source.generatedLayoutAreas != null)
            target.generatedLayoutAreas.AddRange(source.generatedLayoutAreas);
        if (source.buildableVertices != null)
            target.buildableVertices.AddRange(source.buildableVertices);
        for (int i = 0; i < source.lotIDs.Count; i++)
        {
            CityLot lot;
            if (!lotsById.TryGetValue(source.lotIDs[i], out lot)) continue;
            lot.blockID = target.id;
            cityData.lots.Add(lot);
            target.lotIDs.Add(lot.id);
        }
    }

    /// <summary>
    /// Passa alla variante successiva (o precedente) del layout del blocco.
    /// I lotti vanno rigenerati dopo la chiamata.
    /// </summary>
    public bool StepBlockSeedOffset(int blockID, int delta)
    {
        CityBlock block = cityData != null ? cityData.GetBlock(blockID) : null;
        if (block == null || delta == 0) return false;
#if UNITY_EDITOR
        RecordCityDataUndo("Change Block Layout Variant");
#endif
        block.seedOffset += delta;
        MarkCityDataDirty();
        return true;
    }

    public void SetBlockLocked(int blockID, bool locked)
    {
        CityBlock block = cityData != null ? cityData.GetBlock(blockID) : null;
        if (block == null || block.layoutLocked == locked) return;
#if UNITY_EDITOR
        RecordCityDataUndo(locked ? "Lock Block" : "Unlock Block");
#endif
        block.layoutLocked = locked;
        MarkCityDataDirty();
    }

    public void SetBlockZoning(int blockID, ZoneType zoning)
    {
        if (cityData == null) return;

        CityBlock block = cityData.GetBlock(blockID);
        if (block == null)
        {
            Debug.LogWarning($"[CityManager] Blocco {blockID} non trovato!");
            return;
        }

#if UNITY_EDITOR
        RecordCityDataUndo("Set Block Zoning");
#endif
        block.zoning = zoning;
        MarkCityDataDirty();
        string zoningName = zoning != null ? zoning.GetDisplayName() : "None";
        LogVerbose($"[CityManager] Zoning blocco {blockID} impostato a {zoningName}");
    }

    public CityBlock GetBlock(int blockID)
    {
        return cityData?.GetBlock(blockID);
    }

    public int GetBlockCount()
    {
        return cityData?.blocks.Count ?? 0;
    }

    // ========== PUBLIC API - Lotti ==========

    public CityLot AddLot(int blockID, System.Collections.Generic.List<Vector3> vertices, Vector3 buildingCenter, float height)
    {
        if (cityData == null) return null;

        CityBlock block = cityData.GetBlock(blockID);
        if (block == null) return null;

#if UNITY_EDITOR
        RecordCityDataUndo("Add City Lot");
#endif
        int lotID = cityData.GetNextLotID();
        CityLot newLot = new CityLot(lotID, blockID)
        {
            vertices = new System.Collections.Generic.List<Vector3>(vertices),
            buildingCenter = buildingCenter,
            buildingHeight = height
        };

        cityData.lots.Add(newLot);
        block.lotIDs.Add(lotID);
        MarkCityDataDirty();

        return newLot;
    }

    public CityLot GetLot(int lotID)
    {
        return cityData?.GetLot(lotID);
    }

    public int GetLotCount()
    {
        return cityData?.lots.Count ?? 0;
    }

    public int ClearAllLots()
    {
        if (cityData == null)
        {
            return 0;
        }

#if UNITY_EDITOR
        RecordCityDataUndo("Clear All Lots");
#endif
        int removedCount = cityData.lots.Count;
        cityData.lots.Clear();

        foreach (CityBlock block in cityData.blocks)
        {
            if (block != null)
            {
                block.lotIDs.Clear();
            }
        }

        MarkCityDataDirty();
        LogVerbose($"[CityManager] Lotti rimossi: {removedCount}");
        return removedCount;
    }

    public int ClearLotsForBlock(int blockID)
    {
        if (cityData == null)
        {
            return 0;
        }

        CityBlock block = cityData.GetBlock(blockID);
        if (block == null)
        {
            return 0;
        }

#if UNITY_EDITOR
        RecordCityDataUndo("Clear Block Lots");
#endif
        HashSet<int> lotIdsToRemove = new HashSet<int>(block.lotIDs);
        int removedCount = 0;

        for (int i = cityData.lots.Count - 1; i >= 0; i--)
        {
            CityLot lot = cityData.lots[i];
            if (lot != null && (lot.blockID == blockID || lotIdsToRemove.Contains(lot.id)))
            {
                cityData.lots.RemoveAt(i);
                removedCount++;
            }
        }

        block.lotIDs.Clear();

        MarkCityDataDirty();
        LogVerbose($"[CityManager] Lotti rimossi dal blocco {blockID}: {removedCount}");
        return removedCount;
    }

    // ========== PUBLIC API - Modalità Editor ==========

    public BuildMode GetCurrentMode() => currentMode;
    public void SetMode(BuildMode mode) => currentMode = mode;

    public int GetSelectedNodeID() => selectedNodeID;
    public void SetSelectedNodeID(int nodeID)
    {
        selectedNodeID = nodeID;
        if (nodeID != -1)
        {
            selectedSegmentID = -1;
            selectedLotID = -1;
        }
    }
    public int GetSelectedSegmentID() => selectedSegmentID;
    public void SetSelectedSegmentID(int segmentID)
    {
        selectedSegmentID = segmentID;
        if (segmentID != -1)
        {
            selectedNodeID = -1;
            selectedLotID = -1;
        }
    }
    public int GetSelectedBlockID() => selectedBlockID;
    public void SetSelectedBlockID(int blockID) => selectedBlockID = blockID;
    public int GetSelectedLotID() => selectedLotID;
    public void SetSelectedLotID(int lotID)
    {
        selectedLotID = lotID;
        if (lotID != -1)
        {
            selectedNodeID = -1;
            selectedSegmentID = -1;
        }
    }

    // ========== PUBLIC API - Parametri Globali ==========

    public void SetGlobalRoadWidth(float width)
    {
        if (cityData != null)
        {
            cityData.globalRoadWidth = Mathf.Clamp(width, 1f, 10f);
            // Aggiorna solo i segmenti senza profilo, che usano il fallback globale.
            foreach (var seg in cityData.segments)
            {
                if (seg != null && seg.roadProfile == null)
                {
                    seg.width = cityData.globalRoadWidth;
                }
            }
        }
    }

    public float GetGlobalRoadWidth() => cityData?.globalRoadWidth ?? 3.0f;

    // ========== UTILITY ==========

    public void ResetCity()
    {
        if (cityData == null) return;
#if UNITY_EDITOR
        if (!Application.isBatchMode &&
            !UnityEditor.EditorUtility.DisplayDialog("Conferma",
                "Cancellare TUTTI i dati della città?", "Sì", "No"))
        {
            return;
        }
        RecordCityDataUndo("Reset City");
#endif

        cityData.Clear();
        MarkCityDataDirty();
        selectedNodeID = -1;
        selectedSegmentID = -1;
        selectedBlockID = -1;
        selectedLotID = -1;
        currentMode = BuildMode.Idle;
        LogVerbose("[CityManager] Città resettata.");
    }

    public CityData GetCityData() => cityData;
    public void SetCityData(CityData data) => cityData = data;
    public CityConfig GetCityConfig() => cityConfig;
    public void SetCityConfig(CityConfig config) => cityConfig = config;
    /// <summary>Motore e impostazioni GeNa vengono dallo stile (non dalla città).</summary>
    public bool UsesStyleRoadMeshes
    {
        get
        {
            CityStyle style = GetStyle();
            return !overrideStyleRoadMeshes && style != null && style.roadMeshes != null && style.roadMeshes.defined;
        }
    }
    public bool GetOverrideStyleRoadMeshes() => overrideStyleRoadMeshes;
    public void SetOverrideStyleRoadMeshes(bool value) => overrideStyleRoadMeshes = value;
    /// <summary>Asset da registrare per Undo/SetDirty quando cambiano motore o impostazioni GeNa.</summary>
    public Object GetRoadMeshSettingsOwner() => UsesStyleRoadMeshes ? (Object)GetStyle() : this;
    /// <summary>Valori propri della città (override, o origine della migrazione verso lo stile).</summary>
    public string GetLocalRoadMeshEngineId() => roadMeshEngineId;
    public GeNaRoadMeshSettings GetLocalGeNaRoadMeshSettings() =>
        geNaRoadMeshSettings ?? (geNaRoadMeshSettings = new GeNaRoadMeshSettings());

    public string GetRoadMeshEngineId() => UsesStyleRoadMeshes ? GetStyle().roadMeshes.engineId : roadMeshEngineId;
    public void SetRoadMeshEngineId(string engineId)
    {
        if (UsesStyleRoadMeshes) GetStyle().roadMeshes.engineId = engineId;
        else roadMeshEngineId = engineId;
    }
    /// <summary>Stile della città (la palette del CityData, se è uno stile).</summary>
    public CityStyle GetStyle() => cityData != null ? cityData.GetPalette() as CityStyle : null;

    // Arredo, spazi aperti e traffico vengono dallo stile; i campi del manager restano come
    // fallback per le città create prima degli stili.
    public StreetFurnitureSet GetStreetFurnitureSet()
    {
        CityStyle style = GetStyle();
        return style != null && style.streetFurniture != null ? style.streetFurniture : streetFurnitureSet;
    }
    public void SetStreetFurnitureSet(StreetFurnitureSet set) => streetFurnitureSet = set;
    public OpenSpaceSet GetOpenSpaceSet()
    {
        CityStyle style = GetStyle();
        return style != null && style.openSpace != null ? style.openSpace : openSpaceSet;
    }
    public void SetOpenSpaceSet(OpenSpaceSet set) => openSpaceSet = set;
    public TrafficSet GetTrafficSet()
    {
        CityStyle style = GetStyle();
        return style != null && style.traffic != null ? style.traffic : trafficSet;
    }
    public void SetTrafficSet(TrafficSet set) => trafficSet = set;
    public CityStreamingIndex GetStreamingIndex() => streamingIndex;
    public void SetStreamingIndex(CityStreamingIndex index) => streamingIndex = index;
    public StreetFurnitureSet GetLegacyStreetFurnitureSet() => streetFurnitureSet;
    public OpenSpaceSet GetLegacyOpenSpaceSet() => openSpaceSet;
    public TrafficSet GetLegacyTrafficSet() => trafficSet;
    public GeNaRoadMeshSettings GetGeNaRoadMeshSettings()
    {
        if (UsesStyleRoadMeshes)
        {
            CityRoadMeshStyle roadMeshes = GetStyle().roadMeshes;
            return roadMeshes.geNa ?? (roadMeshes.geNa = new GeNaRoadMeshSettings());
        }
        return GetLocalGeNaRoadMeshSettings();
    }

    public bool GetShowRoadVisualization() => showRoadVisualization;
    public bool GetShowBlockVisualization() => showBlockVisualization;
    public bool GetShowLotVisualization() => showLotVisualization;

    public void SetSceneVisualization(bool showRoads, bool showBlocks, bool showLots)
    {
        showRoadVisualization = showRoads;
        showBlockVisualization = showBlocks;
        showLotVisualization = showLots;
    }

    /// <summary>
    /// Raggruppa una generazione massiva in un solo snapshot Undo e abilita
    /// indici temporanei O(1) per nodi vicini e segmenti duplicati.
    /// Chiamare sempre EndBulkEdit in un blocco finally.
    /// </summary>
    public void BeginBulkEdit(string actionName)
    {
        if (cityData == null)
        {
            return;
        }

        if (bulkEditDepth == 0)
        {
#if UNITY_EDITOR
            UnityEditor.Undo.RegisterCompleteObjectUndo(
                cityData,
                string.IsNullOrWhiteSpace(actionName) ? "Modify City" : actionName);
#endif
            bulkSegmentsByPair = new Dictionary<ulong, CitySegment>(cityData.segments.Count);
            for (int i = 0; i < cityData.segments.Count; i++)
            {
                CitySegment segment = cityData.segments[i];
                if (segment != null)
                {
                    bulkSegmentsByPair[GetSegmentPairKey(segment.nodeA_ID, segment.nodeB_ID)] = segment;
                }
            }
            bulkNodesByCell = null;
            bulkNodeCellSize = 0f;
        }
        bulkEditDepth++;
    }

    public void EndBulkEdit()
    {
        if (bulkEditDepth <= 0)
        {
            return;
        }

        bulkEditDepth--;
        if (bulkEditDepth != 0)
        {
            return;
        }

        bulkSegmentsByPair = null;
        bulkNodesByCell = null;
        bulkNodeCellSize = 0f;
#if UNITY_EDITOR
        if (cityData != null) UnityEditor.EditorUtility.SetDirty(cityData);
#endif
    }

    /// <summary>
    /// Svuota la città prima di una nuova generazione, senza conferma, e azzera gli indici della modifica in blocco:
    /// altrimenti i nuovi segmenti, che riusano gli ID dei nodi da 0, verrebbero scambiati per quelli vecchi.
    /// </summary>
    public void ClearForRegeneration()
    {
        if (cityData == null) return;
#if UNITY_EDITOR
        RecordCityDataUndo("Rigenera città");
#endif
        cityData.Clear();
        if (bulkEditDepth > 0) bulkSegmentsByPair = new Dictionary<ulong, CitySegment>();
        InvalidateBulkNodeSpatialIndex();
        selectedNodeID = -1;
        selectedSegmentID = -1;
        selectedBlockID = -1;
        selectedLotID = -1;
        MarkCityDataDirty();
    }

    public void InvalidateBulkNodeSpatialIndex()
    {
        bulkNodesByCell = null;
        bulkNodeCellSize = 0f;
    }

    private CityNode FindNearestNodeBulk(Vector3 position, float threshold)
    {
        threshold = Mathf.Max(0.01f, threshold);
        if (bulkNodesByCell == null || !Mathf.Approximately(bulkNodeCellSize, threshold))
        {
            RebuildBulkNodeSpatialIndex(threshold);
        }

        Vector3Int center = GetBulkNodeCell(position);
        float thresholdSquared = threshold * threshold;
        CityNode nearest = null;
        float nearestSquared = thresholdSquared;
        for (int x = -1; x <= 1; x++)
        {
            for (int z = -1; z <= 1; z++)
            {
                List<CityNode> bucket;
                if (!bulkNodesByCell.TryGetValue(center + new Vector3Int(x, 0, z), out bucket))
                {
                    continue;
                }
                for (int i = 0; i < bucket.Count; i++)
                {
                    CityNode candidate = bucket[i];
                    float deltaX = candidate.position.x - position.x;
                    float deltaZ = candidate.position.z - position.z;
                    float distanceSquared = deltaX * deltaX + deltaZ * deltaZ;
                    if (distanceSquared <= nearestSquared)
                    {
                        nearestSquared = distanceSquared;
                        nearest = candidate;
                    }
                }
            }
        }
        return nearest;
    }

    private void RebuildBulkNodeSpatialIndex(float cellSize)
    {
        bulkNodeCellSize = cellSize;
        bulkNodesByCell = new Dictionary<Vector3Int, List<CityNode>>();
        for (int i = 0; i < cityData.nodes.Count; i++)
        {
            AddNodeToBulkSpatialIndex(cityData.nodes[i]);
        }
    }

    private void AddNodeToBulkSpatialIndex(CityNode node)
    {
        if (node == null || bulkNodesByCell == null)
        {
            return;
        }

        Vector3Int cell = GetBulkNodeCell(node.position);
        List<CityNode> bucket;
        if (!bulkNodesByCell.TryGetValue(cell, out bucket))
        {
            bucket = new List<CityNode>();
            bulkNodesByCell[cell] = bucket;
        }
        bucket.Add(node);
    }

    private Vector3Int GetBulkNodeCell(Vector3 position)
    {
        float inverse = 1f / Mathf.Max(0.01f, bulkNodeCellSize);
        return new Vector3Int(
            Mathf.FloorToInt(position.x * inverse),
            0,
            Mathf.FloorToInt(position.z * inverse));
    }

    private static ulong GetSegmentPairKey(int nodeAID, int nodeBID)
    {
        uint min = (uint)Mathf.Min(nodeAID, nodeBID);
        uint max = (uint)Mathf.Max(nodeAID, nodeBID);
        return ((ulong)min << 32) | max;
    }

    public void SetSegmentRoadProfile(int segmentID, RoadProfile roadProfile)
    {
        if (cityData == null)
        {
            return;
        }

        CitySegment segment = cityData.GetSegment(segmentID);
        if (segment == null)
        {
            return;
        }

        segment.roadProfile = roadProfile;
        segment.width = roadProfile != null ? Mathf.Max(0.5f, roadProfile.roadWidth) : cityData.globalRoadWidth;
    }

    public void SetSegmentGeometryType(int segmentID, CitySegmentGeometryType geometryType)
    {
        if (cityData == null)
        {
            return;
        }

        CitySegment segment = cityData.GetSegment(segmentID);
        if (segment == null)
        {
            return;
        }

        segment.geometryType = geometryType;
        if (geometryType == CitySegmentGeometryType.Bezier)
        {
            CityRoadGeometry.ResetBezierHandles(cityData, segment);
        }
    }

    public void ResetSegmentBezierHandles(int segmentID)
    {
        if (cityData == null)
        {
            return;
        }

        CitySegment segment = cityData.GetSegment(segmentID);
        if (segment == null)
        {
            return;
        }

        CityRoadGeometry.ResetBezierHandles(cityData, segment);
    }

    public string AnalyzeIntersections(float mergeThreshold = 0.5f)
    {
        if (cityData == null)
        {
            return "[CityManager] Analisi intersezioni: CityData nullo.";
        }

        List<CityIntersectionCandidate> candidates = CityIntersectionUtility.DetectIntersections(cityData, CityRoadGeometry.DefaultCurveSamples, mergeThreshold);
        string report = $"[CityManager] Intersezioni geometriche rilevate: {candidates.Count}.";
        Debug.Log(report);
        return report;
    }

    public string RepairConnections()
    {
        if (cityData == null)
        {
            return "[CityManager] Ripara Collegamenti: CityData nullo.";
        }

        int removedNullNodes = 0;
        int removedInvalidSegments = 0;
        int removedBrokenNodeRefs = 0;
        int addedMissingEndpointRefs = 0;

        // 1) Rimuove nodi null dalla lista.
        for (int i = cityData.nodes.Count - 1; i >= 0; i--)
        {
            if (cityData.nodes[i] == null)
            {
                cityData.nodes.RemoveAt(i);
                removedNullNodes++;
            }
        }

        // 2) Rimuove segmenti null o con endpoint mancanti.
        for (int i = cityData.segments.Count - 1; i >= 0; i--)
        {
            CitySegment segment = cityData.segments[i];
            if (segment == null)
            {
                cityData.segments.RemoveAt(i);
                removedInvalidSegments++;
                continue;
            }

            CityNode nodeA = cityData.GetNode(segment.nodeA_ID);
            CityNode nodeB = cityData.GetNode(segment.nodeB_ID);
            if (nodeA == null || nodeB == null)
            {
                cityData.segments.RemoveAt(i);
                removedInvalidSegments++;
            }
        }

        // 3) Assicura che ogni segmento valido sia presente nei due endpoint.
        foreach (CitySegment segment in cityData.segments)
        {
            if (segment == null) continue;

            CityNode nodeA = cityData.GetNode(segment.nodeA_ID);
            CityNode nodeB = cityData.GetNode(segment.nodeB_ID);
            if (nodeA == null || nodeB == null) continue;

            if (!nodeA.connectedSegmentIDs.Contains(segment.id))
            {
                nodeA.connectedSegmentIDs.Add(segment.id);
                addedMissingEndpointRefs++;
            }

            if (!nodeB.connectedSegmentIDs.Contains(segment.id))
            {
                nodeB.connectedSegmentIDs.Add(segment.id);
                addedMissingEndpointRefs++;
            }
        }

        // 4) Rimuove riferimenti orfani o duplicati nei nodi.
        foreach (CityNode node in cityData.nodes)
        {
            if (node == null) continue;

            HashSet<int> uniqueSegmentIds = new HashSet<int>();
            for (int i = node.connectedSegmentIDs.Count - 1; i >= 0; i--)
            {
                int segId = node.connectedSegmentIDs[i];
                CitySegment seg = cityData.GetSegment(segId);
                bool invalidRef = seg == null || (seg.nodeA_ID != node.id && seg.nodeB_ID != node.id);
                bool duplicatedRef = !uniqueSegmentIds.Add(segId);

                if (invalidRef || duplicatedRef)
                {
                    node.connectedSegmentIDs.RemoveAt(i);
                    removedBrokenNodeRefs++;
                }
            }
        }

        if (selectedNodeID != -1 && cityData.GetNode(selectedNodeID) == null)
        {
            selectedNodeID = -1;
        }

        if (selectedSegmentID != -1 && cityData.GetSegment(selectedSegmentID) == null)
        {
            selectedSegmentID = -1;
        }

        string report = $"[CityManager] Ripara Collegamenti completato. " +
                        $"Nodi null rimossi: {removedNullNodes}, " +
                        $"Segmenti invalidi rimossi: {removedInvalidSegments}, " +
                        $"Riferimenti nodo rimossi: {removedBrokenNodeRefs}, " +
                        $"Riferimenti endpoint aggiunti: {addedMissingEndpointRefs}.";

        Debug.Log(report);
        return report;
    }

    public string WeldCloseNodes(float distanceThreshold)
    {
        if (cityData == null)
        {
            return "[CityManager] Salda Nodi: CityData nullo.";
        }

        distanceThreshold = Mathf.Max(0.01f, distanceThreshold);
        float thresholdSqr = distanceThreshold * distanceThreshold;

        List<CityNode> nodes = cityData.nodes;
        if (nodes == null || nodes.Count < 2)
        {
            return "[CityManager] Salda Nodi: nodi insufficienti.";
        }

        Dictionary<int, int> mergeMap = new Dictionary<int, int>();
        HashSet<int> nodesToRemove = new HashSet<int>();
        int mergedClusterCount = 0;

        bool[] visited = new bool[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            if (visited[i]) continue;
            CityNode seed = nodes[i];
            if (seed == null)
            {
                visited[i] = true;
                continue;
            }

            Queue<int> queue = new Queue<int>();
            List<int> clusterIndices = new List<int>();
            visited[i] = true;
            queue.Enqueue(i);

            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                clusterIndices.Add(current);
                CityNode nodeA = nodes[current];
                if (nodeA == null) continue;

                for (int j = 0; j < nodes.Count; j++)
                {
                    if (visited[j]) continue;
                    CityNode nodeB = nodes[j];
                    if (nodeB == null)
                    {
                        visited[j] = true;
                        continue;
                    }

                    if ((nodeA.position - nodeB.position).sqrMagnitude <= thresholdSqr)
                    {
                        visited[j] = true;
                        queue.Enqueue(j);
                    }
                }
            }

            if (clusterIndices.Count < 2)
            {
                continue;
            }

            CityNode survivor = nodes[clusterIndices[0]];
            if (survivor == null)
            {
                continue;
            }

            Vector3 centroid = Vector3.zero;
            int validCount = 0;
            foreach (int idx in clusterIndices)
            {
                CityNode node = nodes[idx];
                if (node == null) continue;
                centroid += node.position;
                validCount++;
            }

            if (validCount == 0)
            {
                continue;
            }

            centroid /= validCount;
            survivor.position = centroid;

            foreach (int idx in clusterIndices)
            {
                CityNode node = nodes[idx];
                if (node == null) continue;

                mergeMap[node.id] = survivor.id;
                if (node.id != survivor.id)
                {
                    nodesToRemove.Add(node.id);
                }
            }

            mergedClusterCount++;
        }

        if (nodesToRemove.Count == 0)
        {
            return "[CityManager] Salda Nodi: nessun nodo abbastanza vicino da unire.";
        }

        int removedSelfSegments = 0;
        int removedDuplicateSegments = 0;
        HashSet<string> uniquePairs = new HashSet<string>();

        for (int i = cityData.segments.Count - 1; i >= 0; i--)
        {
            CitySegment seg = cityData.segments[i];
            if (seg == null)
            {
                continue;
            }

            if (mergeMap.ContainsKey(seg.nodeA_ID)) seg.nodeA_ID = mergeMap[seg.nodeA_ID];
            if (mergeMap.ContainsKey(seg.nodeB_ID)) seg.nodeB_ID = mergeMap[seg.nodeB_ID];

            if (seg.nodeA_ID == seg.nodeB_ID)
            {
                cityData.segments.RemoveAt(i);
                removedSelfSegments++;
                continue;
            }

            int minId = Mathf.Min(seg.nodeA_ID, seg.nodeB_ID);
            int maxId = Mathf.Max(seg.nodeA_ID, seg.nodeB_ID);
            string key = minId + "_" + maxId;

            if (!uniquePairs.Add(key))
            {
                cityData.segments.RemoveAt(i);
                removedDuplicateSegments++;
            }
        }

        for (int i = cityData.nodes.Count - 1; i >= 0; i--)
        {
            CityNode node = cityData.nodes[i];
            if (node != null && nodesToRemove.Contains(node.id))
            {
                cityData.nodes.RemoveAt(i);
            }
        }

        if (selectedNodeID != -1 && mergeMap.ContainsKey(selectedNodeID))
        {
            selectedNodeID = mergeMap[selectedNodeID];
        }

        string repairReport = RepairConnections();
        string report = $"[CityManager] Salda Nodi completato. " +
                        $"Cluster uniti: {mergedClusterCount}, " +
                        $"Nodi fusi: {nodesToRemove.Count}, " +
                        $"Segmenti loop rimossi: {removedSelfSegments}, " +
                        $"Segmenti duplicati rimossi: {removedDuplicateSegments}. " +
                        repairReport;

        Debug.Log(report);
        return report;
    }

    public string SimplifyPaths(float maxDeviationFromStraightDeg = 8f)
    {
        if (cityData == null)
        {
            return "[CityManager] Semplifica Percorsi: CityData nullo.";
        }

        maxDeviationFromStraightDeg = Mathf.Clamp(maxDeviationFromStraightDeg, 0.1f, 45f);

#if UNITY_EDITOR
        RecordCityDataUndo("Semplifica Percorsi");
#endif

        int removedNodes = 0;
        int removedSegments = 0;
        int addedSegments = 0;
        bool changed;

        do
        {
            changed = false;

            for (int i = 0; i < cityData.nodes.Count; i++)
            {
                CityNode node = cityData.nodes[i];
                if (node == null)
                {
                    continue;
                }

                if (node.connectedSegmentIDs == null || node.connectedSegmentIDs.Count != 2)
                {
                    continue;
                }

                CitySegment segA = cityData.GetSegment(node.connectedSegmentIDs[0]);
                CitySegment segB = cityData.GetSegment(node.connectedSegmentIDs[1]);
                if (segA == null || segB == null)
                {
                    continue;
                }

                int otherA = segA.nodeA_ID == node.id ? segA.nodeB_ID : segA.nodeA_ID;
                int otherB = segB.nodeA_ID == node.id ? segB.nodeB_ID : segB.nodeA_ID;
                if (otherA == otherB)
                {
                    continue;
                }

                CityNode nodeA = cityData.GetNode(otherA);
                CityNode nodeB = cityData.GetNode(otherB);
                if (nodeA == null || nodeB == null)
                {
                    continue;
                }

                Vector3 dirA = (nodeA.position - node.position);
                Vector3 dirB = (nodeB.position - node.position);
                dirA.y = 0f;
                dirB.y = 0f;
                if (dirA.sqrMagnitude < 0.0001f || dirB.sqrMagnitude < 0.0001f)
                {
                    continue;
                }

                float straightDeviation = Vector3.Angle(dirA.normalized, -dirB.normalized);
                if (straightDeviation > maxDeviationFromStraightDeg)
                {
                    continue;
                }

                bool alreadyConnected = SegmentExistsBetween(otherA, otherB);

                if (!alreadyConnected)
                {
                    CitySegment merged = new CitySegment(
                        cityData.GetNextSegmentID(),
                        otherA,
                        otherB,
                        (segA.width + segB.width) * 0.5f
                    );
                    cityData.segments.Add(merged);
                    addedSegments++;
                }

                cityData.segments.Remove(segA);
                cityData.segments.Remove(segB);
                removedSegments += 2;
                cityData.nodes.Remove(node);
                removedNodes++;

                changed = true;
                break;
            }
        }
        while (changed);

        string repairReport = RepairConnections();
        string report =
            "[CityManager] Semplifica Percorsi completato. " +
            "Nodi rimossi: " + removedNodes + ", " +
            "Segmenti rimossi: " + removedSegments + ", " +
            "Segmenti aggiunti: " + addedSegments + ". " +
            repairReport;

        Debug.Log(report);
        return report;
    }

    private bool SegmentExistsBetween(int nodeAId, int nodeBId)
    {
        if (cityData == null)
        {
            return false;
        }

        for (int i = 0; i < cityData.segments.Count; i++)
        {
            CitySegment seg = cityData.segments[i];
            if (seg == null)
            {
                continue;
            }

            bool sameDirection = seg.nodeA_ID == nodeAId && seg.nodeB_ID == nodeBId;
            bool oppositeDirection = seg.nodeA_ID == nodeBId && seg.nodeB_ID == nodeAId;
            if (sameDirection || oppositeDirection)
            {
                return true;
            }
        }

        return false;
    }

    // Test/Debug
    public void LogStats()
    {
        if (cityData == null)
        {
            Debug.Log("[CityManager] CityData è null");
            return;
        }

        Debug.Log($@"[CityManager] Statistiche:
  - Nodi: {cityData.nodes.Count}
  - Segmenti: {cityData.segments.Count}
  - Blocchi: {cityData.blocks.Count}
  - Lotti: {cityData.lots.Count}
  - Modalità Editor: {currentMode}");
    }
}

}
