using System;
using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Core
{
/// <summary>Dove una regola di arredo piazza i propri oggetti.</summary>
public enum StreetFurniturePlacement
{
    /// <summary>A intervalli regolari lungo i marciapiedi (lampioni, alberi, panchine, cestini).</summary>
    AlongSidewalk,
    /// <summary>Sugli angoli dei marciapiedi agli incroci (pali dei semafori, cartelli, idranti).</summary>
    BlockCorner,
    /// <summary>Sul cordolo della linea di stop di ogni ramo d'incrocio (semafori, stop, pali con nome via).</summary>
    JunctionApproach
}

/// <summary>Distanza laterale misurata dal cordolo, dal centro del marciapiede o dal lato edifici.</summary>
public enum StreetFurnitureLateral
{
    FromCurb,
    Center,
    FromBuildingSide
}

public enum StreetFurnitureSide
{
    Both,
    /// <summary>Entrambi i lati, sfalsati di mezzo passo.</summary>
    Staggered,
    /// <summary>Solo a sinistra del verso del segmento.</summary>
    Left,
    /// <summary>Solo a destra del verso del segmento.</summary>
    Right
}

public enum StreetFurnitureFacing
{
    /// <summary>Asse Z del prefab rivolto verso la carreggiata.</summary>
    TowardRoad,
    /// <summary>Asse Z del prefab rivolto verso l'isolato.</summary>
    TowardBlock,
    /// <summary>Asse Z del prefab parallelo alla strada.</summary>
    AlongRoad,
    /// <summary>Asse Z verso i veicoli in arrivo (solo per JunctionApproach; altrimenti come TowardRoad).</summary>
    TowardIncomingTraffic,
    Random
}

[Flags]
public enum RoadLevelMask
{
    None = 0,
    Alley = 1 << 0,
    LocalStreet = 1 << 1,
    MainRoad = 1 << 2,
    Highway = 1 << 3,
    All = Alley | LocalStreet | MainRoad | Highway
}

public enum JunctionApproachSide
{
    /// <summary>Lato del traffico in arrivo (circolazione a destra).</summary>
    Incoming,
    Outgoing,
    Both
}

/// <summary>Una regola di arredo urbano: cosa piazzare, dove e con che passo.</summary>
[Serializable]
public sealed class StreetFurnitureRule
{
    public string name = "Arredo";
    public bool enabled = true;

    [Tooltip("Prefab tra cui scegliere a caso (deterministico).")]
    public List<GameObject> prefabs = new List<GameObject>();
    [Tooltip("Dove guarda il davanti del prefab (muso, seduta...). Il City Builder usa +Z: con un altro asse il prefab viene ruotato al piazzamento.")]
    public PrefabForward forward = PrefabForward.PlusZ;

    public StreetFurniturePlacement placement = StreetFurniturePlacement.AlongSidewalk;

    [Header("Filtro strade")]
    [Tooltip("Gerarchie stradali su cui la regola è attiva.")]
    public RoadLevelMask roadLevels = RoadLevelMask.LocalStreet | RoadLevelMask.MainRoad;
    [Tooltip("Se non vuoto, la regola vale solo per questi profili (in aggiunta al filtro per gerarchia).")]
    public List<RoadProfile> onlyProfiles = new List<RoadProfile>();
    [Tooltip("Marciapiede minimo richiesto (m).")]
    [Min(0f)] public float minSidewalkWidth = 1.5f;
    [Tooltip("Numero minimo di strade nel nodo (angoli e rami d'incrocio).")]
    [Range(2, 6)] public int minNodeDegree = 3;
    [Tooltip("Se non vuoto, la regola vale solo davanti agli isolati di queste zone (es. alberi nelle zone " +
             "residenziali e non in centro). Dove il marciapiede non costeggia un isolato non piazza nulla.")]
    public List<ZoneType> onlyZones = new List<ZoneType>();
    [Tooltip("Quota dei tratti di strada (per lato) su cui la regola è attiva: 1 = tutti, 0,4 = circa 4 su 10. " +
             "La scelta vale per tutto il tratto: una strada ha i suoi alberi oppure non ne ha.")]
    [Range(0f, 1f)] public float streetShare = 1f;
    [Tooltip("Solo agli incroci di questi tipi (angoli e rami d'incrocio). Vuoto = tutti. Sui rami, con un filtro, " +
             "l'oggetto va solo sui rami che si fermano: lo stop sulla strada secondaria, il semaforo su tutti.")]
    public JunctionControlMask atJunctions = JunctionControlMask.None;

    [Header("Passo (lungo il marciapiede)")]
    [Min(1f)] public float spacing = 25f;
    [Tooltip("Variazione casuale del passo (frazione).")]
    [Range(0f, 0.5f)] public float spacingJitter = 0f;
    [Tooltip("Distanza minima dagli estremi del tratto di marciapiede (angoli).")]
    [Min(0f)] public float endClearance = 6f;
    public StreetFurnitureSide side = StreetFurnitureSide.Both;

    [Header("Posizione")]
    public StreetFurnitureLateral lateral = StreetFurnitureLateral.FromCurb;
    [Tooltip("Distanza laterale (m) dal riferimento scelto, verso l'interno del marciapiede.")]
    public float lateralOffset = 0.6f;
    [Tooltip("Spostamento lungo la strada (m): per JunctionApproach positivo = lontano dall'incrocio.")]
    public float alongOffset = 0f;
    public JunctionApproachSide approachSide = JunctionApproachSide.Incoming;

    [Header("Orientamento e scala")]
    public StreetFurnitureFacing facing = StreetFurnitureFacing.TowardRoad;
    [Range(-180f, 180f)] public float yawOffset = 0f;
    [Range(0f, 180f)] public float randomYaw = 0f;
    public Vector2 scaleRange = Vector2.one;

    [Header("Densità e spazio")]
    [Range(0f, 1f)] public float probability = 1f;
    [Tooltip("Raggio occupato: un oggetto non viene piazzato a meno di (raggio + raggio altrui) da un altro.")]
    [Min(0f)] public float clearanceRadius = 0.6f;

    public bool MatchesLevel(RoadHierarchyLevel level)
    {
        return (roadLevels & (RoadLevelMask)(1 << (int)level)) != 0;
    }
}

/// <summary>
/// Insieme di regole di arredo urbano (lampioni, semafori, alberi, panchine...)
/// piazzate lungo i marciapiedi generati dalla sezione stradale dei RoadProfile.
/// </summary>
[CreateAssetMenu(fileName = "StreetFurnitureSet", menuName = "City Builder/Avanzate/Street Furniture Set")]
public class StreetFurnitureSet : ScriptableObject
{
    public int seed = 1;
    [Tooltip("Tipo di ogni incrocio (semaforo, stop, precedenza...) per coppia di strade: decide quali regole " +
             "con il filtro 'Agli incroci' valgono in un nodo e dove si formano le code del traffico.")]
    public JunctionControlTable junctions = new JunctionControlTable();
    [Tooltip("Le regole agli incroci vengono piazzate prima di quelle lungo i marciapiedi; " +
             "a parità di tipo conta l'ordine della lista.")]
    public List<StreetFurnitureRule> rules = new List<StreetFurnitureRule>();
}
}
