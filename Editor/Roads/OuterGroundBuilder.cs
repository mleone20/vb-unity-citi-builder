using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;

namespace BSCCityBuilder.Editor.Roads
{
/// <summary>
/// Suolo attorno alla città (<see cref="CityOuterGroundSettings"/>): un piano con collider che copre la rete
/// e va oltre il bordo di un margine, appena sotto la strada più bassa. Diviso in celle da 100 m come gli altri
/// suoli: così la fisica non ha triangoli enormi e le celle fuori vista non si disegnano.
/// </summary>
public static class OuterGroundBuilder
{
    public const string RootName = "Generated Outer Ground";

    public static CityOuterGroundSettings SettingsFor(CityManager manager)
    {
        CityStyle style = manager != null ? manager.GetStyle() : null;
        return style != null ? style.outerGround : null;
    }

    public static bool IsActive(CityOuterGroundSettings settings) => settings != null && settings.enabled && settings.material != null;

    public sealed class Result
    {
        public int cells;
        public Rect area;
        public string message;
    }

    /// <summary>Area coperta (in XZ) e quota del suolo per la rete attuale. False se la città non ha nodi.</summary>
    public static bool TryArea(CityData data, CityOuterGroundSettings settings, out Rect area, out float y)
    {
        area = default;
        y = 0f;
        if (data == null || settings == null) return false;
        bool any = false;
        float minX = 0f, maxX = 0f, minZ = 0f, maxZ = 0f, minY = 0f;
        foreach (CityNode node in data.nodes)
        {
            if (node == null) continue;
            Vector3 p = node.position;
            if (!any) { minX = maxX = p.x; minZ = maxZ = p.z; minY = p.y; any = true; continue; }
            minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
            minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
            minY = Mathf.Min(minY, p.y);
        }
        if (!any) return false;
        float margin = Mathf.Max(0f, settings.margin);
        area = Rect.MinMaxRect(minX - margin, minZ - margin, maxX + margin, maxZ + margin);
        y = minY - Mathf.Max(0f, settings.depth);
        return true;
    }

    public static Result Rebuild(CityManager manager)
    {
        var result = new Result();
        Clear(manager);
        CityOuterGroundSettings settings = SettingsFor(manager);
        if (settings == null || !settings.enabled)
        {
            result.message = "Suolo esterno: spento nello stile, saltato";
            return result;
        }
        if (settings.material == null)
        {
            result.message = "Suolo esterno: attivo ma senza materiale (Tavolozza › Strade), saltato";
            return result;
        }
        if (!TryArea(manager.GetCityData(), settings, out Rect area, out float y))
        {
            result.message = "Suolo esterno: la città non ha strade, saltato";
            return result;
        }

        // Una griglia allineata alle celle: ogni quadrato cade in una sola cella, senza tagli.
        float cell = CellMeshBuilder.DefaultCellSize;
        float tile = Mathf.Max(0.1f, settings.tileSize);
        var builder = new CellMeshBuilder(cell);
        var quad = new int[] { 0, 2, 1, 1, 2, 3 };
        for (float x0 = Mathf.Floor(area.xMin / cell) * cell; x0 < area.xMax; x0 += cell)
        {
            for (float z0 = Mathf.Floor(area.yMin / cell) * cell; z0 < area.yMax; z0 += cell)
            {
                float ax = Mathf.Max(x0, area.xMin), bx = Mathf.Min(x0 + cell, area.xMax);
                float az = Mathf.Max(z0, area.yMin), bz = Mathf.Min(z0 + cell, area.yMax);
                if (bx - ax < 0.01f || bz - az < 0.01f) continue;
                var vertices = new List<Vector3>
                {
                    new Vector3(ax, y, az), new Vector3(bx, y, az), new Vector3(ax, y, bz), new Vector3(bx, y, bz)
                };
                var uvs = new List<Vector2>(4);
                foreach (Vector3 v in vertices) uvs.Add(new Vector2(v.x, v.z) / tile);
                builder.Add(vertices, uvs, quad);
            }
        }

        var root = new GameObject(RootName);
        root.transform.SetParent(manager.transform, false);
        CityGeneratedUndo.RegisterCreated(root, "Generate Outer Ground");
        result.cells = builder.Emit("SuoloEsterno_" + settings.material.name, settings.material, root.transform, true,
            "Generate Outer Ground", true);
        result.area = area;
        result.message = $"Suolo esterno: {area.width:0} × {area.height:0} m in {result.cells} celle";
        return result;
    }

    public static bool Clear(CityManager manager)
    {
        if (manager == null) return false;
        Transform existing = manager.transform.Find(RootName);
        if (existing == null) return false;
        CityGeneratedUndo.Destroy(existing.gameObject);
        return true;
    }
}
}
