using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Editor.Buildings
{
/// <summary>
/// Luci dell'anteprima specifiche della pipeline (per HDRP: esposizione fissa, senza i volumi della scena).
/// </summary>
public interface IBuildingPreviewLighting
{
    object Setup(PreviewRenderUtility preview, Color background);
    void BeginRender(object state);
    void EndRender(object state);
    void Cleanup(object state);
}

/// <summary>
/// Editor grafico degli edifici procedurali: si scelgono le parti (volume, facciata, tetto, materiali),
/// l'edificio si vede subito in anteprima 3D (e, a richiesta, nella scena), poi si cuoce in un prefab.
/// </summary>
public sealed class ProceduralBuildingEditorWindow : EditorWindow
{
    private const float PanelWidth = 360f;
    private static readonly Color Background = new Color(0.55f, 0.65f, 0.75f);

    /// <summary>Registrato dal modulo della pipeline attiva (es. BSCCityBuilder.Editor.HDRP).</summary>
    public static IBuildingPreviewLighting PreviewLighting;
    /// <summary>Esposizione fissa (EV100) usata dalle pipeline che la gestiscono.</summary>
    public static float PreviewExposure = -1f;
    public static float KeyLightIntensity = 3f;
    public static float FillLightIntensity = 1.4f;
    /// <summary>
    /// I kit di facciata hanno materiali in unità fisiche (interni emissivi in nit, pensati per sole ≈ 100 000 lux
    /// ed esposizione EV 14). L'anteprima ha luci convenzionali e la camera di anteprima non usa l'esposizione,
    /// quindi l'emissione si riscala come in scena: 1 / (1,2 · 2^14).
    /// </summary>
    public static float KitEmissionScale = 1f / (1.2f * 16384f);
    private static readonly string[] RoofLabels = { "Piano", "A capanna", "A padiglione" };
    private static readonly ProceduralRoof[] RoofValues = { ProceduralRoof.Flat, ProceduralRoof.Gable, ProceduralRoof.Hip };
    private static readonly string[] GroundLabels = { "Ingresso e finestre", "Negozi con vetrine" };

    [SerializeField] private ProceduralBuildingRecipe recipe;
    [SerializeField] private ProceduralBuildingRecipe openedAsset;
    [SerializeField] private CityBuildingRules rules;
    [SerializeField] private int zoneIndex;
    [SerializeField] private string bakeName = "Edificio";
    [SerializeField] private string bakeFolder = ProceduralBuildingBaker.DefaultFolder;
    [SerializeField] private GameObject lastBakedPrefab;
    [SerializeField] private float yaw = 30f;
    [SerializeField] private float pitch = 22f;
    [SerializeField] private float zoom = 1f;
    [SerializeField] private bool showPerson = true;
    [SerializeField] private bool showInScene;
    [SerializeField] private Vector3 scenePosition;
    [SerializeField] private float sceneYaw;
    [SerializeField] private Vector2 scroll;

    private bool foldVolume = true, foldFacade = true, foldRoof = true, foldMaterials = true, foldScene = true, foldBake = true;

    private PreviewRenderUtility preview;
    private object previewLightingState;
    private Mesh mesh;
    private Material[] meshMaterials;
    private ProceduralBuildingMeshData meshData;
    private bool meshDirty = true;
    private Mesh groundMesh, personMesh;
    private Material groundMaterial, personMaterial, fallbackMaterial;
    private GameObject sceneGhost;
    private bool ghostIsKit;
    private string status;

    // anteprima col kit di facciata: renderer del LOD0 dell'edificio costruito dal kit
    private struct KitDraw { public Mesh mesh; public Matrix4x4 matrix; public Material[] materials; }
    private readonly List<KitDraw> kitDraws = new List<KitDraw>();
    private Mesh kitWalls;
    private Bounds kitBounds;
    private float kitHeight;
    private int kitVertices;
    private bool kitBuilt;
    private readonly Dictionary<Material, Material> kitPreviewMaterials = new Dictionary<Material, Material>();

    [MenuItem("Tools/City Builder/Editor edifici", false, 2)]
    public static ProceduralBuildingEditorWindow Open()
    {
        var window = GetWindow<ProceduralBuildingEditorWindow>("Editor edifici");
        window.minSize = new Vector2(760f, 520f);
        return window;
    }

    /// <summary>Doppio clic su una ricetta nel Project: la apre nell'editor.</summary>
    [OnOpenAsset]
    private static bool OnOpenAsset(EntityId entityId, int line)
    {
        var asset = EditorUtility.EntityIdToObject(entityId) as ProceduralBuildingRecipe;
        if (asset == null) return false;
        Open().Load(asset);
        return true;
    }

    public ProceduralBuildingRecipe Recipe => recipe;
    public Mesh PreviewMesh { get { EnsureMesh(); return mesh; } }

    public void Load(ProceduralBuildingRecipe asset)
    {
        if (asset == null) return;
        EnsureRecipe();
        if (asset == recipe || !AssetDatabase.Contains(asset))
        {
            if (asset != recipe)
            {
                Undo.RecordObject(recipe, "Apri edificio");
                recipe.CopyFrom(asset);
            }
            MarkDirty();
            return;
        }
        Undo.RecordObject(recipe, "Apri edificio");
        recipe.CopyFrom(asset);
        openedAsset = asset;
        bakeName = asset.prefab != null ? asset.prefab.name : asset.name.Replace("_Ricetta", "");
        string path = AssetDatabase.GetAssetPath(asset);
        if (!string.IsNullOrEmpty(path)) bakeFolder = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        lastBakedPrefab = asset.prefab;
        MarkDirty();
    }

    // ── Ciclo di vita ───────────────────────────────────────────────────────────

    private void OnEnable()
    {
        EnsureRecipe();
        if (rules == null) rules = ProceduralBuildingBaker.FindRules();
        if (recipe.wall == null) ProceduralBuildingBaker.ApplyDefaultMaterials(recipe, rules, false);
        Undo.undoRedoPerformed += OnUndoRedo;
        SceneView.duringSceneGui += OnSceneGUI;
        meshDirty = true;
    }

    private void OnDisable()
    {
        Undo.undoRedoPerformed -= OnUndoRedo;
        SceneView.duringSceneGui -= OnSceneGUI;
        DestroyGhost();
        if (previewLightingState != null) PreviewLighting?.Cleanup(previewLightingState);
        previewLightingState = null;
        if (preview != null) { preview.Cleanup(); preview = null; }
        DestroyTemp(ref mesh);
        ClearKitPreview();
        ClearKitPreviewMaterials();
        DestroyTemp(ref groundMesh);
        DestroyTemp(ref groundMaterial);
        DestroyTemp(ref personMaterial);
        DestroyTemp(ref fallbackMaterial);
        personMesh = null;
    }

    private void OnDestroy()
    {
        if (recipe != null) DestroyImmediate(recipe);
    }

    private void EnsureRecipe()
    {
        if (recipe != null) return;
        recipe = CreateInstance<ProceduralBuildingRecipe>();
        recipe.name = "Edificio in modifica";
        recipe.hideFlags = HideFlags.HideAndDontSave;
    }

    private void OnUndoRedo()
    {
        MarkDirty();
    }

    private void MarkDirty()
    {
        meshDirty = true;
        Repaint();
        SceneView.RepaintAll();
    }

    private static void DestroyTemp<T>(ref T obj) where T : Object
    {
        if (obj != null) DestroyImmediate(obj);
        obj = null;
    }

    // ── GUI ──────────────────────────────────────────────────────────────────────

    private void OnGUI()
    {
        EnsureRecipe();
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(PanelWidth)))
            {
                scroll = EditorGUILayout.BeginScrollView(scroll);
                DrawStart();
                DrawVolume();
                DrawFacade();
                DrawRoof();
                DrawMaterials();
                DrawScene();
                DrawBake();
                EditorGUILayout.EndScrollView();
            }

            Rect area = GUILayoutUtility.GetRect(10f, 10f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawPreview(area);
        }
    }

    private void DrawStart()
    {
        EditorGUILayout.LabelField("Punto di partenza", EditorStyles.boldLabel);
        rules = (CityBuildingRules)EditorGUILayout.ObjectField(new GUIContent("Regole edifici", "Da qui vengono i materiali e i valori delle zone."), rules, typeof(CityBuildingRules), false);

        List<ZoneBuildingRule> zones = Zones();
        if (zones.Count > 0)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                zoneIndex = EditorGUILayout.Popup("Zona", Mathf.Clamp(zoneIndex, 0, zones.Count - 1), ZoneLabels(zones));
                if (GUILayout.Button(new GUIContent("Applica", "Piani, altezze, facciata, tetto e materiali tipici della zona."), GUILayout.Width(64f)))
                {
                    Undo.RecordObject(recipe, "Applica zona");
                    ProceduralBuildingBaker.FillFromZone(recipe, rules, zones[Mathf.Clamp(zoneIndex, 0, zones.Count - 1)]);
                    MarkDirty();
                }
            }
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            var asset = (ProceduralBuildingRecipe)EditorGUILayout.ObjectField(new GUIContent("Apri edificio", "Una ricetta salvata con il bake."), openedAsset, typeof(ProceduralBuildingRecipe), false);
            if (asset != openedAsset && asset != null) Load(asset);
            else if (asset == null) openedAsset = null;
            if (GUILayout.Button(new GUIContent("Nuovo", "Riparte dai valori di base."), GUILayout.Width(64f)))
            {
                Undo.RecordObject(recipe, "Nuovo edificio");
                recipe.spec = ProceduralBuildingBaker.DefaultSpec();
                recipe.prefab = null;
                recipe.facadeKit = null;
                ProceduralBuildingBaker.ApplyDefaultMaterials(recipe, rules, true);
                openedAsset = null;
                lastBakedPrefab = null;
                bakeName = "Edificio";
                MarkDirty();
            }
        }
        var kit = (BuildingFacadeKit)EditorGUILayout.ObjectField(new GUIContent("Kit di facciata",
            "Se assegnato, l'edificio è costruito con i pezzi del kit: contano volume, piano terra e variante."), recipe.facadeKit, typeof(BuildingFacadeKit), false);
        if (kit != recipe.facadeKit)
        {
            Undo.RecordObject(recipe, "Kit di facciata");
            recipe.facadeKit = kit;
            MarkDirty();
        }
        if (UsesKit)
            EditorGUILayout.HelpBox("Col kit contano larghezza, profondità, piani, piano terra e variante; tipologia, finestre, " +
                                    "tetto e colori li sceglie il kit. Le altezze dei piani sono quelle dei pezzi.", MessageType.None);
        EditorGUILayout.Space(6f);
    }

    private bool UsesKit => ProceduralBuildingBaker.UsesKit(recipe);

    private void DrawVolume()
    {
        foldVolume = EditorGUILayout.BeginFoldoutHeaderGroup(foldVolume, "Volume");
        if (foldVolume)
        {
            ProceduralBuildingSpec s = recipe.spec;
            EditorGUI.BeginChangeCheck();
            s.width = EditorGUILayout.Slider(new GUIContent("Larghezza (fronte)", "Metri lungo la strada."), s.width, 4f, 80f);
            s.depth = EditorGUILayout.Slider(new GUIContent("Profondità", "Metri verso l'interno del lotto."), s.depth, 4f, 60f);
            s.floors = EditorGUILayout.IntSlider("Piani", s.floors, 1, 60);
            s.groundFloorHeight = EditorGUILayout.Slider("Altezza piano terra", s.groundFloorHeight, 2.5f, 8f);
            s.floorHeight = EditorGUILayout.Slider("Altezza piani", s.floorHeight, 2.5f, 5f);
            Apply(s, "Volume");
        }
        EditorGUILayout.EndFoldoutHeaderGroup();
    }

    private void DrawFacade()
    {
        foldFacade = EditorGUILayout.BeginFoldoutHeaderGroup(foldFacade, "Facciata");
        if (foldFacade)
        {
            ProceduralBuildingSpec s = recipe.spec;
            EditorGUI.BeginChangeCheck();
            s.groundFloor = (ProceduralGroundFloor)EditorGUILayout.Popup("Piano terra", (int)s.groundFloor, GroundLabels);
            EditorGUI.BeginDisabledGroup(UsesKit);
            s.bayWidth = EditorGUILayout.Slider(new GUIContent("Passo finestre", "Distanza fra gli assi delle finestre."), s.bayWidth, 1.5f, 8f);
            s.windowWidth = EditorGUILayout.Slider("Larghezza finestre", s.windowWidth, 0.4f, Mathf.Max(0.5f, s.bayWidth - 0.3f));
            s.windowHeight = EditorGUILayout.Slider("Altezza finestre", s.windowHeight, 0.4f, Mathf.Max(0.5f, s.floorHeight - 0.4f));
            s.sillHeight = EditorGUILayout.Slider("Altezza davanzale", s.sillHeight, 0f, Mathf.Max(0.1f, s.floorHeight - s.windowHeight - 0.2f));
            s.windowDepth = EditorGUILayout.Slider(new GUIContent("Rientro finestre", "Quanto il vetro è arretrato rispetto al muro."), s.windowDepth, 0.02f, 0.6f);
            EditorGUI.EndDisabledGroup();
            using (new EditorGUILayout.HorizontalScope())
            {
                s.seed = EditorGUILayout.IntField(new GUIContent("Variante", "Cambia comignoli, impianti sul tetto e piccoli dettagli."), s.seed);
                if (GUILayout.Button("Casuale", GUILayout.Width(64f))) s.seed = Random.Range(1, 99999);
            }
            Apply(s, "Facciata");
        }
        EditorGUILayout.EndFoldoutHeaderGroup();
    }

    private void DrawRoof()
    {
        foldRoof = EditorGUILayout.BeginFoldoutHeaderGroup(foldRoof, "Tetto e forma");
        if (foldRoof)
        {
            EditorGUI.BeginDisabledGroup(UsesKit);
            ProceduralBuildingSpec s = recipe.spec;
            EditorGUI.BeginChangeCheck();
            int roofIndex = Mathf.Max(0, System.Array.IndexOf(RoofValues, s.roof == ProceduralRoof.GableOrHip ? ProceduralRoof.Gable : s.roof));
            roofIndex = EditorGUILayout.Popup("Tetto", roofIndex, RoofLabels);
            s.roof = RoofValues[roofIndex];
            if (s.roof == ProceduralRoof.Flat)
            {
                EditorGUILayout.HelpBox("Tetto piano: parapetto, vano scala e impianti. Con il gradone i piani alti rientrano.", MessageType.None);
                bool setback = EditorGUILayout.Toggle("Gradone", s.setbackAboveFloors > 0);
                if (setback)
                {
                    if (s.setbackAboveFloors <= 0) s.setbackAboveFloors = Mathf.Max(1, s.floors / 2);
                    s.setbackAboveFloors = EditorGUILayout.IntSlider("  Dopo il piano", s.setbackAboveFloors, 1, Mathf.Max(1, s.floors - 1));
                    s.setbackInset = EditorGUILayout.Slider("  Rientro (m)", s.setbackInset, 0.5f, Mathf.Max(0.6f, Mathf.Min(s.width, s.depth) * 0.3f));
                }
                else s.setbackAboveFloors = 0;
            }
            else
            {
                EditorGUILayout.HelpBox("Tetto a falde: gronde, comignolo e pensilina sulla porta.", MessageType.None);
                s.annex = EditorGUILayout.Toggle(new GUIContent("Ala sul retro", "Un corpo basso a L dietro la casa."), s.annex);
            }
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(recipe, "Tetto");
                bool roofChanged = recipe.spec.roof != s.roof;
                recipe.spec = s;
                if (roofChanged) recipe.roof = ProceduralBuildingBaker.DefaultRoofFor(rules, s.roof, recipe.roof);
                MarkDirty();
            }
            EditorGUI.EndDisabledGroup();
        }
        EditorGUILayout.EndFoldoutHeaderGroup();
    }

    private void DrawMaterials()
    {
        foldMaterials = EditorGUILayout.BeginFoldoutHeaderGroup(foldMaterials, "Materiali");
        if (foldMaterials)
        {
            EditorGUI.BeginDisabledGroup(UsesKit);
            List<Material> palette = Palette();
            if (palette.Count > 0)
            {
                int current = palette.IndexOf(recipe.wall);
                var labels = new string[palette.Count];
                for (int i = 0; i < palette.Count; i++) labels[i] = palette[i].name;
                int picked = EditorGUILayout.Popup(new GUIContent("Facciata (tavolozza)"), current, labels);
                if (picked != current && picked >= 0) SetMaterial(ref recipe.wall, palette[picked]);
            }
            MaterialField("Facciata", ref recipe.wall);
            MaterialField("Vetri", ref recipe.glass);
            MaterialField("Cornici e davanzali", ref recipe.trim);
            MaterialField("Tetto", ref recipe.roof);
            MaterialField("Porta", ref recipe.door);
            if (GUILayout.Button("Materiali dalle regole"))
            {
                Undo.RecordObject(recipe, "Materiali");
                ProceduralBuildingBaker.ApplyDefaultMaterials(recipe, rules, true);
                MarkDirty();
            }
            EditorGUI.EndDisabledGroup();
        }
        EditorGUILayout.EndFoldoutHeaderGroup();
    }

    private void DrawScene()
    {
        foldScene = EditorGUILayout.BeginFoldoutHeaderGroup(foldScene, "Anteprima");
        if (foldScene)
        {
            showPerson = EditorGUILayout.Toggle(new GUIContent("Persona per la scala", "Una sagoma alta 1,8 m davanti alla porta."), showPerson);
            EditorGUI.BeginChangeCheck();
            showInScene = EditorGUILayout.Toggle(new GUIContent("Mostra nella scena", "Un'anteprima temporanea (non salvata) nella Scene View, spostabile con la maniglia."), showInScene);
            if (EditorGUI.EndChangeCheck())
            {
                if (showInScene && scenePosition == Vector3.zero) MoveGhostToView();
                if (!showInScene) DestroyGhost();
                SceneView.RepaintAll();
            }
            if (showInScene)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Porta al centro della vista")) MoveGhostToView();
                }
                EditorGUI.BeginChangeCheck();
                scenePosition = EditorGUILayout.Vector3Field("Posizione", scenePosition);
                sceneYaw = EditorGUILayout.Slider("Rotazione", sceneYaw, -180f, 180f);
                if (EditorGUI.EndChangeCheck()) SceneView.RepaintAll();
                EditorGUILayout.HelpBox("L'anteprima in scena non viene salvata e sparisce chiudendo l'editor.", MessageType.None);
            }
        }
        EditorGUILayout.EndFoldoutHeaderGroup();
    }

    private void DrawBake()
    {
        foldBake = EditorGUILayout.BeginFoldoutHeaderGroup(foldBake, "Bake del prefab");
        if (foldBake)
        {
            bakeName = EditorGUILayout.TextField("Nome", bakeName);
            using (new EditorGUILayout.HorizontalScope())
            {
                bakeFolder = EditorGUILayout.TextField("Cartella", bakeFolder);
                if (GUILayout.Button("…", GUILayout.Width(24f)))
                {
                    string picked = EditorUtility.OpenFolderPanel("Cartella dei prefab", bakeFolder, "");
                    string relative = ToProjectPath(picked);
                    if (relative != null) bakeFolder = relative;
                    else if (!string.IsNullOrEmpty(picked)) status = "La cartella deve stare dentro Assets.";
                }
            }

            string prefabPath = ProceduralBuildingBaker.PrefabPath(bakeFolder, bakeName);
            bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) != null;
            if (exists) EditorGUILayout.HelpBox("Esiste già: il bake lo aggiorna sul posto (i riferimenti restano validi).", MessageType.Info);
            if (GUILayout.Button(exists ? "Aggiorna prefab" : "Bake prefab", GUILayout.Height(28f))) BakeNow(prefabPath, exists);

            if (lastBakedPrefab != null)
            {
                EditorGUILayout.ObjectField("Ultimo bake", lastBakedPrefab, typeof(GameObject), false);
                DrawAddToZone();
            }
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.None);
        }
        EditorGUILayout.EndFoldoutHeaderGroup();
    }

    private void DrawAddToZone()
    {
        List<ZoneBuildingRule> zones = Zones();
        if (zones.Count == 0) return;
        int index = Mathf.Clamp(zoneIndex, 0, zones.Count - 1);
        ZoneBuildingRule rule = zones[index];
        using (new EditorGUILayout.HorizontalScope())
        {
            zoneIndex = EditorGUILayout.Popup("Usa nella zona", index, ZoneLabels(zones));
            using (new EditorGUI.DisabledScope(rule.zone == null || rule.zone.ContainsPrefab(lastBakedPrefab)))
            {
                if (GUILayout.Button("Aggiungi", GUILayout.Width(64f)))
                {
                    bool added = ProceduralBuildingBaker.AddToZone(lastBakedPrefab, rule.zone);
                    status = added ? "Aggiunto agli edifici di " + ZoneName(rule) + "." : "Era già fra gli edifici della zona.";
                }
            }
        }
        if (rule.prefabWeight <= 0f)
            EditorGUILayout.HelpBox("Questa zona ora usa solo edifici procedurali: per vedere i prefab in città alza " +
                                    "\"Peso prefab\" della zona in Regole edifici, poi rigenera lotti ed edifici.", MessageType.Info);
    }

    private void BakeNow(string prefabPath, bool exists)
    {
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (exists && existing != recipe.prefab &&
            !EditorUtility.DisplayDialog("Editor edifici", "Esiste già un prefab con questo nome:\n" + prefabPath + "\n\nSovrascriverlo?", "Sovrascrivi", "Annulla"))
            return;

        ProceduralBuildingBaker.BakeResult result = ProceduralBuildingBaker.Bake(recipe, bakeFolder, bakeName, out string error);
        if (result == null)
        {
            status = error;
            return;
        }
        recipe.prefab = result.prefab;
        openedAsset = result.recipe;
        lastBakedPrefab = result.prefab;
        status = "Creati " + result.prefabPath + ", la mesh e la ricetta.";
        EditorGUIUtility.PingObject(result.prefab);
    }

    private void Apply(ProceduralBuildingSpec s, string undoName)
    {
        if (!EditorGUI.EndChangeCheck()) return;
        Undo.RecordObject(recipe, undoName);
        recipe.spec = s;
        MarkDirty();
    }

    private void MaterialField(string label, ref Material field)
    {
        var value = (Material)EditorGUILayout.ObjectField(label, field, typeof(Material), false);
        if (value != field) SetMaterial(ref field, value);
    }

    private void SetMaterial(ref Material field, Material value)
    {
        Undo.RecordObject(recipe, "Materiale");
        field = value;
        MarkDirty();
    }

    private List<ZoneBuildingRule> Zones()
    {
        var result = new List<ZoneBuildingRule>();
        if (rules == null || rules.zones == null) return result;
        foreach (ZoneBuildingRule rule in rules.zones)
            if (rule != null && rule.zone != null) result.Add(rule);
        return result;
    }

    private static string ZoneName(ZoneBuildingRule rule) =>
        rule.zone == null ? "?" : !string.IsNullOrEmpty(rule.zone.displayName) ? rule.zone.displayName : rule.zone.name;

    private static string[] ZoneLabels(List<ZoneBuildingRule> zones)
    {
        var labels = new string[zones.Count];
        for (int i = 0; i < zones.Count; i++) labels[i] = ZoneName(zones[i]);
        return labels;
    }

    private List<Material> Palette()
    {
        var result = new List<Material>();
        if (rules == null) return result;
        if (rules.wallMaterials != null)
            foreach (Material m in rules.wallMaterials) if (m != null && !result.Contains(m)) result.Add(m);
        foreach (ZoneBuildingRule rule in Zones())
            if (rule.wallMaterials != null)
                foreach (Material m in rule.wallMaterials) if (m != null && !result.Contains(m)) result.Add(m);
        return result;
    }

    private static string ToProjectPath(string absolute)
    {
        if (string.IsNullOrEmpty(absolute)) return null;
        absolute = absolute.Replace('\\', '/');
        string root = Application.dataPath.Replace('\\', '/');
        if (absolute == root) return "Assets";
        return absolute.StartsWith(root + "/") ? "Assets" + absolute.Substring(root.Length) : null;
    }

    // ── Anteprima 3D ─────────────────────────────────────────────────────────────

    private void EnsureMesh()
    {
        if (!meshDirty && (mesh != null || kitBuilt)) return;
        DestroyTemp(ref mesh);
        ClearKitPreview();
        meshData = null;
        if (UsesKit) BuildKitPreview();
        if (!kitBuilt)
        {
            mesh = ProceduralBuildingBaker.BuildMesh(recipe, "Anteprima edificio", out meshMaterials, out meshData);
            mesh.hideFlags = HideFlags.HideAndDontSave;
        }
        meshDirty = false;
        if (sceneGhost != null) UpdateGhost();
    }

    /// <summary>Costruisce l'edificio col kit, ne tiene i renderer del LOD0 per l'anteprima e butta gli oggetti.</summary>
    private void BuildKitPreview()
    {
        GameObject root = ProceduralBuildingBaker.BuildKitObject(recipe, "Anteprima edificio", true, out kitHeight, out kitVertices);
        if (root == null) return;
        try
        {
            LODGroup group = root.GetComponent<LODGroup>();
            LOD[] lods = group != null ? group.GetLODs() : null;
            Renderer[] renderers = lods != null && lods.Length > 0 ? lods[0].renderers : root.GetComponentsInChildren<Renderer>();
            bool first = true;
            foreach (Renderer r in renderers)
            {
                MeshFilter mf = r != null ? r.GetComponent<MeshFilter>() : null;
                if (mf == null || mf.sharedMesh == null) continue;
                Matrix4x4 m = r.transform.localToWorldMatrix;
                kitDraws.Add(new KitDraw { mesh = mf.sharedMesh, matrix = m, materials = r.sharedMaterials });
                Bounds b = TransformBounds(mf.sharedMesh.bounds, m);
                if (first) { kitBounds = b; first = false; }
                else kitBounds.Encapsulate(b);
            }
            Transform walls = root.transform.Find(ProceduralBuildingBaker.KitWallsName);
            if (walls != null)
            {
                kitWalls = walls.GetComponent<MeshFilter>().sharedMesh;
                if (kitWalls != null) kitWalls.hideFlags = HideFlags.HideAndDontSave;
            }
            kitBuilt = kitDraws.Count > 0;
        }
        finally
        {
            DestroyImmediate(root);
        }
    }

    /// <summary>Copia del materiale con l'emissione riscalata per le luci dell'anteprima (gli altri restano quelli).</summary>
    private Material KitPreviewMaterial(Material source)
    {
        if (!source.HasProperty("_EmissiveColor") || source.GetColor("_EmissiveColor").maxColorComponent <= 1f) return source;
        if (kitPreviewMaterials.TryGetValue(source, out Material copy) && copy != null) return copy;
        copy = new Material(source) { name = source.name + " (anteprima)", hideFlags = HideFlags.HideAndDontSave };
        copy.SetColor("_EmissiveColor", source.GetColor("_EmissiveColor") * KitEmissionScale);
        kitPreviewMaterials[source] = copy;
        return copy;
    }

    private void ClearKitPreviewMaterials()
    {
        foreach (Material m in kitPreviewMaterials.Values) if (m != null) DestroyImmediate(m);
        kitPreviewMaterials.Clear();
    }

    private void ClearKitPreview()
    {
        kitDraws.Clear();
        DestroyTemp(ref kitWalls);
        kitBuilt = false;
    }

    private static Bounds TransformBounds(Bounds b, Matrix4x4 m)
    {
        Vector3 c = m.MultiplyPoint3x4(b.center);
        Vector3 e = b.extents;
        Vector3 ax = m.MultiplyVector(new Vector3(e.x, 0f, 0f)), ay = m.MultiplyVector(new Vector3(0f, e.y, 0f)), az = m.MultiplyVector(new Vector3(0f, 0f, e.z));
        var ext = new Vector3(Mathf.Abs(ax.x) + Mathf.Abs(ay.x) + Mathf.Abs(az.x),
                              Mathf.Abs(ax.y) + Mathf.Abs(ay.y) + Mathf.Abs(az.y),
                              Mathf.Abs(ax.z) + Mathf.Abs(ay.z) + Mathf.Abs(az.z));
        return new Bounds(c, ext * 2f);
    }

    private void EnsurePreviewResources()
    {
        if (preview == null)
        {
            preview = new PreviewRenderUtility();
            preview.cameraFieldOfView = 30f;
            preview.lights[0].transform.rotation = Quaternion.Euler(40f, 25f, 0f);
            preview.lights[1].transform.rotation = Quaternion.Euler(20f, 250f, 0f);
            preview.ambientColor = new Color(0.4f, 0.4f, 0.42f, 1f);
            if (PreviewLighting != null) previewLightingState = PreviewLighting.Setup(preview, Background);
        }
        if (groundMesh == null)
        {
            groundMesh = new Mesh { name = "Suolo anteprima", hideFlags = HideFlags.HideAndDontSave };
            groundMesh.SetVertices(new List<Vector3> { new Vector3(-1, 0, -1), new Vector3(-1, 0, 1), new Vector3(1, 0, 1), new Vector3(1, 0, -1) });
            groundMesh.SetNormals(new List<Vector3> { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
            groundMesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            groundMesh.RecalculateBounds();
        }
        if (personMesh == null) personMesh = Resources.GetBuiltinResource<Mesh>("New-Capsule.fbx");
        if (groundMaterial == null) groundMaterial = TempMaterial(new Color(0.55f, 0.57f, 0.55f));
        if (personMaterial == null) personMaterial = TempMaterial(new Color(0.85f, 0.25f, 0.2f));
        if (fallbackMaterial == null) fallbackMaterial = TempMaterial(new Color(0.8f, 0.8f, 0.8f));
    }

    private static Material TempMaterial(Color color)
    {
        Shader shader = Shader.Find("HDRP/Lit");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        material.color = color;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        return material;
    }

    /// <summary>Rende l'anteprima in un rettangolo; usata dalla finestra e dalle verifiche.</summary>
    public Texture RenderPreview(Rect rect)
    {
        EnsureMesh();
        EnsurePreviewResources();
        Bounds bounds = kitBuilt ? kitBounds : mesh.bounds;
        float radius = Mathf.Max(2f, bounds.extents.magnitude);
        float distance = radius / Mathf.Sin(preview.cameraFieldOfView * 0.5f * Mathf.Deg2Rad) * zoom * 1.05f;
        Quaternion orbit = Quaternion.Euler(pitch, yaw, 0f);
        Camera camera = preview.camera;
        camera.transform.position = bounds.center - orbit * Vector3.forward * distance;
        camera.transform.rotation = Quaternion.LookRotation(bounds.center - camera.transform.position, Vector3.up);
        camera.nearClipPlane = Mathf.Max(0.05f, distance - radius * 3f);
        camera.farClipPlane = distance + radius * 6f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Background;
        preview.lights[0].intensity = KeyLightIntensity;
        preview.lights[1].intensity = FillLightIntensity;

        preview.BeginPreview(rect, GUIStyle.none);
        PreviewLighting?.BeginRender(previewLightingState);
        try
        {
            QueuePreviewMeshes(bounds);
            camera.Render();
        }
        finally { PreviewLighting?.EndRender(previewLightingState); }
        return preview.EndPreview();
    }

    private void QueuePreviewMeshes(Bounds bounds)
    {
        float ground = Mathf.Max(bounds.extents.x, bounds.extents.z) * 3f + 10f;
        preview.DrawMesh(groundMesh, Matrix4x4.TRS(new Vector3(0f, -0.01f, 0f), Quaternion.identity, new Vector3(ground, 1f, ground)), groundMaterial, 0);
        if (kitBuilt)
        {
            foreach (KitDraw d in kitDraws)
                for (int i = 0; i < d.mesh.subMeshCount; i++)
                {
                    Material material = i < d.materials.Length && d.materials[i] != null ? KitPreviewMaterial(d.materials[i]) : fallbackMaterial;
                    preview.DrawMesh(d.mesh, d.matrix, material, i);
                }
        }
        else
        {
            for (int i = 0; i < mesh.subMeshCount; i++)
            {
                Material material = i < meshMaterials.Length && meshMaterials[i] != null ? meshMaterials[i] : fallbackMaterial;
                preview.DrawMesh(mesh, Matrix4x4.identity, material, i);
            }
        }
        if (showPerson && personMesh != null)
        {
            Vector3 person = new Vector3(1.2f, 0.9f, -recipe.spec.depth * 0.5f - 1.5f);
            preview.DrawMesh(personMesh, Matrix4x4.TRS(person, Quaternion.identity, new Vector3(0.5f, 0.9f, 0.5f)), personMaterial, 0);
        }
    }

    private void DrawPreview(Rect rect)
    {
        if (rect.width < 10f || rect.height < 10f) return;
        Event e = Event.current;
        int id = GUIUtility.GetControlID(FocusType.Passive);
        switch (e.GetTypeForControl(id))
        {
            case EventType.MouseDown:
                if (rect.Contains(e.mousePosition)) { GUIUtility.hotControl = id; e.Use(); }
                break;
            case EventType.MouseDrag:
                if (GUIUtility.hotControl == id)
                {
                    yaw += e.delta.x * 0.5f;
                    pitch = Mathf.Clamp(pitch + e.delta.y * 0.4f, -5f, 85f);
                    e.Use();
                    Repaint();
                }
                break;
            case EventType.MouseUp:
                if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                break;
            case EventType.ScrollWheel:
                if (rect.Contains(e.mousePosition))
                {
                    zoom = Mathf.Clamp(zoom * (1f + e.delta.y * 0.04f), 0.15f, 4f);
                    e.Use();
                    Repaint();
                }
                break;
            case EventType.Repaint:
                Texture texture = RenderPreview(rect);
                GUI.DrawTexture(rect, texture, ScaleMode.StretchToFill, false);
                DrawInfo(rect);
                break;
        }
    }

    private void DrawInfo(Rect rect)
    {
        if (meshData == null && !kitBuilt) return;
        ProceduralBuildingSpec s = recipe.spec;
        float height = kitBuilt ? kitHeight : meshData.height;
        int vertices = kitBuilt ? kitVertices : meshData.vertices.Count;
        string text = s.width.ToString("0.#") + " × " + s.depth.ToString("0.#") + " m   ·   " + s.floors + (s.floors == 1 ? " piano" : " piani") +
                      "   ·   altezza " + height.ToString("0.#") + " m   ·   " + (vertices / 1000f).ToString("0.#") + "k vertici" +
                      (kitBuilt ? "   ·   kit " + recipe.facadeKit.name : "");
        var style = new GUIStyle(EditorStyles.whiteLabel) { alignment = TextAnchor.UpperLeft };
        var box = new Rect(rect.x + 8f, rect.y + 6f, rect.width - 16f, 18f);
        EditorGUI.DropShadowLabel(box, text, style);
        EditorGUI.DropShadowLabel(new Rect(rect.x + 8f, rect.yMax - 22f, rect.width - 16f, 18f),
                                  "Trascina per ruotare · rotella per lo zoom", EditorStyles.whiteMiniLabel);
    }

    // ── Anteprima nella scena ─────────────────────────────────────────────────────

    private void MoveGhostToView()
    {
        SceneView view = SceneView.lastActiveSceneView;
        if (view == null) return;
        Vector3 pivot = view.pivot;
        if (Physics.Raycast(pivot + Vector3.up * 500f, Vector3.down, out RaycastHit hit, 2000f)) pivot.y = hit.point.y;
        scenePosition = pivot;
        SceneView.RepaintAll();
    }

    private void OnSceneGUI(SceneView view)
    {
        if (!showInScene)
        {
            DestroyGhost();
            return;
        }
        EnsureMesh();
        if (sceneGhost == null) CreateGhost();
        Quaternion rotation = Quaternion.Euler(0f, sceneYaw, 0f);

        EditorGUI.BeginChangeCheck();
        Vector3 moved = Handles.PositionHandle(scenePosition, rotation);
        if (EditorGUI.EndChangeCheck())
        {
            scenePosition = moved;
            Repaint();
        }
        sceneGhost.transform.SetPositionAndRotation(scenePosition, rotation);
        Handles.color = new Color(1f, 0.8f, 0.2f, 0.9f);
        Vector3 front = scenePosition + rotation * new Vector3(0f, 0.2f, -recipe.spec.depth * 0.5f);
        Handles.ArrowHandleCap(0, front, rotation * Quaternion.LookRotation(Vector3.back), 3f, EventType.Repaint);
        Handles.Label(front + Vector3.up * 1.5f, "Fronte su strada");
    }

    private void CreateGhost()
    {
        if (kitBuilt)
        {
            sceneGhost = ProceduralBuildingBaker.BuildKitObject(recipe, "Anteprima Editor edifici", true, out _, out _);
            ghostIsKit = sceneGhost != null;
            if (sceneGhost != null) return;
        }
        sceneGhost = new GameObject("Anteprima Editor edifici") { hideFlags = HideFlags.HideAndDontSave };
        sceneGhost.AddComponent<MeshFilter>();
        sceneGhost.AddComponent<MeshRenderer>();
        ghostIsKit = false;
        if (!kitBuilt) UpdateGhost();
    }

    private void UpdateGhost()
    {
        if (sceneGhost == null) return;
        if (kitBuilt || ghostIsKit)
        {
            // l'edificio del kit non si aggiorna sul posto: si ricostruisce
            Vector3 position = sceneGhost.transform.position;
            Quaternion rotation = sceneGhost.transform.rotation;
            DestroyGhost();
            CreateGhost();
            if (sceneGhost != null) sceneGhost.transform.SetPositionAndRotation(position, rotation);
            return;
        }
        sceneGhost.GetComponent<MeshFilter>().sharedMesh = mesh;
        var materials = new Material[meshMaterials.Length];
        for (int i = 0; i < materials.Length; i++)
        {
            if (meshMaterials[i] == null) EnsurePreviewResources();
            materials[i] = meshMaterials[i] != null ? meshMaterials[i] : fallbackMaterial;
        }
        sceneGhost.GetComponent<MeshRenderer>().sharedMaterials = materials;
    }

    private void DestroyGhost()
    {
        if (sceneGhost != null)
        {
            if (ghostIsKit)
            {
                Transform walls = sceneGhost.transform.Find(ProceduralBuildingBaker.KitWallsName);
                Mesh wallMesh = walls != null ? walls.GetComponent<MeshFilter>().sharedMesh : null;
                if (wallMesh != null) DestroyImmediate(wallMesh);
            }
            DestroyImmediate(sceneGhost);
        }
        sceneGhost = null;
        ghostIsKit = false;
    }
}
}
