using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Config;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;

namespace BSCCityBuilder.Editor.Tools
{
/// <summary>
/// Converte una città del vecchio formato (palette + set sul CityManager + regole nella configurazione)
/// in uno stile. Riusa gli stessi asset, quindi strade, isolati e zone esistenti restano collegati.
/// </summary>
public static class CityStyleMigration
{
    public static CityStyle Convert(CityManager manager)
    {
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null) return null;
        if (data.GetPalette() is CityStyle existing) return existing;

        CityPalette palette = data.GetPalette();
        var style = ScriptableObject.CreateInstance<CityStyle>();
        style.description = "Convertito dalla città '" + manager.name + "'.";

        if (palette != null)
        {
            foreach (ZoneType zone in palette.ZoneTypes) style.AddZoneType(zone);
            foreach (RoadProfile road in palette.RoadProfiles) style.AddRoadProfile(road);
        }
        foreach (CityBlock block in data.blocks)
            if (block != null) style.AddZoneType(block.zoning);
        foreach (CitySegment segment in data.segments)
            if (segment != null) style.AddRoadProfile(segment.roadProfile);
        RoadProfile defaultRoad = data.GetDefaultRoadProfile();
        if (defaultRoad != null) style.SetDefaultRoadProfile(defaultRoad);

        style.streetFurniture = manager.GetLegacyStreetFurnitureSet();
        style.openSpace = manager.GetLegacyOpenSpaceSet();
        style.traffic = manager.GetLegacyTrafficSet();

        if (manager.GetCityConfig() is AmericanCityConfig american)
        {
            style.zoning = CityZoningEngine.RulesFrom(american);
            style.roadRoles.highway = american.highwayProfile;
            style.roadRoles.mainRoad = american.majorGridProfile;
            style.roadRoles.localStreet = american.localStreetProfile;
            style.roadRoles.localAvenue = american.localAvenueProfile;
            style.roadRoles.alley = american.alleyProfile;
            foreach (RoadProfile road in new[] { american.highwayProfile, american.majorGridProfile, american.localStreetProfile,
                         american.localAvenueProfile, american.alleyProfile })
                style.AddRoadProfile(road);
            foreach (CityZoneBand band in style.zoning.bands) style.AddZoneType(band.zone);
            style.AddZoneType(style.zoning.arterialZone);
            style.AddZoneType(style.zoning.parkZone);
        }
        else
        {
            // Città disegnata a mano: le zone già dipinte restano finché non si attivano le regole.
            style.zoning.enabled = false;
        }

        string folder = CityStyleUtility.UniqueFolder(CityStyleUtility.StylesRoot, manager.name);
        AssetDatabase.CreateAsset(style, folder + "/" + System.IO.Path.GetFileName(folder) + ".asset");
        Undo.RecordObject(data, "Converti in stile");
        data.SetPalette(style);
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();
        Debug.Log("[CityBuilder] Stile creato: " + AssetDatabase.GetAssetPath(style), style);
        return style;
    }
}
}
