using NUnit.Framework;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Editor.Tools;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Motore e impostazioni GeNa delle strade nello stile, con migrazione dalla città.</summary>
public sealed class CityRoadMeshStyleTests
{
    private GameObject host;
    private CityData data;
    private CityStyle style;

    [TearDown]
    public void TearDown()
    {
        if (host != null) Object.DestroyImmediate(host);
        if (data != null) Object.DestroyImmediate(data);
        if (style != null) Object.DestroyImmediate(style);
    }

    private CityManager CreateCity(bool styleDefined)
    {
        style = ScriptableObject.CreateInstance<CityStyle>();
        style.roadMeshes.defined = styleDefined;
        data = ScriptableObject.CreateInstance<CityData>();
        data.SetPalette(style);
        host = new GameObject("Città di prova");
        CityManager manager = host.AddComponent<CityManager>();
        manager.SetCityData(data);
        return manager;
    }

    [Test]
    public void LegacyStyle_ReceivesTheCitySettings()
    {
        CityManager manager = CreateCity(false);
        manager.SetRoadMeshEngineId("motore.prova");
        manager.GetLocalGeNaRoadMeshSettings().roadWidth = 9.5f;

        Assert.IsTrue(CityStyleUtility.EnsureRoadMeshesInStyle(manager));
        Assert.IsTrue(style.roadMeshes.defined);
        Assert.AreEqual("motore.prova", style.roadMeshes.engineId);
        Assert.AreEqual(9.5f, style.roadMeshes.geNa.roadWidth);
        Assert.AreSame(style.roadMeshes.geNa, manager.GetGeNaRoadMeshSettings(), "la città legge dallo stile");
        Assert.AreNotSame(manager.GetLocalGeNaRoadMeshSettings(), style.roadMeshes.geNa, "copia, non riferimento");
        Assert.AreSame(style, manager.GetRoadMeshSettingsOwner());
        Assert.IsFalse(CityStyleUtility.EnsureRoadMeshesInStyle(manager), "una volta sola");
    }

    [Test]
    public void DefinedStyle_WinsUnlessTheCityOverrides()
    {
        CityManager manager = CreateCity(true);
        style.roadMeshes.engineId = "motore.stile";
        manager.SetOverrideStyleRoadMeshes(true);
        manager.SetRoadMeshEngineId("motore.città");
        manager.SetOverrideStyleRoadMeshes(false);

        Assert.IsFalse(CityStyleUtility.EnsureRoadMeshesInStyle(manager));
        Assert.AreEqual("motore.stile", manager.GetRoadMeshEngineId());

        manager.SetOverrideStyleRoadMeshes(true);
        Assert.AreEqual("motore.città", manager.GetRoadMeshEngineId());
        Assert.AreSame(manager, manager.GetRoadMeshSettingsOwner());
    }
}
}
