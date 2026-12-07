using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Generation
{
/// <summary>
/// Piano inclinato di un isolato, adattato (minimi quadrati) alle quote dei suoi vertici, cioè dei nodi
/// stradali che lo circondano. Lo usano tutto ciò che sta dentro l'isolato: suolo degli isolati, suolo e
/// oggetti degli spazi aperti, lotti (e quindi edifici) e spianamento del terreno, così coincidono tra loro
/// anche in pendenza.
/// </summary>
public struct CityBlockPlane
{
    /// <summary>Pendenza massima accettata (m/m): oltre, il piano viene ridotto a questa pendenza.</summary>
    public const float MaxSlope = 0.25f;

    public float centerX, centerZ;
    /// <summary>Quota al centro (x, z).</summary>
    public float y;
    public float slopeX, slopeZ;

    public static CityBlockPlane Flat(float y) => new CityBlockPlane { y = y };

    public float HeightAt(float x, float z) => y + slopeX * (x - centerX) + slopeZ * (z - centerZ);

    public float HeightAt(Vector2 p) => HeightAt(p.x, p.y);

    public float HeightAt(Vector3 p) => HeightAt(p.x, p.z);

    /// <summary>Lo stesso piano spostato in verticale.</summary>
    public CityBlockPlane Offset(float dy)
    {
        CityBlockPlane plane = this;
        plane.y += dy;
        return plane;
    }

    /// <summary>Piano ai minimi quadrati sui punti; piano orizzontale alla media se i punti sono allineati.</summary>
    public static CityBlockPlane Fit(IList<Vector3> points)
    {
        if (points == null || points.Count == 0) return Flat(0f);
        int n = points.Count;
        double mx = 0, mz = 0, my = 0;
        for (int i = 0; i < n; i++)
        {
            mx += points[i].x;
            mz += points[i].z;
            my += points[i].y;
        }
        mx /= n;
        mz /= n;
        my /= n;
        var plane = new CityBlockPlane { centerX = (float)mx, centerZ = (float)mz, y = (float)my };
        if (n < 3) return plane;

        double xx = 0, xz = 0, zz = 0, xy = 0, zy = 0;
        for (int i = 0; i < n; i++)
        {
            double dx = points[i].x - mx, dz = points[i].z - mz, dy = points[i].y - my;
            xx += dx * dx;
            xz += dx * dz;
            zz += dz * dz;
            xy += dx * dy;
            zy += dz * dy;
        }
        double det = xx * zz - xz * xz;
        if (det <= 1e-6 * System.Math.Max(1.0, xx * zz)) return plane;
        plane.slopeX = (float)((xy * zz - zy * xz) / det);
        plane.slopeZ = (float)((zy * xx - xy * xz) / det);

        float slope = Mathf.Sqrt(plane.slopeX * plane.slopeX + plane.slopeZ * plane.slopeZ);
        if (slope > MaxSlope)
        {
            float k = MaxSlope / slope;
            plane.slopeX *= k;
            plane.slopeZ *= k;
        }
        return plane;
    }

    /// <summary>Piano dell'isolato (sui vertici; in mancanza, sull'area edificabile).</summary>
    public static CityBlockPlane ForBlock(CityBlock block)
    {
        if (block == null) return Flat(0f);
        if (block.vertices != null && block.vertices.Count >= 3) return Fit(block.vertices);
        if (block.buildableVertices != null && block.buildableVertices.Count > 0) return Fit(block.buildableVertices);
        return Flat(block.GetCenter().y);
    }

    /// <summary>
    /// Porta lotti (vertici, parcella, centro dell'edificio) sul piano del loro isolato.
    /// Restituisce il numero di lotti spostati.
    /// </summary>
    public static int AlignLots(CityData data)
    {
        if (data == null || data.blocks == null || data.lots == null) return 0;
        var planes = new Dictionary<int, CityBlockPlane>();
        foreach (CityBlock block in data.blocks)
        {
            if (block != null) planes[block.id] = ForBlock(block);
        }

        int moved = 0;
        foreach (CityLot lot in data.lots)
        {
            if (lot == null || !planes.TryGetValue(lot.blockID, out CityBlockPlane plane)) continue;
            Vector3 center = lot.buildingCenter;
            float target = plane.HeightAt(center);
            if (Mathf.Abs(target - center.y) <= 0.001f) continue;
            center.y = target;
            lot.buildingCenter = center;
            Snap(lot.vertices, plane);
            Snap(lot.parcelVertices, plane);
            moved++;
        }
        return moved;
    }

    private static void Snap(List<Vector3> points, CityBlockPlane plane)
    {
        if (points == null) return;
        for (int i = 0; i < points.Count; i++)
        {
            Vector3 p = points[i];
            p.y = plane.HeightAt(p);
            points[i] = p;
        }
    }
}
}
