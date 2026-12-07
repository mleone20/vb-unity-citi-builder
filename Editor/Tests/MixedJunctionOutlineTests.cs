using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Editor.Roads.GeNa;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Contorno degli incroci tra tipi di strada diversi (superficie GeNa).</summary>
public sealed class MixedJunctionOutlineTests
{
    private static MixedJunctionArmInput Arm(float degrees, float halfWidth, float overlap = 0.5f,
        float radius = 4f, float sidewalk = 4f, float length = 100f)
    {
        float r = degrees * Mathf.Deg2Rad;
        return new MixedJunctionArmInput
        {
            direction = new Vector2(Mathf.Cos(r), Mathf.Sin(r)),
            curbHalfWidth = halfWidth,
            overlap = overlap,
            curbRadius = radius,
            sidewalkWidth = sidewalk,
            length = length
        };
    }

    private static float SignedArea(List<Vector2> polygon)
    {
        float area = 0f;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
            area += a.x * b.y - b.x * a.y;
        }
        return area * 0.5f;
    }

    [Test]
    public void CrossOfDifferentWidths_IsCounterClockwiseAndStarShapedFromTheNode()
    {
        var arms = new List<MixedJunctionArmInput>
        {
            Arm(0f, 8.9f), Arm(90f, 5.65f), Arm(180f, 8.9f), Arm(270f, 5.65f)
        };
        MixedJunctionOutlineResult result = MixedJunctionOutline.Build(arms);

        Assert.Greater(result.outline.Count, 8);
        Assert.Greater(SignedArea(result.outline), 0f, "contorno antiorario");
        for (int i = 0; i < result.outline.Count; i++)
        {
            Vector2 a = result.outline[i], b = result.outline[(i + 1) % result.outline.Count];
            Assert.GreaterOrEqual(a.x * b.y - b.x * a.y, -1e-3f, "ogni spicchio del ventaglio dal nodo è orientato bene");
        }
    }

    [Test]
    public void CornerFollowsTheCurbFilletShrunkByTheOverlap()
    {
        // Due rami perpendicolari uguali: il raccordo del cordolo ha centro in (w + r, w + r).
        const float w = 5.65f, r = 4f, overlap = 0.5f;
        var arms = new List<MixedJunctionArmInput>
        {
            Arm(0f, w, overlap, r), Arm(90f, w, overlap, r), Arm(180f, 8.9f, overlap, r), Arm(270f, w, overlap, r)
        };
        MixedJunctionOutlineResult result = MixedJunctionOutline.Build(arms);

        var centre = new Vector2(w + r, w + r);
        int onArc = 0;
        foreach (Vector2 p in result.outline)
        {
            if (p.x <= w || p.y <= w || p.x >= w + r || p.y >= w + r) continue;
            Assert.AreEqual(r - overlap, Vector2.Distance(p, centre), 0.01f);
            onArc++;
        }
        Assert.Greater(onArc, 0, "l'angolo è raccordato, non vivo");
    }

    [Test]
    public void RoadsStopPastTheEndOfTheFillet()
    {
        const float w = 5.65f, r = 4f;
        var arms = new List<MixedJunctionArmInput>
        {
            Arm(0f, 8.9f), Arm(90f, w), Arm(180f, 8.9f)
        };
        MixedJunctionOutlineResult result = MixedJunctionOutline.Build(arms);

        // Il ramo laterale finisce oltre la carreggiata del ramo principale più il raccordo.
        Assert.Greater(result.armExtent[1], 8.9f + r - 0.5f);
        // Il ramo principale finisce oltre metà della laterale più il raccordo.
        Assert.Greater(result.armExtent[0], w + r - 0.5f);
        Assert.Greater(result.armExtent[2], w + r - 0.5f);
    }

    [Test]
    public void RightAngleBend_FilletsInsideAndWrapsTheOuterCorner()
    {
        // Angolo di un isolato su un nodo a due rami: raccordo all'interno, arco attorno al nodo all'esterno.
        const float w = 9.5f, overlap = 0.5f;
        var arms = new List<MixedJunctionArmInput> { Arm(90f, w), Arm(0f, w) };
        MixedJunctionOutlineResult result = MixedJunctionOutline.Build(arms);

        Assert.Greater(SignedArea(result.outline), 0f);
        for (int i = 0; i < result.outline.Count; i++)
        {
            Vector2 a = result.outline[i], b = result.outline[(i + 1) % result.outline.Count];
            Assert.GreaterOrEqual(a.x * b.y - b.x * a.y, -1e-3f);
        }
        Assert.IsTrue(result.outline.Exists(p => Mathf.Abs(p.magnitude - (w + overlap)) < 0.01f && p.x < -1f && p.y < -1f),
            "il lato esterno gira attorno al nodo come il marciapiede");
        foreach (float extent in result.armExtent) Assert.Greater(extent, w);
    }

    [Test]
    public void ShortArms_FallBackToSharpCorners()
    {
        var arms = new List<MixedJunctionArmInput>
        {
            Arm(0f, 5.65f, length: 6f), Arm(90f, 5.65f, length: 6f), Arm(180f, 8.9f), Arm(270f, 5.65f)
        };
        MixedJunctionOutlineResult result = MixedJunctionOutline.Build(arms);
        Assert.Greater(SignedArea(result.outline), 0f);
        Assert.IsTrue(result.outline.Exists(p => Vector2.Distance(p, new Vector2(6.15f, 6.15f)) < 0.01f),
            "angolo vivo all'incrocio dei bordi dell'asfalto");
        for (int i = 0; i < result.outline.Count; i++)
        {
            Vector2 a = result.outline[i], b = result.outline[(i + 1) % result.outline.Count];
            Assert.GreaterOrEqual(a.x * b.y - b.x * a.y, -1e-3f);
        }
        foreach (float extent in result.armExtent) Assert.Greater(extent, 0f);
    }
}
}
