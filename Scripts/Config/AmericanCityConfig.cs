using UnityEngine;
using UnityEngine.Serialization;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Config
{
/// <summary>
/// Polo urbano secondario. Senza zona è un centro di quartiere (stazione,
/// piazza): attorno ad esso le fasce si comportano come vicino al centro.
/// Con una zona impone quella zona nel suo raggio (porto, polo industriale, campus).
/// </summary>
[System.Serializable]
public class ZoningPole
{
    public string label = "Polo";
    public Vector3 position;
    [Min(1f)] public float radius = 400f;

    [Tooltip("Vuota: centro di quartiere che densifica. Impostata: zona imposta attorno al polo.")]
    public ZoneType zone;

    [Tooltip("Solo centri di quartiere: fascia equivalente (in % del raggio città) al centro del polo. " +
             "0 = come il centro città, 100 = nessun effetto.")]
    [Range(0f, 100f)] public float peakPercent = 25f;

    [Tooltip("Solo poli con zona: forza dell'imposizione. 1 = tutto il raggio, 0.5 = circa metà raggio.")]
    [Range(0f, 1f)] public float strength = 0.8f;
}

/// <summary>Tracciato della rete stradale americana.</summary>
public enum AmericanRoadLayout
{
    /// <summary>Griglia regolare: autostrade radiali, griglia principale e sotto-griglia locale.</summary>
    Grid,
    /// <summary>Rete che cresce dal centro seguendo densità e terreno (CityRoadGrowth).</summary>
    Growth
}

/// <summary>
/// Rappresenta una fascia percentuale dal centro al bordo della città.
/// Gli anelli devono essere ordinati per maxRadiusPercent crescente.
/// </summary>
[System.Serializable]
public class ZoneRing
{
    [Tooltip("Nome descrittivo (es. CBD, Inner City, Suburbs).")]
    public string label = "Zone Ring";

    [Tooltip("Limite superiore della fascia, in percentuale del raggio totale della città.")]
    [FormerlySerializedAs("maxRadius")]
    [Range(0f, 100f)]
    public float maxRadiusPercent = 100f;

    [Tooltip("ZoneType da assegnare ai blocchi in questa fascia.")]
    public ZoneType zoneType;

}

/// <summary>
/// Configurazione per la generazione procedurale di una città in stile americano.
/// Usa una lista libera di ZoneRing per definire le fasce zonali per distanza:
/// aggiungi, rimuovi o modifica i ring senza limiti predefiniti.
/// </summary>
[CreateAssetMenu(fileName = "AmericanCityConfig", menuName = "City Builder/Avanzate/American City Config")]
public class AmericanCityConfig : CityConfig
{
    public override string DisplayName => "American City";
    public override float PlanarizationMergeTolerance => Mathf.Max(0.1f, mergeThreshold);
    [Header("Centro Città (P0)")]
    [Tooltip("Punto di massima densità (CBD). Tutte le distanze zonali sono misurate da qui.")]
    public Vector3 centerWorldPosition = Vector3.zero;

    [Header("Cap Generazione")]
    [Tooltip("Raggio massimo di generazione in unità world (1 u = 1 m). Default: 1500 m (diametro città: 3 km).")]
    [Min(1f)]
    public float maxGenerationRadius = 1500f;

    [Header("Tracciato stradale")]
    [Tooltip("Grid: griglia regolare. Growth: la rete cresce dal centro lungo le autostrade, " +
             "si dirama verso le zone dense e segue il terreno.")]
    public AmericanRoadLayout roadLayout = AmericanRoadLayout.Grid;

    [Tooltip("Solo Growth. Raggio, seme, rotazione, autostrade, spaziature (principale = distanza tra " +
             "diramazioni, locale = lato dell'isolato), scale centro/bordo, continuità e snap vengono dai campi della griglia.")]
    public CityRoadGrowthTuning growthTuning = new CityRoadGrowthTuning();

    [Header("Griglia Stradale")]
    [Tooltip("Spaziatura griglia principale (Major Grid) in metri, lungo l'asse X locale.")]
    [Min(50f)]
    public float majorGridSpacing = 500f;

    [Tooltip("Spaziatura della griglia principale lungo l'asse Z locale. 0 = uguale a X (celle quadrate).")]
    [Min(0f)]
    public float majorGridSpacingZ = 0f;

    [Tooltip("Rotazione globale della trama urbana. Evita che ogni città sia allineata agli assi mondo.")]
    [Range(-180f, 180f)]
    public float gridRotationDegrees = 0f;

    [Tooltip("Solo celle chiuse: la griglia principale e le strade locali usano solo le celle con tutti e quattro gli angoli " +
             "dentro il raggio. Il bordo della città è un anello chiuso, senza strade che finiscono nel vuoto. " +
             "Spento: tutti i nodi dentro il raggio, anche se le celle di bordo restano aperte.")]
    public bool onlyClosedCells = true;

    [Tooltip("Solo griglia. Toglie i tratti a fondo cieco (di solito al bordo della città, con le celle aperte): " +
             "non delimitano nessun isolato e resterebbero strade nel vuoto, con traffico e arredo. " +
             "Ripete finché non ne restano; le autostrade non vengono toccate.")]
    public bool removeDeadEndStreets = true;

    [Tooltip("Spaziatura strade locali all'interno di ogni cella della griglia principale, in metri, lungo l'asse X locale (distanza tra le strade parallele a Z).")]
    [Min(20f)]
    public float localStreetSpacing = 100f;

    [Tooltip("Spaziatura delle strade locali lungo l'asse Z locale (distanza tra le strade parallele a X). 0 = uguale a X. Valori diversi danno isolati rettangolari, come a Manhattan.")]
    [Min(0f)]
    public float localStreetSpacingZ = 0f;

    [Tooltip("Raggio massimo entro cui vengono generate strade locali (sub-griglia). 0 = disabilita.")]
    [Min(0f)]
    public float localStreetMaxRadius = 1500f;

    [Tooltip("Variazione casuale della posizione delle strade locali interne. 0 = griglia perfetta, 0.4 = fino al 40% di spostamento per strada.")]
    [Range(0f, 0.45f)]
    public float blockSizeVariation = 0.25f;

    [Tooltip("Scala della spaziatura locale nel centro. Valori minori producono isolati più densi.")]
    [Range(0.5f, 1.5f)]
    public float centerStreetSpacingScale = 0.75f;

    [Tooltip("Scala della spaziatura locale verso il margine urbano.")]
    [Range(1f, 3f)]
    public float edgeStreetSpacingScale = 1.65f;

    [Tooltip("Probabilità deterministica di mantenere una strada locale interna. Valori inferiori creano super-isolati.")]
    [Range(0.35f, 1f)]
    public float localStreetContinuity = 0.9f;

    [Tooltip("Seme per la variazione casuale dei blocchi (stesso seme = stessa città).")]
    public int randomSeed = 42;

    [Tooltip("Numero di autostrade radiali complete (ogni autostrada genera 2 bracci opposti dal centro).")]
    [Range(0, 4)]
    public int highwayCount = 2;

    [Tooltip("Distanza soglia (m) entro cui due nodi vengono uniti per evitare duplicati.")]
    [Min(0.1f)]
    public float mergeThreshold = 2f;  

    [Tooltip("Raggio di snapping: due endpoint entro questa distanza vengono uniti in un nodo condiviso.")]
    [Min(0.5f)]
    public float snapRadius = 8f;


    [Header("Vicoli (Alley)")]
    [Tooltip("Abilita la generazione di vicoli al centro di ogni blocco (modalità Grid e alley-pass finale in Branching).")]
    public bool alleyEnabled = true;

    [Tooltip("Profilo stradale per i vicoli. Usa tipicamente 'Vicolo' (larghezza 5 m).")]
    public RoadProfile alleyProfile;

    [Tooltip("Posizione del vicolo come frazione della profondità del blocco. 0.5 = centro esatto.")]
    [Range(0.3f, 0.7f)]
    public float alleyPositionFraction = 0.5f;

    [Tooltip("Raggio massimo entro cui vengono generati i vicoli (m). 0 = disabilita.")]
    [Min(0f)]
    public float alleyMaxRadius = 1500f;

    [Header("Zone Rings (fascia distanza → zona)")]
    [Tooltip("Fasce zonali ordinate per percentuale crescente (0–100% del raggio città). L'ultimo ring cattura le distanze superiori.")]
    public List<ZoneRing> zoneRings = new List<ZoneRing>();

    [Header("Mapping Road Profiles")]
    [Tooltip("Profilo stradale per le autostrade radiali.")]
    public RoadProfile highwayProfile;

    [Tooltip("Profilo stradale per la griglia principale (Major Grid).")]
    public RoadProfile majorGridProfile;

    [Tooltip("Profilo stradale per le strade locali all'interno delle celle.")]
    public RoadProfile localStreetProfile;

    [Tooltip("Profilo delle strade locali parallele all'asse Z locale (le 'avenue'). Vuoto = localStreetProfile.")]
    public RoadProfile localAvenueProfile;

    [Header("Zoning procedurale")]
    [Tooltip("Variazione deterministica delle fasce zonali, espressa in punti percentuali del raggio.")]
    [Range(0f, 20f)]
    public float zoningNoisePercent = 5f;

    [Tooltip("Attrazione verso zone più centrali per blocchi serviti da strade principali o autostrade.")]
    [Range(0f, 20f)]
    public float arterialZoningPullPercent = 8f;

    [Header("Zoning: poli e vicinato")]
    [Tooltip("Centri di quartiere e poli con zona imposta (stazione, porto, polo industriale...).")]
    public List<ZoningPole> zoningPoles = new List<ZoningPole>();

    [Tooltip("Zona per gli isolati affacciati su strade principali o autostrade (es. commerciale). Vuota = disattivato.")]
    public ZoneType arterialZone;

    [Tooltip("Vicinanza minima all'arteria (0–1) per usare la zona di arteria.")]
    [Range(0f, 1f)] public float arterialZoneMinInfluence = 0.75f;

    [Tooltip("Distanza massima dal centro (in % del raggio) entro cui si applica la zona di arteria.")]
    [Range(0f, 100f)] public float arterialZoneMaxRadiusPercent = 70f;

    [Header("Zoning: parchi")]
    [Tooltip("Zona di spazio aperto (ZoneType con Open Space Type Id, es. \"park\") per gli isolati-parco. Vuota = nessun parco.")]
    public ZoneType parkZone;
    [Tooltip("Quota di isolati trasformati in parco, sparsi nella città.")]
    [Range(0f, 0.5f)] public float parkBlockShare = 0.05f;
    [Tooltip("Area minima e massima (m²) di un isolato-parco. Massimo 0 = nessun limite.")]
    [Min(0f)] public float parkMinBlockArea = 2000f;
    [Min(0f)] public float parkMaxBlockArea = 0f;

    [Tooltip("Passate di smussatura: un isolato prende la zona prevalente dei vicini. 0 = disattivata.")]
    [Range(0, 5)] public int zoningSmoothingIterations = 1;

    [Tooltip("Quota di perimetro condiviso che la zona dei vicini deve occupare per imporsi.")]
    [Range(0.5f, 1f)] public float zoningSmoothingThreshold = 0.6f;

    [Tooltip("Coppie di zone che non devono confinare e la zona sostitutiva.")]
    public List<ZoneConflictRule> zoneConflictRules = new List<ZoneConflictRule>();

    // ========== HELPERS ==========

    /// <summary>
    /// Centri di densità della città: il centro e i centri di quartiere
    /// (poli senza zona). Usati da zoning, altezze e rete a crescita.
    /// </summary>
    /// <summary>Lato della cella principale lungo X locale.</summary>
    public float MajorSpacingX => Mathf.Max(50f, majorGridSpacing);
    /// <summary>Lato della cella principale lungo Z locale.</summary>
    public float MajorSpacingZ => majorGridSpacingZ > 0f ? Mathf.Max(50f, majorGridSpacingZ) : MajorSpacingX;
    /// <summary>Distanza tra le strade locali parallele a Z.</summary>
    public float LocalSpacingX => Mathf.Max(20f, localStreetSpacing);
    /// <summary>Distanza tra le strade locali parallele a X.</summary>
    public float LocalSpacingZ => localStreetSpacingZ > 0f ? Mathf.Max(20f, localStreetSpacingZ) : LocalSpacingX;

    public List<CityDensityCenter> BuildDensityCenters()
    {
        var centers = new List<CityDensityCenter>
        {
            new CityDensityCenter
            {
                label = "Centro",
                position = centerWorldPosition,
                radius = Mathf.Max(1f, maxGenerationRadius),
                peak01 = 0f
            }
        };
        if (zoningPoles == null) return centers;
        for (int p = 0; p < zoningPoles.Count; p++)
        {
            ZoningPole pole = zoningPoles[p];
            if (pole == null || pole.zone != null) continue;
            centers.Add(new CityDensityCenter
            {
                label = pole.label,
                position = pole.position,
                radius = Mathf.Max(1f, pole.radius),
                peak01 = pole.peakPercent / 100f
            });
        }
        return centers;
    }

    /// <summary>Parametri della rete a crescita ricavati da questa config.</summary>
    public CityRoadGrowthSettings CreateGrowthSettings()
    {
        return new CityRoadGrowthSettings
        {
            center = centerWorldPosition,
            radius = Mathf.Max(10f, maxGenerationRadius),
            seed = randomSeed,
            rotationDegrees = gridRotationDegrees,
            highwayCount = Mathf.Clamp(highwayCount, 0, 4),
            majorBranchInterval = Mathf.Max(50f, majorGridSpacing),
            blockLength = Mathf.Max(20f, localStreetSpacing),
            centerBlockScale = centerStreetSpacingScale,
            edgeBlockScale = edgeStreetSpacingScale,
            localContinuity = localStreetContinuity,
            snapRadius = Mathf.Max(snapRadius, localStreetSpacing * 0.2f),
            tuning = growthTuning ?? new CityRoadGrowthTuning()
        };
    }

    /// <summary>
    /// Restituisce il ZoneType del ring corrispondente alla distanza da P0.
    /// </summary>
    public ZoneType GetZoneTypeForDistance(float distance)
    {
        return GetRingForDistance(distance)?.zoneType;
    }

    /// <summary>
    /// Restituisce il ZoneRing corrispondente alla distanza data.
    /// Converte la distanza in percentuale del raggio della città e cerca la
    /// soglia minima che la contiene.
    /// </summary>
    public ZoneRing GetRingForDistance(float distance)
    {
        if (zoneRings == null || zoneRings.Count == 0) return null;

        float distancePercent = Mathf.Max(0f, distance) / Mathf.Max(1f, maxGenerationRadius) * 100f;
        ZoneRing best = null;
        float bestMax = float.MaxValue;

        foreach (ZoneRing ring in zoneRings)
        {
            if (ring == null) continue;
            if (distancePercent <= ring.maxRadiusPercent && ring.maxRadiusPercent < bestMax)
            {
                bestMax = ring.maxRadiusPercent;
                best = ring;
            }
        }

        if (best != null) return best;

        // Oltre tutti i ring: usa il ring con il raggio massimo
        ZoneRing outermost = null;
        float largestMax = -1f;
        foreach (ZoneRing ring in zoneRings)
        {
            if (ring != null && ring.maxRadiusPercent > largestMax)
            {
                largestMax = ring.maxRadiusPercent;
                outermost = ring;
            }
        }
        return outermost;
    }

    /// <summary>
    /// Ripristina un preset americano compatto (diametro 3 km) con 5 fasce.
    /// I ZoneType devono essere collegati manualmente nella UI.
    /// </summary>
    public void ResetToAmericanDefaults()
    {
        maxGenerationRadius       = 1500f;
        mergeThreshold            = 3f;
        majorGridSpacing          = 500f;
        gridRotationDegrees       = 0f;
        localStreetSpacing        = 100f;
        localStreetMaxRadius      = 1500f;
        blockSizeVariation        = 0.08f;
        centerStreetSpacingScale  = 0.75f;
        edgeStreetSpacingScale    = 1.65f;
        localStreetContinuity     = 0.9f;
        randomSeed                = 42;
        highwayCount              = 2;
        alleyEnabled              = true;
        alleyPositionFraction     = 0.5f;
        alleyMaxRadius            = 1500f;
        snapRadius                = 12f;
        zoningNoisePercent        = 5f;
        arterialZoningPullPercent = 8f;
        zoneRings = new List<ZoneRing>
        {
            new ZoneRing { label = "CBD (Downtown)",    maxRadiusPercent = 15f },
            new ZoneRing { label = "Inner City",        maxRadiusPercent = 35f },
            new ZoneRing { label = "Urban Residential", maxRadiusPercent = 60f },
            new ZoneRing { label = "Suburbs",           maxRadiusPercent = 82f },
            new ZoneRing { label = "Exurbs",            maxRadiusPercent = 100f },
        };
    }

    /// <summary>
    /// Preset valori consigliati per una città di gioco con blocchi americani realistici.
    /// Raggio 2400 m, superblocchi da 1 miglio (1600 m), blocchi locali 100×200 m, vicoli centrali.  
    /// I ZoneType devono essere collegati manualmente o via Setup Default Zone Types.
    /// </summary>
    public void ResetToGameDefaults()
    {
        maxGenerationRadius       = 2400f;
        mergeThreshold            = 3f;
        majorGridSpacing          = 1600f;
        gridRotationDegrees       = 0f;
        localStreetSpacing        = 100f;
        localStreetMaxRadius      = 2400f;
        blockSizeVariation        = 0.05f;
        centerStreetSpacingScale  = 0.7f;
        edgeStreetSpacingScale    = 1.8f;
        localStreetContinuity     = 0.88f;
        randomSeed                = 42;
        highwayCount              = 2;
        alleyEnabled              = true;
        alleyPositionFraction     = 0.5f;
        alleyMaxRadius            = 2400f; 
        snapRadius                = 20f; 
        zoningNoisePercent        = 6f;
        arterialZoningPullPercent = 9f;
        zoneRings = new List<ZoneRing>
        {
            new ZoneRing { label = "CBD",         maxRadiusPercent = 16.67f },
            new ZoneRing { label = "Inner City",  maxRadiusPercent = 33.33f },
            new ZoneRing { label = "Residential", maxRadiusPercent = 66.67f },
            new ZoneRing { label = "Suburban",    maxRadiusPercent = 100f },
        };
    }

    /// <summary>
    /// Preset "Manhattan": griglia ortogonale con isolati rettangolari ~160×107 m
    /// (avenue lungo Z ogni ~160 m, strade trasversali lungo X ogni ~107 m), nessun vicolo,
    /// nessuna autostrada radiale, spaziatura uniforme dal centro al bordo.
    /// I profili stradali vanno collegati a parte (vedi CityBuilderMenu.ApplyManhattanPreset).
    /// </summary>
    public void ResetToManhattanDefaults()
    {
        maxGenerationRadius       = 1200f;
        mergeThreshold            = 3f;
        majorGridSpacing          = 480f;
        majorGridSpacingZ         = 535f;
        gridRotationDegrees       = 0f;
        localStreetSpacing        = 160f;
        localStreetSpacingZ       = 107f;
        localStreetMaxRadius      = 1200f;
        blockSizeVariation        = 0.03f;
        centerStreetSpacingScale  = 1f;
        edgeStreetSpacingScale    = 1f;
        localStreetContinuity     = 1f;
        randomSeed                = 42;
        highwayCount              = 0;
        roadLayout                = AmericanRoadLayout.Grid;
        alleyEnabled              = false;
        alleyPositionFraction     = 0.5f;
        alleyMaxRadius            = 0f;
        snapRadius                = 8f;
        zoningNoisePercent        = 5f;
        arterialZoningPullPercent = 8f;
        zoneRings = new List<ZoneRing>
        {
            new ZoneRing { label = "CBD (Downtown)",    maxRadiusPercent = 15f },
            new ZoneRing { label = "Inner City",        maxRadiusPercent = 35f },
            new ZoneRing { label = "Urban Residential", maxRadiusPercent = 60f },
            new ZoneRing { label = "Suburbs",           maxRadiusPercent = 82f },
            new ZoneRing { label = "Exurbs",            maxRadiusPercent = 100f },
        };
    }

    protected override void OnValidate()
    {
        base.OnValidate();
        maxGenerationRadius = Mathf.Max(1f, maxGenerationRadius);

        // I campi aggiunti dopo le prime versioni vengono deserializzati a zero
        // nei vecchi asset. Zero non e' un valore valido per questi parametri:
        // ripristina quindi i nuovi default senza alterare valori gia' scelti.
        if (centerStreetSpacingScale <= 0f) centerStreetSpacingScale = 0.75f;
        if (edgeStreetSpacingScale <= 0f) edgeStreetSpacingScale = 1.65f;
        if (localStreetContinuity <= 0f) localStreetContinuity = 0.9f;

        gridRotationDegrees = Mathf.Clamp(gridRotationDegrees, -180f, 180f);
        centerStreetSpacingScale = Mathf.Clamp(centerStreetSpacingScale, 0.5f, 1.5f);
        edgeStreetSpacingScale = Mathf.Clamp(edgeStreetSpacingScale, 1f, 3f);
        localStreetContinuity = Mathf.Clamp(localStreetContinuity, 0.35f, 1f);
        zoningNoisePercent = Mathf.Clamp(zoningNoisePercent, 0f, 20f);
        arterialZoningPullPercent = Mathf.Clamp(arterialZoningPullPercent, 0f, 20f);

        if (zoneRings == null) return;
        foreach (ZoneRing ring in zoneRings)
        {
            if (ring == null) continue;

            // I vecchi asset serializzavano la soglia in metri. Valori > 100
            // sono quindi convertiti una sola volta nella nuova scala percentuale.
            if (ring.maxRadiusPercent > 100f)
            {
                ring.maxRadiusPercent = ring.maxRadiusPercent / maxGenerationRadius * 100f;
            }
            ring.maxRadiusPercent = Mathf.Clamp(ring.maxRadiusPercent, 0f, 100f);
        }
    }

}

}
