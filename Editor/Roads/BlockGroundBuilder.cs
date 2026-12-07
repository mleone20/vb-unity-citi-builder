using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;

namespace BSCCityBuilder.Editor.Roads
{
/// <summary>
/// Suolo degli isolati (<see cref="CityBlockGroundSettings"/>): riempie ogni isolato fino al marciapiede,
/// passandoci un poco sotto, con un materiale in tiling. Generato insieme a marciapiedi e cordoli, così
/// edifici e lotti non restano sospesi sul vuoto. Diviso in celle come i marciapiedi.
/// </summary>
public static class BlockGroundBuilder
{
    public const string ObjectName = "Suolo isolati";

    public static CityBlockGroundSettings SettingsFor(CityManager manager)
    {
        CityStyle style = manager != null ? manager.GetStyle() : null;
        return style != null ? style.blockGround : null;
    }

    public static bool IsActive(CityBlockGroundSettings settings) =>
        settings != null && settings.enabled && settings.material != null;

    /// <summary>Isolati che ricevono il suolo.</summary>
    public static bool Fills(CityBlockGroundSettings settings, CityBlock block) =>
        IsActive(settings) && block != null &&
        (settings.includeOpenSpaceBlocks || block.zoning == null || !block.zoning.IsOpenSpace);

    /// <summary>Suolo di un isolato: il piano inclinato dell'isolato, alzato di <c>settings.height</c>.</summary>
    public static CityBlockPlane GroundPlane(CityBlockGroundSettings settings, CityBlock block) =>
        CityBlockPlane.ForBlock(block).Offset(settings != null ? settings.height : 0f);

    /// <summary>Quota media del suolo di un isolato.</summary>
    public static float GroundY(CityBlockGroundSettings settings, CityBlock block)
    {
        List<Vector3> points = block.vertices != null && block.vertices.Count > 0 ? block.vertices : block.buildableVertices;
        float sum = 0f;
        foreach (Vector3 p in points) sum += p.y;
        return (points.Count > 0 ? sum / points.Count : 0f) + settings.height;
    }

    /// <summary>Oggetto, figlio della città, che contiene il suolo (indipendente dalle strade).</summary>
    public const string RootName = "Generated Block Ground";

    /// <summary>
    /// Rigenera il suolo con gli isolati e le zone attuali. Va richiamato dopo le strade e dopo
    /// isolati/zone/lotti: le strade vengono generate prima degli isolati.
    /// </summary>
    public static int Rebuild(CityManager manager, List<string> messages)
    {
        if (manager == null) return 0;
        Clear(manager);
        return Build(manager, null, messages);
    }

    /// <summary>Elimina il suolo generato (anche quello delle versioni sotto "Generated Roads").</summary>
    public static void Clear(CityManager manager)
    {
        if (manager == null) return;
        var stale = new List<GameObject>();
        foreach (Transform child in manager.GetComponentsInChildren<Transform>(true))
        {
            if (child == manager.transform) continue;
            if (child.name == RootName && child.parent == manager.transform) stale.Add(child.gameObject);
            else if (child.name == ObjectName) stale.Add(child.gameObject);
        }
        foreach (GameObject go in stale)
        {
            if (go != null) CityGeneratedUndo.Destroy(go);
        }
    }

    public static int Build(CityManager manager, Transform parent, List<string> messages)
    {
        if (manager == null) return 0;
        if (parent == null) parent = manager.transform;
        CityBlockGroundSettings settings = SettingsFor(manager);
        if (settings == null || !settings.enabled || parent == null) return 0;
        if (settings.material == null)
        {
            messages?.Add("Suolo degli isolati attivo ma senza materiale: non generato.");
            return 0;
        }
        CityData data = manager.GetCityData();
        if (data == null || data.blocks == null) return 0;

        var builder = new CellMeshBuilder();
        float tile = Mathf.Max(0.1f, settings.tileSize);
        int blocks = 0;
        foreach (CityBlock block in data.blocks)
        {
            if (!Fills(settings, block)) continue;
            List<Vector2> polygon = OpenSpaceHost.BlockGroundPolygon(data, block);
            if (polygon == null || polygon.Count < 3) continue;
            List<int> triangles = OpenSpacePlanner.Triangulate(polygon);
            if (triangles == null || triangles.Count < 3) continue;
            CityBlockPlane plane = GroundPlane(settings, block);
            var vertices = new List<Vector3>(polygon.Count);
            var uvs = new List<Vector2>(polygon.Count);
            foreach (Vector2 p in polygon)
            {
                vertices.Add(new Vector3(p.x, plane.HeightAt(p), p.y));
                uvs.Add(p / tile);
            }
            builder.Add(vertices, uvs, triangles);
            blocks++;
        }
        if (builder.IsEmpty) return 0;

        var root = new GameObject(parent == manager.transform ? RootName : ObjectName);
        root.transform.SetParent(parent, false);
        CityGeneratedUndo.RegisterCreated(root, "Generate Block Ground");
        int meshes = builder.Emit("Suolo_" + settings.material.name, settings.material, root.transform, true,
            "Generate Block Ground", true);
        messages?.Add("Suolo degli isolati: " + blocks + " isolati in " + meshes + " celle.");
        return meshes;
    }
}
}
