using NUnit.Framework;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Kit;
using BSCCityBuilder.Editor.Tools;

namespace BSCCityBuilder.Editor.Tools.Tests
{
/// <summary>Asse del davanti dei prefab, controllo dei prefab, forma degli edifici proposti, verifica città.</summary>
public sealed class CityPrefabCheckTests
{
    [Test]
    public void ForwardCorrection_TurnsTheDeclaredAxisOntoPlusZ()
    {
        foreach (PrefabForward forward in new[] { PrefabForward.PlusZ, PrefabForward.PlusX, PrefabForward.MinusZ, PrefabForward.MinusX })
        {
            Vector3 front = PrefabForwardUtility.Correction(forward) * PrefabForwardUtility.Axis(forward);
            Assert.That(Vector3.Distance(front, Vector3.forward), Is.LessThan(1e-4f), forward.ToString());
        }
    }

    [Test]
    public void ForwardMismatch_FlagsACarLongOnTheOtherAxis()
    {
        var carAlongX = new Bounds(new Vector3(0f, 0.7f, 0f), new Vector3(4.6f, 1.4f, 1.9f));
        Assert.That(CityPrefabCheck.ForwardMismatch(carAlongX, PrefabForward.PlusZ, "il muso"), Does.Contain("+X o −X"));
        Assert.That(CityPrefabCheck.ForwardMismatch(carAlongX, PrefabForward.MinusX, "il muso"), Is.Null);
        var square = new Bounds(Vector3.zero, new Vector3(1f, 1f, 1.1f));
        Assert.That(CityPrefabCheck.ForwardMismatch(square, PrefabForward.PlusZ, "il davanti"), Is.Null, "oggetti quasi quadrati: nessun giudizio");
    }

    [Test]
    public void Check_FindsFloatingPivotRigidbodyAndMissingCollider()
    {
        var root = new GameObject("Prova");
        try
        {
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 1.5f, 0f); // base a 1 m: galleggia
            Object.DestroyImmediate(body.GetComponent<Collider>());
            root.AddComponent<Rigidbody>();

            var issues = CityPrefabCheck.Check(root, CityPrefabRole.Furniture);
            string all = string.Join("\n", issues.ConvertAll(i => i.message));
            StringAssert.Contains("galleggia", all);
            StringAssert.Contains("Rigidbody", all);
            StringAssert.Contains("Nessun collider", all);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void NarrowBuildingWarning_CatchesStripsNotNormalBuildings()
    {
        var strip = new Bounds(Vector3.zero, new Vector3(3f, 40f, 18f));
        var sliver = new Bounds(Vector3.zero, new Vector3(8f, 20f, 48f));
        var building = new Bounds(Vector3.zero, new Vector3(16f, 40f, 24f));
        Assert.That(CityKitActions.NarrowBuildingWarning(strip), Does.Contain("3"));
        Assert.That(CityKitActions.NarrowBuildingWarning(sliver), Does.Contain("striscia"));
        Assert.That(CityKitActions.NarrowBuildingWarning(building), Is.Empty);
    }

    [Test]
    public void DistanceToSegment_ClampsToTheEnds()
    {
        Assert.That(CityVerifier.DistanceToSegment(new Vector2(5f, 3f), Vector2.zero, new Vector2(10f, 0f)), Is.EqualTo(3f).Within(1e-4f));
        Assert.That(CityVerifier.DistanceToSegment(new Vector2(13f, 4f), Vector2.zero, new Vector2(10f, 0f)), Is.EqualTo(5f).Within(1e-4f));
    }

    [Test]
    public void OuterGroundArea_CoversTheNodesPlusMarginBelowTheLowestRoad()
    {
        var data = ScriptableObject.CreateInstance<CityData>();
        try
        {
            data.nodes.Add(new CityNode(1, new Vector3(-50f, 2f, 10f)));
            data.nodes.Add(new CityNode(2, new Vector3(150f, 0.5f, 210f)));
            var settings = new CityOuterGroundSettings { margin = 100f, depth = 0.1f };
            Assert.That(Editor.Roads.OuterGroundBuilder.TryArea(data, settings, out Rect area, out float y), Is.True);
            Assert.That(area.xMin, Is.EqualTo(-150f).Within(1e-3f));
            Assert.That(area.xMax, Is.EqualTo(250f).Within(1e-3f));
            Assert.That(area.yMin, Is.EqualTo(-90f).Within(1e-3f));
            Assert.That(area.yMax, Is.EqualTo(310f).Within(1e-3f));
            Assert.That(y, Is.EqualTo(0.4f).Within(1e-4f));

            data.nodes.Clear();
            Assert.That(Editor.Roads.OuterGroundBuilder.TryArea(data, settings, out _, out _), Is.False, "senza strade niente suolo");
        }
        finally
        {
            Object.DestroyImmediate(data);
        }
    }
}
}
