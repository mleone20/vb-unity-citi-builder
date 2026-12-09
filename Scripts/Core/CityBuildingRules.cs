using System;
using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Core
{
/// <summary>Da dove viene l'edificio di un lotto.</summary>
public enum CityBuildingSource
{
    /// <summary>Lotti generati senza regole: prefab assegnato o kit del lotto (comportamento storico).</summary>
    Auto = 0,
    /// <summary>Edificio a geometria procedurale (<see cref="BSCCityBuilder.Generation.ProceduralBuildingMesher"/>).</summary>
    Procedural = 1
}

/// <summary>Come si presenta il piano terra sul fronte su strada.</summary>
public enum ProceduralGroundFloor
{
    /// <summary>Finestre come ai piani e portone al centro del fronte.</summary>
    Entrance,
    /// <summary>Vetrine su tutto il fronte, con l'ingresso al centro e una fascia sopra.</summary>
    Shops
}

public enum ProceduralRoof
{
    /// <summary>Tetto piano con parapetto e volumi tecnici.</summary>
    Flat,
    /// <summary>A due falde, colmo lungo il lato lungo.</summary>
    Gable,
    /// <summary>A padiglione (quattro falde).</summary>
    Hip,
    /// <summary>A due falde o a padiglione, scelto per edificio.</summary>
    GableOrHip
}

/// <summary>Un kit di prefab modulari con il suo peso nella scelta.</summary>
[Serializable]
public sealed class ZoneKitWeight
{
    public ModularBuildingKit kit;
    [Min(0f)] public float weight = 1f;
}

/// <summary>Regole degli edifici di una zona: fonti, particelle, impronta, piani e aspetto.</summary>
[Serializable]
public sealed class ZoneBuildingRule
{
    public ZoneType zone;
    [Tooltip("Spento: la zona usa la generazione dei lotti storica (prefab o kit della zona).")]
    public bool enabled = true;

    [Header("Fonti (pesi)")]
    [Tooltip("Peso degli edifici a geometria procedurale (sempre disponibili).")]
    [Min(0f)] public float proceduralWeight = 1f;
    [Tooltip("Kit di prefab modulari, ognuno col suo peso. Facoltativi.")]
    public List<ZoneKitWeight> kits = new List<ZoneKitWeight>();
    [Tooltip("Peso dei prefab interi della zona (lista edifici dello ZoneType). 0 = non usati.")]
    [Min(0f)] public float prefabWeight;
    [Tooltip("Quota delle particelle che ricevono un edificio; le altre restano lotti liberi.")]
    [Range(0f, 1f)] public float occupancy = 1f;

    [Header("Particelle")]
    [Min(4f)] public float parcelWidth = 18f;
    [Min(4f)] public float parcelDepth = 25f;
    [Tooltip("Una particella più larga di parcelWidth × questo valore viene divisa.")]
    [Min(1.05f)] public float widthTolerance = 1.5f;

    [Header("Impronta")]
    [Tooltip("Arretramento dal fronte su strada (m): 0 = sul filo del marciapiede, 5 = giardino davanti.")]
    [Min(0f)] public float frontSetback;
    [Tooltip("Distacco da ogni lato della particella (m). 0 = edifici in cortina continua.")]
    [Min(0f)] public float sideGap;
    [Tooltip("Spazio minimo libero sul retro della particella (m).")]
    [Min(0f)] public float rearSetback;
    [Min(3f)] public float minWidth = 6f;
    [Min(3f)] public float minDepth = 6f;
    [Min(3f)] public float maxDepth = 20f;

    [Header("Piani")]
    [Min(1)] public int minFloors = 1;
    [Min(1)] public int maxFloors = 6;
    [Min(2f)] public float groundFloorHeight = 4f;
    [Min(2f)] public float floorHeight = 3.2f;
    [Tooltip("Passo delle finestre in facciata (m).")]
    [Min(1.5f)] public float bayWidth = 3.2f;

    [Header("Aspetto")]
    public ProceduralGroundFloor groundFloor = ProceduralGroundFloor.Entrance;
    public ProceduralRoof roof = ProceduralRoof.Flat;
    [Tooltip("Oltre questo numero di piani la sagoma rientra (torri a gradoni). 0 = nessun gradone.")]
    [Min(0)] public int setbackAboveFloors;
    [Tooltip("Rientro del gradone su ogni lato (m).")]
    [Min(0f)] public float setbackInset = 3f;
    [Tooltip("Probabilità di una pianta a L (corpo principale più un'ala bassa sul retro).")]
    [Range(0f, 1f)] public float annexChance;
    [Tooltip("Colori delle facciate di questa zona; vuoto = quelli generali delle regole.")]
    public List<Material> wallMaterials = new List<Material>();
    [Tooltip("Kit di facciata: se assegnato, gli edifici procedurali della zona sono costruiti con i suoi pezzi " +
             "(stessa impronta e stessi piani). Vuoto = geometria procedurale semplice.")]
    public BuildingFacadeKit facadeKit;

    public float TotalKitWeight
    {
        get
        {
            float total = 0f;
            if (kits != null)
                foreach (ZoneKitWeight entry in kits)
                    if (entry != null && entry.kit != null) total += Mathf.Max(0f, entry.weight);
            return total;
        }
    }

    /// <summary>Kit scelto in proporzione ai pesi (t in [0,1)); null se non ce ne sono.</summary>
    public ModularBuildingKit PickKit(float t01)
    {
        float total = TotalKitWeight;
        if (total <= 0f) return null;
        float r = Mathf.Clamp01(t01) * total;
        ModularBuildingKit last = null;
        foreach (ZoneKitWeight entry in kits)
        {
            if (entry == null || entry.kit == null || entry.weight <= 0f) continue;
            last = entry.kit;
            r -= entry.weight;
            if (r < 0f) return entry.kit;
        }
        return last;
    }

    /// <summary>Altezza in metri di un edificio con quel numero di piani.</summary>
    public float HeightFor(int floors)
    {
        floors = Mathf.Max(1, floors);
        return groundFloorHeight + (floors - 1) * floorHeight;
    }

    /// <summary>Piani per un'altezza obiettivo: 1 + round((h − piano terra) / interpiano), entro i limiti della zona.</summary>
    public int FloorsFor(float targetHeight)
    {
        int min = Mathf.Max(1, minFloors);
        int max = Mathf.Max(min, maxFloors);
        int floors = 1 + Mathf.Max(0, Mathf.RoundToInt((targetHeight - groundFloorHeight) / Mathf.Max(1f, floorHeight)));
        return Mathf.Clamp(floors, min, max);
    }
}

/// <summary>
/// Regole degli edifici di uno stile: per ogni zona dice da dove vengono gli edifici (geometria
/// procedurale, kit di prefab modulari, prefab interi), come si dividono le particelle e come
/// l'edificio occupa la particella. Si assegna a <see cref="CityStyle.buildingRules"/>.
/// </summary>
[CreateAssetMenu(fileName = "Regole edifici", menuName = "City Builder/Avanzate/Regole edifici")]
public class CityBuildingRules : ScriptableObject
{
    [Header("Finestre")]
    [Min(0.4f)] public float windowWidth = 1.4f;
    [Min(0.4f)] public float windowHeight = 1.6f;
    [Min(0f)] public float sillHeight = 0.9f;
    [Tooltip("Profondità della finestra rispetto al filo della facciata (m).")]
    [Range(0.02f, 0.6f)] public float windowDepth = 0.18f;

    [Header("Materiali")]
    [Tooltip("Facciate: ogni edificio ne sceglie uno.")]
    public List<Material> wallMaterials = new List<Material>();
    public Material glassMaterial;
    [Tooltip("Cornici, davanzali, parapetti e volumi tecnici.")]
    public Material trimMaterial;
    public Material flatRoofMaterial;
    public Material pitchedRoofMaterial;
    public Material doorMaterial;

    [Header("Zone")]
    public List<ZoneBuildingRule> zones = new List<ZoneBuildingRule>();

    /// <summary>Regola attiva della zona, oppure null.</summary>
    public ZoneBuildingRule RuleFor(ZoneType zone)
    {
        if (zone == null || zones == null) return null;
        foreach (ZoneBuildingRule rule in zones)
            if (rule != null && rule.enabled && rule.zone == zone) return rule;
        return null;
    }

    /// <summary>Materiale di facciata per un edificio (t in [0,1)): prima quelli della zona, poi quelli generali.</summary>
    public Material WallMaterialFor(ZoneBuildingRule rule, float t01)
    {
        List<Material> list = rule != null && rule.wallMaterials != null && rule.wallMaterials.Exists(m => m != null)
            ? rule.wallMaterials
            : wallMaterials;
        if (list == null) return null;
        var valid = list.FindAll(m => m != null);
        if (valid.Count == 0) return null;
        return valid[Mathf.Clamp(Mathf.FloorToInt(Mathf.Clamp01(t01) * valid.Count), 0, valid.Count - 1)];
    }
}
}
