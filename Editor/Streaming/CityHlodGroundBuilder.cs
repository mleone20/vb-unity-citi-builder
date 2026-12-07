using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using BSCCityBuilder.Editor.Plugins;
using BSCCityBuilder.Management;
using BSCCityBuilder.Streaming;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Streaming
{
/// <summary>
/// Strade, suolo e prati da lontano (HLOD del livello Base): per ogni cella le mesh di strade e suolo unite in
/// una sola, con una foto dall'alto della cella (strade, strisce, prati, chiome degli alberi) come texture.
/// Una draw call per cella al posto di decine di materiali; le quote sono quelle vere.
/// Le foto si scattano con il renderer della scena, mostrando solo i livelli Base e Detail.
/// </summary>
public static class CityHlodGroundBuilder
{
    public const string TextureFolderName = "HLOD Ground";
    public const int MaxTextureSize = 1024;
    public const int MinTextureSize = 64;

    /// <summary>Area della foto di una cella: quadrata, attorno all'ingombro del contenuto, con un pixel di margine.</summary>
    public static Rect CaptureArea(Bounds bounds, float texel, out int size)
    {
        float side = Mathf.Max(bounds.size.x, bounds.size.z) + 2f * texel;
        size = Mathf.Clamp(Mathf.ClosestPowerOfTwo(Mathf.CeilToInt(side / Mathf.Max(texel, 1e-3f))), MinTextureSize, MaxTextureSize);
        return new Rect(bounds.center.x - side * 0.5f, bounds.center.z - side * 0.5f, side, side);
    }

    /// <summary>Coordinate nella foto di un punto del mondo (u verso +x, v verso +z).</summary>
    public static Vector2 GroundUV(Vector3 world, Rect area) =>
        new Vector2((world.x - area.xMin) / area.width, (world.z - area.yMin) / area.height);

    /// <summary>
    /// Unisce in una mesh (un solo sottoinsieme) le mesh dei renderer, nello spazio di <paramref name="toMesh"/>, con le UV
    /// della foto. Le mesh non leggibili si saltano e si contano in <paramref name="skipped"/>.
    /// </summary>
    public static Mesh Combine(IEnumerable<MeshRenderer> renderers, Matrix4x4 toMesh, Rect area, out int skipped)
    {
        skipped = 0;
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();
        var meshVertices = new List<Vector3>();
        var meshNormals = new List<Vector3>();
        var meshTriangles = new List<int>();
        foreach (MeshRenderer renderer in renderers)
        {
            MeshFilter filter = renderer != null ? renderer.GetComponent<MeshFilter>() : null;
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null) continue;
            if (!mesh.isReadable)
            {
                skipped++;
                continue;
            }
            Matrix4x4 toWorld = renderer.localToWorldMatrix;
            Matrix4x4 matrix = toMesh * toWorld;
            Matrix4x4 normalMatrix = matrix.inverse.transpose;
            bool flip = matrix.determinant < 0f;
            mesh.GetVertices(meshVertices);
            mesh.GetNormals(meshNormals);
            int start = vertices.Count;
            for (int i = 0; i < meshVertices.Count; i++)
            {
                vertices.Add(matrix.MultiplyPoint3x4(meshVertices[i]));
                uvs.Add(GroundUV(toWorld.MultiplyPoint3x4(meshVertices[i]), area));
                normals.Add(i < meshNormals.Count ? normalMatrix.MultiplyVector(meshNormals[i]).normalized : Vector3.up);
            }
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                mesh.GetTriangles(meshTriangles, sub);
                for (int t = 0; t + 2 < meshTriangles.Count; t += 3)
                {
                    triangles.Add(start + meshTriangles[t]);
                    triangles.Add(start + meshTriangles[flip ? t + 2 : t + 1]);
                    triangles.Add(start + meshTriangles[flip ? t + 1 : t + 2]);
                }
            }
        }
        if (triangles.Count == 0) return null;
        var combined = new Mesh { indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        combined.SetVertices(vertices);
        combined.SetNormals(normals);
        combined.SetUVs(0, uvs);
        combined.SetTriangles(triangles, 0);
        combined.RecalculateBounds();
        return combined;
    }

    /// <summary>
    /// Crea le sagome del livello Base della divisione sotto "City HLOD" (legate a <c>sceneFolder/Base_x_z.unity</c>),
    /// con le foto in <c>sceneFolder/HLOD Ground</c>. Va chiamata prima di spostare gli oggetti nelle celle.
    /// Restituisce il numero di sagome aggiunte.
    /// </summary>
    public static int Build(CityManager manager, CityStreamingPartition partition, string sceneFolder, float texel,
        List<string> warnings = null)
    {
        if (manager == null || partition == null) return 0;
        texel = Mathf.Max(texel, CityStreamingSettings.MinGroundTexel);
        var contents = new List<CityStreamingCellContent>();
        foreach (CityStreamingCellContent content in partition.cells.Values)
            if (content.layer == CityStreamingLayer.Base && content.units.Count > 0) contents.Add(content);
        if (contents.Count == 0) return 0;
        contents.Sort((a, b) => a.coord.y != b.coord.y ? a.coord.y.CompareTo(b.coord.y) : a.coord.x.CompareTo(b.coord.x));

        // Si fotografano solo strade, suolo, prati e arredo (livelli Base e Detail).
        var visible = new HashSet<Renderer>();
        float top = float.NegativeInfinity, bottom = float.PositiveInfinity;
        foreach (CityStreamingUnit unit in partition.units)
        {
            if (unit.gameObject == null) continue;
            if (unit.layer != CityStreamingLayer.Base && unit.layer != CityStreamingLayer.Detail) continue;
            foreach (Renderer renderer in unit.gameObject.GetComponentsInChildren<Renderer>(false)) visible.Add(renderer);
            top = Mathf.Max(top, unit.bounds.max.y);
            bottom = Mathf.Min(bottom, unit.bounds.min.y);
        }

        string textureFolder = sceneFolder + "/" + TextureFolderName;
        CityBuilderAssetPaths.EnsureFolder(textureFolder);
        var captured = new List<(CityStreamingCellContent content, Rect area, string path)>();
        var hidden = new List<Renderer>();
        var terrains = new List<(Terrain terrain, bool heightmap, bool trees)>();
        GameObject cameraGo = null;
        RenderTexture target = null;
        Texture2D read = null;
        try
        {
            foreach (Renderer renderer in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                if (visible.Contains(renderer) || !renderer.enabled || renderer.forceRenderingOff) continue;
                renderer.forceRenderingOff = true;
                hidden.Add(renderer);
            }
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                terrains.Add((terrain, terrain.drawHeightmap, terrain.drawTreesAndFoliage));
                terrain.drawHeightmap = false;
                terrain.drawTreesAndFoliage = false;
            }

            cameraGo = new GameObject("City HLOD Capture") { hideFlags = HideFlags.HideAndDontSave };
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.aspect = 1f;
            camera.nearClipPlane = 1f;
            camera.farClipPlane = top - bottom + 60f;
            cameraGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // guarda in basso, +z in alto nell'immagine

            for (int i = 0; i < contents.Count; i++)
            {
                CityStreamingCellContent content = contents[i];
                string name = CityStreamingGrid.CellName(content.layer, content.coord);
                if (EditorUtility.DisplayCancelableProgressBar("Streaming", "Foto dall'alto " + name, (float)i / contents.Count))
                    break;
                Rect area = CaptureArea(content.bounds, texel, out int size);
                if (target == null || target.width != size)
                {
                    if (target != null) RenderTexture.ReleaseTemporary(target);
                    target = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    if (read != null) Object.DestroyImmediate(read);
                    read = new Texture2D(size, size, TextureFormat.RGB24, false, false);
                }
                cameraGo.transform.position = new Vector3(area.center.x, top + 30f, area.center.y);
                camera.orthographicSize = area.height * 0.5f;
                camera.targetTexture = target;
                // Più passate: l'esposizione automatica si assesta.
                for (int pass = 0; pass < 3; pass++) camera.Render();

                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = target;
                read.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                read.Apply(false);
                RenderTexture.active = previous;
                camera.targetTexture = null;

                string path = textureFolder + "/Ground_" + content.coord.x + "_" + content.coord.y + ".png";
                File.WriteAllBytes(path, read.EncodeToPNG());
                captured.Add((content, area, path));
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            foreach (Renderer renderer in hidden) if (renderer != null) renderer.forceRenderingOff = false;
            foreach (var t in terrains)
            {
                if (t.terrain == null) continue;
                t.terrain.drawHeightmap = t.heightmap;
                t.terrain.drawTreesAndFoliage = t.trees;
            }
            if (cameraGo != null) Object.DestroyImmediate(cameraGo);
            if (target != null) RenderTexture.ReleaseTemporary(target);
            if (read != null) Object.DestroyImmediate(read);
        }

        // Importate tutte insieme (le impostazioni le mette CityHlodTexturePostprocessor).
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var c in captured) AssetDatabase.ImportAsset(c.path, ImportAssetOptions.ForceSynchronousImport);
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
        }

        CityHlod hlod = CityHlodBuilder.EnsureRoot(manager);
        int added = 0, skipped = 0;
        foreach (var c in captured)
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(c.path);
            string cellName = CityStreamingGrid.CellName(c.content.layer, c.content.coord);
            var go = new GameObject("HLOD_" + cellName) { layer = hlod.gameObject.layer };
            go.transform.SetParent(hlod.transform, false);
            go.transform.SetPositionAndRotation(new Vector3(c.content.bounds.center.x, 0f, c.content.bounds.center.z), Quaternion.identity);

            var renderers = new List<MeshRenderer>();
            foreach (CityStreamingUnit unit in c.content.units)
                if (unit.gameObject != null) renderers.AddRange(unit.gameObject.GetComponentsInChildren<MeshRenderer>(false));
            renderers.RemoveAll(r => !r.enabled);
            Mesh mesh = Combine(renderers, go.transform.worldToLocalMatrix, c.area, out int notReadable);
            skipped += notReadable;
            if (mesh == null || texture == null)
            {
                Object.DestroyImmediate(go);
                if (mesh != null) Object.DestroyImmediate(mesh);
                continue;
            }
            mesh.name = "HLOD_" + cellName;
            CityHlodBuilder.Store(mesh, sceneFolder);
            Material material = CityHlodBuilder.CreateMaterial(texture);
            material.name = "HLOD_" + cellName;
            CityHlodBuilder.Store(material, sceneFolder);

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var meshRenderer = go.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = material;
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.lightProbeUsage = LightProbeUsage.Off;
            meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            hlod.proxies.Add(new CityHlod.Proxy
            {
                scenePath = CityStreamingBaker.ScenePath(sceneFolder, CityStreamingBaker.ScenePrefix(manager), c.content.layer, c.content.coord), coord = c.content.coord, renderer = meshRenderer
            });
            added++;
        }
        AssetDatabase.SaveAssets();
        hlod.Rebuild();
        hlod.RefreshFromScenes();
        if (skipped > 0) warnings?.Add($"Sagome di strade e suolo: {skipped} mesh non leggibili saltate.");
        return added;
    }
}

/// <summary>Impostazioni delle foto dall'alto delle sagome: niente ripetizione ai bordi, compresse, con mip.</summary>
internal sealed class CityHlodTexturePostprocessor : AssetPostprocessor
{
    private void OnPreprocessTexture()
    {
        if (!assetPath.Contains("/" + CityHlodGroundBuilder.TextureFolderName + "/")) return;
        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = true;
        importer.alphaSource = TextureImporterAlphaSource.None;
        importer.mipmapEnabled = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.maxTextureSize = CityHlodGroundBuilder.MaxTextureSize;
        importer.textureCompression = TextureImporterCompression.Compressed;
    }
}
}
