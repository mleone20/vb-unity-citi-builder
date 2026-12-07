using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Roads;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Categoria Parchi della tavolozza, varianti: un gruppo per ogni layout (con i suoi oggetti al centro), uno per
/// ogni modulo (prefab tuoi: area giochi, giardino…) e uno per i parchi interi fatti a mano.
/// </summary>
public sealed partial class CityStylePaletteWindow
{
    private static readonly string[] PathLayoutLabels =
        { "Nessuno (prato libero)", "A croce", "Diagonali", "A stella", "Ad anello", "Viale unico" };

    private void AddParkLayoutSlots(List<Slot> list, OpenSpaceSet set, OpenSpaceStyle openStyle, string section)
    {
        foreach (OpenSpaceLayout layout in openStyle.layouts)
        {
            if (layout == null) continue;
            list.Add(LayoutSlot(set, openStyle, layout, section));
            foreach (OpenSpaceModule module in layout.modules)
                if (module != null) list.Add(ModuleSlot(set, openStyle, layout, module, section));
            list.Add(WholeParkSlot(set, openStyle, layout, section));
        }
    }

    /// <summary>"Al centro" dello stile; senza varianti offre di crearle.</summary>
    private Slot CenterSlot(OpenSpaceSet set, OpenSpaceStyle openStyle, string section)
    {
        Slot slot = ListSlot(set, openStyle.centerpieces, openStyle.layouts.Count > 0 ? "Al centro (comune)" : "Al centro",
            openStyle.layouts.Count > 0
                ? "Oggetti al centro per i layout che non hanno i loro."
                : "Fontane o statue al centro, con una piazza attorno (solo aree grandi).", section, openStyle.enabled);
        System.Action baseSettings = slot.drawSettings;
        slot.drawSettings = () =>
        {
            baseSettings();
            if (openStyle.layouts.Count > 0) return;
            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField("Tutti i parchi di questo stile hanno lo stesso disegno. Con le varianti ogni parco " +
                                       "sceglie un layout (vialetti, centro, moduli tuoi, parchi fatti a mano).", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button(new GUIContent("Crea varianti di parco", "Aggiunge quattro layout di partenza: Classico, Prato libero, " +
                                                                           "Passeggiata ad anello e Viale. Poi aggiungi i tuoi moduli e parchi.")))
            {
                Undo.RecordObject(set, "Varianti di parco");
                AddStarterLayouts(openStyle);
                EditorUtility.SetDirty(set);
                GUIUtility.ExitGUI();
            }
        };
        return slot;
    }

    /// <summary>Layout di partenza: il disegno attuale dello stile più tre alternative.</summary>
    internal static void AddStarterLayouts(OpenSpaceStyle openStyle)
    {
        OpenSpacePathLayout current = openStyle.pathLayout == OpenSpacePathLayout.None ? OpenSpacePathLayout.Cross : openStyle.pathLayout;
        openStyle.layouts.Add(new OpenSpaceLayout { name = "Classico", weight = 2f, pathLayout = current, centerpieceChance = 1f });
        openStyle.layouts.Add(new OpenSpaceLayout
        {
            name = "Prato libero", weight = 1f, pathLayout = OpenSpacePathLayout.None, centerpieceChance = 0f, scatterDensity = 0.6f
        });
        openStyle.layouts.Add(new OpenSpaceLayout
        {
            name = "Passeggiata ad anello", weight = 1.5f, minArea = 3000f, pathLayout = OpenSpacePathLayout.Ring,
            centerpieceChance = 0.4f, scatterDensity = 1.2f
        });
        openStyle.layouts.Add(new OpenSpaceLayout
        {
            name = "Viale", weight = 1f, pathLayout = OpenSpacePathLayout.Single, centerpieceChance = 0f, border = false
        });
    }

    private Slot LayoutSlot(OpenSpaceSet set, OpenSpaceStyle openStyle, OpenSpaceLayout layout, string section)
    {
        return new Slot
        {
            category = Category.Parks,
            section = section,
            title = "Layout: " + layout.name,
            key = layout,
            owner = set,
            enabled = layout.enabled && openStyle.enabled,
            get = () => Objects(layout.centerpieces),
            set = prefabs => { layout.centerpieces.Clear(); layout.centerpieces.AddRange(GameObjects(prefabs)); },
            drawSettings = () => DrawLayoutSettings(set, openStyle, layout),
            remove = () =>
            {
                Undo.RecordObject(set, "Togli layout");
                openStyle.layouts.Remove(layout);
                EditorUtility.SetDirty(set);
            },
            removeLabel = "Toglie questa variante di parco"
        };
    }

    private void DrawLayoutSettings(OpenSpaceSet set, OpenSpaceStyle openStyle, OpenSpaceLayout layout)
    {
        EditorGUILayout.LabelField("I prefab di questo gruppo vanno al centro (vuoto = quelli comuni dello stile).",
            EditorStyles.wordWrappedMiniLabel);
        float total = 0f;
        foreach (OpenSpaceLayout other in openStyle.layouts) if (other != null && other.enabled) total += other.weight;
        EditorGUI.BeginChangeCheck();
        bool enabled = EditorGUILayout.Toggle("Attivo", layout.enabled);
        string name = EditorGUILayout.DelayedTextField("Nome", layout.name);
        float weight = EditorGUILayout.Slider(new GUIContent("Frequenza", "Peso rispetto agli altri layout dello stile."), layout.weight, 0f, 5f);
        if (total > 0f && layout.enabled)
            EditorGUILayout.LabelField($"   circa {layout.weight / total:P0} dei parchi", EditorStyles.miniLabel);
        float minArea = EditorGUILayout.FloatField(new GUIContent("Area minima (m²)", "Sotto questa area il layout non viene scelto."), layout.minArea);
        int path = EditorGUILayout.Popup("Vialetti", (int)layout.pathLayout, PathLayoutLabels);
        float center = EditorGUILayout.Slider(new GUIContent("Oggetto al centro", "Probabilità di fontana/statua con piazza (0 = prato libero)."),
            layout.centerpieceChance, 0f, 1f);
        bool border = EditorGUILayout.Toggle(new GUIContent("Siepi sul bordo", "Usa i prefab 'Bordo' dello stile."), layout.border);
        float density = EditorGUILayout.Slider(new GUIContent("Densità oggetti", "Moltiplica gli oggetti sparsi dello stile."), layout.scatterDensity, 0f, 3f);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(set, "Layout del parco");
            layout.enabled = enabled;
            layout.name = name;
            layout.weight = Mathf.Max(0f, weight);
            layout.minArea = Mathf.Max(0f, minArea);
            layout.pathLayout = (OpenSpacePathLayout)path;
            layout.centerpieceChance = center;
            layout.border = border;
            layout.scatterDensity = density;
            EditorUtility.SetDirty(set);
        }

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("+ Modulo", "Un gruppo di prefab tuoi (area giochi, giardino, chiosco…) da sistemare nel parco."),
                EditorStyles.miniButtonLeft))
        {
            Undo.RecordObject(set, "Aggiungi modulo");
            layout.modules.Add(new OpenSpaceModule { name = "Modulo " + (layout.modules.Count + 1) });
            EditorUtility.SetDirty(set);
            GUIUtility.ExitGUI();
        }
        if (GUILayout.Button(new GUIContent("Duplica layout", "Copia questo layout per farne una variante."), EditorStyles.miniButtonMid))
        {
            Undo.RecordObject(set, "Duplica layout");
            OpenSpaceLayout copy = JsonUtility.FromJson<OpenSpaceLayout>(JsonUtility.ToJson(layout));
            copy.name = layout.name + " (copia)";
            openStyle.layouts.Insert(openStyle.layouts.IndexOf(layout) + 1, copy);
            EditorUtility.SetDirty(set);
            GUIUtility.ExitGUI();
        }
        if (GUILayout.Button(new GUIContent("+ Layout vuoto", "Un nuovo layout: prato libero, nessun modulo."), EditorStyles.miniButtonRight))
        {
            Undo.RecordObject(set, "Aggiungi layout");
            openStyle.layouts.Add(new OpenSpaceLayout { name = "Layout " + (openStyle.layouts.Count + 1), pathLayout = OpenSpacePathLayout.None, centerpieceChance = 0f });
            EditorUtility.SetDirty(set);
            GUIUtility.ExitGUI();
        }
        EditorGUILayout.EndHorizontal();
    }

    private Slot ModuleSlot(OpenSpaceSet set, OpenSpaceStyle openStyle, OpenSpaceLayout layout, OpenSpaceModule module, string section)
    {
        return new Slot
        {
            category = Category.Parks,
            section = section,
            title = layout.name + " › " + module.name,
            key = module,
            owner = set,
            enabled = module.enabled && layout.enabled && openStyle.enabled,
            get = () => Objects(module.prefabs),
            set = prefabs => module.prefabs = GameObjects(prefabs),
            drawSettings = () =>
            {
                EditorGUILayout.LabelField("Prefab tuoi messi interi nel parco, dove entrano, girati verso il vialetto più vicino. " +
                                           "Tra più prefab ne viene scelto uno a caso.", EditorStyles.wordWrappedMiniLabel);
                EditorGUI.BeginChangeCheck();
                bool enabled = EditorGUILayout.Toggle("Attivo", module.enabled);
                string name = EditorGUILayout.DelayedTextField("Nome", module.name);
                PrefabForward forward = ForwardPopup("Il davanti è verso", module.forward);
                EditorGUILayout.BeginHorizontal();
                int min = EditorGUILayout.IntField(new GUIContent("Quanti (min, max)"), module.minCount);
                int max = EditorGUILayout.IntField(module.maxCount, GUILayout.Width(40));
                EditorGUILayout.EndHorizontal();
                float probability = EditorGUILayout.Slider(new GUIContent("Probabilità", "Che il modulo compaia in un parco con questo layout."), module.probability, 0f, 1f);
                float minArea = EditorGUILayout.FloatField(new GUIContent("Area minima (m²)"), module.minArea);
                float margin = EditorGUILayout.Slider(new GUIContent("Spazio attorno (m)"), module.margin, 0f, 10f);
                Vector2 footprint = EditorGUILayout.Vector2Field(new GUIContent("Ingombro (m)", "X e Z del prefab. 0 = calcolato dalle mesh."), module.footprint);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(set, "Modulo del parco");
                    module.enabled = enabled;
                    module.name = name;
                    module.forward = forward;
                    module.minCount = Mathf.Max(0, min);
                    module.maxCount = Mathf.Max(module.minCount, max);
                    module.probability = probability;
                    module.minArea = Mathf.Max(0f, minArea);
                    module.margin = margin;
                    module.footprint = Vector2.Max(Vector2.zero, footprint);
                    EditorUtility.SetDirty(set);
                }
                DrawFootprints(module.prefabs);
            },
            remove = () =>
            {
                Undo.RecordObject(set, "Togli modulo");
                layout.modules.Remove(module);
                EditorUtility.SetDirty(set);
            },
            removeLabel = "Toglie il modulo dal layout"
        };
    }

    private Slot WholeParkSlot(OpenSpaceSet set, OpenSpaceStyle openStyle, OpenSpaceLayout layout, string section)
    {
        return new Slot
        {
            category = Category.Parks,
            section = section,
            title = layout.name + " › Parco intero",
            key = layout.wholeParks,
            owner = set,
            enabled = layout.enabled && openStyle.enabled,
            get = () => Objects(layout.wholeParks),
            set = prefabs => { layout.wholeParks.Clear(); layout.wholeParks.AddRange(GameObjects(prefabs)); },
            drawSettings = () =>
            {
                EditorGUILayout.LabelField("Parchi completi fatti a mano: quando il layout viene scelto, uno di questi va al centro " +
                                           "dell'area (girato per entrare) al posto di vialetti, centro e moduli. Se non entra, " +
                                           "il parco usa un altro layout: lo Studio dice quale e perché.", EditorStyles.wordWrappedMiniLabel);
                EditorGUI.BeginChangeCheck();
                bool scatter = EditorGUILayout.Toggle(new GUIContent("Oggetti sparsi attorno", "Aggiunge alberi e arredo dello stile attorno al parco fatto a mano."),
                    layout.wholeParkScatter);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(set, "Parco intero");
                    layout.wholeParkScatter = scatter;
                    EditorUtility.SetDirty(set);
                }
                DrawFootprints(layout.wholeParks);
            }
        };
    }

    private static void DrawFootprints(List<GameObject> prefabs)
    {
        foreach (GameObject prefab in prefabs)
        {
            if (prefab == null) continue;
            Rect rect = OpenSpaceHost.PrefabFootprint(prefab);
            EditorGUILayout.LabelField("   " + prefab.name + ": " + (rect.width > 0.01f
                ? $"{rect.width:0.#} × {rect.height:0.#} m"
                : "nessuna mesh, scrivi l'ingombro"), EditorStyles.miniLabel);
        }
    }
}
}
