using System;
using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Core
{
/// <summary>Un pezzo del kit con il suo peso nella scelta casuale.</summary>
[Serializable]
public sealed class ModularPiece
{
    public GameObject prefab;
    [Min(0f)] public float weight = 1f;
    [Tooltip("Moduli occupati in larghezza (facciate, piano terra, ingressi, parapetti). 2 = largo due moduli.")]
    [Min(1)] public int modules = 1;
    [Tooltip("Piani occupati in altezza (solo facciate dei piani superiori). 2 = alto due piani.")]
    [Min(1)] public int floors = 1;

    public int Modules => Mathf.Max(1, modules);
    public int Floors => Mathf.Max(1, floors);
}

/// <summary>Arretramento della sagoma oltre una certa quota (grattacieli "a gradoni").</summary>
[Serializable]
public sealed class ModularSetback
{
    [Tooltip("Quota (m) oltre la quale si applica l'arretramento.")]
    [Min(0f)] public float aboveHeight = 40f;
    [Tooltip("Moduli rientrati su ogni lato rispetto alla base.")]
    [Min(0)] public int insetModules = 1;
}

/// <summary>
/// Uno stile di edificio del kit: pezzi di facciata, piano terra, coronamento e tetto.
/// <para>
/// Convenzione dei prefab (larghezza = <see cref="ModularBuildingKit.moduleWidth"/>):
/// facciate, piano terra, ingressi e parapetti hanno il pivot in basso al centro della faccia
/// esterna, l'asse +Z verso l'esterno dell'edificio e la larghezza lungo X. Un pezzo può occupare più
/// moduli in larghezza e (le facciate) più piani in altezza: vedi <see cref="ModularPiece.modules"/>. Le tegole del tetto
/// hanno il pivot al centro della cella; gli oggetti sul tetto hanno il pivot alla base.
/// </para>
/// </summary>
[Serializable]
public sealed class ModularBuildingStyle
{
    public string name = "Stile";
    [Min(0f)] public float weight = 1f;
    [Tooltip("Altezze obiettivo (m) per cui lo stile è adatto.")]
    public Vector2 heightRange = new Vector2(0f, 1000f);
    [Min(1)] public int minFloors = 2;
    [Min(1)] public int maxFloors = 60;

    [Header("Piano terra")]
    [Tooltip("Moduli del piano terra (vetrine, portici). Vuoto = facciata normale.")]
    public List<ModularPiece> groundFloor = new List<ModularPiece>();
    [Tooltip("Ingresso: un modulo al centro del fronte su strada.")]
    public List<ModularPiece> entrances = new List<ModularPiece>();

    [Header("Piani superiori")]
    public List<ModularPiece> facade = new List<ModularPiece>();
    [Tooltip("Probabilità che una colonna usi un modulo diverso da quello principale dell'edificio.")]
    [Range(0f, 1f)] public float facadeVariation = 0.15f;

    [Header("Coronamento e tetto")]
    [Tooltip("Parapetti lungo il bordo di ogni tetto (anche le terrazze dei gradoni).")]
    public List<ModularPiece> parapets = new List<ModularPiece>();
    [Tooltip("Copertura di una cella del tetto.")]
    public List<ModularPiece> roofTiles = new List<ModularPiece>();
    [Tooltip("Oggetti sul tetto (condizionatori, serbatoi, antenne).")]
    public List<ModularPiece> roofProps = new List<ModularPiece>();
    [Range(0f, 1f)] public float roofPropDensity = 0.2f;

    [Header("Sagoma")]
    public List<ModularSetback> setbacks = new List<ModularSetback>();
}

/// <summary>
/// Kit di edifici modulari: dato un lotto e un'altezza obiettivo, l'edificio viene
/// composto impilando moduli di facciata su una griglia regolare (vedi
/// <see cref="BSCCityBuilder.Generation.ModularBuildingPlanner"/>). Si assegna a uno ZoneType.
/// </summary>
[CreateAssetMenu(fileName = "ModularBuildingKit", menuName = "City Builder/Avanzate/Modular Building Kit")]
public class ModularBuildingKit : ScriptableObject
{
    [Header("Griglia")]
    [Tooltip("Larghezza di un modulo di facciata (m).")]
    [Min(0.5f)] public float moduleWidth = 4f;
    [Min(1f)] public float groundFloorHeight = 4.5f;
    [Min(1f)] public float floorHeight = 3.5f;

    [Header("Lotti")]
    [Tooltip("Moduli sul fronte: minimo e massimo (un lotto più stretto del minimo resta libero).")]
    [Min(1)] public int minFrontModules = 2;
    [Min(1)] public int maxFrontModules = 8;
    [Tooltip("Moduli in profondità: minimo e massimo.")]
    [Min(1)] public int minDepthModules = 2;
    [Min(1)] public int maxDepthModules = 6;

    [Header("Proporzioni")]
    [Tooltip("Altezza massima rispetto al lato corto dell'impronta (7 = alta al più 7 volte la larghezza). " +
             "Evita torri ad ago sui lotti stretti; 0 = nessun limite.")]
    [Min(0f)] public float maxSlenderness = 7f;

    [Header("Output")]
    [Tooltip("Unisce le mesh dei pezzi per materiale: pochi oggetti per edificio (consigliato).")]
    public bool combineMeshes = true;

    public List<ModularBuildingStyle> styles = new List<ModularBuildingStyle>();
}
}
