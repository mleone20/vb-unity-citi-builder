using UnityEngine;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Generation
{
/// <summary>
/// Suddivide l'area edificabile del blocco in particelle (strisce parallele alla
/// strada, poi tagli perpendicolari) e sceglie per ognuna il prefab che ci entra.
/// I pezzi interni senza accesso alla strada diventano cortili.
/// </summary>
[CreateAssetMenu(fileName = "SubdivisionLayout", menuName = "City Builder/Avanzate/Layout Operations/Subdivision")]
public class SubdivisionBlockLayoutOperation : BlockLayoutOperation
{
    public CityLotSubdivisionSettings settings = new CityLotSubdivisionSettings();

    [Tooltip("Aggiunge un'area riservata per ogni pezzo interno senza accesso alla strada.")]
    public bool markInteriorAreas = true;
    public string interiorTypeId = "courtyard";

    [Tooltip("Aggiunge un'area riservata per le particelle in cui non entra nessun prefab.")]
    public bool markVacantParcels = true;
    public string vacantTypeId = "vacant";

    public override void Execute(BlockLayoutOperationContext context)
    {
        CityLotSubdivider.Apply(
            context, settings,
            markInteriorAreas ? interiorTypeId : null,
            markVacantParcels ? vacantTypeId : null);
    }
}
}
