using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Components;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Plugins;
using BSCCityBuilder.Editor.Tools;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Kit
{
/// <summary>Sezione stradale letta da una tessera già assemblata (carreggiata e marciapiede in una mesh).</summary>
public struct RoadTileMeasure
{
    public bool valid;
    public float roadWidth;
    public float sidewalkWidth;
    public float curbHeight;
    public float length;
    public int roadSubmesh;
    public int sidewalkSubmesh;

    public override string ToString() => valid
        ? $"carreggiata {roadWidth:0.##} m" + (sidewalkSubmesh >= 0 ? $", marciapiedi {sidewalkWidth:0.##} m, cordolo {curbHeight:0.##} m" : ", senza marciapiedi")
        : "non è una tessera stradale";
}

/// <summary>
/// Azioni della finestra New Kit: trasformano oggetti di una scena già assemblata (demo di un pacchetto)
/// in contenuto dello stile. I prefab originali e la scena non vengono modificati.
/// </summary>
public static class CityKitActions
{
    public const string BuildingsFolder = "Edifici";

    // ── Misure ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Misura una tessera stradale: la carreggiata è il materiale più basso, il marciapiede il più alto.
    /// La strada corre lungo l'asse in cui la carreggiata è più lunga; la sezione è l'altro asse.
    /// </summary>
    public static RoadTileMeasure MeasureRoadTile(Mesh mesh, Vector3 scale)
    {
        var result = new RoadTileMeasure { roadSubmesh = -1, sidewalkSubmesh = -1 };
        if (mesh == null || mesh.subMeshCount == 0) return result;
        scale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));

        int low = 0, high = 0;
        for (int i = 1; i < mesh.subMeshCount; i++)
        {
            if (mesh.GetSubMesh(i).bounds.max.y < mesh.GetSubMesh(low).bounds.max.y) low = i;
            if (mesh.GetSubMesh(i).bounds.max.y > mesh.GetSubMesh(high).bounds.max.y) high = i;
        }
        Bounds road = mesh.GetSubMesh(low).bounds;
        bool alongX = road.size.x * scale.x >= road.size.z * scale.z;
        float Cross(Bounds b) => alongX ? b.size.z * scale.z : b.size.x * scale.x;

        result.valid = true;
        result.roadSubmesh = low;
        result.roadWidth = Cross(road);
        result.length = alongX ? road.size.x * scale.x : road.size.z * scale.z;
        if (high != low)
        {
            Bounds all = mesh.bounds;
            result.sidewalkSubmesh = high;
            result.sidewalkWidth = Mathf.Max(0f, (Cross(all) - result.roadWidth) * 0.5f);
            result.curbHeight = Mathf.Max(0f, (mesh.GetSubMesh(high).bounds.max.y - road.max.y) * scale.y);
        }
        return result;
    }

    /// <summary>Metri coperti da una ripetizione della texture: lato del pezzo diviso per l'intervallo di UV.</summary>
    public static float MeasureTileSize(Mesh mesh, Vector3 scale, float fallback = 4f)
    {
        if (mesh == null) return fallback;
        var uvs = new List<Vector2>();
        mesh.GetUVs(0, uvs);
        if (uvs.Count == 0) return fallback;
        float minU = float.MaxValue, maxU = float.MinValue;
        foreach (Vector2 uv in uvs) { minU = Mathf.Min(minU, uv.x); maxU = Mathf.Max(maxU, uv.x); }
        float span = maxU - minU;
        if (span < 0.0001f) return fallback;
        float width = Mathf.Max(mesh.bounds.size.x * Mathf.Abs(scale.x), mesh.bounds.size.z * Mathf.Abs(scale.z));
        return Mathf.Max(0.1f, width / span);
    }

    /// <summary>Ingombro dei renderer di un oggetto (spazio mondo).</summary>
    public static bool TryGetBounds(GameObject target, out Bounds bounds)
    {
        bounds = default;
        if (target == null) return false;
        bool any = false;
        foreach (Renderer renderer in target.GetComponentsInChildren<Renderer>())
        {
            if (renderer is ParticleSystemRenderer) continue;
            if (!any) { bounds = renderer.bounds; any = true; }
            else bounds.Encapsulate(renderer.bounds);
        }
        return any;
    }

    // ── Raggruppamento dei palazzi ───────────────────────────────────────────

    /// <summary>
    /// Pezzi dello stesso palazzo, partendo da <paramref name="seed"/>: si toccano (entro <paramref name="touch"/>)
    /// e hanno la stessa altezza di colonna, cioè il punto più alto tra i pezzi che stanno sopra o sotto.
    /// Palazzi attaccati ma di altezza diversa restano separati.
    /// </summary>
    public static List<int> GroupBuildingParts(IList<Bounds> parts, int seed, float touch = 0.1f, float heightTolerance = 0.5f)
    {
        var group = new List<int>();
        if (parts == null || seed < 0 || seed >= parts.Count) return group;
        int n = parts.Count;
        var top = new float[n];
        for (int i = 0; i < n; i++)
        {
            top[i] = parts[i].max.y;
            for (int j = 0; j < n; j++)
                if (OverlapXZ(parts[i], parts[j], -0.05f)) top[i] = Mathf.Max(top[i], parts[j].max.y);
        }
        var visited = new bool[n];
        var queue = new Queue<int>();
        queue.Enqueue(seed);
        visited[seed] = true;
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            group.Add(i);
            Bounds grown = parts[i];
            grown.Expand(touch * 2f);
            for (int j = 0; j < n; j++)
            {
                if (visited[j] || !grown.Intersects(parts[j]) || Mathf.Abs(top[i] - top[j]) > heightTolerance) continue;
                visited[j] = true;
                queue.Enqueue(j);
            }
        }
        group.Sort();
        return group;
    }

    private static bool OverlapXZ(Bounds a, Bounds b, float pad) =>
        a.min.x - pad < b.max.x && b.min.x < a.max.x + pad && a.min.z - pad < b.max.z && b.min.z < a.max.z + pad;

    /// <summary>Lato minimo in pianta (m) sotto cui un edificio è probabilmente solo una parte del palazzo.</summary>
    public const float MinBuildingSide = 6f;

    /// <summary>Rapporto massimo tra lato lungo e lato corto in pianta oltre cui l'edificio è probabilmente una striscia.</summary>
    public const float MaxBuildingAspect = 5f;

    /// <summary>
    /// Avviso se l'edificio è stretto o allungato come una striscia: di solito è una parte del palazzo
    /// (una colonna di facciata più alta o più bassa del resto). Vuoto se la forma va bene.
    /// </summary>
    public static string NarrowBuildingWarning(Bounds bounds)
    {
        float shortSide = Mathf.Min(bounds.size.x, bounds.size.z);
        float longSide = Mathf.Max(bounds.size.x, bounds.size.z);
        if (shortSide < MinBuildingSide)
            return $"Largo solo {shortSide:0.#} m: probabilmente è una parte del palazzo, non tutto.";
        if (longSide > shortSide * MaxBuildingAspect)
            return $"Una striscia di {longSide:0.#} × {shortSide:0.#} m: probabilmente è una parte del palazzo, non tutto.";
        return string.Empty;
    }

    /// <summary>Gli oggetti del palazzo di <paramref name="part"/>, tra i suoi fratelli nella gerarchia.</summary>
    public static List<GameObject> ProposeBuilding(GameObject part) => ProposeBuilding(part, false);

    /// <summary>
    /// Come <see cref="ProposeBuilding(GameObject)"/>; con <paramref name="anyHeight"/> include anche i pezzi attaccati
    /// di altezza diversa (palazzi con corpi più alti o più bassi).
    /// </summary>
    public static List<GameObject> ProposeBuilding(GameObject part, bool anyHeight)
    {
        var result = new List<GameObject>();
        if (part == null) return result;
        Transform parent = part.transform.parent;
        var objects = new List<GameObject>();
        var bounds = new List<Bounds>();
        int seed = -1;
        IEnumerable<Transform> siblings = parent != null ? (IEnumerable<Transform>)ChildrenOf(parent) : RootsOf(part);
        foreach (Transform sibling in siblings)
        {
            if (!TryGetBounds(sibling.gameObject, out Bounds b)) continue;
            if (sibling.gameObject == part) seed = objects.Count;
            objects.Add(sibling.gameObject);
            bounds.Add(b);
        }
        if (seed < 0) return new List<GameObject> { part };
        foreach (int index in GroupBuildingParts(bounds, seed, 0.1f, anyHeight ? float.MaxValue : 0.5f)) result.Add(objects[index]);
        return result;
    }

    private static IEnumerable<Transform> ChildrenOf(Transform parent)
    {
        foreach (Transform child in parent) yield return child;
    }

    private static IEnumerable<Transform> RootsOf(GameObject part)
    {
        foreach (GameObject root in part.scene.GetRootGameObjects()) yield return root.transform;
    }

    /// <summary>
    /// Lato del fronte su strada: verso il bordo più vicino del contenitore (il lotto), in assi del mondo.
    /// </summary>
    public static Vector3 GuessFront(Bounds building, Bounds container)
    {
        float west = building.min.x - container.min.x, east = container.max.x - building.max.x;
        float south = building.min.z - container.min.z, north = container.max.z - building.max.z;
        float best = Mathf.Min(Mathf.Min(west, east), Mathf.Min(south, north));
        if (Mathf.Approximately(best, south)) return Vector3.back;
        if (Mathf.Approximately(best, north)) return Vector3.forward;
        if (Mathf.Approximately(best, west)) return Vector3.left;
        return Vector3.right;
    }

    // ── Edificio ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Copia i pezzi in un prefab nuovo nella cartella dello stile: pivot alla base al centro, ingresso sul lato
    /// <paramref name="front"/>, componente <see cref="CityBuilderPrefab"/> con ingombro e altezza misurati.
    /// </summary>
    public static GameObject CreateBuildingPrefab(CityStyle style, IList<GameObject> parts, string name, Vector3 front)
    {
        if (style == null || parts == null || parts.Count == 0) return null;
        Bounds bounds = default;
        bool any = false;
        foreach (GameObject part in parts)
        {
            if (!TryGetBounds(part, out Bounds b)) continue;
            if (!any) { bounds = b; any = true; }
            else bounds.Encapsulate(b);
        }
        if (!any) return null;

        var root = new GameObject(string.IsNullOrWhiteSpace(name) ? "Edificio" : name);
        try
        {
            root.transform.position = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            foreach (GameObject part in parts)
            {
                if (part == null) continue;
                GameObject copy = Object.Instantiate(part, part.transform.position, part.transform.rotation, root.transform);
                copy.name = part.name;
                copy.transform.localScale = part.transform.lossyScale;
            }

            front = front.sqrMagnitude > 0.0001f ? front.normalized : Vector3.back;
            var entrance = new GameObject("Entrance");
            entrance.transform.SetParent(root.transform, false);
            Vector3 half = bounds.extents;
            entrance.transform.localPosition = new Vector3(front.x * half.x, 0f, front.z * half.z);
            entrance.transform.localRotation = Quaternion.LookRotation(front, Vector3.up);

            var info = root.AddComponent<CityBuilderPrefab>();
            info.frontageAnchor = entrance.transform;
            info.autoComputeFromRenderers = true;
            info.RefreshGeometryMetadataInEditor(true);
            info.ResetFrontageToAutoDetectedDefault();

            string folder = CityStyleUtility.FolderOf(style) + "/" + BuildingsFolder;
            CityBuilderAssetPaths.EnsureFolder(folder);
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + CityStyleUtility.SafeName(root.name) + ".prefab");
            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    public static void AddBuildingToZone(ZoneType zone, GameObject prefab)
    {
        if (zone == null || prefab == null) return;
        Undo.RecordObject(zone, "Edificio nella zona");
        zone.TryAddPrefab(prefab);
        EditorUtility.SetDirty(zone);
        AssetDatabase.SaveAssetIfDirty(zone);
    }

    public static ZoneType CreateZone(CityStyle style, string name)
    {
        var zone = ScriptableObject.CreateInstance<ZoneType>();
        zone.displayName = string.IsNullOrWhiteSpace(name) ? "Nuova zona" : name;
        zone.zoneColor = Color.HSVToRGB(UnityEngine.Random.value, 0.5f, 0.85f);
        zone.buildingHeight = 10f;
        AssetDatabase.CreateAsset(zone, CityStyleUtility.NewAssetPath(style, typeof(ZoneType), zone.displayName));
        Undo.RecordObject(style, "Nuova zona");
        style.AddZoneType(zone);
        SaveStyle(style);
        return zone;
    }

    // ── Strade ───────────────────────────────────────────────────────────────

    /// <summary>Nuovo tipo di strada con misure e materiali della tessera.</summary>
    public static RoadProfile CreateRoadProfile(CityStyle style, string name, RoadHierarchyLevel level, RoadTileMeasure measure,
        Material road, Material sidewalk)
    {
        if (style == null || !measure.valid) return null;
        var profile = ScriptableObject.CreateInstance<RoadProfile>();
        profile.displayName = string.IsNullOrWhiteSpace(name) ? "Strada" : name;
        profile.hierarchyLevel = level;
        profile.useCrossSection = false;
        profile.roadWidth = Mathf.Max(0.5f, Round(measure.roadWidth));
        profile.sidewalkWidth = Round(measure.sidewalkWidth);
        profile.curbHeight = Mathf.Clamp(Round(measure.curbHeight), 0f, 0.5f);
        profile.meshMaterial = road;
        profile.sidewalkMaterial = sidewalk;
        profile.debugColor = Color.HSVToRGB(UnityEngine.Random.value, 0.5f, 0.9f);
        AssetDatabase.CreateAsset(profile, CityStyleUtility.NewAssetPath(style, typeof(RoadProfile), profile.displayName));
        Undo.RecordObject(style, "Nuovo tipo di strada");
        style.AddRoadProfile(profile);
        if (style.DefaultRoadProfile == null) style.SetDefaultRoadProfile(profile);
        SaveStyle(style);
        return profile;
    }

    public enum RoadMaterialRole { Carriageway, Sidewalk, Curb, Markings }

    public static void AssignRoadMaterial(RoadProfile profile, RoadMaterialRole role, Material material)
    {
        if (profile == null) return;
        Undo.RecordObject(profile, "Materiale strada");
        switch (role)
        {
            case RoadMaterialRole.Carriageway: profile.meshMaterial = material; break;
            case RoadMaterialRole.Sidewalk: profile.sidewalkMaterial = material; break;
            case RoadMaterialRole.Curb: profile.curbMaterial = material; break;
            case RoadMaterialRole.Markings: profile.markingMaterial = material; break;
        }
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssetIfDirty(profile);
    }

    public static void SetBlockGround(CityStyle style, Material material, float tileSize)
    {
        if (style == null || material == null) return;
        Undo.RecordObject(style, "Suolo degli isolati");
        CityBlockGroundSettings ground = style.blockGround ??= new CityBlockGroundSettings();
        ground.enabled = true;
        ground.material = material;
        ground.tileSize = Mathf.Max(0.1f, Round(tileSize));
        SaveStyle(style);
    }

    // ── Arredo ───────────────────────────────────────────────────────────────

    /// <summary>Prefab originale (nel pacchetto) dell'oggetto cliccato, o null se non viene da un prefab.</summary>
    public static GameObject SourcePrefab(GameObject sceneObject)
    {
        if (sceneObject == null) return null;
        GameObject root = PrefabUtility.GetNearestPrefabInstanceRoot(sceneObject);
        if (root == null) return null;
        GameObject source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(root);
        return source != null && source.transform.parent == null ? source : null;
    }

    public static StreetFurnitureSet EnsureFurnitureSet(CityStyle style)
    {
        if (style.streetFurniture != null) return style.streetFurniture;
        var set = ScriptableObject.CreateInstance<StreetFurnitureSet>();
        AssetDatabase.CreateAsset(set, CityStyleUtility.NewAssetPath(style, typeof(StreetFurnitureSet), "Arredo urbano"));
        Undo.RecordObject(style, "Arredo urbano");
        style.streetFurniture = set;
        SaveStyle(style);
        return set;
    }

    /// <summary>Aggiunge il prefab a una regola (o a una nuova, se <paramref name="ruleIndex"/> è fuori elenco).</summary>
    public static StreetFurnitureRule AddStreetProp(CityStyle style, GameObject prefab, int ruleIndex, StreetFurniturePlacement placement)
    {
        if (style == null || prefab == null) return null;
        StreetFurnitureSet set = EnsureFurnitureSet(style);
        Undo.RecordObject(set, "Prop per le strade");
        StreetFurnitureRule rule;
        if (ruleIndex >= 0 && ruleIndex < set.rules.Count)
        {
            rule = set.rules[ruleIndex];
        }
        else
        {
            rule = new StreetFurnitureRule
            {
                name = prefab.name,
                placement = placement,
                spacing = placement == StreetFurniturePlacement.AlongSidewalk ? 20f : 25f,
                lateral = StreetFurnitureLateral.FromCurb,
                lateralOffset = 0.6f,
                facing = StreetFurnitureFacing.TowardRoad
            };
            set.rules.Add(rule);
        }
        if (!rule.prefabs.Contains(prefab)) rule.prefabs.Add(prefab);
        EditorUtility.SetDirty(set);
        AssetDatabase.SaveAssetIfDirty(set);
        return rule;
    }

    // ── Utilità ──────────────────────────────────────────────────────────────

    private static float Round(float value) => Mathf.Round(value * 100f) / 100f;

    private static void SaveStyle(CityStyle style)
    {
        EditorUtility.SetDirty(style);
        AssetDatabase.SaveAssetIfDirty(style);
    }
}
}
