using System;
using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Core
{
public enum OpenSpacePathLayout
{
    None,
    /// <summary>Due vialetti perpendicolari, allineati al lato più lungo dell'area.</summary>
    Cross,
    /// <summary>Due vialetti in diagonale.</summary>
    Diagonal,
    CrossAndDiagonal,
    /// <summary>Un anello che gira attorno al prato centrale, con due ingressi dai lati lunghi.</summary>
    Ring,
    /// <summary>Un solo viale lungo il lato più lungo dell'area.</summary>
    Single
}

public enum OpenSpaceScatterPlacement
{
    /// <summary>Punti casuali nell'area, lontano da bordi, vialetti ed edifici.</summary>
    Area,
    /// <summary>Lungo i bordi dei vialetti, rivolti verso il vialetto (panchine, lampioni).</summary>
    AlongPaths
}

/// <summary>Un gruppo di oggetti sparsi in un'area aperta.</summary>
[Serializable]
public sealed class OpenSpaceScatter
{
    public string name = "Oggetti";
    public bool enabled = true;
    public List<GameObject> prefabs = new List<GameObject>();
    [Tooltip("Dove guarda il davanti del prefab (muso, seduta...). Il City Builder usa +Z: con un altro asse il prefab viene ruotato al piazzamento.")]
    public PrefabForward forward = PrefabForward.PlusZ;
    public OpenSpaceScatterPlacement placement = OpenSpaceScatterPlacement.Area;

    [Tooltip("Area: oggetti ogni 1000 m².")]
    [Min(0f)] public float density = 5f;
    [Tooltip("AlongPaths: distanza tra due oggetti sullo stesso lato del vialetto (m).")]
    [Min(0.5f)] public float spacing = 15f;
    [Tooltip("AlongPaths: distanza dal bordo del vialetto (m).")]
    [Min(0f)] public float pathOffset = 0.8f;

    [Tooltip("Distanza minima da altri oggetti (m).")]
    [Min(0f)] public float minSpacing = 4f;
    [Tooltip("Distanza minima dal perimetro dell'area (m).")]
    [Min(0f)] public float edgeClearance = 2f;
    [Tooltip("Distanza minima dai vialetti e dalla piazza centrale (m).")]
    [Min(0f)] public float pathClearance = 1f;
    [Tooltip("Distanza minima da edifici e altre aree (m).")]
    [Min(0f)] public float obstacleClearance = 1.5f;

    [Range(0f, 1f)] public float probability = 1f;
    public Vector2 scaleRange = new Vector2(1f, 1f);
    [Tooltip("Rotazione casuale attorno a Y (gradi, 0 = orientamento fisso).")]
    [Range(0f, 180f)] public float randomYaw = 180f;
}

/// <summary>
/// Un tuo prefab "a isola" dentro il parco (area giochi, giardino, chiosco, area cani...). Viene messo
/// dove entra per intero, lontano da vialetti, bordi, edifici e dagli altri moduli.
/// </summary>
[Serializable]
public sealed class OpenSpaceModule
{
    public string name = "Modulo";
    public bool enabled = true;
    public List<GameObject> prefabs = new List<GameObject>();
    [Tooltip("Dove guarda il davanti del prefab. Il modulo viene girato verso il vialetto più vicino.")]
    public PrefabForward forward = PrefabForward.PlusZ;
    [Tooltip("Ingombro in pianta (m) lungo X e Z del prefab. 0 = calcolato dalle mesh del prefab.")]
    public Vector2 footprint = Vector2.zero;
    [Min(0)] public int minCount = 1;
    [Min(0)] public int maxCount = 1;
    [Tooltip("Probabilità che il modulo compaia in un parco con questo layout.")]
    [Range(0f, 1f)] public float probability = 1f;
    [Tooltip("Area minima del parco (m²) per metterlo.")]
    [Min(0f)] public float minArea = 1500f;
    [Tooltip("Spazio libero attorno al modulo (m).")]
    [Min(0f)] public float margin = 1.5f;
}

/// <summary>
/// Una variante di parco: disegno dei vialetti, cosa c'è al centro, moduli e parchi fatti a mano.
/// Ogni area sceglie un layout in base al suo seed e al peso.
/// </summary>
[Serializable]
public sealed class OpenSpaceLayout
{
    public string name = "Classico";
    public bool enabled = true;
    [Tooltip("Quanto spesso viene scelto rispetto agli altri layout dello stile.")]
    [Min(0f)] public float weight = 1f;
    [Tooltip("Area minima (m²) per usare questo layout.")]
    [Min(0f)] public float minArea = 0f;

    [Header("Vialetti e centro")]
    public OpenSpacePathLayout pathLayout = OpenSpacePathLayout.Cross;
    [Tooltip("Probabilità di mettere l'oggetto centrale con la piazza (0 = prato libero).")]
    [Range(0f, 1f)] public float centerpieceChance = 1f;
    [Tooltip("Oggetti al centro di questo layout. Vuoto = quelli dello stile.")]
    public List<GameObject> centerpieces = new List<GameObject>();
    [Tooltip("Siepi o recinzioni lungo il bordo (prefab dello stile).")]
    public bool border = true;
    [Tooltip("Moltiplica la densità degli oggetti sparsi dello stile (0 = nessuno).")]
    [Min(0f)] public float scatterDensity = 1f;

    [Header("Asset tuoi")]
    public List<OpenSpaceModule> modules = new List<OpenSpaceModule>();
    [Tooltip("Parchi interi fatti a mano. Se uno entra nell'area viene messo al centro (girato per entrare) " +
             "al posto di vialetti, centro e moduli; altrimenti l'area usa un altro layout.")]
    public List<GameObject> wholeParks = new List<GameObject>();
    [Tooltip("Attorno al parco fatto a mano aggiunge anche gli oggetti sparsi dello stile.")]
    public bool wholeParkScatter = false;

    public bool HasWholeParks
    {
        get
        {
            foreach (GameObject prefab in wholeParks) if (prefab != null) return true;
            return false;
        }
    }
}

/// <summary>
/// Stile di un tipo di area aperta (parco, cortile, lotto libero, isolato...). Si applica alle
/// aree del blocco il cui <see cref="CityBlockLayoutArea.typeId"/> è in <see cref="typeIds"/>.
/// L'identificatore speciale <c>block</c> indica l'area edificabile di ogni isolato (il suolo
/// attorno agli edifici); gli oggetti evitano i lotti.
/// </summary>
[Serializable]
public sealed class OpenSpaceStyle
{
    public const string BlockTypeId = "block";

    public string name = "Parco";
    public bool enabled = true;
    public List<string> typeIds = new List<string> { "park" };
    [Tooltip("Area minima (m²) per applicare lo stile.")]
    [Min(0f)] public float minArea = 0f;

    [Header("Suolo")]
    public Material groundMaterial;
    [Tooltip("Quota del suolo sopra l'area (m): evita sovrapposizioni con altri strati.")]
    public float groundHeight = 0.05f;
    [Tooltip("Metri per ripetizione della texture.")]
    [Min(0.1f)] public float uvScale = 4f;

    [Header("Vialetti e piazza")]
    public OpenSpacePathLayout pathLayout = OpenSpacePathLayout.None;
    public Material pathMaterial;
    [Min(0.5f)] public float pathWidth = 3f;
    [Tooltip("Area minima (m²) per tracciare i vialetti.")]
    [Min(0f)] public float pathMinArea = 1500f;
    [Tooltip("Oggetto al centro (fontana, statua) con una piazza pavimentata attorno.")]
    public List<GameObject> centerpieces = new List<GameObject>();
    [Min(0f)] public float plazaRadius = 8f;
    [Min(0f)] public float centerpieceMinArea = 3000f;

    [Header("Bordo")]
    [Tooltip("Siepi, recinzioni: pivot alla base, larghezza lungo X, +Z verso l'esterno.")]
    public List<GameObject> borderPrefabs = new List<GameObject>();
    [Min(0.5f)] public float borderSpacing = 3f;
    [Min(0f)] public float borderInset = 0.6f;
    [Tooltip("Varco lasciato nel bordo dove arriva un vialetto (m oltre la sua larghezza).")]
    [Min(0f)] public float borderGateMargin = 1f;

    [Header("Oggetti")]
    public List<OpenSpaceScatter> scatter = new List<OpenSpaceScatter>();

    [Header("Varianti")]
    [Tooltip("Layout tra cui scegliere per ogni area. Vuoto = un solo layout con vialetti e centro qui sopra.")]
    public List<OpenSpaceLayout> layouts = new List<OpenSpaceLayout>();

    /// <summary>Il layout implicito di uno stile senza varianti: vialetti, centro e bordo dello stile.</summary>
    public OpenSpaceLayout DefaultLayout()
    {
        return new OpenSpaceLayout
        {
            name = "Unico", pathLayout = pathLayout, centerpieceChance = 1f, border = true, scatterDensity = 1f
        };
    }

    public bool Matches(string typeId)
    {
        if (typeIds == null || string.IsNullOrEmpty(typeId)) return false;
        for (int i = 0; i < typeIds.Count; i++)
            if (string.Equals(typeIds[i], typeId, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

/// <summary>
/// Riempimento degli spazi aperti della città: parchi, cortili, lotti liberi, suolo degli isolati.
/// Si assegna al CityManager.
/// </summary>
[CreateAssetMenu(fileName = "OpenSpaceSet", menuName = "City Builder/Avanzate/Open Space Set")]
public class OpenSpaceSet : ScriptableObject
{
    public int seed = 1;
    [Tooltip("Il primo stile che corrisponde al tipo dell'area vince.")]
    public List<OpenSpaceStyle> styles = new List<OpenSpaceStyle>();

    public int FindStyle(string typeId, float area)
    {
        for (int i = 0; i < styles.Count; i++)
        {
            OpenSpaceStyle style = styles[i];
            if (style != null && style.enabled && style.Matches(typeId) && area >= style.minArea) return i;
        }
        return -1;
    }
}
}
