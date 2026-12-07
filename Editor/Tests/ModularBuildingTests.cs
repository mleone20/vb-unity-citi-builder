using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Tools;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Edifici modulari: composizione per piani, lotti a moduli interi e costruzione in scena.</summary>
public sealed class ModularBuildingTests
{
    private readonly List<Object> disposables = new List<Object>();
    private static readonly ModularGrid Grid = new ModularGrid { moduleWidth = 4f, groundFloorHeight = 4.5f, floorHeight = 3.5f };

    [TearDown]
    public void TearDown()
    {
        for (int i = 0; i < disposables.Count; i++)
            if (disposables[i] != null) Object.DestroyImmediate(disposables[i]);
        disposables.Clear();
    }

    [Test]
    public void Planner_StacksFloorsAroundThePerimeter()
    {
        ModularBuildingStyle style = Style(null, null);
        ModularBuildingPlan plan = ModularBuildingPlanner.Plan(Grid, style, 5, 3, 12f, 7);

        Assert.That(plan.floors, Is.EqualTo(3), "1 + round((12 − 4.5) / 3.5)");
        Assert.That(plan.height, Is.EqualTo(11.5f).Within(1e-4f));
        Assert.That(Count(plan, ModularPieceRole.Entrance), Is.EqualTo(1));
        Assert.That(Count(plan, ModularPieceRole.GroundFloor) + 1, Is.EqualTo(16), "perimetro 5×3 = 16 moduli");
        Assert.That(Count(plan, ModularPieceRole.Facade), Is.EqualTo(32));
        Assert.That(Count(plan, ModularPieceRole.RoofTile), Is.EqualTo(15));
        Assert.That(Count(plan, ModularPieceRole.Parapet), Is.EqualTo(16));

        ModularPiecePlacement door = plan.pieces.Find(p => p.role == ModularPieceRole.Entrance);
        Assert.That(door.localPosition.z, Is.EqualTo(-6f).Within(1e-4f), "l'ingresso è sul fronte (−Z)");
        Assert.That(door.localYaw, Is.EqualTo(180f));
        foreach (ModularPiecePlacement piece in plan.pieces)
        {
            if (piece.role != ModularPieceRole.Facade) continue;
            Assert.That(Mathf.Abs(piece.localPosition.x) <= 10f + 1e-4f && Mathf.Abs(piece.localPosition.z) <= 6f + 1e-4f);
            bool onEdge = Mathf.Abs(Mathf.Abs(piece.localPosition.x) - 10f) < 1e-4f || Mathf.Abs(Mathf.Abs(piece.localPosition.z) - 6f) < 1e-4f;
            Assert.That(onEdge, Is.True, "le facciate stanno sul perimetro");
        }
    }

    [Test]
    public void Planner_SetbacksShrinkUpperFloorsAndAddTerraces()
    {
        ModularBuildingStyle style = Style(null, null);
        style.setbacks.Add(new ModularSetback { aboveHeight = 40f, insetModules = 1 });
        ModularBuildingPlan plan = ModularBuildingPlanner.Plan(Grid, style, 7, 6, 90f, 3);

        Assert.That(plan.floors, Is.EqualTo(25));
        foreach (ModularPiecePlacement piece in plan.pieces)
        {
            if (piece.role != ModularPieceRole.Facade || piece.localPosition.y < 40f) continue;
            Assert.That(Mathf.Abs(piece.localPosition.x), Is.LessThanOrEqualTo(10f + 1e-4f), "sopra i 40 m la sagoma rientra di un modulo");
            Assert.That(Mathf.Abs(piece.localPosition.z), Is.LessThanOrEqualTo(8f + 1e-4f));
        }
        Assert.That(Count(plan, ModularPieceRole.RoofTile), Is.EqualTo(42), "terrazza + tetto coprono tutta la base");
        Assert.That(Count(plan, ModularPieceRole.Parapet), Is.EqualTo(26 + 18), "parapetti sulla terrazza e sul tetto");
    }

    [Test]
    public void Planner_WidePiecesSnapTheFootprintAndCoverTwoFloors()
    {
        // Come New Gen Urban: facciate 2×2, piano terra e parapetti larghi 2 moduli.
        var style = new ModularBuildingStyle
        {
            minFloors = 1, maxFloors = 100,
            groundFloor = { new ModularPiece { modules = 2 } },
            entrances = { new ModularPiece { modules = 2 } },
            facade = { new ModularPiece { modules = 2, floors = 2 } },
            parapets = { new ModularPiece { modules = 2 } },
            roofTiles = { new ModularPiece() }
        };
        ModularBuildingPlan plan = ModularBuildingPlanner.Plan(Grid, style, 5, 3, 12f, 7);

        Assert.That(plan.modulesX, Is.EqualTo(4), "5 moduli → 4: multiplo del pezzo più stretto");
        Assert.That(plan.modulesZ, Is.EqualTo(2));
        Assert.That(plan.floors, Is.EqualTo(3), "piano terra + 2 piani coperti da un pezzo alto due");
        Assert.That(Count(plan, ModularPieceRole.Entrance), Is.EqualTo(1));
        Assert.That(Count(plan, ModularPieceRole.GroundFloor), Is.EqualTo(5), "perimetro 12 moduli: ingresso 2 + 5 pezzi da 2");
        Assert.That(Count(plan, ModularPieceRole.Facade), Is.EqualTo(6), "una sola fila di pezzi 2×2 per i due piani");
        Assert.That(Count(plan, ModularPieceRole.Parapet), Is.EqualTo(6));
        Assert.That(Count(plan, ModularPieceRole.RoofTile), Is.EqualTo(8));
        foreach (ModularPiecePlacement piece in plan.pieces)
        {
            if (piece.role != ModularPieceRole.Facade) continue;
            Assert.That(piece.localPosition.y, Is.EqualTo(4.5f).Within(1e-4f), "le facciate partono dal primo piano");
            if (Mathf.Approximately(piece.localYaw, 180f))
                Assert.That(Mathf.Abs(piece.localPosition.x), Is.EqualTo(4f).Within(1e-4f), "centrate sulla coppia di moduli");
        }
    }

    [Test]
    public void Planner_MixedPieceSizesCoverEveryCellOnce()
    {
        var style = new ModularBuildingStyle
        {
            minFloors = 1, maxFloors = 100, facadeVariation = 0.6f,
            facade = { new ModularPiece { modules = 2, floors = 2, weight = 3f }, new ModularPiece(), new ModularPiece { modules = 3 } }
        };
        for (int seed = 0; seed < 20; seed++)
        {
            ModularBuildingPlan plan = ModularBuildingPlanner.Plan(Grid, style, 7, 5, 30f, seed);
            Assert.That(plan.modulesX, Is.EqualTo(7), "c'è un pezzo da un modulo: niente arrotondamento");
            int area = 0;
            foreach (ModularPiecePlacement piece in plan.pieces)
            {
                if (piece.role != ModularPieceRole.Facade && piece.role != ModularPieceRole.GroundFloor) continue;
                ModularPiece used = ModularBuildingPlanner.ListFor(style, piece)[piece.pieceIndex];
                int floors = piece.role == ModularPieceRole.GroundFloor ? 1 : used.Floors;
                area += used.Modules * floors;
            }
            Assert.That(area, Is.EqualTo(24 * plan.floors), $"seme {seed}: ogni cella della facciata coperta una volta");
        }
    }

    [Test]
    public void PickStyle_UsesHeightRangeAndFallsBackToNearest()
    {
        var styles = new List<ModularBuildingStyle>
        {
            new ModularBuildingStyle { heightRange = new Vector2(0f, 20f) },
            new ModularBuildingStyle { heightRange = new Vector2(30f, 300f) }
        };
        for (int seed = 0; seed < 10; seed++)
        {
            Assert.That(ModularBuildingPlanner.PickStyle(styles, 12f, seed), Is.EqualTo(0));
            Assert.That(ModularBuildingPlanner.PickStyle(styles, 90f, seed), Is.EqualTo(1));
        }
        Assert.That(ModularBuildingPlanner.PickStyle(styles, 23f, 1), Is.EqualTo(0), "fuori intervallo: lo stile più vicino");
    }

    [Test]
    public void ZoneWithKit_GeneratesModularLotsWithoutPrefabs()
    {
        CityData cityData = Create<CityData>();
        cityData.terrainAwareGeneration = false;
        cityData.globalRoadWidth = 6f;
        ModularBuildingKit kit = Create<ModularBuildingKit>();
        kit.styles.Add(Style(null, null));
        ZoneType zone = Create<ZoneType>();
        zone.modularKit = kit;

        var block = new CityBlock(1) { zoning = zone, vertices = Rect(0f, 0f, 120f, 90f) };
        List<CityLot> lots = CityLotGenerator.GenerateLotsForBlock(block, zone, 0, cityData, new DefaultLotSelectionPlugin());

        Assert.That(lots.Count, Is.GreaterThan(4));
        foreach (CityLot lot in lots)
        {
            Assert.That(lot.IsModular, Is.True);
            Assert.That(lot.assignedPrefab, Is.Null);
            Assert.That(lot.modularFrontModules, Is.InRange(kit.minFrontModules, kit.maxFrontModules));
            Assert.That(lot.modularDepthModules, Is.InRange(kit.minDepthModules, kit.maxDepthModules));
            float front = Vector3.Distance(lot.vertices[0], lot.vertices[1]);
            float depth = Vector3.Distance(lot.vertices[1], lot.vertices[2]);
            Assert.That(front, Is.EqualTo(lot.modularFrontModules * kit.moduleWidth).Within(1e-3f));
            Assert.That(depth, Is.EqualTo(lot.modularDepthModules * kit.moduleWidth).Within(1e-3f));

            // Il "forward" dell'edificio va dal fronte su strada verso l'interno del lotto.
            Vector3 inward = (lot.vertices[3] - lot.vertices[0]).normalized;
            Assert.That(Vector3.Dot(lot.assignedSpawnRotation * Vector3.forward, inward), Is.GreaterThan(0.99f));
            Assert.That(lot.targetHeight, Is.GreaterThan(0f));
        }
    }

    [Test]
    public void Builder_CombinesPiecesPerMaterial()
    {
        var wallMaterial = new Material(Shader.Find("Hidden/InternalErrorShader"));
        var roofMaterial = new Material(Shader.Find("Hidden/InternalErrorShader"));
        disposables.Add(wallMaterial);
        disposables.Add(roofMaterial);
        GameObject wall = Cube("Wall", wallMaterial, new Vector3(0f, 1.75f, -0.15f), new Vector3(4f, 3.5f, 0.3f));
        GameObject roof = Cube("Roof", roofMaterial, new Vector3(0f, -0.15f, 0f), new Vector3(4f, 0.3f, 4f));

        ModularBuildingKit kit = Create<ModularBuildingKit>();
        ModularBuildingStyle style = Style(wall, roof);
        style.parapets.Clear();
        kit.styles.Add(style);
        var lot = new CityLot(3, 1)
        {
            vertices = new List<Vector3> { new Vector3(0, 0, 0), new Vector3(12, 0, 0), new Vector3(12, 0, 8), new Vector3(0, 0, 8) },
            assignedSpawnRotation = Quaternion.LookRotation(Vector3.forward),
            hasAssignedSpawnRotation = true,
            targetHeight = 12f,
            modularKit = kit,
            modularFrontModules = 3,
            modularDepthModules = 2
        };
        var parent = new GameObject("Modular Test");
        disposables.Add(parent);

        var session = new ModularBuildingBuilder.Session();
        GameObject building = ModularBuildingBuilder.Build(lot, parent.transform, session);

        Assert.That(building, Is.Not.Null);
        Assert.That(building.transform.position, Is.EqualTo(new Vector3(6f, 0f, 4f)));
        MeshRenderer[] renderers = building.GetComponentsInChildren<MeshRenderer>();
        Assert.That(renderers.Length, Is.EqualTo(2), "una mesh per materiale");
        Bounds bounds = renderers[0].bounds;
        foreach (MeshRenderer renderer in renderers) bounds.Encapsulate(renderer.bounds);
        Assert.That(bounds.size.x, Is.EqualTo(12f).Within(0.05f));
        Assert.That(bounds.size.z, Is.EqualTo(8f).Within(0.05f));
        Assert.That(bounds.max.y, Is.EqualTo(11.5f).Within(0.05f));
        Assert.That(building.GetComponent<BoxCollider>(), Is.Not.Null);
        Assert.That(session.stats.missingPieces, Is.EqualTo(0));
    }

    // ── Helper ───────────────────────────────────────────────────────────────

    private T Create<T>() where T : ScriptableObject
    {
        T instance = ScriptableObject.CreateInstance<T>();
        disposables.Add(instance);
        return instance;
    }

    private static ModularBuildingStyle Style(GameObject wall, GameObject roof)
    {
        return new ModularBuildingStyle
        {
            minFloors = 1, maxFloors = 100,
            groundFloor = { new ModularPiece { prefab = wall } },
            entrances = { new ModularPiece { prefab = wall } },
            facade = { new ModularPiece { prefab = wall } },
            parapets = { new ModularPiece { prefab = wall } },
            roofTiles = { new ModularPiece { prefab = roof } }
        };
    }

    private GameObject Cube(string name, Material material, Vector3 position, Vector3 scale)
    {
        var root = new GameObject(name);
        disposables.Add(root);
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.DestroyImmediate(part.GetComponent<Collider>());
        part.transform.SetParent(root.transform, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        part.GetComponent<MeshRenderer>().sharedMaterial = material;
        return root;
    }

    private static int Count(ModularBuildingPlan plan, ModularPieceRole role)
    {
        int count = 0;
        foreach (ModularPiecePlacement piece in plan.pieces) if (piece.role == role) count++;
        return count;
    }

    private static List<Vector3> Rect(float x0, float z0, float x1, float z1)
    {
        return new List<Vector3>
        {
            new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0), new Vector3(x1, 0f, z1), new Vector3(x0, 0f, z1)
        };
    }
}
}
