using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using BSCCityBuilder.Streaming;
using BSCCityBuilder.Editor.Streaming;

namespace BSCCityBuilder.Editor.Streaming.Tests
{
/// <summary>
/// Fase 2 dello streaming: cottura nelle scene di cella e ritorno nella scena principale. Lavora in una scena
/// "principale" di prova aperta in modo additivo (la scena dell'utente non viene toccata) e in una cartella
/// temporanea.
/// </summary>
public sealed class CityStreamingBakerTests
{
    private const string Folder = "Assets/__BSCStreamingTest";

    private Scene main;
    private CityStreamingIndex index;
    private EditorBuildSettingsScene[] buildScenes;

    [SetUp]
    public void SetUp()
    {
        AssetDatabase.DeleteAsset(Folder);
        AssetDatabase.CreateFolder("Assets", "__BSCStreamingTest");
        buildScenes = EditorBuildSettings.scenes;
        main = StreamingTestScenes.NewAdditive("Main");
        index = ScriptableObject.CreateInstance<CityStreamingIndex>();
    }

    [OneTimeTearDown]
    public void OneTimeTearDown() => StreamingTestScenes.Cleanup();

    [TearDown]
    public void TearDown()
    {
        var open = new List<Scene>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (scene.path.StartsWith(Folder)) open.Add(scene);
        }
        foreach (Scene scene in open) EditorSceneManager.CloseScene(scene, true);
        StreamingTestScenes.Close(main);
        if (index != null && !AssetDatabase.Contains(index)) Object.DestroyImmediate(index);
        index = null;
        AssetDatabase.DeleteAsset(Folder);
        EditorBuildSettings.scenes = buildScenes;
    }

    // ── Helper ───────────────────────────────────────────────────────────────

    private GameObject MainRoot(string name)
    {
        var go = new GameObject(name);
        SceneManager.MoveGameObjectToScene(go, main);
        return go;
    }

    private static GameObject Child(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go;
    }

    private static GameObject Cube(string name, Transform parent, Vector3 position)
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = name;
        cube.transform.SetParent(parent, false);
        cube.transform.position = position;
        return cube;
    }

    /// <summary>Come la scena vera: edifici in una radice della scena, il resto sotto l'oggetto della città.</summary>
    private void BuildCity(out GameObject block, out GameObject auto, out GameObject b1, out GameObject b2, out GameObject car)
    {
        GameObject buildings = MainRoot("CitySpawnedBuildings");
        block = Child("Block_1", buildings.transform);
        b1 = Cube("B1", block.transform, new Vector3(50f, 5f, 50f));
        b2 = Cube("B2", block.transform, new Vector3(250f, 5f, 50f));
        GameObject city = MainRoot("Città");
        GameObject traffic = Child("Generated Traffic", city.transform);
        traffic.transform.position = new Vector3(1000f, 0f, 0f);
        auto = Child("Auto", traffic.transform);
        car = Cube("Car", auto.transform, new Vector3(1010f, 1f, 10f));
    }

    private CityStreamingPartition Partition()
    {
        var roots = new List<Transform>();
        foreach (GameObject root in main.GetRootGameObjects())
        {
            roots.Add(root.transform);
            foreach (Transform child in root.transform) roots.Add(child);
        }
        return CityStreamingPartitioner.Partition(roots, 200f, CityStreamingPartitioner.DefaultRules());
    }

    private CityStreamingBaker.Report Bake(bool buildSettings = false)
    {
        var report = new CityStreamingBaker.Report();
        CityStreamingBaker.BakePartition(Partition(), main, Folder, index, buildSettings, report);
        return report;
    }

    private static int RenderersIn(Scene scene)
    {
        int count = 0;
        foreach (GameObject root in scene.GetRootGameObjects()) count += root.GetComponentsInChildren<Renderer>(true).Length;
        return count;
    }

    private static Transform FindPath(Scene scene, string path)
    {
        string[] parts = path.Split('/');
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name != parts[0]) continue;
            Transform current = root.transform;
            for (int i = 1; i < parts.Length && current != null; i++) current = current.Find(parts[i]);
            if (current != null) return current;
        }
        return null;
    }

    // ── Test ─────────────────────────────────────────────────────────────────

    [Test]
    public void Bake_MovesEveryObjectIntoItsCellSceneWithTheSameHierarchy()
    {
        BuildCity(out GameObject block, out _, out _, out _, out _);

        CityStreamingBaker.Report report = Bake();

        Assert.That(report.cells, Is.EqualTo(3), "Buildings (0,0) e (1,0), Traffic (5,0)");
        Assert.That(report.objects, Is.EqualTo(3));
        Assert.That(report.warnings, Is.Empty);
        Assert.That(AssetDatabase.Contains(index), Is.True, "l'indice è salvato nella cartella");
        Assert.That(index.cells.ConvertAll(c => c.scenePath), Is.EquivalentTo(new[]
        {
            Folder + "/Buildings_0_0.unity", Folder + "/Buildings_1_0.unity", Folder + "/Traffic_5_0.unity"
        }));
        foreach (CityStreamingCell cell in index.cells)
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(cell.scenePath), Is.Not.Null, cell.scenePath);
        Assert.That(RenderersIn(main), Is.EqualTo(0), "nella scena principale restano solo i contenitori");
        Assert.That(block != null && block.scene == main, Is.True);

        Scene cellScene = EditorSceneManager.OpenScene(Folder + "/Traffic_5_0.unity", OpenSceneMode.Additive);
        Transform car = FindPath(cellScene, "Città/Generated Traffic/Auto/Car");
        Assert.That(car, Is.Not.Null);
        Assert.That(car.position, Is.EqualTo(new Vector3(1010f, 1f, 10f)));
        Transform traffic = FindPath(cellScene, "Città/Generated Traffic");
        Assert.That(traffic.localPosition, Is.EqualTo(new Vector3(1000f, 0f, 0f)), "i contenitori copiano la posizione");
        Assert.That(traffic.GetComponent<CityStreamingContainer>(), Is.Not.Null);
        Assert.That(car.GetComponent<CityStreamingContainer>(), Is.Null);
    }

    [Test]
    public void Unbake_BringsEverythingBackIntoTheOriginalContainers()
    {
        BuildCity(out GameObject block, out GameObject auto, out _, out _, out _);
        Bake();
        string[] scenes = index.cells.ConvertAll(c => c.scenePath).ToArray();

        var report = new CityStreamingBaker.Report();
        CityStreamingBaker.UnbakeIndex(index, main, false, report);

        Assert.That(report.objects, Is.EqualTo(3));
        Assert.That(report.scenesRemoved, Is.EqualTo(3));
        Assert.That(index.Count, Is.EqualTo(0));
        foreach (string path in scenes) Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(path), Is.Null, path);
        Assert.That(RenderersIn(main), Is.EqualTo(3));
        Assert.That(block.transform.Find("B1"), Is.Not.Null, "tornano sotto lo stesso Block_1");
        Assert.That(block.transform.Find("B2").position, Is.EqualTo(new Vector3(250f, 5f, 50f)));
        Assert.That(auto.transform.Find("Car").position, Is.EqualTo(new Vector3(1010f, 1f, 10f)));
        foreach (GameObject root in main.GetRootGameObjects())
            Assert.That(root.GetComponentsInChildren<CityStreamingContainer>(true), Is.Empty, "nessun contenitore di cella");
        Assert.That(main.GetRootGameObjects().Length, Is.EqualTo(2), "nessuna radice doppia");
    }

    [Test]
    public void Unbake_RecreatesContainersMissingFromTheMainScene()
    {
        BuildCity(out _, out GameObject auto, out _, out _, out _);
        Bake();
        Object.DestroyImmediate(auto);

        var report = new CityStreamingBaker.Report();
        CityStreamingBaker.UnbakeIndex(index, main, false, report);

        Transform car = FindPath(main, "Città/Generated Traffic/Auto/Car");
        Assert.That(car, Is.Not.Null);
        Assert.That(car.position, Is.EqualTo(new Vector3(1010f, 1f, 10f)));
        Assert.That(car.parent.GetComponent<CityStreamingContainer>(), Is.Null);
    }

    [Test]
    public void Unbake_KeepsEditsMadeInAnOpenCellScene()
    {
        BuildCity(out _, out GameObject auto, out _, out _, out _);
        Bake();
        Scene cellScene = EditorSceneManager.OpenScene(Folder + "/Traffic_5_0.unity", OpenSceneMode.Additive);
        FindPath(cellScene, "Città/Generated Traffic/Auto/Car").position = new Vector3(1020f, 1f, 10f);

        var report = new CityStreamingBaker.Report();
        CityStreamingBaker.UnbakeIndex(index, main, false, report);

        Assert.That(auto.transform.Find("Car").position, Is.EqualTo(new Vector3(1020f, 1f, 10f)), "modifica non salvata compresa");
        Assert.That(cellScene.IsValid() && cellScene.isLoaded, Is.False, "la scena di cella è chiusa");
    }

    [Test]
    public void BuildSettings_GetCellScenesOnBakeAndLoseThemOnUnbake()
    {
        BuildCity(out _, out _, out _, out _, out _);
        int before = EditorBuildSettings.scenes.Length;

        Bake(true);
        var listed = new HashSet<string>();
        foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes) listed.Add(scene.path);
        foreach (CityStreamingCell cell in index.cells) Assert.That(listed.Contains(cell.scenePath), Is.True, cell.scenePath);
        Assert.That(EditorBuildSettings.scenes.Length, Is.EqualTo(before + 3));

        var report = new CityStreamingBaker.Report();
        CityStreamingBaker.UnbakeIndex(index, main, true, report);
        Assert.That(EditorBuildSettings.scenes.Length, Is.EqualTo(before));
    }

    [Test]
    public void Unbake_ReportsMissingSceneFilesAndClearsTheIndex()
    {
        index.cells.Add(new CityStreamingCell
        {
            layer = CityStreamingLayer.Base, coord = Vector2Int.zero, scenePath = Folder + "/Base_0_0.unity"
        });

        var report = new CityStreamingBaker.Report();
        CityStreamingBaker.UnbakeIndex(index, main, false, report);

        Assert.That(report.warnings.Count, Is.EqualTo(1));
        StringAssert.Contains("mancante", report.warnings[0]);
        Assert.That(index.Count, Is.EqualTo(0));
    }

    [Test]
    public void Bake_WithNothingToMove_CreatesNoScenes()
    {
        MainRoot("Altro");
        CityStreamingBaker.Report report = Bake();
        Assert.That(report.cells, Is.EqualTo(0));
        Assert.That(index.Count, Is.EqualTo(0));
    }
}
}
