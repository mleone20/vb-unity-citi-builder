using UnityEngine;

namespace BSCCityBuilder.Streaming
{
/// <summary>
/// Griglia delle celle di streaming, allineata al mondo (cella 0,0 da (0,0) a (size,size) in XZ),
/// come le celle di CellMeshBuilder: con un lato multiplo di 100 le mesh già divise ci stanno intere.
/// </summary>
public static class CityStreamingGrid
{
    public static Vector2Int CellOf(Vector3 position, float cellSize)
    {
        float size = Mathf.Max(CityStreamingSettings.MinCellSize, cellSize);
        return new Vector2Int(Mathf.FloorToInt(position.x / size), Mathf.FloorToInt(position.z / size));
    }

    /// <summary>Rettangolo della cella nel piano XZ (x = X del mondo, y = Z del mondo).</summary>
    public static Rect CellRect(Vector2Int cell, float cellSize)
    {
        float size = Mathf.Max(CityStreamingSettings.MinCellSize, cellSize);
        return new Rect(cell.x * size, cell.y * size, size, size);
    }

    /// <summary>Distanza orizzontale (XZ) da un punto a un ingombro; 0 se il punto ci sta sopra.</summary>
    public static float DistanceXZ(Vector3 position, Bounds bounds)
    {
        float dx = Mathf.Max(0f, Mathf.Max(bounds.min.x - position.x, position.x - bounds.max.x));
        float dz = Mathf.Max(0f, Mathf.Max(bounds.min.z - position.z, position.z - bounds.max.z));
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>Nome stabile di una cella, usato anche per le scene: "Buildings_3_-6".</summary>
    public static string CellName(CityStreamingLayer layer, Vector2Int cell)
    {
        return layer + "_" + cell.x + "_" + cell.y;
    }
}
}
