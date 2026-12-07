using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Editor.Roads;
using BSCCityBuilder.Editor.Roads.GeNa;
using BSCCityBuilder.Editor.Tools;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Pagina Motore strade della tavolozza: scelta del motore (City Builder o GeNa) e le opzioni GeNa che
/// contano, in schede. Un'opzione vale per tutti i tipi di strada: modifica insieme il valore generale e
/// quello di ogni tipo; se i tipi hanno valori diversi il campo lo mostra (valore misto).
/// </summary>
public sealed partial class CityStylePaletteWindow
{
    private bool engineAdvanced;

    private string EngineBadge()
    {
        CityRoadMeshStyle meshes = style.roadMeshes;
        if (meshes == null || !meshes.defined) return "?";
        return meshes.engineId == GeNaRoadMeshGenerationEngine.EngineId ? "GeNa" : "City Builder";
    }

    private void DrawEnginePage()
    {
        CityRoadMeshStyle meshes = style.roadMeshes ??= new CityRoadMeshStyle();
        if (!meshes.defined)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.HelpBox("Questo stile è stato creato prima delle impostazioni del motore: le riceverà dalla prima città " +
                                    "che lo usa. Puoi anche sceglierle adesso.", MessageType.Info);
        }

        ZoningCard("Motore", DrawEngineChoice);
        bool gena = meshes.defined && meshes.engineId == GeNaRoadMeshGenerationEngine.EngineId;
        if (gena)
        {
            GeNaRoadMeshSettings settings = meshes.geNa ??= new GeNaRoadMeshSettings();
            float width = position.width - SidebarWidth - 36f;
            bool twoColumns = width > 620f;
            float column = twoColumns ? (width - 8f) * 0.5f : width;
            CardRow(twoColumns, column, ("Aspetto", () => DrawLookCard(settings)), ("Marciapiedi e segnaletica", () => DrawDetailsCard(settings)));
            CardRow(twoColumns, column, ("Terreno", () => DrawTerrainCard(settings)), ("Tipi di strada", () => DrawMappingsCard(settings)));
            engineAdvanced = EditorGUILayout.Foldout(engineAdvanced, "Avanzate", true);
            if (engineAdvanced) ZoningCard("Avanzate", () => DrawAdvancedCard(settings));
        }
        DrawRebuildRoads();
    }

    private void DrawEngineChoice()
    {
        CityRoadMeshStyle meshes = style.roadMeshes;
        bool available = GeNaRoadMeshGenerationEngine.IsAvailable;
        bool gena = meshes.defined && meshes.engineId == GeNaRoadMeshGenerationEngine.EngineId;
        bool builder = meshes.defined && !gena;

        EditorGUILayout.BeginHorizontal();
        if (EngineButton("City Builder", "Carreggiate, incroci e rotonde costruiti dal City Builder con i materiali dei tipi di strada.", builder))
            SetEngine(CityRoadMeshStyle.DefaultEngineId);
        using (new EditorGUI.DisabledScope(!available))
        {
            if (EngineButton("GeNa", available
                    ? "Carreggiate e incroci costruiti da GeNa Pro con i profili GeNa; marciapiedi e suolo dal City Builder."
                    : "GeNa Pro non è nel progetto.", gena))
                SetEngine(GeNaRoadMeshGenerationEngine.EngineId);
        }
        GUILayout.FlexibleSpace();
        EditorGUILayout.EndHorizontal();

        if (!meshes.defined) Sentence("Nessun motore scelto per questo stile.");
        else if (gena)
            Sentence("GeNa costruisce l'asfalto con i profili GeNa (categoria Strade); il City Builder aggiunge marciapiedi, " +
                     "segnaletica, incroci tra tipi diversi e suolo degli isolati.");
        else
            Sentence("Il City Builder costruisce tutto: carreggiate, incroci, rotonde, marciapiedi e segnaletica, con i " +
                     "materiali della categoria Strade.");
        if (!available && !gena) Sentence("GeNa Pro non è nel progetto: è disponibile solo il motore City Builder.");
    }

    private static bool EngineButton(string label, string tooltip, bool selected)
    {
        Color previous = GUI.backgroundColor;
        if (selected) GUI.backgroundColor = new Color(0.45f, 0.7f, 1f);
        bool clicked = GUILayout.Toggle(selected, new GUIContent(label, tooltip), "Button", GUILayout.Width(140), GUILayout.Height(30)) && !selected;
        GUI.backgroundColor = previous;
        return clicked;
    }

    private void SetEngine(string engineId)
    {
        RecordStyle("Motore strade");
        style.roadMeshes.engineId = engineId;
        style.roadMeshes.defined = true;
        SaveStyle();
    }

    // ── Schede GeNa ──────────────────────────────────────────────────────────

    private void DrawLookCard(GeNaRoadMeshSettings settings)
    {
        SharedToggle(settings, "castShadows", "Proietta ombre", "Le strade proiettano ombre (di solito inutile e costoso).");
        SharedToggle(settings, "receiveShadows", "Riceve ombre", "Edifici e alberi fanno ombra sull'asfalto.");
        SharedToggle(settings, "addCollider", "Collider", "Le strade sono calpestabili da auto e personaggi.");
        if (SharedToggle(settings, "smoothSpline", "Curve morbide", "Raccorda gli angoli dove si incontrano due strade; i tratti restano dritti."))
            SharedSlider(settings, "smoothStrength", "Morbidezza", "Ampiezza del raccordo agli angoli: 1 = mezza carreggiata.", 0f, 1f);
        SharedSlider(settings, "intersectionSize", "Ampiezza incroci", "Dimensione degli incroci GeNa.", 0.8f, 1.2f);
        Sentence(LookSentence(settings));
    }

    private static string LookSentence(GeNaRoadMeshSettings s)
    {
        var parts = new List<string>();
        parts.Add(s.receiveShadows ? "ricevono le ombre" : "non ricevono ombre");
        if (s.castShadows) parts.Add("ne proiettano");
        parts.Add(s.addCollider ? "hanno il collider" : "senza collider");
        parts.Add(s.smoothSpline ? $"curve morbide ({s.smoothStrength:P0})" : "curve come disegnate");
        return "Le strade " + string.Join(", ", parts) + ".";
    }

    private void DrawDetailsCard(GeNaRoadMeshSettings settings)
    {
        EditorGUI.BeginChangeCheck();
        bool sidewalks = EditorGUILayout.Toggle(new GUIContent("Marciapiedi e cordoli",
            "GeNa costruisce solo la carreggiata: il City Builder aggiunge marciapiedi e cordoli dei tipi di strada."), settings.generateSidewalks);
        bool markings = EditorGUILayout.Toggle(new GUIContent("Segnaletica extra",
            "Corsie e strisce pedonali del City Builder. Di solito il profilo GeNa ha già la sua."), settings.generateMarkings);
        float overlap = settings.sidewalkOverlap;
        using (new EditorGUI.DisabledScope(!sidewalks))
            overlap = EditorGUILayout.Slider(new GUIContent("Asfalto sotto (m)",
                "Quanto la carreggiata GeNa si allarga sotto il marciapiede: nasconde il bordo della texture GeNa."), overlap, 0f, 1.5f);
        if (EditorGUI.EndChangeCheck())
        {
            RecordStyle("Marciapiedi GeNa");
            settings.generateSidewalks = sidewalks;
            settings.generateMarkings = markings;
            settings.sidewalkOverlap = overlap;
        }
        Sentence(settings.generateSidewalks
            ? $"Marciapiedi e cordoli dal City Builder; l'asfalto passa {settings.sidewalkOverlap:0.##} m sotto il cordolo." +
              (settings.generateMarkings ? " Segnaletica del City Builder sopra quella di GeNa." : " Segnaletica dal profilo GeNa.")
            : "Solo la carreggiata GeNa, senza marciapiedi.");
    }

    private void DrawTerrainCard(GeNaRoadMeshSettings settings)
    {
        if (!SharedToggle(settings, "conformToGround", "Segue il terreno", "La strada si adagia sul terreno sotto di lei."))
            SharedSlider(settings, "groundAttractDistance", "Aggancio al terreno (m)", "Entro questa distanza la strada si aggancia al terreno.", 0f, 20f);
        if (SharedToggle(settings, "attachCarveExtension", "Scava il terreno", "Abbassa il Terrain sotto la strada (estensione Carve di GeNa)."))
            SharedFloat(settings, "carveShoulder", "Margine scavo (m)", "Spalla del terreno ai lati della strada.");
        SharedToggle(settings, "attachClearTreesExtension", "Togli alberi", "Rimuove gli alberi del Terrain sotto la strada.");
        SharedToggle(settings, "attachClearDetailsExtension", "Togli erba e dettagli", "Rimuove i dettagli del Terrain sotto la strada.");
        SharedToggle(settings, "attachClearCollidersExtension", "Togli collider", "Rimuove gli oggetti con collider sotto la strada.");
        if (SharedToggle(settings, "attachTerrainTextureExtension", "Dipingi il terreno", "Dipinge una texture del Terrain lungo la strada."))
            SharedInt(settings, "terrainTexturePrototypeIndex", "Texture del Terrain", "Indice del layer del Terrain da usare.");
        Sentence(settings.conformToGround ? "Le strade seguono il terreno." :
            settings.groundAttractDistance > 0.01f ? $"Le strade restano alla quota disegnata, agganciandosi al terreno entro {settings.groundAttractDistance:0.#} m."
                                                     : "Le strade restano alla quota disegnata.");
    }

    private void DrawMappingsCard(GeNaRoadMeshSettings settings)
    {
        int shown = 0;
        foreach (RoadProfile road in style.RoadProfiles)
        {
            if (road == null) continue;
            shown++;
            GeNaRoadProfileMapping mapping = settings.profileMappings?.Find(m => m != null && m.cityRoadProfile == road);
            Object profile = mapping != null && mapping.geNaRoadProfile != null ? mapping.geNaRoadProfile : settings.roadProfile;
            int different = mapping != null ? DifferentFields(settings, mapping).Count : 0;
            EditorGUILayout.BeginHorizontal();
            Rect swatch = GUILayoutUtility.GetRect(12f, 16f, GUILayout.Width(12f));
            EditorGUI.DrawRect(new Rect(swatch.x, swatch.y + 3f, 10f, 10f), road.debugColor);
            GUILayout.Label(road.GetDisplayName(), GUILayout.Width(110));
            GUILayout.Label(new GUIContent(profile != null ? profile.name : "profilo GeNa predefinito",
                    mapping != null && mapping.geNaRoadProfile != null ? "Profilo di questo tipo di strada" : "Profilo predefinito dello stile"),
                mapping != null && mapping.geNaRoadProfile != null ? EditorStyles.label : EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
            if (different > 0 && GUILayout.Button(new GUIContent($"{different} diversi",
                    "Opzioni diverse da quelle generali: " + string.Join(", ", DifferentFields(settings, mapping)) +
                    ". Clic per riportarle a quelle generali (il profilo GeNa resta)."), EditorStyles.miniButton, GUILayout.Width(70)))
            {
                RecordStyle("Uniforma tipo di strada");
                foreach (string field in DifferentFields(settings, mapping)) CopyField(settings, mapping, field);
                SaveStyle();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
        }
        if (shown == 0) Sentence("Lo stile non ha tipi di strada.");
        else Sentence("I profili GeNa si scelgono nella categoria Strade. Le opzioni di questa pagina valgono per tutti i tipi.");
        if (GUILayout.Button("Apri la categoria Strade", EditorStyles.miniButton, GUILayout.Width(150)))
        {
            category = Category.Roads;
            selectedKey = null;
        }
    }

    private void DrawAdvancedCard(GeNaRoadMeshSettings settings)
    {
        if (SharedToggle(settings, "overrideRoadWidth", "Larghezza fissa", "Ignora la larghezza dei tipi di strada e usa questa."))
            SharedFloat(settings, "roadWidth", "Larghezza (m)", "Larghezza della carreggiata GeNa.");
        SharedToggle(settings, "levelIntersectionTangents", "Incroci in piano", "Livella le tangenti agli incroci.");
        SharedToggle(settings, "useSlopedCrossSection", "Sezione inclinata", "La sezione segue la pendenza trasversale.");
        SharedToggle(settings, "raycastTerrainOnly", "Solo Terrain", "Per agganciarsi al terreno considera solo i Terrain, non le altre mesh.");
        SharedToggle(settings, "splitAtTerrains", "Dividi tra Terrain", "Spezza la strada ai bordi dei Terrain.");
        EditorGUILayout.Space(2);
        engineAllSettings = EditorGUILayout.Foldout(engineAllSettings, new GUIContent("Tutte le impostazioni GeNa",
            "Ogni opzione del motore GeNa, anche per singolo tipo di strada"), true);
        if (!engineAllSettings) return;
        CityManager city = null;
        foreach (CityManager manager in Object.FindObjectsByType<CityManager>(FindObjectsInactive.Exclude))
            if (manager != null && manager.GetStyle() == style && !manager.GetOverrideStyleRoadMeshes()) { city = manager; break; }
        if (city == null)
        {
            Sentence("Per vederle apri una scena con una città che usa questo stile (senza impostazioni proprie).");
            return;
        }
        var ui = CityRoadMeshEngineRegistry.Create(GeNaRoadMeshGenerationEngine.EngineId) as IRoadMeshGenerationEngineEditorUI;
        if (ui == null) return;
        EditorGUI.indentLevel++;
        ui.DrawSettings(city);
        EditorGUI.indentLevel--;
    }

    private bool engineAllSettings;

    // ── Valori condivisi tra generale e tipi di strada ───────────────────────

    private static readonly Dictionary<string, (FieldInfo general, FieldInfo perType)> SharedFieldCache =
        new Dictionary<string, (FieldInfo, FieldInfo)>();

    private static (FieldInfo general, FieldInfo perType) Fields(string name)
    {
        if (!SharedFieldCache.TryGetValue(name, out var pair))
        {
            pair = (typeof(GeNaRoadMeshSettings).GetField(name), typeof(GeNaRoadProfileMapping).GetField(name));
            SharedFieldCache[name] = pair;
        }
        return pair;
    }

    private static readonly string[] SharedFieldNames =
    {
        "castShadows", "receiveShadows", "addCollider", "smoothSpline", "smoothStrength", "intersectionSize",
        "conformToGround", "groundAttractDistance", "attachCarveExtension", "carveShoulder", "attachClearTreesExtension",
        "attachClearDetailsExtension", "attachClearCollidersExtension", "attachTerrainTextureExtension",
        "terrainTexturePrototypeIndex", "overrideRoadWidth", "roadWidth", "levelIntersectionTangents",
        "useSlopedCrossSection", "raycastTerrainOnly", "splitAtTerrains"
    };

    private static List<string> DifferentFields(GeNaRoadMeshSettings settings, GeNaRoadProfileMapping mapping)
    {
        var names = new List<string>();
        foreach (string name in SharedFieldNames)
        {
            var (general, perType) = Fields(name);
            if (general == null || perType == null) continue;
            if (!Equals(general.GetValue(settings), perType.GetValue(mapping))) names.Add(name);
        }
        return names;
    }

    private static void CopyField(GeNaRoadMeshSettings settings, GeNaRoadProfileMapping mapping, string name)
    {
        var (general, perType) = Fields(name);
        if (general != null && perType != null) perType.SetValue(mapping, general.GetValue(settings));
    }

    private T Shared<T>(GeNaRoadMeshSettings settings, string name, Func<T, T> draw)
    {
        var (general, perType) = Fields(name);
        T value = (T)general.GetValue(settings);
        bool mixed = false;
        if (perType != null && settings.profileMappings != null)
            foreach (GeNaRoadProfileMapping mapping in settings.profileMappings)
                if (mapping != null && !Equals(perType.GetValue(mapping), value)) mixed = true;

        EditorGUI.showMixedValue = mixed;
        EditorGUI.BeginChangeCheck();
        T next = draw(value);
        bool changed = EditorGUI.EndChangeCheck();
        EditorGUI.showMixedValue = false;
        if (!changed) return value;

        RecordStyle("Motore strade");
        general.SetValue(settings, next);
        if (perType != null && settings.profileMappings != null)
            foreach (GeNaRoadProfileMapping mapping in settings.profileMappings)
                if (mapping != null) perType.SetValue(mapping, next);
        EditorUtility.SetDirty(style);
        return next;
    }

    private bool SharedToggle(GeNaRoadMeshSettings settings, string name, string label, string tooltip) =>
        Shared<bool>(settings, name, v => EditorGUILayout.Toggle(new GUIContent(label, tooltip), v));

    private float SharedSlider(GeNaRoadMeshSettings settings, string name, string label, string tooltip, float min, float max) =>
        Shared<float>(settings, name, v => EditorGUILayout.Slider(new GUIContent(label, tooltip), v, min, max));

    private float SharedFloat(GeNaRoadMeshSettings settings, string name, string label, string tooltip) =>
        Shared<float>(settings, name, v => Mathf.Max(0f, EditorGUILayout.FloatField(new GUIContent(label, tooltip), v)));

    private int SharedInt(GeNaRoadMeshSettings settings, string name, string label, string tooltip) =>
        Shared<int>(settings, name, v => Mathf.Max(0, EditorGUILayout.IntField(new GUIContent(label, tooltip), v)));

    // ── Città ────────────────────────────────────────────────────────────────

    private void DrawRebuildRoads()
    {
        var cities = new List<CityManager>();
        foreach (CityManager manager in Object.FindObjectsByType<CityManager>(FindObjectsInactive.Exclude))
            if (manager != null && manager.GetStyle() == style) cities.Add(manager);
        EditorGUILayout.Space(8);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        if (cities.Count == 0)
            EditorGUILayout.LabelField("Nessuna città aperta usa questo stile: le impostazioni valgono rigenerando le strade.",
                EditorStyles.wordWrappedMiniLabel);
        foreach (CityManager manager in cities)
        {
            EditorGUILayout.BeginHorizontal();
            string note = manager.GetOverrideStyleRoadMeshes()
                ? $"'{manager.name}' usa impostazioni proprie (finestra completa): questa pagina non la cambia."
                : $"'{manager.name}' usa queste impostazioni: si vedono rigenerando le strade.";
            EditorGUILayout.LabelField(note, EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(manager.GetOverrideStyleRoadMeshes()))
            {
                if (GUILayout.Button(new GUIContent("Rigenera le strade", "Esegue solo la fase Strade (con marciapiedi e suolo degli isolati)"),
                        GUILayout.Width(130)))
                {
                    CityBuildRunner.Report report = CityBuildRunner.Run(manager, CityBuildStage.RoadMeshes);
                    Debug.Log("[CityBuilder] " + string.Join(" — ", report.lines) +
                              (report.warnings.Count > 0 ? " — " + string.Join(" — ", report.warnings) : string.Empty), manager);
                    SceneView.RepaintAll();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.EndHorizontal();
        }
        EditorGUILayout.EndVertical();
    }
}
}
