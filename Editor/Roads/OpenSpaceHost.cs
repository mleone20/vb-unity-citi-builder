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
            // Variante dei lotti e variante degli spazi aperti cambiano parco, cortili e oggetti dell'isolato.
            int blockSeed = key.x * 73856093 ^ key.y * 19349663 ^ block.seedOffset * 83492791 ^ block.openSpaceVariant * 45989;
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
                        label = "Blocco " + block.id + " " + layoutArea.typeId + " " + i,
                        blockId = block.id,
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
                    label = "Blocco " + block.id + " " + OpenSpaceStyle.BlockTypeId,
                    blockId = block.id,
                    obstacles = obstacles,
                    skipGround = filled
                });
            }
        }
        return areas;
    }

    /// <summary>Resoconto per area dell'ultima costruzione (o anteprima) di ogni città, per lo Studio.</summary>
    private static readonly Dictionary<CityManager, List<OpenSpaceAreaReport>> LastReports =
        new Dictionary<CityManager, List<OpenSpaceAreaReport>>();

    /// <summary>
    /// Cosa farebbe la costruzione in ogni area (stile, layout, moduli, motivi di ciò che manca), senza creare
    /// oggetti. Usa l'ultimo calcolo se c'è, salvo <paramref name="refresh"/>.
    /// </summary>
    public static List<OpenSpaceAreaReport> Reports(CityManager manager, bool refresh)
    {
        if (manager == null) return new List<OpenSpaceAreaReport>();
        if (!refresh && LastReports.TryGetValue(manager, out List<OpenSpaceAreaReport> cached)) return cached;
        OpenSpaceSet set = manager.GetOpenSpaceSet();
        CityData data = manager.GetCityData();
        var reports = new List<OpenSpaceAreaReport>();
        if (set != null && data != null)
        {
            List<OpenSpaceArea> areas = CollectAreas(data, set, BlockGroundBuilder.SettingsFor(manager));
            reports = OpenSpacePlanner.Plan(areas, set.styles, set.seed, PrefabFootprint).reports;
        }
        LastReports[manager] = reports;
        return reports;
    }

    private static readonly Dictionary<GameObject, Rect> FootprintCache = new Dictionary<GameObject, Rect>();

    /// <summary>
    /// Ingombro in pianta di un prefab dalle sue mesh: X e Z attorno al pivot, con la rotazione e la scala
    /// del prefab (come viene piazzato). Rettangolo vuoto se il prefab non ha mesh.
    /// </summary>
    public static Rect PrefabFootprint(GameObject prefab)
    {
        if (prefab == null) return default;
        if (FootprintCache.TryGetValue(prefab, out Rect cached)) return cached;
        Transform root = prefab.transform;
        Matrix4x4 placed = Matrix4x4.TRS(Vector3.zero, root.rotation, root.localScale) * root.worldToLocalMatrix;
        bool any = false;
        Vector2 min = Vector2.zero, max = Vector2.zero;
        foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = filter.sharedMesh;
            if (mesh == null) continue;
            Matrix4x4 toPlaced = placed * filter.transform.localToWorldMatrix;
            Bounds b = mesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 p = toPlaced.MultiplyPoint3x4(corner);
                var q = new Vector2(p.x, p.z);
                if (!any) { min = max = q; any = true; }
                else { min = Vector2.Min(min, q); max = Vector2.Max(max, q); }
            }
        }
        Rect rect = any ? Rect.MinMaxRect(min.x, min.y, max.x, max.y) : default;
        FootprintCache[prefab] = rect;
        return rect;
    }

    public static Result Build(CityManager manager)
    {
        // I prefab possono essere cambiati dall'ultima volta: ingombri ricalcolati a ogni costruzione.
        FootprintCache.Clear();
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
        OpenSpacePlan plan = OpenSpacePlanner.Plan(areas, set.styles, set.seed, PrefabFootprint);
        LastReports[manager] = plan.reports;
        result.areas = plan.areasFilled;
        result.areasWithoutStyle = plan.areasWithoutStyle;
        if (areas.Count == 0)
            result.messages.Add("Nessuna area aperta: genera i lotti (cortili, lotti liberi, zone parco) o aggiungi uno stile 'block'.");

        Clear(manager);
        var root = new GameObject(OutputRootName);
        root.transform.SetParent(manager.transform, false);
        CityGeneratedUndo.RegisterCreated(root, "Generate Open Space");

        BuildSurfaces(plan, set, areas, root.transform, result);
        BuildItems(plan, set, root.transform, result);
        return result;
    }

    /// <summary>
    /// Una mesh per area e materiale: ogni oggetto copre solo la sua area (cortile, parco, suolo del blocco),
    /// non pezzi di aree diverse raccolti in una cella.
    /// </summary>
    private static void BuildSurfaces(OpenSpacePlan plan, OpenSpaceSet set, List<OpenSpaceArea> areas,
        Transform root, Result result)
    {
        var groups = new Dictionary<(int area, Material material), List<OpenSpaceSurface>>();
        var order = new List<(int area, Material material)>();
        var uvScales = new Dictionary<Material, float>();
        foreach (OpenSpaceSurface surface in plan.surfaces)
        {
            OpenSpaceStyle style = set.styles[surface.styleIndex];
            Material material = surface.kind == OpenSpaceSurfaceKind.Path ? style.pathMaterial : style.groundMaterial;
            if (material == null) continue;
            var key = (surface.areaIndex, material);
            if (!groups.TryGetValue(key, out List<OpenSpaceSurface> list))
            {
                groups[key] = list = new List<OpenSpaceSurface>();
                order.Add(key);
            }
            if (!uvScales.ContainsKey(material)) uvScales[material] = Mathf.Max(0.1f, style.uvScale);
            list.Add(surface);
        }
        if (groups.Count == 0) return;

        var surfaces = new GameObject("Suolo");
        surfaces.transform.SetParent(root, false);
        foreach ((int area, Material material) key in order)
        {
            float uvScale = uvScales[key.material];
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            foreach (OpenSpaceSurface surface in groups[key])
            {
                int first = vertices.Count;
                foreach (Vector3 v in surface.vertices)
                {
                    vertices.Add(v);
                    uvs.Add(new Vector2(v.x, v.z) / uvScale);
                }
                foreach (int index in surface.triangles) triangles.Add(first + index);
            }
            if (triangles.Count < 3) continue;

            OpenSpaceArea area = key.area >= 0 && key.area < areas.Count ? areas[key.area] : null;
            string label = area != null && !string.IsNullOrWhiteSpace(area.label) ? area.label : "Area " + key.area;
            string name = "OpenSpace_" + key.material.name + " - " + label;
            var mesh = new Mesh
            {
                name = name,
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

            var go = new GameObject(name);
            // Vertici in coordinate mondo: l'oggetto resta nell'origine del mondo (come le celle di prima).
            go.transform.SetParent(surfaces.transform, true);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = key.material;
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            // Superfici sottili: possono essere nascoste dagli edifici, non nascondono nulla.
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.OccludeeStatic);
            CityGeneratedUndo.RegisterCreated(go, "Generate Open Space");
            result.meshes++;
        }
    }

    private static void BuildItems(OpenSpacePlan plan, OpenSpaceSet set, Transform root, Result result)
    {
        var groups = new Dictionary<string, Transform>();
        foreach (OpenSpaceItem item in plan.items)
        {
            OpenSpaceStyle style = set.styles[item.styleIndex];
            OpenSpaceLayout layout = item.layoutIndex >= 0 && item.layoutIndex < style.layouts.Count ? style.layouts[item.layoutIndex] : null;
            List<GameObject> list;
            string groupName;
            switch (item.role)
            {
                case OpenSpaceItemRole.Centerpiece:
                    list = layout != null && layout.centerpieces.Count > 0 ? layout.centerpieces : style.centerpieces;
                    groupName = "Centro"; break;
                case OpenSpaceItemRole.Module:
                {
                    OpenSpaceModule module = layout != null && item.moduleIndex < layout.modules.Count ? layout.modules[item.moduleIndex] : null;
                    list = module != null ? module.prefabs : new List<GameObject>();
                    groupName = "Moduli";
                    break;
                }
                case OpenSpaceItemRole.WholePark:
                    list = layout != null ? layout.wholeParks : new List<GameObject>();
                    groupName = "Parchi fatti a mano"; break;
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
