using System;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Generation
{
/// <summary>Quota del terreno in un punto del piano XZ.</summary>
public interface ICityTerrainSampler
{
    /// <summary>False se il punto è fuori dal terreno.</summary>
    bool TryGetHeight(float x, float z, out float height);
}

/// <summary>Campiona i Terrain Unity caricati (anche più tile affiancate).</summary>
public sealed class UnityTerrainSampler : ICityTerrainSampler
{
    private readonly Terrain[] terrains;

    public UnityTerrainSampler(Terrain[] terrains)
    {
        this.terrains = terrains ?? new Terrain[0];
    }

    public bool TryGetHeight(float x, float z, out float height)
    {
        for (int i = 0; i < terrains.Length; i++)
        {
            Terrain terrain = terrains[i];
            if (terrain == null || terrain.terrainData == null) continue;
            Vector3 origin = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            if (x < origin.x || z < origin.z || x > origin.x + size.x || z > origin.z + size.z) continue;
            height = terrain.SampleHeight(new Vector3(x, 0f, z)) + origin.y;
            return true;
        }
        height = 0f;
        return false;
    }
}

/// <summary>Terreno descritto da una funzione (test, terreni procedurali a runtime).</summary>
public sealed class FunctionTerrainSampler : ICityTerrainSampler
{
    private readonly Func<float, float, float> heightAt;
    public FunctionTerrainSampler(Func<float, float, float> heightAt) { this.heightAt = heightAt; }

    public bool TryGetHeight(float x, float z, out float height)
    {
        height = heightAt != null ? heightAt(x, z) : 0f;
        return heightAt != null;
    }
}

public enum CitySteepLotMode
{
    /// <summary>I lotti troppo ripidi vengono rimossi e l'area segnata come "steep".</summary>
    Discard,
    /// <summary>I lotti restano; la pendenza è salvata in CityLot.groundSlopeDegrees.</summary>
    Keep
}

/// <summary>
/// Misure sul terreno usate dalla generazione: pendenza lungo una strada,
/// pendenza sotto un'impronta, punti sott'acqua.
/// </summary>
public static class CityTerrain
{
    /// <summary>
    /// Sostituisce i Terrain della scena (test, terreni generati a runtime). Null = scena.
    /// </summary>
    public static ICityTerrainSampler OverrideSampler { get; set; }

    /// <summary>Terreno della scena (o l'override), indipendentemente dalle impostazioni della città.</summary>
    public static ICityTerrainSampler GetSceneSampler()
    {
        if (OverrideSampler != null) return OverrideSampler;
        Terrain[] terrains = Terrain.activeTerrains;
        return terrains != null && terrains.Length > 0 ? new UnityTerrainSampler(terrains) : null;
    }

    /// <summary>Terreno da considerare nella generazione; null se disattivato o assente.</summary>
    public static ICityTerrainSampler GetSampler(CityData data)
    {
        if (data == null || !data.terrainAwareGeneration) return null;
        return GetSceneSampler();
    }

    /// <summary>Pendenza massima (gradi) lungo il tratto a–b, campionato ogni <paramref name="step"/> metri.</summary>
    public static float MaxGradeDegrees(ICityTerrainSampler sampler, Vector3 a, Vector3 b, float step = 10f)
    {
        if (sampler == null) return 0f;
        float length = FlatDistance(a, b);
        if (length < 1e-3f) return 0f;
        int samples = Mathf.Clamp(Mathf.CeilToInt(length / Mathf.Max(1f, step)), 1, 256);
        float segmentLength = length / samples;
        float worst = 0f;
        bool hasPrevious = sampler.TryGetHeight(a.x, a.z, out float previous);
        for (int i = 1; i <= samples; i++)
        {
            Vector3 p = Vector3.Lerp(a, b, (float)i / samples);
            bool has = sampler.TryGetHeight(p.x, p.z, out float height);
            if (has && hasPrevious)
                worst = Mathf.Max(worst, Mathf.Atan2(Mathf.Abs(height - previous), segmentLength) * Mathf.Rad2Deg);
            hasPrevious = has;
            previous = height;
        }
        return worst;
    }

    public static bool IsUnderWater(CityData data, ICityTerrainSampler sampler, Vector3 point)
    {
        if (data == null || sampler == null || !data.useWaterLevel) return false;
        return sampler.TryGetHeight(point.x, point.z, out float height) && height < data.waterLevel;
    }

    /// <summary>True se un qualsiasi campione del tratto a–b è sott'acqua.</summary>
    public static bool CrossesWater(CityData data, ICityTerrainSampler sampler, Vector3 a, Vector3 b, float step = 10f)
    {
        if (data == null || sampler == null || !data.useWaterLevel) return false;
        int samples = Mathf.Clamp(Mathf.CeilToInt(FlatDistance(a, b) / Mathf.Max(1f, step)), 1, 256);
        for (int i = 0; i <= samples; i++)
            if (IsUnderWater(data, sampler, Vector3.Lerp(a, b, (float)i / samples))) return true;
        return false;
    }

    /// <summary>
    /// Pendenza del terreno sotto un poligono (gradi): il massimo dislivello tra
    /// coppie di vertici e baricentro, diviso la loro distanza orizzontale.
    /// </summary>
    public static float FootprintSlopeDegrees(ICityTerrainSampler sampler, IList<Vector3> polygon)
    {
        if (sampler == null || polygon == null || polygon.Count == 0) return 0f;
        var points = new List<Vector3>(polygon.Count + 1);
        Vector3 centre = Vector3.zero;
        for (int i = 0; i < polygon.Count; i++)
        {
            centre += polygon[i];
            points.Add(polygon[i]);
        }
        points.Add(centre / polygon.Count);

        var heights = new float[points.Count];
        var valid = new bool[points.Count];
        for (int i = 0; i < points.Count; i++)
            valid[i] = sampler.TryGetHeight(points[i].x, points[i].z, out heights[i]);

        float worst = 0f;
        for (int i = 0; i < points.Count; i++)
        for (int j = i + 1; j < points.Count; j++)
        {
            if (!valid[i] || !valid[j]) continue;
            float distance = FlatDistance(points[i], points[j]);
            if (distance < 0.5f) continue;
            worst = Mathf.Max(worst, Mathf.Atan2(Mathf.Abs(heights[i] - heights[j]), distance) * Mathf.Rad2Deg);
        }
        return worst;
    }

    /// <summary>
    /// Rimuove (o annota) i lotti su terreno troppo ripido o sott'acqua e segna
    /// le aree scartate tra le aree del blocco ("steep", "water").
    /// Restituisce il numero di lotti rimossi.
    /// </summary>
    public static int FilterLots(CityData data, CityBlock block, List<CityLot> lots)
    {
        ICityTerrainSampler sampler = GetSampler(data);
        if (sampler == null || lots == null || lots.Count == 0) return 0;

        int removed = 0;
        for (int i = lots.Count - 1; i >= 0; i--)
        {
            CityLot lot = lots[i];
            if (lot == null || lot.vertices == null || lot.vertices.Count < 3) continue;
            List<Vector3> shape = lot.parcelVertices != null && lot.parcelVertices.Count >= 3
                ? lot.parcelVertices
                : lot.vertices;

            lot.groundSlopeDegrees = FootprintSlopeDegrees(sampler, lot.vertices);
            string reason = null;
            if (IsUnderWater(data, sampler, lot.buildingCenter)) reason = "water";
            else if (data.steepLotMode == CitySteepLotMode.Discard &&
                     lot.groundSlopeDegrees > data.maxBuildableSlopeDegrees) reason = "steep";
            if (reason == null) continue;

            lots.RemoveAt(i);
            removed++;
            if (block != null)
            {
                if (block.generatedLayoutAreas == null) block.generatedLayoutAreas = new List<CityBlockLayoutArea>();
                block.generatedLayoutAreas.Add(new CityBlockLayoutArea
                {
                    typeId = reason,
                    label = reason == "water" ? "Acqua" : "Pendio " + lot.groundSlopeDegrees.ToString("F0") + "°",
                    vertices = new List<Vector3>(shape)
                });
            }
        }
        return removed;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}
}
