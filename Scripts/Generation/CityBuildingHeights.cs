using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Components;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Generation
{
/// <summary>
/// Modello delle altezze: l'altezza base della zona viene modulata da
/// vicinanza ai centri di densità, larghezza della strada di affaccio, area
/// del lotto e una piccola variazione deterministica.
/// </summary>
public static class CityBuildingHeights
{
    /// <summary>Area di riferimento (m²): lotti più grandi alzano l'altezza, più piccoli la abbassano.</summary>
    public const float ReferenceLotArea = 150f;
    private const float NoiseCell = 4f;

    public static float ComputeTarget(
        CityData data, ZoneType zone, int blockSeed, Vector3 position, float roadWidth, float lotArea)
    {
        float baseHeight = data != null ? data.GetZoneHeight(zone) : 5f;
        if (data == null || !data.variableBuildingHeights) return baseHeight;

        float centre = 1f;
        if (data.densityCenters != null && data.densityCenters.Count > 0)
        {
            float t = 1f;
            for (int i = 0; i < data.densityCenters.Count; i++)
                t = Mathf.Min(t, data.densityCenters[i].Evaluate(position));
            centre = Mathf.Lerp(data.centerHeightMultiplier, data.edgeHeightMultiplier, Mathf.SmoothStep(0f, 1f, t));
        }

        float road = 1f;
        if (roadWidth > 0f)
        {
            float reference = Mathf.Max(0.5f, data.globalRoadWidth);
            road = Mathf.Clamp(1f + data.roadWidthHeightInfluence * (roadWidth / reference - 1f),
                1f - data.roadWidthHeightInfluence * 0.5f, 1f + data.roadWidthHeightInfluence * 2f);
        }

        float area = 1f;
        if (lotArea > 0f)
        {
            area = Mathf.Clamp(1f + data.lotAreaHeightInfluence * Mathf.Log(lotArea / ReferenceLotArea, 2f),
                1f - data.lotAreaHeightInfluence, 1f + data.lotAreaHeightInfluence * 2f);
        }

        float noise = 1f + data.heightNoise * CitySeed.ValueSigned(
            blockSeed, Mathf.RoundToInt(position.x / NoiseCell), Mathf.RoundToInt(position.z / NoiseCell), 41);
        return Mathf.Max(1f, baseHeight * centre * road * area * noise);
    }

    /// <summary>
    /// Affinità (0–1) tra altezza del prefab e altezza obiettivo, su scala
    /// logaritmica: il doppio o la metà dell'obiettivo valgono circa 0,4.
    /// </summary>
    public static float HeightAffinity(float prefabHeight, float targetHeight)
    {
        if (prefabHeight <= 0f || targetHeight <= 0f) return 1f;
        float ratio = Mathf.Log(prefabHeight / targetHeight);
        const float sigma = 0.5f;
        return Mathf.Max(0.02f, Mathf.Exp(-0.5f * ratio * ratio / (sigma * sigma)));
    }
}

/// <summary>Calcolo delle altezze per i lotti di un blocco (strade lette una sola volta).</summary>
public sealed class CityHeightEvaluator
{
    private readonly CityData data;
    private readonly CityBlock block;
    private readonly float[] edgeWidths;
    private readonly int seed;

    private CityHeightEvaluator(CityData data, CityBlock block)
    {
        this.data = data;
        this.block = block;
        seed = block != null && data != null ? block.GetLayoutSeed(data.lotLayoutSeed) : 0;
        edgeWidths = block != null && block.vertices != null && block.vertices.Count >= 3
            ? CityLotGenerator.GetEdgeRoadWidths(data, block.vertices)
            : new float[0];
    }

    public static CityHeightEvaluator ForBlock(CityData data, CityBlock block) => new CityHeightEvaluator(data, block);

    public float HeightInfluence => data != null && data.variableBuildingHeights ? data.heightSelectionInfluence : 0f;

    /// <summary>Larghezza della strada del lato di blocco più vicino al punto.</summary>
    public float RoadWidthNear(Vector3 point)
    {
        if (edgeWidths.Length == 0) return 0f;
        List<Vector3> vertices = block.vertices;
        Vector2 p = new Vector2(point.x, point.z);
        float best = float.MaxValue;
        int bestEdge = 0;
        for (int i = 0; i < vertices.Count; i++)
        {
            Vector3 a = vertices[i];
            Vector3 b = vertices[(i + 1) % vertices.Count];
            float distance = CityPolygon2D.DistanceToSegment(p, new Vector2(a.x, a.z), new Vector2(b.x, b.z));
            if (distance < best)
            {
                best = distance;
                bestEdge = i;
            }
        }
        return edgeWidths[bestEdge];
    }

    /// <summary>Altezza obiettivo in un punto (area 0 = non considerata).</summary>
    public float Target(ZoneType zone, Vector3 point, float lotArea = 0f)
    {
        return CityBuildingHeights.ComputeTarget(data, zone, seed, point, RoadWidthNear(point), lotArea);
    }

    /// <summary>
    /// Imposta targetHeight e buildingHeight del lotto. La strada è quella del
    /// fronte (vertici 0 e 1); l'area è quella della particella, se presente.
    /// </summary>
    public void Apply(CityLot lot, ZoneType zone)
    {
        if (lot == null || lot.vertices == null || lot.vertices.Count < 3) return;
        Vector3 front = lot.vertices.Count >= 2 ? (lot.vertices[0] + lot.vertices[1]) * 0.5f : lot.buildingCenter;
        List<Vector3> shape = lot.parcelVertices != null && lot.parcelVertices.Count >= 3 ? lot.parcelVertices : lot.vertices;
        float area = Mathf.Abs(CityPolygon2D.SignedArea(CityPolygon2D.ToXZ(shape)));

        lot.targetHeight = CityBuildingHeights.ComputeTarget(
            data, zone, seed, lot.buildingCenter, RoadWidthNear(front), area);
        if (lot.IsModular)
            lot.targetHeight = Mathf.Min(lot.targetHeight,
                ModularBuildingPlanner.MaxHeightFor(lot.modularKit, lot.modularFrontModules, lot.modularDepthModules));
        CityBuilderPrefab meta = lot.assignedPrefab != null ? lot.assignedPrefab.GetComponent<CityBuilderPrefab>() : null;
        float prefabHeight = meta != null ? meta.GetBuildingHeight() : 0f;
        lot.buildingHeight = prefabHeight > 0f ? prefabHeight : lot.targetHeight;
    }
}
}
