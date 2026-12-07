using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Config;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Editor.Plugins.Default;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Sezione stradale, marciapiedi e segnaletica; isolati rettangolari (preset Manhattan).</summary>
public sealed class RoadDetailGeometryTests
{
    private readonly List<Object> disposables = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        CityTerrain.OverrideSampler = null;
        for (int i = 0; i < disposables.Count; i++)
            if (disposables[i] != null) Object.DestroyImmediate(disposables[i]);
        disposables.Clear();
    }

    [Test]
    public void RoadProfile_CrossSectionDefinesWidthAndBlockInset()
    {
        RoadProfile profile = Create<RoadProfile>();
        profile.useCrossSection = true;
        profile.lanesPerDirection = 2;
        profile.laneWidth = 3.25f;
        profile.parkingLaneWidth = 2.4f;
        profile.sidewalkWidth = 5f;
        profile.blockInset = 1f;
        profile.ApplyCrossSection();

        Assert.That(profile.roadWidth, Is.EqualTo(4 * 3.25f + 2 * 2.4f).Within(1e-4f));
        Assert.That(profile.BlockSideInset, Is.EqualTo(6f).Within(1e-4f));
        Assert.That(profile.TotalWidth, Is.EqualTo(profile.roadWidth + 10f).Within(1e-4f));

        profile.oneWay = true;
        profile.ApplyCrossSection();
        Assert.That(profile.TotalLanes, Is.EqualTo(2));
    }

    [Test]
    public void FourWayCrossing_BuildsCornersCrosswalksAndCoverage()
    {
        RoadDetailResult result = RoadDetailGeometry.Build(new List<RoadDetailPath>
        {
            Path(0, 1, Avenue(), new Vector3(0, 0, 0), new Vector3(0, 0, 70)),
            Path(0, 2, Avenue(), new Vector3(0, 0, 0), new Vector3(0, 0, -70)),
            Path(0, 3, Street(), new Vector3(0, 0, 0), new Vector3(70, 0, 0)),
            Path(4, 0, Street(), new Vector3(-70, 0, 0), new Vector3(0, 0, 0)),
        });

        Assert.That(result.sidewalkCorners, Is.EqualTo(4));
        Assert.That(result.crosswalks, Is.EqualTo(4));
        Assert.That(result.junctionCoverage.ContainsKey(0), Is.True);
        Assert.That(result.junctionCoverage[0].Count, Is.GreaterThanOrEqualTo(8));
        Assert.That(result.meshes.Exists(m => m.kind == RoadDetailKind.CenterLine), Is.True);
        AssertTopFacesUp(result);
    }

    [Test]
    public void Sidewalks_NeverCoverTheCarriageway()
    {
        var paths = new List<RoadDetailPath>
        {
            Path(30, 31, Avenue(), new Vector3(0, 0, -70), new Vector3(0, 0, 0)),
            Path(31, 32, Street(), new Vector3(0, 0, 0), new Vector3(-30, 0, 65)),
            Path(31, 33, Street(), new Vector3(0, 0, 0), new Vector3(30, 0, 65)),
        };
        RoadDetailResult result = RoadDetailGeometry.Build(paths);

        foreach (RoadDetailMesh mesh in result.meshes)
        {
            if (mesh.kind != RoadDetailKind.Sidewalk) continue;
            for (int t = 0; t < mesh.triangles.Count; t += 3)
            {
                Vector3 centre = (mesh.vertices[mesh.triangles[t]] + mesh.vertices[mesh.triangles[t + 1]] +
                                  mesh.vertices[mesh.triangles[t + 2]]) / 3f;
                foreach (RoadDetailPath path in paths)
                    Assert.That(DistanceToPolyline(centre, path.points),
                        Is.GreaterThan(path.section.roadWidth * 0.5f - 0.3f));
            }
        }
        AssertTopFacesUp(result);
    }

    [Test]
    public void NarrowFork_SidewalksStopAtTheOtherRoadAndCoverTheIsland()
    {
        // Due strade a 24°: i marciapiedi interni si incontrerebbero oltre metà tratto. Prima non venivano
        // tagliati e attraversavano l'altra strada fino al nodo, incrociandosi a X.
        var paths = new List<RoadDetailPath>
        {
            Path(40, 41, Avenue(), new Vector3(0, 0, -70), new Vector3(0, 0, 0)),
            Path(41, 42, Street(), new Vector3(0, 0, 0), new Vector3(-12.5f, 0, 58.7f)),
            Path(41, 43, Street(), new Vector3(0, 0, 0), new Vector3(12.5f, 0, 58.7f)),
        };
        RoadDetailResult result = RoadDetailGeometry.Build(paths);

        foreach (RoadDetailMesh mesh in result.meshes)
        {
            if (mesh.kind != RoadDetailKind.Sidewalk) continue;
            for (int t = 0; t < mesh.triangles.Count; t += 3)
            {
                Vector3 centre = (mesh.vertices[mesh.triangles[t]] + mesh.vertices[mesh.triangles[t + 1]] +
                                  mesh.vertices[mesh.triangles[t + 2]]) / 3f;
                foreach (RoadDetailPath path in paths)
                    Assert.That(DistanceToPolyline(centre, path.points),
                        Is.GreaterThan(path.section.roadWidth * 0.5f - 0.05f), "marciapiede sulla carreggiata");
            }
        }
        Assert.That(SidewalkCovers(result, new Vector2(0f, 40f)), Is.True, "isola tra le due strade");
        AssertTopFacesUp(result);
    }

    [Test]
    public void Corner_InnerEdgeIsRoundedLikeTheCurb()
    {
        // Incrocio a 90° tra strade uguali: il bordo interno dell'angolo è un arco concentrico al cordolo
        // (raggio r - s), non lo spigolo vivo delle due linee interne.
        var paths = new List<RoadDetailPath>
        {
            Path(50, 51, Street(), new Vector3(0, 0, 0), new Vector3(0, 0, 70)),
            Path(50, 52, Street(), new Vector3(0, 0, 0), new Vector3(70, 0, 0)),
            Path(53, 50, Street(), new Vector3(-70, 0, 0), new Vector3(0, 0, 0)),
            Path(54, 50, Street(), new Vector3(0, 0, -70), new Vector3(0, 0, 0)),
        };
        RoadDetailResult result = RoadDetailGeometry.Build(paths);

        RoadCrossSection section = paths[0].section;
        float hw = section.roadWidth * 0.5f, s = section.sidewalkWidth;
        float r = Mathf.Min(section.curbRadius, s * 3f);
        Assume.That(r, Is.GreaterThan(0.01f));
        float innerRadius = Mathf.Max(r - s, 1f);
        float edge = hw + s + innerRadius;
        var centre = new Vector2(edge, edge);
        Vector2 diagonal = new Vector2(1f, 1f).normalized;

        Assert.That(SidewalkCovers(result, centre - diagonal * innerRadius * 1.15f), Is.True,
            "la punta dello spigolo vivo ora è marciapiede: il bordo interno gira attorno al centro");
        Assert.That(SidewalkCovers(result, centre - diagonal * innerRadius * 0.85f), Is.False,
            "dentro l'arco interno c'è l'isolato, non marciapiede");
        AssertTopFacesUp(result);
    }

    [Test]
    public void WideAndNarrowRoadsAtObtuseAngle_CornerHasNoGap()
    {
        // Il cordolo dell'avenue incontra quello della street oltre il nodo:
        // il pezzo d'angolo deve coprire il tratto di marciapiede tra nodo e raccordo.
        RoadDetailResult result = RoadDetailGeometry.Build(new List<RoadDetailPath>
        {
            Path(30, 31, Avenue(), new Vector3(0, 0, -70), new Vector3(0, 0, 0)),
            Path(31, 32, Street(), new Vector3(0, 0, 0), new Vector3(-30, 0, 65)),
            Path(31, 33, Street(), new Vector3(0, 0, 0), new Vector3(30, 0, 65)),
        });

        Assert.That(SidewalkCovers(result, new Vector2(-11.4f, 2f)), Is.True);
        Assert.That(SidewalkCovers(result, new Vector2(11.4f, 2f)), Is.True);
    }

    [Test]
    public void ProfileWithoutSidewalks_OnlyProducesMarkings()
    {
        RoadCrossSection highway = new RoadCrossSection
        {
            roadWidth = 21.5f, lanesPerDirection = 3, laneWidth = 3.25f, medianWidth = 2f,
            laneMarkings = true, crosswalks = false, crosswalkWidth = 3f
        };
        RoadDetailResult result = RoadDetailGeometry.Build(new List<RoadDetailPath>
        {
            Path(0, 1, highway, new Vector3(-70, 0, 0), new Vector3(70, 0, 0)),
        });

        Assert.That(result.meshes.Exists(m => m.kind == RoadDetailKind.Sidewalk), Is.False);
        Assert.That(result.meshes.Exists(m => m.kind == RoadDetailKind.Curb), Is.False);
        Assert.That(result.meshes.Exists(m => m.kind == RoadDetailKind.Marking && m.triangles.Count > 0), Is.True);
        Assert.That(result.crosswalks, Is.EqualTo(0));
    }

    [Test]
    public void ManhattanPreset_ProducesRectangularBlocks()
    {
        RoadProfile avenue = Create<RoadProfile>();
        avenue.hierarchyLevel = RoadHierarchyLevel.MainRoad;
        avenue.roadWidth = 17.8f;
        RoadProfile street = Create<RoadProfile>();
        street.hierarchyLevel = RoadHierarchyLevel.LocalStreet;
        street.roadWidth = 11.3f;

        AmericanCityConfig config = Create<AmericanCityConfig>();
        config.ResetToManhattanDefaults();
        config.maxGenerationRadius = 700f;
        config.localStreetMaxRadius = 700f;
        // Celle di 480 × 535 m: con "solo celle chiuse" ne servirebbero almeno 719 m di raggio.
        config.onlyClosedCells = false;
        // Il preset varia del 3% la spaziatura di ogni cella: con più celle per riga le street di celle vicine
        // si sfalsano di qualche metro. Qui si controlla la griglia di base, quindi senza variazione.
        config.blockSizeVariation = 0f;
        config.majorGridProfile = avenue;
        config.localAvenueProfile = avenue;
        config.localStreetProfile = street;
        CityTerrain.OverrideSampler = new FunctionTerrainSampler((x, z) => 0f);

        var managerObject = new GameObject("Manhattan Road Test");
        disposables.Add(managerObject);
        CityData data = Create<CityData>();
        CityManager manager = managerObject.AddComponent<CityManager>();
        manager.SetCityData(data);
        new AmericanRoadNetworkPlugin().GenerateRoadNetwork(
            new CityGenerationContext { manager = manager, cityData = data, config = config });

        // Le strade lungo X (street + griglia principale) distano ~107 m in Z;
        // quelle lungo Z (avenue) distano ~160 m in X.
        var streetZ = new List<float>();
        var avenueX = new List<float>();
        foreach (CitySegment segment in data.segments)
        {
            CityNode a = data.GetNode(segment.nodeA_ID);
            CityNode b = data.GetNode(segment.nodeB_ID);
            if (a == null || b == null) continue;
            Vector3 d = b.position - a.position;
            if (Mathf.Abs(d.z) < 0.5f) AddDistinct(streetZ, a.position.z);
            else if (Mathf.Abs(d.x) < 0.5f) AddDistinct(avenueX, a.position.x);
            if (Mathf.Abs(d.x) < 0.5f && segment.roadProfile == street) Assert.Fail("Una street corre lungo Z: atteso il profilo avenue.");
        }

        AssertSpacing(streetZ, 535f / 5f, 12f);
        AssertSpacing(avenueX, 160f, 12f);
    }

    [Test]
    public void JunctionOnAHill_CornersFollowTheArmsWithoutSteps()
    {
        // Nodo in cima a un dosso: le quattro strade scendono di 1 m in 70 m. Prima gli angoli erano piani alla
        // quota del nodo e il marciapiede dritto, che segue la strada, ripartiva 20 cm più in basso.
        RoadDetailResult result = RoadDetailGeometry.Build(new List<RoadDetailPath>
        {
            Path(0, 1, Avenue(), new Vector3(0, 1, 0), new Vector3(0, 0, 70)),
            Path(0, 2, Avenue(), new Vector3(0, 1, 0), new Vector3(0, 0, -70)),
            Path(0, 3, Street(), new Vector3(0, 1, 0), new Vector3(70, 0, 0)),
            Path(4, 0, Street(), new Vector3(-70, 0, 0), new Vector3(0, 1, 0)),
        });
        Assert.That(result.sidewalkCorners, Is.EqualTo(4));

        // Stesso punto in pianta (giunzione angolo / marciapiede dritto): stessa quota.
        var seams = new Dictionary<Vector2Int, Vector2>();
        float lift = Avenue().curbHeight;
        foreach (RoadDetailMesh mesh in result.meshes)
        {
            if (mesh.kind != RoadDetailKind.Sidewalk) continue;
            foreach (Vector3 v in mesh.vertices)
            {
                var key = new Vector2Int(Mathf.RoundToInt(v.x * 100f), Mathf.RoundToInt(v.z * 100f));
                seams[key] = seams.TryGetValue(key, out Vector2 range)
                    ? new Vector2(Mathf.Min(range.x, v.y), Mathf.Max(range.y, v.y))
                    : new Vector2(v.y, v.y);
                Assert.That(v.y, Is.LessThan(1f + lift - 0.05f), "il marciapiede non resta alla quota del nodo");
            }
        }
        foreach (KeyValuePair<Vector2Int, Vector2> seam in seams)
            Assert.That(seam.Value.y - seam.Value.x, Is.LessThan(0.01f), "gradino in " + seam.Key);
    }

    [Test]
    public void JunctionHeightField_FollowsEachArmAndKeepsTheNodeHeight()
    {
        var field = new JunctionHeightField(new Vector3(0f, 1f, 0f));
        field.AddArm(new[] { new Vector3(0, 1, 0), new Vector3(0, 0, 50) }, true);
        field.AddArm(new[] { new Vector3(50, 3, 0), new Vector3(0, 1, 0) }, false);

        Assert.That(field.At(Vector2.zero), Is.EqualTo(1f).Within(1e-4f));
        Assert.That(field.At(new Vector2(0f, 10f)), Is.EqualTo(0.8f).Within(1e-3f), "lungo il primo ramo");
        Assert.That(field.At(new Vector2(10f, 0f)), Is.EqualTo(1.4f).Within(1e-3f), "lungo il secondo ramo");
        Assert.That(field.At(new Vector2(2f, 10f)), Is.EqualTo(0.8f).Within(0.01f), "vicino al primo ramo conta quello");
        float between = field.At(new Vector2(10f, 10f));
        Assert.That(between, Is.InRange(0.8f, 1.4f));
    }

    // ── Helper ───────────────────────────────────────────────────────────────

    private T Create<T>() where T : ScriptableObject
    {
        T instance = ScriptableObject.CreateInstance<T>();
        disposables.Add(instance);
        return instance;
    }

    private static int nextSegment;

    private static RoadDetailPath Path(int start, int end, RoadCrossSection section, params Vector3[] points)
    {
        return new RoadDetailPath
        {
            segmentId = nextSegment++, startNodeId = start, endNodeId = end,
            points = points, section = section, key = "test"
        };
    }

    private static RoadCrossSection Avenue()
    {
        return new RoadCrossSection
        {
            roadWidth = 17.8f, sidewalkWidth = 5f, curbHeight = 0.15f, curbRadius = 4f, lanesPerDirection = 2,
            laneWidth = 3.25f, parkingLaneWidth = 2.4f, laneMarkings = true, crosswalks = true, crosswalkWidth = 3.5f
        };
    }

    private static RoadCrossSection Street()
    {
        return new RoadCrossSection
        {
            roadWidth = 11.3f, sidewalkWidth = 4f, curbHeight = 0.15f, curbRadius = 4f, lanesPerDirection = 1,
            laneWidth = 3.25f, parkingLaneWidth = 2.4f, laneMarkings = true, crosswalks = true, crosswalkWidth = 3f
        };
    }

    private static void AssertTopFacesUp(RoadDetailResult result)
    {
        foreach (RoadDetailMesh mesh in result.meshes)
        {
            Assert.That(mesh.uvs.Count, Is.EqualTo(mesh.vertices.Count));
            for (int t = 0; t < mesh.triangles.Count; t += 3)
            {
                Vector3 a = mesh.vertices[mesh.triangles[t]];
                Vector3 n = Vector3.Cross(mesh.vertices[mesh.triangles[t + 1]] - a, mesh.vertices[mesh.triangles[t + 2]] - a);
                Assert.That(n.magnitude, Is.GreaterThan(1e-6f), mesh.kind + " triangolo degenere");
                if (Mathf.Abs(n.normalized.y) > 0.5f)
                    Assert.That(n.y, Is.GreaterThan(0f), mesh.kind + " faccia orizzontale rivolta verso il basso");
            }
        }
    }

    private static bool SidewalkCovers(RoadDetailResult result, Vector2 point)
    {
        foreach (RoadDetailMesh mesh in result.meshes)
        {
            if (mesh.kind != RoadDetailKind.Sidewalk) continue;
            for (int t = 0; t < mesh.triangles.Count; t += 3)
            {
                Vector3 a = mesh.vertices[mesh.triangles[t]], b = mesh.vertices[mesh.triangles[t + 1]], c = mesh.vertices[mesh.triangles[t + 2]];
                float d1 = Side(point, a, b), d2 = Side(point, b, c), d3 = Side(point, c, a);
                bool negative = d1 < 0f || d2 < 0f || d3 < 0f;
                bool positive = d1 > 0f || d2 > 0f || d3 > 0f;
                if (!(negative && positive)) return true;
            }
        }
        return false;
    }

    private static float Side(Vector2 p, Vector3 a, Vector3 b)
    {
        return (p.x - b.x) * (a.z - b.z) - (a.x - b.x) * (p.y - b.z);
    }

    private static float DistanceToPolyline(Vector3 p, IReadOnlyList<Vector3> points)
    {
        float best = float.MaxValue;
        var q = new Vector2(p.x, p.z);
        for (int i = 0; i < points.Count - 1; i++)
        {
            var a = new Vector2(points[i].x, points[i].z);
            var b = new Vector2(points[i + 1].x, points[i + 1].z);
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            best = Mathf.Min(best, (a + ab * t - q).magnitude);
        }
        return best;
    }

    private static void AddDistinct(List<float> values, float value)
    {
        for (int i = 0; i < values.Count; i++)
            if (Mathf.Abs(values[i] - value) < 1f) return;
        values.Add(value);
    }

    private static void AssertSpacing(List<float> values, float expected, float tolerance)
    {
        values.Sort();
        Assert.That(values.Count, Is.GreaterThanOrEqualTo(4));
        for (int i = 1; i < values.Count; i++)
            Assert.That(values[i] - values[i - 1], Is.EqualTo(expected).Within(tolerance),
                "spaziatura tra " + values[i - 1] + " e " + values[i]);
    }
}
}
