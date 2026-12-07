using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using BSCCityBuilder.Editor.Plugins;
using BSCCityBuilder.Management;
using BSCCityBuilder.Streaming;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Streaming
{
/// <summary>Un parallelepipedo della sagoma di un edificio, nello spazio dell'edificio (y verso l'alto).</summary>
public struct CityHlodBlock
{
    public float minX, maxX, minZ, maxZ, top;

    public CityHlodBlock(float minX, float maxX, float minZ, float maxZ, float top)
    {
        this.minX = minX;
        this.maxX = maxX;
        this.minZ = minZ;
        this.maxZ = maxZ;
        this.top = top;
    }

    public float Area => (maxX - minX) * (maxZ - minZ);
}

/// <summary>
/// Sagome semplificate degli edifici (HLOD) per vederli da lontano quando le loro celle non sono caricate.
/// Gli edifici della città non hanno LOD utili (pochi LODGroup, milioni di triangoli anche al LOD più basso):
/// la sagoma si ricava dall'ingombro dei pezzi di ogni edificio, come una mappa delle altezze sul suo
/// basamento unita in pochi parallelepipedi, colorata con il colore medio dei materiali dell'edificio.
/// Una mesh per cella degli edifici, sotto "City HLOD" nella scena principale; mesh, palette e materiale
/// in un solo asset accanto alle scene di cella.
/// </summary>
public static class CityHlodBuilder
{
    public const string RootName = "City HLOD";
    public const string AssetFileName = "City HLOD.asset";
    /// <summary>Lato massimo della griglia delle altezze di un edificio (celle): oltre, la risoluzione cresce.</summary>
    public const int MaxGrid = 64;
    /// <summary>Le altezze si arrotondano a questo passo (m), così i pezzi quasi alla stessa quota si uniscono.</summary>
    public const float HeightStep = 0.5f;

    // ── Sagoma di un edificio ───────────────────────────────────────────────

    /// <summary>
    /// Sagoma di un edificio dagli ingombri dei suoi pezzi (nello spazio dell'edificio): griglia delle altezze
    /// con lato <paramref name="resolution"/>, poi celle vicine alla stessa altezza unite in rettangoli.
    /// <paramref name="baseY"/> è il punto più basso dell'edificio.
    /// </summary>
    public static List<CityHlodBlock> Massing(IList<Bounds> parts, float resolution, out float baseY)
    {
        var blocks = new List<CityHlodBlock>();
        baseY = 0f;
        if (parts == null || parts.Count == 0) return blocks;

        Bounds all = parts[0];
        for (int i = 1; i < parts.Count; i++) all.Encapsulate(parts[i]);
        baseY = all.min.y;
        float res = Mathf.Max(resolution, CityStreamingSettings.MinProxyResolution,
            Mathf.Max(all.size.x, all.size.z) / MaxGrid);
        int nx = Mathf.Max(1, Mathf.CeilToInt(all.size.x / res - 1e-4f));
        int nz = Mathf.Max(1, Mathf.CeilToInt(all.size.z / res - 1e-4f));
        float ox = all.min.x, oz = all.min.z;

        var height = new float[nx, nz];
        for (int x = 0; x < nx; x++)
        for (int z = 0; z < nz; z++)
            height[x, z] = float.NegativeInfinity;

        foreach (Bounds part in parts)
        {
            // Celle con il centro dentro il pezzo; un pezzo più sottile di una cella prende quella del suo centro.
            int x0 = Mathf.CeilToInt((part.min.x - ox) / res - 0.5f), x1 = Mathf.FloorToInt((part.max.x - ox) / res - 0.5f);
            int z0 = Mathf.CeilToInt((part.min.z - oz) / res - 0.5f), z1 = Mathf.FloorToInt((part.max.z - oz) / res - 0.5f);
            if (x1 < x0) x0 = x1 = Mathf.FloorToInt((part.center.x - ox) / res);
            if (z1 < z0) z0 = z1 = Mathf.FloorToInt((part.center.z - oz) / res);
            x0 = Mathf.Clamp(x0, 0, nx - 1); x1 = Mathf.Clamp(x1, 0, nx - 1);
            z0 = Mathf.Clamp(z0, 0, nz - 1); z1 = Mathf.Clamp(z1, 0, nz - 1);
            for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                height[x, z] = Mathf.Max(height[x, z], part.max.y);
        }

        for (int x = 0; x < nx; x++)
        for (int z = 0; z < nz; z++)
        {
            if (float.IsNegativeInfinity(height[x, z])) continue;
            float top = Mathf.Round(height[x, z] / HeightStep) * HeightStep;
            height[x, z] = top > baseY + 1e-3f ? top : float.NegativeInfinity;
        }

        // Rettangoli: si allarga lungo x finché l'altezza è la stessa, poi lungo z finché la riga intera lo è.
        var used = new bool[nx, nz];
        for (int z = 0; z < nz; z++)
        for (int x = 0; x < nx; x++)
        {
            float h = height[x, z];
            if (used[x, z] || float.IsNegativeInfinity(h)) continue;
            int w = 1;
            while (x + w < nx && !used[x + w, z] && height[x + w, z] == h) w++;
            int d = 1;
            while (z + d < nz && RowMatches(height, used, x, w, z + d, h)) d++;
            for (int i = x; i < x + w; i++)
            for (int k = z; k < z + d; k++)
                used[i, k] = true;
            blocks.Add(new CityHlodBlock(
                ox + x * res, Mathf.Min(ox + (x + w) * res, all.max.x),
                oz + z * res, Mathf.Min(oz + (z + d) * res, all.max.z), h));
        }
        return blocks;
    }

    private static bool RowMatches(float[,] height, bool[,] used, int x, int w, int z, float h)
    {
        for (int i = x; i < x + w; i++)
            if (used[i, z] || height[i, z] != h) return false;
        return true;
    }

    /// <summary>
    /// Aggiunge i parallelepipedi alla mesh: tetto e quattro lati (niente fondo), ognuno con le sue normali.
    /// <paramref name="toMesh"/> porta dallo spazio dell'edificio a quello della mesh.
    /// </summary>
    public static void AppendBlocks(IList<CityHlodBlock> blocks, float baseY, Matrix4x4 toMesh, Vector2 wallUV, Vector2 roofUV,
        List<Vector3> vertices, List<Vector3> normals, List<Vector2> uvs, List<int> triangles)
    {
        foreach (CityHlodBlock b in blocks)
        {
            // Angoli del basamento in senso antiorario visti dall'alto.
            var corners = new[]
            {
                new Vector2(b.minX, b.minZ), new Vector2(b.maxX, b.minZ),
                new Vector2(b.maxX, b.maxZ), new Vector2(b.minX, b.maxZ)
            };
            for (int i = 0; i < 4; i++)
            {
                Vector2 a = corners[i], c = corners[(i + 1) % 4];
                Quad(toMesh.MultiplyPoint3x4(new Vector3(a.x, baseY, a.y)),
                    toMesh.MultiplyPoint3x4(new Vector3(a.x, b.top, a.y)),
                    toMesh.MultiplyPoint3x4(new Vector3(c.x, b.top, c.y)),
                    toMesh.MultiplyPoint3x4(new Vector3(c.x, baseY, c.y)),
                    wallUV, vertices, normals, uvs, triangles);
            }
            Quad(toMesh.MultiplyPoint3x4(new Vector3(b.minX, b.top, b.minZ)),
                toMesh.MultiplyPoint3x4(new Vector3(b.minX, b.top, b.maxZ)),
                toMesh.MultiplyPoint3x4(new Vector3(b.maxX, b.top, b.maxZ)),
                toMesh.MultiplyPoint3x4(new Vector3(b.maxX, b.top, b.minZ)),
                roofUV, vertices, normals, uvs, triangles);
        }
    }

    /// <summary>Quadrilatero con i vertici in senso orario visti dal davanti.</summary>
    private static void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector2 uv,
        List<Vector3> vertices, List<Vector3> normals, List<Vector2> uvs, List<int> triangles)
    {
        Vector3 normal = Vector3.Cross(p1 - p0, p2 - p0);
        if (normal.sqrMagnitude < 1e-12f) return;
        normal.Normalize();
        int start = vertices.Count;
        vertices.Add(p0); vertices.Add(p1); vertices.Add(p2); vertices.Add(p3);
        for (int i = 0; i < 4; i++)
        {
            normals.Add(normal);
            uvs.Add(uv);
        }
        triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
        triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
    }

    // ── Pezzi e colore di un edificio ───────────────────────────────────────

    /// <summary>Sistema dell'edificio: la sua posizione e la sola rotazione attorno all'asse verticale.</summary>
    public static Matrix4x4 BuildingFrame(Transform building) =>
        Matrix4x4.TRS(building.position, Quaternion.Euler(0f, building.eulerAngles.y, 0f), Vector3.one);

    /// <summary>Ingombri dei pezzi visibili dell'edificio nel suo sistema (vedi <see cref="BuildingFrame"/>).</summary>
    public static List<Bounds> Parts(GameObject building, List<MeshRenderer> renderers = null)
    {
        var parts = new List<Bounds>();
        Matrix4x4 toBuilding = BuildingFrame(building.transform).inverse;
        foreach (MeshRenderer renderer in building.GetComponentsInChildren<MeshRenderer>(false))
        {
            if (!renderer.enabled) continue;
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null) continue;
            parts.Add(TransformBounds(mesh.bounds, toBuilding * renderer.localToWorldMatrix));
            renderers?.Add(renderer);
        }
        return parts;
    }

    private static Bounds TransformBounds(Bounds bounds, Matrix4x4 matrix)
    {
        Vector3 min = bounds.min, max = bounds.max;
        var result = new Bounds(matrix.MultiplyPoint3x4(min), Vector3.zero);
        for (int i = 1; i < 8; i++)
            result.Encapsulate(matrix.MultiplyPoint3x4(new Vector3(
                (i & 1) != 0 ? max.x : min.x, (i & 2) != 0 ? max.y : min.y, (i & 4) != 0 ? max.z : min.z)));
        return result;
    }

    /// <summary>Colori medi dei materiali (colore × media della texture), calcolati una volta per materiale.</summary>
    public sealed class ColorSampler
    {
        private readonly Dictionary<Material, Color> materials = new Dictionary<Material, Color>();
        private readonly Dictionary<Texture, Color> textures = new Dictionary<Texture, Color>();

        /// <summary>Colore medio dei renderer, pesato sulla superficie del loro ingombro.</summary>
        public Color Average(IList<MeshRenderer> renderers)
        {
            Color sum = Color.clear;
            float weight = 0f;
            foreach (MeshRenderer renderer in renderers)
            {
                Material[] shared = renderer.sharedMaterials;
                if (shared.Length == 0) continue;
                Vector3 s = renderer.bounds.size;
                float area = 2f * (s.x * s.y + s.y * s.z + s.z * s.x) / shared.Length;
                if (area <= 0f) continue;
                foreach (Material material in shared)
                {
                    if (material == null) continue;
                    sum += Of(material) * area;
                    weight += area;
                }
            }
            if (weight <= 0f) return new Color(0.6f, 0.6f, 0.6f, 1f);
            Color average = sum / weight;
            average.a = 1f;
            return average;
        }

        public Color Of(Material material)
        {
            if (materials.TryGetValue(material, out Color cached)) return cached;
            Color tint = material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor")
                : material.HasProperty("_Color") ? material.GetColor("_Color") : Color.white;
            Texture texture = MainTexture(material);
            Color color = texture != null ? tint * OfTexture(texture) : tint;
            color.a = 1f;
            materials[material] = color;
            return color;
        }

        private static Texture MainTexture(Material material)
        {
            foreach (string name in new[] { "_BaseColorMap", "_BaseMap", "_MainTex" })
                if (material.HasProperty(name) && material.GetTexture(name) != null) return material.GetTexture(name);
            return material.mainTexture;
        }

        /// <summary>Media della texture: copiata in piccolo (le mip fanno la media) e letta.</summary>
        private Color OfTexture(Texture texture)
        {
            if (textures.TryGetValue(texture, out Color cached)) return cached;
            const int size = 16;
            RenderTexture previous = RenderTexture.active;
            RenderTexture target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var read = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            Color average = Color.white;
            try
            {
                Graphics.Blit(texture, target);
                RenderTexture.active = target;
                read.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                read.Apply(false);
                Color sum = Color.clear;
                foreach (Color pixel in read.GetPixels()) sum += pixel;
                average = sum / (size * size);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(read);
            }
            textures[texture] = average;
            return average;
        }
    }

    // ── Città ────────────────────────────────────────────────────────────────

    public static CityHlod Find(CityManager manager) =>
        manager != null ? manager.GetComponentInChildren<CityHlod>(true) : null;

    /// <summary>
    /// Crea le sagome delle celle degli edifici della divisione: una mesh per cella sotto "City HLOD" della città,
    /// legata alla scena di cella <c>sceneFolder/Buildings_x_z.unity</c>. Si aggiungono a quelle esistenti:
    /// per ricominciare, prima <see cref="Remove"/>. Restituisce il numero di sagome aggiunte.
    /// </summary>
    public static int Build(CityManager manager, CityStreamingPartition partition, string sceneFolder, float resolution,
        List<string> warnings = null)
    {
        if (manager == null || partition == null) return 0;
        var contents = new List<CityStreamingCellContent>();
        foreach (CityStreamingCellContent content in partition.cells.Values)
            if (content.layer == CityStreamingLayer.Buildings && content.units.Count > 0) contents.Add(content);
        if (contents.Count == 0) return 0;
        contents.Sort((a, b) => a.coord.y != b.coord.y ? a.coord.y.CompareTo(b.coord.y) : a.coord.x.CompareTo(b.coord.x));

        // Un colore per i muri e uno per il tetto di ogni edificio, in una palette letta senza filtro né mip.
        var sampler = new ColorSampler();
        var buildings = new List<(CityStreamingCellContent cell, GameObject go, List<CityHlodBlock> blocks, float baseY, int color)>();
        var palette = new List<Color>();
        foreach (CityStreamingCellContent content in contents)
        {
            foreach (CityStreamingUnit unit in content.units)
            {
                if (unit.gameObject == null) continue;
                var renderers = new List<MeshRenderer>();
                List<CityHlodBlock> blocks = Massing(Parts(unit.gameObject, renderers), resolution, out float baseY);
                if (blocks.Count == 0) continue;
                Color wall = sampler.Average(renderers);
                buildings.Add((content, unit.gameObject, blocks, baseY, palette.Count));
                palette.Add(wall);
                palette.Add(Color.Lerp(wall, new Color(0.32f, 0.32f, 0.33f, 1f), 0.55f));
            }
        }
        if (buildings.Count == 0) return 0;

        int size = 4;
        while (size * size < palette.Count) size *= 2;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false, false)
        {
            name = "City HLOD Palette", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color[size * size];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = i < palette.Count ? palette[i] : Color.gray;
        texture.SetPixels(pixels);
        texture.Apply(false);
        Vector2 PaletteUV(int i) => new Vector2((i % size + 0.5f) / size, (i / size + 0.5f) / size);

        Material material = CreateMaterial(texture);

        Store(texture, sceneFolder);
        Store(material, sceneFolder);
        CityHlod hlod = EnsureRoot(manager);
        GameObject rootGo = hlod.gameObject;
        int before = hlod.proxies.Count;

        int index = 0;
        foreach (CityStreamingCellContent content in contents)
        {
            string cellName = CityStreamingGrid.CellName(content.layer, content.coord);
            var go = new GameObject("HLOD_" + cellName) { layer = rootGo.layer };
            go.transform.SetParent(rootGo.transform, false);
            go.transform.SetPositionAndRotation(new Vector3(content.bounds.center.x, 0f, content.bounds.center.z), Quaternion.identity);
            Matrix4x4 toCell = go.transform.worldToLocalMatrix;

            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            for (; index < buildings.Count && buildings[index].cell == content; index++)
            {
                var b = buildings[index];
                AppendBlocks(b.blocks, b.baseY, toCell * BuildingFrame(b.go.transform),
                    PaletteUV(b.color), PaletteUV(b.color + 1), vertices, normals, uvs, triangles);
            }
            if (vertices.Count == 0)
            {
                Object.DestroyImmediate(go);
                continue;
            }

            var mesh = new Mesh
            {
                name = "HLOD_" + cellName,
                indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            Store(mesh, sceneFolder);

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            hlod.proxies.Add(new CityHlod.Proxy
            {
                scenePath = CityStreamingBaker.ScenePath(sceneFolder, CityStreamingBaker.ScenePrefix(manager), content.layer, content.coord), coord = content.coord, renderer = renderer
            });
        }
        AssetDatabase.SaveAssets();
        hlod.Rebuild();
        hlod.RefreshFromScenes();
        int added = hlod.proxies.Count - before;
        if (added == 0) warnings?.Add("Nessuna sagoma HLOD: gli edifici non hanno mesh.");
        return added;
    }

    /// <summary>"City HLOD" sotto la città, creato se manca.</summary>
    public static CityHlod EnsureRoot(CityManager manager)
    {
        CityHlod hlod = Find(manager);
        if (hlod != null) return hlod;
        var rootGo = new GameObject(RootName) { layer = manager.gameObject.layer };
        rootGo.transform.SetParent(manager.transform, false);
        return rootGo.AddComponent<CityHlod>();
    }

    /// <summary>Salva <paramref name="asset"/> nell'asset delle sagome (lo crea se manca).</summary>
    public static void Store(Object asset, string sceneFolder)
    {
        string path = sceneFolder + "/" + AssetFileName;
        if (AssetDatabase.LoadMainAssetAtPath(path) == null)
        {
            CityBuilderAssetPaths.EnsureFolder(sceneFolder);
            AssetDatabase.CreateAsset(asset, path);
        }
        else AssetDatabase.AddObjectToAsset(asset, path);
    }

    internal static Material CreateMaterial(Texture2D texture)
    {
        RenderPipelineAsset pipeline = GraphicsSettings.defaultRenderPipeline;
        Material template = pipeline != null ? pipeline.defaultMaterial : null;
        Material material = template != null ? new Material(template) : new Material(Shader.Find("Standard"));
        material.name = "City HLOD";
        material.mainTexture = texture;
        foreach (string name in new[] { "_BaseColorMap", "_BaseMap", "_MainTex" })
            if (material.HasProperty(name)) material.SetTexture(name, texture);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.15f);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
        material.enableInstancing = true;
        return material;
    }

    /// <summary>Toglie le sagome le cui scene di cella non sono nell'indice (es. cottura interrotta).</summary>
    public static int Prune(CityManager manager, CityStreamingIndex index)
    {
        CityHlod hlod = Find(manager);
        if (hlod == null) return 0;
        var paths = new HashSet<string>();
        if (index != null)
            foreach (CityStreamingCell cell in index.cells)
                if (cell != null && !string.IsNullOrEmpty(cell.scenePath)) paths.Add(cell.scenePath);
        int removed = hlod.proxies.RemoveAll(proxy =>
        {
            if (proxy != null && paths.Contains(proxy.scenePath)) return false;
            if (proxy != null && proxy.renderer != null)
            {
                MeshFilter filter = proxy.renderer.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null && AssetDatabase.IsSubAsset(filter.sharedMesh))
                    AssetDatabase.RemoveObjectFromAsset(filter.sharedMesh);
                Object.DestroyImmediate(proxy.renderer.gameObject);
            }
            return true;
        });
        if (removed > 0)
        {
            hlod.Rebuild();
            AssetDatabase.SaveAssets();
        }
        return removed;
    }

    /// <summary>Toglie "City HLOD" dalla città e mette nel cestino i suoi asset nella cartella delle celle.</summary>
    public static bool Remove(CityManager manager, string sceneFolder)
    {
        bool removed = false;
        CityHlod hlod = Find(manager);
        if (hlod != null)
        {
            Object.DestroyImmediate(hlod.gameObject);
            removed = true;
        }
        string assetPath = sceneFolder + "/" + AssetFileName;
        if (!string.IsNullOrEmpty(sceneFolder) && AssetDatabase.LoadMainAssetAtPath(assetPath) != null)
        {
            AssetDatabase.MoveAssetToTrash(assetPath);
            removed = true;
        }
        string groundFolder = sceneFolder + "/" + CityHlodGroundBuilder.TextureFolderName;
        if (!string.IsNullOrEmpty(sceneFolder) && AssetDatabase.IsValidFolder(groundFolder))
        {
            AssetDatabase.MoveAssetToTrash(groundFolder);
            removed = true;
        }
        return removed;
    }
}
}
