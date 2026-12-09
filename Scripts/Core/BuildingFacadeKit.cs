using UnityEngine;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Core
{
/// <summary>
/// Kit di facciata: costruisce un edificio completo (muri, finestre, cornicioni, tetto) al posto della
/// geometria di <see cref="ProceduralBuildingMesher"/>, partendo dalla stessa descrizione del lotto.
/// Si assegna a una <see cref="ZoneBuildingRule"/>; le implementazioni concrete stanno fuori dal pacchetto.
/// </summary>
public abstract class BuildingFacadeKit : ScriptableObject
{
    /// <summary>
    /// Crea l'edificio come figlio di <paramref name="parent"/> con posa locale nulla, nel sistema del generatore
    /// (centro dell'impronta a terra, fronte su −Z, larghezza lungo X). Restituisce null se il kit non può costruirlo.
    /// </summary>
    /// <param name="height">Quota più alta raggiunta (per il collider).</param>
    /// <param name="vertices">Vertici dell'edificio (statistiche).</param>
    public abstract GameObject Build(ProceduralBuildingSpec spec, string name, Transform parent, out float height, out int vertices);
}
}
