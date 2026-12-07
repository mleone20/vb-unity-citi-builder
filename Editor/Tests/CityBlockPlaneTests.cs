using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Editor.Roads;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>
/// Piano inclinato degli isolati: calcolo, allineamento dei lotti e suolo degli spazi aperti che lo segue.
/// </summary>
public sealed class CityBlockPlaneTests
{
    private readonly List<Object> disposables = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < disposables.Count; i++)
            if (disposables[i] != null) Object.DestroyImmediate(disposables[i]);
        disposables.Clear();
    }

    private T Create<T>() where T : ScriptableObject
    {
        T instance = ScriptableObject.CreateInstance<T>();
        disposables.Add(instance);
        return instance;
    }

    /// <summary>y = 10 + 0,05 x − 0,02 z.</summary>
    private static float Slope(float x, float z) => 10f + 0.05f * x - 0.02f * z;

    // ── Calcolo del piano ─────────────────────────────────────────────────────

    [Test]
    public void Fit_RecoversAnInclinedPlane()
    {
        CityBlockPlane plane = CityBlockPlane.Fit(Square(0f, 0f, 100f, 80f, Slope));

        Assert.That(plane.slopeX, Is.EqualTo(0.05f).Within(1e-4f));
        Assert.That(plane.slopeZ, Is.EqualTo(-0.02f).Within(1e-4f));
        foreach (Vector2 p in new[] { new Vector2(0f, 0f), new Vector2(50f, 40f), new Vector2(130f, -20f) })
            Assert.That(plane.HeightAt(p), Is.EqualTo(Slope(p.x, p.y)).Within(1e-3f), "Anche fuori dai punti.");
    }

    [Test]
    public void Fit_IsLeastSquaresOnUnevenPoints()
    {
        // Tre angoli sul piano y = 0, il quarto alzato di 1: il piano passa a metà tra gli scarti.
        var points = new List<Vector3>
        {
            new Vector3(0f, 0f, 0f), new Vector3(10f, 0f, 0f), new Vector3(10f, 1f, 10f), new Vector3(0f, 0f, 10f)
        };
        CityBlockPlane plane = CityBlockPlane.Fit(points);

        Assert.That(plane.y, Is.EqualTo(0.25f).Within(1e-4f), "Al baricentro la quota è la media.");
        Assert.That(plane.slopeX, Is.EqualTo(0.05f).Within(1e-4f));
        Assert.That(plane.slopeZ, Is.EqualTo(0.05f).Within(1e-4f));
    }

    [Test]
    public void Fit_FewOrAlignedPointsGiveAFlatPlaneAtTheMean()
    {
        CityBlockPlane two = CityBlockPlane.Fit(new List<Vector3> { new Vector3(0f, 2f, 0f), new Vector3(10f, 4f, 0f) });
        Assert.That(two.slopeX, Is.EqualTo(0f));
        Assert.That(two.slopeZ, Is.EqualTo(0f));
        Assert.That(two.HeightAt(100f, 100f), Is.EqualTo(3f).Within(1e-4f));

        CityBlockPlane aligned = CityBlockPlane.Fit(new List<Vector3>
        {
            new Vector3(0f, 0f, 0f), new Vector3(10f, 1f, 10f), new Vector3(20f, 2f, 20f)
        });
        Assert.That(aligned.slopeX, Is.EqualTo(0f));
        Assert.That(aligned.slopeZ, Is.EqualTo(0f));
        Assert.That(aligned.y, Is.EqualTo(1f).Within(1e-4f));

        Assert.That(CityBlockPlane.Fit(null).HeightAt(5f, 5f), Is.EqualTo(0f));
    }

    [Test]
    public void Fit_ClampsSteepSlopesKeepingTheDirection()
    {
        CityBlockPlane plane = CityBlockPlane.Fit(Square(0f, 0f, 50f, 50f, (x, z) => 0.6f * x + 0.8f * z));

        float slope = Mathf.Sqrt(plane.slopeX * plane.slopeX + plane.slopeZ * plane.slopeZ);
        Assert.That(slope, Is.EqualTo(CityBlockPlane.MaxSlope).Within(1e-4f));
        Assert.That(plane.slopeX / plane.slopeZ, Is.EqualTo(0.75f).Within(1e-3f), "Stessa direzione di salita.");
    }

    [Test]
    public void Offset_MovesOnlyVertically()
    {
        CityBlockPlane plane = CityBlockPlane.Fit(Square(0f, 0f, 100f, 80f, Slope));
        CityBlockPlane raised = plane.Offset(0.14f);

        Assert.That(raised.HeightAt(20f, 70f) - plane.HeightAt(20f, 70f), Is.EqualTo(0.14f).Within(1e-4f));
        Assert.That(raised.slopeX, Is.EqualTo(plane.slopeX));
        Assert.That(raised.slopeZ, Is.EqualTo(plane.slopeZ));
    }

    [Test]
    public void ForBlock_UsesVerticesThenBuildableArea()
    {
        var block = new CityBlock(1) { vertices = Square(0f, 0f, 100f, 80f, Slope) };
        Assert.That(CityBlockPlane.ForBlock(block).HeightAt(30f, 30f), Is.EqualTo(Slope(30f, 30f)).Within(1e-3f));

        var buildableOnly = new CityBlock(2)
        {
            vertices = new List<Vector3>(),
            buildableVertices = Square(10f, 10f, 90f, 70f, (x, z) => 5f + 0.03f * z)
        };
        CityBlockPlane fallback = CityBlockPlane.ForBlock(buildableOnly);
        Assert.That(fallback.slopeZ, Is.EqualTo(0.03f).Within(1e-4f));
        Assert.That(fallback.HeightAt(0f, 0f), Is.EqualTo(5f).Within(1e-3f));
    }

    [Test]
    public void GroundPlane_IsTheBlockPlaneRaisedByTheGroundHeight()
    {
        var block = new CityBlock(1) { vertices = Square(0f, 0f, 100f, 80f, Slope) };
        var settings = new CityBlockGroundSettings { height = 0.14f };

        CityBlockPlane ground = BlockGroundBuilder.GroundPlane(settings, block);

        Assert.That(ground.HeightAt(60f, 10f), Is.EqualTo(Slope(60f, 10f) + 0.14f).Within(1e-3f));
        Assert.That(BlockGroundBuilder.GroundPlane(null, block).HeightAt(60f, 10f),
            Is.EqualTo(Slope(60f, 10f)).Within(1e-3f));
    }

    // ── Lotti ─────────────────────────────────────────────────────────────────

    [Test]
    public void AlignLots_PutsLotsOnTheirBlockPlane()
    {
        CityData data = Create<CityData>();
        data.blocks.Add(new CityBlock(7) { vertices = Square(0f, 0f, 100f, 80f, Slope) });
        CityLot lot = FlatLot(1, 7, new Vector3(70f, 0f, 20f));
        CityLot orphan = FlatLot(2, 99, new Vector3(30f, 3f, 30f));
        data.lots.Add(lot);
        data.lots.Add(orphan);

        int moved = CityBlockPlane.AlignLots(data);

        Assert.That(moved, Is.EqualTo(1));
        Assert.That(lot.buildingCenter.y, Is.EqualTo(Slope(70f, 20f)).Within(1e-3f));
        foreach (Vector3 v in lot.vertices) Assert.That(v.y, Is.EqualTo(Slope(v.x, v.z)).Within(1e-3f));
        foreach (Vector3 v in lot.parcelVertices) Assert.That(v.y, Is.EqualTo(Slope(v.x, v.z)).Within(1e-3f));
        Assert.That(lot.buildingCenter.x, Is.EqualTo(70f), "Solo la quota cambia.");
        Assert.That(orphan.buildingCenter.y, Is.EqualTo(3f), "Lotto senza isolato: invariato.");

        Assert.That(CityBlockPlane.AlignLots(data), Is.EqualTo(0), "Una seconda volta non sposta nulla.");
        Assert.That(CityBlockPlane.AlignLots(null), Is.EqualTo(0));
    }

    // ── Spazi aperti ──────────────────────────────────────────────────────────

    [Test]
    public void OpenSpace_GroundPathsAndItemsFollowThePlane()
    {
        CityBlockPlane plane = CityBlockPlane.Fit(Square(0f, 0f, 100f, 80f, Slope));
        OpenSpaceStyle park = ParkStyle();
        var area = new OpenSpaceArea { typeId = "park", polygon = Rect(0f, 0f, 100f, 80f), seed = 3, y = -50f, plane = plane };

        OpenSpacePlan plan = OpenSpacePlanner.Plan(new[] { area }, new[] { park }, 1);

        Assert.That(plan.surfaces.Count, Is.GreaterThan(1));
        foreach (OpenSpaceSurface surface in plan.surfaces)
        foreach (Vector3 v in surface.vertices)
        {
            float above = v.y - plane.HeightAt(v) - park.groundHeight;
            if (surface.kind == OpenSpaceSurfaceKind.Ground) Assert.That(above, Is.EqualTo(0f).Within(1e-3f));
            else Assert.That(above, Is.InRange(0f, 0.03f), "Vialetti e piazza appena sopra il suolo.");
        }

        Assert.That(plan.items.Count, Is.GreaterThan(10));
        foreach (OpenSpaceItem item in plan.items)
            Assert.That(item.position.y - plane.HeightAt(item.position) - park.groundHeight, Is.InRange(-1e-3f, 0.03f),
                item.role + " sul suolo inclinato.");
    }

    [Test]
    public void OpenSpace_WithoutPlaneStaysFlatAtY()
    {
        OpenSpaceStyle park = ParkStyle();
        var area = new OpenSpaceArea { typeId = "park", polygon = Rect(0f, 0f, 100f, 80f), seed = 3, y = 4f };

        OpenSpacePlan plan = OpenSpacePlanner.Plan(new[] { area }, new[] { park }, 1);

        foreach (OpenSpaceSurface surface in plan.surfaces)
            if (surface.kind == OpenSpaceSurfaceKind.Ground)
                foreach (Vector3 v in surface.vertices) Assert.That(v.y, Is.EqualTo(4f + park.groundHeight).Within(1e-4f));
        foreach (OpenSpaceItem item in plan.items)
            Assert.That(item.position.y, Is.InRange(4f + park.groundHeight - 1e-4f, 4f + park.groundHeight + 0.03f));
    }

    [Test]
    public void CollectAreas_TypedAreasGetTheBlockPlane()
    {
        CityData data = Create<CityData>();
        var block = new CityBlock(1) { vertices = Square(0f, 0f, 100f, 80f, Slope) };
        block.generatedLayoutAreas = new List<CityBlockLayoutArea>
        {
            new CityBlockLayoutArea { typeId = "park", vertices = CityPolygon2D.ToWorld(Rect(10f, 10f, 60f, 50f), 0f) }
        };
        data.blocks.Add(block);
        OpenSpaceSet set = Create<OpenSpaceSet>();
        set.styles.Add(ParkStyle());

        List<OpenSpaceArea> areas = OpenSpaceHost.CollectAreas(data, set);
        Assert.That(areas.Count, Is.EqualTo(1));
        Assert.That(areas[0].plane.HasValue, Is.True);
        Assert.That(areas[0].plane.Value.HeightAt(40f, 30f), Is.EqualTo(Slope(40f, 30f)).Within(1e-3f));

        var ground = new CityBlockGroundSettings { enabled = true, material = new Material(Shader.Find("Hidden/InternalErrorShader")), height = 0.14f };
        disposables.Add(ground.material);
        List<OpenSpaceArea> filled = OpenSpaceHost.CollectAreas(data, set, ground);
        Assert.That(filled[0].plane.Value.HeightAt(40f, 30f), Is.EqualTo(Slope(40f, 30f) + 0.14f).Within(1e-3f),
            "Con il suolo degli isolati le aree stanno sopra di esso.");
    }

    // ── Aiuti ─────────────────────────────────────────────────────────────────

    private static List<Vector3> Square(float x0, float z0, float x1, float z1, System.Func<float, float, float> height)
    {
        var points = new List<Vector3>();
        foreach (Vector2 p in Rect(x0, z0, x1, z1)) points.Add(new Vector3(p.x, height(p.x, p.y), p.y));
        return points;
    }

    private static List<Vector2> Rect(float x0, float z0, float x1, float z1)
    {
        return new List<Vector2> { new Vector2(x0, z0), new Vector2(x1, z0), new Vector2(x1, z1), new Vector2(x0, z1) };
    }

    private static CityLot FlatLot(int id, int blockId, Vector3 centre)
    {
        var corners = new List<Vector3>
        {
            centre + new Vector3(-5f, 0f, -5f), centre + new Vector3(5f, 0f, -5f),
            centre + new Vector3(5f, 0f, 5f), centre + new Vector3(-5f, 0f, 5f)
        };
        return new CityLot(id, blockId)
        {
            buildingCenter = centre,
            vertices = corners,
            parcelVertices = new List<Vector3>(corners)
        };
    }

    private static OpenSpaceStyle ParkStyle()
    {
        return new OpenSpaceStyle
        {
            typeIds = new List<string> { "park" }, pathLayout = OpenSpacePathLayout.Cross, pathWidth = 3f, pathMinArea = 1000f,
            centerpieces = { null }, plazaRadius = 6f, centerpieceMinArea = 2000f,
            borderPrefabs = { null }, borderSpacing = 2f, borderInset = 0.5f, borderGateMargin = 1f,
            scatter =
            {
                new OpenSpaceScatter { prefabs = { null }, placement = OpenSpaceScatterPlacement.AlongPaths, spacing = 10f,
                    pathOffset = 0.6f, minSpacing = 1f, edgeClearance = 2f, randomYaw = 0f },
                new OpenSpaceScatter { prefabs = { null }, density = 6f, minSpacing = 5f, edgeClearance = 3f, pathClearance = 2f }
            }
        };
    }
}
}
