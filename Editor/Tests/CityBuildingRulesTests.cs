using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Streaming;
using BSCCityBuilder.Editor.Kit;
using BSCCityBuilder.Editor.Streaming;
using BSCCityBuilder.Editor.Tools;

namespace BSCCityBuilder.Editor.Buildings.Tests
{
/// <summary>Generatore di edifici per zona: regole, lotti, geometria procedurale, scena, streaming e kit da cartella.</summary>
public sealed class CityBuildingRulesTests
{
    private readonly List<Object> disposables = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        for (int i = disposables.Count - 1; i >= 0; i--)
            if (disposables[i] != null) Object.DestroyImmediate(disposables[i]);
        disposables.Clear();
    }

    // ── Geometria procedurale ────────────────────────────────────────────────

    [Test]
    public void Mesher_HeightFollowsFloorsAndStaysOnTheFootprint()
    {
        ProceduralBuildingSpec spec = Spec(12f, 10f, 5, ProceduralRoof.Flat);
        ProceduralBuildingMeshData data = ProceduralBuildingMesher.Build(spec);

        Assert.That(spec.WallHeight, Is.EqualTo(4f + 4 * 3.2f).Within(1e-4f), "piano terra + 4 interpiani");
        Assert.That(data.height, Is.GreaterThanOrEqualTo(spec.WallHeight + 1f - 1e-3f), "il parapetto sta sopra il solaio");
        Assert.That(data.height, Is.LessThanOrEqualTo(spec.WallHeight + 3.2f), "volumi tecnici bassi");
        Bounds bounds = data.GetBounds();
        Assert.That(bounds.min.y, Is.EqualTo(0f).Within(1e-4f), "l'edificio poggia a terra");
        Assert.That(bounds.extents.x, Is.LessThanOrEqualTo(6f + 0.3f), "sporgenze (cornicione) entro 30 cm");
        Assert.That(bounds.extents.z, Is.LessThanOrEqualTo(5f + 0.3f));
    }

    [TestCase(ProceduralRoof.Flat, ProceduralGroundFloor.Shops, 0, false)]
    [TestCase(ProceduralRoof.Flat, ProceduralGroundFloor.Entrance, 6, false)]
    [TestCase(ProceduralRoof.Gable, ProceduralGroundFloor.Entrance, 0, false)]
    [TestCase(ProceduralRoof.Hip, ProceduralGroundFloor.Entrance, 0, true)]
    [TestCase(ProceduralRoof.Hip, ProceduralGroundFloor.Entrance, 0, false)]
    public void Mesher_TrianglesAreValidAndFaceTheirNormals(ProceduralRoof roof, ProceduralGroundFloor ground, int setback, bool annex)
    {
        ProceduralBuildingSpec spec = Spec(roof == ProceduralRoof.Flat ? 24f : 12f, roof == ProceduralRoof.Flat ? 20f : 12f,
            setback > 0 ? 14 : 2, roof);
        spec.groundFloor = ground;
        spec.setbackAboveFloors = setback;
        spec.setbackInset = 3f;
        spec.annex = annex;
        ProceduralBuildingMeshData data = ProceduralBuildingMesher.Build(spec);

        Assert.That(data.vertices.Count, Is.GreaterThan(0));
        Assert.That(data.normals.Count, Is.EqualTo(data.vertices.Count));
        Assert.That(data.uvs.Count, Is.EqualTo(data.vertices.Count));
        for (int slot = 0; slot < ProceduralBuildingMeshData.SlotCount; slot++)
        {
            List<int> tris = data.triangles[slot];
            Assert.That(tris.Count % 3, Is.EqualTo(0));
            for (int i = 0; i < tris.Count; i += 3)
            {
                Vector3 a = data.vertices[tris[i]], b = data.vertices[tris[i + 1]], c = data.vertices[tris[i + 2]];
                Vector3 cross = Vector3.Cross(b - a, c - a);
                Assert.That(cross.magnitude * 0.5f, Is.GreaterThan(1e-5f), $"triangolo degenere nella parte {(ProceduralSlot)slot}");
                Assert.That(Vector3.Dot(cross, data.normals[tris[i]]), Is.GreaterThan(0f),
                    $"la faccia visibile guarda dalla parte della normale ({(ProceduralSlot)slot})");
            }
        }
    }

    [Test]
    public void Mesher_EveryFacadeHasWindowsAndTheDoorFacesTheStreet()
    {
        ProceduralBuildingSpec spec = Spec(16f, 12f, 4, ProceduralRoof.Flat);
        ProceduralBuildingMeshData data = ProceduralBuildingMesher.Build(spec);

        var sides = new HashSet<Vector3>();
        List<int> glass = data.triangles[(int)ProceduralSlot.Glass];
        for (int i = 0; i < glass.Count; i++)
        {
            Vector3 n = data.normals[glass[i]];
            if (Mathf.Abs(n.y) < 0.1f) sides.Add(new Vector3(Mathf.Round(n.x) + 0f, 0f, Mathf.Round(n.z) + 0f)); // +0: niente −0
        }
        Assert.That(sides, Is.EquivalentTo(new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right }), "finestre su tutti e quattro i lati");

        List<int> door = data.triangles[(int)ProceduralSlot.Door];
        Assert.That(door.Count, Is.EqualTo(6), "un solo portone");
        foreach (int index in door)
        {
            Assert.That(data.normals[index], Is.EqualTo(Vector3.back), "il portone guarda la strada (−Z)");
            Assert.That(data.vertices[index].z, Is.EqualTo(-6f + spec.windowDepth).Within(1e-4f));
            Assert.That(Mathf.Abs(data.vertices[index].x), Is.LessThan(spec.width * 0.5f));
        }
    }

    [TestCase(ProceduralRoof.Gable)]
    [TestCase(ProceduralRoof.Hip)]
    public void Mesher_PitchedRoofCoversTheWholeFootprint(ProceduralRoof roof)
    {
        ProceduralBuildingSpec spec = Spec(14f, 9f, 2, roof);
        ProceduralBuildingMeshData data = ProceduralBuildingMesher.Build(spec);
        List<int> tris = data.triangles[(int)ProceduralSlot.Roof];
        Assert.That(tris.Count, Is.GreaterThan(0));
        var roofBounds = new Bounds(data.vertices[tris[0]], Vector3.zero);
        foreach (int index in tris) roofBounds.Encapsulate(data.vertices[index]);

        Assert.That(roofBounds.min.x, Is.LessThanOrEqualTo(-7f));
        Assert.That(roofBounds.max.x, Is.GreaterThanOrEqualTo(7f));
        Assert.That(roofBounds.min.z, Is.LessThanOrEqualTo(-4.5f));
        Assert.That(roofBounds.max.z, Is.GreaterThanOrEqualTo(4.5f));
        Assert.That(roofBounds.max.y, Is.GreaterThan(spec.WallHeight + 2f), "il colmo sale sopra la gronda");
        Assert.That(data.triangles[(int)ProceduralSlot.Glass].Count, Is.GreaterThan(0));
    }

    [Test]
    public void Mesher_IsDeterministic()
    {
        ProceduralBuildingSpec spec = Spec(20f, 15f, 6, ProceduralRoof.Flat);
        ProceduralBuildingMeshData first = ProceduralBuildingMesher.Build(spec);
        ProceduralBuildingMeshData second = ProceduralBuildingMesher.Build(spec);
        Assert.That(second.vertices, Is.EqualTo(first.vertices));
    }

    // ── Regole e lotti ───────────────────────────────────────────────────────

    [Test]
    public void Rule_FloorsStayWithinTheZoneLimits()
    {
        var rule = new ZoneBuildingRule { minFloors = 3, maxFloors = 6, groundFloorHeight = 4f, floorHeight = 3f };
        Assert.That(rule.FloorsFor(150f), Is.EqualTo(6), "un'altezza obiettivo da grattacielo resta nei limiti della zona");
        Assert.That(rule.FloorsFor(0f), Is.EqualTo(3));
        Assert.That(rule.FloorsFor(4f + 3f * 3f), Is.EqualTo(4));
        Assert.That(rule.HeightFor(4), Is.EqualTo(13f).Within(1e-4f));
    }

    [Test]
    public void Planner_SlendernessLimitsNarrowTowers()
    {
        var rule = new ZoneBuildingRule { minFloors = 2, maxFloors = 60, groundFloorHeight = 4f, floorHeight = 3.5f };
        var lot = new CityLot(1, 1) { vertices = RectXZ(0f, 0f, 10f, 12f), targetHeight = 300f };
        int floors = CityBuildingLotPlanner.FloorsFor(rule, lot);
        Assert.That(rule.HeightFor(floors), Is.LessThanOrEqualTo(CityBuildingLotPlanner.MaxSlenderness * 10f + 1e-3f));
        Assert.That(floors, Is.GreaterThan(10));
    }

    [Test]
    public void Planner_FootprintRespectsFrontSideAndRearSetbacks()
    {
        var rule = new ZoneBuildingRule { frontSetback = 5f, sideGap = 3f, rearSetback = 4f, minWidth = 6f, minDepth = 6f, maxDepth = 30f };
        // Particella 20 × 40, fronte sull'asse X (z = 0), interno verso +Z.
        var parcel = new List<Vector2> { new Vector2(0f, 0f), new Vector2(20f, 0f), new Vector2(20f, 40f), new Vector2(0f, 40f) };
        bool fits = CityBuildingLotPlanner.TryFitFootprint(parcel, Vector2.zero, Vector2.right, Vector2.up, 20f, rule,
            out float start, out float width, out float depth);

        Assert.That(fits, Is.True);
        Assert.That(start, Is.EqualTo(3f).Within(1e-3f), "distacco laterale");
        Assert.That(width, Is.EqualTo(14f).Within(1e-3f), "20 − 2 × 3");
        Assert.That(depth, Is.EqualTo(30f).Within(1e-3f), "min(30, 40 − 5 − 4)");

        rule.maxDepth = 40f;
        CityBuildingLotPlanner.TryFitFootprint(parcel, Vector2.zero, Vector2.right, Vector2.up, 20f, rule, out _, out _, out depth);
        Assert.That(depth, Is.EqualTo(31f).Within(1e-3f), "il retro resta libero per 4 m");

        rule.sideGap = 8f;
        Assert.That(CityBuildingLotPlanner.TryFitFootprint(parcel, Vector2.zero, Vector2.right, Vector2.up, 20f, rule, out _, out _, out _),
            Is.False, "20 − 2 × 8 = 4 m, sotto la larghezza minima");
    }

    [Test]
    public void Lots_ProceduralZoneFillsParcelsWithoutOverlaps()
    {
        ZoneBuildingRule rule = Rule(proceduralWeight: 1f);
        rule.sideGap = 0f;
        rule.minFloors = 2;
        rule.maxFloors = 5;
        List<CityLot> lots = Generate(rule, Rect(0f, 0f, 120f, 100f), out CityBlock block, out ZoneType zone);

        Assert.That(lots.Count, Is.GreaterThan(6));
        List<Vector2> buildable = CityPolygon2D.ToXZ(block.buildableVertices);
        foreach (CityLot lot in lots)
        {
            Assert.That(lot.IsProcedural, Is.True);
            Assert.That(lot.buildingFloors, Is.InRange(2, 5));
            Assert.That(lot.buildingHeight, Is.EqualTo(rule.HeightFor(lot.buildingFloors)).Within(1e-4f));
            Assert.That(lot.vertices.Count, Is.EqualTo(4));
            List<Vector2> parcel = CityPolygon2D.ToXZ(lot.parcelVertices);
            Vector2 center = CityPolygon2D.ToXZ(lot.buildingCenter);
            foreach (Vector3 corner in lot.vertices)
            {
                Vector2 probe = CityPolygon2D.ToXZ(corner) + (center - CityPolygon2D.ToXZ(corner)).normalized * 0.05f;
                Assert.That(CityPolygon2D.ContainsPoint(parcel, probe), Is.True, "l'impronta resta nella particella");
                Assert.That(CityPolygon2D.ContainsPoint(buildable, probe), Is.True, "l'impronta resta nell'area edificabile");
            }
        }
        for (int i = 0; i < lots.Count; i++)
        for (int j = i + 1; j < lots.Count; j++)
            Assert.That(Overlap(lots[i], lots[j]), Is.False, $"lotti {i} e {j} sovrapposti");

        // Cortina continua: almeno una coppia di edifici a meno di mezzo metro.
        bool touching = false;
        for (int i = 0; i < lots.Count && !touching; i++)
        for (int j = i + 1; j < lots.Count && !touching; j++)
            touching = Distance(lots[i], lots[j]) < 0.5f;
        Assert.That(touching, Is.True, "con distacco 0 gli edifici si toccano lungo la strada");
    }

    [Test]
    public void Lots_FrontSetbackLeavesAFrontYard()
    {
        ZoneBuildingRule rule = Rule(proceduralWeight: 1f);
        rule.frontSetback = 5f;
        rule.sideGap = 3f;
        rule.parcelWidth = 16f;
        rule.parcelDepth = 30f;
        List<CityLot> lots = Generate(rule, Rect(0f, 0f, 120f, 100f), out CityBlock block, out _);

        Assert.That(lots.Count, Is.GreaterThan(4));
        List<Vector2> buildable = CityPolygon2D.ToXZ(block.buildableVertices);
        foreach (CityLot lot in lots)
        {
            Vector2 front = CityPolygon2D.ToXZ((lot.vertices[0] + lot.vertices[1]) * 0.5f);
            Assert.That(CityPolygon2D.DistanceToBoundary(buildable, front), Is.GreaterThanOrEqualTo(5f - 0.05f),
                "il fronte dell'edificio è arretrato di 5 m dalla strada");
        }
    }

    [Test]
    public void Lots_SourcesFollowTheWeights()
    {
        ModularBuildingKit kit = Kit();

        ZoneBuildingRule onlyProcedural = Rule(proceduralWeight: 1f);
        onlyProcedural.kits.Add(new ZoneKitWeight { kit = kit, weight = 0f });
        List<CityLot> lots = Generate(onlyProcedural, Rect(0f, 0f, 120f, 100f), out _, out _);
        Assert.That(lots.Count, Is.GreaterThan(0));
        Assert.That(lots.TrueForAll(l => l.IsProcedural), Is.True, "kit con peso 0: nessun lotto modulare");

        ZoneBuildingRule onlyKit = Rule(proceduralWeight: 0f);
        onlyKit.kits.Add(new ZoneKitWeight { kit = kit, weight = 1f });
        lots = Generate(onlyKit, Rect(0f, 0f, 120f, 100f), out _, out _);
        Assert.That(lots.Count, Is.GreaterThan(0));
        Assert.That(lots.TrueForAll(l => l.IsModular && l.modularKit == kit), Is.True, "solo kit");

        ZoneBuildingRule nothing = Rule(proceduralWeight: 0f);
        Assert.DoesNotThrow(() => lots = Generate(nothing, Rect(0f, 0f, 120f, 100f), out _, out _));
        Assert.That(lots, Is.Empty, "nessuna fonte: nessun lotto, nessun errore");
    }

    [Test]
    public void Lots_OccupancyLeavesVacantParcels()
    {
        ZoneBuildingRule full = Rule(proceduralWeight: 1f);
        int all = Generate(full, Rect(0f, 0f, 200f, 160f), out _, out _).Count;
        ZoneBuildingRule half = Rule(proceduralWeight: 1f);
        half.occupancy = 0.5f;
        List<CityLot> lots = Generate(half, Rect(0f, 0f, 200f, 160f), out CityBlock block, out _);

        Assert.That(lots.Count, Is.LessThan(all));
        Assert.That(lots.Count, Is.GreaterThan(0));
        Assert.That(block.generatedLayoutAreas.Exists(a => a.typeId == CityBuildingLotPlanner.VacantTypeId), Is.True);
    }

    [Test]
    public void Lots_AreDeterministicAndIndependentOfOtherBlocks()
    {
        ZoneBuildingRule rule = Rule(proceduralWeight: 1f);
        List<CityLot> first = Generate(rule, Rect(0f, 0f, 120f, 100f), out _, out _);
        Generate(rule, Rect(300f, 0f, 420f, 90f), out _, out _);
        List<CityLot> again = Generate(rule, Rect(0f, 0f, 120f, 100f), out _, out _);

        Assert.That(again.Count, Is.EqualTo(first.Count));
        for (int i = 0; i < first.Count; i++)
        {
            Assert.That(again[i].vertices, Is.EqualTo(first[i].vertices));
            Assert.That(again[i].buildingFloors, Is.EqualTo(first[i].buildingFloors));
        }
    }

    // ── Scena e streaming ────────────────────────────────────────────────────

    [Test]
    public void Builder_CreatesOneMeshPerBuildingAndStreamsItInTheBuildingsLayer()
    {
        CityBuildingRules rules = ScriptableObject.CreateInstance<CityBuildingRules>();
        disposables.Add(rules);
        var wall = new Material(Shader.Find("Hidden/InternalErrorShader"));
        disposables.Add(wall);
        rules.wallMaterials.Add(wall);
        rules.glassMaterial = rules.trimMaterial = rules.flatRoofMaterial = rules.doorMaterial = wall;
        ZoneBuildingRule rule = Rule(proceduralWeight: 1f);

        var lot = new CityLot(7, 1)
        {
            vertices = RectXZ(410f, 30f, 430f, 46f),
            buildingSource = CityBuildingSource.Procedural,
            buildingFloors = 4,
            assignedSpawnRotation = Quaternion.identity,
            hasAssignedSpawnRotation = true
        };
        var root = new GameObject(CityBuildingSpawner.SpawnRootName);
        disposables.Add(root);
        var blockParent = new GameObject("Block_1");
        blockParent.transform.SetParent(root.transform, false);

        var stats = new ProceduralBuildingBuilder.BuildStats();
        GameObject building = ProceduralBuildingBuilder.Build(lot, rules, rule, blockParent.transform, stats);
        Assert.That(building, Is.Not.Null);
        disposables.Add(building.GetComponent<MeshFilter>().sharedMesh);
        Assert.That(stats.buildings, Is.EqualTo(1));
        Assert.That(stats.missingMaterials, Is.EqualTo(0));
        Mesh mesh = building.GetComponent<MeshFilter>().sharedMesh;
        Assert.That(building.GetComponent<MeshRenderer>().sharedMaterials.Length, Is.EqualTo(mesh.subMeshCount));
        Assert.That(building.GetComponent<BoxCollider>(), Is.Not.Null);
        Assert.That(building.transform.position.x, Is.EqualTo(420f).Within(1e-3f));

        CityStreamingPartition partition = CityStreamingPartitioner.Partition(
            new[] { root.transform }, 200f, CityStreamingPartitioner.DefaultRules(), false);
        CityStreamingUnit unit = partition.units.Find(u => u.gameObject == building);
        Assert.That(unit, Is.Not.Null, "l'edificio è un elemento di streaming intero");
        Assert.That(unit.layer, Is.EqualTo(CityStreamingLayer.Buildings));
        Assert.That(unit.cell, Is.EqualTo(new Vector2Int(2, 0)), "nella cella del suo centro (420, 38)");
    }

    // ── Kit da cartella ──────────────────────────────────────────────────────

    [Test]
    public void KitImport_GuessesRolesFromNamesAndShape()
    {
        Assert.That(CityKitFolderImport.GuessRole("BuildBottom2", new Vector3(10f, 5f, 0.5f), out bool known), Is.EqualTo(ModularPieceRole.GroundFloor));
        Assert.That(known, Is.True);
        Assert.That(CityKitFolderImport.GuessRole("Facciata_A", new Vector3(4f, 3f, 0.3f), out _), Is.EqualTo(ModularPieceRole.Facade));
        Assert.That(CityKitFolderImport.GuessRole("AirCon1", Vector3.one, out _), Is.EqualTo(ModularPieceRole.RoofProp));
        Assert.That(CityKitFolderImport.GuessRole("Roof_2X2", new Vector3(8f, 1f, 8f), out _), Is.EqualTo(ModularPieceRole.RoofTile));
        Assert.That(CityKitFolderImport.GuessRole("Pezzo", new Vector3(4f, 3f, 0.2f), out known), Is.EqualTo(ModularPieceRole.Facade));
        Assert.That(known, Is.False, "senza parole chiave conta la forma");
        Assert.That(CityKitFolderImport.NamedSpan("BuildTop1 2X2"), Is.EqualTo(new Vector2Int(2, 2)));
        Assert.That(CityKitFolderImport.NamedSpan("BuildTop12"), Is.EqualTo(Vector2Int.zero));
    }

    [Test]
    public void KitImport_MeasuresGridAndOutwardSideWithoutAnyPackage()
    {
        GameObject facade = Panel("Facade_A", new Vector3(4f, 3.5f, 1f));
        GameObject wide = Panel("Facade_B 2X1", new Vector3(8f, 3.5f, 1f));
        GameObject ground = Panel("Bottom_A", new Vector3(4f, 4.5f, 1f));

        var pieces = new List<KitFolderPiece>
        {
            CityKitFolderImport.AnalysePrefab(facade), CityKitFolderImport.AnalysePrefab(wide), CityKitFolderImport.AnalysePrefab(ground)
        };
        KitFolderGrid grid = CityKitFolderImport.GuessGrid(pieces);
        Assert.That(grid.moduleWidth, Is.EqualTo(4f).Within(1e-3f));
        Assert.That(grid.floorHeight, Is.EqualTo(3.5f).Within(1e-3f));
        Assert.That(grid.groundFloorHeight, Is.EqualTo(4.5f).Within(1e-3f));
        Assert.That(CityKitFolderImport.GuessSpan(pieces[1], grid), Is.EqualTo(new Vector2Int(2, 1)));

        // Il Quad di Unity è visibile da −Z: il lato esterno è −Z; girato di 180° diventa +Z.
        Assert.That(pieces[0].outward, Is.EqualTo(Vector3.back));
        facade.transform.GetChild(0).localRotation = Quaternion.Euler(0f, 180f, 0f);
        Assert.That(CityKitFolderImport.AnalysePrefab(facade).outward, Is.EqualTo(Vector3.forward));
    }

    // ── Helper ───────────────────────────────────────────────────────────────

    private List<CityLot> Generate(ZoneBuildingRule rule, List<Vector3> blockShape, out CityBlock block, out ZoneType zone)
    {
        CityData cityData = ScriptableObject.CreateInstance<CityData>();
        disposables.Add(cityData);
        cityData.terrainAwareGeneration = false;
        cityData.globalRoadWidth = 6f;
        CityStyle style = ScriptableObject.CreateInstance<CityStyle>();
        disposables.Add(style);
        CityBuildingRules rules = ScriptableObject.CreateInstance<CityBuildingRules>();
        disposables.Add(rules);
        zone = ScriptableObject.CreateInstance<ZoneType>();
        disposables.Add(zone);
        zone.buildingHeight = 12f;
        rule.zone = zone;
        rules.zones.Add(rule);
        style.buildingRules = rules;
        cityData.SetPalette(style);

        block = new CityBlock(1) { zoning = zone, vertices = blockShape };
        return CityLotGenerator.GenerateLotsForBlock(block, zone, 0, cityData, new DefaultLotSelectionPlugin());
    }

    private static ZoneBuildingRule Rule(float proceduralWeight)
    {
        return new ZoneBuildingRule
        {
            proceduralWeight = proceduralWeight,
            parcelWidth = 18f,
            parcelDepth = 25f,
            minWidth = 6f,
            minDepth = 6f,
            maxDepth = 20f,
            minFloors = 1,
            maxFloors = 6
        };
    }

    private ModularBuildingKit Kit()
    {
        var kit = ScriptableObject.CreateInstance<ModularBuildingKit>();
        disposables.Add(kit);
        kit.moduleWidth = 4f;
        kit.minFrontModules = 2;
        kit.maxFrontModules = 4;
        kit.minDepthModules = 2;
        kit.maxDepthModules = 4;
        return kit;
    }

    private static ProceduralBuildingSpec Spec(float width, float depth, int floors, ProceduralRoof roof)
    {
        return new ProceduralBuildingSpec
        {
            width = width, depth = depth, floors = floors,
            groundFloorHeight = 4f, floorHeight = 3.2f, bayWidth = 3.2f,
            windowWidth = 1.4f, windowHeight = 1.6f, sillHeight = 0.9f, windowDepth = 0.18f,
            groundFloor = ProceduralGroundFloor.Entrance, roof = roof, seed = 42
        };
    }

    /// <summary>Un pannello di facciata: radice vuota con un Quad figlio (visibile da −Z) scalato alle misure.</summary>
    private GameObject Panel(string name, Vector3 size)
    {
        var root = new GameObject(name);
        disposables.Add(root);
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.transform.SetParent(root.transform, false);
        quad.transform.localPosition = new Vector3(0f, size.y * 0.5f, 0f);
        quad.transform.localScale = new Vector3(size.x, size.y, 1f);
        return root;
    }

    private static List<Vector3> Rect(float x0, float z0, float x1, float z1)
    {
        return new List<Vector3> { new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1), new Vector3(x0, 0f, z1) };
    }

    /// <summary>Impronta [frontL, frontR, backR, backL] con il fronte sul lato z0.</summary>
    private static List<Vector3> RectXZ(float x0, float z0, float x1, float z1)
    {
        return new List<Vector3> { new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1), new Vector3(x0, 0f, z1) };
    }

    private static bool Overlap(CityLot a, CityLot b)
    {
        Vector2[] pa = Shrunk(a, 0.02f), pb = Shrunk(b, 0.02f);
        return !Separated(pa, pb) && !Separated(pb, pa);
    }

    private static bool Separated(Vector2[] p, Vector2[] q)
    {
        for (int i = 0; i < p.Length; i++)
        {
            Vector2 edge = p[(i + 1) % p.Length] - p[i];
            Vector2 axis = new Vector2(-edge.y, edge.x).normalized;
            float minP = float.MaxValue, maxP = float.MinValue, minQ = float.MaxValue, maxQ = float.MinValue;
            foreach (Vector2 v in p) { float d = Vector2.Dot(v, axis); minP = Mathf.Min(minP, d); maxP = Mathf.Max(maxP, d); }
            foreach (Vector2 v in q) { float d = Vector2.Dot(v, axis); minQ = Mathf.Min(minQ, d); maxQ = Mathf.Max(maxQ, d); }
            if (maxP <= minQ || maxQ <= minP) return true;
        }
        return false;
    }

    private static Vector2[] Shrunk(CityLot lot, float amount)
    {
        Vector2 center = CityPolygon2D.ToXZ(lot.buildingCenter);
        var result = new Vector2[lot.vertices.Count];
        for (int i = 0; i < result.Length; i++)
        {
            Vector2 p = CityPolygon2D.ToXZ(lot.vertices[i]);
            result[i] = p + (center - p).normalized * amount;
        }
        return result;
    }

    private static float Distance(CityLot a, CityLot b)
    {
        float best = float.MaxValue;
        List<Vector2> pa = CityPolygon2D.ToXZ(a.vertices), pb = CityPolygon2D.ToXZ(b.vertices);
        foreach (Vector2 p in pa) best = Mathf.Min(best, CityPolygon2D.DistanceToBoundary(pb, p));
        foreach (Vector2 p in pb) best = Mathf.Min(best, CityPolygon2D.DistanceToBoundary(pa, p));
        return best;
    }
}
}
