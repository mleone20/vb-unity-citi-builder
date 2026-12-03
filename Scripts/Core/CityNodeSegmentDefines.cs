using UnityEngine;
using System.Collections.Generic;

namespace BSCCityBuilder.Core
{
/// <summary>
/// Asset che descrive una destinazione d'uso della città.
/// Colore e altezza edificio sono ora definiti per zona tramite ScriptableObject.
/// </summary>
[CreateAssetMenu(fileName = "ZoneType", menuName = "City Builder/Zone Type")]
public class ZoneType : ScriptableObject
{
    public string displayName = "New Zone";
    public Color zoneColor = Color.white;
    public float buildingHeight = 5.0f;
    [TextArea] public string description;

    [Header("Building Prefabs")]
    public List<ZonePrefabSpawnEntry> buildingPrefabEntries = new List<ZonePrefabSpawnEntry>();

    public bool deterministicPrefabSelection = true;
    public int prefabSelectionSeed = 0;

    [Header("Layout blocchi")]
    public BlockLayoutProfile blockLayoutProfile;

    [Header("Spazio aperto")]
    [Tooltip("Se impostato (es. \"park\"), gli isolati di questa zona non hanno lotti: tutta l'area edificabile diventa uno spazio aperto di questo tipo, riempito dall'Open Space Set.")]
    public string openSpaceTypeId = "";

    public bool IsOpenSpace => !string.IsNullOrWhiteSpace(openSpaceTypeId);

    [Header("Edifici modulari")]
    [Tooltip("Kit di moduli: gli edifici vengono composti impilando piani fino all'altezza obiettivo del lotto.")]
    public ModularBuildingKit modularKit;
    [Tooltip("Quota di lotti modulari quando la zona ha anche prefab interi (1 = solo modulari).")]
    [Range(0f, 1f)] public float modularShare = 1f;

    private void OnValidate()
    {
        EnsurePrefabEntries();
    }

    public void EnsurePrefabEntries()
    {
        if (buildingPrefabEntries == null)
        {
            buildingPrefabEntries = new List<ZonePrefabSpawnEntry>();
        }

    }

    public List<ZonePrefabSpawnEntry> GetValidPrefabEntries(bool includeZeroProbability = false)
    {
        EnsurePrefabEntries();

        List<ZonePrefabSpawnEntry> result = new List<ZonePrefabSpawnEntry>();
        for (int i = 0; i < buildingPrefabEntries.Count; i++)
        {
            ZonePrefabSpawnEntry entry = buildingPrefabEntries[i];
            if (entry == null || entry.prefab == null)
            {
                continue;
            }

            float probability = Mathf.Clamp01(entry.spawnProbability);
            if (!includeZeroProbability && probability <= 0f)
            {
                continue;
            }

            result.Add(new ZonePrefabSpawnEntry
            {
                prefab = entry.prefab,
                spawnProbability = probability
            });
        }

        return result;
    }

    /// <summary>
    /// Prefab utilizzabili dal layout dei lotti: probabilità maggiore di zero e
    /// componente CityBuilderPrefab presente. È l'unica fonte per generatore,
    /// spawner e renderer, così gli indici legacy restano coerenti.
    /// </summary>
    public List<ZonePrefabSpawnEntry> GetLayoutPrefabEntries()
    {
        List<ZonePrefabSpawnEntry> entries = GetValidPrefabEntries();
        entries.RemoveAll(entry =>
            entry.prefab.GetComponent<BSCCityBuilder.Components.CityBuilderPrefab>() == null);
        return entries;
    }

    public bool ContainsPrefab(GameObject prefab)
    {
        if (prefab == null)
        {
            return false;
        }

        EnsurePrefabEntries();
        for (int i = 0; i < buildingPrefabEntries.Count; i++)
        {
            ZonePrefabSpawnEntry entry = buildingPrefabEntries[i];
            if (entry != null && entry.prefab == prefab)
            {
                return true;
            }
        }

        return false;
    }

    public bool TryAddPrefab(GameObject prefab, float spawnProbability = 1f)
    {
        if (prefab == null)
        {
            return false;
        }

        EnsurePrefabEntries();
        if (ContainsPrefab(prefab))
        {
            return false;
        }

        buildingPrefabEntries.Add(new ZonePrefabSpawnEntry
        {
            prefab = prefab,
            spawnProbability = Mathf.Clamp01(spawnProbability)
        });

        return true;
    }

    public void SetPrefabs(IEnumerable<GameObject> prefabs)
    {
        EnsurePrefabEntries();
        buildingPrefabEntries.Clear();

        if (prefabs != null)
        {
            foreach (GameObject prefab in prefabs)
            {
                if (prefab == null)
                {
                    continue;
                }

                buildingPrefabEntries.Add(new ZonePrefabSpawnEntry
                {
                    prefab = prefab,
                    spawnProbability = 1f
                });
            }
        }

    }

    public string GetDisplayName()
    {
        return string.IsNullOrWhiteSpace(displayName) ? name : displayName;
    }
}

/// <summary>
/// Centro di densità: al centro le fasce e le altezze valgono come <see cref="peak01"/>
/// (0 = centro città), e tornano normali a distanza <see cref="radius"/>.
/// </summary>
[System.Serializable]
public struct CityDensityCenter
{
    public string label;
    public Vector3 position;
    [Min(1f)] public float radius;
    [Range(0f, 1f)] public float peak01;

    /// <summary>Distanza "equivalente" dal centro città, 0..1 (1 = fuori dal raggio).</summary>
    public float Evaluate(Vector3 point)
    {
        float dx = point.x - position.x;
        float dz = point.z - position.z;
        float t = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dz * dz) / Mathf.Max(1f, radius));
        return Mathf.Lerp(peak01, 1f, t);
    }
}

[System.Serializable]
public class ZonePrefabSpawnEntry
{
    public GameObject prefab;
    [Range(0f, 1f)] public float spawnProbability = 1f;
}

public enum CitySegmentGeometryType
{
    Straight,
    Bezier
}

public enum CityJunctionType
{
    Standard,
    Roundabout,
    Auto
}

[System.Serializable]
public class CityRoundaboutSettings
{
    [Min(1f)]
    [Tooltip("Raggio dell'isola centrale.")]
    public float islandRadius = 6f;

    [Min(2f)]
    [Tooltip("Larghezza della carreggiata anulare.")]
    public float carriagewayWidth = 7f;

    [Range(12, 96)]
    [Tooltip("Numero di sezioni usate per costruire l'anello.")]
    public int resolution = 32;

    [Tooltip("Materiale opzionale per l'isola centrale.")]
    public Material islandMaterial;

    [Tooltip("Genera anche la superficie dell'isola centrale.")]
    public bool generateIsland = true;

    public float GetOuterRadius()
    {
        return Mathf.Max(1f, islandRadius) + Mathf.Max(2f, carriagewayWidth);
    }
}

/// <summary>
/// Nodo di una strada (vertice del grafo stradale)
/// </summary>
[System.Serializable]
public class CityNode
{
    public int id;
    public Vector3 position;
    public List<int> connectedSegmentIDs = new List<int>();
    [Tooltip("Auto crea una rotonda quando il nodo ha almeno tre strade valide.")]
    public CityJunctionType junctionType = CityJunctionType.Standard;
    public CityRoundaboutSettings roundabout = new CityRoundaboutSettings();

    public CityNode(int id, Vector3 position)
    {
        this.id = id;
        this.position = position;
    }
}

/// <summary>
/// Segmento di strada che connette due nodi
/// </summary>
[System.Serializable]
public class CitySegment
{
    public int id;
    public int nodeA_ID;
    public int nodeB_ID;
    public float width = 3.0f;
    public RoadProfile roadProfile;
    public CitySegmentGeometryType geometryType = CitySegmentGeometryType.Straight;
    public Vector3 controlPointA;
    public Vector3 controlPointB;

    public CitySegment(int id, int nodeA_ID, int nodeB_ID, float width = 3.0f)
    {
        this.id = id;
        this.nodeA_ID = nodeA_ID;
        this.nodeB_ID = nodeB_ID;
        this.width = width;
    }

    public bool IsCurved()
    {
        return geometryType == CitySegmentGeometryType.Bezier;
    }

    public float GetConfiguredWidth(float fallbackWidth = 3.0f)
    {
        if (roadProfile != null)
        {
            return Mathf.Max(0.5f, roadProfile.roadWidth);
        }

        return Mathf.Max(0.5f, width > 0f ? width : fallbackWidth);
    }

    public void ResetBezierHandles(Vector3 start, Vector3 end)
    {
        Vector3 delta = end - start;
        controlPointA = start + delta / 3f;
        controlPointB = end - delta / 3f;
    }
}

/// <summary>
/// Blocco (isolato) - area racchiusa da segmenti stradali
/// </summary>
[System.Serializable]
public class CityBlock
{
    public int id;
    public List<Vector3> vertices = new List<Vector3>();
    public ZoneType zoning;
    public List<int> lotIDs = new List<int>();
    /// <summary>Gap fisso tra lotti per questo blocco. Se negativo usa i valori globali di CityData.</summary>
    public float lotGapOverride = -1f;
    [Tooltip("Se assegnato sostituisce il profilo definito dallo ZoneType.")]
    public BlockLayoutProfile layoutProfileOverride;
    public List<CityBlockLayoutArea> generatedLayoutAreas = new List<CityBlockLayoutArea>();

    [Tooltip("Area edificabile: il blocco arretrato della carreggiata di ogni strada. " +
             "Calcolata a ogni generazione dei lotti; vuota se non calcolabile.")]
    public List<Vector3> buildableVertices = new List<Vector3>();

    [Tooltip("Variante del layout dei lotti. 0 = variante base; cambiarla rigenera il blocco con un altro seed.")]
    public int seedOffset;

    [Tooltip("Un blocco bloccato conserva lotti e zoning: la rigenerazione di zoning e lotti lo salta.")]
    public bool layoutLocked;

    /// <summary>Dimensione della cella usata per riconoscere lo stesso blocco tra due rilevamenti.</summary>
    public const float StableKeyCellSize = 1f;

    public CityBlock(int id)
    {
        this.id = id;
    }

    /// <summary>
    /// Chiave che identifica il blocco per la sua posizione, indipendente da ID,
    /// ordine nella lista, vertice iniziale e vertici collineari aggiunti (usa il
    /// baricentro dell'area, non la media dei vertici). Un blocco rilevato di
    /// nuovo con la stessa forma ottiene la stessa chiave.
    /// </summary>
    public Vector2Int GetStableKey()
    {
        Vector3 centroid = GetAreaCentroid();
        return new Vector2Int(
            Mathf.RoundToInt(centroid.x / StableKeyCellSize),
            Mathf.RoundToInt(centroid.z / StableKeyCellSize));
    }

    /// <summary>
    /// Seed del layout: dipende dal seed della città, dalla posizione del blocco
    /// e dalla variante, mai dall'ordine dei blocchi nella lista.
    /// </summary>
    public int GetLayoutSeed(int citySeed)
    {
        Vector2Int key = GetStableKey();
        return CitySeed.Hash(citySeed, key.x, key.y, seedOffset);
    }

    /// <summary>Baricentro dell'area in XZ; ricade sulla media dei vertici per poligoni degeneri.</summary>
    public Vector3 GetAreaCentroid()
    {
        if (vertices == null || vertices.Count == 0) return Vector3.zero;
        // Coordinate relative al primo vertice per limitare l'errore numerico.
        Vector3 origin = vertices[0];
        float area2 = 0f;
        float cx = 0f;
        float cz = 0f;
        for (int i = 0; i < vertices.Count; i++)
        {
            Vector3 a = vertices[i] - origin;
            Vector3 b = vertices[(i + 1) % vertices.Count] - origin;
            float cross = a.x * b.z - b.x * a.z;
            area2 += cross;
            cx += (a.x + b.x) * cross;
            cz += (a.z + b.z) * cross;
        }
        if (Mathf.Abs(area2) < 0.0001f) return GetCenter();
        return origin + new Vector3(cx / (3f * area2), GetCenter().y - origin.y, cz / (3f * area2));
    }

    public float GetArea()
    {
        if (vertices.Count < 3) return 0f;
        
        // Shoelace formula per area poligono 2D (proiezione XZ)
        float area = 0f;
        for (int i = 0; i < vertices.Count; i++)
        {
            int next = (i + 1) % vertices.Count;
            area += vertices[i].x * vertices[next].z;
            area -= vertices[next].x * vertices[i].z;
        }
        return Mathf.Abs(area) * 0.5f;
    }

    public float GetPerimeter()
    {
        if (vertices.Count < 2) return 0f;
        
        float perimeter = 0f;
        for (int i = 0; i < vertices.Count; i++)
        {
            int next = (i + 1) % vertices.Count;
            perimeter += Vector3.Distance(vertices[i], vertices[next]);
        }
        return perimeter;
    }

    public Vector3 GetCenter()
    {
        if (vertices.Count == 0) return Vector3.zero;
        
        Vector3 avg = Vector3.zero;
        foreach (var v in vertices)
        {
            avg += v;
        }
        return avg / vertices.Count;
    }
}

/// <summary>
/// Lotto - piccolo terreno che si affaccia sulla strada, contiene un edificio
/// </summary>
[System.Serializable]
public class CityLot
{
    public int id;
    public int blockID;
    public List<Vector3> vertices = new List<Vector3>();
    public Vector3 buildingCenter;
    public float buildingHeight = 5.0f;
    
    // Altezza calcolata dal modello delle altezze (0 = non calcolata). buildingHeight
    // è l'altezza effettiva: quella del prefab assegnato, se nota.
    public float targetHeight;

    // Pendenza del terreno sotto l'impronta (gradi), 0 se non misurata.
    public float groundSlopeDegrees;

    // Particella catastale: la porzione di blocco assegnata al lotto (forma libera).
    // Vuota per i layout che producono solo l'impronta dell'edificio.
    public List<Vector3> parcelVertices = new List<Vector3>();

    // Proprietà per lotti variabili
    public float sizeFactor = 1.0f;  // Moltiplicatore dimensione (0.6 = piccolo, 1.4 = grande)
    public float lotGap = 0.05f;     // Gap specifico per questo lotto

    // Prefab scelto in fase di generazione. Ha la precedenza sull'indice, che
    // resta solo per compatibilità con i dati generati prima di questo campo.
    public GameObject assignedPrefab;

    // Indice legacy nella lista ZoneType.GetLayoutPrefabEntries() (-1 = non assegnato).
    public int assignedPrefabIndex = -1;

    // Rotazione world del prefab assegnato, calcolata in fase di generazione lotto.
    public Quaternion assignedSpawnRotation = Quaternion.identity;
    public bool hasAssignedSpawnRotation = false;

    // Edificio modulare: se il kit è assegnato il lotto non usa un prefab. L'impronta è
    // modularFrontModules × modularDepthModules moduli, centrata in buildingCenter e orientata
    // con assignedSpawnRotation (forward = dal fronte su strada verso l'interno dell'isolato).
    public ModularBuildingKit modularKit;
    public int modularFrontModules;
    public int modularDepthModules;

    public bool IsModular => modularKit != null && modularFrontModules > 0 && modularDepthModules > 0;

    public CityLot(int id, int blockID)
    {
        this.id = id;
        this.blockID = blockID;
    }

    /// <summary>
    /// Restituisce il prefab del lotto. Usa il riferimento salvato; per i dati
    /// legacy ricade sull'indice nella lista dei prefab della zona.
    /// </summary>
    public GameObject ResolveAssignedPrefab(ZoneType zone)
    {
        if (assignedPrefab != null) return assignedPrefab;
        if (zone == null || assignedPrefabIndex < 0) return null;
        List<ZonePrefabSpawnEntry> entries = zone.GetLayoutPrefabEntries();
        return assignedPrefabIndex < entries.Count ? entries[assignedPrefabIndex].prefab : null;
    }

    public Vector3 GetCenter()
    {
        if (vertices.Count == 0) return buildingCenter;
        
        Vector3 avg = Vector3.zero;
        foreach (var v in vertices)
        {
            avg += v;
        }
        return avg / vertices.Count;
    }
}

}
