using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Components;
using BSCCityBuilder.Config;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Plugins;

namespace BSCCityBuilder.Editor.Tools
{
/// <summary>
/// Menu item per creare asset CityData
/// </summary>
public static class CityBuilderMenu
{
    public static void CreateCityData()
    {
        CityData newData = ScriptableObject.CreateInstance<CityData>();
        
        string path = CityBuilderAssetPaths.CreateUniqueAsset(newData, "CityData.asset");
        AssetDatabase.Refresh();
        
        EditorUtility.FocusProjectWindow();
        Selection.activeObject = newData;
        
        Debug.Log($"[CityBuilder] CityData asset creato: {path}");
    }


    public static void SetupDefaultZoneTypes()
    {
        string baseFolder = CityBuilderAssetPaths.DataFolder + "/ZoneTypes";
        int createdCount = EnsureDefaultZoneTypes();
        string message = createdCount > 0
            ? $"Creati {createdCount} asset ZoneType in {baseFolder}."
            : "Tutti i ZoneType di default sono già presenti.";

        Debug.Log($"[CityBuilder] {message}");
        EditorUtility.DisplayDialog("Setup Zone Types", message, "OK");
    }

    /// <summary>Crea (se mancano) le 5 zone di default senza dialoghi; restituisce quante ne ha create.</summary>
    public static int EnsureDefaultZoneTypes()
    {
        string baseFolder = CityBuilderAssetPaths.DataFolder + "/ZoneTypes";
        CityBuilderAssetPaths.EnsureFolder(baseFolder);

        // I 5 ZoneType corrispondono 1:1 ai ring del preset americano:
        // Center→CBD, Commercial→Inner City, Residential→Urban Residential,
        // Suburban→Suburbs, Rural→Exurbs
        int createdCount = 0;
        createdCount += CreateZoneTypeIfMissing(baseFolder, "Center",      new Color(1.0f, 0.42f, 0.21f), 30f, "CBD/Downtown ad alta densità. Grattacieli e commercio.");
        createdCount += CreateZoneTypeIfMissing(baseFolder, "Commercial",  new Color(0.29f, 0.56f, 0.85f), 14f, "Inner city: retail, uffici e uso misto.");
        createdCount += CreateZoneTypeIfMissing(baseFolder, "Residential", new Color(0.3f, 0.68f, 0.31f),  8f,  "Residenziale urbano a media densità.");
        createdCount += CreateZoneTypeIfMissing(baseFolder, "Suburban",    new Color(0.55f, 0.76f, 0.29f), 5f,  "Periferia: case unifamiliari e villette.");
        createdCount += CreateZoneTypeIfMissing(baseFolder, "Rural",       new Color(0.80f, 0.73f, 0.56f), 3f,  "Exurbs: aree rurali e insediamenti sparsi.");

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return createdCount;
    }

    /// <summary>
    /// Collega automaticamente i 5 ZoneType di default ai ring del config americano.
    /// Richiede che i ZoneType siano stati creati con SetupDefaultZoneTypes().
    /// </summary>
    public static void LinkAmericanZoneTypesToConfig(AmericanCityConfig config)
    {
        if (config == null || config.zoneRings == null || config.zoneRings.Count != 5) return;

        string[] names = { "Center", "Commercial", "Residential", "Suburban", "Rural" };
        for (int i = 0; i < 5; i++)
        {
            string[] guids = AssetDatabase.FindAssets($"t:ZoneType {names[i]}");
            foreach (string guid in guids)
            {
                ZoneType zt = AssetDatabase.LoadAssetAtPath<ZoneType>(AssetDatabase.GUIDToAssetPath(guid));
                if (zt != null && zt.GetDisplayName() == names[i])
                {
                    config.zoneRings[i].zoneType = zt;
                    break;
                }
            }
        }
        EditorUtility.SetDirty(config);
    }

    /// <summary>
    /// Collega i 4 ZoneType del preset di gioco ai ring per etichetta keyword.
    /// CBD → Center, Inner City → Commercial, Residential → Residential, Suburban → Suburban.
    /// Funziona sia con ResetToGameDefaults (4 ring) che con configurazioni custom.
    /// </summary>
    public static void LinkGameZoneTypesToConfig(AmericanCityConfig config)
    {
        if (config == null || config.zoneRings == null || config.zoneRings.Count == 0) return;

        // (keyword nel label ring → nome ZoneType asset)
        var keywordToAsset = new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase)
        {
            { "CBD",         "Center"      },
            { "Downtown",    "Center"      },
            { "Inner",       "Commercial"  },
            { "Residential", "Residential" },
            { "Urban",       "Residential" },
            { "Suburb",      "Suburban"    },
            { "Rural",       "Rural"       },
            { "Exurb",       "Rural"       },
        };

        foreach (ZoneRing ring in config.zoneRings)
        {
            if (ring == null) continue;
            foreach (var kv in keywordToAsset)
            {
                if (!ring.label.Contains(kv.Key, System.StringComparison.OrdinalIgnoreCase)) continue;
                string[] guids = AssetDatabase.FindAssets($"t:ZoneType {kv.Value}");
                foreach (string guid in guids)
                {
                    ZoneType zt = AssetDatabase.LoadAssetAtPath<ZoneType>(AssetDatabase.GUIDToAssetPath(guid));
                    if (zt != null && zt.GetDisplayName() == kv.Value)
                    {
                        ring.zoneType = zt;
                        break;
                    }
                }
                break;
            }
        }
        EditorUtility.SetDirty(config);
    }

    /// <summary>
    /// Collega i profili stradali di default (Autostrada, Strada Principale, Via Locale, Vicolo)
    /// ai campi corrispondenti di AmericanCityConfig.
    /// </summary>
    public static void LinkDefaultRoadProfilesToConfig(AmericanCityConfig config)
    {
        if (config == null) return;

        void TryLink(string assetName, System.Action<RoadProfile> setter)
        {
            string[] guids = AssetDatabase.FindAssets($"t:RoadProfile {assetName}");
            foreach (string guid in guids)
            {
                RoadProfile rp = AssetDatabase.LoadAssetAtPath<RoadProfile>(AssetDatabase.GUIDToAssetPath(guid));
                if (rp != null && rp.GetDisplayName() == assetName)
                {
                    setter(rp);
                    return;
                }
            }
        }

        TryLink("Autostrada",       rp => config.highwayProfile     = rp);
        TryLink("Strada Principale", rp => config.majorGridProfile   = rp);
        TryLink("Via Locale",       rp => config.localStreetProfile  = rp);
        TryLink("Vicolo",           rp => config.alleyProfile        = rp);
        EditorUtility.SetDirty(config);
    }

    public static void SetupDefaultRoadProfiles()
    {
        string baseFolder = CityBuilderAssetPaths.DataFolder + "/RoadProfiles";
        CityBuilderAssetPaths.EnsureFolder(baseFolder);

        int createdCount = 0;
        createdCount += CreateRoadProfileIfMissing(baseFolder, "Autostrada", RoadHierarchyLevel.Highway, 22f, new Color(0.75f, 0.25f, 0.2f), 14f, 5f, "Asse veloce a carreggiate multiple, con larghezza complessiva adatta a una città americana.");
        createdCount += CreateRoadProfileIfMissing(baseFolder, "Strada Principale", RoadHierarchyLevel.MainRoad, 13f, new Color(0.95f, 0.65f, 0.2f), 9f, 3f, "Arteria urbana a più corsie che collega quartieri e distribuisce il traffico.");
        createdCount += CreateRoadProfileIfMissing(baseFolder, "Via Locale", RoadHierarchyLevel.LocalStreet, 8f, new Color(0.45f, 0.65f, 0.95f), 6f, 2f, "Strada urbana di quartiere a doppio senso.");
        createdCount += CreateRoadProfileIfMissing(baseFolder, "Vicolo", RoadHierarchyLevel.Alley, 5f, new Color(0.5f, 0.8f, 0.55f), 3.5f, 1f, "Connessione minuta o di servizio.");

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        string message = createdCount > 0
            ? $"Creati {createdCount} asset RoadProfile in {baseFolder}."
            : "Tutti i RoadProfile di default sono già presenti.";

        Debug.Log($"[CityBuilder] {message}");
        EditorUtility.DisplayDialog("Setup Road Profiles", message, "OK");
    }

    // ─────────────────────────────────────────────────────────────────────────
    // PROFILI CON SEZIONE STRADALE (PRESET MANHATTAN)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>Profili con sezione stradale completa creati da <see cref="SetupCrossSectionRoadProfiles"/>.</summary>
    public sealed class CrossSectionProfiles
    {
        public RoadProfile avenue;
        public RoadProfile street;
        public RoadProfile bikeStreet;
        public RoadProfile highway;
        public RoadProfile alley;
        public int created;
        public readonly System.Collections.Generic.List<RoadProfile> createdAssets = new System.Collections.Generic.List<RoadProfile>();
    }

    public static void SetupCrossSectionRoadProfilesMenu()
    {
        CrossSectionProfiles profiles = SetupCrossSectionRoadProfiles();
        string message = profiles.created > 0
            ? $"Creati {profiles.created} profili con sezione stradale in {CrossSectionFolder}."
            : "Tutti i profili con sezione stradale sono già presenti.";
        Debug.Log($"[CityBuilder] {message}");
        EditorUtility.DisplayDialog("Profili sezione stradale", message, "OK");
    }

    private static string CrossSectionFolder => CityBuilderAssetPaths.DataFolder + "/RoadProfiles/CrossSection";

    /// <summary>
    /// Aggiunge marciapiedi e segnaletica a profili esistenti che non li hanno (strade principali 4 m,
    /// locali 3 m; vicoli e autostrade restano senza marciapiede). Modifica solo i campi vuoti
    /// o a zero; registra l'Undo. Restituisce il numero di profili modificati.
    /// </summary>
    public static int AddDefaultSidewalks(IEnumerable<RoadProfile> profiles)
    {
        string folder = CrossSectionFolder;
        string materials = folder + "/Materials";
        CityBuilderAssetPaths.EnsureFolder(folder);
        CityBuilderAssetPaths.EnsureFolder(materials);
        Material sidewalk = CreateOrLoadMaterial(materials, "Sidewalk",   new Color(0.62f, 0.61f, 0.58f));
        Material curb     = CreateOrLoadMaterial(materials, "Curb",       new Color(0.52f, 0.51f, 0.49f));
        Material marking  = CreateOrLoadMaterial(materials, "Marking",    new Color(0.92f, 0.92f, 0.90f));
        Material center   = CreateOrLoadMaterial(materials, "CenterLine", new Color(0.95f, 0.72f, 0.12f));
        AssetDatabase.SaveAssets();

        int changed = 0;
        foreach (RoadProfile profile in profiles)
        {
            if (profile == null) continue;
            Undo.RecordObject(profile, "Add Sidewalks");
            bool modified = false;
            float width = profile.hierarchyLevel == RoadHierarchyLevel.MainRoad ? 4f
                : profile.hierarchyLevel == RoadHierarchyLevel.LocalStreet ? 3f : 0f;
            if (width > 0f && profile.sidewalkWidth <= 0.01f)
            {
                profile.sidewalkWidth = width;
                profile.curbRadius = profile.hierarchyLevel == RoadHierarchyLevel.MainRoad ? 4.5f : 4f;
                modified = true;
            }
            if (profile.HasSidewalks && profile.sidewalkMaterial == null) { profile.sidewalkMaterial = sidewalk; modified = true; }
            if (profile.HasSidewalks && profile.curbMaterial == null) { profile.curbMaterial = curb; modified = true; }
            if (profile.hierarchyLevel != RoadHierarchyLevel.Alley && profile.markingMaterial == null)
            {
                profile.markingMaterial = marking;
                profile.centerLineMaterial = profile.centerLineMaterial != null ? profile.centerLineMaterial : center;
                // Corsie dedotte dalla carreggiata esistente (useCrossSection resta spento).
                profile.lanesPerDirection = Mathf.Clamp(Mathf.FloorToInt(profile.roadWidth / 2f / Mathf.Max(2f, profile.laneWidth)), 1, 5);
                modified = true;
            }
            if (!modified) continue;
            EditorUtility.SetDirty(profile);
            changed++;
        }
        AssetDatabase.SaveAssets();
        return changed;
    }

    /// <summary>
    /// Crea (se mancano) i profili Avenue, Street, Bike Street, Highway e Alley con corsie,
    /// sosta, marciapiedi e segnaletica, più i materiali base (asfalto, marciapiede, cordolo,
    /// strisce bianche e mezzeria gialla). I profili esistenti non vengono modificati.
    /// </summary>
    public static CrossSectionProfiles SetupCrossSectionRoadProfiles()
    {
        string folder = CrossSectionFolder;
        string materials = folder + "/Materials";
        CityBuilderAssetPaths.EnsureFolder(folder);
        CityBuilderAssetPaths.EnsureFolder(materials);

        Material asphalt  = CreateOrLoadMaterial(materials, "Asphalt",    new Color(0.18f, 0.18f, 0.19f));
        Material sidewalk = CreateOrLoadMaterial(materials, "Sidewalk",   new Color(0.62f, 0.61f, 0.58f));
        Material curb     = CreateOrLoadMaterial(materials, "Curb",       new Color(0.52f, 0.51f, 0.49f));
        Material marking  = CreateOrLoadMaterial(materials, "Marking",    new Color(0.92f, 0.92f, 0.90f));
        Material center   = CreateOrLoadMaterial(materials, "CenterLine", new Color(0.95f, 0.72f, 0.12f));
        AssetDatabase.SaveAssets();

        var result = new CrossSectionProfiles();
        result.avenue = CreateCrossSectionProfile(folder, "Avenue", RoadHierarchyLevel.MainRoad,
            new Color(0.95f, 0.65f, 0.2f), result, p =>
            {
                p.lanesPerDirection = 2; p.parkingLaneWidth = 2.4f; p.sidewalkWidth = 5f; p.curbRadius = 4.5f;
                p.intersectionClearanceRadius = 10f; p.crosswalkWidth = 4f;
                p.description = "Avenue: 2 corsie per senso, sosta su entrambi i lati, marciapiedi da 5 m.";
            });
        result.street = CreateCrossSectionProfile(folder, "Street", RoadHierarchyLevel.LocalStreet,
            new Color(0.45f, 0.65f, 0.95f), result, p =>
            {
                p.lanesPerDirection = 1; p.parkingLaneWidth = 2.4f; p.sidewalkWidth = 4f; p.curbRadius = 4f;
                p.intersectionClearanceRadius = 7f; p.crosswalkWidth = 3f;
                p.description = "Strada trasversale: 1 corsia per senso, sosta, marciapiedi da 4 m.";
            });
        result.bikeStreet = CreateCrossSectionProfile(folder, "Bike Street", RoadHierarchyLevel.LocalStreet,
            new Color(0.3f, 0.8f, 0.6f), result, p =>
            {
                p.lanesPerDirection = 1; p.parkingLaneWidth = 2.2f; p.bikeLaneWidth = 1.8f; p.sidewalkWidth = 3.5f;
                p.curbRadius = 3.5f; p.intersectionClearanceRadius = 7f; p.crosswalkWidth = 3f;
                p.description = "Strada con pista ciclabile per lato tra corsia e sosta.";
            });
        result.highway = CreateCrossSectionProfile(folder, "Highway", RoadHierarchyLevel.Highway,
            new Color(0.75f, 0.25f, 0.2f), result, p =>
            {
                p.lanesPerDirection = 3; p.medianWidth = 2f; p.sidewalkWidth = 0f; p.crosswalks = false;
                p.intersectionClearanceRadius = 14f; p.blockInset = 6f;
                p.description = "Autostrada: 3 corsie per senso, spartitraffico, nessun marciapiede né attraversamento.";
            });
        result.alley = CreateCrossSectionProfile(folder, "Alley", RoadHierarchyLevel.Alley,
            new Color(0.5f, 0.8f, 0.55f), result, p =>
            {
                p.useCrossSection = false; p.roadWidth = 4.5f; p.oneWay = true; p.sidewalkWidth = 0f;
                p.laneMarkings = false; p.crosswalks = false; p.intersectionClearanceRadius = 3f;
                p.description = "Vicolo di servizio a senso unico, senza marciapiedi né segnaletica.";
            });

        foreach (RoadProfile profile in new[] { result.avenue, result.street, result.bikeStreet, result.highway, result.alley })
        {
            if (profile == null || !result.createdAssets.Contains(profile)) continue;
            profile.meshMaterial = asphalt;
            profile.sidewalkMaterial = sidewalk;
            profile.curbMaterial = curb;
            profile.markingMaterial = profile.laneMarkings || profile.crosswalks ? marking : null;
            profile.centerLineMaterial = profile.laneMarkings ? center : null;
            EditorUtility.SetDirty(profile);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return result;
    }

    /// <summary>Assegna i materiali base (asfalto, marciapiede, cordolo, strisce) ai campi vuoti del profilo.</summary>
    public static void ApplyBaseRoadMaterials(RoadProfile profile)
    {
        if (profile == null) return;
        string materials = CrossSectionFolder + "/Materials";
        CityBuilderAssetPaths.EnsureFolder(materials);
        Undo.RecordObject(profile, "Materiali base strada");
        if (profile.meshMaterial == null) profile.meshMaterial = CreateOrLoadMaterial(materials, "Asphalt", new Color(0.18f, 0.18f, 0.19f));
        if (profile.sidewalkMaterial == null) profile.sidewalkMaterial = CreateOrLoadMaterial(materials, "Sidewalk", new Color(0.62f, 0.61f, 0.58f));
        if (profile.curbMaterial == null) profile.curbMaterial = CreateOrLoadMaterial(materials, "Curb", new Color(0.52f, 0.51f, 0.49f));
        if (profile.markingMaterial == null && (profile.laneMarkings || profile.crosswalks))
            profile.markingMaterial = CreateOrLoadMaterial(materials, "Marking", new Color(0.92f, 0.92f, 0.90f));
        if (profile.centerLineMaterial == null && profile.laneMarkings)
            profile.centerLineMaterial = CreateOrLoadMaterial(materials, "CenterLine", new Color(0.95f, 0.72f, 0.12f));
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
    }

    private static RoadProfile CreateCrossSectionProfile(string folder, string assetName, RoadHierarchyLevel level,
        Color color, CrossSectionProfiles result, System.Action<RoadProfile> setup)
    {
        string path = $"{folder}/{assetName}.asset";
        RoadProfile existing = AssetDatabase.LoadAssetAtPath<RoadProfile>(path);
        if (existing != null) return existing;

        RoadProfile profile = ScriptableObject.CreateInstance<RoadProfile>();
        profile.displayName = assetName;
        profile.hierarchyLevel = level;
        profile.debugColor = color;
        profile.useCrossSection = true;
        profile.laneWidth = 3.25f;
        profile.curbHeight = 0.15f;
        setup(profile);
        profile.ApplyCrossSection();
        AssetDatabase.CreateAsset(profile, path);
        result.created++;
        result.createdAssets.Add(profile);
        return profile;
    }

    /// <summary>
    /// Preset Manhattan su una config americana: isolati rettangolari, profili con
    /// marciapiedi (avenue lungo Z, street lungo X) e nessun vicolo o autostrada radiale.
    /// </summary>
    public static void ApplyManhattanPreset(AmericanCityConfig config)
    {
        if (config == null) return;
        CrossSectionProfiles profiles = SetupCrossSectionRoadProfiles();
        Undo.RecordObject(config, "Apply Manhattan Preset");
        config.ResetToManhattanDefaults();
        config.majorGridProfile = profiles.avenue;
        config.localAvenueProfile = profiles.avenue;
        config.localStreetProfile = profiles.street;
        config.highwayProfile = profiles.highway;
        config.alleyProfile = profiles.alley;
        LinkAmericanZoneTypesToConfig(config);
        EditorUtility.SetDirty(config);
        AssetDatabase.SaveAssets();
    }

    private static int CreateZoneTypeIfMissing(string folder, string assetName, Color color, float buildingHeight, string description)
    {
        string[] existing = AssetDatabase.FindAssets($"t:ZoneType {assetName}");
        for (int i = 0; i < existing.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(existing[i]);
            ZoneType existingAsset = AssetDatabase.LoadAssetAtPath<ZoneType>(path);
            if (existingAsset != null && existingAsset.GetDisplayName() == assetName)
            {
                return 0;
            }
        }

        ZoneType zoneType = ScriptableObject.CreateInstance<ZoneType>();
        zoneType.displayName = assetName;
        zoneType.zoneColor = color;
        zoneType.buildingHeight = buildingHeight;
        zoneType.description = description;

        string pathForAsset = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{assetName}.asset");
        AssetDatabase.CreateAsset(zoneType, pathForAsset);
        return 1;
    }

    private static int CreateRoadProfileIfMissing(string folder, string assetName, RoadHierarchyLevel hierarchyLevel, float roadWidth, Color color, float intersectionClearanceRadius, float blockInset, string description)
    {
        string[] existing = AssetDatabase.FindAssets($"t:RoadProfile {assetName}");
        for (int i = 0; i < existing.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(existing[i]);
            RoadProfile existingAsset = AssetDatabase.LoadAssetAtPath<RoadProfile>(path);
            if (existingAsset != null && existingAsset.GetDisplayName() == assetName)
            {
                return 0;
            }
        }

        RoadProfile roadProfile = ScriptableObject.CreateInstance<RoadProfile>();
        roadProfile.displayName = assetName;
        roadProfile.hierarchyLevel = hierarchyLevel;
        roadProfile.roadWidth = roadWidth;
        roadProfile.debugColor = color;
        roadProfile.intersectionClearanceRadius = intersectionClearanceRadius;
        roadProfile.blockInset = blockInset;
        roadProfile.description = description;

        string pathForAsset = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{assetName}.asset");
        AssetDatabase.CreateAsset(roadProfile, pathForAsset);
        return 1;
    }

    public static void CreateAmericanCityConfig()
    {
        string folder = CityBuilderAssetPaths.DataFolder;
        CityBuilderAssetPaths.EnsureFolder(folder);

        // Crea prima i ZoneType di default (no-op se già presenti)
        string baseFolder = CityBuilderAssetPaths.DataFolder + "/ZoneTypes";
        CityBuilderAssetPaths.EnsureFolder(baseFolder);
        CreateZoneTypeIfMissing(baseFolder, "Center",      new Color(1.0f, 0.42f, 0.21f), 30f, "CBD/Downtown ad alta densità.");
        CreateZoneTypeIfMissing(baseFolder, "Commercial",  new Color(0.29f, 0.56f, 0.85f), 14f, "Inner city: retail, uffici e uso misto.");
        CreateZoneTypeIfMissing(baseFolder, "Residential", new Color(0.3f, 0.68f, 0.31f),  8f,  "Residenziale urbano a media densità.");
        CreateZoneTypeIfMissing(baseFolder, "Suburban",    new Color(0.55f, 0.76f, 0.29f), 5f,  "Periferia: case unifamiliari e villette.");
        CreateZoneTypeIfMissing(baseFolder, "Rural",       new Color(0.80f, 0.73f, 0.56f), 3f,  "Exurbs: aree rurali e insediamenti sparsi.");
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        AmericanCityConfig config = ScriptableObject.CreateInstance<AmericanCityConfig>();
        config.ResetToAmericanDefaults();
        string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/AmericanCityConfig.asset");

        AssetDatabase.CreateAsset(config, path);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // Collega i ZoneType ai ring
        LinkAmericanZoneTypesToConfig(config);
        AssetDatabase.SaveAssets();

        EditorUtility.FocusProjectWindow();
        Selection.activeObject = config;

        Debug.Log($"[CityBuilder] AmericanCityConfig creato con ZoneType collegati: {path}");
    }

    // ─────────────────────────────────────────────────────────────────────────
    // CREATE EXAMPLE PREFABS AND ZONE DATA
    // ─────────────────────────────────────────────────────────────────────────

    public static void CreateExamplePrefabsAndZoneData()
    {
        EnsureExamplePrefabsAndZoneData();
        EditorUtility.DisplayDialog(
            "Example Prefabs Creati",
            $"Creati 13 prefab di esempio con materiali colorati.\n\nPath: {CityBuilderAssetPaths.DataFolder}/Examples\n\nI prefab sono stati collegati alle 5 ZoneType.",
            "OK");
    }

    /// <summary>Crea i prefab di esempio e li collega alle 5 zone di default, senza dialoghi.</summary>
    public static void EnsureExamplePrefabsAndZoneData()
    {
        string examplesRoot  = CityBuilderAssetPaths.DataFolder + "/Examples";
        string materialsPath = examplesRoot + "/Materials";
        string prefabsPath   = examplesRoot + "/Prefabs";

        CityBuilderAssetPaths.EnsureFolder(examplesRoot);
        EnsureFolder(materialsPath);
        EnsureFolder(prefabsPath);

        // ── Materials ─────────────────────────────────────────────────────────
        Material matSkyscraper  = CreateOrLoadMaterial(materialsPath, "Skyscraper",    new Color(0.40f, 0.50f, 0.70f)); // blu-vetro
        Material matOfficeTower = CreateOrLoadMaterial(materialsPath, "OfficeTower",   new Color(0.20f, 0.25f, 0.35f)); // vetro scuro
        Material matShop        = CreateOrLoadMaterial(materialsPath, "Shop",          new Color(0.85f, 0.55f, 0.20f)); // arancio caldo
        Material matOffice      = CreateOrLoadMaterial(materialsPath, "Office",        new Color(0.45f, 0.60f, 0.75f)); // blu-grigio
        Material matApartment   = CreateOrLoadMaterial(materialsPath, "Apartment",     new Color(0.85f, 0.78f, 0.65f)); // panna
        Material matRowHouse    = CreateOrLoadMaterial(materialsPath, "RowHouse",      new Color(0.70f, 0.38f, 0.28f)); // mattone
        Material matHouseWall   = CreateOrLoadMaterial(materialsPath, "HouseWall",     new Color(0.95f, 0.92f, 0.80f)); // giallo pallido
        Material matRoof        = CreateOrLoadMaterial(materialsPath, "Roof",          new Color(0.55f, 0.25f, 0.20f)); // rosso tetto
        Material matVilla       = CreateOrLoadMaterial(materialsPath, "Villa",         new Color(0.88f, 0.84f, 0.76f)); // bianco avorio
        Material matFarmhouse   = CreateOrLoadMaterial(materialsPath, "Farmhouse",     new Color(0.60f, 0.47f, 0.33f)); // marrone terra
        Material matBarn        = CreateOrLoadMaterial(materialsPath, "Barn",          new Color(0.65f, 0.15f, 0.10f)); // rosso fienile
        Material matPark        = CreateOrLoadMaterial(materialsPath, "Park",          new Color(0.22f, 0.62f, 0.18f)); // verde parco
        Material matPlaza       = CreateOrLoadMaterial(materialsPath, "Plaza",         new Color(0.75f, 0.72f, 0.68f)); // pietra chiara

        AssetDatabase.SaveAssets();

        // ── Prefab buildings ─────────────────────────────────────────────────
        // Center
        GameObject skyscraperPrefab  = CreateBuildingPrefab(prefabsPath, "Skyscraper",      new Vector3(6f, 30f, 6f),  matSkyscraper);
        GameObject officeTowerPrefab = CreateBuildingPrefab(prefabsPath, "OfficeTower",     new Vector3(8f, 20f, 8f),  matOfficeTower);
        // Commercial
        GameObject shopPrefab        = CreateBuildingPrefab(prefabsPath, "Shop",            new Vector3(10f, 5f, 8f),  matShop);
        GameObject officePrefab      = CreateBuildingPrefab(prefabsPath, "OfficeBuilding",  new Vector3(8f, 14f, 8f),  matOffice);
        // Residential
        GameObject apartmentPrefab   = CreateBuildingPrefab(prefabsPath, "ApartmentBlock",  new Vector3(8f, 8f, 8f),   matApartment);
        GameObject rowHousePrefab    = CreateBuildingPrefab(prefabsPath, "RowHouse",        new Vector3(6f, 8f, 6f),   matRowHouse);
        // Suburban
        GameObject housePrefab       = CreateHousePrefab   (prefabsPath, "DetachedHouse",   7f, 4f, 7f, 2.5f,         matHouseWall, matRoof);
        GameObject villaPrefab       = CreateHousePrefab   (prefabsPath, "Villa",           9f, 4.5f, 9f, 2.0f,       matVilla,     matRoof);
        // Rural
        GameObject farmhousePrefab   = CreateBuildingPrefab(prefabsPath, "Farmhouse",       new Vector3(6f, 4f, 8f),   matFarmhouse);
        GameObject barnPrefab        = CreateBuildingPrefab(prefabsPath, "Barn",            new Vector3(10f, 6f, 12f), matBarn);
        // Shared open-space
        GameObject parkPrefab        = CreateGroundPrefab  (prefabsPath, "Park",            new Vector3(16f, 0.25f, 16f), matPark);
        GameObject plazaPrefab       = CreateGroundPrefab  (prefabsPath, "Plaza",           new Vector3(12f, 0.30f, 12f), matPlaza);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // ── Collega alle ZoneType ─────────────────────────────────────────────
        AssignPrefabsToZoneType("Center",      new[] { skyscraperPrefab, officeTowerPrefab, plazaPrefab });
        AssignPrefabsToZoneType("Commercial",  new[] { shopPrefab,       officePrefab,      plazaPrefab });
        AssignPrefabsToZoneType("Residential", new[] { apartmentPrefab,  rowHousePrefab,    parkPrefab  });
        AssignPrefabsToZoneType("Suburban",    new[] { housePrefab,      villaPrefab,        parkPrefab  });
        AssignPrefabsToZoneType("Rural",       new[] { farmhousePrefab,  barnPrefab,         parkPrefab  });

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("[CityBuilder] CreateExamplePrefabsAndZoneData completato.");
    }

    // ─────────────────────────────────────────────────────────────────────────
    // PLUGIN SYSTEM
    // ─────────────────────────────────────────────────────────────────────────

    public static void SetupPluginSettings()
    {
        var settings = CityPluginSettingsEditorUtility.GetOrCreateSettings();
        EditorUtility.FocusProjectWindow();
        Selection.activeObject = settings;

        string msg = "CityPluginSettings asset pronto.\n\n" +
                     "Aprire Window/City Builder/Plugin Browser per configurare i plugin attivi.";
        EditorUtility.DisplayDialog("Plugin Settings", msg, "OK");
        Debug.Log("[CityBuilder] Plugin settings: " + AssetDatabase.GetAssetPath(settings));
    }

    public static void OpenPluginBrowser()
    {
        CityPluginBrowserWindow.ShowWindow();
    }

    [MenuItem("Tools/City Builder/Avanzate/Ricarica registro plugin", false, 301)]
    public static void ReloadPluginRegistry()
    {
        CityPluginRegistry.Refresh();
        int count = 0;
        foreach (CityPluginCategory cat in System.Enum.GetValues(typeof(CityPluginCategory)))
            count += CityPluginRegistry.GetPlugins(cat).Count;

        string msg = $"Registry ricaricato. {count} plugin totali rilevati.";
        EditorUtility.DisplayDialog("Plugin Registry", msg, "OK");
        Debug.Log($"[CityBuilder] {msg}");
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static void EnsureFolder(string folderPath)
    {
        if (!AssetDatabase.IsValidFolder(folderPath))
        {
            string parent     = System.IO.Path.GetDirectoryName(folderPath).Replace('\\', '/');
            string folderName = System.IO.Path.GetFileName(folderPath);
            AssetDatabase.CreateFolder(parent, folderName);
        }
    }

    /// <summary>Materiale di esempio per il suolo degli isolati (pavimentazione grigio-bruna).</summary>
    public static Material CreateExampleBlockGroundMaterial()
    {
        string materials = CityBuilderAssetPaths.DataFolder + "/OpenSpace/Materials";
        CityBuilderAssetPaths.EnsureFolder(CityBuilderAssetPaths.DataFolder + "/OpenSpace");
        CityBuilderAssetPaths.EnsureFolder(materials);
        Material material = CreateOrLoadMaterial(materials, "BlockGround", new Color(0.5f, 0.47f, 0.42f));
        AssetDatabase.SaveAssets();
        return material;
    }

    private static Material CreateOrLoadMaterial(string folder, string matName, Color color)
    {
        string matPath = $"{folder}/{matName}.mat";
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (existing != null) return existing;

        Shader shader = Shader.Find("HDRP/Lit")
                     ?? Shader.Find("Universal Render Pipeline/Lit")
                     ?? Shader.Find("Standard");

        Material mat = new Material(shader) { name = matName };
        // _BaseColor works for HDRP/Lit and URP/Lit; _Color for Standard
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", color);
        else
            mat.SetColor("_Color", color);

        AssetDatabase.CreateAsset(mat, matPath);
        return mat;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // ARREDO URBANO DI ESEMPIO
    // ─────────────────────────────────────────────────────────────────────────

    public static void CreateExampleStreetFurnitureMenu()
    {
        StreetFurnitureSet set = CreateExampleStreetFurniture();
        EditorUtility.FocusProjectWindow();
        Selection.activeObject = set;
        EditorUtility.DisplayDialog("Arredo urbano",
            "Street Furniture Set di esempio pronto in " + AssetDatabase.GetAssetPath(set) +
            ".\nAssegnalo al CityManager nella sezione Strade (Arredo urbano).", "OK");
    }

    /// <summary>
    /// Crea (se mancano) prefab segnaposto (lampione, albero, semaforo, idrante, panchina,
    /// cestino) e uno StreetFurnitureSet con regole tipiche di una città americana.
    /// </summary>
    public static StreetFurnitureSet CreateExampleStreetFurniture()
    {
        string folder = CityBuilderAssetPaths.DataFolder + "/StreetFurniture";
        string prefabs = folder + "/Prefabs";
        string materials = folder + "/Materials";
        CityBuilderAssetPaths.EnsureFolder(folder);
        CityBuilderAssetPaths.EnsureFolder(prefabs);
        CityBuilderAssetPaths.EnsureFolder(materials);

        Material metal = CreateOrLoadMaterial(materials, "Metal", new Color(0.18f, 0.2f, 0.22f));
        Material light = CreateOrLoadMaterial(materials, "LampHead", new Color(1f, 0.92f, 0.7f));
        Material bark = CreateOrLoadMaterial(materials, "Bark", new Color(0.35f, 0.24f, 0.15f));
        Material leaves = CreateOrLoadMaterial(materials, "Leaves", new Color(0.2f, 0.45f, 0.18f));
        Material signal = CreateOrLoadMaterial(materials, "SignalHead", new Color(0.12f, 0.12f, 0.1f));
        Material hydrant = CreateOrLoadMaterial(materials, "Hydrant", new Color(0.75f, 0.12f, 0.1f));
        Material wood = CreateOrLoadMaterial(materials, "BenchWood", new Color(0.5f, 0.33f, 0.18f));
        Material bin = CreateOrLoadMaterial(materials, "Bin", new Color(0.12f, 0.28f, 0.16f));
        AssetDatabase.SaveAssets();

        // Convenzione: pivot al suolo, asse Z verso la carreggiata (o verso il traffico per il semaforo).
        GameObject lamp = CreatePropPrefab(prefabs, "StreetLamp", root =>
        {
            AddPart(root, PrimitiveType.Cylinder, metal, new Vector3(0f, 3.5f, 0f), new Vector3(0.18f, 3.5f, 0.18f));
            AddPart(root, PrimitiveType.Cube, metal, new Vector3(0f, 6.9f, 0.9f), new Vector3(0.12f, 0.12f, 1.8f));
            AddPart(root, PrimitiveType.Cube, light, new Vector3(0f, 6.8f, 1.8f), new Vector3(0.35f, 0.15f, 0.6f));
        });
        GameObject tree = CreatePropPrefab(prefabs, "StreetTree", root =>
        {
            AddPart(root, PrimitiveType.Cylinder, bark, new Vector3(0f, 1.5f, 0f), new Vector3(0.3f, 1.5f, 0.3f));
            AddPart(root, PrimitiveType.Sphere, leaves, new Vector3(0f, 4.6f, 0f), new Vector3(3.6f, 3.8f, 3.6f));
        });
        GameObject trafficSignal = CreatePropPrefab(prefabs, "TrafficSignal", root =>
        {
            AddPart(root, PrimitiveType.Cylinder, metal, new Vector3(0f, 3f, 0f), new Vector3(0.25f, 3f, 0.25f));
            AddPart(root, PrimitiveType.Cube, metal, new Vector3(2.75f, 5.8f, 0f), new Vector3(5.5f, 0.15f, 0.15f));
            AddPart(root, PrimitiveType.Cube, signal, new Vector3(4.5f, 5.2f, 0.1f), new Vector3(0.4f, 1.1f, 0.3f));
            AddPart(root, PrimitiveType.Cube, signal, new Vector3(0f, 2.6f, 0.2f), new Vector3(0.35f, 0.9f, 0.25f));
        });
        GameObject fireHydrant = CreatePropPrefab(prefabs, "FireHydrant", root =>
        {
            AddPart(root, PrimitiveType.Cylinder, hydrant, new Vector3(0f, 0.4f, 0f), new Vector3(0.28f, 0.4f, 0.28f));
            AddPart(root, PrimitiveType.Sphere, hydrant, new Vector3(0f, 0.82f, 0f), new Vector3(0.3f, 0.2f, 0.3f));
        });
        GameObject bench = CreatePropPrefab(prefabs, "Bench", root =>
        {
            AddPart(root, PrimitiveType.Cube, wood, new Vector3(0f, 0.45f, 0f), new Vector3(1.8f, 0.08f, 0.45f));
            AddPart(root, PrimitiveType.Cube, wood, new Vector3(0f, 0.75f, -0.22f), new Vector3(1.8f, 0.5f, 0.06f));
            AddPart(root, PrimitiveType.Cube, metal, new Vector3(-0.8f, 0.22f, 0f), new Vector3(0.06f, 0.45f, 0.4f));
            AddPart(root, PrimitiveType.Cube, metal, new Vector3(0.8f, 0.22f, 0f), new Vector3(0.06f, 0.45f, 0.4f));
        });
        GameObject trashBin = CreatePropPrefab(prefabs, "TrashBin", root =>
        {
            AddPart(root, PrimitiveType.Cylinder, bin, new Vector3(0f, 0.45f, 0f), new Vector3(0.55f, 0.45f, 0.55f));
        });

        string setPath = folder + "/StreetFurnitureSet_Example.asset";
        StreetFurnitureSet set = AssetDatabase.LoadAssetAtPath<StreetFurnitureSet>(setPath);
        if (set != null) return set;

        set = ScriptableObject.CreateInstance<StreetFurnitureSet>();
        set.seed = 1;
        set.junctions = JunctionControlTable.AmericanDefaults();
        set.rules.Add(new StreetFurnitureRule
        {
            name = "Semafori", prefabs = { trafficSignal }, placement = StreetFurniturePlacement.JunctionApproach,
            roadLevels = RoadLevelMask.LocalStreet | RoadLevelMask.MainRoad, minNodeDegree = 3, minSidewalkWidth = 1.5f,
            lateralOffset = 0.6f, alongOffset = 0.3f, facing = StreetFurnitureFacing.TowardIncomingTraffic, clearanceRadius = 0.7f,
            atJunctions = JunctionControlMask.Signal
        });
        CreateExampleJunctionSigns(out GameObject stopSign, out GameObject yieldSign);
        set.rules.Add(ExampleSignRule("Stop", stopSign, JunctionControlMask.Stop | JunctionControlMask.AllWayStop));
        set.rules.Add(ExampleSignRule("Precedenza", yieldSign, JunctionControlMask.Yield));
        set.rules.Add(new StreetFurnitureRule
        {
            name = "Idranti", prefabs = { fireHydrant }, placement = StreetFurniturePlacement.BlockCorner,
            roadLevels = RoadLevelMask.LocalStreet | RoadLevelMask.MainRoad, minNodeDegree = 3, probability = 0.5f,
            lateralOffset = 0.7f, facing = StreetFurnitureFacing.TowardRoad, clearanceRadius = 0.5f
        });
        set.rules.Add(new StreetFurnitureRule
        {
            name = "Lampioni", prefabs = { lamp }, placement = StreetFurniturePlacement.AlongSidewalk,
            roadLevels = RoadLevelMask.LocalStreet | RoadLevelMask.MainRoad, spacing = 30f, side = StreetFurnitureSide.Staggered,
            endClearance = 8f, lateralOffset = 0.5f, facing = StreetFurnitureFacing.TowardRoad, clearanceRadius = 1f
        });
        set.rules.Add(new StreetFurnitureRule
        {
            name = "Alberi", prefabs = { tree }, placement = StreetFurniturePlacement.AlongSidewalk,
            roadLevels = RoadLevelMask.LocalStreet | RoadLevelMask.MainRoad, minSidewalkWidth = 3.5f, spacing = 10f,
            spacingJitter = 0.1f, endClearance = 10f, lateralOffset = 1.3f, probability = 0.9f,
            facing = StreetFurnitureFacing.Random, randomYaw = 180f, scaleRange = new Vector2(0.85f, 1.15f), clearanceRadius = 2f
        });
        set.rules.Add(new StreetFurnitureRule
        {
            name = "Panchine", prefabs = { bench }, placement = StreetFurniturePlacement.AlongSidewalk,
            roadLevels = RoadLevelMask.LocalStreet | RoadLevelMask.MainRoad, minSidewalkWidth = 4f, spacing = 45f,
            endClearance = 12f, lateral = StreetFurnitureLateral.FromBuildingSide, lateralOffset = 1.2f, probability = 0.6f,
            facing = StreetFurnitureFacing.TowardRoad, clearanceRadius = 1.2f
        });
        set.rules.Add(new StreetFurnitureRule
        {
            name = "Cestini", prefabs = { trashBin }, placement = StreetFurniturePlacement.AlongSidewalk,
            roadLevels = RoadLevelMask.LocalStreet | RoadLevelMask.MainRoad, spacing = 60f, endClearance = 6f,
            lateralOffset = 0.6f, probability = 0.7f, clearanceRadius = 0.5f
        });
        AssetDatabase.CreateAsset(set, setPath);
        AssetDatabase.SaveAssets();
        return set;
    }

    /// <summary>Regola di un cartello sul ramo d'incrocio che si ferma (stop, precedenza).</summary>
    public static StreetFurnitureRule ExampleSignRule(string name, GameObject prefab, JunctionControlMask at)
    {
        return new StreetFurnitureRule
        {
            name = name, prefabs = { prefab }, placement = StreetFurniturePlacement.JunctionApproach,
            roadLevels = RoadLevelMask.Alley | RoadLevelMask.LocalStreet | RoadLevelMask.MainRoad, minNodeDegree = 3,
            minSidewalkWidth = 1f, lateralOffset = 0.5f, alongOffset = 0.5f,
            facing = StreetFurnitureFacing.TowardIncomingTraffic, clearanceRadius = 0.4f, atJunctions = at
        };
    }

    /// <summary>Crea (se mancano) i cartelli segnaposto di stop e di precedenza (pivot al suolo, faccia verso +Z).</summary>
    public static void CreateExampleJunctionSigns(out GameObject stop, out GameObject yield)
    {
        string folder = CityBuilderAssetPaths.DataFolder + "/StreetFurniture";
        string prefabs = folder + "/Prefabs";
        string materials = folder + "/Materials";
        CityBuilderAssetPaths.EnsureFolder(folder);
        CityBuilderAssetPaths.EnsureFolder(prefabs);
        CityBuilderAssetPaths.EnsureFolder(materials);
        Material metal = CreateOrLoadMaterial(materials, "Metal", new Color(0.18f, 0.2f, 0.22f));
        Material red = CreateOrLoadMaterial(materials, "SignRed", new Color(0.75f, 0.08f, 0.08f));
        Material white = CreateOrLoadMaterial(materials, "SignWhite", new Color(0.92f, 0.92f, 0.9f));
        AssetDatabase.SaveAssets();

        stop = CreatePropPrefab(prefabs, "StopSign", root =>
        {
            AddPart(root, PrimitiveType.Cylinder, metal, new Vector3(0f, 1.1f, 0f), new Vector3(0.07f, 1.1f, 0.07f));
            GameObject plate = AddRotatedPart(root, PrimitiveType.Cylinder, red, new Vector3(0f, 2.35f, 0.05f),
                new Vector3(0.75f, 0.02f, 0.75f), Quaternion.Euler(90f, 0f, 0f));
            plate.name = "Plate";
        });
        yield = CreatePropPrefab(prefabs, "YieldSign", root =>
        {
            AddPart(root, PrimitiveType.Cylinder, metal, new Vector3(0f, 1.1f, 0f), new Vector3(0.07f, 1.1f, 0.07f));
            AddRotatedPart(root, PrimitiveType.Cube, red, new Vector3(0f, 2.3f, 0.05f), new Vector3(0.6f, 0.6f, 0.03f), Quaternion.Euler(0f, 0f, 45f));
            AddRotatedPart(root, PrimitiveType.Cube, white, new Vector3(0f, 2.3f, 0.07f), new Vector3(0.45f, 0.45f, 0.03f), Quaternion.Euler(0f, 0f, 45f));
        });
    }

    private static GameObject AddRotatedPart(GameObject root, PrimitiveType type, Material material, Vector3 position, Vector3 scale, Quaternion rotation)
    {
        AddPart(root, type, material, position, scale);
        Transform part = root.transform.GetChild(root.transform.childCount - 1);
        part.localRotation = rotation;
        return part.gameObject;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // TRAFFICO DI ESEMPIO
    // ─────────────────────────────────────────────────────────────────────────

    public static void CreateExampleTrafficMenu()
    {
        TrafficSet set = CreateExampleTraffic();
        EditorUtility.FocusProjectWindow();
        Selection.activeObject = set;
        EditorUtility.DisplayDialog("Traffico",
            "Traffic Set di esempio pronto in " + AssetDatabase.GetAssetPath(set) +
            ".\nAssegnalo al CityManager nella sezione Strade (Traffico). Le auto in sosta richiedono " +
            "parkingLaneWidth > 0 nei RoadProfile.", "OK");
    }

    /// <summary>
    /// Crea (se mancano) veicoli segnaposto (berline di vari colori, SUV, taxi, furgone, autobus) e un
    /// Traffic Set con traffico in marcia, autobus sulle strade principali e auto in sosta.
    /// </summary>
    public static TrafficSet CreateExampleTraffic()
    {
        string folder = CityBuilderAssetPaths.DataFolder + "/Traffic";
        string prefabs = folder + "/Prefabs";
        string materials = folder + "/Materials";
        CityBuilderAssetPaths.EnsureFolder(folder);
        CityBuilderAssetPaths.EnsureFolder(prefabs);
        CityBuilderAssetPaths.EnsureFolder(materials);

        Material glass = CreateOrLoadMaterial(materials, "CarGlass", new Color(0.12f, 0.16f, 0.2f));
        Material tire = CreateOrLoadMaterial(materials, "Tire", new Color(0.06f, 0.06f, 0.06f));
        Material light = CreateOrLoadMaterial(materials, "CarLight", new Color(1f, 0.95f, 0.8f));
        var paints = new[]
        {
            ("Red", new Color(0.6f, 0.08f, 0.07f)), ("Blue", new Color(0.1f, 0.2f, 0.45f)),
            ("White", new Color(0.85f, 0.85f, 0.83f)), ("Black", new Color(0.07f, 0.07f, 0.08f)),
            ("Silver", new Color(0.55f, 0.57f, 0.6f))
        };
        Material taxiPaint = CreateOrLoadMaterial(materials, "Paint_Taxi", new Color(0.95f, 0.75f, 0.1f));
        Material busPaint = CreateOrLoadMaterial(materials, "Paint_Bus", new Color(0.15f, 0.35f, 0.6f));
        AssetDatabase.SaveAssets();

        // Convenzione: pivot al suolo al centro del veicolo, +Z verso il muso.
        System.Action<GameObject, float, float, float> wheels = (root, halfTrack, halfBase, radius) =>
        {
            foreach (float x in new[] { -halfTrack, halfTrack })
            foreach (float z in new[] { -halfBase, halfBase })
            {
                AddPart(root, PrimitiveType.Cylinder, tire, new Vector3(x, radius, z), new Vector3(radius * 2f, 0.12f, radius * 2f));
                root.transform.GetChild(root.transform.childCount - 1).localRotation = Quaternion.Euler(0f, 0f, 90f);
            }
        };
        System.Func<string, Material, GameObject> sedan = (prefabName, paint) => CreatePropPrefab(prefabs, prefabName, root =>
        {
            AddPart(root, PrimitiveType.Cube, paint, new Vector3(0f, 0.62f, 0f), new Vector3(1.8f, 0.6f, 4.5f));
            AddPart(root, PrimitiveType.Cube, glass, new Vector3(0f, 1.15f, -0.25f), new Vector3(1.6f, 0.5f, 2.3f));
            AddPart(root, PrimitiveType.Cube, paint, new Vector3(0f, 1.42f, -0.25f), new Vector3(1.55f, 0.05f, 2.1f));
            AddPart(root, PrimitiveType.Cube, light, new Vector3(0f, 0.7f, 2.26f), new Vector3(1.5f, 0.12f, 0.04f));
            wheels(root, 0.82f, 1.45f, 0.33f);
        });

        var cars = new List<GameObject>();
        foreach ((string colorName, Color color) in paints)
            cars.Add(sedan("Sedan_" + colorName, CreateOrLoadMaterial(materials, "Paint_" + colorName, color)));
        GameObject taxi = CreatePropPrefab(prefabs, "Taxi", root =>
        {
            AddPart(root, PrimitiveType.Cube, taxiPaint, new Vector3(0f, 0.62f, 0f), new Vector3(1.8f, 0.6f, 4.7f));
            AddPart(root, PrimitiveType.Cube, glass, new Vector3(0f, 1.15f, -0.2f), new Vector3(1.6f, 0.5f, 2.4f));
            AddPart(root, PrimitiveType.Cube, taxiPaint, new Vector3(0f, 1.42f, -0.2f), new Vector3(1.55f, 0.05f, 2.2f));
            AddPart(root, PrimitiveType.Cube, light, new Vector3(0f, 1.55f, -0.2f), new Vector3(0.8f, 0.22f, 0.3f));
            wheels(root, 0.82f, 1.5f, 0.33f);
        });
        GameObject suv = CreatePropPrefab(prefabs, "SUV", root =>
        {
            Material paint = CreateOrLoadMaterial(materials, "Paint_Black", paints[3].Item2);
            AddPart(root, PrimitiveType.Cube, paint, new Vector3(0f, 0.8f, 0f), new Vector3(1.95f, 0.8f, 4.8f));
            AddPart(root, PrimitiveType.Cube, glass, new Vector3(0f, 1.5f, -0.3f), new Vector3(1.8f, 0.6f, 3.2f));
            AddPart(root, PrimitiveType.Cube, paint, new Vector3(0f, 1.82f, -0.3f), new Vector3(1.8f, 0.06f, 3.2f));
            wheels(root, 0.9f, 1.55f, 0.4f);
        });
        GameObject van = CreatePropPrefab(prefabs, "Van", root =>
        {
            Material paint = CreateOrLoadMaterial(materials, "Paint_White", paints[2].Item2);
            AddPart(root, PrimitiveType.Cube, paint, new Vector3(0f, 1.25f, -0.3f), new Vector3(2f, 1.9f, 4.3f));
            AddPart(root, PrimitiveType.Cube, paint, new Vector3(0f, 0.85f, 2.2f), new Vector3(2f, 1.1f, 0.8f));
            AddPart(root, PrimitiveType.Cube, glass, new Vector3(0f, 1.7f, 1.85f), new Vector3(1.9f, 0.7f, 0.06f));
            wheels(root, 0.92f, 1.6f, 0.38f);
        });
        GameObject bus = CreatePropPrefab(prefabs, "Bus", root =>
        {
            AddPart(root, PrimitiveType.Cube, busPaint, new Vector3(0f, 1.65f, 0f), new Vector3(2.5f, 2.7f, 11.8f));
            AddPart(root, PrimitiveType.Cube, glass, new Vector3(0f, 2.1f, 0f), new Vector3(2.54f, 1f, 10.6f));
            AddPart(root, PrimitiveType.Cube, glass, new Vector3(0f, 1.9f, 5.92f), new Vector3(2.3f, 1.5f, 0.04f));
            wheels(root, 1.1f, 4f, 0.5f);
        });

        string setPath = folder + "/TrafficSet_Example.asset";
        TrafficSet set = AssetDatabase.LoadAssetAtPath<TrafficSet>(setPath);
        if (set != null) return set;

        set = ScriptableObject.CreateInstance<TrafficSet>();
        var moving = new TrafficRule
        {
            name = "Auto in marcia", placement = TrafficPlacement.DrivingLanes,
            roadLevels = RoadLevelMask.LocalStreet | RoadLevelMask.MainRoad | RoadLevelMask.Highway,
            vehicleLength = 4.9f, gap = 1.5f, density = 1.2f, movingGap = 10f, queueProbability = 0.5f, maxQueue = 4
        };
        moving.prefabs.AddRange(cars);
        moving.prefabs.Add(taxi);
        moving.prefabs.Add(taxi);
        moving.prefabs.Add(suv);
        moving.prefabs.Add(van);
        set.rules.Add(moving);
        set.rules.Add(new TrafficRule
        {
            name = "Autobus", prefabs = { bus }, placement = TrafficPlacement.DrivingLanes, roadLevels = RoadLevelMask.MainRoad,
            vehicleLength = 12f, gap = 2f, density = 0.12f, movingGap = 30f, queueProbability = 0f
        });
        var parked = new TrafficRule
        {
            name = "Auto in sosta", placement = TrafficPlacement.ParkingLanes,
            roadLevels = RoadLevelMask.LocalStreet | RoadLevelMask.MainRoad,
            vehicleLength = 4.9f, gap = 1.3f, occupancy = 0.65f, endClearance = 5f, lateralJitter = 0.1f, yawJitter = 1.5f
        };
        parked.prefabs.AddRange(cars);
        parked.prefabs.Add(suv);
        parked.prefabs.Add(van);
        set.rules.Add(parked);
        AssetDatabase.CreateAsset(set, setPath);
        AssetDatabase.SaveAssets();
        return set;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // SPAZI APERTI DI ESEMPIO
    // ─────────────────────────────────────────────────────────────────────────

    public static void CreateExampleOpenSpaceMenu()
    {
        OpenSpaceSet set = CreateExampleOpenSpace(out ZoneType parkZone);
        EditorUtility.FocusProjectWindow();
        Selection.activeObject = set;
        EditorUtility.DisplayDialog("Spazi aperti",
            "Open Space Set di esempio pronto in " + AssetDatabase.GetAssetPath(set) +
            ".\nAssegnalo al CityManager (sezione Edifici → Spazi aperti).\n\n" +
            "Creata anche la zona '" + parkZone.name + "' (Open Space Type Id = park): assegnala a mano a qualche " +
            "isolato o al campo 'Park Zone' dell'AmericanCityConfig, poi rigenera i lotti.", "OK");
    }

    /// <summary>
    /// Crea (se mancano) materiali e prefab segnaposto per parchi e cortili, una zona "Parco"
    /// (<c>openSpaceTypeId = park</c>) e un Open Space Set con stili per parco, cortile, lotto libero
    /// e suolo degli isolati. Riusa alberi, panchine, lampioni e cestini dell'arredo di esempio.
    /// </summary>
    public static OpenSpaceSet CreateExampleOpenSpace(out ZoneType parkZone)
    {
        CreateExampleStreetFurniture();
        string furniture = CityBuilderAssetPaths.DataFolder + "/StreetFurniture/Prefabs";
        GameObject tree = AssetDatabase.LoadAssetAtPath<GameObject>(furniture + "/StreetTree.prefab");
        GameObject bench = AssetDatabase.LoadAssetAtPath<GameObject>(furniture + "/Bench.prefab");
        GameObject lamp = AssetDatabase.LoadAssetAtPath<GameObject>(furniture + "/StreetLamp.prefab");
        GameObject trashBin = AssetDatabase.LoadAssetAtPath<GameObject>(furniture + "/TrashBin.prefab");

        string folder = CityBuilderAssetPaths.DataFolder + "/OpenSpace";
        string prefabs = folder + "/Prefabs";
        string materials = folder + "/Materials";
        CityBuilderAssetPaths.EnsureFolder(folder);
        CityBuilderAssetPaths.EnsureFolder(prefabs);
        CityBuilderAssetPaths.EnsureFolder(materials);

        Material grass = CreateOrLoadMaterial(materials, "Grass", new Color(0.3f, 0.52f, 0.22f));
        Material dryGrass = CreateOrLoadMaterial(materials, "DryGrass", new Color(0.52f, 0.5f, 0.3f));
        Material gravel = CreateOrLoadMaterial(materials, "Gravel", new Color(0.78f, 0.72f, 0.6f));
        Material paving = CreateOrLoadMaterial(materials, "Paving", new Color(0.62f, 0.6f, 0.57f));
        Material hedge = CreateOrLoadMaterial(materials, "Hedge", new Color(0.16f, 0.36f, 0.14f));
        Material stone = CreateOrLoadMaterial(materials, "FountainStone", new Color(0.8f, 0.78f, 0.72f));
        Material water = CreateOrLoadMaterial(materials, "FountainWater", new Color(0.25f, 0.45f, 0.65f));
        AssetDatabase.SaveAssets();

        GameObject bush = CreatePropPrefab(prefabs, "Bush", root =>
        {
            AddPart(root, PrimitiveType.Sphere, hedge, new Vector3(0f, 0.5f, 0f), new Vector3(1.6f, 1.1f, 1.6f));
        });
        // Siepe: larghezza lungo X pari al passo del bordo (2.4 m).
        GameObject hedgeSegment = CreatePropPrefab(prefabs, "Hedge", root =>
        {
            AddPart(root, PrimitiveType.Cube, hedge, new Vector3(0f, 0.5f, 0f), new Vector3(2.4f, 1f, 0.8f));
        });
        GameObject fountain = CreatePropPrefab(prefabs, "Fountain", root =>
        {
            AddPart(root, PrimitiveType.Cylinder, stone, new Vector3(0f, 0.3f, 0f), new Vector3(7f, 0.3f, 7f));
            AddPart(root, PrimitiveType.Cylinder, water, new Vector3(0f, 0.45f, 0f), new Vector3(6.4f, 0.2f, 6.4f));
            AddPart(root, PrimitiveType.Cylinder, stone, new Vector3(0f, 1.4f, 0f), new Vector3(0.8f, 1.2f, 0.8f));
            AddPart(root, PrimitiveType.Cylinder, stone, new Vector3(0f, 2.6f, 0f), new Vector3(2.2f, 0.12f, 2.2f));
        });

        parkZone = CreateOrLoadParkZone(folder);

        string setPath = folder + "/OpenSpaceSet_Example.asset";
        OpenSpaceSet set = AssetDatabase.LoadAssetAtPath<OpenSpaceSet>(setPath);
        if (set != null) return set;

        set = ScriptableObject.CreateInstance<OpenSpaceSet>();
        set.styles.Add(new OpenSpaceStyle
        {
            name = "Parco", typeIds = new List<string> { "park" }, groundMaterial = grass, groundHeight = 0.06f, uvScale = 6f,
            pathLayout = OpenSpacePathLayout.CrossAndDiagonal, pathMaterial = gravel, pathWidth = 3.5f, pathMinArea = 1500f,
            centerpieces = { fountain }, plazaRadius = 9f, centerpieceMinArea = 3500f,
            borderPrefabs = { hedgeSegment }, borderSpacing = 2.4f, borderInset = 0.8f, borderGateMargin = 1f,
            scatter =
            {
                new OpenSpaceScatter { name = "Panchine", prefabs = { bench }, placement = OpenSpaceScatterPlacement.AlongPaths,
                    spacing = 16f, pathOffset = 0.6f, probability = 0.8f, minSpacing = 2f, edgeClearance = 2f, randomYaw = 0f },
                new OpenSpaceScatter { name = "Lampioni", prefabs = { lamp }, placement = OpenSpaceScatterPlacement.AlongPaths,
                    spacing = 28f, pathOffset = 0.3f, minSpacing = 1.5f, edgeClearance = 2f, randomYaw = 0f },
                new OpenSpaceScatter { name = "Cestini", prefabs = { trashBin }, placement = OpenSpaceScatterPlacement.AlongPaths,
                    spacing = 40f, pathOffset = 0.5f, probability = 0.6f, minSpacing = 1.5f, edgeClearance = 2f, randomYaw = 0f },
                new OpenSpaceScatter { name = "Alberi", prefabs = { tree }, density = 7f, minSpacing = 7f, edgeClearance = 3f,
                    pathClearance = 2.5f, scaleRange = new Vector2(0.8f, 1.35f) },
                new OpenSpaceScatter { name = "Cespugli", prefabs = { bush }, density = 8f, minSpacing = 2.5f, edgeClearance = 1.8f,
                    pathClearance = 1f, scaleRange = new Vector2(0.7f, 1.3f) }
            }
        });
        set.styles.Add(new OpenSpaceStyle
        {
            name = "Cortile", typeIds = new List<string> { "courtyard" }, groundMaterial = grass, groundHeight = 0.06f, uvScale = 6f,
            pathLayout = OpenSpacePathLayout.Cross, pathMaterial = paving, pathWidth = 2f, pathMinArea = 600f,
            scatter =
            {
                new OpenSpaceScatter { name = "Panchine", prefabs = { bench }, placement = OpenSpaceScatterPlacement.AlongPaths,
                    spacing = 12f, pathOffset = 0.5f, probability = 0.7f, minSpacing = 2f, edgeClearance = 2f, randomYaw = 0f },
                new OpenSpaceScatter { name = "Alberi", prefabs = { tree }, density = 4f, minSpacing = 7f, edgeClearance = 3.5f,
                    pathClearance = 2f, scaleRange = new Vector2(0.7f, 1.1f) },
                new OpenSpaceScatter { name = "Cespugli", prefabs = { bush }, density = 5f, minSpacing = 2.5f, edgeClearance = 1.5f }
            }
        });
        set.styles.Add(new OpenSpaceStyle
        {
            name = "Lotto libero", typeIds = new List<string> { "vacant" }, groundMaterial = dryGrass, groundHeight = 0.05f, uvScale = 6f,
            scatter =
            {
                new OpenSpaceScatter { name = "Cespugli", prefabs = { bush }, density = 3f, minSpacing = 3f, edgeClearance = 1f,
                    scaleRange = new Vector2(0.6f, 1.2f) },
                new OpenSpaceScatter { name = "Alberi", prefabs = { tree }, density = 1f, minSpacing = 8f, edgeClearance = 2.5f,
                    probability = 0.7f, scaleRange = new Vector2(0.7f, 1.2f) }
            }
        });
        set.styles.Add(new OpenSpaceStyle
        {
            name = "Suolo isolato", typeIds = new List<string> { OpenSpaceStyle.BlockTypeId }, groundMaterial = paving, groundHeight = 0.03f,
            uvScale = 4f
        });
        // Parchi vari fin da subito: classico, prato libero, anello, viale.
        BSCCityBuilder.Editor.Windows.CityStylePaletteWindow.AddStarterLayouts(set.styles[0]);
        AssetDatabase.CreateAsset(set, setPath);
        AssetDatabase.SaveAssets();
        return set;
    }

    private static ZoneType CreateOrLoadParkZone(string folder)
    {
        string path = folder + "/Parco.asset";
        ZoneType zone = AssetDatabase.LoadAssetAtPath<ZoneType>(path);
        if (zone != null) return zone;
        zone = ScriptableObject.CreateInstance<ZoneType>();
        zone.displayName = "Parco";
        zone.zoneColor = new Color(0.25f, 0.7f, 0.25f);
        zone.buildingHeight = 0f;
        zone.description = "Isolati senza edifici: l'area diventa un parco.";
        zone.openSpaceTypeId = "park";
        AssetDatabase.CreateAsset(zone, path);
        AssetDatabase.SaveAssets();
        return zone;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // KIT DI EDIFICI MODULARI DI ESEMPIO
    // ─────────────────────────────────────────────────────────────────────────

    public static void CreateExampleModularKitMenu()
    {
        ModularBuildingKit kit = CreateExampleModularKit();
        EditorUtility.FocusProjectWindow();
        Selection.activeObject = kit;
        EditorUtility.DisplayDialog("Edifici modulari",
            "Kit di esempio pronto in " + AssetDatabase.GetAssetPath(kit) +
            ".\nTrascinalo tra gli edifici di una zona nella tavolozza dello stile, poi ricostruisci la città.", "OK");
    }

    /// <summary>
    /// Crea (se mancano) moduli segnaposto da 4 m (facciate, vetrine, ingresso, parapetto,
    /// copertura, impianti sul tetto) e un kit con due stili: palazzine in mattoni e torri per uffici.
    /// </summary>
    public static ModularBuildingKit CreateExampleModularKit()
    {
        string folder = CityBuilderAssetPaths.DataFolder + "/ModularKit";
        string prefabs = folder + "/Prefabs";
        string materials = folder + "/Materials";
        CityBuilderAssetPaths.EnsureFolder(folder);
        CityBuilderAssetPaths.EnsureFolder(prefabs);
        CityBuilderAssetPaths.EnsureFolder(materials);

        Material brick = CreateOrLoadMaterial(materials, "Brick", new Color(0.55f, 0.3f, 0.22f));
        Material brickDark = CreateOrLoadMaterial(materials, "BrickDark", new Color(0.38f, 0.22f, 0.18f));
        Material concrete = CreateOrLoadMaterial(materials, "Concrete", new Color(0.72f, 0.7f, 0.66f));
        Material stone = CreateOrLoadMaterial(materials, "Stone", new Color(0.82f, 0.78f, 0.7f));
        Material glass = CreateOrLoadMaterial(materials, "Glass", new Color(0.25f, 0.35f, 0.45f));
        Material frame = CreateOrLoadMaterial(materials, "Frame", new Color(0.15f, 0.16f, 0.17f));
        Material awning = CreateOrLoadMaterial(materials, "Awning", new Color(0.15f, 0.35f, 0.25f));
        Material roof = CreateOrLoadMaterial(materials, "Roof", new Color(0.3f, 0.3f, 0.32f));
        Material machine = CreateOrLoadMaterial(materials, "RoofMachine", new Color(0.6f, 0.62f, 0.64f));
        Material tank = CreateOrLoadMaterial(materials, "WaterTank", new Color(0.45f, 0.32f, 0.2f));
        AssetDatabase.SaveAssets();

        const float m = 4f, g = 4.5f, f = 3.5f, t = 0.3f;
        // Convenzione: pivot in basso al centro della faccia esterna, +Z verso l'esterno, larghezza lungo X.
        System.Action<GameObject, Material, float> wall = (root, material, height) =>
            AddPart(root, PrimitiveType.Cube, material, new Vector3(0f, height * 0.5f, -t * 0.5f), new Vector3(m, height, t));
        System.Action<GameObject, float, float, float> window = (root, width, height, bottom) =>
        {
            AddPart(root, PrimitiveType.Cube, frame, new Vector3(0f, bottom + height * 0.5f, 0.01f), new Vector3(width + 0.2f, height + 0.2f, 0.06f));
            AddPart(root, PrimitiveType.Cube, glass, new Vector3(0f, bottom + height * 0.5f, 0.03f), new Vector3(width, height, 0.06f));
        };

        GameObject brickWindow = CreatePropPrefab(prefabs, "Facade_BrickWindow", root =>
        {
            wall(root, brick, f);
            window(root, 1.6f, 1.9f, 0.9f);
            AddPart(root, PrimitiveType.Cube, stone, new Vector3(0f, 0.85f, 0.08f), new Vector3(1.9f, 0.1f, 0.16f));
        });
        GameObject brickTwin = CreatePropPrefab(prefabs, "Facade_BrickTwin", root =>
        {
            wall(root, brickDark, f);
            AddPart(root, PrimitiveType.Cube, frame, new Vector3(-0.95f, 1.9f, 0.01f), new Vector3(1.1f, 2.1f, 0.06f));
            AddPart(root, PrimitiveType.Cube, glass, new Vector3(-0.95f, 1.9f, 0.03f), new Vector3(0.9f, 1.9f, 0.06f));
            AddPart(root, PrimitiveType.Cube, frame, new Vector3(0.95f, 1.9f, 0.01f), new Vector3(1.1f, 2.1f, 0.06f));
            AddPart(root, PrimitiveType.Cube, glass, new Vector3(0.95f, 1.9f, 0.03f), new Vector3(0.9f, 1.9f, 0.06f));
        });
        GameObject officeBand = CreatePropPrefab(prefabs, "Facade_OfficeBand", root =>
        {
            AddPart(root, PrimitiveType.Cube, concrete, new Vector3(0f, 0.45f, -t * 0.5f), new Vector3(m, 0.9f, t));
            AddPart(root, PrimitiveType.Cube, glass, new Vector3(0f, 2.2f, -0.1f), new Vector3(m, 2.6f, 0.08f));
            AddPart(root, PrimitiveType.Cube, frame, new Vector3(-m * 0.5f + 0.06f, 2.2f, 0f), new Vector3(0.12f, 2.6f, 0.12f));
        });
        GameObject officeGrid = CreatePropPrefab(prefabs, "Facade_OfficeGrid", root =>
        {
            wall(root, stone, f);
            window(root, 1.2f, 2.2f, 0.8f);
            AddPart(root, PrimitiveType.Cube, stone, new Vector3(-m * 0.5f + 0.2f, f * 0.5f, 0.1f), new Vector3(0.4f, f, 0.2f));
        });
        GameObject shop = CreatePropPrefab(prefabs, "Ground_Shop", root =>
        {
            AddPart(root, PrimitiveType.Cube, stone, new Vector3(0f, g - 0.4f, -t * 0.5f), new Vector3(m, 0.8f, t));
            AddPart(root, PrimitiveType.Cube, stone, new Vector3(-m * 0.5f + 0.2f, (g - 0.8f) * 0.5f, -t * 0.5f), new Vector3(0.4f, g - 0.8f, t));
            AddPart(root, PrimitiveType.Cube, glass, new Vector3(0.2f, (g - 0.8f) * 0.5f, -0.2f), new Vector3(m - 0.4f, g - 0.8f, 0.08f));
            AddPart(root, PrimitiveType.Cube, awning, new Vector3(0f, g - 1.0f, 0.6f), new Vector3(m - 0.3f, 0.1f, 1.2f));
        });
        GameObject lobby = CreatePropPrefab(prefabs, "Ground_Lobby", root =>
        {
            AddPart(root, PrimitiveType.Cube, concrete, new Vector3(0f, g - 0.5f, -t * 0.5f), new Vector3(m, 1f, t));
            AddPart(root, PrimitiveType.Cube, glass, new Vector3(0f, (g - 1f) * 0.5f, -0.6f), new Vector3(m, g - 1f, 0.08f));
            AddPart(root, PrimitiveType.Cube, concrete, new Vector3(-m * 0.5f + 0.25f, (g - 1f) * 0.5f, -0.25f), new Vector3(0.5f, g - 1f, 0.5f));
        });
        GameObject entrance = CreatePropPrefab(prefabs, "Entrance_Door", root =>
        {
            AddPart(root, PrimitiveType.Cube, stone, new Vector3(0f, g - 0.75f, -t * 0.5f), new Vector3(m, 1.5f, t));
            AddPart(root, PrimitiveType.Cube, stone, new Vector3(-1.5f, (g - 1.5f) * 0.5f, -t * 0.5f), new Vector3(1f, g - 1.5f, t));
            AddPart(root, PrimitiveType.Cube, stone, new Vector3(1.5f, (g - 1.5f) * 0.5f, -t * 0.5f), new Vector3(1f, g - 1.5f, t));
            AddPart(root, PrimitiveType.Cube, frame, new Vector3(0f, (g - 1.5f) * 0.5f, -0.4f), new Vector3(2f, g - 1.5f, 0.1f));
            AddPart(root, PrimitiveType.Cube, frame, new Vector3(0f, g - 1.4f, 0.5f), new Vector3(2.6f, 0.15f, 1f));
        });
        GameObject parapet = CreatePropPrefab(prefabs, "Parapet", root =>
        {
            AddPart(root, PrimitiveType.Cube, stone, new Vector3(0f, 0.5f, -t * 0.5f), new Vector3(m, 1f, t));
            AddPart(root, PrimitiveType.Cube, stone, new Vector3(0f, 1.05f, -t * 0.5f + 0.05f), new Vector3(m, 0.1f, t + 0.1f));
        });
        GameObject roofTile = CreatePropPrefab(prefabs, "Roof_Tile", root =>
        {
            AddPart(root, PrimitiveType.Cube, roof, new Vector3(0f, -0.15f, 0f), new Vector3(m, 0.3f, m));
        });
        GameObject acUnit = CreatePropPrefab(prefabs, "Roof_ACUnit", root =>
        {
            AddPart(root, PrimitiveType.Cube, machine, new Vector3(0f, 0.6f, 0f), new Vector3(1.8f, 1.2f, 1.2f));
            AddPart(root, PrimitiveType.Cylinder, frame, new Vector3(0.4f, 1.25f, 0f), new Vector3(0.7f, 0.05f, 0.7f));
        });
        GameObject waterTank = CreatePropPrefab(prefabs, "Roof_WaterTank", root =>
        {
            for (int i = 0; i < 4; i++)
            {
                float x = (i % 2 == 0 ? -1f : 1f) * 0.8f, z = (i < 2 ? -1f : 1f) * 0.8f;
                AddPart(root, PrimitiveType.Cylinder, frame, new Vector3(x, 1f, z), new Vector3(0.12f, 1f, 0.12f));
            }
            AddPart(root, PrimitiveType.Cylinder, tank, new Vector3(0f, 3.2f, 0f), new Vector3(2.4f, 1.2f, 2.4f));
            AddPart(root, PrimitiveType.Sphere, tank, new Vector3(0f, 4.5f, 0f), new Vector3(2.4f, 0.7f, 2.4f));
        });

        string kitPath = folder + "/ModularBuildingKit_Example.asset";
        ModularBuildingKit kit = AssetDatabase.LoadAssetAtPath<ModularBuildingKit>(kitPath);
        if (kit != null) return kit;

        kit = ScriptableObject.CreateInstance<ModularBuildingKit>();
        kit.moduleWidth = m;
        kit.groundFloorHeight = g;
        kit.floorHeight = f;
        kit.minFrontModules = 2;
        kit.maxFrontModules = 8;
        kit.minDepthModules = 3;
        kit.maxDepthModules = 6;
        kit.styles.Add(new ModularBuildingStyle
        {
            name = "Palazzina in mattoni", heightRange = new Vector2(0f, 30f), minFloors = 3, maxFloors = 8,
            groundFloor = { Piece(shop) }, entrances = { Piece(entrance) },
            facade = { Piece(brickWindow), Piece(brickTwin) }, facadeVariation = 0.1f,
            parapets = { Piece(parapet) }, roofTiles = { Piece(roofTile) },
            roofProps = { Piece(waterTank, 0.5f), Piece(acUnit) }, roofPropDensity = 0.12f
        });
        kit.styles.Add(new ModularBuildingStyle
        {
            name = "Torre per uffici", heightRange = new Vector2(25f, 1000f), minFloors = 6, maxFloors = 80,
            groundFloor = { Piece(lobby), Piece(shop, 0.4f) }, entrances = { Piece(entrance) },
            facade = { Piece(officeBand), Piece(officeGrid) }, facadeVariation = 0.05f,
            parapets = { Piece(parapet) }, roofTiles = { Piece(roofTile) },
            roofProps = { Piece(acUnit) }, roofPropDensity = 0.2f,
            setbacks = { new ModularSetback { aboveHeight = 60f, insetModules = 1 }, new ModularSetback { aboveHeight = 120f, insetModules = 2 } }
        });
        AssetDatabase.CreateAsset(kit, kitPath);
        AssetDatabase.SaveAssets();
        return kit;
    }

    private static ModularPiece Piece(GameObject prefab, float weight = 1f)
    {
        return new ModularPiece { prefab = prefab, weight = weight };
    }

    private static GameObject CreatePropPrefab(string folder, string prefabName, System.Action<GameObject> build)
    {
        string prefabPath = $"{folder}/{prefabName}.prefab";
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (existing != null) return existing;

        var root = new GameObject(prefabName);
        build(root);
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    private static void AddPart(GameObject root, PrimitiveType type, Material material, Vector3 position, Vector3 scale)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        part.name = type.ToString();
        part.transform.SetParent(root.transform, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        part.GetComponent<MeshRenderer>().sharedMaterial = material;
        Collider collider = part.GetComponent<Collider>();
        if (collider != null) Object.DestroyImmediate(collider);
    }

    /// <summary>Prefab con un singolo cubo (pivot al suolo).</summary>
    private static GameObject CreateBuildingPrefab(string folder, string prefabName, Vector3 size, Material material)
    {
        string prefabPath = $"{folder}/{prefabName}.prefab";
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (existing != null) return existing;

        GameObject root = new GameObject(prefabName);

        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.name = "Body";
        body.transform.SetParent(root.transform);
        body.transform.localPosition = new Vector3(0f, size.y * 0.5f, 0f);
        body.transform.localScale    = size;
        body.GetComponent<MeshRenderer>().sharedMaterial = material;
        Object.DestroyImmediate(body.GetComponent<BoxCollider>());

        CityBuilderPrefab cbp       = root.AddComponent<CityBuilderPrefab>();
        cbp.footprintSize           = new Vector2(size.x, size.z);
        cbp.autoComputeFromRenderers = false;
        cbp.frontageOffset          = new Vector3(0f, 0f, -size.z * 0.5f);
        cbp.frontageDirection       = Vector3.back;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    /// <summary>Prefab casa con corpo + tetto a padiglione (due cubi).</summary>
    private static GameObject CreateHousePrefab(string folder, string prefabName,
        float width, float height, float depth, float roofHeight,
        Material wallMat, Material roofMat)
    {
        string prefabPath = $"{folder}/{prefabName}.prefab";
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (existing != null) return existing;

        GameObject root = new GameObject(prefabName);

        // Corpo
        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.name = "Body";
        body.transform.SetParent(root.transform);
        body.transform.localPosition = new Vector3(0f, height * 0.5f, 0f);
        body.transform.localScale    = new Vector3(width, height, depth);
        body.GetComponent<MeshRenderer>().sharedMaterial = wallMat;
        Object.DestroyImmediate(body.GetComponent<BoxCollider>());

        // Tetto (cubo schiacciato/allargato sopra il corpo)
        GameObject roof = GameObject.CreatePrimitive(PrimitiveType.Cube);
        roof.name = "Roof";
        roof.transform.SetParent(root.transform);
        roof.transform.localPosition = new Vector3(0f, height + roofHeight * 0.5f, 0f);
        roof.transform.localScale    = new Vector3(width + 0.4f, roofHeight, depth + 0.4f);
        roof.GetComponent<MeshRenderer>().sharedMaterial = roofMat;
        Object.DestroyImmediate(roof.GetComponent<BoxCollider>());

        CityBuilderPrefab cbp       = root.AddComponent<CityBuilderPrefab>();
        cbp.footprintSize           = new Vector2(width, depth);
        cbp.autoComputeFromRenderers = false;
        cbp.frontageOffset          = new Vector3(0f, 0f, -depth * 0.5f);
        cbp.frontageDirection       = Vector3.back;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    /// <summary>Prefab piano (parco / piazza): cubo basso con pivot al suolo.</summary>
    private static GameObject CreateGroundPrefab(string folder, string prefabName, Vector3 size, Material material)
    {
        string prefabPath = $"{folder}/{prefabName}.prefab";
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (existing != null) return existing;

        GameObject root = new GameObject(prefabName);

        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.name = "Ground";
        body.transform.SetParent(root.transform);
        body.transform.localPosition = new Vector3(0f, size.y * 0.5f, 0f);
        body.transform.localScale    = size;
        body.GetComponent<MeshRenderer>().sharedMaterial = material;
        Object.DestroyImmediate(body.GetComponent<BoxCollider>());

        CityBuilderPrefab cbp       = root.AddComponent<CityBuilderPrefab>();
        cbp.footprintSize           = new Vector2(size.x, size.z);
        cbp.autoComputeFromRenderers = false;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    private static void AssignPrefabsToZoneType(string zoneName, GameObject[] prefabs)
    {
        string[] guids = AssetDatabase.FindAssets($"t:ZoneType {zoneName}");
        foreach (string guid in guids)
        {
            ZoneType zt = AssetDatabase.LoadAssetAtPath<ZoneType>(AssetDatabase.GUIDToAssetPath(guid));
            if (zt != null && zt.GetDisplayName() == zoneName)
            {
                zt.SetPrefabs(prefabs);
                EditorUtility.SetDirty(zt);
                break;
            }
        }
    }

    // ─────────────────────────────────────────────────────────────────────────

    [MenuItem("Tools/City Builder/Avanzate/Planarizza rete stradale", false, 302)]
    public static void PlanarizeExistingNetworkMenu()
    {
        CityManager manager = Object.FindAnyObjectByType<CityManager>();
        if (manager == null)
        {
            EditorUtility.DisplayDialog("Planarizza Rete", "Nessun CityManager trovato nella scena.", "OK");
            return;
        }
        string result = PlanarizeExistingNetwork(manager, 2f);
        UnityEditor.EditorUtility.SetDirty(manager.GetCityData());
        SceneView.RepaintAll();
        EditorUtility.DisplayDialog("Planarizza Rete", result, "OK");
    }

    /// <summary>
    /// Planarizza la rete stradale esistente risolvendo gli incroci geometrici.
    /// Ritorna una stringa di report.
    /// </summary>
    public static string PlanarizeExistingNetwork(CityManager manager, float mergeTol = 2f)
    {
        if (manager == null) return "CityManager non valido.";
        CityData cityData = manager.GetCityData();
        if (cityData == null) return "CityData non assegnato.";

        Undo.RecordObject(cityData, "Planarizza Rete Stradale");

        int nodesBefore = cityData.nodes.Count;
        int segsBefore  = cityData.segments.Count;

        int splitsDone = CityRoadPlanarizer.Planarize(manager, mergeTol);

        int nodesAdded = cityData.nodes.Count    - nodesBefore;
        int segsAdded  = cityData.segments.Count - segsBefore;

        string msg = $"Segmenti planarizzati: {splitsDone}\nNodi aggiunti: {nodesAdded}\nSegmenti delta: {segsAdded}";
        Debug.Log($"[CityBuilder] Planarizzazione: {msg}");
        return msg;
    }
}

}
