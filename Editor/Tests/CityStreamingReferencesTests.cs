using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using BSCCityBuilder.Streaming;
using BSCCityBuilder.Editor.Streaming;

namespace BSCCityBuilder.Editor.Streaming.Tests
{
/// <summary>
/// Riferimenti tra oggetti e streaming: collegati nella stessa cella, collegati alla scena principale lasciati lì.
/// I riferimenti si fanno con un LODGroup, che punta ai renderer che gli si danno.
/// </summary>
public sealed class CityStreamingReferencesTests
{
    private readonly List<GameObject> created = new List<GameObject>();
    private Transform furniture, roads;
    private Scene scene;

    [SetUp]
    public void SetUp()
    {
        // Scena a parte: si guardano i riferimenti solo qui, non nella scena aperta dall'utente.
        scene = StreamingTestScenes.NewAdditive("References");
        furniture = Root("Furniture");
        roads = Root("Roads");
    }

    [OneTimeTearDown]
    public void OneTimeTearDown() => StreamingTestScenes.Cleanup();

    [TearDown]
    public void TearDown()
    {
        foreach (GameObject go in created) if (go != null) Object.DestroyImmediate(go);
        created.Clear();
        StreamingTestScenes.Close(scene);
    }

    private Transform Root(string name)
    {
        var go = new GameObject(name);
        SceneManager.MoveGameObjectToScene(go, scene);
        created.Add(go);
        return go.transform;
    }

    private static GameObject Unit(string name, Transform parent, Vector3 position)
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = name;
        cube.transform.SetParent(parent, false);
        cube.transform.position = position;
        return cube;
    }

    /// <summary><paramref name="from"/> punta ai renderer di <paramref name="to"/>.</summary>
    private static void Link(GameObject from, GameObject to)
    {
        // Niente "??": nell'Editor GetComponent restituisce un oggetto "finto null" che l'operatore non riconosce.
        if (!from.TryGetComponent(out LODGroup group)) group = from.AddComponent<LODGroup>();
        group.SetLODs(new[] { new LOD(0.1f, to.GetComponentsInChildren<Renderer>()) });
    }

    private CityStreamingPartition Partition(bool checkReferences = true, params Transform[] extraRoots)
    {
        var roots = new List<Transform> { furniture, roads };
        roots.AddRange(extraRoots);
        return CityStreamingPartitioner.Partition(roots, 200f, new List<CityStreamingRule>
        {
            new CityStreamingRule("Roads", CityStreamingLayer.Base),
            new CityStreamingRule("Furniture", CityStreamingLayer.Detail),
        }, checkReferences);
    }

    private static CityStreamingUnit UnitOf(CityStreamingPartition partition, GameObject go) =>
        partition.units.Find(u => u.gameObject == go);

    [Test]
    public void LinkedObjectsEndUpInTheSameCellOfTheMorePersistentLayer()
    {
        GameObject lamp = Unit("Lamp", furniture, new Vector3(50f, 0f, 50f));      // Detail, cella 0,0
        GameObject road = Unit("Road", roads, new Vector3(350f, 0f, 50f));          // Base, cella 1,0
        GameObject alone = Unit("Bench", furniture, new Vector3(650f, 0f, 50f));    // Detail, cella 3,0
        Link(lamp, road);

        CityStreamingPartition partition = Partition();

        Assert.That(partition.linkedGroups, Is.EqualTo(1));
        Assert.That(partition.pinned, Is.Empty);
        CityStreamingUnit l = UnitOf(partition, lamp), r = UnitOf(partition, road);
        Assert.That(l.layer, Is.EqualTo(CityStreamingLayer.Base));
        Assert.That(l.cell, Is.EqualTo(r.cell));
        Assert.That(l.cell, Is.EqualTo(new Vector2Int(1, 0)), "centro del gruppo: x = 200");
        Assert.That(partition.GetCell(CityStreamingLayer.Base, new Vector2Int(1, 0)).units.Count, Is.EqualTo(2));
        Assert.That(UnitOf(partition, alone).cell, Is.EqualTo(new Vector2Int(3, 0)), "gli altri non cambiano");
    }

    [Test]
    public void ObjectsReferencingTheMainSceneStayThereWithTheirGroup()
    {
        Transform manager = Root("Manager");
        GameObject lamp = Unit("Lamp", furniture, new Vector3(50f, 0f, 50f));
        GameObject pole = Unit("Pole", furniture, new Vector3(450f, 0f, 50f));
        GameObject other = Unit("Other", furniture, new Vector3(850f, 0f, 50f));
        GameObject managerMesh = Unit("Marker", manager, Vector3.zero);
        Link(lamp, managerMesh); // verso un oggetto che non si sposta
        Link(pole, lamp);        // collegato al primo

        CityStreamingPartition partition = Partition(true, manager);

        Assert.That(partition.pinned.ConvertAll(p => p.gameObject), Is.EquivalentTo(new[] { lamp, pole }));
        Assert.That(partition.pinned.Find(p => p.gameObject == lamp).reason, Does.Contain("Manager/Marker"));
        Assert.That(UnitOf(partition, lamp), Is.Null, "non va in nessuna cella");
        Assert.That(UnitOf(partition, pole), Is.Null);
        Assert.That(UnitOf(partition, other), Is.Not.Null);
        Assert.That(partition.ToReport(), Does.Contain("restano nella scena principale"));
    }

    [Test]
    public void ObjectsReferencedFromTheMainSceneStayThere()
    {
        Transform manager = Root("Manager");
        GameObject lamp = Unit("Lamp", furniture, new Vector3(50f, 0f, 50f));
        var controller = new GameObject("Controller");
        controller.transform.SetParent(manager, false);
        Link(controller, lamp);

        CityStreamingPartition partition = Partition(true, manager);

        Assert.That(partition.pinned.Count, Is.EqualTo(1));
        Assert.That(partition.pinned[0].gameObject, Is.SameAs(lamp));
        Assert.That(partition.pinned[0].reason, Does.Contain("Manager/Controller"));
    }

    [Test]
    public void ReferencesInsideOneObjectAreFine()
    {
        GameObject lamp = Unit("Lamp", furniture, new Vector3(50f, 0f, 50f));
        GameObject bulb = Unit("Bulb", lamp.transform, new Vector3(50f, 3f, 50f));
        Link(lamp, bulb);

        CityStreamingPartition partition = Partition();

        Assert.That(partition.pinned, Is.Empty);
        Assert.That(partition.linkedGroups, Is.EqualTo(0));
        Assert.That(UnitOf(partition, lamp), Is.Not.Null);
    }

    [Test]
    public void ReferencesCanBeIgnored()
    {
        GameObject lamp = Unit("Lamp", furniture, new Vector3(50f, 0f, 50f));
        GameObject road = Unit("Road", roads, new Vector3(350f, 0f, 50f));
        Link(lamp, road);

        CityStreamingPartition partition = Partition(false);

        Assert.That(partition.linkedGroups, Is.EqualTo(0));
        Assert.That(UnitOf(partition, lamp).layer, Is.EqualTo(CityStreamingLayer.Detail));
        Assert.That(UnitOf(partition, lamp).cell, Is.EqualTo(Vector2Int.zero));
    }

    [Test]
    public void ChildrenOfGeneratorsThatRecreateThemStayInTheMainScene()
    {
        // Al posto della Spline di GeNa (che qui non c'è) un componente qualsiasi dichiarato come generatore.
        const string generatorType = "UnityEngine.AudioSource";
        CityStreamingReferences.GeneratorTypes.Add(generatorType);
        try
        {
            var spline = new GameObject("Spline");
            spline.transform.SetParent(roads, false);
            spline.AddComponent<AudioSource>();
            var meshes = new GameObject("Road Meshes");
            meshes.transform.SetParent(spline.transform, false);
            GameObject road1 = Unit("Road Mesh_1", meshes.transform, new Vector3(50f, 0f, 50f));
            GameObject road2 = Unit("Road Mesh_2", meshes.transform, new Vector3(450f, 0f, 50f));
            GameObject lamp = Unit("Lamp", furniture, new Vector3(50f, 0f, 50f));

            CityStreamingPartition partition = Partition();

            Assert.That(partition.pinned.ConvertAll(p => p.gameObject), Is.EquivalentTo(new[] { road1, road2 }));
            Assert.That(partition.pinned[0].reason, Does.Contain("ricrea"));
            Assert.That(UnitOf(partition, lamp), Is.Not.Null);
            Assert.That(partition.PinnedReport(), Does.Contain("2 oggetti"), "raggruppati per motivo");
        }
        finally
        {
            CityStreamingReferences.GeneratorTypes.Remove(generatorType);
        }
    }

    [Test]
    public void CellScenesAreNamedAfterTheCity()
    {
        var city = new GameObject("Meridian Prova");
        created.Add(city);
        var manager = city.AddComponent<BSCCityBuilder.Management.CityManager>();

        Assert.That(CityStreamingBaker.ScenePrefix(manager), Is.EqualTo("Meridian Prova_"));
        Assert.That(CityStreamingBaker.ScenePath("Assets/X", CityStreamingBaker.ScenePrefix(manager),
                CityStreamingLayer.Buildings, new Vector2Int(3, -6)),
            Is.EqualTo("Assets/X/Meridian Prova_Buildings_3_-6.unity"));
        city.name = "Città: nuova?";
        Assert.That(CityStreamingBaker.ScenePrefix(manager), Does.Not.Contain(":").And.Not.Contain("?"));
    }
}
}
