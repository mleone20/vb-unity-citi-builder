using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Components;
using BSCCityBuilder.Plugins;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Area edificabile arretrata per lato e suddivisione in particelle.</summary>
public sealed class CityBlockSubdivisionTests
{
    private readonly List<Object> disposables = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < disposables.Count; i++)
            if (disposables[i] != null) Object.DestroyImmediate(disposables[i]);
        disposables.Clear();
    }

    // ── Inset ────────────────────────────────────────────────────────────────

    [Test]
    public void Inset_UniformAndPerEdgeDistances()
    {
        List<Vector3> square = Rect(0f, 0f, 100f, 100f);
        Assert.That(Area(CityBlockInset.Inset(square, new float[] { 5, 5, 5, 5 })), Is.EqualTo(8100f).Within(0.5f));
        Assert.That(Area(CityBlockInset.Inset(square, new float[] { 5, 10, 5, 10 })), Is.EqualTo(7200f).Within(0.5f));

        var clockwise = new List<Vector3>(square);
        clockwise.Reverse();
        Assert.That(Area(CityBlockInset.Inset(clockwise, new float[] { 5, 5, 5, 5 })), Is.EqualTo(8100f).Within(0.5f),
            "Il verso del poligono non deve cambiare il risultato.");
    }

    [Test]
    public void Inset_CollapsesToEmptyWhenBlockTooSmall()
    {
        Assert.That(CityBlockInset.Inset(Rect(0f, 0f, 10f, 10f), new float[] { 6, 6, 6, 6 }), Is.Empty);
    }

    [Test]
    public void Inset_CollinearEdgesWithDifferentRoadsFormStep()
    {
        // Il lato sud è servito da due strade diverse (4 m e 8 m).
        var polygon = new List<Vector3>
        {
            new Vector3(0, 0, 0), new Vector3(50, 0, 0), new Vector3(100, 0, 0),
            new Vector3(100, 0, 100), new Vector3(0, 0, 100)
        };
        List<Vector3> result = CityBlockInset.Inset(polygon, new float[] { 4, 8, 5, 5, 5 });
        Assert.That(Area(result), Is.EqualTo(45f * 91f + 45f * 87f).Within(0.5f));
        Assert.That(result.Count, Is.EqualTo(6));
    }

    [Test]
    public void Inset_ConcaveLShape()
    {
        var polygon = new List<Vector3>
        {
            new Vector3(0, 0, 0), new Vector3(60, 0, 0), new Vector3(60, 0, 30),
            new Vector3(30, 0, 30), new Vector3(30, 0, 60), new Vector3(0, 0, 60)
        };
        List<Vector3> result = CityBlockInset.Inset(polygon, new float[] { 5, 5, 5, 5, 5, 5 });
        Assert.That(result.Count, Is.EqualTo(6));
        Assert.That(Area(result), Is.EqualTo(50f * 20f + 20f * 30f).Within(0.5f));
    }

    [Test]
    public void SplitByLine_RefusesAmbiguousCuts()
    {
        List<Vector2> square = CityPolygon2D.ToXZ(Rect(0f, 0f, 10f, 10f));
        Assert.That(CityPolygon2D.TrySplitByLine(square, new Vector2(4f, 0f), Vector2.up, 1f,
            out List<Vector2> left, out List<Vector2> right), Is.True);
        Assert.That(Mathf.Abs(CityPolygon2D.SignedArea(left)) + Mathf.Abs(CityPolygon2D.SignedArea(right)),
            Is.EqualTo(100f).Within(0.01f));

        var u = CityPolygon2D.ToXZ(new List<Vector3>
        {
            new Vector3(0, 0, 0), new Vector3(30, 0, 0), new Vector3(30, 0, 30), new Vector3(20, 0, 30),
            new Vector3(20, 0, 10), new Vector3(10, 0, 10), new Vector3(10, 0, 30), new Vector3(0, 0, 30)
        });
        Assert.That(CityPolygon2D.TrySplitByLine(u, new Vector2(0f, 20f), Vector2.right, 1f, out _, out _), Is.False,
            "Un taglio che attraversa il contorno quattro volte produrrebbe pezzi non semplici.");
    }

    // ── Suddivisione ─────────────────────────────────────────────────────────

    [TestCase(40f)]
    [TestCase(90f)]
    [TestCase(160f)]
    public void Subdivide_CoversAreaWithValidParcels(float size)
    {
        var settings = new CityLotSubdivisionSettings();
        List<Vector2> buildable = CityPolygon2D.ToXZ(Rect(0f, 0f, size, size * 0.8f));
        List<CityLotParcel> parcels = CityLotSubdivider.Subdivide(buildable, settings, 1234);

        float total = 0f;
        int interior = 0;
        foreach (CityLotParcel parcel in parcels)
        {
            total += CityPolygon2D.SignedArea(parcel.polygon);
            Assert.That(CityPolygon2D.SignedArea(parcel.polygon), Is.GreaterThan(0f), "Particelle in verso antiorario.");
            Assert.That(CityPolygon2D.IsSimple(parcel.polygon), Is.True);
            if (!parcel.hasFrontage) { interior++; continue; }

            Vector2 direction = (parcel.frontageEnd - parcel.frontageStart).normalized;
            Vector2 inward = CityPolygon2D.LeftNormal(direction);
            float depth = 0f, tMin = float.MaxValue, tMax = float.MinValue;
            foreach (Vector2 v in parcel.polygon)
            {
                depth = Mathf.Max(depth, Vector2.Dot(v - parcel.frontageStart, inward));
                float t = Vector2.Dot(v - parcel.frontageStart, direction);
                tMin = Mathf.Min(tMin, t);
                tMax = Mathf.Max(tMax, t);
            }
            Assert.That(depth, Is.LessThanOrEqualTo(settings.lotDepth * settings.depthTolerance + 0.01f));
            Assert.That(tMax - tMin, Is.LessThanOrEqualTo(settings.lotWidth * settings.widthTolerance + 0.01f));
        }

        Assert.That(total, Is.EqualTo(size * size * 0.8f).Within(1f), "Le particelle coprono l'area senza buchi né sovrapposizioni.");
        if (size >= 160f) Assert.That(interior, Is.GreaterThan(0), "Un blocco grande ha un cortile interno.");
        if (size <= 40f) Assert.That(interior, Is.EqualTo(0), "Un blocco piccolo è tutto affacciato su strada.");
    }

    [Test]
    public void Subdivide_IsDeterministicPerSeed()
    {
        List<Vector2> buildable = CityPolygon2D.ToXZ(Rect(0f, 0f, 90f, 70f));
        var settings = new CityLotSubdivisionSettings();
        Assert.That(Signature(CityLotSubdivider.Subdivide(buildable, settings, 5)),
            Is.EqualTo(Signature(CityLotSubdivider.Subdivide(buildable, settings, 5))));
        Assert.That(Signature(CityLotSubdivider.Subdivide(buildable, settings, 6)),
            Is.Not.EqualTo(Signature(CityLotSubdivider.Subdivide(buildable, settings, 5))));
    }

    [Test]
    public void SubdivisionOperation_PlacesLotsInsideParcels()
    {
        CityData cityData = ScriptableObject.CreateInstance<CityData>();
        // I risultati non devono dipendere dal Terrain eventualmente aperto in scena.
        cityData.terrainAwareGeneration = false;
        disposables.Add(cityData);
        cityData.globalRoadWidth = 6f;
        ZoneType zone = ScriptableObject.CreateInstance<ZoneType>();
        disposables.Add(zone);
        AddPrefab(zone, "Small", new Vector2(8f, 10f));
        AddPrefab(zone, "Large", new Vector2(11f, 16f));

        var operation = ScriptableObject.CreateInstance<SubdivisionBlockLayoutOperation>();
        disposables.Add(operation);
        var profile = ScriptableObject.CreateInstance<BlockLayoutProfile>();
        disposables.Add(profile);
        profile.operations.Add(operation);

        var block = new CityBlock(1) { zoning = zone, vertices = Rect(0f, 0f, 120f, 100f) };
        List<CityLot> lots = CityLotGenerator.GenerateLotsForBlock(
            block, zone, 0, cityData, new DefaultLotSelectionPlugin(), profile);

        Assert.That(block.buildableVertices.Count, Is.GreaterThanOrEqualTo(3), "L'area edificabile viene salvata sul blocco.");
        Assert.That(lots.Count, Is.GreaterThan(4));
        List<Vector2> buildable = CityPolygon2D.ToXZ(block.buildableVertices);
        foreach (CityLot lot in lots)
        {
            Assert.That(lot.assignedPrefab, Is.Not.Null);
            Assert.That(lot.vertices.Count, Is.EqualTo(4));
            Assert.That(lot.parcelVertices.Count, Is.GreaterThanOrEqualTo(3));
            List<Vector2> parcel = CityPolygon2D.ToXZ(lot.parcelVertices);
            Vector2 center = CityPolygon2D.ToXZ(lot.buildingCenter);
            Assert.That(CityPolygon2D.ContainsPoint(parcel, center), Is.True);
            foreach (Vector3 corner in lot.vertices)
            {
                Vector2 p = CityPolygon2D.ToXZ(corner);
                Vector2 probe = p + (center - p).normalized * 0.05f;
                Assert.That(CityPolygon2D.ContainsPoint(parcel, probe), Is.True, "L'impronta resta nella particella.");
                Assert.That(CityPolygon2D.ContainsPoint(buildable, probe), Is.True, "L'impronta resta nell'area edificabile.");
            }
        }
        Assert.That(block.generatedLayoutAreas.Exists(a => a.typeId == "courtyard"), Is.True,
            "Il blocco 120x100 ha un cortile interno.");
    }

    // ── Helper ───────────────────────────────────────────────────────────────

    private void AddPrefab(ZoneType zone, string name, Vector2 footprint)
    {
        var go = new GameObject(name);
        disposables.Add(go);
        CityBuilderPrefab meta = go.AddComponent<CityBuilderPrefab>();
        meta.autoComputeFromRenderers = false;
        meta.footprintSize = footprint;
        zone.buildingPrefabEntries.Add(new ZonePrefabSpawnEntry { prefab = go, spawnProbability = 1f });
    }

    private static List<Vector3> Rect(float x0, float z0, float x1, float z1)
    {
        return new List<Vector3>
        {
            new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1), new Vector3(x0, 0f, z1)
        };
    }

    private static float Area(List<Vector3> polygon)
    {
        return polygon.Count < 3 ? 0f : Mathf.Abs(CityPolygon2D.SignedArea(CityPolygon2D.ToXZ(polygon)));
    }

    private static string Signature(List<CityLotParcel> parcels)
    {
        var parts = new List<string>();
        foreach (CityLotParcel parcel in parcels)
            parts.Add(parcel.polygon[0].x.ToString("F2") + "," + parcel.polygon[0].y.ToString("F2"));
        return string.Join("|", parts);
    }
}
}
