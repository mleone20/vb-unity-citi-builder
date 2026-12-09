using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using BSCCityBuilder.Components;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Plugins;

namespace BSCCityBuilder.Editor.Tools
{
/// <summary>
/// Utilità per i prefab trascinati nella tavolozza dello stile: riconoscimento del tipo dal nome,
/// misura dell'ingombro e preparazione degli edifici (componente <see cref="CityBuilderPrefab"/>).
/// </summary>
public static class CityStylePrefabUtility
{
    // Espressioni sul nome normalizzato (solo lettere minuscole); l'ordine conta: la prima che corrisponde vince.
    private static readonly KeyValuePair<string, Regex>[] ItemWords =
    {
        new KeyValuePair<string, Regex>("Semafori", new Regex("semafor|trafficlight|trafficsignal|signal")),
        new KeyValuePair<string, Regex>("Stop", new Regex("^stop|stopsign|cartellostop")),
        new KeyValuePair<string, Regex>("Precedenza", new Regex("precedenz|yield|giveway|daredirittodiprecedenza")),
        new KeyValuePair<string, Regex>("Autobus", new Regex("autobus|bus(?!h)")),
        new KeyValuePair<string, Regex>("Lampioni", new Regex("lampion|lamp|streetlight|lightpole|lantern|luce|luci")),
        new KeyValuePair<string, Regex>("Alberi", new Regex("alber|(?<!s)tree|palm|pine|oak")),
        new KeyValuePair<string, Regex>("Panchine", new Regex("panchin|bench")),
        new KeyValuePair<string, Regex>("Cestini", new Regex("cestin|trash|garbage|rifiut|(^|[^a-z])bin|litter")),
        new KeyValuePair<string, Regex>("Idranti", new Regex("idrant|hydrant")),
        new KeyValuePair<string, Regex>("Cespugli", new Regex("cespugl|bush|shrub|siep|hedge|plant|piant|fern|flower|fior")),
        new KeyValuePair<string, Regex>("Auto", new Regex("auto|^car(?!tel)|(?<!s)car$|cars|sedan|suv|taxi|macchin|vehicle|veicol|truck|camion|furgon")),
    };

    private static string Normalize(string text) => Regex.Replace((text ?? string.Empty).ToLowerInvariant(), "[^a-z]", string.Empty);

    /// <summary>Tipo riconosciuto dal nome ("StreetLamp_02" → "Lampioni"), null se sconosciuto.</summary>
    public static string Canonical(string name)
    {
        string key = Normalize(name);
        if (key.Length == 0) return null;
        foreach (var pair in ItemWords)
            if (pair.Value.IsMatch(key)) return pair.Key;
        return null;
    }

    /// <summary>Due nomi indicano lo stesso tipo (uguali, o riconosciuti come lo stesso tipo).</summary>
    public static bool SameKind(string a, string b)
    {
        if (string.Equals(a, b, System.StringComparison.OrdinalIgnoreCase)) return true;
        string ka = Canonical(a);
        return ka != null && ka == Canonical(b);
    }

    /// <summary>Ingombro del prefab nello spazio della sua radice (dai renderer, senza istanziarlo).</summary>
    public static bool TryMeasure(GameObject prefab, out Bounds bounds)
    {
        bounds = default;
        if (prefab == null) return false;
        bool initialized = false;
        Matrix4x4 worldToRoot = prefab.transform.worldToLocalMatrix;
        foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
            Bounds local = renderer.localBounds;
            Matrix4x4 toRoot = worldToRoot * renderer.localToWorldMatrix;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 p = toRoot.MultiplyPoint3x4(new Vector3(
                    (corner & 1) == 0 ? local.min.x : local.max.x,
                    (corner & 2) == 0 ? local.min.y : local.max.y,
                    (corner & 4) == 0 ? local.min.z : local.max.z));
                if (!initialized) { bounds = new Bounds(p, Vector3.zero); initialized = true; }
                else bounds.Encapsulate(p);
            }
        }
        return initialized;
    }

    /// <summary>Altezza mediana dei prefab (0 se nessuno ha renderer).</summary>
    public static float MedianHeight(IEnumerable<GameObject> prefabs) => Median(prefabs, b => b.size.y);

    /// <summary>Lunghezza mediana (lato più lungo in pianta) dei prefab.</summary>
    public static float MedianLength(IEnumerable<GameObject> prefabs) => Median(prefabs, b => Mathf.Max(b.size.x, b.size.z));

    private static float Median(IEnumerable<GameObject> prefabs, System.Func<Bounds, float> measure)
    {
        var values = new List<float>();
        if (prefabs != null)
            foreach (GameObject prefab in prefabs)
                if (TryMeasure(prefab, out Bounds bounds)) values.Add(measure(bounds));
        if (values.Count == 0) return 0f;
        values.Sort();
        return values[values.Count / 2];
    }

    /// <summary>Prefab dentro una cartella del progetto (anche nelle sottocartelle), in ordine di nome.</summary>
    public static List<GameObject> PrefabsInFolder(string folder)
    {
        var result = new List<GameObject>();
        if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder)) return result;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            if (prefab != null) result.Add(prefab);
        }
        result.Sort((a, b) => string.Compare(a.name, b.name, System.StringComparison.OrdinalIgnoreCase));
        return result;
    }

    /// <summary>
    /// Prefab utilizzabile come edificio: lo stesso se ha già <see cref="CityBuilderPrefab"/>, altrimenti una
    /// variante in <paramref name="folder"/> con il componente (ingombro dai renderer, fronte verso -Z).
    /// L'originale non viene modificato.
    /// </summary>
    public static GameObject EnsureBuildingMetadata(GameObject prefab, string folder)
    {
        if (prefab == null || prefab.GetComponent<CityBuilderPrefab>() != null) return prefab;
        CityBuilderAssetPaths.EnsureFolder(folder);
        string path = folder + "/" + CityStyleUtility.SafeName(prefab.name) + ".prefab";
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (existing != null && existing.GetComponent<CityBuilderPrefab>() != null &&
            PrefabUtility.GetCorrespondingObjectFromSource(existing) == prefab)
            return existing;
        if (existing != null) path = AssetDatabase.GenerateUniqueAssetPath(path);

        var scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var metadata = instance.AddComponent<CityBuilderPrefab>();
            metadata.autoComputeFromRenderers = true;
            metadata.RefreshGeometryMetadataInEditor(true);
            return PrefabUtility.SaveAsPrefabAsset(instance, path);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }
}
}
