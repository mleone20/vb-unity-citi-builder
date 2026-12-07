using System;
using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Streaming
{
/// <summary>Una cella di un livello: dove sta, quanto è grande il suo contenuto e quale scena caricare.</summary>
[Serializable]
public sealed class CityStreamingCell
{
    public CityStreamingLayer layer;
    public Vector2Int coord;
    /// <summary>
    /// Ingombro reale del contenuto (non solo il quadrato della cella): un tratto di strada lungo 300 m
    /// sta nella cella del suo centro ma sporge, e le distanze si misurano da qui.
    /// </summary>
    public Bounds bounds;
    public int objectCount;
    /// <summary>Scena della cella (vuota finché la cella non è cotta).</summary>
    public string scenePath;

    public string Name => CityStreamingGrid.CellName(layer, coord);
}

/// <summary>
/// Indice delle celle di una città: lo legge il caricamento in gioco per sapere quali scene esistono
/// e dove stanno. Lo scrive la cottura dello streaming nell'Editor.
/// </summary>
[CreateAssetMenu(fileName = "CityStreamingIndex", menuName = "City Builder/Avanzate/Streaming Index")]
public sealed class CityStreamingIndex : ScriptableObject
{
    [Min(CityStreamingSettings.MinCellSize)] public float cellSize = 200f;
    public List<CityStreamingCell> cells = new List<CityStreamingCell>();

    public int Count => cells != null ? cells.Count : 0;

    public CityStreamingCell Find(CityStreamingLayer layer, Vector2Int coord)
    {
        if (cells == null) return null;
        foreach (CityStreamingCell cell in cells)
            if (cell != null && cell.layer == layer && cell.coord == coord) return cell;
        return null;
    }

    /// <summary>Le celle di un livello.</summary>
    public void CollectLayer(CityStreamingLayer layer, List<CityStreamingCell> output)
    {
        if (output == null || cells == null) return;
        foreach (CityStreamingCell cell in cells)
            if (cell != null && cell.layer == layer) output.Add(cell);
    }

    /// <summary>Le celle di un livello il cui contenuto è entro la distanza dal punto (piano XZ).</summary>
    public void CollectWithin(CityStreamingLayer layer, Vector3 position, float distance, List<CityStreamingCell> output)
    {
        if (output == null || cells == null) return;
        foreach (CityStreamingCell cell in cells)
        {
            if (cell != null && cell.layer == layer && CityStreamingGrid.DistanceXZ(position, cell.bounds) <= distance)
                output.Add(cell);
        }
    }

    /// <summary>Ordina per livello e coordinate: l'asset resta uguale se il contenuto non cambia.</summary>
    public void SortCells()
    {
        if (cells == null) return;
        cells.RemoveAll(c => c == null);
        cells.Sort((a, b) =>
        {
            int c = a.layer.CompareTo(b.layer);
            if (c != 0) return c;
            c = a.coord.y.CompareTo(b.coord.y);
            return c != 0 ? c : a.coord.x.CompareTo(b.coord.x);
        });
    }
}
}
