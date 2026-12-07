using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Editor.Roads.GeNa;

namespace BSCCityBuilder.Editor.Tests
{
/// <summary>
/// Strade GeNa dai tratti dritti: restano sull'asse dei segmenti (prima lo Smooth di GeNa gonfiava un anello di
/// quattro strade di 4–5 m verso l'esterno). Solo dove si incontrano due strade dritte che fanno angolo i tratti
/// si fermano poco prima del nodo e una curva corta raccorda l'angolo.
/// </summary>
public sealed class GeNaCurveHandlesTests
{
    private static RoadPathBuildData Path(int start, int end, params Vector3[] points) =>
        new RoadPathBuildData { startNodeId = start, endNodeId = end, points = points, width = 6.5f };

    private static Dictionary<int, float> Cuts(float cut, params RoadPathBuildData[] paths) =>
        GeNaRoadMeshGenerationEngine.CornerCuts(
            GeNaRoadMeshGenerationEngine.CollectCornerDirections(new List<RoadPathBuildData>(paths), null), cut);

    [Test]
    public void ACornerBetweenTwoStraightRoadsIsCutAtTheSameDistanceOnBothSides()
    {
        var first = Path(0, 1, new Vector3(-30f, 0f, 0f), Vector3.zero);
        var second = Path(1, 2, Vector3.zero, new Vector3(0f, 0f, 30f));
        Dictionary<int, float> cuts = Cuts(2.6f, first, second);

        Assert.That(GeNaRoadMeshGenerationEngine.CornerCut(first, false, cuts, out Vector3 end), Is.True);
        Assert.That(GeNaRoadMeshGenerationEngine.CornerCut(second, true, cuts, out Vector3 start), Is.True);
        Assert.That(Vector3.Distance(end, new Vector3(-2.6f, 0f, 0f)), Is.LessThan(1e-4f));
        Assert.That(Vector3.Distance(start, new Vector3(0f, 0f, 2.6f)), Is.LessThan(1e-4f));
        Assert.That(GeNaRoadMeshGenerationEngine.CornerCut(first, true, cuts, out _), Is.False, "estremo libero");
    }

    [Test]
    public void IntersectionsStraightRoadsCurvesAndRoundaboutsAreNotCut()
    {
        // Incrocio a tre (nodo 0), prosecuzione dritta (nodo 4), strada curva (nodo 6), braccio di rotatoria (nodo 8).
        var paths = new List<RoadPathBuildData>
        {
            Path(0, 1, Vector3.zero, new Vector3(30f, 0f, 0f)),
            Path(0, 2, Vector3.zero, new Vector3(0f, 0f, 30f)),
            Path(0, 3, Vector3.zero, new Vector3(0f, 0f, -30f)),
            Path(5, 4, new Vector3(100f, 0f, 0f), new Vector3(130f, 0f, 0f)),
            Path(4, 7, new Vector3(130f, 0f, 0f), new Vector3(160f, 0f, 0f)),
            Path(9, 6, new Vector3(200f, 0f, 0f), new Vector3(230f, 0f, 0f)),
            new RoadPathBuildData
            {
                startNodeId = 6, endNodeId = 10, hasBezierControls = true,
                points = new[] { new Vector3(230f, 0f, 0f), new Vector3(230f, 0f, 30f) },
                controlPointA = new Vector3(240f, 0f, 10f), controlPointB = new Vector3(240f, 0f, 20f)
            },
            Path(11, 8, new Vector3(300f, 0f, 0f), new Vector3(330f, 0f, 0f)),
        };
        var rings = new List<GeNaRoadMeshGenerationEngine.RoundaboutRingNodeIds>
        {
            new GeNaRoadMeshGenerationEngine.RoundaboutRingNodeIds(new[] { 8 })
        };
        Dictionary<int, float> cuts = GeNaRoadMeshGenerationEngine.CornerCuts(
            GeNaRoadMeshGenerationEngine.CollectCornerDirections(paths, rings), 2.6f);

        Assert.That(cuts, Is.Empty);
    }

    [Test]
    public void CurveMorbideOffKeepsSharpCorners()
    {
        var first = Path(0, 1, new Vector3(-30f, 0f, 0f), Vector3.zero);
        var second = Path(1, 2, Vector3.zero, new Vector3(0f, 0f, 30f));

        Assert.That(Cuts(0f, first, second), Is.Empty);
    }

    [Test]
    public void ShortRoadsGiveAtMostAFractionOfTheirLengthToTheCorner()
    {
        var first = Path(0, 1, new Vector3(-5f, 0f, 0f), Vector3.zero);
        var second = Path(1, 2, Vector3.zero, new Vector3(0f, 0f, 30f));

        Assert.That(Cuts(4f, first, second)[1], Is.EqualTo(2f).Within(1e-4f));
    }

    [Test]
    public void TheCornerCurveIsAQuarterCircleAtARightAngle()
    {
        Vector3 a = new Vector3(-3f, 0f, 0f), vertex = Vector3.zero, b = new Vector3(0f, 0f, 3f);
        GeNaRoadMeshGenerationEngine.CornerControls(a, vertex, b, out Vector3 controlA, out Vector3 controlB);

        // Centro dell'arco in (-3, 0, 3), raggio 3: ogni punto della curva sta a 3 m dal centro.
        Vector3 centre = new Vector3(-3f, 0f, 3f);
        for (int s = 0; s <= 10; s++)
        {
            float t = s / 10f, u = 1f - t;
            Vector3 p = u * u * u * a + 3f * u * u * t * controlA + 3f * u * t * t * controlB + t * t * t * b;
            Assert.That(Vector3.Distance(p, centre), Is.EqualTo(3f).Within(0.01f));
        }
    }
}
}
