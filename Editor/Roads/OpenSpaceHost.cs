using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;

namespace BSCCityBuilder.Editor.Roads
{
/// <summary>
/// Riempie gli spazi aperti della città (aree tipizzate dei blocchi: parchi, cortili, lotti liberi,
/// e il suolo degli isolati con lo stile <c>block</c>) secondo l'<see cref="OpenSpaceSet"/>
/// assegnato al CityManager.
/// </summary>
public static class OpenSpaceHost
{
    public const string OutputRootName = "Generated Open Space";
    private const int MaxVerticesPerMesh = 250000;

    public sealed class Result
    {
        public int areas;
        public int areasWithoutStyle;
        public int items;
        public int missingPrefab;
        public int meshes;
        public readonly List<string> messages = new List<string>();

        public string ToMultilineString()
        {
            var text = new StringBuilder();
            text.Append("Spazi aperti: ").Append(areas).Append(" aree, ").Append(items).Append(" oggetti, ")
                .Append(meshes).Append(" mesh");
            if (areasWithoutStyle > 0) text.Append(", ").Append(areasWithoutStyle).Append(" aree senza stile");
            if (missingPrefab > 0) text.Append(", ").Append(missingPrefab).Append(" senza prefab");
            foreach (string message in messages) text.Append('\n').Append(message);
            return text.ToString();
        }
    }

    /// <summary>Aree aperte della città: aree tipizzate dei blocchi e, se uno stile lo chiede, il suolo degli isolati.</summary>
    public static List<OpenSpaceArea> CollectAreas(CityData data, OpenSpaceSet set)
    {
        var areas = new List<OpenSpaceArea>();
        if (data == null || set == null) return areas;
        bool fillBlocks = OpenSpacePlanner.FindStyle(set.styles, OpenSpaceStyle.BlockTypeId, float.MaxValue) >= 0;

        var lotsByBlock = new Dictionary<int, List<List<Vector2>>>();
        foreach (CityLot lot in data.lots)
        {
            if (lot == null || lot.vertices == null || lot.vertices.Count < 3) continue;
            if (!lotsByBlock.TryGetValue(lot.blockID, out List<List<Vector2>> list))
                lotsByBlock[lot.blockID] = list = new List<List<Vector2>>();
            list.Add(CityPolygon2D.ToXZ(lot.vertices));
        }

        foreach (CityBlock block in data.blocks)
        {
            if (block == null) continue;
            Vector2Int key = block.GetStableKey();
            int blockSeed = key.x * 73856093 ^ key.y * 19349663;
            lotsByBlock.TryGetValue(block.id, out List<List<Vector2>> lots);

            var typed = new List<List<Vector2>>();
            if (block.generatedLayoutAreas != null)
            {
                for (int i = 0; i < block.generatedLayoutAreas.Count; i++)
                {
                    CityBlockLayoutArea layoutArea = block.generatedLayoutAreas[i];
                    if (layoutArea == null || layoutArea.vertices == null || layoutArea.vertices.Count < 3) continue;
                    List<Vector2> polygon = CityPolygon2D.ToXZ(layoutArea.vertices);
                    typed.Add(polygon);
                    areas.Add(new OpenSpaceArea
                    {
                        typeId = layoutArea.typeId,
                        polygon = polygon,
                        y = AverageY(layoutArea.vertices),
                        seed = blockSeed * 31 + i,
                        obstacles = lots != null ? new List<List<Vector2>>(lots) : new List<List<Vector2>>()
                    });
                }
            }

            if (fillBlocks && block.buildableVertices != null && block.buildableVertices.Count >= 3
                && (block.zoning == null || !block.zoning.IsOpenSpace))
            {
                var obstacles = new List<List<Vector2>>();
                if (lots != null) obstacles.AddRange(lots);
                obstacles.AddRange(typed);
                areas.Add(new OpenSpaceArea
                {
                    typeId = OpenSpaceStyle.BlockTypeId,
                    polygon = CityPolygon2D.ToXZ(block.buildableVertices),
                    y = AverageY(block.buildableVertices),
                    seed = blockSeed,
                    obstacles = obstacles
                });
            }
        }
        return areas;
    }

    public static Result Build(CityManager manager)
    {
        var result = new Result();
        OpenSpaceSet set = manager != null ? manager.GetOpenSpaceSet() : null;
        CityData data = manager != null ? manager.GetCityData() : null;
        if (set == null)
        {
            result.messages.Add("Nessun Open Space Set assegnato al CityManager.");
            return result;
        }
        if (data == null)
        {
            result.messages.Add("CityData non assegnato.");
            return result;
        }

        List<OpenSpaceArea> areas = CollectAreas(data, set);
        OpenSpacePlan plan = OpenSpacePlanner.Plan(areas, set.styles, set.seed);
        result.areas = plan.areasFilled;
        result.areasWithoutStyle = plan.areasWithoutStyle;
        if (areas.Count == 0)
            result.messages.Add("Nessuna area aperta: genera i lotti (cortili, lotti liberi, zone parco) o aggiungi uno stile 'block'.");

        Clear(manager);
        var root = new GameObject(OutputRootName);
        root.transform.SetParent(manager.transform, false);
        Undo.RegisterCreatedObjectUndo(root, "Generate Open Space");

        BuildSurfaces(plan, set, root.transform, result);
        BuildItems(plan, set, root.transform, result);
        return result;
    }

    private static void BuildSurfaces(OpenSpacePlan plan, OpenSpaceSet set, Transform root, Result result)
    {
        var groups = new Dictionary<Material, List<OpenSpaceSurface>>();
        var uvScales = new Dictionary<Material, float>();
        foreach (OpenSpaceSurface surface in plan.surfaces)
        {
            OpenSpaceStyle style = set.styles[surface.styleIndex];
            Material material = surface.kind == OpenSpaceSurfaceKind.Path ? style.pathMaterial : style.groundMaterial;
            if (material == null) continue;
            if (!groups.TryGetValue(material, out List<OpenSpaceSurface> list))
            {
                groups[material] = list = new List<OpenSpaceSurface>();
                uvScales[material] = Mathf.Max(0.1f, style.uvScale);
            }
            list.Add(surface);
        }
        if (groups.Count == 0) return;

        var surfaces = new GameObject("Suolo");
        surfaces.transform.SetParent(root, false);
        foreach (KeyValuePair<Material, List<OpenSpaceSurface>> group in groups)
        {
            float uvScale = uvScales[group.Key];
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            int chunk = 0;
            foreach (OpenSpaceSurface surface in group.Value)
            {
                if (vertices.Count > 0 && vertices.Count + surface.vertices.Count > MaxVerticesPerMesh)
                {
                    Emit(surfaces.transform, group.Key, chunk++, vertices, uvs, triangles, result);
                    vertices.Clear(); uvs.Clear(); triangles.Clear();
                }
                int offset = vertices.Count;
                foreach (Vector3 v in surface.vertices)
                {
                    vertices.Add(v);
                    uvs.Add(new Vector2(v.x, v.z) / uvScale);
                }
                foreach (int t in surface.triangles) triangles.Add(offset + t);
            }
            if (vertices.Count > 0) Emit(surfaces.transform, group.Key, chunk, vertices, uvs, triangles, result);
        }
    }

    private static void Emit(Transform parent, Material material, int chunk,
        List<Vector3> vertices, List<Vector2> uvs, List<int> triangles, Result result)
    {
        var mesh = new Mesh
        {
            name = "OpenSpace_" + material.name + "_" + chunk,
            indexFormat = vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        var normals = new Vector3[vertices.Count];
        for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
        mesh.normals = normals;
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        var go = new GameObject(material.name + (chunk > 0 ? " " + chunk : ""));
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        result.meshes++;
    }

    private static void BuildItems(OpenSpacePlan plan, OpenSpaceSet set, Transform root, Result result)
    {
        var groups = new Dictionary<string, Transform>();
        foreach (OpenSpaceItem item in plan.items)
        {
            OpenSpaceStyle style = set.styles[item.styleIndex];
            List<GameObject> list;
            string groupName;
            switch (item.role)
            {
                case OpenSpaceItemRole.Centerpiece:
                    list = style.centerpieces; groupName = "Centro"; break;
                case OpenSpaceItemRole.Border:
                    list = style.borderPrefabs; groupName = "Bordo"; break;
                default:
                    OpenSpaceScatter scatter = style.scatter[item.scatterIndex];
                    list = scatter.prefabs;
                    groupName = string.IsNullOrWhiteSpace(scatter.name) ? "Oggetti " + item.scatterIndex : scatter.name;
                    break;
            }
            GameObject prefab = item.prefabIndex >= 0 && item.prefabIndex < list.Count ? list[item.prefabIndex] : null;
            if (prefab == null)
            {
                result.missingPrefab++;
                continue;
            }

            string key = item.styleIndex + "/" + groupName;
            if (!groups.TryGetValue(key, out Transform group))
            {
                Transform styleRoot = root.Find(StyleName(style, item.styleIndex));
                if (styleRoot == null)
                {
                    styleRoot = new GameObject(StyleName(style, item.styleIndex)).transform;
                    styleRoot.SetParent(root, false);
                }
                group = new GameObject(groupName).transform;
                group.SetParent(styleRoot, false);
                groups[key] = group;
            }

            GameObject spawned = PrefabUtility.IsPartOfPrefabAsset(prefab)
                ? (GameObject)PrefabUtility.InstantiatePrefab(prefab, group)
                : Object.Instantiate(prefab, group);
            if (spawned == null)
            {
                result.missingPrefab++;
                continue;
            }
            spawned.transform.SetPositionAndRotation(item.position,
                Quaternion.Euler(0f, item.yaw, 0f) * prefab.transform.rotation);
            spawned.transform.localScale = prefab.transform.localScale * item.scale;
            result.items++;
        }
    }

    private static string StyleName(OpenSpaceStyle style, int index)
    {
        return string.IsNullOrWhiteSpace(style.name) ? "Stile " + index : style.name;
    }

    private static float AverageY(List<Vector3> points)
    {
        float sum = 0f;
        foreach (Vector3 p in points) sum += p.y;
        return points.Count > 0 ? sum / points.Count : 0f;
    }

    public static bool Clear(CityManager manager)
    {
        if (manager == null) return false;
        Transform existing = manager.transform.Find(OutputRootName);
        if (existing == null) return false;
        Undo.DestroyObjectImmediate(existing.gameObject);
        return true;
    }
}
}
