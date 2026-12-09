using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Components;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Editor.Tools;

namespace BSCCityBuilder.Editor.Buildings
{
/// <summary>Cuoce una ricetta in asset: mesh, ricetta e prefab pronto per le zone.</summary>
public static class ProceduralBuildingBaker
{
    public const string DefaultFolder = "Assets/Cities/Data/Edifici/Prefab";

    public sealed class BakeResult
    {
        public GameObject prefab;
        public Mesh mesh;
        public ProceduralBuildingRecipe recipe;
        public string prefabPath;
        public string meshPath;
        public string recipePath;
    }

    public static ProceduralBuildingSpec DefaultSpec()
    {
        return new ProceduralBuildingSpec
        {
            width = 16f,
            depth = 12f,
            floors = 5,
            groundFloorHeight = 4.5f,
            floorHeight = 3.2f,
            bayWidth = 3.2f,
            windowWidth = 1.4f,
            windowHeight = 1.6f,
            sillHeight = 0.9f,
            windowDepth = 0.18f,
            groundFloor = ProceduralGroundFloor.Entrance,
            roof = ProceduralRoof.Flat,
            setbackAboveFloors = 0,
            setbackInset = 3f,
            annex = false,
            seed = 1
        };
    }

    /// <summary>GableOrHip non ha una forma propria: diventa a capanna.</summary>
    public static ProceduralBuildingSpec Resolve(ProceduralBuildingSpec spec)
    {
        if (spec.roof == ProceduralRoof.GableOrHip) spec.roof = ProceduralRoof.Gable;
        spec.floors = Mathf.Max(1, spec.floors);
        return spec;
    }

    /// <summary>Spec e materiali di partenza dalla regola di una zona (piani a metà dell'intervallo).</summary>
    public static void FillFromZone(ProceduralBuildingRecipe recipe, CityBuildingRules rules, ZoneBuildingRule rule)
    {
        if (recipe == null || rule == null) return;
        ProceduralBuildingSpec spec = recipe.spec;
        spec.floors = Mathf.Max(1, Mathf.RoundToInt((rule.minFloors + rule.maxFloors) * 0.5f));
        spec.groundFloorHeight = rule.groundFloorHeight;
        spec.floorHeight = rule.floorHeight;
        spec.bayWidth = rule.bayWidth;
        spec.groundFloor = rule.groundFloor;
        spec.roof = rule.roof == ProceduralRoof.GableOrHip ? ProceduralRoof.Hip : rule.roof;
        spec.setbackAboveFloors = rule.setbackAboveFloors;
        spec.setbackInset = rule.setbackInset;
        spec.annex = rule.annexChance >= 0.5f;
        spec.depth = Mathf.Clamp(spec.depth, rule.minDepth, rule.maxDepth);
        spec.width = Mathf.Max(rule.minWidth, Mathf.Min(spec.width, rule.parcelWidth - rule.sideGap * 2f));
        if (rules != null)
        {
            spec.windowWidth = rules.windowWidth;
            spec.windowHeight = rules.windowHeight;
            spec.sillHeight = rules.sillHeight;
            spec.windowDepth = rules.windowDepth;
            recipe.wall = rules.WallMaterialFor(rule, 0f);
        }
        recipe.spec = spec;
        recipe.facadeKit = rule.facadeKit;
        ApplyDefaultMaterials(recipe, rules, false);
    }

    /// <summary>Riempie i materiali mancanti (o tutti, con <paramref name="overwrite"/>) da quelli delle regole.</summary>
    public static void ApplyDefaultMaterials(ProceduralBuildingRecipe recipe, CityBuildingRules rules, bool overwrite)
    {
        if (recipe == null || rules == null) return;
        if (overwrite || recipe.wall == null) recipe.wall = rules.WallMaterialFor(null, 0f);
        if (overwrite || recipe.glass == null) recipe.glass = rules.glassMaterial;
        if (overwrite || recipe.trim == null) recipe.trim = rules.trimMaterial;
        if (overwrite || recipe.door == null) recipe.door = rules.doorMaterial;
        recipe.roof = DefaultRoofFor(rules, recipe.spec.roof, recipe.roof, overwrite);
    }

    /// <summary>
    /// Tetto di default per la forma: cambia solo se il materiale attuale manca o è quello di default
    /// dell'altra forma, così un materiale scelto a mano resta.
    /// </summary>
    public static Material DefaultRoofFor(CityBuildingRules rules, ProceduralRoof roof, Material current, bool overwrite = false)
    {
        if (rules == null) return current;
        Material wanted = ProceduralBuildingBuilder.RoofMaterial(rules, roof == ProceduralRoof.GableOrHip ? ProceduralRoof.Gable : roof);
        if (overwrite || current == null || current == rules.flatRoofMaterial || current == rules.pitchedRoofMaterial)
            return wanted;
        return current;
    }

    public static CityBuildingRules FindRules()
    {
        string[] guids = AssetDatabase.FindAssets("t:" + nameof(CityBuildingRules));
        for (int i = 0; i < guids.Length; i++)
        {
            var rules = AssetDatabase.LoadAssetAtPath<CityBuildingRules>(AssetDatabase.GUIDToAssetPath(guids[i]));
            if (rules != null) return rules;
        }
        return null;
    }

    /// <summary>Mesh della ricetta con i materiali per submesh (per anteprima e bake).</summary>
    public static Mesh BuildMesh(ProceduralBuildingRecipe recipe, string name, out Material[] materials, out ProceduralBuildingMeshData data)
    {
        data = ProceduralBuildingMesher.Build(Resolve(recipe.spec));
        Mesh mesh = ProceduralBuildingMesher.ToMesh(data, name, out List<ProceduralSlot> slots);
        materials = new Material[slots.Count];
        for (int i = 0; i < slots.Count; i++) materials[i] = recipe.MaterialFor(slots[i]);
        return mesh;
    }

    public static string SafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) name = "Edificio";
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }

    public static string PrefabPath(string folder, string name) => folder.TrimEnd('/') + "/" + SafeName(name) + ".prefab";

    /// <summary>
    /// Scrive <c>Nome.prefab</c>, <c>Nome_Mesh.asset</c> e <c>Nome_Ricetta.asset</c> nella cartella.
    /// Se esistono già vengono aggiornati sul posto: i riferimenti (zone, scene) restano validi.
    /// </summary>
    public static BakeResult Bake(ProceduralBuildingRecipe source, string folder, string name, out string error)
    {
        error = null;
        if (source == null) { error = "Nessuna ricetta."; return null; }
        if (string.IsNullOrEmpty(folder) || !folder.StartsWith("Assets")) { error = "La cartella deve stare sotto Assets."; return null; }
        name = SafeName(name);
        folder = folder.TrimEnd('/');
        EnsureFolder(folder);

        ProceduralBuildingSpec spec = Resolve(source.spec);
        var result = new BakeResult
        {
            meshPath = folder + "/" + name + "_Mesh.asset",
            recipePath = folder + "/" + name + "_Ricetta.asset",
            prefabPath = PrefabPath(folder, name)
        };

        // Prefab: pivot al centro dell'impronta a terra, fronte su −Z (come i lotti).
        GameObject root;
        float height, boxHeight;
        string description;
        if (UsesKit(source))
        {
            // Col kit: gerarchia del kit (moduli = sotto-asset del kit), muri salvati in Nome_Mesh.asset.
            root = BuildKitObject(source, name, false, out height, out _);
            if (root == null)
            {
                error = "Il kit di facciata non ha costruito l'edificio: controlla larghezza, profondità e pezzi del kit.";
                return null;
            }
            Transform wallsTransform = root.transform.Find(KitWallsName);
            MeshFilter walls = wallsTransform != null ? wallsTransform.GetComponent<MeshFilter>() : null;
            if (walls == null || walls.sharedMesh == null)
            {
                Object.DestroyImmediate(root);
                error = "Il kit di facciata non ha prodotto i muri dell'edificio.";
                return null;
            }
            result.mesh = StoreMesh(walls.sharedMesh, result.meshPath, name);
            walls.sharedMesh = result.mesh;
            boxHeight = height;
            description = "Edificio col kit " + source.facadeKit.name + ": ";
        }
        else
        {
            Mesh mesh = BuildMesh(source, name, out Material[] materials, out ProceduralBuildingMeshData data);
            if (data.vertices.Count == 0)
            {
                Object.DestroyImmediate(mesh);
                error = "L'edificio è vuoto: controlla larghezza e profondità.";
                return null;
            }
            result.mesh = StoreMesh(mesh, result.meshPath, name);
            root = new GameObject(name);
            root.AddComponent<MeshFilter>().sharedMesh = result.mesh;
            root.AddComponent<MeshRenderer>().sharedMaterials = materials;
            height = data.height;
            boxHeight = spec.WallHeight;
            description = "Edificio procedurale: ";
        }

        try
        {
            BoxCollider box = root.GetComponent<BoxCollider>();
            if (box == null) box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, boxHeight * 0.5f, 0f);
            box.size = new Vector3(spec.width, boxHeight, spec.depth);

            CityBuilderPrefab meta = root.AddComponent<CityBuilderPrefab>();
            var so = new SerializedObject(meta);
            so.FindProperty("footprintSize").vector2Value = new Vector2(spec.width, spec.depth);
            so.FindProperty("buildingHeightOverride").floatValue = height;
            so.FindProperty("frontageOffset").vector3Value = new Vector3(0f, 0f, -spec.depth * 0.5f);
            so.FindProperty("frontageDirection").vector3Value = Vector3.back;
            so.FindProperty("frontageDisplayHeight").floatValue = spec.groundFloorHeight;
            so.FindProperty("frontageOffsetInitialized").boolValue = true;
            so.FindProperty("frontageDirectionInitialized").boolValue = true;
            so.FindProperty("description").stringValue = description + spec.floors + " piani, " +
                                                          spec.width.ToString("0.#") + "×" + spec.depth.ToString("0.#") + " m.";
            so.ApplyModifiedPropertiesWithoutUndo();

            result.prefab = PrefabUtility.SaveAsPrefabAsset(root, result.prefabPath, out bool success);
            if (!success || result.prefab == null)
            {
                error = "Salvataggio del prefab non riuscito: " + result.prefabPath;
                return null;
            }
        }
        finally
        {
            Object.DestroyImmediate(root);
        }

        // Ricetta: per riaprire l'edificio nell'editor.
        ProceduralBuildingRecipe recipe = AssetDatabase.LoadAssetAtPath<ProceduralBuildingRecipe>(result.recipePath);
        bool newRecipe = recipe == null;
        if (newRecipe) recipe = ScriptableObject.CreateInstance<ProceduralBuildingRecipe>();
        if (recipe != source) recipe.CopyFrom(source);
        recipe.prefab = result.prefab;
        recipe.name = name + "_Ricetta";
        if (newRecipe) AssetDatabase.CreateAsset(recipe, result.recipePath);
        else EditorUtility.SetDirty(recipe);
        result.recipe = recipe;

        AssetDatabase.SaveAssets();
        return result;
    }

    /// <summary>Mesh salvata in <paramref name="path"/>: aggiornata sul posto se esiste già.</summary>
    private static Mesh StoreMesh(Mesh mesh, string path, string name)
    {
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null)
        {
            EditorUtility.CopySerialized(mesh, existing);
            existing.name = name + "_Mesh";
            Object.DestroyImmediate(mesh);
            EditorUtility.SetDirty(existing);
            return existing;
        }
        mesh.name = name + "_Mesh";
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    /// <summary>Nome del figlio con la mesh dei muri negli edifici costruiti da un kit di facciata.</summary>
    public const string KitWallsName = "Muri";

    public static bool UsesKit(ProceduralBuildingRecipe recipe) => recipe != null && recipe.facadeKit != null;

    /// <summary>
    /// Costruisce l'edificio della ricetta col suo kit di facciata (centro dell'impronta nell'origine, fronte su −Z).
    /// Con <paramref name="hide"/> gli oggetti sono temporanei e non salvati (anteprime). Null se il kit non ci riesce.
    /// </summary>
    public static GameObject BuildKitObject(ProceduralBuildingRecipe recipe, string name, bool hide, out float height, out int vertices)
    {
        height = 0f;
        vertices = 0;
        if (!UsesKit(recipe)) return null;
        GameObject root = recipe.facadeKit.Build(Resolve(recipe.spec), name, null, out height, out vertices);
        if (root != null && hide)
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.HideAndDontSave;
        return root;
    }

    /// <summary>Aggiunge il prefab agli edifici della zona (se non c'è già). Torna false se c'era.</summary>
    public static bool AddToZone(GameObject prefab, ZoneType zone, float weight = 1f)
    {
        if (prefab == null || zone == null) return false;
        if (zone.ContainsPrefab(prefab)) return false;
        Undo.RecordObject(zone, "Aggiungi edificio alla zona");
        zone.buildingPrefabEntries.Add(new ZonePrefabSpawnEntry { prefab = prefab, spawnProbability = weight });
        EditorUtility.SetDirty(zone);
        AssetDatabase.SaveAssetIfDirty(zone);
        return true;
    }

    public static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
}
}
