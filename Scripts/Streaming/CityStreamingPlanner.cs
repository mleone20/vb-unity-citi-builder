using System;
using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Streaming
{
public enum CityStreamingCellState
{
    Unloaded,
    Loading,
    Loaded,
    Unloading
}

/// <summary>Una cella da caricare, con la sua priorità (più bassa = prima).</summary>
public struct CityStreamingRequest
{
    public CityStreamingCell cell;
    public float score;
}

/// <summary>
/// Decide quali celle caricare e scaricare per un punto seguito, senza toccare le scene: lo usa
/// <see cref="CityStreamer"/> e si prova senza Play mode.
/// <list type="bullet">
/// <item>Una cella si carica quando il punto è entro la distanza di carico del suo livello (misurata
/// dall'ingombro del contenuto) e si scarica solo oltre la distanza di scarico: nel mezzo resta com'è.</item>
/// <item>I livelli "sempre caricati" si caricano subito e non si scaricano.</item>
/// <item>Prima le celle più vicine; a parità di distanza quelle davanti alla camera.</item>
/// </list>
/// </summary>
public static class CityStreamingPlanner
{
    /// <summary>Quanto conta stare davanti: una cella davanti pesa come una a distanza ridotta di questa frazione.</summary>
    public const float FacingWeight = 0.35f;

    public static void Plan(CityStreamingIndex index, CityStreamingSettings settings, Vector3 focus, Vector3 forward,
        Func<CityStreamingCell, CityStreamingCellState> stateOf, List<CityStreamingRequest> toLoad, List<CityStreamingCell> toUnload)
    {
        if (index == null || index.cells == null || stateOf == null) return;
        if (settings == null) settings = new CityStreamingSettings();
        Vector2 facing = new Vector2(forward.x, forward.z);
        if (facing.sqrMagnitude > 1e-6f) facing.Normalize();

        foreach (CityStreamingCell cell in index.cells)
        {
            if (cell == null || string.IsNullOrEmpty(cell.scenePath)) continue;
            CityStreamingLayerSettings layer = settings.Get(cell.layer);
            CityStreamingCellState state = stateOf(cell);
            float distance = CityStreamingGrid.DistanceXZ(focus, cell.bounds);

            if (state == CityStreamingCellState.Unloaded && (layer.alwaysLoaded || distance <= layer.loadDistance))
            {
                toLoad?.Add(new CityStreamingRequest
                {
                    cell = cell,
                    score = layer.alwaysLoaded ? -1f : Score(cell, focus, facing, distance)
                });
            }
            else if (state == CityStreamingCellState.Loaded && !layer.alwaysLoaded && distance > layer.unloadDistance)
            {
                toUnload?.Add(cell);
            }
        }
        toLoad?.Sort((a, b) =>
        {
            int c = a.score.CompareTo(b.score);
            return c != 0 ? c : a.cell.layer.CompareTo(b.cell.layer);
        });
    }

    /// <summary>Priorità: distanza, ridotta fino a <see cref="FacingWeight"/> per le celle davanti.</summary>
    public static float Score(CityStreamingCell cell, Vector3 focus, Vector2 facing, float distance)
    {
        if (facing.sqrMagnitude < 1e-6f || distance <= 0f) return distance;
        Vector3 center = cell.bounds.center;
        Vector2 direction = new Vector2(center.x - focus.x, center.z - focus.z);
        if (direction.sqrMagnitude < 1e-6f) return distance;
        float ahead = Mathf.Clamp01(Vector2.Dot(direction.normalized, facing));
        return distance * (1f - FacingWeight * ahead);
    }

    /// <summary>Vero quando tutte le celle entro la distanza di carico (e quelle sempre caricate) sono caricate.</summary>
    public static bool IsAreaReady(CityStreamingIndex index, CityStreamingSettings settings, Vector3 focus,
        Func<CityStreamingCell, CityStreamingCellState> stateOf)
    {
        if (index == null || index.cells == null || stateOf == null) return true;
        if (settings == null) settings = new CityStreamingSettings();
        foreach (CityStreamingCell cell in index.cells)
        {
            if (cell == null || string.IsNullOrEmpty(cell.scenePath)) continue;
            CityStreamingLayerSettings layer = settings.Get(cell.layer);
            bool wanted = layer.alwaysLoaded || CityStreamingGrid.DistanceXZ(focus, cell.bounds) <= layer.loadDistance;
            if (wanted && stateOf(cell) != CityStreamingCellState.Loaded) return false;
        }
        return true;
    }
}
}
