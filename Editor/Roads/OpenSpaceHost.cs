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
    /// <param name="blockGround">
    /// Suolo degli isolati generato con le strade: gli isolati che lo ricevono non hanno un secondo suolo
    /// 'block', e le aree al loro interno (cortili, lotti liberi) stanno sopra di esso.
    /// </param>
    public static List<OpenSpaceArea> CollectAreas(CityData data, OpenSpaceSet set,
        CityBlockGroundSettings blockGround = null)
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
            bool filled = BlockGroundBuilder.Fills(blockGround, block);
            // Tutto l'isolato segue lo stesso piano inclinato di lotti, edifici e terreno spianato.
            CityBlockPlane plane = filled ? BlockGroundBuilder.GroundPlane(blockGround, block) : CityBlockPlane.ForBlock(block);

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
                        y = plane.y,
                        plane = plane,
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
                    polygon = BlockGroundPolygon(data, block),
                    y = plane.y,
                    plane = plane,
                    seed = blockSeed,
                    obstacles = obstacles,
                    skipGround = filled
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

        List<OpenSpaceArea> areas = CollectAreas(data, set, BlockGroundBuilder.SettingsFor(manager));
        OpenSpacePlan plan = OpenSpacePlanner.Plan(areas, set.styles, set.seed);
        result.areas = plan.areasFilled;
        result.areasWithoutStyle = plan.areasWithoutStyle;
        if (areas.Count == 0)
            result.messages.Add("Nessuna area aperta: genera i lotti (cortili, lotti liberi, zone parco) o aggiungi uno stile 'block'.");

        Clear(manager);
        var root = new GameObject(OutputRootName);
        root.transform.SetParent(manager.transform, false);
        CityGeneratedUndo.RegisterCreated(root, "Generate Open Space");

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
        // A celle, come strade e suolo degli isolati: culling, e ogni pezzo sta in una cella di streaming.
        foreach (KeyValuePair<Material, List<OpenSpaceSurface>> group in groups)
        {
            float uvScale = uvScales[group.Key];
            var builder = new CellMeshBuilder();
            var uvs = new List<Vector2>();
            foreach (OpenSpaceSurface surface in group.Value)
            {
                uvs.Clear();
                foreach (Vector3 v in surface.vertices) uvs.Add(new Vector2(v.x, v.z) / uvScale);
                builder.Add(surface.vertices, uvs, surface.triangles);
            }
            result.meshes += builder.Emit("OpenSpace_" + group.Key.name, group.Key, surfaces.transform, true,
                "Generate Open Space", true);
        }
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
            CityGeneratedUndo.RecordPrefabInstance(spawned);
            result.items++;
        }
    }

    private static string StyleName(OpenSpaceStyle style, int index)
    {
        return string.IsNullOrWhiteSpace(style.name) ? "Stile " + index : style.name;
    }

    /// <summary>Sovrapposizione (m) del suolo dell'isolato sotto il marciapiede: nessuna fessura visibile.</summary>
    public const float BlockGroundSidewalkOverlap = 0.15f;

    /// <summary>
    /// Suolo dell'isolato: arriva fino al marciapiede (senza il margine di sicurezza dei lotti) e ci passa
    /// un poco sotto. Ricade sull'area edificabile se il poligono non è calcolabile.
    /// </summary>
    public static List<Vector2> BlockGroundPolygon(CityData data, CityBlock block)
    {
        if (block.vertices != null && block.vertices.Count >= 3)
        {
            float[] clearances = CityLotGenerator.GetEdgeRoadClearances(data, block.vertices, 0f);
            for (int i = 0; i < clearances.Length; i++)
                clearances[i] = Mathf.Max(0f, clearances[i] - BlockGroundSidewalkOverlap);
            List<Vector3> ground = CityBlockInset.Inset(block.vertices, clearances);
            if (ground != null && ground.Count >= 3) return CityPolygon2D.ToXZ(ground);
        }
        return CityPolygon2D.ToXZ(block.buildableVertices);
    }

    public static bool Clear(CityManager manager)
    {
        if (manager == null) return false;
        Transform existing = manager.transform.Find(OutputRootName);
        if (existing == null) return false;
        CityGeneratedUndo.Destroy(existing.gameObject);
        return true;
    }
}
}
