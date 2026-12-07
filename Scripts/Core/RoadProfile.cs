using UnityEngine;

namespace BSCCityBuilder.Core
{
public enum RoadHierarchyLevel
{
    Alley,
    LocalStreet,
    MainRoad,
    Highway
}

[CreateAssetMenu(fileName = "RoadProfile", menuName = "City Builder/Avanzate/Road Profile")]
public class RoadProfile : ScriptableObject
{
    public string displayName = "New Road Profile";
    public RoadHierarchyLevel hierarchyLevel = RoadHierarchyLevel.LocalStreet;
    [Tooltip("Larghezza della carreggiata da cordolo a cordolo (marciapiedi esclusi).")]
    [Min(0.5f)] public float roadWidth = 3.0f;
    public Color debugColor = new Color(0.55f, 0.55f, 0.55f, 1f);
    [Min(0f)] public float intersectionClearanceRadius = 2.5f;
    [Tooltip("Arretramento degli edifici oltre il marciapiede.")]
    [Min(0f)] public float blockInset = 0f;

    [Header("Sezione stradale")]
    [Tooltip("Calcola roadWidth da corsie, sosta, ciclabile e spartitraffico.")]
    public bool useCrossSection = false;
    [Range(1, 5)] public int lanesPerDirection = 1;
    [Tooltip("Senso unico: lanesPerDirection è il numero totale di corsie.")]
    public bool oneWay = false;
    [Min(2f)] public float laneWidth = 3.25f;
    [Tooltip("Corsia di sosta per lato (0 = assente).")]
    [Min(0f)] public float parkingLaneWidth = 0f;
    [Tooltip("Pista ciclabile per lato (0 = assente).")]
    [Min(0f)] public float bikeLaneWidth = 0f;
    [Tooltip("Spartitraffico centrale (0 = assente).")]
    [Min(0f)] public float medianWidth = 0f;

    [Header("Marciapiedi")]
    [Tooltip("Larghezza del marciapiede per lato (0 = nessun marciapiede).")]
    [Min(0f)] public float sidewalkWidth = 0f;
    [Range(0f, 0.5f)] public float curbHeight = 0.15f;
    [Tooltip("Raggio del cordolo agli angoli degli incroci.")]
    [Min(0f)] public float curbRadius = 4f;
    public Material sidewalkMaterial;
    [Tooltip("Faccia verticale del cordolo. Vuoto = materiale del marciapiede.")]
    public Material curbMaterial;

    [Header("Segnaletica")]
    [Tooltip("Strisce bianche: corsie, ciclabile, sosta, attraversamenti. Vuoto = nessuna segnaletica.")]
    public Material markingMaterial;
    [Tooltip("Linea di mezzeria (es. gialla). Vuoto = markingMaterial.")]
    public Material centerLineMaterial;
    public bool laneMarkings = true;
    [Tooltip("Strisce pedonali sui rami degli incroci con almeno 3 strade.")]
    public bool crosswalks = true;
    [Min(1f)] public float crosswalkWidth = 3.5f;

    [Header("Road Mesh")]
    public Material meshMaterial;

    [TextArea] public string description;

    public string GetDisplayName()
    {
        return string.IsNullOrWhiteSpace(displayName) ? name : displayName;
    }

    public int TotalLanes => oneWay ? Mathf.Max(1, lanesPerDirection) : Mathf.Max(1, lanesPerDirection) * 2;

    /// <summary>Carreggiata calcolata dalla sezione.</summary>
    public float CrossSectionWidth =>
        TotalLanes * Mathf.Max(2f, laneWidth) +
        2f * Mathf.Max(0f, parkingLaneWidth) +
        2f * Mathf.Max(0f, bikeLaneWidth) +
        Mathf.Max(0f, medianWidth);

    public bool HasSidewalks => sidewalkWidth > 0.01f;

    /// <summary>Distanza tra il bordo della carreggiata e i lotti: marciapiede + arretramento.</summary>
    public float BlockSideInset => Mathf.Max(0f, sidewalkWidth) + Mathf.Max(0f, blockInset);

    /// <summary>Larghezza complessiva, marciapiedi inclusi.</summary>
    public float TotalWidth => roadWidth + 2f * Mathf.Max(0f, sidewalkWidth);

    /// <summary>Applica la sezione a roadWidth (se attiva).</summary>
    public void ApplyCrossSection()
    {
        if (useCrossSection) roadWidth = Mathf.Max(0.5f, CrossSectionWidth);
    }

    private void OnValidate()
    {
        ApplyCrossSection();
    }
}

}
