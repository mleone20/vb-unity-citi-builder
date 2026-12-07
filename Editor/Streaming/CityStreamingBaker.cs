using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Streaming;
using BSCCityBuilder.Editor.Plugins;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Streaming
{
/// <summary>
/// Cottura dello streaming: sposta gli oggetti generati della città in scene di cella (una per livello e
/// cella) e scrive l'indice; il ripristino li riporta nella scena principale. Gli oggetti restano gli stessi
/// (istanze di prefab comprese), cambiano soltanto scena: nella scena di cella la gerarchia della scena
/// principale è ricreata con contenitori vuoti (<see cref="CityStreamingContainer"/>).
/// </summary>
public static class CityStreamingBaker
{
    public const string IndexFileName = "Streaming Index.asset";

    public sealed class Report
    {
        public int cells;
        public int objects;
        public int scenesRemoved;
        public int proxies;
        public bool cancelled;
        public double seconds;
        public string folder;
        public readonly List<string> warnings = new List<string>();

        public override string ToString()
        {
            var text = new StringBuilder();
            if (cells > 0) text.Append($"Streaming: {objects} oggetti in {cells} scene di cella ({folder}), {proxies} sagome HLOD.");
            else if (scenesRemoved > 0 || objects > 0) text.Append($"Streaming: {objects} oggetti riportati nella scena principale, {scenesRemoved} scene di cella nel cestino.");
            else text.Append("Streaming: niente da fare.");
            if (cancelled) text.Append(" Interrotto.");
            text.Append($" ({seconds:0.0} s)");
            foreach (string warning in warnings) text.Append("\n⚠ ").Append(warning);
            return text.ToString();
        }
    }

    public static bool IsBaked(CityManager manager)
    {
        CityStreamingIndex index = manager != null ? manager.GetStreamingIndex() : null;
        return index != null && index.Count > 0;
    }

    /// <summary>Cartella delle scene di cella: accanto ai dati della città, in "Streaming".</summary>
    public static string StreamingFolder(CityManager manager)
    {
        CityData data = manager != null ? manager.GetCityData() : null;
        string dataPath = data != null ? AssetDatabase.GetAssetPath(data) : null;
        string folder = !string.IsNullOrEmpty(dataPath)
            ? Path.GetDirectoryName(dataPath).Replace('\\', '/')
            : "Assets/Cities/Data/" + SafeName(manager != null ? manager.name : "Città");
        return folder + "/Streaming";
    }

    /// <summary>Prefisso dei nomi delle scene di cella: il nome della città ("Meridian Prova_").</summary>
    public static string ScenePrefix(CityManager manager) =>
        SafeName(manager != null ? manager.name : "Città") + "_";

    /// <summary>Percorso della scena di una cella: <c>folder/prefisso + Livello_x_z.unity</c>.</summary>
    public static string ScenePath(string folder, string prefix, CityStreamingLayer layer, Vector2Int coord) =>
        folder + "/" + prefix + CityStreamingGrid.CellName(layer, coord) + ".unity";

    // ── Cottura ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Divide la città in celle e la sposta nelle scene di cella. Se era già cotta, prima la riporta nella
    /// scena principale. La scena principale resta da salvare.
    /// </summary>
    public static Report Bake(CityManager manager, bool updateBuildSettings = true)
    {
        var report = new Report();
        if (manager == null)
        {
            report.warnings.Add("Nessuna città.");
            return report;
        }
        var clock = Stopwatch.StartNew();
        if (IsBaked(manager))
        {
            Report previous = Unbake(manager, updateBuildSettings);
            report.scenesRemoved = previous.scenesRemoved;
            report.warnings.AddRange(previous.warnings);
        }

        CityStreamingPartition partition = CityStreamingPartitioner.Partition(manager);
        if (partition.units.Count == 0)
        {
            report.warnings.Add("Niente da dividere: costruisci prima la città.");
            return report;
        }

        string folder = StreamingFolder(manager);
        CityStreamingIndex index = manager.GetStreamingIndex();
        if (index == null)
        {
            CityBuilderAssetPaths.EnsureFolder(folder);
            index = AssetDatabase.LoadAssetAtPath<CityStreamingIndex>(folder + "/" + IndexFileName);
            if (index == null) index = ScriptableObject.CreateInstance<CityStreamingIndex>();
        }
        // Le sagome si ricavano dagli edifici finché sono ancora nella scena principale.
        CityStreamingSettings settings = manager.GetCityConfig() != null ? manager.GetCityConfig().streaming : null;
        CityHlodBuilder.Remove(manager, folder);
        if (settings == null || settings.buildingProxies)
            report.proxies += CityHlodBuilder.Build(manager, partition, folder,
                settings != null ? settings.proxyResolution : 2f, report.warnings);
        if (settings == null || settings.groundProxies)
            report.proxies += CityHlodGroundBuilder.Build(manager, partition, folder,
                settings != null ? settings.groundProxyTexel : 0.5f, report.warnings);

        if (partition.linkedGroups > 0)
            report.warnings.Add($"Oggetti collegati tra loro messi nella stessa cella: {partition.linkedGroups} gruppi.");
        if (partition.pinned.Count > 0) report.warnings.Add(partition.PinnedReport());

        BakePartition(partition, manager.gameObject.scene, folder, index, updateBuildSettings, report, ScenePrefix(manager));
        report.proxies -= CityHlodBuilder.Prune(manager, index);
        manager.SetStreamingIndex(index);
        EditorUtility.SetDirty(manager);

        // Il caricamento in gioco: sull'oggetto della città, con l'indice. Il punto da seguire lo sceglie l'utente.
        CityStreamer streamer = manager.GetComponent<CityStreamer>();
        if (streamer == null) streamer = manager.gameObject.AddComponent<CityStreamer>();
        streamer.index = index;
        EditorUtility.SetDirty(streamer);
        if (streamer.target == null)
            report.warnings.Add("City Streamer senza target: segue la camera principale finché non colleghi il giocatore.");

        report.seconds = clock.Elapsed.TotalSeconds;
        return report;
    }

    /// <summary>
    /// Sposta il contenuto di ogni cella della divisione in una scena salvata in <paramref name="folder"/> e
    /// riempie l'indice (che viene salvato lì se non è già un asset).
    /// </summary>
    public static void BakePartition(CityStreamingPartition partition, Scene mainScene, string folder,
        CityStreamingIndex index, bool updateBuildSettings, Report report, string scenePrefix = null)
    {
        report.folder = folder;
        CityBuilderAssetPaths.EnsureFolder(folder);
        index.cells.Clear();
        index.cellSize = partition.cellSize;

        var contents = new List<CityStreamingCellContent>(partition.cells.Values);
        contents.Sort((a, b) =>
        {
            int c = a.layer.CompareTo(b.layer);
            if (c != 0) return c;
            c = a.coord.y.CompareTo(b.coord.y);
            return c != 0 ? c : a.coord.x.CompareTo(b.coord.x);
        });

        Scene active = SceneManager.GetActiveScene();
        // Importare ogni scena appena salvata costa secondi (i postprocessor dei pacchetti girano a ogni
        // import): le importazioni si fanno tutte insieme alla fine.
        AssetDatabase.StartAssetEditing();
        try
        {
            for (int i = 0; i < contents.Count; i++)
            {
                CityStreamingCellContent content = contents[i];
                string name = CityStreamingGrid.CellName(content.layer, content.coord);
                if (EditorUtility.DisplayCancelableProgressBar("Streaming", "Cella " + name, (float)i / contents.Count))
                {
                    report.cancelled = true;
                    break;
                }

                string path = ScenePath(folder, scenePrefix ?? string.Empty, content.layer, content.coord);
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                var containers = new Dictionary<Transform, Transform>();
                int moved = 0;
                foreach (CityStreamingUnit unit in content.units)
                {
                    if (unit.gameObject == null) continue;
                    Transform source = unit.gameObject.transform.parent;
                    if (source != null) unit.gameObject.transform.SetParent(Container(scene, source, containers), true);
                    else SceneManager.MoveGameObjectToScene(unit.gameObject, scene);
                    moved++;
                }

                if (!EditorSceneManager.SaveScene(scene, path))
                {
                    // Senza file la cella andrebbe persa: il contenuto torna nella scena principale.
                    MergeInto(scene, mainScene);
                    EditorSceneManager.CloseScene(scene, true);
                    report.warnings.Add("Scena non salvata: " + path + " (oggetti lasciati nella scena principale).");
                    continue;
                }
                EditorSceneManager.CloseScene(scene, true);
                index.cells.Add(new CityStreamingCell
                {
                    layer = content.layer, coord = content.coord, bounds = content.bounds,
                    objectCount = moved, scenePath = path
                });
                report.cells++;
                report.objects += moved;
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
            EditorUtility.ClearProgressBar();
            if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
            index.SortCells();
            SaveIndex(index, folder);
            if (updateBuildSettings) AddToBuildSettings(index);
            if (mainScene.IsValid()) EditorSceneManager.MarkSceneDirty(mainScene);
        }
    }

    /// <summary>Contenitore nella scena di cella che corrisponde a <paramref name="source"/> (stesso nome e posizione).</summary>
    private static Transform Container(Scene scene, Transform source, Dictionary<Transform, Transform> containers)
    {
        if (containers.TryGetValue(source, out Transform existing)) return existing;
        Transform parent = source.parent != null ? Container(scene, source.parent, containers) : null;
        var go = new GameObject(source.name);
        go.AddComponent<CityStreamingContainer>();
        if (parent != null) go.transform.SetParent(parent, false);
        else SceneManager.MoveGameObjectToScene(go, scene);
        CopyLocal(source, go.transform);
        go.layer = source.gameObject.layer;
        go.SetActive(source.gameObject.activeSelf);
        containers[source] = go.transform;
        return go.transform;
    }

    // ── Ripristino ───────────────────────────────────────────────────────────

    /// <summary>Riporta nella scena principale tutte le celle della città e mette le loro scene nel cestino.</summary>
    public static Report Unbake(CityManager manager, bool updateBuildSettings = true)
    {
        var report = new Report();
        if (manager != null) CityHlodBuilder.Remove(manager, StreamingFolder(manager));
        CityStreamingIndex index = manager != null ? manager.GetStreamingIndex() : null;
        if (index == null || index.Count == 0) return report;
        var clock = Stopwatch.StartNew();
        UnbakeIndex(index, manager.gameObject.scene, updateBuildSettings, report);
        report.seconds = clock.Elapsed.TotalSeconds;
        return report;
    }

    /// <summary>
    /// Apre ogni scena dell'indice (o usa quella già aperta, con le sue modifiche), ne sposta il contenuto nella
    /// scena principale fondendo i contenitori, la chiude e la mette nel cestino. Svuota l'indice.
    /// </summary>
    public static void UnbakeIndex(CityStreamingIndex index, Scene mainScene, bool updateBuildSettings, Report report)
    {
        var done = new HashSet<string>();
        var trash = new List<string>();
        try
        {
            for (int i = 0; i < index.cells.Count; i++)
            {
                CityStreamingCell cell = index.cells[i];
                string path = cell != null ? cell.scenePath : null;
                if (string.IsNullOrEmpty(path) || !done.Add(path)) continue;
                EditorUtility.DisplayProgressBar("Streaming", "Riporto " + Path.GetFileNameWithoutExtension(path),
                    (float)i / index.cells.Count);
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
                {
                    report.warnings.Add("Scena di cella mancante: " + path);
                    continue;
                }
                Scene scene = SceneManager.GetSceneByPath(path);
                if (!scene.IsValid() || !scene.isLoaded) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                report.objects += MergeInto(scene, mainScene);
                EditorSceneManager.CloseScene(scene, true);
                trash.Add(path);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            if (trash.Count > 0)
            {
                var failed = new List<string>();
                AssetDatabase.MoveAssetsToTrash(trash.ToArray(), failed);
                report.scenesRemoved = trash.Count - failed.Count;
                foreach (string path in failed) report.warnings.Add("Non spostata nel cestino: " + path);
            }
            if (updateBuildSettings) RemoveFromBuildSettings(done);
            index.cells.RemoveAll(c => c == null || string.IsNullOrEmpty(c.scenePath) || done.Contains(c.scenePath));
            EditorUtility.SetDirty(index);
            if (AssetDatabase.Contains(index)) AssetDatabase.SaveAssetIfDirty(index);
            if (mainScene.IsValid()) EditorSceneManager.MarkSceneDirty(mainScene);
        }
    }

    /// <summary>Sposta il contenuto di una scena di cella nella scena principale; restituisce gli oggetti spostati.</summary>
    public static int MergeInto(Scene cellScene, Scene mainScene)
    {
        int moved = 0;
        foreach (GameObject root in cellScene.GetRootGameObjects())
            moved += MergeNode(root.transform, null, mainScene);
        return moved;
    }

    private static int MergeNode(Transform node, Transform mainParent, Scene mainScene)
    {
        if (node.GetComponent<CityStreamingContainer>() == null)
        {
            if (mainParent != null) node.SetParent(mainParent, true);
            else
            {
                node.SetParent(null, true);
                SceneManager.MoveGameObjectToScene(node.gameObject, mainScene);
            }
            return 1;
        }

        Transform counterpart = FindChild(mainParent, mainScene, node.name);
        if (counterpart == null)
        {
            var go = new GameObject(node.name);
            if (mainParent != null) go.transform.SetParent(mainParent, false);
            else SceneManager.MoveGameObjectToScene(go, mainScene);
            CopyLocal(node, go.transform);
            go.layer = node.gameObject.layer;
            counterpart = go.transform;
        }
        var children = new List<Transform>();
        foreach (Transform child in node) children.Add(child);
        int moved = 0;
        foreach (Transform child in children) moved += MergeNode(child, counterpart, mainScene);
        return moved;
    }

    private static Transform FindChild(Transform parent, Scene scene, string name)
    {
        if (parent != null)
        {
            foreach (Transform child in parent)
                if (child.name == name && child.GetComponent<CityStreamingContainer>() == null) return child;
            return null;
        }
        foreach (GameObject root in scene.GetRootGameObjects())
            if (root.name == name && root.GetComponent<CityStreamingContainer>() == null) return root.transform;
        return null;
    }

    /// <summary>
    /// Elimina i dati di streaming della città: la riporta nella scena principale, poi mette nel cestino la
    /// cartella Streaming (scene di cella, indice, sagome HLOD) e toglie dalle scene di build quelle rimaste.
    /// Il City Streamer resta (con il suo target) ma senza indice non fa nulla.
    /// </summary>
    public static Report DeleteStreamingData(CityManager manager)
    {
        var report = new Report();
        if (manager == null) return report;
        var clock = Stopwatch.StartNew();
        Report unbake = Unbake(manager);
        report.objects = unbake.objects;
        report.scenesRemoved = unbake.scenesRemoved;
        report.warnings.AddRange(unbake.warnings);

        string folder = StreamingFolder(manager);
        if (AssetDatabase.IsValidFolder(folder))
        {
            var leftovers = new HashSet<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:SceneAsset", new[] { folder }))
                leftovers.Add(AssetDatabase.GUIDToAssetPath(guid));
            // Scene rimaste aperte (es. di una cottura interrotta): si chiudono prima di cestinarle.
            for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (leftovers.Contains(scene.path) && SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
            }
            RemoveFromBuildSettings(leftovers);
            report.scenesRemoved += leftovers.Count;
            if (!AssetDatabase.MoveAssetToTrash(folder)) report.warnings.Add("Cartella non spostata nel cestino: " + folder);
        }
        manager.SetStreamingIndex(null);
        EditorUtility.SetDirty(manager);
        CityStreamer streamer = manager.GetComponent<CityStreamer>();
        if (streamer != null)
        {
            streamer.index = null;
            EditorUtility.SetDirty(streamer);
        }
        if (manager.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
        report.seconds = clock.Elapsed.TotalSeconds;
        return report;
    }

    // ── Celle nell'Editor ────────────────────────────────────────────────────

    /// <summary>Apre in modo additivo le scene di cella non ancora aperte; restituisce quante.</summary>
    public static int LoadAllCells(CityManager manager)
    {
        CityStreamingIndex index = manager != null ? manager.GetStreamingIndex() : null;
        if (index == null) return 0;
        int opened = 0;
        foreach (CityStreamingCell cell in index.cells)
        {
            if (cell == null || string.IsNullOrEmpty(cell.scenePath)) continue;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(cell.scenePath) == null) continue;
            Scene scene = SceneManager.GetSceneByPath(cell.scenePath);
            if (scene.IsValid() && scene.isLoaded) continue;
            EditorSceneManager.OpenScene(cell.scenePath, OpenSceneMode.Additive);
            opened++;
        }
        RefreshHlod(manager);
        return opened;
    }

    /// <summary>Chiude le scene di cella aperte; con <paramref name="save"/> salva prima quelle modificate.</summary>
    public static int CloseAllCells(CityManager manager, bool save)
    {
        CityStreamingIndex index = manager != null ? manager.GetStreamingIndex() : null;
        if (index == null) return 0;
        var paths = new HashSet<string>();
        foreach (CityStreamingCell cell in index.cells)
            if (cell != null && !string.IsNullOrEmpty(cell.scenePath)) paths.Add(cell.scenePath);
        var scenes = new List<Scene>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (scene.isLoaded && paths.Contains(scene.path)) scenes.Add(scene);
        }
        foreach (Scene scene in scenes)
        {
            if (save && scene.isDirty) EditorSceneManager.SaveScene(scene);
            EditorSceneManager.CloseScene(scene, true);
        }
        RefreshHlod(manager);
        return scenes.Count;
    }

    // ── Supporto ─────────────────────────────────────────────────────────────

    private static void RefreshHlod(CityManager manager)
    {
        CityHlod hlod = CityHlodBuilder.Find(manager);
        if (hlod != null) hlod.RefreshFromScenes();
    }

    private static void CopyLocal(Transform from, Transform to)
    {
        to.localPosition = from.localPosition;
        to.localRotation = from.localRotation;
        to.localScale = from.localScale;
    }

    private static void SaveIndex(CityStreamingIndex index, string folder)
    {
        if (!AssetDatabase.Contains(index))
        {
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + IndexFileName);
            AssetDatabase.CreateAsset(index, path);
        }
        EditorUtility.SetDirty(index);
        AssetDatabase.SaveAssetIfDirty(index);
    }

    private static void AddToBuildSettings(CityStreamingIndex index)
    {
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        var present = new HashSet<string>();
        foreach (EditorBuildSettingsScene scene in scenes) present.Add(scene.path);
        bool changed = false;
        foreach (CityStreamingCell cell in index.cells)
        {
            if (cell == null || string.IsNullOrEmpty(cell.scenePath) || !present.Add(cell.scenePath)) continue;
            scenes.Add(new EditorBuildSettingsScene(cell.scenePath, true));
            changed = true;
        }
        if (changed) EditorBuildSettings.scenes = scenes.ToArray();
    }

    private static void RemoveFromBuildSettings(ICollection<string> paths)
    {
        if (paths.Count == 0) return;
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (scenes.RemoveAll(scene => paths.Contains(scene.path)) > 0) EditorBuildSettings.scenes = scenes.ToArray();
    }

    private static string SafeName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }

    private static CityManager MenuTarget()
    {
        CityManager manager = Selection.activeGameObject != null
            ? Selection.activeGameObject.GetComponentInParent<CityManager>()
            : null;
        if (manager == null) manager = Object.FindAnyObjectByType<CityManager>();
        if (manager == null) Debug.LogWarning("[CityStreaming] Nessuna città nella scena.");
        return manager;
    }

    [MenuItem("Tools/City Builder/Avanzate/Streaming/Cuoci celle", false, 321)]
    private static void BakeMenu()
    {
        CityManager manager = MenuTarget();
        if (manager == null) return;
        Report report = Bake(manager);
        Debug.Log("[CityStreaming] " + report + "\nSalva la scena principale: gli oggetti ora stanno nelle scene di cella.", manager);
    }

    [MenuItem("Tools/City Builder/Avanzate/Streaming/Riporta nella scena principale", false, 322)]
    private static void UnbakeMenu()
    {
        CityManager manager = MenuTarget();
        if (manager == null) return;
        Debug.Log("[CityStreaming] " + Unbake(manager), manager);
    }

    [MenuItem("Tools/City Builder/Avanzate/Streaming/Elimina dati di streaming", false, 323)]
    private static void DeleteMenu()
    {
        CityManager manager = MenuTarget();
        if (manager == null) return;
        if (!EditorUtility.DisplayDialog("Elimina dati di streaming",
                $"La città \"{manager.name}\" torna tutta nella scena principale e la cartella\n{StreamingFolder(manager)}\n" +
                "(scene di cella, indice, sagome HLOD) va nel cestino.", "Elimina", "Annulla"))
            return;
        Report report = DeleteStreamingData(manager);
        Debug.Log("[CityStreaming] Dati di streaming eliminati. " + report + "\nSalva la scena principale.", manager);
    }

    [MenuItem("Tools/City Builder/Avanzate/Streaming/Apri tutte le celle", false, 340)]
    private static void LoadMenu()
    {
        CityManager manager = MenuTarget();
        if (manager != null) Debug.Log("[CityStreaming] Celle aperte: " + LoadAllCells(manager), manager);
    }

    [MenuItem("Tools/City Builder/Avanzate/Streaming/Chiudi celle (salva modifiche)", false, 341)]
    private static void CloseMenu()
    {
        CityManager manager = MenuTarget();
        if (manager != null) Debug.Log("[CityStreaming] Celle chiuse: " + CloseAllCells(manager, true), manager);
    }
}
}
