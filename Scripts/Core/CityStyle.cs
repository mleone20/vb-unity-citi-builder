using System;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Rendering;

namespace BSCCityBuilder.Core
{
/// <summary>Quale tipo di strada usano i generatori procedurali per ogni ruolo della rete.</summary>
[Serializable]
public sealed class CityStyleRoadRoles
{
    [Tooltip("Autostrade e assi veloci.")]
    public RoadProfile highway;
    [Tooltip("Strade principali (griglia principale, arterie).")]
    public RoadProfile mainRoad;
    [Tooltip("Strade locali di quartiere.")]
    public RoadProfile localStreet;
    [Tooltip("Strade locali nell'altra direzione della griglia (es. avenue). Vuoto = strada locale.")]
    public RoadProfile localAvenue;
    [Tooltip("Vicoli e strade di servizio.")]
    public RoadProfile alley;

    public RoadProfile For(RoadHierarchyLevel level)
    {
        switch (level)
        {
            case RoadHierarchyLevel.Highway: return highway != null ? highway : mainRoad;
            case RoadHierarchyLevel.MainRoad: return mainRoad != null ? mainRoad : localStreet;
            case RoadHierarchyLevel.Alley: return alley != null ? alley : localStreet;
            default: return localStreet != null ? localStreet : mainRoad;
        }
    }
}

/// <summary>Fascia di distanza dal centro → zona.</summary>
[Serializable]
public sealed class CityZoneBand
{
    public string label = "Fascia";
    [Tooltip("Limite esterno della fascia, in % del raggio della città.")]
    [Range(0f, 100f)] public float maxRadiusPercent = 100f;
    public ZoneType zone;
}

/// <summary>
/// Regole con cui lo stile assegna le zone agli isolati: valgono sia per le città disegnate a mano
/// sia per quelle generate.
/// </summary>
[Serializable]
public sealed class CityZoningRules
{
    [Tooltip("Assegna automaticamente le zone durante 'Costruisci città'. Disattivato = solo zone dipinte a mano.")]
    public bool enabled = true;

    [Tooltip("Fasce dal centro al bordo della città, ordinate per raggio crescente.")]
    public List<CityZoneBand> bands = new List<CityZoneBand>();
    [Tooltip("Variazione casuale dei confini delle fasce (punti % del raggio).")]
    [Range(0f, 20f)] public float noisePercent = 5f;

    [Header("Arterie")]
    [Tooltip("Gli isolati sulle strade principali tendono a zone più centrali (punti % del raggio).")]
    [Range(0f, 20f)] public float arterialPullPercent = 8f;
    [Tooltip("Zona per gli isolati affacciati su strade principali o autostrade. Vuota = nessuna.")]
    public ZoneType arterialZone;
    [Range(0f, 1f)] public float arterialMinInfluence = 0.75f;
    [Range(0f, 100f)] public float arterialMaxRadiusPercent = 70f;

    [Header("Parchi")]
    [Tooltip("Zona di spazio aperto per gli isolati-parco. Vuota = nessun parco.")]
    public ZoneType parkZone;
    [Range(0f, 0.5f)] public float parkBlockShare = 0.05f;
    [Min(0f)] public float parkMinBlockArea = 2000f;
    [Tooltip("0 = nessun limite.")]
    [Min(0f)] public float parkMaxBlockArea = 0f;
    [Tooltip("Parchi garantiti: se l'estrazione ne dà meno, si aggiungono gli isolati adatti più vicini all'estrazione. " +
             "Utile nelle città piccole, dove la quota da sola può non dare nessun parco.")]
    [Min(0)] public int parkMinCount = 1;

    [Header("Vicinato")]
    [Range(0, 5)] public int smoothingIterations = 1;
    [Range(0.5f, 1f)] public float smoothingThreshold = 0.6f;
    public List<ZoneConflictRule> conflictRules = new List<ZoneConflictRule>();

    public ZoneType ZoneForPercent(float percent)
    {
        CityZoneBand best = null, outermost = null;
        foreach (CityZoneBand band in bands)
        {
            if (band == null) continue;
            if (percent <= band.maxRadiusPercent && (best == null || band.maxRadiusPercent < best.maxRadiusPercent)) best = band;
            if (outermost == null || band.maxRadiusPercent > outermost.maxRadiusPercent) outermost = band;
        }
        return (best ?? outermost)?.zone;
    }
}

/// <summary>
/// Suolo degli isolati: una superficie in tiling che riempie l'isolato fino al marciapiede, così gli
/// edifici e i lotti non restano sospesi sul vuoto.
/// </summary>
[Serializable]
public class CityBlockGroundSettings
{
    [Tooltip("Genera il suolo degli isolati insieme a marciapiedi e cordoli.")]
    public bool enabled;
    [Tooltip("Materiale in tiling (terra, mattoni, lastricato...).")]
    public Material material;
    [Tooltip("Metri coperti da una ripetizione della texture.")]
    [Min(0.1f)] public float tileSize = 2f;
    [Tooltip("Quota del suolo sopra la strada: appena sotto il piano del marciapiede.")]
    [Range(0f, 0.5f)] public float height = 0.14f;
    [Tooltip("Riempi anche gli isolati-parco (di solito hanno il suolo dei parchi).")]
    public bool includeOpenSpaceBlocks;
}

/// <summary>
/// Suolo attorno alla città: un piano con collider sotto tutta la rete e oltre il bordo, così la città non finisce
/// nel vuoto e chi cammina non cade fuori dalle strade.
/// </summary>
[Serializable]
public class CityOuterGroundSettings
{
    [Tooltip("Genera il suolo attorno alla città durante 'Costruisci città'.")]
    public bool enabled;
    [Tooltip("Materiale in tiling (prato, terra...).")]
    public Material material;
    [Tooltip("Quanto il suolo va oltre le strade più esterne (m).")]
    [Min(0f)] public float margin = 200f;
    [Tooltip("Metri coperti da una ripetizione della texture.")]
    [Min(0.1f)] public float tileSize = 4f;
    [Tooltip("Quanto il suolo sta sotto la strada più bassa (m): sotto strade e isolati, senza sovrapporsi.")]
    [Range(0f, 1f)] public float depth = 0.06f;
}

/// <summary>
/// Come si costruiscono le mesh delle strade: motore (City Builder o GeNa) e impostazioni GeNa,
/// compresi i profili GeNa per ogni tipo di strada. Nello stile, così cambiando stile cambia anche
/// l'aspetto delle carreggiate.
/// </summary>
[Serializable]
public class CityRoadMeshStyle
{
    public const string DefaultEngineId = "bsc.default-road-mesh";

    [Tooltip("Impostazioni presenti: se falso lo stile non le ha ancora (stili creati prima) e vengono " +
             "copiate dalla città che lo usa.")]
    public bool defined;
    [Tooltip("Motore che genera carreggiate e incroci.")]
    public string engineId = DefaultEngineId;
    public GeNaRoadMeshSettings geNa = new GeNaRoadMeshSettings();
}

/// <summary>
/// Stile di una città: tutto ciò che ne decide l'aspetto e le regole, in un unico asset.
/// Tipi di strada (con la sezione stradale), zone (con i loro edifici), regole di zoning,
/// arredo urbano, spazi aperti e traffico. La geometria (strade disegnate o generate) sta nel
/// CityData; lo stile si può riusare tra città e duplicare per creare nuovi preset.
/// <para>È anche la palette della città: dove serve una <see cref="CityPalette"/> si usa lo stile.</para>
/// </summary>
[CreateAssetMenu(fileName = "CityStyle", menuName = "City Builder/Stile città", order = 0)]
public class CityStyle : CityPalette
{
    [TextArea(2, 5)] public string description;

    [Tooltip("Tipi di strada usati dai generatori procedurali per ogni ruolo della rete.")]
    public CityStyleRoadRoles roadRoles = new CityStyleRoadRoles();

    public CityZoningRules zoning = new CityZoningRules();

    [Tooltip("Suolo che riempie gli isolati fino al marciapiede, generato con le strade.")]
    public CityBlockGroundSettings blockGround = new CityBlockGroundSettings();
    [Tooltip("Suolo con collider sotto e attorno alla città.")]
    public CityOuterGroundSettings outerGround = new CityOuterGroundSettings();

    [Tooltip("Motore e impostazioni delle mesh stradali.")]
    // Senza 'defined' gli stili salvati prima di questa sezione la leggerebbero come già impostata.
    public CityRoadMeshStyle roadMeshes = new CityRoadMeshStyle();

    [Tooltip("Materiale dell'isola centrale delle rotonde che non ne hanno uno proprio.")]
    public Material roundaboutIslandMaterial;

    [Header("Dettagli")]
    public StreetFurnitureSet streetFurniture;
    public OpenSpaceSet openSpace;
    public TrafficSet traffic;

    [Header("Edifici")]
    [Tooltip("Regole degli edifici per zona: geometria procedurale, kit modulari e prefab interi. " +
             "Vuoto = generazione storica dei lotti.")]
    public CityBuildingRules buildingRules;

    /// <summary>Tipo di strada per un ruolo: quello assegnato, altrimenti il primo tipo con quel livello.</summary>
    public RoadProfile RoadFor(RoadHierarchyLevel level)
    {
        RoadProfile assigned = roadRoles != null ? roadRoles.For(level) : null;
        if (assigned != null) return assigned;
        foreach (RoadProfile profile in RoadProfiles)
            if (profile != null && profile.hierarchyLevel == level) return profile;
        return DefaultRoadProfile;
    }

#if UNITY_EDITOR
    public void RemoveZoneType(ZoneType zone) => RemoveZoneTypeInternal(zone);
    public void RemoveRoadProfile(RoadProfile profile) => RemoveRoadProfileInternal(profile);
#endif
}
}
