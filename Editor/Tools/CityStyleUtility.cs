using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Editor.Plugins;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Tools
{
/// <summary>
/// Creazione, duplicazione e assegnazione degli stili città.
/// Ogni stile vive in <c>Assets/CityStyles/&lt;Nome&gt;/</c> con le sue copie di tipi di strada, zone
/// e set di dettaglio: modificarlo non tocca gli altri stili. Prefab, materiali e mesh restano condivisi.
/// </summary>
public static class CityStyleUtility
{
    /// <summary>Cartella comune: i dati delle città in Data/, gli stili in Styles/.</summary>
    public const string Root = "Assets/Cities";
    public const string StylesRoot = Root + "/Styles";
    public const string DataRoot = Root + "/Data";
    private const string LegacyStylesRoot = "Assets/CityStyles";

    /// <summary>
    /// Sposta nella cartella comune stili e città creati con la vecchia struttura
    /// (Assets/CityStyles/X → Assets/Cities/Styles/X, Assets/Cities/X → Assets/Cities/Data/X).
    /// Lo spostamento conserva i GUID, quindi tutti i riferimenti restano validi.
    /// </summary>
    public static int MigrateLegacyFolders()
    {
        int moved = 0;
        if (AssetDatabase.IsValidFolder(LegacyStylesRoot))
        {
            foreach (string folder in AssetDatabase.GetSubFolders(LegacyStylesRoot))
                if (MoveFolder(folder, StylesRoot)) moved++;
            if (AssetDatabase.GetSubFolders(LegacyStylesRoot).Length == 0 &&
                AssetDatabase.FindAssets(string.Empty, new[] { LegacyStylesRoot }).Length == 0)
                AssetDatabase.DeleteAsset(LegacyStylesRoot);
        }
        if (AssetDatabase.IsValidFolder(Root))
        {
            foreach (string folder in AssetDatabase.GetSubFolders(Root))
            {
                if (folder == StylesRoot || folder == DataRoot) continue;
                if (MoveFolder(folder, DataRoot)) moved++;
            }
        }
        if (moved > 0)
        {
            AssetDatabase.SaveAssets();
            Debug.Log($"[CityBuilder] {moved} cartelle spostate nella struttura {Root}/Data e {Root}/Styles.");
        }
        return moved;
    }

    private static bool MoveFolder(string folder, string targetRoot)
    {
        CityBuilderAssetPaths.EnsureFolder(targetRoot);
        string target = targetRoot + "/" + Path.GetFileName(folder);
        for (int i = 1; AssetDatabase.IsValidFolder(target); i++) target = targetRoot + "/" + Path.GetFileName(folder) + " " + i;
        string error = AssetDatabase.MoveAsset(folder, target);
        if (string.IsNullOrEmpty(error)) return true;
        Debug.LogWarning("[CityBuilder] Impossibile spostare " + folder + ": " + error);
        return false;
    }

    public const string TemplateEmpty = "Vuoto";
    public const string TemplateAmerican = "Americana (esempio)";
    public static readonly string[] Templates = { TemplateAmerican, TemplateEmpty };

    private const string RoadsFolder = "Strade";
    private const string ZonesFolder = "Zone";
    private const string DetailsFolder = "Dettagli";

    // ── Elenco ───────────────────────────────────────────────────────────────

    public static List<CityStyle> FindAll()
    {
        var styles = new List<CityStyle>();
        foreach (string guid in AssetDatabase.FindAssets("t:CityStyle"))
        {
            CityStyle style = AssetDatabase.LoadAssetAtPath<CityStyle>(AssetDatabase.GUIDToAssetPath(guid));
            if (style != null) styles.Add(style);
        }
        styles.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
        return styles;
    }

    public static string FolderOf(Object asset)
    {
        string path = AssetDatabase.GetAssetPath(asset);
        return string.IsNullOrEmpty(path) ? null : Path.GetDirectoryName(path)?.Replace('\\', '/');
    }

    public static string SafeName(string name)
    {
        name = string.IsNullOrWhiteSpace(name) ? "Nuovo stile" : name.Trim();
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }

    /// <summary>Cartella libera per un nuovo stile o città (aggiunge " 1", " 2"… se esiste già).</summary>
    public static string UniqueFolder(string root, string name)
    {
        CityBuilderAssetPaths.EnsureFolder(root);
        string safe = SafeName(name);
        string folder = root + "/" + safe;
        for (int i = 1; AssetDatabase.IsValidFolder(folder); i++) folder = root + "/" + safe + " " + i;
        CityBuilderAssetPaths.EnsureFolder(folder);
        return folder;
    }

    // ── Creazione da modello ─────────────────────────────────────────────────

    public static CityStyle CreateFromTemplate(string template, string name)
    {
        try
        {
            EditorUtility.DisplayProgressBar("Nuovo stile", "Preparo lo stile '" + name + "'…", 0.1f);
            return template == TemplateEmpty ? CreateEmpty(name) : CreateAmerican(name);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    /// <summary>Stile minimo: una strada e una zona, pronto da riempire.</summary>
    public static CityStyle CreateEmpty(string name)
    {
        string folder = UniqueFolder(StylesRoot, name);
        string styleName = Path.GetFileName(folder);
        CityBuilderAssetPaths.EnsureFolder(folder + "/" + RoadsFolder);
        CityBuilderAssetPaths.EnsureFolder(folder + "/" + ZonesFolder);

        RoadProfile road = ScriptableObject.CreateInstance<RoadProfile>();
        road.displayName = "Strada";
        road.hierarchyLevel = RoadHierarchyLevel.LocalStreet;
        road.useCrossSection = true;
        road.lanesPerDirection = 1;
        road.sidewalkWidth = 3f;
        road.intersectionClearanceRadius = 6f;
        road.debugColor = new Color(0.45f, 0.65f, 0.95f);
        // CreateInstance non chiama OnValidate: senza questo la carreggiata resta ai 3 m di default.
        road.ApplyCrossSection();
        AssetDatabase.CreateAsset(road, folder + "/" + RoadsFolder + "/Strada.asset");

        ZoneType zone = ScriptableObject.CreateInstance<ZoneType>();
        zone.displayName = "Zona";
        zone.zoneColor = new Color(0.3f, 0.68f, 0.31f);
        zone.buildingHeight = 8f;
        AssetDatabase.CreateAsset(zone, folder + "/" + ZonesFolder + "/Zona.asset");

        CityStyle style = ScriptableObject.CreateInstance<CityStyle>();
        style.description = "Stile vuoto: aggiungi tipi di strada e zone nella tavolozza.";
        style.AddRoadProfile(road);
        style.SetDefaultRoadProfile(road);
        style.AddZoneType(zone);
        style.roadRoles.localStreet = road;
        style.roadMeshes.defined = true;
        style.zoning.bands.Add(new CityZoneBand { label = "Tutta la città", maxRadiusPercent = 100f, zone = zone });
        AssetDatabase.CreateAsset(style, folder + "/" + styleName + ".asset");
        AssetDatabase.SaveAssets();
        return style;
    }

    /// <summary>
    /// Stile completo costruito dagli esempi della libreria (zone con prefab, strade con sezione, kit
    /// modulare, parchi, arredo e traffico) e poi copiato nella cartella dello stile.
    /// </summary>
    public static CityStyle CreateAmerican(string name)
    {
        CityBuilderMenu.EnsureDefaultZoneTypes();
        CityBuilderMenu.EnsureExamplePrefabsAndZoneData();
        EditorUtility.DisplayProgressBar("Nuovo stile", "Tipi di strada…", 0.3f);
        CityBuilderMenu.CrossSectionProfiles roads = CityBuilderMenu.SetupCrossSectionRoadProfiles();
        EditorUtility.DisplayProgressBar("Nuovo stile", "Arredo, parchi e traffico…", 0.5f);
        StreetFurnitureSet furniture = CityBuilderMenu.CreateExampleStreetFurniture();
        OpenSpaceSet openSpace = CityBuilderMenu.CreateExampleOpenSpace(out ZoneType park);
        TrafficSet traffic = CityBuilderMenu.CreateExampleTraffic();
        EditorUtility.DisplayProgressBar("Nuovo stile", "Edifici modulari…", 0.7f);
        ModularBuildingKit kit = CityBuilderMenu.CreateExampleModularKit();

        ZoneType center = FindZone("Center"), commercial = FindZone("Commercial"), residential = FindZone("Residential"),
                 suburban = FindZone("Suburban"), rural = FindZone("Rural");

        string folder = UniqueFolder(StylesRoot, name);
        string styleName = Path.GetFileName(folder);
        CityStyle style = ScriptableObject.CreateInstance<CityStyle>();
        style.description = "Città americana: griglia di avenue e strade, downtown alto al centro, periferia di villette, " +
                            "parchi, arredo urbano e traffico. Prefab segnaposto: sostituiscili con quelli del tuo kit.";

        foreach (RoadProfile road in new[] { roads.avenue, roads.street, roads.bikeStreet, roads.highway, roads.alley })
            style.AddRoadProfile(road);
        style.SetDefaultRoadProfile(roads.street);
        style.roadRoles.highway = roads.highway;
        style.roadRoles.mainRoad = roads.avenue;
        style.roadRoles.localStreet = roads.street;
        style.roadRoles.alley = roads.alley;

        foreach (ZoneType zone in new[] { center, commercial, residential, suburban, rural, park }) style.AddZoneType(zone);
        CityZoningRules zoning = style.zoning;
        zoning.bands.Add(new CityZoneBand { label = "Downtown", maxRadiusPercent = 15f, zone = center });
        zoning.bands.Add(new CityZoneBand { label = "Centro", maxRadiusPercent = 35f, zone = commercial });
        zoning.bands.Add(new CityZoneBand { label = "Residenziale", maxRadiusPercent = 60f, zone = residential });
        zoning.bands.Add(new CityZoneBand { label = "Periferia", maxRadiusPercent = 82f, zone = suburban });
        zoning.bands.Add(new CityZoneBand { label = "Campagna", maxRadiusPercent = 100f, zone = rural });
        zoning.arterialZone = commercial;
        zoning.parkZone = park;

        style.streetFurniture = furniture;
        style.openSpace = openSpace;
        style.traffic = traffic;
        style.roadMeshes.defined = true;
        // Suolo sotto lotti ed edifici, fino ai marciapiedi.
        style.blockGround.enabled = true;
        style.blockGround.material = CityBuilderMenu.CreateExampleBlockGroundMaterial();

        AssetDatabase.CreateAsset(style, folder + "/" + styleName + ".asset");
        AssetDatabase.SaveAssets();

        EditorUtility.DisplayProgressBar("Nuovo stile", "Copio gli asset nella cartella dello stile…", 0.85f);
        Localize(style, folder);

        // Il kit modulare (ora copiato) dà gli edifici al centro: torri e palazzine al posto dei cubi.
        ModularBuildingKit localKit = null;
        foreach (ZoneType zone in style.ZoneTypes)
            if (zone != null && zone.HasModularKits) localKit = zone.GetPrimaryModularKit();
        if (localKit == null) localKit = CopyInto(kit, folder + "/" + DetailsFolder);
        foreach (ZoneType zone in style.ZoneTypes)
        {
            if (zone == null || zone.IsOpenSpace) continue;
            if (zone.GetDisplayName() != "Center" && zone.GetDisplayName() != "Commercial") continue;
            zone.TryAddModularKit(localKit);
            zone.SetModularShare(zone.GetDisplayName() == "Center" ? 0.9f : 0.6f);
            EditorUtility.SetDirty(zone);
        }
        AssetDatabase.SaveAssets();
        return style;
    }

    // ── Duplicazione ─────────────────────────────────────────────────────────

    /// <summary>Copia lo stile e tutti i suoi asset (strade, zone, set) in una nuova cartella.</summary>
    public static CityStyle Duplicate(CityStyle source, string name)
    {
        if (source == null) return null;
        AssetDatabase.SaveAssets();
        string folder = UniqueFolder(StylesRoot, name);
        string styleName = Path.GetFileName(folder);
        string path = folder + "/" + styleName + ".asset";
        if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(source), path)) return null;
        CityStyle copy = AssetDatabase.LoadAssetAtPath<CityStyle>(path);
        Localize(copy, folder);
        return copy;
    }

    /// <summary>
    /// Copia nella cartella dello stile ogni asset di configurazione (ScriptableObject) che lo stile usa
    /// e che sta fuori dalla cartella, poi ricollega i riferimenti alle copie.
    /// </summary>
    public static int Localize(CityStyle style, string folder)
    {
        string stylePath = AssetDatabase.GetAssetPath(style);
        var map = new Dictionary<Object, Object>();
        var copies = new List<Object> { style };
        foreach (string dependency in AssetDatabase.GetDependencies(stylePath, true))
        {
            if (dependency == stylePath || dependency.StartsWith(folder + "/", StringComparison.Ordinal)) continue;
            Type type = AssetDatabase.GetMainAssetTypeAtPath(dependency);
            if (type == null || !typeof(ScriptableObject).IsAssignableFrom(type) || typeof(MonoScript).IsAssignableFrom(type))
                continue;
            // Solo gli asset del City Builder: i profili GeNa (e simili) restano condivisi.
            if (type.Assembly != typeof(CityStyle).Assembly) continue;
            Object original = AssetDatabase.LoadMainAssetAtPath(dependency);
            Object copy = CopyInto(original, folder + "/" + SubfolderFor(type));
            if (copy == null) continue;
            map[original] = copy;
            copies.Add(copy);
        }

        foreach (Object asset in copies) Remap(asset, map);
        AssetDatabase.SaveAssets();
        return map.Count;
    }

    // ── Segnaposto ───────────────────────────────────────────────────────────

    /// <summary>Prefab o asset di esempio del City Builder (cubi e sagome segnaposto da sostituire).</summary>
    public static bool IsPlaceholder(Object asset)
    {
        if (asset == null) return false;
        string path = AssetDatabase.GetAssetPath(asset);
        return !string.IsNullOrEmpty(path) && path.StartsWith(CityBuilderAssetPaths.DataFolder + "/", StringComparison.Ordinal);
    }

    /// <summary>Kit modulare i cui moduli sono segnaposto di esempio.</summary>
    public static bool IsPlaceholderKit(ModularBuildingKit kit)
    {
        if (kit == null || kit.styles == null) return false;
        foreach (ModularBuildingStyle buildingStyle in kit.styles)
        {
            if (buildingStyle == null) continue;
            foreach (List<ModularPiece> pieces in new[] { buildingStyle.facade, buildingStyle.groundFloor, buildingStyle.entrances })
                if (pieces != null)
                    foreach (ModularPiece piece in pieces)
                        if (piece != null && piece.prefab != null) return IsPlaceholder(piece.prefab);
        }
        return false;
    }

    /// <summary>Elemento della tavolozza (prefab o kit) che è un segnaposto di esempio.</summary>
    public static bool IsPlaceholderItem(Object item) =>
        item is ModularBuildingKit kit ? IsPlaceholderKit(kit) : IsPlaceholder(item);

    /// <summary>Prefab segnaposto della zona (i kit esclusi).</summary>
    public static List<GameObject> PlaceholderPrefabs(ZoneType zone)
    {
        var result = new List<GameObject>();
        if (zone == null || zone.buildingPrefabEntries == null) return result;
        foreach (ZonePrefabSpawnEntry entry in zone.buildingPrefabEntries)
            if (entry != null && entry.prefab != null && IsPlaceholder(entry.prefab) && !result.Contains(entry.prefab)) result.Add(entry.prefab);
        return result;
    }

    /// <summary>
    /// Toglie dalla zona i prefab segnaposto, solo se la zona ha altri edifici veri (prefab o kit non segnaposto).
    /// Restituisce quanti ne ha tolti.
    /// </summary>
    public static int RemovePlaceholders(ZoneType zone)
    {
        List<GameObject> placeholders = PlaceholderPrefabs(zone);
        if (placeholders.Count == 0 || !HasRealBuildings(zone)) return 0;
        Undo.RecordObject(zone, "Togli segnaposto");
        int removed = zone.buildingPrefabEntries.RemoveAll(entry => entry != null && entry.prefab != null && placeholders.Contains(entry.prefab));
        EditorUtility.SetDirty(zone);
        return removed;
    }

    /// <summary>La zona ha almeno un edificio che non è un segnaposto.</summary>
    public static bool HasRealBuildings(ZoneType zone)
    {
        if (zone == null || zone.buildingPrefabEntries == null) return false;
        foreach (ZonePrefabSpawnEntry entry in zone.buildingPrefabEntries)
        {
            if (entry == null || entry.spawnProbability <= 0f) continue;
            if (entry.prefab != null && !IsPlaceholder(entry.prefab)) return true;
            if (entry.prefab == null && entry.modularKit != null && !IsPlaceholderKit(entry.modularKit)) return true;
        }
        return false;
    }

    /// <summary>Aggiunge la zona come fascia più esterna delle regole e ridistribuisce le fasce esistenti.</summary>
    public static void AppendBand(CityStyle style, ZoneType zone)
    {
        if (style == null || zone == null) return;
        Undo.RecordObject(style, "Aggiungi fascia");
        List<CityZoneBand> bands = style.zoning.bands;
        int count = bands.Count;
        foreach (CityZoneBand band in bands)
            if (band != null) band.maxRadiusPercent = Mathf.Round(band.maxRadiusPercent * count / (count + 1f));
        bands.Add(new CityZoneBand { label = zone.GetDisplayName(), maxRadiusPercent = 100f, zone = zone });
        EditorUtility.SetDirty(style);
    }

    /// <summary>Copia un asset nella cartella dello stile (sottocartella per tipo) e restituisce la copia.</summary>
    public static T CopyIntoStyle<T>(CityStyle style, T asset) where T : Object
    {
        if (style == null || asset == null) return asset;
        string folder = FolderOf(style);
        string path = AssetDatabase.GetAssetPath(asset);
        if (string.IsNullOrEmpty(folder) || path.StartsWith(folder + "/", StringComparison.Ordinal)) return asset;
        return CopyInto(asset, folder + "/" + SubfolderFor(asset.GetType())) ?? asset;
    }

    /// <summary>
    /// Copia nella cartella dello stile un tipo di strada condiviso e fa usare la copia allo stile, ai dati delle
    /// città che usano lo stile (strade già disegnate comprese) e alle città aperte con quello stile.
    /// Gli altri stili e le altre città restano sull'originale. Restituisce la copia (o l'originale, se era già dello stile).
    /// </summary>
    public static RoadProfile LocalizeRoadProfile(CityStyle style, RoadProfile road, List<string> cities = null)
    {
        if (style == null || road == null) return road;
        AssetDatabase.SaveAssets();
        RoadProfile copy = CopyIntoStyle(style, road);
        if (copy == null || copy == road) return road;
        var map = new Dictionary<Object, Object> { { road, copy } };
        Remap(style, map);

        var data = new List<CityData>();
        foreach (string guid in AssetDatabase.FindAssets("t:CityData"))
        {
            CityData city = AssetDatabase.LoadAssetAtPath<CityData>(AssetDatabase.GUIDToAssetPath(guid));
            if (city != null && city.GetPalette() == style && !data.Contains(city)) data.Add(city);
        }
        foreach (CityManager manager in Object.FindObjectsByType<CityManager>(FindObjectsInactive.Include))
        {
            if (manager == null || manager.GetStyle() != style) continue;
            Remap(manager, map);
            if (manager.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
            CityData city = manager.GetCityData();
            if (city != null && !data.Contains(city)) data.Add(city);
        }
        foreach (CityData city in data)
        {
            Remap(city, map);
            cities?.Add(city.name);
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[CityBuilder] Tipo di strada '{road.GetDisplayName()}' copiato nello stile '{style.name}' " +
                  $"({AssetDatabase.GetAssetPath(copy)}); lo usano lo stile e {data.Count} città.", copy);
        return copy;
    }

    /// <summary>Percorso libero per un nuovo asset dello stile (es. una nuova strada).</summary>
    public static string NewAssetPath(CityStyle style, Type type, string name)
    {
        string folder = FolderOf(style) + "/" + SubfolderFor(type);
        CityBuilderAssetPaths.EnsureFolder(folder);
        return AssetDatabase.GenerateUniqueAssetPath(folder + "/" + SafeName(name) + ".asset");
    }

    private static T CopyInto<T>(T original, string targetFolder) where T : Object
    {
        CityBuilderAssetPaths.EnsureFolder(targetFolder);
        string source = AssetDatabase.GetAssetPath(original);
        string target = AssetDatabase.GenerateUniqueAssetPath(targetFolder + "/" + Path.GetFileName(source));
        return AssetDatabase.CopyAsset(source, target) ? AssetDatabase.LoadAssetAtPath<T>(target) : null;
    }

    private static string SubfolderFor(Type type)
    {
        if (typeof(RoadProfile).IsAssignableFrom(type)) return RoadsFolder;
        if (typeof(ZoneType).IsAssignableFrom(type)) return ZonesFolder;
        return DetailsFolder;
    }

    private static void Remap(Object asset, Dictionary<Object, Object> map)
    {
        if (asset == null || map.Count == 0) return;
        var serialized = new SerializedObject(asset);
        SerializedProperty property = serialized.GetIterator();
        bool changed = false;
        while (property.Next(true))
        {
            if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
            Object value = property.objectReferenceValue;
            if (value != null && map.TryGetValue(value, out Object replacement))
            {
                property.objectReferenceValue = replacement;
                changed = true;
            }
        }
        if (changed)
        {
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
        }
    }

    private static ZoneType FindZone(string displayName)
    {
        foreach (string guid in AssetDatabase.FindAssets("t:ZoneType " + displayName))
        {
            ZoneType zone = AssetDatabase.LoadAssetAtPath<ZoneType>(AssetDatabase.GUIDToAssetPath(guid));
            if (zone != null && zone.GetDisplayName() == displayName && !AssetDatabase.GetAssetPath(zone).StartsWith(StylesRoot + "/"))
                return zone;
        }
        return null;
    }

    // ── Città ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Crea nella scena un CityManager con il suo CityData (in <c>Assets/Cities/&lt;Nome&gt;/</c>) che usa lo stile.
    /// </summary>
    public static CityManager CreateCity(string name, CityStyle style)
    {
        string folder = UniqueFolder(DataRoot, name);
        string cityName = Path.GetFileName(folder);

        CityData data = ScriptableObject.CreateInstance<CityData>();
        data.name = cityName;
        AssetDatabase.CreateAsset(data, folder + "/" + cityName + ".asset");
        if (style != null) data.SetPalette(style);
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();

        var managerObject = new GameObject(cityName);
        Undo.RegisterCreatedObjectUndo(managerObject, "Nuova città");
        CityManager manager = Undo.AddComponent<CityManager>(managerObject);
        manager.SetCityData(data);
        EditorUtility.SetDirty(manager);
        EditorSceneManager.MarkSceneDirty(managerObject.scene);
        Selection.activeGameObject = managerObject;
        return manager;
    }

    /// <summary>Fa usare uno stile a una città esistente (la geometria non cambia).</summary>
    public static void AssignStyle(CityManager manager, CityStyle style)
    {
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null) return;
        Undo.RecordObject(data, "Cambia stile");
        data.SetPalette(style);
        EditorUtility.SetDirty(data);
        EnsureRoadMeshesInStyle(manager);
    }

    /// <summary>
    /// Stili creati prima della sezione "Mesh stradali": ci copia motore e impostazioni GeNa della
    /// città, così l'aspetto delle strade non cambia. Restituisce true se ha migrato.
    /// </summary>
    public static bool EnsureRoadMeshesInStyle(CityManager manager)
    {
        CityStyle style = manager != null ? manager.GetStyle() : null;
        if (style == null || manager.GetOverrideStyleRoadMeshes()) return false;
        if (style.roadMeshes != null && style.roadMeshes.defined) return false;

        Undo.RecordObject(style, "Mesh stradali nello stile");
        if (style.roadMeshes == null) style.roadMeshes = new CityRoadMeshStyle();
        string engine = manager.GetLocalRoadMeshEngineId();
        style.roadMeshes.engineId = string.IsNullOrWhiteSpace(engine) ? CityRoadMeshStyle.DefaultEngineId : engine;
        style.roadMeshes.geNa = new GeNaRoadMeshSettings();
        EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(manager.GetLocalGeNaRoadMeshSettings()), style.roadMeshes.geNa);
        style.roadMeshes.defined = true;
        EditorUtility.SetDirty(style);
        Debug.Log("[CityBuilder] Motore strade e impostazioni GeNa di '" + manager.name + "' copiati nello stile '" +
                  style.name + "' (" + style.roadMeshes.engineId + ").", style);
        return true;
    }
}
}
