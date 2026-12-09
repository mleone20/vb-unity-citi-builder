using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Components;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Buildings;

namespace BSCCityBuilder.Editor.Buildings.Tests
{
public sealed class ProceduralBuildingBakerTests
{
    private string folder;
    private ProceduralBuildingRecipe recipe;

    [SetUp]
    public void SetUp()
    {
        folder = "Assets/__TestEdifici_" + System.Guid.NewGuid().ToString("N").Substring(0, 8);
        recipe = ScriptableObject.CreateInstance<ProceduralBuildingRecipe>();
        recipe.spec = ProceduralBuildingBaker.DefaultSpec();
    }

    [TearDown]
    public void TearDown()
    {
        if (recipe != null) Object.DestroyImmediate(recipe);
        if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.MoveAssetToTrash(folder);
    }

    [Test]
    public void Bake_WritesPrefabMeshAndRecipeWithMatchingFootprint()
    {
        ProceduralBuildingBaker.BakeResult result = ProceduralBuildingBaker.Bake(recipe, folder, "Prova", out string error);
        Assert.IsNotNull(result, error);

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/Prova.prefab");
        Assert.IsNotNull(prefab);
        Mesh mesh = prefab.GetComponent<MeshFilter>().sharedMesh;
        Assert.IsNotNull(mesh);
        Assert.IsTrue(AssetDatabase.Contains(mesh), "La mesh deve essere un asset, non vivere nella scena.");
        Assert.AreEqual(mesh.subMeshCount, prefab.GetComponent<MeshRenderer>().sharedMaterials.Length);

        CityBuilderPrefab meta = prefab.GetComponent<CityBuilderPrefab>();
        Assert.IsNotNull(meta);
        Assert.AreEqual(recipe.spec.width, meta.footprintSize.x, 0.01f);
        Assert.AreEqual(recipe.spec.depth, meta.footprintSize.y, 0.01f);
        Assert.Greater(meta.GetBuildingHeight(), recipe.spec.WallHeight - 0.01f);
        Assert.AreEqual(Vector3.back, meta.GetFrontageDirectionLocal());

        // Pivot al centro dell'impronta, a terra.
        Assert.AreEqual(0f, mesh.bounds.min.y, 0.05f);
        Assert.AreEqual(0f, mesh.bounds.center.x, 0.5f);

        var saved = AssetDatabase.LoadAssetAtPath<ProceduralBuildingRecipe>(folder + "/Prova_Ricetta.asset");
        Assert.IsNotNull(saved);
        Assert.AreEqual(prefab, saved.prefab);
        Assert.AreEqual(recipe.spec.floors, saved.spec.floors);
    }

    [Test]
    public void Bake_AgainUpdatesInPlaceAndKeepsTheGuid()
    {
        ProceduralBuildingBaker.Bake(recipe, folder, "Prova", out _);
        string prefabGuid = AssetDatabase.AssetPathToGUID(folder + "/Prova.prefab");
        string meshGuid = AssetDatabase.AssetPathToGUID(folder + "/Prova_Mesh.asset");
        int verticesBefore = AssetDatabase.LoadAssetAtPath<Mesh>(folder + "/Prova_Mesh.asset").vertexCount;

        recipe.spec.floors = 12;
        ProceduralBuildingBaker.BakeResult again = ProceduralBuildingBaker.Bake(recipe, folder, "Prova", out string error);
        Assert.IsNotNull(again, error);

        Assert.AreEqual(prefabGuid, AssetDatabase.AssetPathToGUID(folder + "/Prova.prefab"));
        Assert.AreEqual(meshGuid, AssetDatabase.AssetPathToGUID(folder + "/Prova_Mesh.asset"));
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/Prova.prefab");
        Mesh mesh = prefab.GetComponent<MeshFilter>().sharedMesh;
        Assert.Greater(mesh.vertexCount, verticesBefore);
        Assert.AreEqual(AssetDatabase.LoadAssetAtPath<Mesh>(folder + "/Prova_Mesh.asset"), mesh);
    }

    [Test]
    public void Bake_RefusesEmptyBuildingsAndFoldersOutsideAssets()
    {
        recipe.spec.width = 0.5f;
        Assert.IsNull(ProceduralBuildingBaker.Bake(recipe, folder, "Vuoto", out string error));
        Assert.IsNotEmpty(error);
        Assert.IsNull(ProceduralBuildingBaker.Bake(recipe, "C:/Temp", "Fuori", out error));
    }

    [Test]
    public void Recipe_GableOrHipIsBakedAsGable()
    {
        recipe.spec.roof = ProceduralRoof.GableOrHip;
        Assert.AreEqual(ProceduralRoof.Gable, ProceduralBuildingBaker.Resolve(recipe.spec).roof);
    }

    [Test]
    public void Window_PreviewFollowsTheRecipe()
    {
        ProceduralBuildingEditorWindow window = ProceduralBuildingEditorWindow.Open();
        try
        {
            Undo.RecordObject(window.Recipe, "test");
            window.Recipe.spec = ProceduralBuildingBaker.DefaultSpec();
            window.Load(recipe);
            float low = window.PreviewMesh.bounds.size.y;

            recipe.spec.floors = 20;
            window.Load(recipe);
            Assert.Greater(window.PreviewMesh.bounds.size.y, low + 30f);

            Texture texture = window.RenderPreview(new Rect(0f, 0f, 256f, 256f));
            Assert.IsNotNull(texture);
        }
        finally
        {
            window.Close();
        }
    }
}
}
