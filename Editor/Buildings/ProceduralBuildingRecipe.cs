using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Editor.Buildings
{
/// <summary>
/// Ricetta di un edificio disegnato con l'Editor edifici: forma e materiali per parte.
/// Si salva accanto al prefab cotto, così l'edificio si può riaprire e modificare.
/// </summary>
public sealed class ProceduralBuildingRecipe : ScriptableObject
{
    public ProceduralBuildingSpec spec = ProceduralBuildingBaker.DefaultSpec();
    public Material wall;
    public Material glass;
    public Material trim;
    public Material roof;
    public Material door;
    [Tooltip("Se assegnato, l'edificio è costruito con i pezzi del kit (contano volume, piano terra e variante).")]
    public BuildingFacadeKit facadeKit;
    public GameObject prefab;

    public Material MaterialFor(ProceduralSlot slot)
    {
        switch (slot)
        {
            case ProceduralSlot.Glass: return glass;
            case ProceduralSlot.Trim: return trim != null ? trim : wall;
            case ProceduralSlot.Roof: return roof;
            case ProceduralSlot.Door: return door != null ? door : glass;
            default: return wall;
        }
    }

    public void CopyFrom(ProceduralBuildingRecipe other)
    {
        if (other == null) return;
        spec = other.spec;
        wall = other.wall;
        glass = other.glass;
        trim = other.trim;
        roof = other.roof;
        door = other.door;
        facadeKit = other.facadeKit;
        prefab = other.prefab;
    }
}
}
