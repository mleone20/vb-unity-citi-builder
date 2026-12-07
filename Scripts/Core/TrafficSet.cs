using System;
using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Core
{
public enum TrafficPlacement
{
    /// <summary>Veicoli in marcia sulle corsie, con code alle linee di stop degli incroci.</summary>
    DrivingLanes,
    /// <summary>Veicoli in sosta sulle corsie di parcheggio (parkingLaneWidth del profilo).</summary>
    ParkingLanes
}

/// <summary>
/// Una regola di traffico statico. Convenzione dei prefab: pivot al suolo al centro del veicolo,
/// +Z verso il muso.
/// </summary>
[Serializable]
public sealed class TrafficRule
{
    public string name = "Traffico";
    public bool enabled = true;
    [Tooltip("Varianti del veicolo (scelta casuale).")]
    public List<GameObject> prefabs = new List<GameObject>();
    [Tooltip("Dove guarda il davanti del prefab (muso, seduta...). Il City Builder usa +Z: con un altro asse il prefab viene ruotato al piazzamento.")]
    public PrefabForward forward = PrefabForward.PlusZ;
    public TrafficPlacement placement = TrafficPlacement.DrivingLanes;
    public RoadLevelMask roadLevels = RoadLevelMask.LocalStreet | RoadLevelMask.MainRoad | RoadLevelMask.Highway;

    [Header("Ingombro")]
    [Tooltip("Lunghezza del veicolo (m), usata per spaziare i veicoli.")]
    [Min(1f)] public float vehicleLength = 4.8f;
    [Tooltip("Spazio tra due veicoli in coda o in sosta (m).")]
    [Min(0f)] public float gap = 1.5f;

    [Header("In marcia")]
    [Tooltip("Veicoli ogni 100 m di corsia, fuori dalle code.")]
    [Min(0f)] public float density = 1f;
    [Tooltip("Distanza minima tra veicoli in marcia (m, oltre la lunghezza).")]
    [Min(0f)] public float movingGap = 8f;
    [Tooltip("Probabilità che una corsia in arrivo a un incrocio abbia una coda alla linea di stop.")]
    [Range(0f, 1f)] public float queueProbability = 0.5f;
    [Min(1)] public int maxQueue = 4;

    [Header("In sosta")]
    [Tooltip("Frazione dei posti occupati.")]
    [Range(0f, 1f)] public float occupancy = 0.6f;
    [Tooltip("Distanza libera dalle estremità della corsia di sosta (m).")]
    [Min(0f)] public float endClearance = 4f;

    [Header("Variazione")]
    [Min(0f)] public float lateralJitter = 0.15f;
    [Range(0f, 15f)] public float yawJitter = 2f;

    public bool MatchesLevel(RoadHierarchyLevel level)
    {
        return (roadLevels & (RoadLevelMask)(1 << (int)level)) != 0;
    }
}

/// <summary>
/// Veicoli statici sulla rete (in marcia e in sosta), piazzati sulle corsie definite dalla sezione
/// stradale dei RoadProfile. Si assegna al CityManager.
/// </summary>
[CreateAssetMenu(fileName = "TrafficSet", menuName = "City Builder/Avanzate/Traffic Set")]
public class TrafficSet : ScriptableObject
{
    public int seed = 1;
    public List<TrafficRule> rules = new List<TrafficRule>();
}
}
