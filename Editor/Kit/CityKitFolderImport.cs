using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Plugins;
using BSCCityBuilder.Editor.Tools;
using BSCCityBuilder.Generation;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Kit
{
/// <summary>Un prefab di una cartella, analizzato per diventare un pezzo di kit modulare.</summary>
public sealed class KitFolderPiece
{
    public GameObject prefab;
    public bool include = true;
    public ModularPieceRole role;
    /// <summary>Lato esterno nel sistema del prefab (±X o ±Z).</summary>
    public Vector3 outward = Vector3.back;
    public Bounds bounds;
    public KitPieceMeasure measure;
    public Vector2Int span = Vector2Int.one;
}

/// <summary>Griglia ricavata dai pezzi: modulo, piano terra e interpiano.</summary>
public struct KitFolderGrid
{
    public float moduleWidth;
    public float groundFloorHeight;
    public float floorHeight;
}

/// <summary>
/// Crea un <see cref="ModularBuildingKit"/> dai prefab di una cartella qualsiasi: misura ogni prefab, ne
/// indovina il ruolo dal nome e dalla forma, il lato esterno dalle normali della mesh e la griglia dalle
/// facciate. I pezzi vengono copiati in prefab che rispettano la convenzione del kit (vedi
/// <see cref="CityKitModularActions.CreateKitPiece"/>); gli originali non vengono modificati.
/// </summary>
public static class CityKitFolderImport
{
    public const string KitsFolder = "Assets/Cities/Data/Kits";

    private static readonly (ModularPieceRole role, string[] words)[] Keywords =
    {
        (ModularPieceRole.RoofProp, new[] { "aircon", "air con", "hvac", "antenna", "chimney", "comignolo", "vent", "tank", "satellite", "solar", "fan", "condizionatore" }),
        (ModularPieceRole.RoofTile, new[] { "roof", "tetto", "copertura" }),
        (ModularPieceRole.Parapet, new[] { "trim", "parapet", "parapetto", "cornice", "coping" }),
        (ModularPieceRole.Entrance, new[] { "door", "entrance", "entry", "ingresso", "porta", "portone" }),
        (ModularPieceRole.GroundFloor, new[] { "bottom", "ground", "shop", "store", "negozio", "piano terra", "base" }),
        (ModularPieceRole.Facade, new[] { "top", "facade", "facciata", "wall", "window", "finestra", "floor" }),
    };

    /// <summary>Prefab della cartella (e sottocartelle) con almeno un renderer.</summary>
    public static List<KitFolderPiece> Analyse(string folder)
    {
        var pieces = new List<KitFolderPiece>();
        if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder)) return pieces;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            KitFolderPiece piece = AnalysePrefab(prefab);
            if (piece != null) pieces.Add(piece);
        }
        pieces.Sort((a, b) => a.role != b.role ? a.role.CompareTo(b.role) : string.CompareOrdinal(a.prefab.name, b.prefab.name));
        KitFolderGrid grid = GuessGrid(pieces);
        foreach (KitFolderPiece piece in pieces) piece.span = GuessSpan(piece, grid);
        return pieces;
    }

    public static KitFolderPiece AnalysePrefab(GameObject prefab)
    {
        if (prefab == null || !CityKitActions.TryGetBounds(prefab, out Bounds bounds)) return null;
        // Il prefab è un asset: i suoi renderer stanno nel sistema della radice, a meno della posizione della radice.
        bounds.center -= prefab.transform.position;
        var piece = new KitFolderPiece { prefab = prefab, bounds = bounds };
        bool thin = IsThin(bounds.size);
        piece.role = GuessRole(prefab.name, bounds.size, out bool known);
        piece.include = known || thin;
        piece.outward = CityKitModularActions.IsFaceRole(piece.role) ? GuessOutward(prefab, bounds) : Vector3.back;
        piece.measure = CityKitModularActions.Measure(bounds, piece.outward);
        return piece;
    }

    public static bool IsThin(Vector3 size)
    {
        float horizontal = Mathf.Max(size.x, size.z);
        return Mathf.Min(size.x, size.z) < horizontal * 0.25f;
    }

    /// <summary>Ruolo dal nome (parole chiave in inglese e italiano), altrimenti dalla forma.</summary>
    public static ModularPieceRole GuessRole(string name, Vector3 size, out bool known)
    {
        string lower = (name ?? string.Empty).ToLowerInvariant();
        foreach ((ModularPieceRole role, string[] words) in Keywords)
            foreach (string word in words)
                if (lower.Contains(word)) { known = true; return role; }
        known = false;
        if (IsThin(size)) return size.y < 1.5f ? ModularPieceRole.Parapet : ModularPieceRole.Facade;
        return size.y < Mathf.Max(size.x, size.z) * 0.25f ? ModularPieceRole.RoofTile : ModularPieceRole.RoofProp;
    }

    /// <summary>
    /// Lato esterno di un pezzo di facciata: l'asse orizzontale in cui è più sottile; il verso è quello in cui
    /// guarda la maggior parte della superficie della mesh (la faccia lavorata sta fuori).
    /// </summary>
    public static Vector3 GuessOutward(GameObject prefab, Bounds bounds)
    {
        bool alongX = bounds.size.x < bounds.size.z;
        Vector3 axis = alongX ? Vector3.right : Vector3.forward;
        float sum = 0f;
        Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
        foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>())
        {
            Mesh mesh = filter.sharedMesh;
            if (mesh == null || !mesh.isReadable) continue;
            Matrix4x4 m = toRoot * filter.transform.localToWorldMatrix;
            Vector3[] v = mesh.vertices;
            int[] t = mesh.triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = m.MultiplyPoint3x4(v[t[i]]), b = m.MultiplyPoint3x4(v[t[i + 1]]), c = m.MultiplyPoint3x4(v[t[i + 2]]);
                // Prodotto vettoriale con il verso di Unity (orario = faccia visibile): punta verso chi guarda.
                sum += Vector3.Dot(Vector3.Cross(b - a, c - a), axis);
            }
        }
        if (Mathf.Abs(sum) < 1e-4f)
        {
            // Mesh non leggibile: vale il lato dove sta la massa del pezzo rispetto al pivot.
            float offset = alongX ? bounds.center.x : bounds.center.z;
            sum = Mathf.Abs(offset) > 1e-3f ? offset : -1f;
        }
        return axis * Mathf.Sign(sum);
    }

    /// <summary>Griglia dai pezzi inclusi: mediane di larghezza (facciate e piano terra), interpiano (facciate) e piano terra.</summary>
    public static KitFolderGrid GuessGrid(List<KitFolderPiece> pieces)
    {
        var widths = new List<float>();
        var floors = new List<float>();
        var grounds = new List<float>();
        foreach (KitFolderPiece piece in pieces)
        {
            if (piece == null || !piece.include) continue;
            Vector2Int named = NamedSpan(piece.prefab.name);
            int modules = Mathf.Max(1, named.x), floorCount = Mathf.Max(1, named.y);
            if (piece.role == ModularPieceRole.Facade)
            {
                widths.Add(piece.measure.width / modules);
                floors.Add(piece.measure.height / floorCount);
            }
            else if (piece.role == ModularPieceRole.GroundFloor || piece.role == ModularPieceRole.Entrance)
            {
                widths.Add(piece.measure.width / modules);
                grounds.Add(piece.measure.height);
            }
        }
        float floor = Median(floors, 3.5f);
        return new KitFolderGrid
        {
            moduleWidth = Round(Median(widths, 4f)),
            floorHeight = Round(floor),
            groundFloorHeight = Round(Median(grounds, floor))
        };
    }

    public static Vector2Int GuessSpan(KitFolderPiece piece, KitFolderGrid grid)
    {
        Vector2Int named = NamedSpan(piece.prefab.name);
        int modules = named.x > 0 ? named.x : Mathf.Max(1, Mathf.RoundToInt(piece.measure.width / Mathf.Max(0.5f, grid.moduleWidth)));
        int floors = named.y > 0 ? named.y : Mathf.Max(1, Mathf.RoundToInt(piece.measure.height / Mathf.Max(1f, grid.floorHeight)));
        if (!CityKitModularActions.SpansModules(piece.role)) modules = 1;
        if (!CityKitModularActions.SpansFloors(piece.role)) floors = 1;
        return new Vector2Int(modules, floors);
    }

    /// <summary>"2X2", "1x3": larghezza × altezza scritte nel nome; (0,0) se non ci sono.</summary>
    public static Vector2Int NamedSpan(string name)
    {
        Match match = Regex.Match(name ?? string.Empty, @"(?<![0-9])([1-9])\s*[xX×]\s*([1-9])(?![0-9])");
        return match.Success ? new Vector2Int(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value)) : Vector2Int.zero;
    }

    /// <summary>
    /// Crea il kit in <see cref="KitsFolder"/> con uno stile che contiene i pezzi inclusi, copiati nella convenzione
    /// del kit. Restituisce il kit creato.
    /// </summary>
    public static ModularBuildingKit CreateKit(string name, List<KitFolderPiece> pieces, KitFolderGrid grid, string folder = KitsFolder)
    {
        CityBuilderAssetPaths.EnsureFolder(folder);
        var kit = ScriptableObject.CreateInstance<ModularBuildingKit>();
        kit.name = string.IsNullOrWhiteSpace(name) ? "Kit" : name.Trim();
        kit.moduleWidth = Mathf.Max(0.5f, grid.moduleWidth);
        kit.floorHeight = Mathf.Max(1f, grid.floorHeight);
        kit.groundFloorHeight = Mathf.Max(1f, grid.groundFloorHeight);
        kit.styles.Add(new ModularBuildingStyle { name = kit.name });
        string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + CityStyleUtility.SafeName(kit.name) + ".asset");
        AssetDatabase.CreateAsset(kit, path);

        foreach (KitFolderPiece piece in pieces)
        {
            if (piece == null || !piece.include || piece.prefab == null) continue;
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(piece.prefab);
            if (instance == null) continue;
            try
            {
                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                CityKitModularActions.CreateKitPiece(kit, 0, new[] { instance }, piece.role, piece.outward, piece.prefab.name, piece.span);
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }
        EditorUtility.SetDirty(kit);
        AssetDatabase.SaveAssets();
        return kit;
    }

    private static float Median(List<float> values, float fallback)
    {
        if (values.Count == 0) return fallback;
        values.Sort();
        return values[values.Count / 2];
    }

    private static float Round(float value) => Mathf.Round(value * 100f) / 100f;
}

/// <summary>Finestra: sceglie una cartella di prefab, mostra l'anteprima dei pezzi e crea il kit.</summary>
public sealed class CityKitFolderImportWindow : EditorWindow
{
    private DefaultAsset folder;
    private string kitName = "Nuovo kit";
    private List<KitFolderPiece> pieces = new List<KitFolderPiece>();
    private KitFolderGrid grid;
    private Vector2 scroll;
    private static readonly string[] OutwardLabels = { "+Z", "−Z", "+X", "−X" };
    private static readonly Vector3[] OutwardAxes = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left };

    [MenuItem("Tools/City Builder/Avanzate/Crea kit modulare da cartella…", false, 320)]
    public static void Open()
    {
        GetWindow<CityKitFolderImportWindow>("Kit da cartella").Show();
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "Scegli una cartella di prefab modulari (facciate, piani terra, ingressi, tetti…). L'anteprima indovina ruolo, " +
            "lato esterno e griglia: correggi dove serve, poi Crea kit. I pezzi vengono copiati in " + CityKitFolderImport.KitsFolder +
            "; gli originali non cambiano.", MessageType.Info);

        EditorGUI.BeginChangeCheck();
        folder = (DefaultAsset)EditorGUILayout.ObjectField("Cartella", folder, typeof(DefaultAsset), false);
        if (EditorGUI.EndChangeCheck() && folder != null) kitName = folder.name;
        using (new EditorGUI.DisabledScope(folder == null))
        {
            if (GUILayout.Button("Analizza"))
            {
                pieces = CityKitFolderImport.Analyse(AssetDatabase.GetAssetPath(folder));
                grid = CityKitFolderImport.GuessGrid(pieces);
            }
        }
        if (pieces.Count == 0) return;

        EditorGUILayout.Space();
        EditorGUI.BeginChangeCheck();
        grid.moduleWidth = EditorGUILayout.FloatField("Modulo (m)", grid.moduleWidth);
        grid.groundFloorHeight = EditorGUILayout.FloatField("Piano terra (m)", grid.groundFloorHeight);
        grid.floorHeight = EditorGUILayout.FloatField("Interpiano (m)", grid.floorHeight);
        bool gridChanged = EditorGUI.EndChangeCheck();

        scroll = EditorGUILayout.BeginScrollView(scroll);
        foreach (KitFolderPiece piece in pieces)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                piece.include = EditorGUILayout.Toggle(piece.include, GUILayout.Width(16));
                EditorGUILayout.ObjectField(piece.prefab, typeof(GameObject), false, GUILayout.Width(180));
                EditorGUI.BeginChangeCheck();
                piece.role = (ModularPieceRole)EditorGUILayout.EnumPopup(piece.role, GUILayout.Width(100));
                int axis = System.Array.IndexOf(OutwardAxes, piece.outward);
                axis = EditorGUILayout.Popup(Mathf.Max(0, axis), OutwardLabels, GUILayout.Width(44));
                piece.outward = OutwardAxes[axis];
                if (EditorGUI.EndChangeCheck() || gridChanged)
                {
                    piece.measure = CityKitModularActions.Measure(piece.bounds, piece.outward);
                    piece.span = CityKitFolderImport.GuessSpan(piece, grid);
                }
                GUILayout.Label(piece.measure.width.ToString("0.##") + " × " + piece.measure.height.ToString("0.##") + " m", GUILayout.Width(100));
                piece.span.x = Mathf.Max(1, EditorGUILayout.IntField(piece.span.x, GUILayout.Width(30)));
                piece.span.y = Mathf.Max(1, EditorGUILayout.IntField(piece.span.y, GUILayout.Width(30)));
            }
        }
        EditorGUILayout.EndScrollView();

        kitName = EditorGUILayout.TextField("Nome del kit", kitName);
        if (GUILayout.Button("Crea kit"))
        {
            ModularBuildingKit kit = CityKitFolderImport.CreateKit(kitName, pieces, grid);
            Selection.activeObject = kit;
            EditorGUIUtility.PingObject(kit);
        }
    }
}
}
