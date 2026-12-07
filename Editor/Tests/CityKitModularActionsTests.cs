using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Kit;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Editor.Kit.Tests
{
/// <summary>Pezzi del kit modulare ricavati da un palazzo già montato (finestra New Kit).</summary>
public sealed class CityKitModularActionsTests
{
    private const string Folder = "Assets/__BSCKitPieceTest";

    private static Bounds Box(float x0, float x1, float y0, float y1, float z0, float z1)
    {
        var b = new Bounds();
        b.SetMinMax(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1));
        return b;
    }

    [TearDown]
    public void TearDown()
    {
        if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
    }

    [Test]
    public void Outward_IsTheSideOfTheBuildingThePieceSitsOn()
    {
        Bounds building = Box(0, 20, 0, 50, 0, 30);
        Assert.AreEqual(Vector3.right, CityKitModularActions.OutwardAxis(Box(19.5f, 20, 10, 15, 10, 15), building));
        Assert.AreEqual(Vector3.left, CityKitModularActions.OutwardAxis(Box(0, 0.5f, 10, 15, 10, 15), building));
        Assert.AreEqual(Vector3.forward, CityKitModularActions.OutwardAxis(Box(5, 10, 10, 15, 29.5f, 30), building));
        Assert.AreEqual(Vector3.back, CityKitModularActions.OutwardAxis(Box(5, 10, 10, 15, 0, 0.5f), building));
        // Pezzo sottile vicino all'angolo: conta il lato sottile, non il bordo più vicino.
        Assert.AreEqual(Vector3.right, CityKitModularActions.OutwardAxis(Box(19.7f, 20, 10, 15, 0.2f, 10.8f), building));
    }

    [Test]
    public void Measure_And_Pivot_FollowTheOutwardSide()
    {
        Bounds piece = Box(19.5f, 20f, 10f, 15.3f, 10f, 15.3f);
        KitPieceMeasure m = CityKitModularActions.Measure(piece, Vector3.right);
        Assert.AreEqual(5.3f, m.width, 0.001f);
        Assert.AreEqual(0.5f, m.depth, 0.001f);
        Assert.AreEqual(5.3f, m.height, 0.001f);

        Vector3 facePivot = CityKitModularActions.Pivot(piece, ModularPieceRole.Facade, Vector3.right);
        Assert.AreEqual(new Vector3(20f, 10f, 12.65f), facePivot, "in basso al centro della faccia esterna");
        Vector3 roofPivot = CityKitModularActions.Pivot(piece, ModularPieceRole.RoofProp, Vector3.right);
        Assert.AreEqual(new Vector3(19.75f, 10f, 12.65f), roofPivot, "oggetti sul tetto: base al centro");
    }

    [Test]
    public void GridMismatch_FlagsADoubleHeightFacadeModule()
    {
        var kit = ScriptableObject.CreateInstance<ModularBuildingKit>();
        try
        {
            kit.moduleWidth = 5.3f;
            kit.floorHeight = 5.3f;
            Assert.IsEmpty(CityKitModularActions.GridMismatch(kit, ModularPieceRole.Facade,
                new KitPieceMeasure { width = 5.3f, height = 5.3f }, Vector2Int.one));
            StringAssert.Contains("10.6", CityKitModularActions.GridMismatch(kit, ModularPieceRole.Facade,
                new KitPieceMeasure { width = 5.3f, height = 10.6f }, Vector2Int.one).Replace(',', '.'));
            Assert.IsEmpty(CityKitModularActions.GridMismatch(kit, ModularPieceRole.Facade,
                new KitPieceMeasure { width = 10.6f, height = 10.6f }, new Vector2Int(2, 2)), "dichiarato 2×2: va bene");
            Assert.IsEmpty(CityKitModularActions.GridMismatch(kit, ModularPieceRole.RoofProp,
                new KitPieceMeasure { width = 1f, height = 2f }, Vector2Int.one), "gli oggetti sul tetto non seguono la griglia");
        }
        finally
        {
            Object.DestroyImmediate(kit);
        }
    }

    [Test]
    public void KitPiece_IsSavedFacingPlusZWithPivotOnTheOuterFace()
    {
        AssetDatabase.CreateFolder("Assets", "__BSCKitPieceTest");
        var kit = ScriptableObject.CreateInstance<ModularBuildingKit>();
        kit.styles.Add(new ModularBuildingStyle { name = "Test" });
        AssetDatabase.CreateAsset(kit, Folder + "/Kit.asset");

        // Pezzo di facciata montato sul lato est di un palazzo: spesso 0,5 m lungo X, largo 5,3 m lungo Z.
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        GameObject placed = null;
        try
        {
            part.transform.position = new Vector3(19.75f, 12.65f, 12.65f);
            part.transform.localScale = new Vector3(0.5f, 5.3f, 5.3f);
            GameObject prefab = CityKitModularActions.CreateKitPiece(kit, 0, new[] { part }, ModularPieceRole.Facade, Vector3.right, "Facciata",
                new Vector2Int(1, 1));
            Assert.IsNotNull(prefab);
            Assert.AreEqual(Quaternion.identity, prefab.transform.localRotation, "radice neutra");
            Assert.AreEqual(1, kit.styles[0].facade.Count);
            Assert.AreSame(prefab, kit.styles[0].facade[0].prefab);

            placed = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            Assert.IsTrue(CityKitActions.TryGetBounds(placed, out Bounds b));
            // Larghezza lungo X, faccia esterna su z = 0, il resto del pezzo dietro (z negativo), base a y = 0.
            Assert.AreEqual(5.3f, b.size.x, 0.01f);
            Assert.AreEqual(0.5f, b.size.z, 0.01f);
            Assert.AreEqual(0f, b.max.z, 0.01f);
            Assert.AreEqual(0f, b.min.y, 0.01f);
            Assert.AreEqual(0f, b.center.x, 0.01f);
        }
        finally
        {
            Object.DestroyImmediate(part);
            if (placed != null) Object.DestroyImmediate(placed);
        }
    }

    [Test]
    public void Span_IsReadFromTheNameOrFromTheGrid()
    {
        var kit = ScriptableObject.CreateInstance<ModularBuildingKit>();
        try
        {
            kit.moduleWidth = 5.3f;
            kit.floorHeight = 5.3f;
            var big = new KitPieceMeasure { width = 21.2f, height = 10.6f };
            Assert.AreEqual(new Vector2Int(2, 2), CityKitModularActions.GuessSpan(kit, ModularPieceRole.Facade, big, "BuildTop1 2X2", true));
            Assert.AreEqual(new Vector2Int(4, 2), CityKitModularActions.GuessSpan(kit, ModularPieceRole.Facade, big, "BuildTop1", true));
            Assert.AreEqual(Vector2Int.one, CityKitModularActions.GuessSpan(kit, ModularPieceRole.Facade, big, "BuildTop1", false),
                "kit vuoto e niente nel nome: 1×1");
            Assert.AreEqual(new Vector2Int(2, 1), CityKitModularActions.GuessSpan(kit, ModularPieceRole.GroundFloor,
                new KitPieceMeasure { width = 10.6f, height = 5.3f }, "Build Bottom 1 (1)", true), "il piano terra occupa un piano");
        }
        finally
        {
            Object.DestroyImmediate(kit);
        }
    }

    [Test]
    public void Kit_IsAddedToAZoneOnlyOnce()
    {
        var zone = ScriptableObject.CreateInstance<ZoneType>();
        var kit = ScriptableObject.CreateInstance<ModularBuildingKit>();
        try
        {
            Assert.IsTrue(CityKitModularActions.AddKitToZone(zone, kit));
            Assert.IsFalse(CityKitModularActions.AddKitToZone(zone, kit));
            int kits = 0;
            foreach (ZonePrefabSpawnEntry entry in zone.buildingPrefabEntries) if (entry.modularKit == kit) kits++;
            Assert.AreEqual(1, kits);
        }
        finally
        {
            Object.DestroyImmediate(zone);
            Object.DestroyImmediate(kit);
        }
    }
}
}
