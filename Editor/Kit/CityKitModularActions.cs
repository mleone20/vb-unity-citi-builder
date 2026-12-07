using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Plugins;
using BSCCityBuilder.Editor.Tools;
using BSCCityBuilder.Generation;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Kit
{
/// <summary>Misure di un pezzo del kit, nel sistema del pezzo (+Z verso l'esterno).</summary>
public struct KitPieceMeasure
{
    public float width;
    public float height;
    public float depth;

    public override string ToString() => $"largo {width:0.##} m, alto {height:0.##} m, profondo {depth:0.##} m";
}

/// <summary>
/// Azioni della finestra New Kit per i pezzi del kit modulare (<see cref="ModularBuildingKit"/>): un pezzo di
/// facciata cliccato nella scena demo viene copiato in un prefab che rispetta la convenzione del kit
/// (pivot in basso al centro della faccia esterna, +Z verso l'esterno), ricavando il lato esterno da come
/// è montato sul palazzo.
/// </summary>
public static class CityKitModularActions
{
    public const string KitFolder = "Kit";

    public static readonly ModularPieceRole[] Roles =
    {
        ModularPieceRole.Facade, ModularPieceRole.GroundFloor, ModularPieceRole.Entrance,
        ModularPieceRole.Parapet, ModularPieceRole.RoofTile, ModularPieceRole.RoofProp
    };

    public static string RoleLabel(ModularPieceRole role)
    {
        switch (role)
        {
            case ModularPieceRole.GroundFloor: return "Piano terra";
            case ModularPieceRole.Entrance: return "Ingresso";
            case ModularPieceRole.Parapet: return "Parapetto";
            case ModularPieceRole.RoofTile: return "Tetto";
            case ModularPieceRole.RoofProp: return "Oggetto sul tetto";
            default: return "Facciata";
        }
    }

    /// <summary>I ruoli che stanno su una faccia dell'edificio e quindi hanno un lato esterno.</summary>
    public static bool IsFaceRole(ModularPieceRole role) =>
        role == ModularPieceRole.Facade || role == ModularPieceRole.GroundFloor ||
        role == ModularPieceRole.Entrance || role == ModularPieceRole.Parapet;

    // ── Misure ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Lato esterno del pezzo (asse del mondo). Un pezzo di facciata è sottile: l'asse è quello in cui è più sottile,
    /// il verso è dal centro del palazzo verso il pezzo. Se non è sottile in nessuna direzione, vale l'asse in cui
    /// il pezzo è più vicino al bordo del palazzo.
    /// </summary>
    public static Vector3 OutwardAxis(Bounds piece, Bounds building)
    {
        Vector3 offset = piece.center - building.center;
        if (piece.size.x < piece.size.z * 0.5f) return offset.x >= 0f ? Vector3.right : Vector3.left;
        if (piece.size.z < piece.size.x * 0.5f) return offset.z >= 0f ? Vector3.forward : Vector3.back;
        float ex = Mathf.Max(0.01f, building.extents.x), ez = Mathf.Max(0.01f, building.extents.z);
        // Distanza dal bordo, in proporzione: il lato più vicino vince.
        float gapX = (building.extents.x - Mathf.Abs(offset.x)) / ex;
        float gapZ = (building.extents.z - Mathf.Abs(offset.z)) / ez;
        if (gapX < gapZ) return offset.x >= 0f ? Vector3.right : Vector3.left;
        return offset.z >= 0f ? Vector3.forward : Vector3.back;
    }

    public static KitPieceMeasure Measure(Bounds piece, Vector3 outward)
    {
        bool alongX = Mathf.Abs(outward.x) > Mathf.Abs(outward.z);
        return new KitPieceMeasure
        {
            width = alongX ? piece.size.z : piece.size.x,
            depth = alongX ? piece.size.x : piece.size.z,
            height = piece.size.y
        };
    }

    /// <summary>Pivot del pezzo secondo la convenzione del kit, in coordinate del mondo.</summary>
    public static Vector3 Pivot(Bounds piece, ModularPieceRole role, Vector3 outward)
    {
        Vector3 pivot = new Vector3(piece.center.x, piece.min.y, piece.center.z);
        if (!IsFaceRole(role)) return pivot;
        return pivot + new Vector3(outward.x * piece.extents.x, 0f, outward.z * piece.extents.z);
    }

    // ── Kit ──────────────────────────────────────────────────────────────────

    /// <summary>Kit dello stile: quelli usati dalle zone e quelli nella cartella dello stile.</summary>
    public static List<ModularBuildingKit> KitsOf(CityStyle style)
    {
        var kits = new List<ModularBuildingKit>();
        if (style == null) return kits;
        foreach (ZoneType zone in style.ZoneTypes)
        {
            if (zone == null || zone.buildingPrefabEntries == null) continue;
            foreach (ZonePrefabSpawnEntry entry in zone.buildingPrefabEntries)
                if (entry != null && entry.modularKit != null && !kits.Contains(entry.modularKit)
                    && !CityStyleUtility.IsPlaceholderKit(entry.modularKit))
                    kits.Add(entry.modularKit);
        }
        string folder = CityStyleUtility.FolderOf(style);
        if (AssetDatabase.IsValidFolder(folder))
        {
            foreach (string guid in AssetDatabase.FindAssets("t:ModularBuildingKit", new[] { folder }))
            {
                var kit = AssetDatabase.LoadAssetAtPath<ModularBuildingKit>(AssetDatabase.GUIDToAssetPath(guid));
                if (kit != null && !kits.Contains(kit)) kits.Add(kit);
            }
        }
        return kits;
    }

    /// <summary>Kit vuoto nella cartella dello stile, con uno stile di edificio pronto da riempire.</summary>
    public static ModularBuildingKit CreateKit(CityStyle style, string name)
    {
        if (style == null) return null;
        var kit = ScriptableObject.CreateInstance<ModularBuildingKit>();
        kit.name = string.IsNullOrWhiteSpace(name) ? "Kit" : name;
        kit.styles.Add(new ModularBuildingStyle { name = kit.name });
        CityBuilderAssetPaths.EnsureFolder(CityStyleUtility.FolderOf(style) + "/" + KitFolder);
        string path = AssetDatabase.GenerateUniqueAssetPath(
            CityStyleUtility.FolderOf(style) + "/" + KitFolder + "/" + CityStyleUtility.SafeName(kit.name) + ".asset");
        AssetDatabase.CreateAsset(kit, path);
        AssetDatabase.SaveAssets();
        return kit;
    }

    public static int PieceCount(ModularBuildingKit kit)
    {
        int count = 0;
        if (kit == null) return 0;
        foreach (ModularBuildingStyle s in kit.styles)
        {
            if (s == null) continue;
            foreach (ModularPieceRole role in Roles) count += ListOf(s, role).Count;
        }
        return count;
    }

    public static List<ModularPiece> ListOf(ModularBuildingStyle style, ModularPieceRole role)
    {
        switch (role)
        {
            case ModularPieceRole.GroundFloor: return style.groundFloor;
            case ModularPieceRole.Entrance: return style.entrances;
            case ModularPieceRole.Parapet: return style.parapets;
            case ModularPieceRole.RoofTile: return style.roofTiles;
            case ModularPieceRole.RoofProp: return style.roofProps;
            default: return style.facade;
        }
    }

    /// <summary>Ruoli in cui il pezzo occupa moduli della griglia in larghezza.</summary>
    public static bool SpansModules(ModularPieceRole role) => IsFaceRole(role);

    /// <summary>Ruoli in cui il pezzo può occupare più piani (solo le facciate dei piani superiori).</summary>
    public static bool SpansFloors(ModularPieceRole role) => role == ModularPieceRole.Facade;

    /// <summary>
    /// Moduli e piani occupati dal pezzo. Se il nome dice "2X2" (larghezza × altezza, come in molti kit) vale quello;
    /// altrimenti si divide per la griglia del kit, se il kit ha già dei pezzi; altrimenti 1 × 1.
    /// </summary>
    public static Vector2Int GuessSpan(ModularBuildingKit kit, ModularPieceRole role, KitPieceMeasure measure, string name, bool kitHasPieces)
    {
        int modules = 1, floors = 1;
        System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(name ?? string.Empty,
            @"(?<![0-9])([1-9])\s*[xX×]\s*([1-9])(?![0-9])");
        if (match.Success)
        {
            modules = int.Parse(match.Groups[1].Value);
            floors = int.Parse(match.Groups[2].Value);
        }
        else if (kit != null && kitHasPieces)
        {
            modules = Mathf.Max(1, Mathf.RoundToInt(measure.width / Mathf.Max(0.5f, kit.moduleWidth)));
            floors = Mathf.Max(1, Mathf.RoundToInt(measure.height / Mathf.Max(1f, kit.floorHeight)));
        }
        if (!SpansModules(role)) modules = 1;
        if (!SpansFloors(role)) floors = 1;
        return new Vector2Int(modules, floors);
    }

    /// <summary>
    /// Griglia del kit presa dal pezzo, diviso per i moduli e i piani che occupa: larghezza del modulo dalle facciate,
    /// altezza del piano terra dal piano terra, altezza dei piani dalle facciate. Restituisce cosa è cambiato.
    /// </summary>
    public static string AdoptGrid(ModularBuildingKit kit, ModularPieceRole role, KitPieceMeasure measure, Vector2Int span)
    {
        if (kit == null) return string.Empty;
        Undo.RecordObject(kit, "Griglia del kit");
        int modules = Mathf.Max(1, span.x), floors = Mathf.Max(1, span.y);
        var changes = new List<string>();
        if (role == ModularPieceRole.Facade || role == ModularPieceRole.GroundFloor || role == ModularPieceRole.Entrance)
        {
            float width = Round(measure.width / modules);
            if (width >= 0.5f && !Mathf.Approximately(kit.moduleWidth, width)) { kit.moduleWidth = width; changes.Add($"modulo {width:0.##} m"); }
        }
        if (role == ModularPieceRole.Facade)
        {
            float height = Round(measure.height / floors);
            if (height >= 1f && !Mathf.Approximately(kit.floorHeight, height)) { kit.floorHeight = height; changes.Add($"piano {height:0.##} m"); }
        }
        if (role == ModularPieceRole.GroundFloor || role == ModularPieceRole.Entrance)
        {
            float height = Round(measure.height);
            if (height >= 1f && !Mathf.Approximately(kit.groundFloorHeight, height)) { kit.groundFloorHeight = height; changes.Add($"piano terra {height:0.##} m"); }
        }
        EditorUtility.SetDirty(kit);
        AssetDatabase.SaveAssetIfDirty(kit);
        return changes.Count > 0 ? string.Join(", ", changes) : "invariata";
    }

    /// <summary>
    /// Avviso se il pezzo non corrisponde ai moduli e piani dichiarati nella griglia del kit. Vuoto se va bene.
    /// </summary>
    public static string GridMismatch(ModularBuildingKit kit, ModularPieceRole role, KitPieceMeasure measure, Vector2Int span)
    {
        if (kit == null) return string.Empty;
        int modules = Mathf.Max(1, span.x), floors = Mathf.Max(1, span.y);
        var notes = new List<string>();
        float expectedWidth = modules * kit.moduleWidth;
        if (SpansModules(role) && Mathf.Abs(measure.width - expectedWidth) > 0.05f * expectedWidth)
            notes.Add($"largo {measure.width:0.##} m, {modules} {(modules == 1 ? "modulo" : "moduli")} del kit fanno {expectedWidth:0.##} m");
        float expectedHeight = floors * kit.floorHeight;
        if (role == ModularPieceRole.Facade && Mathf.Abs(measure.height - expectedHeight) > 0.05f * expectedHeight)
            notes.Add($"alto {measure.height:0.##} m, {floors} {(floors == 1 ? "piano" : "piani")} del kit fanno {expectedHeight:0.##} m");
        if ((role == ModularPieceRole.GroundFloor || role == ModularPieceRole.Entrance) &&
            Mathf.Abs(measure.height - kit.groundFloorHeight) > 0.05f * kit.groundFloorHeight)
            notes.Add($"alto {measure.height:0.##} m, il piano terra del kit è {kit.groundFloorHeight:0.##} m");
        return string.Join("; ", notes);
    }

    // ── Pezzo ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Copia i pezzi in un prefab del kit: radice nel pivot della convenzione, rotazione e scala neutre,
    /// i pezzi sotto ruotati in modo che il lato esterno sia +Z. Lo aggiunge alla lista del ruolo con i moduli e
    /// i piani che occupa.
    /// </summary>
    public static GameObject CreateKitPiece(ModularBuildingKit kit, int styleIndex, IList<GameObject> parts, ModularPieceRole role,
        Vector3 outward, string name, Vector2Int span)
    {
        if (kit == null || parts == null || parts.Count == 0) return null;
        if (!TryBounds(parts, out Bounds bounds)) return null;
        outward.y = 0f;
        outward = outward.sqrMagnitude > 0.0001f ? outward.normalized : Vector3.forward;

        var root = new GameObject(string.IsNullOrWhiteSpace(name) ? RoleLabel(role) : name);
        try
        {
            root.transform.SetPositionAndRotation(Pivot(bounds, role, outward),
                IsFaceRole(role) ? Quaternion.LookRotation(outward, Vector3.up) : Quaternion.identity);
            foreach (GameObject part in parts)
            {
                if (part == null) continue;
                GameObject copy = Object.Instantiate(part, part.transform.position, part.transform.rotation);
                copy.name = part.name;
                copy.transform.localScale = part.transform.lossyScale;
                copy.transform.SetParent(root.transform, true);
            }
            // Radice neutra: il builder applica rotazione e scala della radice del prefab.
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            string folder = PieceFolder(kit, role);
            CityBuilderAssetPaths.EnsureFolder(folder);
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + CityStyleUtility.SafeName(root.name) + ".prefab");
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            if (prefab != null) AddPiece(kit, styleIndex, role, prefab, span);
            return prefab;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    public static void AddPiece(ModularBuildingKit kit, int styleIndex, ModularPieceRole role, GameObject prefab, Vector2Int span)
    {
        if (kit == null || prefab == null) return;
        Undo.RecordObject(kit, "Pezzo del kit");
        if (kit.styles.Count == 0) kit.styles.Add(new ModularBuildingStyle { name = kit.name });
        ModularBuildingStyle style = kit.styles[Mathf.Clamp(styleIndex, 0, kit.styles.Count - 1)];
        List<ModularPiece> list = ListOf(style, role);
        ModularPiece piece = list.Find(p => p != null && p.prefab == prefab);
        if (piece == null) list.Add(piece = new ModularPiece { prefab = prefab, weight = 1f });
        piece.modules = SpansModules(role) ? Mathf.Max(1, span.x) : 1;
        piece.floors = SpansFloors(role) ? Mathf.Max(1, span.y) : 1;
        EditorUtility.SetDirty(kit);
        AssetDatabase.SaveAssetIfDirty(kit);
    }

    /// <summary>Mette il kit tra gli edifici della zona (se non c'è già).</summary>
    public static bool AddKitToZone(ZoneType zone, ModularBuildingKit kit, float weight = 1f)
    {
        if (zone == null || kit == null) return false;
        zone.buildingPrefabEntries ??= new List<ZonePrefabSpawnEntry>();
        foreach (ZonePrefabSpawnEntry entry in zone.buildingPrefabEntries)
            if (entry != null && entry.prefab == null && entry.modularKit == kit) return false;
        Undo.RecordObject(zone, "Kit nella zona");
        zone.buildingPrefabEntries.Add(new ZonePrefabSpawnEntry { modularKit = kit, spawnProbability = weight });
        EditorUtility.SetDirty(zone);
        AssetDatabase.SaveAssetIfDirty(zone);
        return true;
    }

    private static string PieceFolder(ModularBuildingKit kit, ModularPieceRole role)
    {
        string kitPath = AssetDatabase.GetAssetPath(kit);
        string folder = string.IsNullOrEmpty(kitPath) ? "Assets" : System.IO.Path.GetDirectoryName(kitPath).Replace('\\', '/');
        return folder + "/" + CityStyleUtility.SafeName(kit.name) + "/" + RoleLabel(role);
    }

    public static bool TryBounds(IList<GameObject> parts, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (GameObject part in parts)
        {
            if (!CityKitActions.TryGetBounds(part, out Bounds b)) continue;
            if (!any) { bounds = b; any = true; }
            else bounds.Encapsulate(b);
        }
        return any;
    }

    private static float Round(float value) => Mathf.Round(value * 100f) / 100f;
}
}
