using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Tools;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>"Copia in questo stile": il tipo di strada condiviso diventa dello stile, gli altri stili restano sull'originale.</summary>
public sealed class LocalizeRoadProfileTests
{
    private const string Root = "Assets/__BSCLocalizeRoadTest";

    [SetUp]
    public void SetUp()
    {
        AssetDatabase.DeleteAsset(Root);
        AssetDatabase.CreateFolder("Assets", "__BSCLocalizeRoadTest");
        AssetDatabase.CreateFolder(Root, "Stile");
        AssetDatabase.CreateFolder(Root, "Condivisi");
    }

    [TearDown]
    public void TearDown() => AssetDatabase.DeleteAsset(Root);

    private static T Create<T>(T asset, string path) where T : Object
    {
        AssetDatabase.CreateAsset(asset, path);
        return asset;
    }

    [Test]
    public void SharedRoad_IsCopiedAndUsedByStyleAndItsCities()
    {
        // Valori impostati prima di CreateAsset: così anche l'import su disco li ha, e un ricaricamento
        // dell'asset durante il test (es. un Refresh lanciato da altri pacchetti) non li riporta ai default.
        RoadProfile road = ScriptableObject.CreateInstance<RoadProfile>();
        road.displayName = "Strada";
        road.roadWidth = 7f;
        road = Create(road, Root + "/Condivisi/Strada.asset");

        CityStyle style = ScriptableObject.CreateInstance<CityStyle>();
        style.AddRoadProfile(road);
        style.SetDefaultRoadProfile(road);
        style.roadRoles.mainRoad = road;
        style = Create(style, Root + "/Stile/Stile.asset");

        CityStyle other = ScriptableObject.CreateInstance<CityStyle>();
        other.AddRoadProfile(road);
        other = Create(other, Root + "/Altro.asset");

        CityData city = ScriptableObject.CreateInstance<CityData>();
        city.SetPalette(style);
        city.segments.Add(new CitySegment(1, 1, 2) { roadProfile = road });
        city = Create(city, Root + "/Città.asset");
        foreach (Object asset in new Object[] { road, style, other, city }) EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssets();

        var cities = new List<string>();
        RoadProfile copy = CityStyleUtility.LocalizeRoadProfile(style, road, cities);

        Assert.AreNotSame(road, copy);
        StringAssert.StartsWith(Root + "/Stile/", AssetDatabase.GetAssetPath(copy));
        Assert.AreEqual(7f, copy.roadWidth);
        Assert.IsTrue(style.Contains(copy));
        Assert.IsFalse(style.Contains(road));
        Assert.AreSame(copy, style.DefaultRoadProfile);
        Assert.AreSame(copy, style.roadRoles.mainRoad);
        Assert.AreSame(copy, city.segments[0].roadProfile, "le strade già disegnate usano la copia");
        CollectionAssert.Contains(cities, city.name);
        Assert.IsTrue(other.Contains(road), "l'altro stile resta sull'originale");
        Assert.IsFalse(other.Contains(copy));

        Assert.AreSame(copy, CityStyleUtility.LocalizeRoadProfile(style, copy), "già dello stile: nessuna nuova copia");
    }
}
}
