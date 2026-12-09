using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Components;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Tools;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Tavolozza dello stile: i prefab dello stile divisi per categoria (Edifici, Arredo, Parchi, Traffico)
/// e per gruppo (una zona, una regola di arredo...), mostrati come miniature. Si riempie trascinando
/// prefab o cartelle dalla finestra Project; le miniature si spostano tra i gruppi trascinandole.
/// </summary>
public sealed partial class CityStylePaletteWindow : EditorWindow
{
    internal enum Category { Buildings, Furniture, Parks, Traffic, Roads, Zoning, Engine, Sections }

    private static readonly string[] CategoryLabels = { "Edifici", "Arredo", "Parchi", "Traffico", "Strade", "Zone", "Motore strade", "Sezioni stradali" };
    private static readonly string[] CategoryHints =
    {
        "Ogni gruppo è una zona: i suoi edifici vengono scelti a caso per i lotti. Gli edifici senza il componente " +
        "CityBuilderPrefab diventano varianti nella cartella dello stile (gli originali non cambiano).",
        "Oggetti lungo i marciapiedi e agli incroci: lampioni, alberi, semafori, panchine, cestini…",
        "Oggetti dei parchi e degli spazi aperti: alberi, cespugli, panchine, fontane al centro, siepi sul bordo.",
        "Veicoli in marcia, in coda agli incroci e in sosta. Pivot al suolo al centro del veicolo, muso verso +Z.",
        "Aspetto delle strade: materiali di carreggiata, marciapiede, cordolo e segnaletica per ogni tipo di strada, " +
        "profili GeNa e superfici (suolo degli isolati, isole delle rotonde). Trascina un materiale su un riquadro. " +
        "Si vede rigenerando le strade.",
        "Regole con cui lo stile sceglie la zona di ogni isolato: fasce dal centro al bordo, parchi, strade principali e vicinato.",
        "Con cosa si costruiscono carreggiate e incroci, e come si comportano: ombre, collider, curve, terreno.",
        "Larghezze e corsie di ogni tipo di strada, e quale tipo usa ogni ruolo della rete generata. " +
        "Si vede rigenerando le strade; una larghezza nuova cambia anche isolati e lotti.",
    };

    private const string DragKey = "BSCCityBuilder.PaletteTile";
    private const string PrefsStyle = "BSCCityBuilder.Palette.Style";
    private const string PrefsSize = "BSCCityBuilder.Palette.TileSize";
    private const float SidebarWidth = 200f;

    /// <summary>Un gruppo di prefab dello stile (una zona, una regola, un gruppo di oggetti di un parco...).</summary>
    private sealed class Slot
    {
        public Category category;
        public string section;
        public string title;
        public object key;
        public Object owner;
        public Color color = Color.clear;
        public bool enabled = true;
        public Func<List<Object>> get;
        public Action<List<Object>> set;
        public Func<Object, Object> prepare;
        /// <summary>Cosa accetta il gruppo: prefab, e per le zone anche kit modulari.</summary>
        public Func<Object, bool> accepts = item => item is GameObject;
        /// <summary>Peso di un elemento nella scelta (solo per le zone); null = senza pesi.</summary>
        public Func<Object, float> weightOf;
        public Action<Object, float> setWeight;
        public Action drawSettings;
        public Action remove;
        public string removeLabel;
        /// <summary>Contenuto al posto della griglia di prefab (categoria Strade).</summary>
        public Action drawBody;
        public string countUnit = "prefab";
        /// <summary>Testo al posto del conteggio (gruppi senza prefab, per es. i tipi d'incrocio).</summary>
        public Func<string> countLabel;
    }

    private sealed class TileDrag
    {
        public object slotKey;
        public Object prefab;
    }

    [SerializeField] private CityStyle style;
    [SerializeField] private Category category;
    [SerializeField] private string search = string.Empty;
    private object selectedKey;
    private Object selectedPrefab;
    private object selectedPrefabSlot;
    private readonly HashSet<object> settingsOpen = new HashSet<object>();
    private Vector2 sidebarScroll, contentScroll;
    private List<Slot> slots = new List<Slot>();
    private string newStyleName = "Nuovo stile";
    private int newStyleTemplate;
    private Vector2 mouseDownPosition;
    private Object mouseDownPrefab;
    private object mouseDownSlot;

    private float TileSize
    {
        get => EditorPrefs.GetFloat(PrefsSize, 96f);
        set => EditorPrefs.SetFloat(PrefsSize, value);
    }

    [MenuItem("Tools/City Builder/Tavolozza dello stile", false, 1)]
    public static void Open() => Open(null);

    public static void Open(CityStyle style)
    {
        var window = GetWindow<CityStylePaletteWindow>();
        window.titleContent = new GUIContent("Tavolozza stile", EditorGUIUtility.IconContent("d_Prefab Icon").image);
        window.minSize = new Vector2(560f, 360f);
        if (style != null) window.SetStyle(style);
        window.Show();
    }

    /// <summary>Apre la tavolozza su una pagina (per es. Zone o Motore strade).</summary>
    internal static void Open(CityStyle style, Category page)
    {
        Open(style);
        var window = GetWindow<CityStylePaletteWindow>();
        window.category = page;
        window.selectedKey = null;
        window.contentScroll = Vector2.zero;
        window.Repaint();
    }

    private void OnEnable()
    {
        AssetPreview.SetPreviewTextureCacheSize(512);
        if (style == null)
        {
            string path = AssetDatabase.GUIDToAssetPath(EditorPrefs.GetString(PrefsStyle, string.Empty));
            style = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<CityStyle>(path);
        }
        if (style == null)
        {
            List<CityStyle> all = CityStyleUtility.FindAll();
            if (all.Count > 0) style = all[0];
        }
        Undo.undoRedoPerformed += Repaint;
    }

    private void OnDisable() => Undo.undoRedoPerformed -= Repaint;

    private void OnProjectChange() => Repaint();

    private void SetStyle(CityStyle value)
    {
        style = value;
        selectedKey = null;
        selectedPrefab = null;
        if (value != null) EditorPrefs.SetString(PrefsStyle, AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(value)));
    }

    // ── Pagina ───────────────────────────────────────────────────────────────

    private void OnGUI()
    {
        DrawToolbar();
        if (style == null)
        {
            DrawNoStyle();
            return;
        }

        slots = BuildSlots();
        if (selectedKey != null && slots.Find(s => Equals(s.key, selectedKey)) == null) selectedKey = null;

        EditorGUILayout.BeginHorizontal();
        DrawSidebar();
        DrawContent();
        EditorGUILayout.EndHorizontal();

        HandleKeys();
        if (AssetPreview.IsLoadingAssetPreviews()) Repaint();
    }

    private void DrawToolbar()
    {
        EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
        List<CityStyle> styles = CityStyleUtility.FindAll();
        var names = new string[styles.Count];
        for (int i = 0; i < styles.Count; i++) names[i] = styles[i].name;
        int index = style != null ? styles.IndexOf(style) : -1;
        GUILayout.Label("Stile", EditorStyles.miniLabel, GUILayout.Width(30));
        int picked = EditorGUILayout.Popup(index, names, EditorStyles.toolbarPopup, GUILayout.Width(170));
        if (picked != index && picked >= 0) SetStyle(styles[picked]);
        using (new EditorGUI.DisabledScope(style == null))
        {
            if (GUILayout.Button(new GUIContent("Stile…", "Nuovo stile, duplica, assegna alla città e problemi dello stile (City Builder, scheda Stile)"),
                    EditorStyles.toolbarButton))
                CityBuilderStudioWindow.OpenStyle(style);
            if (GUILayout.Button(new GUIContent("Cartella", "Mostra la cartella dello stile nella finestra Project"), EditorStyles.toolbarButton))
                CityStylePanel.PingFolder(style);
            if (GUILayout.Button(new GUIContent("Importa edifici…", "Cerca nel progetto i prefab con CityBuilderPrefab e li aggiunge alle zone, con anteprima"),
                    EditorStyles.toolbarButton))
                CityStyleBulkImportWindow.Open(style);
        }
        GUILayout.FlexibleSpace();
        search = GUILayout.TextField(search, EditorStyles.toolbarSearchField, GUILayout.Width(160));
        GUILayout.Label(EditorGUIUtility.IconContent("d_ViewToolZoom"), EditorStyles.miniLabel, GUILayout.Width(18));
        float size = GUILayout.HorizontalSlider(TileSize, 56f, 180f, GUILayout.Width(80));
        if (!Mathf.Approximately(size, TileSize)) TileSize = size;
        EditorGUILayout.EndHorizontal();
    }

    private void DrawNoStyle()
    {
        GUILayout.Space(20);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.MaxWidth(420));
        EditorGUILayout.LabelField("Non c'è ancora uno stile", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Crea uno stile, poi trascina i prefab nelle categorie.", EditorStyles.wordWrappedMiniLabel);
        newStyleName = EditorGUILayout.TextField("Nome", newStyleName);
        newStyleTemplate = EditorGUILayout.Popup(new GUIContent("Parti da", "Americana: strade, regole e prefab segnaposto già pronti. Vuoto: una strada e una zona."),
            newStyleTemplate, CityStyleUtility.Templates);
        if (GUILayout.Button("Crea stile", GUILayout.Height(26)))
        {
            SetStyle(CityStyleUtility.CreateFromTemplate(CityStyleUtility.Templates[newStyleTemplate], newStyleName));
            GUIUtility.ExitGUI();
        }
        EditorGUILayout.EndVertical();
    }

    // ── Barra laterale ───────────────────────────────────────────────────────

    private void DrawSidebar()
    {
        EditorGUILayout.BeginVertical(GUILayout.Width(SidebarWidth));
        sidebarScroll = EditorGUILayout.BeginScrollView(sidebarScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar,
            GUIStyle.none, GUILayout.Width(SidebarWidth));
        Event current = Event.current;
        for (int c = 0; c < CategoryLabels.Length; c++)
        {
            var cat = (Category)c;
            List<Slot> catSlots = slots.FindAll(s => s.category == cat);
            int total = 0;
            foreach (Slot slot in catSlots) total += Count(slot);

            if (cat == Category.Zoning)
            {
                GUILayout.Space(6);
                GUILayout.Label("Impostazioni", EditorStyles.miniBoldLabel, GUILayout.Width(SidebarWidth - 16f));
                total = style.zoning != null ? style.zoning.bands.Count : 0;
            }
            Rect row = GUILayoutUtility.GetRect(SidebarWidth - 16f, 24f);
            bool active = category == cat && selectedKey == null;
            DropTarget(row, prefabs => SortIntoCategory(cat, prefabs));
            if (active) EditorGUI.DrawRect(row, Highlight);
            GUI.Label(new Rect(row.x + 6f, row.y + 3f, row.width - 50f, 18f), CategoryLabels[c], EditorStyles.boldLabel);
            string badge = cat == Category.Engine ? EngineBadge() : cat == Category.Sections ? SectionsBadge() : total.ToString();
            GUI.Label(new Rect(row.xMax - 64f, row.y + 4f, 60f, 16f), badge, RightMini);
            if (current.type == EventType.MouseDown && row.Contains(current.mousePosition))
            {
                category = cat;
                selectedKey = null;
                contentScroll = Vector2.zero;
                current.Use();
            }

            if (category != cat) continue;
            string section = null;
            foreach (Slot slot in catSlots)
            {
                if (slot.section != section)
                {
                    section = slot.section;
                    if (!string.IsNullOrEmpty(section)) GUILayout.Label("   " + section, EditorStyles.miniBoldLabel, GUILayout.Width(SidebarWidth - 16f));
                }
                Rect item = GUILayoutUtility.GetRect(SidebarWidth - 16f, 20f);
                DropTarget(item, prefabs => AddTo(slot, prefabs));
                if (Equals(selectedKey, slot.key)) EditorGUI.DrawRect(item, Highlight);
                float x = item.x + 16f;
                if (slot.color.a > 0f)
                {
                    EditorGUI.DrawRect(new Rect(x, item.y + 5f, 10f, 10f), slot.color);
                    x += 14f;
                }
                GUI.Label(new Rect(x, item.y + 2f, item.xMax - x - 30f, 16f), slot.title, slot.enabled ? EditorStyles.label : DisabledLabel);
                if (slot.countLabel == null) GUI.Label(new Rect(item.xMax - 34f, item.y + 3f, 30f, 16f), Count(slot).ToString(), RightMini);
                if (current.type == EventType.MouseDown && item.Contains(current.mousePosition))
                {
                    selectedKey = slot.key;
                    contentScroll = Vector2.zero;
                    current.Use();
                }
            }
            GUILayout.Space(4);
        }
        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("Trascina prefab o cartelle su una categoria per smistarli per nome, " +
                                   "su un gruppo per aggiungerli lì.", EditorStyles.wordWrappedMiniLabel, GUILayout.Width(SidebarWidth - 16f));
        EditorGUILayout.EndScrollView();
        EditorGUILayout.EndVertical();

        Rect separator = GUILayoutUtility.GetRect(1f, 1f, GUILayout.Width(1f), GUILayout.ExpandHeight(true));
        EditorGUI.DrawRect(separator, new Color(0f, 0f, 0f, 0.3f));
    }

    // ── Contenuto ────────────────────────────────────────────────────────────

    private void DrawContent()
    {
        EditorGUILayout.BeginVertical();
        contentScroll = EditorGUILayout.BeginScrollView(contentScroll);

        EditorGUILayout.LabelField(CategoryLabels[(int)category], TitleStyle);
        if (selectedKey == null) EditorGUILayout.LabelField(CategoryHints[(int)category], EditorStyles.wordWrappedMiniLabel);
        if (category == Category.Zoning || category == Category.Engine || category == Category.Sections)
        {
            if (category == Category.Zoning) DrawZoningPage();
            else if (category == Category.Engine) DrawEnginePage();
            else DrawSectionsPage();
            GUILayout.Space(20);
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
            return;
        }
        if (selectedKey == null && category == Category.Buildings &&
            GUILayout.Button(new GUIContent("Importa in blocco gli edifici del progetto…",
                "Cerca i prefab con CityBuilderPrefab, propone la zona di ognuno dai tag di zona, e importa ciò che scegli"), GUILayout.Width(300)))
            CityStyleBulkImportWindow.Open(style);
        DrawSharedNotice();
        DrawPlaceholderNotice();
        if (!DrawMissingSet()) { EditorGUILayout.EndScrollView(); EditorGUILayout.EndVertical(); return; }

        List<Slot> visible = slots.FindAll(s => s.category == category && (selectedKey == null || Equals(s.key, selectedKey)));
        foreach (Slot slot in visible) DrawSlot(slot, selectedKey != null);

        if (selectedKey == null) DrawNewGroupDrop();
        GUILayout.Space(20);
        EditorGUILayout.EndScrollView();
        EditorGUILayout.EndVertical();
    }

    private void DrawSlot(Slot slot, bool single)
    {
        EditorGUILayout.Space(6);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);

        EditorGUILayout.BeginHorizontal();
        if (slot.color.a > 0f)
        {
            Rect swatch = GUILayoutUtility.GetRect(14f, 18f, GUILayout.Width(14f));
            EditorGUI.DrawRect(new Rect(swatch.x, swatch.y + 3f, 12f, 12f), slot.color);
        }
        GUILayout.Label(slot.title, slot.enabled ? EditorStyles.boldLabel : DisabledBold);
        int count = Count(slot);
        string unit = slot.countUnit == "materiali" && count == 1 ? "materiale" : slot.countUnit;
        string countText = slot.countLabel != null ? slot.countLabel() : count + " " + unit;
        GUILayout.Label(countText + (slot.enabled ? string.Empty : "  (disattivato)"), EditorStyles.miniLabel);
        GUILayout.FlexibleSpace();
        bool open = single || settingsOpen.Contains(slot.key);
        if (!single && slot.drawSettings != null)
        {
            bool now = GUILayout.Toggle(open, new GUIContent("Impostazioni"), EditorStyles.miniButton, GUILayout.Width(80));
            if (now != open) { if (now) settingsOpen.Add(slot.key); else settingsOpen.Remove(slot.key); }
            open = now;
        }
        if (slot.remove != null && GUILayout.Button(new GUIContent("Togli", slot.removeLabel), EditorStyles.miniButton, GUILayout.Width(40)) &&
            EditorUtility.DisplayDialog("Togli gruppo", $"Togliere '{slot.title}' dallo stile?", "Togli", "Annulla"))
        {
            slot.remove();
            selectedKey = null;
            GUIUtility.ExitGUI();
        }
        EditorGUILayout.EndHorizontal();

        if (open && slot.drawSettings != null)
        {
            EditorGUILayout.Space(2);
            EditorGUI.indentLevel++;
            slot.drawSettings();
            EditorGUI.indentLevel--;
            EditorGUILayout.Space(4);
        }

        if (slot.drawBody != null)
        {
            slot.drawBody();
            EditorGUILayout.EndVertical();
            return;
        }
        DrawSlotIssues(slot);
        DrawGrid(slot);
        DrawSelectedWeight(slot);
        EditorGUILayout.EndVertical();
        DropTarget(GUILayoutUtility.GetLastRect(), prefabs => AddTo(slot, prefabs));
    }

    private void DrawGrid(Slot slot)
    {
        List<Object> prefabs = slot.get();
        var shown = new List<Object>();
        foreach (Object prefab in prefabs)
            if (prefab != null && (string.IsNullOrEmpty(search) || prefab.name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0))
                shown.Add(prefab);

        float size = TileSize;
        float tileHeight = size + (slot.weightOf != null ? 32f : 18f);
        float width = Mathf.Max(size + 8f, position.width - SidebarWidth - 40f);
        int columns = Mathf.Max(1, Mathf.FloorToInt((width + 6f) / (size + 6f)));
        int cells = shown.Count + 1;
        int rows = Mathf.CeilToInt(cells / (float)columns);
        Rect area = GUILayoutUtility.GetRect(width, rows * (tileHeight + 6f));

        for (int i = 0; i < cells; i++)
        {
            var rect = new Rect(area.x + (i % columns) * (size + 6f), area.y + (i / columns) * (tileHeight + 6f), size, tileHeight);
            if (i < shown.Count) DrawTile(slot, shown[i], rect);
            else DrawAddTile(slot, rect);
        }
    }

    private void DrawTile(Slot slot, Object prefab, Rect rect)
    {
        Event current = Event.current;
        bool selected = selectedPrefab == prefab && Equals(selectedPrefabSlot, slot.key);
        var kit = prefab as ModularBuildingKit;
        var image = new Rect(rect.x, rect.y, rect.width, rect.width);
        EditorGUI.DrawRect(image, selected ? Highlight : kit != null ? new Color(0.9f, 0.6f, 0.2f, 0.16f) : new Color(0f, 0f, 0f, 0.18f));
        Texture preview = Preview(prefab);
        if (preview != null) GUI.DrawTexture(new RectOffset(3, 3, 3, 3).Remove(image), preview, ScaleMode.ScaleToFit);
        string tooltip = AssetDatabase.GetAssetPath(prefab);
        if (kit != null)
        {
            tooltip = "Edificio modulare: composto a moduli fino all'altezza del lotto.\n" + KitSummary(kit) + "\n" + tooltip;
            var ribbon = new Rect(image.x, image.yMax - 15f, image.width, 15f);
            EditorGUI.DrawRect(ribbon, new Color(0.85f, 0.5f, 0.1f, 0.85f));
            GUI.Label(ribbon, "MODULARE", RibbonLabel);
        }
        if (CityStyleUtility.IsPlaceholderItem(prefab))
        {
            tooltip = (kit != null ? "Kit con moduli segnaposto di esempio" : "Segnaposto di esempio del City Builder") +
                      ": sostituiscilo con i tuoi prefab." + "\n" + tooltip;
            var top = new Rect(image.x, image.y, image.width, 14f);
            EditorGUI.DrawRect(top, new Color(0.35f, 0.35f, 0.35f, 0.85f));
            GUI.Label(top, "SEGNAPOSTO", RibbonLabel);
        }
        GUI.Label(new Rect(rect.x, image.yMax + 1f, rect.width, 16f), new GUIContent(prefab.name, tooltip), TileLabel);
        if (slot.weightOf != null)
        {
            float weight = slot.weightOf(prefab);
            GUI.Label(new Rect(rect.x, image.yMax + 15f, rect.width, 14f),
                new GUIContent(weight <= 0f ? "mai usato" : "peso " + weight.ToString("0.##"),
                    "Peso nella scelta tra gli edifici della zona. Seleziona la miniatura per cambiarlo."),
                weight == 1f ? TileWeight : TileWeightStrong);
        }

        if (slot.category == Category.Buildings && prefab is GameObject building && building.GetComponent<CityBuilderPrefab>() == null)
        {
            var badge = new Rect(image.x + 3f, image.y + 3f, 18f, 18f);
            GUI.Label(badge, new GUIContent(EditorGUIUtility.IconContent("console.warnicon.sml").image,
                "Manca il componente CityBuilderPrefab: l'edificio non verrà usato. Apri le impostazioni del gruppo e premi 'Prepara gli edifici'."));
        }

        DrawTileIssues(slot, prefab, image);

        bool hover = image.Contains(current.mousePosition);
        var close = new Rect(image.xMax - 18f, image.y + 2f, 16f, 16f);
        if (hover || selected)
        {
            if (GUI.Button(close, new GUIContent("×", "Togli dal gruppo (il prefab resta nel progetto)"), CloseButton))
            {
                RemoveFrom(slot, prefab);
                GUIUtility.ExitGUI();
            }
            if (current.type == EventType.MouseMove) Repaint();
        }

        switch (current.type)
        {
            case EventType.MouseDown when image.Contains(current.mousePosition) && current.button == 0:
                selectedPrefab = prefab;
                selectedPrefabSlot = slot.key;
                mouseDownPosition = current.mousePosition;
                mouseDownPrefab = prefab;
                mouseDownSlot = slot.key;
                if (current.clickCount == 2) Open(prefab);
                else EditorGUIUtility.PingObject(prefab);
                current.Use();
                break;
            case EventType.MouseDrag when mouseDownPrefab == prefab && Equals(mouseDownSlot, slot.key) &&
                                          (current.mousePosition - mouseDownPosition).sqrMagnitude > 25f:
                DragAndDrop.PrepareStartDrag();
                DragAndDrop.objectReferences = new Object[] { prefab };
                DragAndDrop.paths = new[] { AssetDatabase.GetAssetPath(prefab) };
                DragAndDrop.SetGenericData(DragKey, new TileDrag { slotKey = slot.key, prefab = prefab });
                DragAndDrop.StartDrag(prefab.name);
                mouseDownPrefab = null;
                current.Use();
                break;
            case EventType.ContextClick when image.Contains(current.mousePosition):
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("Mostra nel Project"), false, () => EditorGUIUtility.PingObject(prefab));
                menu.AddItem(new GUIContent(kit != null ? "Modifica il kit" : "Apri il prefab"), false, () => Open(prefab));
                if (slot.setWeight != null)
                {
                    float currentWeight = slot.weightOf(prefab);
                    foreach (float w in new[] { 0f, 0.5f, 1f, 2f, 5f, 10f, 20f, 50f })
                    {
                        float value = w;
                        menu.AddItem(new GUIContent("Peso/" + (w == 0f ? "0 (mai)" : w.ToString("0.#"))), Mathf.Approximately(currentWeight, w),
                            () => { SetWeight(slot, prefab, value); Repaint(); });
                    }
                }
                menu.AddSeparator(string.Empty);
                foreach (Slot other in slots)
                {
                    if (other.category != slot.category || Equals(other.key, slot.key) || !other.accepts(prefab)) continue;
                    Slot target = other;
                    menu.AddItem(new GUIContent("Sposta in/" + (string.IsNullOrEmpty(other.section) ? string.Empty : other.section + " · ") + other.title),
                        false, () => { Move(slot, target, prefab); Repaint(); });
                }
                menu.AddSeparator(string.Empty);
                menu.AddItem(new GUIContent("Togli dal gruppo"), false, () => { RemoveFrom(slot, prefab); Repaint(); });
                menu.ShowAsContext();
                current.Use();
                break;
        }
    }

    private void DrawAddTile(Slot slot, Rect rect)
    {
        var image = new Rect(rect.x, rect.y, rect.width, rect.width);
        bool dragging = DragAndDrop.objectReferences.Length > 0 && image.Contains(Event.current.mousePosition);
        DrawDashed(image, dragging);
        GUI.Label(image, new GUIContent("+\nTrascina qui", "Trascina prefab o cartelle dalla finestra Project"), AddLabel);
        if (Event.current.type == EventType.MouseDown && image.Contains(Event.current.mousePosition))
        {
            int control = GUIUtility.GetControlID(FocusType.Passive);
            EditorGUIUtility.ShowObjectPicker<GameObject>(null, false, "t:Prefab", control);
            pickerSlot = slot.key;
            Event.current.Use();
        }
        if (Event.current.commandName == "ObjectSelectorClosed" && Equals(pickerSlot, slot.key))
        {
            var picked = EditorGUIUtility.GetObjectPickerObject() as GameObject;
            pickerSlot = null;
            if (picked != null) AddTo(slot, new List<Object> { picked });
        }
    }

    private object pickerSlot;

    /// <summary>Miniatura: anteprima del prefab; per un kit, quella del suo primo modulo di facciata.</summary>
    private static Texture Preview(Object item)
    {
        Object source = item;
        if (item is ModularBuildingKit kit) source = KitPiece(kit) ?? (Object)kit;
        Texture preview = source is GameObject ? AssetPreview.GetAssetPreview(source) : null;
        return preview != null ? preview : AssetPreview.GetMiniThumbnail(source);
    }

    private static GameObject KitPiece(ModularBuildingKit kit)
    {
        if (kit.styles == null) return null;
        foreach (ModularBuildingStyle buildingStyle in kit.styles)
        {
            if (buildingStyle == null) continue;
            foreach (List<ModularPiece> pieces in new[] { buildingStyle.facade, buildingStyle.groundFloor, buildingStyle.entrances })
                if (pieces != null)
                    foreach (ModularPiece piece in pieces)
                        if (piece != null && piece.prefab != null) return piece.prefab;
        }
        return null;
    }

    private static string KitSummary(ModularBuildingKit kit)
    {
        var names = new List<string>();
        if (kit.styles != null) foreach (ModularBuildingStyle s in kit.styles) if (s != null) names.Add(s.name);
        return names.Count == 0 ? "Nessuno stile di edificio: il kit non produce niente." : "Stili: " + string.Join(", ", names) + $" · moduli da {kit.moduleWidth:0.#} m";
    }

    /// <summary>Peso dell'elemento selezionato in questo gruppo, sotto le miniature.</summary>
    private void DrawSelectedWeight(Slot slot)
    {
        if (slot.weightOf == null || selectedPrefab == null || !Equals(selectedPrefabSlot, slot.key)) return;
        if (!slot.get().Contains(selectedPrefab)) return;
        float weight = slot.weightOf(selectedPrefab);
        EditorGUILayout.BeginHorizontal();
        EditorGUI.BeginChangeCheck();
        float slider = EditorGUILayout.Slider(new GUIContent("Peso di '" + selectedPrefab.name + "'",
                "Quanto spesso viene scelto rispetto agli altri edifici della zona: 1 = normale, 0 = mai, 10 = come dieci edifici. " +
                "Fino a " + ZoneType.MaxBuildingWeight.ToString("0") + " scrivendo il numero."),
            Mathf.Min(weight, 20f), 0f, 20f);
        if (EditorGUI.EndChangeCheck()) SetWeight(slot, selectedPrefab, slider);
        EditorGUI.BeginChangeCheck();
        float typed = EditorGUILayout.DelayedFloatField(weight, GUILayout.Width(48));
        if (EditorGUI.EndChangeCheck()) SetWeight(slot, selectedPrefab, typed);
        EditorGUILayout.EndHorizontal();
    }

    private static void SetWeight(Slot slot, Object item, float weight)
    {
        Undo.RecordObject(slot.owner, "Peso edificio");
        slot.setWeight(item, Mathf.Clamp(Mathf.Round(weight * 100f) / 100f, 0f, ZoneType.MaxBuildingWeight));
        EditorUtility.SetDirty(slot.owner);
    }

    private static void Open(Object item)
    {
        if (item is GameObject) AssetDatabase.OpenAsset(item);
        else
        {
            Selection.activeObject = item;
            EditorGUIUtility.PingObject(item);
        }
    }

    private void DrawNewGroupDrop()
    {
        if (category == Category.Parks && style.openSpace == null) return;
        if (category == Category.Roads) return;
        EditorGUILayout.Space(10);
        string label;
        switch (category)
        {
            case Category.Buildings: label = "Nuova zona: trascina qui i suoi edifici (o una cartella)"; break;
            case Category.Traffic: label = "Nuovo gruppo di veicoli: trascina qui i prefab"; break;
            default: label = "Nuovo gruppo: trascina qui i prefab (o una cartella)"; break;
        }
        Rect rect = GUILayoutUtility.GetRect(10f, 46f, GUILayout.ExpandWidth(true));
        rect.xMax -= 4f;
        bool dragging = DragAndDrop.objectReferences.Length > 0 && rect.Contains(Event.current.mousePosition);
        DrawDashed(rect, dragging);
        GUI.Label(rect, label, AddLabel);
        DropTarget(rect, prefabs => NewGroup(category, prefabs, DroppedFolderName()));
        if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition))
        {
            NewGroup(category, new List<Object>(), null);
            Event.current.Use();
        }
    }

    // ── Avvisi ───────────────────────────────────────────────────────────────

    private void DrawSharedNotice()
    {
        string folder = CityStyleUtility.FolderOf(style);
        if (string.IsNullOrEmpty(folder)) return;
        var outside = new List<string>();
        void Check(Object asset)
        {
            if (asset == null) return;
            string path = AssetDatabase.GetAssetPath(asset);
            if (!string.IsNullOrEmpty(path) && !path.StartsWith(folder + "/", StringComparison.Ordinal)) outside.Add(asset.name);
        }
        switch (category)
        {
            case Category.Buildings: foreach (ZoneType zone in style.ZoneTypes) Check(zone); break;
            case Category.Furniture: Check(style.streetFurniture); break;
            case Category.Parks: Check(style.openSpace); break;
            case Category.Roads: return; // i tipi di strada sono usati dalle strade disegnate: non si copiano
            default: Check(style.traffic); break;
        }
        if (outside.Count == 0) return;
        EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
        EditorGUILayout.LabelField(
            $"{string.Join(", ", outside)}: fuori dalla cartella dello stile, forse condivis{(outside.Count > 1 ? "i" : "o")} con altri stili. " +
            "Le modifiche varranno anche per loro.", EditorStyles.wordWrappedMiniLabel);
        if (GUILayout.Button(new GUIContent("Copia nello stile", "Copia nella cartella dello stile tutti gli asset che usa e che stanno fuori, poi li ricollega"),
                GUILayout.Width(110)))
        {
            CityStyleUtility.Localize(style, folder);
            GUIUtility.ExitGUI();
        }
        EditorGUILayout.EndHorizontal();
    }

    /// <summary>Segnaposto di esempio nella categoria, con la rimozione dove ci sono già prefab veri.</summary>
    private void DrawPlaceholderNotice()
    {
        int total = 0, removable = 0, onlyPlaceholders = 0;
        foreach (Slot slot in slots)
        {
            if (slot.category != category || (selectedKey != null && !Equals(slot.key, selectedKey))) continue;
            List<Object> items = slot.get();
            int placeholders = items.FindAll(item => item is GameObject && CityStyleUtility.IsPlaceholder(item)).Count;
            if (placeholders == 0) continue;
            total += placeholders;
            if (items.Exists(item => item != null && !CityStyleUtility.IsPlaceholderItem(item))) removable += placeholders;
            else onlyPlaceholders++;
        }
        if (total == 0) return;
        EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
        string text = $"{total} segnaposto di esempio (etichetta SEGNAPOSTO): finiscono nella città come gli altri prefab.";
        if (onlyPlaceholders > 0) text += $" {onlyPlaceholders} grupp{(onlyPlaceholders == 1 ? "o ha" : "i hanno")} solo segnaposto: trascina i tuoi prefab per sostituirli.";
        EditorGUILayout.LabelField(text, EditorStyles.wordWrappedMiniLabel);
        using (new EditorGUI.DisabledScope(removable == 0))
        {
            if (GUILayout.Button(new GUIContent($"Togli {removable} segnaposto",
                    "Toglie i segnaposto dai gruppi che hanno già prefab veri; i gruppi con solo segnaposto restano come sono"),
                    GUILayout.Width(130)))
            {
                foreach (Slot slot in slots)
                {
                    if (slot.category != category || (selectedKey != null && !Equals(slot.key, selectedKey))) continue;
                    List<Object> items = slot.get();
                    if (!items.Exists(item => item != null && !CityStyleUtility.IsPlaceholderItem(item))) continue;
                    int before = items.Count;
                    items.RemoveAll(item => item is GameObject && CityStyleUtility.IsPlaceholder(item));
                    if (items.Count != before) Apply(slot, items, "Togli segnaposto");
                }
                GUIUtility.ExitGUI();
            }
        }
        EditorGUILayout.EndHorizontal();
    }

    /// <summary>false se la categoria non ha ancora il suo set (mostra il pulsante per crearlo).</summary>
    private bool DrawMissingSet()
    {
        string what;
        Action create;
        switch (category)
        {
            case Category.Furniture when style.streetFurniture == null:
                what = "Lo stile non ha ancora l'arredo urbano.";
                create = () => style.streetFurniture = CityStyleUtility.CopyIntoStyle(style, CityBuilderMenu.CreateExampleStreetFurniture());
                break;
            case Category.Parks when style.openSpace == null:
                what = "Lo stile non ha ancora parchi e spazi aperti.";
                create = CreateOpenSpace;
                break;
            case Category.Traffic when style.traffic == null:
                what = "Lo stile non ha ancora il traffico.";
                create = () => style.traffic = CityStyleUtility.CopyIntoStyle(style, CityBuilderMenu.CreateExampleTraffic());
                break;
            default:
                return true;
        }
        EditorGUILayout.Space(6);
        EditorGUILayout.HelpBox(what + " Crealo dall'esempio: le regole (distanze, densità, posizioni) sono già regolate, " +
                                "poi sostituisci i prefab segnaposto trascinando i tuoi.", MessageType.Info);
        if (GUILayout.Button("Crea dall'esempio", GUILayout.Height(26), GUILayout.Width(180)))
        {
            Undo.RecordObject(style, "Crea set");
            create();
            EditorUtility.SetDirty(style);
            AssetDatabase.SaveAssets();
            GUIUtility.ExitGUI();
        }
        return false;
    }

    private void CreateOpenSpace()
    {
        OpenSpaceSet set = CityBuilderMenu.CreateExampleOpenSpace(out ZoneType park);
        style.openSpace = CityStyleUtility.CopyIntoStyle(style, set);
        if (style.zoning.parkZone == null && park != null)
        {
            ZoneType localPark = CityStyleUtility.CopyIntoStyle(style, park);
            style.AddZoneType(localPark);
            style.zoning.parkZone = localPark;
        }
    }

    // ── Gruppi ───────────────────────────────────────────────────────────────

    private List<Slot> BuildSlots()
    {
        var list = new List<Slot>();
        foreach (ZoneType zone in style.ZoneTypes)
            if (zone != null && !zone.IsOpenSpace) list.Add(ZoneSlot(zone));

        if (style.streetFurniture != null)
        {
            list.Add(JunctionSlot(style.streetFurniture));
            foreach (StreetFurnitureRule rule in style.streetFurniture.rules)
            {
                if (rule == null) continue;
                Slot slot = FurnitureSlot(style.streetFurniture, rule);
                slot.section = "Oggetti";
                list.Add(slot);
            }
        }

        if (style.openSpace != null)
        {
            bool named = style.openSpace.styles.FindAll(s => s != null).Count > 1;
            foreach (OpenSpaceStyle openStyle in style.openSpace.styles)
            {
                if (openStyle == null) continue;
                string section = named ? openStyle.name : null;
                foreach (OpenSpaceScatter scatter in openStyle.scatter)
                    if (scatter != null) list.Add(ScatterSlot(style.openSpace, openStyle, scatter, section));
                if (openStyle.pathLayout != OpenSpacePathLayout.None || openStyle.centerpieces.Count > 0 || openStyle.layouts.Count > 0)
                    list.Add(CenterSlot(style.openSpace, openStyle, section));
                if (openStyle.borderPrefabs.Count > 0 || openStyle.Matches("park"))
                    list.Add(ListSlot(style.openSpace, openStyle.borderPrefabs, "Bordo", "Siepi e recinzioni lungo il perimetro: larghezza lungo X, +Z verso l'esterno.", section, openStyle.enabled));
                AddParkLayoutSlots(list, style.openSpace, openStyle, section);
            }
        }

        if (style.traffic != null)
            foreach (TrafficRule rule in style.traffic.rules)
                if (rule != null) list.Add(TrafficSlot(style.traffic, rule));
        AddRoadSlots(list);
        return list;
    }

    private Slot ZoneSlot(ZoneType zone)
    {
        return new Slot
        {
            category = Category.Buildings,
            title = zone.GetDisplayName(),
            key = zone,
            owner = zone,
            color = zone.zoneColor,
            get = () => Items(zone),
            set = items => SetItems(zone, items),
            accepts = item => item is GameObject || item is ModularBuildingKit,
            weightOf = item => EntryOf(zone, item)?.spawnProbability ?? 1f,
            setWeight = (item, weight) =>
            {
                ZonePrefabSpawnEntry entry = EntryOf(zone, item);
                if (entry != null) entry.spawnProbability = weight;
            },
            prepare = item => item is GameObject prefab ? CityStylePrefabUtility.EnsureBuildingMetadata(prefab, VariantFolder(zone)) : item,
            drawSettings = () => DrawZoneSettings(zone),
            remove = () =>
            {
                Undo.RecordObject(style, "Togli zona");
                style.RemoveZoneType(zone);
                EditorUtility.SetDirty(style);
            },
            removeLabel = "Toglie la zona dallo stile (il file resta nella cartella)"
        };
    }

    private string VariantFolder(ZoneType zone) =>
        CityStyleUtility.FolderOf(style) + "/Edifici/" + CityStyleUtility.SafeName(zone.GetDisplayName());

    private void DrawZoneSettings(ZoneType zone)
    {
        EditorGUI.BeginChangeCheck();
        string displayName = EditorGUILayout.DelayedTextField("Nome", zone.displayName);
        Color color = EditorGUILayout.ColorField("Colore", zone.zoneColor);
        EditorGUILayout.BeginHorizontal();
        float height = EditorGUILayout.FloatField(new GUIContent("Altezza tipica (m)", "Altezza obiettivo dei lotti della zona"), zone.buildingHeight);
        bool measure = GUILayout.Button(new GUIContent("Misura", "Usa l'altezza mediana degli edifici del gruppo"), EditorStyles.miniButton, GUILayout.Width(56));
        EditorGUILayout.EndHorizontal();
        if (measure)
        {
            float median = CityStylePrefabUtility.MedianHeight(Prefabs(zone));
            if (median > 0.5f) { height = Mathf.Round(median); GUI.changed = true; }
        }
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(zone, "Zona");
            zone.displayName = displayName;
            zone.zoneColor = color;
            zone.buildingHeight = Mathf.Max(1f, height);
            EditorUtility.SetDirty(zone);
        }

        DrawModularSettings(zone);

        int missing = 0;
        foreach (GameObject prefab in Prefabs(zone))
            if (prefab.GetComponent<CityBuilderPrefab>() == null) missing++;
        if (missing > 0)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.HelpBox($"{missing} edifici senza il componente CityBuilderPrefab non verranno usati.", MessageType.Warning);
            if (GUILayout.Button(new GUIContent("Prepara gli edifici", "Crea varianti con il componente nella cartella dello stile (gli originali non cambiano)"),
                    GUILayout.Width(130), GUILayout.Height(38)))
            {
                Undo.RecordObject(zone, "Prepara edifici");
                var prepared = new List<Object>();
                foreach (Object item in Items(zone))
                    prepared.Add(item is GameObject prefab ? CityStylePrefabUtility.EnsureBuildingMetadata(prefab, VariantFolder(zone)) : item);
                SetItems(zone, prepared);
                EditorUtility.SetDirty(zone);
                AssetDatabase.SaveAssets();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
        }

        if (style.zoning.enabled && !InBands(zone))
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.HelpBox("Le regole automatiche non usano questa zona: non è in nessuna fascia dal centro.", MessageType.Info);
            if (GUILayout.Button(new GUIContent("Aggiungi in fondo", "Aggiunge la zona come fascia più esterna e ridistribuisce le fasce"),
                    GUILayout.Width(130), GUILayout.Height(38)))
            {
                AppendBand(zone);
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
        }
    }

    private bool InBands(ZoneType zone)
    {
        foreach (CityZoneBand band in style.zoning.bands)
            if (band != null && band.zone == zone) return true;
        return style.zoning.parkZone == zone || style.zoning.arterialZone == zone;
    }

    private void AppendBand(ZoneType zone) => CityStyleUtility.AppendBand(style, zone);

    /// <summary>Edifici della zona: prefab interi e kit modulari, nell'ordine della lista.</summary>
    private static List<Object> Items(ZoneType zone)
    {
        var items = new List<Object>();
        if (zone.buildingPrefabEntries != null)
            foreach (ZonePrefabSpawnEntry entry in zone.buildingPrefabEntries)
            {
                if (entry == null) continue;
                if (entry.prefab != null) items.Add(entry.prefab);
                else if (entry.modularKit != null) items.Add(entry.modularKit);
            }
        return items;
    }

    private static ZonePrefabSpawnEntry EntryOf(ZoneType zone, Object item)
    {
        if (zone.buildingPrefabEntries == null || item == null) return null;
        foreach (ZonePrefabSpawnEntry entry in zone.buildingPrefabEntries)
        {
            if (entry == null) continue;
            if (entry.prefab != null ? entry.prefab == item : entry.modularKit == item) return entry;
        }
        return null;
    }

    private static void SetItems(ZoneType zone, List<Object> items)
    {
        var weights = new Dictionary<Object, float>();
        if (zone.buildingPrefabEntries != null)
            foreach (ZonePrefabSpawnEntry entry in zone.buildingPrefabEntries)
            {
                if (entry == null) continue;
                Object key = entry.prefab != null ? entry.prefab : (Object)entry.modularKit;
                if (key != null) weights[key] = entry.spawnProbability;
            }
        var entries = new List<ZonePrefabSpawnEntry>();
        foreach (Object item in items)
        {
            float weight = weights.TryGetValue(item, out float w) ? w : 1f;
            if (item is GameObject prefab) entries.Add(new ZonePrefabSpawnEntry { prefab = prefab, spawnProbability = weight });
            else if (item is ModularBuildingKit kit) entries.Add(new ZonePrefabSpawnEntry { modularKit = kit, spawnProbability = weight });
        }
        zone.buildingPrefabEntries = entries;
    }

    /// <summary>Kit modulari della zona: quota dei lotti, creazione di un kit di esempio.</summary>
    private void DrawModularSettings(ZoneType zone)
    {
        var kits = new List<ModularBuildingKit>();
        foreach (Object item in Items(zone)) if (item is ModularBuildingKit kit) kits.Add(kit);
        int prefabs = Prefabs(zone).Count;

        if (kits.Count > 0 && prefabs > 0)
            EditorGUILayout.LabelField(new GUIContent(
                    $"Circa {zone.EstimatedModularShare:P0} dei lotti con edifici modulari (dai pesi).",
                    "Ogni lotto sceglie tra gli edifici che ci stanno in proporzione al peso; se nessun prefab entra, usa un kit. " +
                    "Per cambiare la quota cambia il peso dei kit o dei prefab."),
                EditorStyles.wordWrappedMiniLabel);
        foreach (ModularBuildingKit kit in kits)
            if (kit.styles == null || kit.styles.Count == 0)
                EditorGUILayout.HelpBox($"Il kit '{kit.name}' non ha stili di edificio: non produce niente. Doppio clic sulla miniatura per modificarlo.", MessageType.Warning);

        EditorGUILayout.BeginHorizontal();
        GUILayout.Space(EditorGUI.indentLevel * 15f);
        if (GUILayout.Button(new GUIContent("+ Kit modulare di esempio",
                "Aggiunge alla zona un kit di edifici modulari con moduli segnaposto (palazzine e torri), copiato nella cartella dello stile"),
                EditorStyles.miniButton, GUILayout.Width(170)))
        {
            ModularBuildingKit kit = CityStyleUtility.CopyIntoStyle(style, CityBuilderMenu.CreateExampleModularKit());
            Undo.RecordObject(zone, "Kit modulare");
            zone.TryAddModularKit(kit);
            EditorUtility.SetDirty(zone);
            AssetDatabase.SaveAssets();
            GUIUtility.ExitGUI();
        }
        EditorGUILayout.LabelField("oppure trascina un Modular Building Kit tra gli edifici.", EditorStyles.miniLabel);
        EditorGUILayout.EndHorizontal();
    }

    private static List<GameObject> Prefabs(ZoneType zone)
    {
        var prefabs = new List<GameObject>();
        if (zone.buildingPrefabEntries != null)
            foreach (ZonePrefabSpawnEntry entry in zone.buildingPrefabEntries)
                if (entry != null && entry.prefab != null) prefabs.Add(entry.prefab);
        return prefabs;
    }

    private static readonly string[] PlacementLabels = { "Lungo i marciapiedi", "Agli angoli degli isolati", "Agli incroci (linea di stop)" };

    private Slot FurnitureSlot(StreetFurnitureSet set, StreetFurnitureRule rule)
    {
        return new Slot
        {
            category = Category.Furniture,
            title = rule.name,
            key = rule,
            owner = set,
            enabled = rule.enabled,
            get = () => Objects(rule.prefabs),
            set = prefabs => rule.prefabs = GameObjects(prefabs),
            drawSettings = () =>
            {
                EditorGUI.BeginChangeCheck();
                bool enabled = EditorGUILayout.Toggle("Attivo", rule.enabled);
                string name = EditorGUILayout.DelayedTextField("Nome", rule.name);
                int placement = EditorGUILayout.Popup("Dove", (int)rule.placement, PlacementLabels);
                PrefabForward forward = ForwardPopup("Il davanti è verso", rule.forward);
                float spacing = rule.spacing;
                if (placement == (int)StreetFurniturePlacement.AlongSidewalk)
                    spacing = EditorGUILayout.Slider(new GUIContent("Ogni (m)", "Distanza tra due oggetti lungo il marciapiede"), rule.spacing, 1f, 120f);
                float probability = EditorGUILayout.Slider(new GUIContent("Probabilità", "Quota dei posti in cui l'oggetto compare davvero"), rule.probability, 0f, 1f);
                float streetShare = rule.streetShare;
                if (placement == (int)StreetFurniturePlacement.AlongSidewalk)
                    streetShare = EditorGUILayout.Slider(new GUIContent("Quota di strade",
                        "Su quanti tratti di strada (per lato) compare: 1 = tutti, 0,4 = circa 4 su 10. " +
                        "Una strada ha i suoi oggetti oppure non ne ha."), rule.streetShare, 0f, 1f);
                List<ZoneType> zones = FurnitureZoneChoices();
                int mask = 0;
                for (int i = 0; i < zones.Count; i++)
                    if (rule.onlyZones != null && rule.onlyZones.Contains(zones[i])) mask |= 1 << i;
                string[] zoneNames = zones.ConvertAll(z => z.name).ToArray();
                int newMask = placement == (int)StreetFurniturePlacement.JunctionApproach || zones.Count == 0
                    ? mask
                    : EditorGUILayout.MaskField(new GUIContent("Solo nelle zone",
                        "Vuoto (Nothing) = ovunque. Altrimenti solo davanti agli isolati delle zone scelte."), mask, zoneNames);
                int junctionMask = (int)rule.atJunctions;
                if (placement != (int)StreetFurniturePlacement.AlongSidewalk)
                    junctionMask = EditorGUILayout.MaskField(new GUIContent("Agli incroci",
                        "Tipi d'incrocio in cui compare (vedi Arredo → Incroci). Vuoto (Nothing) = tutti. Sui rami, con un filtro, " +
                        "solo sui rami che si fermano: lo stop sulla strada secondaria, il semaforo su tutti."),
                        junctionMask, ControlLabels);

                // Variazione: si vede qui, non solo nelle impostazioni avanzate.
                Vector2 scale = rule.scaleRange;
                float minScale = scale.x, maxScale = scale.y;
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.MinMaxSlider(new GUIContent("Scala", "Ogni oggetto ha una scala a caso tra i due valori"),
                    ref minScale, ref maxScale, 0.5f, 1.6f);
                GUILayout.Label(minScale.ToString("0.00") + "–" + maxScale.ToString("0.00"), EditorStyles.miniLabel, GUILayout.Width(64));
                EditorGUILayout.EndHorizontal();
                float randomYaw = EditorGUILayout.Slider(new GUIContent("Rotazione a caso (°)",
                    "Rotazione casuale attorno all'asse verticale, ± questo angolo"), rule.randomYaw, 0f, 180f);
                float jitter = rule.spacingJitter;
                if (placement == (int)StreetFurniturePlacement.AlongSidewalk)
                    jitter = EditorGUILayout.Slider(new GUIContent("Passo irregolare",
                        "Variazione casuale della distanza tra due oggetti (0 = in fila perfetta, 0,5 = ±50%)"), rule.spacingJitter, 0f, 0.5f);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(set, "Arredo");
                    rule.enabled = enabled;
                    rule.name = name;
                    rule.placement = (StreetFurniturePlacement)placement;
                    rule.forward = forward;
                    rule.spacing = spacing;
                    rule.probability = probability;
                    rule.streetShare = streetShare;
                    rule.atJunctions = (JunctionControlMask)(junctionMask & 31);
                    rule.scaleRange = new Vector2(minScale, maxScale);
                    rule.randomYaw = randomYaw;
                    rule.spacingJitter = jitter;
                    if (newMask != mask)
                    {
                        if (rule.onlyZones == null) rule.onlyZones = new List<ZoneType>();
                        rule.onlyZones.RemoveAll(z => z == null || zones.Contains(z));
                        for (int i = 0; i < zones.Count; i++)
                            if ((newMask & (1 << i)) != 0) rule.onlyZones.Add(zones[i]);
                    }
                    EditorUtility.SetDirty(set);
                }
                int models = 0;
                foreach (GameObject prefab in rule.prefabs) if (prefab != null) models++;
                if (models == 1)
                    EditorGUILayout.LabelField("Un solo modello: trascina qui altre varianti, vengono alternate a caso. Per oggetti diversi " +
                                               "in zone diverse, duplica la regola e scegli 'Solo nelle zone'.", EditorStyles.wordWrappedMiniLabel);
                DrawDuplicateRule(set, rule);
                MoreSettings(set, "Posizione laterale, orientamento, strade su cui vale…");
            },
            remove = () =>
            {
                Undo.RecordObject(set, "Togli arredo");
                set.rules.Remove(rule);
                EditorUtility.SetDirty(set);
            },
            removeLabel = "Toglie la regola dall'arredo"
        };
    }

    /// <summary>Zone dello stile tra cui scegliere il filtro dell'arredo (al più 31, limite della maschera).</summary>
    private List<ZoneType> FurnitureZoneChoices()
    {
        var zones = new List<ZoneType>();
        foreach (ZoneType zone in style.ZoneTypes)
            if (zone != null && !zones.Contains(zone) && zones.Count < 31) zones.Add(zone);
        return zones;
    }

    private Slot ScatterSlot(OpenSpaceSet set, OpenSpaceStyle openStyle, OpenSpaceScatter scatter, string section)
    {
        return new Slot
        {
            category = Category.Parks,
            section = section,
            title = scatter.name,
            key = scatter,
            owner = set,
            enabled = scatter.enabled && openStyle.enabled,
            get = () => Objects(scatter.prefabs),
            set = prefabs => scatter.prefabs = GameObjects(prefabs),
            drawSettings = () =>
            {
                EditorGUI.BeginChangeCheck();
                bool enabled = EditorGUILayout.Toggle("Attivo", scatter.enabled);
                string name = EditorGUILayout.DelayedTextField("Nome", scatter.name);
                int placement = EditorGUILayout.Popup("Dove", (int)scatter.placement, new[] { "Sparsi nell'area", "Lungo i vialetti" });
                PrefabForward forward = ForwardPopup("Il davanti è verso", scatter.forward);
                float density = scatter.density, spacing = scatter.spacing;
                if (placement == (int)OpenSpaceScatterPlacement.Area)
                    density = EditorGUILayout.Slider(new GUIContent("Quanti (ogni 1000 m²)"), scatter.density, 0f, 40f);
                else
                    spacing = EditorGUILayout.Slider(new GUIContent("Ogni (m)", "Distanza lungo il vialetto"), scatter.spacing, 1f, 60f);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(set, "Parchi");
                    scatter.enabled = enabled;
                    scatter.name = name;
                    scatter.placement = (OpenSpaceScatterPlacement)placement;
                    scatter.forward = forward;
                    scatter.density = density;
                    scatter.spacing = spacing;
                    EditorUtility.SetDirty(set);
                }
                MoreSettings(set, "Distanze da bordi e vialetti, scala, rotazione, suolo…");
            },
            remove = () =>
            {
                Undo.RecordObject(set, "Togli oggetti");
                openStyle.scatter.Remove(scatter);
                EditorUtility.SetDirty(set);
            },
            removeLabel = "Toglie il gruppo di oggetti dal parco"
        };
    }

    private Slot ListSlot(OpenSpaceSet set, List<GameObject> list, string title, string hint, string section, bool enabled)
    {
        return new Slot
        {
            category = Category.Parks,
            section = section,
            title = title,
            key = list,
            owner = set,
            enabled = enabled,
            get = () => Objects(list),
            set = prefabs => { list.Clear(); list.AddRange(GameObjects(prefabs)); },
            drawSettings = () =>
            {
                EditorGUILayout.LabelField(hint, EditorStyles.wordWrappedMiniLabel);
                MoreSettings(set, "Dimensione della piazza, passo del bordo, vialetti…");
            }
        };
    }

    private Slot TrafficSlot(TrafficSet set, TrafficRule rule)
    {
        return new Slot
        {
            category = Category.Traffic,
            title = rule.name,
            key = rule,
            owner = set,
            enabled = rule.enabled,
            get = () => Objects(rule.prefabs),
            set = prefabs => rule.prefabs = GameObjects(prefabs),
            drawSettings = () =>
            {
                EditorGUI.BeginChangeCheck();
                bool enabled = EditorGUILayout.Toggle("Attivo", rule.enabled);
                string name = EditorGUILayout.DelayedTextField("Nome", rule.name);
                int placement = EditorGUILayout.Popup("Dove", (int)rule.placement, new[] { "In marcia (e in coda agli incroci)", "In sosta" });
                PrefabForward forward = ForwardPopup("Il muso è verso", rule.forward);
                float density = rule.density, occupancy = rule.occupancy;
                if (placement == (int)TrafficPlacement.DrivingLanes)
                    density = EditorGUILayout.Slider(new GUIContent("Quanti (ogni 100 m di corsia)"), rule.density, 0f, 10f);
                else
                    occupancy = EditorGUILayout.Slider(new GUIContent("Posti occupati"), rule.occupancy, 0f, 1f);
                EditorGUILayout.BeginHorizontal();
                float length = EditorGUILayout.FloatField(new GUIContent("Lunghezza (m)", "Lunghezza del veicolo, per spaziarli"), rule.vehicleLength);
                bool measure = GUILayout.Button(new GUIContent("Misura", "Usa la lunghezza mediana dei veicoli del gruppo"), EditorStyles.miniButton, GUILayout.Width(56));
                EditorGUILayout.EndHorizontal();
                if (measure)
                {
                    float median = CityStylePrefabUtility.MedianLength(rule.prefabs);
                    if (median > 1f) { length = Mathf.Round(median * 10f) / 10f; GUI.changed = true; }
                }
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(set, "Traffico");
                    rule.enabled = enabled;
                    rule.name = name;
                    rule.placement = (TrafficPlacement)placement;
                    rule.forward = forward;
                    rule.density = density;
                    rule.occupancy = occupancy;
                    rule.vehicleLength = Mathf.Max(1f, length);
                    EditorUtility.SetDirty(set);
                }
                MoreSettings(set, "Strade su cui vale, code agli incroci, distanze…");
            },
            remove = () =>
            {
                Undo.RecordObject(set, "Togli traffico");
                set.rules.Remove(rule);
                EditorUtility.SetDirty(set);
            },
            removeLabel = "Toglie la regola dal traffico"
        };
    }

    /// <summary>Asse del prefab che fa da "davanti": gli oggetti dei pacchetti non sempre seguono la convenzione +Z.</summary>
    private static PrefabForward ForwardPopup(string label, PrefabForward current)
    {
        return (PrefabForward)EditorGUILayout.Popup(new GUIContent(label,
                "Asse del prefab che fa da davanti (muso, seduta...). Il City Builder usa +Z: con un altro asse il prefab " +
                "viene ruotato al piazzamento. Se gli oggetti escono girati, cambia qui e ricostruisci."),
            (int)current, PrefabForwardUtility.Labels);
    }

    private static void MoreSettings(Object set, string what)
    {
        EditorGUILayout.BeginHorizontal();
        GUILayout.Space(EditorGUI.indentLevel * 15f);
        if (GUILayout.Button(new GUIContent("Altre impostazioni…", what + " (apre il set nell'Inspector)"), EditorStyles.miniButton, GUILayout.Width(130)))
        {
            Selection.activeObject = set;
            EditorGUIUtility.PingObject(set);
        }
        EditorGUILayout.EndHorizontal();
    }

    private static int Count(Slot slot)
    {
        int count = 0;
        foreach (Object item in slot.get()) if (item != null) count++;
        return count;
    }

    private static List<Object> Objects(List<GameObject> prefabs)
    {
        var items = new List<Object>();
        if (prefabs != null) foreach (GameObject prefab in prefabs) items.Add(prefab);
        return items;
    }

    private static List<GameObject> GameObjects(List<Object> items)
    {
        var prefabs = new List<GameObject>();
        foreach (Object item in items) if (item is GameObject prefab) prefabs.Add(prefab);
        return prefabs;
    }

    // ── Modifiche ────────────────────────────────────────────────────────────

    private void AddTo(Slot slot, List<Object> prefabs)
    {
        TileDrag drag = DragAndDrop.GetGenericData(DragKey) as TileDrag;
        if (drag != null && prefabs.Count == 1 && prefabs[0] == drag.prefab)
        {
            if (Equals(drag.slotKey, slot.key)) return;
            Slot from = slots.Find(s => Equals(s.key, drag.slotKey));
            if (from != null && from.category == slot.category)
            {
                Move(from, slot, drag.prefab);
                return;
            }
        }

        prefabs = prefabs.FindAll(item => item != null && slot.accepts(item));
        if (prefabs.Count == 0) return;
        List<Object> current = new List<Object>(slot.get());
        List<Object> added = Prepare(slot, prefabs);
        int before = current.Count;
        foreach (Object prefab in added)
            if (prefab != null && !current.Contains(prefab)) current.Add(prefab);
        if (current.Count == before) return;
        Apply(slot, current, "Aggiungi prefab");
        AfterAdd(slot, before);
        NotifyIssues(slot, added);
    }

    private void RemoveFrom(Slot slot, Object prefab)
    {
        List<Object> current = new List<Object>(slot.get());
        if (!current.Remove(prefab)) return;
        Apply(slot, current, "Togli prefab");
        if (selectedPrefab == prefab) selectedPrefab = null;
    }

    private void Move(Slot from, Slot to, Object prefab)
    {
        List<Object> target = new List<Object>(to.get());
        int before = target.Count;
        Object prepared = Prepare(to, new List<Object> { prefab })[0];
        if (prepared == null) return;
        if (!target.Contains(prepared)) target.Add(prepared);
        Apply(to, target, "Sposta prefab");
        RemoveFrom(from, prefab);
        AfterAdd(to, before);
    }

    private static List<Object> Prepare(Slot slot, List<Object> prefabs)
    {
        if (slot.prepare == null) return prefabs;
        var result = new List<Object>();
        try
        {
            for (int i = 0; i < prefabs.Count; i++)
            {
                if (prefabs.Count > 3)
                    EditorUtility.DisplayProgressBar("Tavolozza", "Preparo " + prefabs[i].name, i / (float)prefabs.Count);
                result.Add(slot.prepare(prefabs[i]));
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        return result;
    }

    private static void Apply(Slot slot, List<Object> prefabs, string action)
    {
        Undo.RecordObject(slot.owner, action);
        slot.set(prefabs);
        EditorUtility.SetDirty(slot.owner);
        AssetDatabase.SaveAssetIfDirty(slot.owner);
    }

    /// <summary>Misure automatiche quando un gruppo vuoto riceve i primi prefab: altezza della zona, lunghezza dei veicoli.</summary>
    private static void AfterAdd(Slot slot, int countBefore)
    {
        if (countBefore > 0) return;
        if (slot.key is ZoneType zone)
        {
            float height = CityStylePrefabUtility.MedianHeight(Prefabs(zone));
            if (height > 0.5f)
            {
                zone.buildingHeight = Mathf.Round(height);
                EditorUtility.SetDirty(zone);
            }
        }
        if (slot.key is TrafficRule rule)
        {
            float length = CityStylePrefabUtility.MedianLength(rule.prefabs);
            if (length > 1f) rule.vehicleLength = Mathf.Round(length * 10f) / 10f;
            EditorUtility.SetDirty(slot.owner);
        }
    }

    /// <summary>Prefab trascinati su una categoria: ognuno va nel gruppo che ha il suo tipo nel nome.</summary>
    private void SortIntoCategory(Category target, List<Object> prefabs)
    {
        category = target;
        selectedKey = null;
        if (target == Category.Roads || target == Category.Zoning || target == Category.Engine || target == Category.Sections) return; // ricevono materiali o regole, non prefab
        if (target == Category.Buildings)
        {
            NewGroup(target, prefabs, DroppedFolderName());
            return;
        }

        prefabs = prefabs.FindAll(item => item is GameObject);
        List<Slot> catSlots = slots.FindAll(s => s.category == target);
        var unsorted = new Dictionary<string, List<Object>>();
        foreach (Object prefab in prefabs)
        {
            string kind = CityStylePrefabUtility.Canonical(prefab.name);
            var destinations = new List<Slot>();
            if (kind != null)
            {
                foreach (Slot slot in catSlots)
                {
                    if (!CityStylePrefabUtility.SameKind(slot.title, kind)) continue;
                    destinations.Add(slot);
                    if (target != Category.Traffic) break; // le auto vanno sia in marcia sia in sosta
                }
                if (target == Category.Traffic && kind == "Auto")
                    foreach (Slot slot in catSlots)
                        if (slot.key is TrafficRule rule && rule.placement == TrafficPlacement.ParkingLanes && !destinations.Contains(slot))
                            destinations.Add(slot);
            }
            if (destinations.Count == 0 && target == Category.Traffic)
            {
                Slot moving = catSlots.Find(s => s.key is TrafficRule r && r.placement == TrafficPlacement.DrivingLanes &&
                                                 CityStylePrefabUtility.Canonical(r.name) != "Autobus");
                if (moving != null) destinations.Add(moving);
            }
            if (destinations.Count == 0)
            {
                string name = kind ?? "Altro";
                if (!unsorted.TryGetValue(name, out List<Object> group)) unsorted[name] = group = new List<Object>();
                group.Add(prefab);
                continue;
            }
            foreach (Slot slot in destinations) AddTo(slot, new List<Object> { prefab });
        }
        foreach (var pair in unsorted) NewGroup(target, pair.Value, pair.Key);
    }

    private void NewGroup(Category target, List<Object> prefabs, string name)
    {
        Slot created = null;
        switch (target)
        {
            case Category.Buildings:
            {
                var zone = ScriptableObject.CreateInstance<ZoneType>();
                zone.displayName = string.IsNullOrEmpty(name) ? "Nuova zona" : name;
                zone.zoneColor = Color.HSVToRGB(UnityEngine.Random.value, 0.55f, 0.9f);
                zone.buildingHeight = 10f;
                AssetDatabase.CreateAsset(zone, CityStyleUtility.NewAssetPath(style, typeof(ZoneType), zone.displayName));
                Undo.RecordObject(style, "Nuova zona");
                style.AddZoneType(zone);
                EditorUtility.SetDirty(style);
                created = ZoneSlot(zone);
                break;
            }
            case Category.Furniture:
            {
                StreetFurnitureSet set = style.streetFurniture;
                if (set == null) return;
                Undo.RecordObject(set, "Nuovo arredo");
                var rule = new StreetFurnitureRule
                {
                    name = string.IsNullOrEmpty(name) ? "Nuovo arredo" : name, placement = StreetFurniturePlacement.AlongSidewalk,
                    spacing = 30f, probability = 0.6f, lateral = StreetFurnitureLateral.FromCurb, lateralOffset = 0.8f
                };
                set.rules.Add(rule);
                EditorUtility.SetDirty(set);
                created = FurnitureSlot(set, rule);
                break;
            }
            case Category.Parks:
            {
                OpenSpaceSet set = style.openSpace;
                if (set == null) return;
                OpenSpaceStyle park = set.styles.Find(s => s != null && s.Matches("park")) ?? set.styles.Find(s => s != null);
                if (park == null) return;
                Undo.RecordObject(set, "Nuovi oggetti");
                var scatter = new OpenSpaceScatter { name = string.IsNullOrEmpty(name) ? "Nuovi oggetti" : name, density = 2f, minSpacing = 4f };
                park.scatter.Add(scatter);
                EditorUtility.SetDirty(set);
                created = ScatterSlot(set, park, scatter, null);
                break;
            }
            default:
            {
                TrafficSet set = style.traffic;
                if (set == null) return;
                Undo.RecordObject(set, "Nuovi veicoli");
                var rule = new TrafficRule { name = string.IsNullOrEmpty(name) ? "Nuovi veicoli" : name, density = 0.5f };
                set.rules.Add(rule);
                EditorUtility.SetDirty(set);
                created = TrafficSlot(set, rule);
                break;
            }
        }
        if (prefabs.Count > 0) AddTo(created, prefabs);
        AssetDatabase.SaveAssets();
        settingsOpen.Add(created.key);
        selectedKey = created.key;
        Repaint();
    }

    private void HandleKeys()
    {
        Event current = Event.current;
        if (current.type != EventType.KeyDown || selectedPrefab == null || EditorGUIUtility.editingTextField) return;
        if (current.keyCode != KeyCode.Delete && current.keyCode != KeyCode.Backspace) return;
        Slot slot = slots.Find(s => Equals(s.key, selectedPrefabSlot));
        if (slot == null) return;
        RemoveFrom(slot, selectedPrefab);
        current.Use();
    }

    // ── Trascinamento ────────────────────────────────────────────────────────

    /// <summary>Rende <paramref name="rect"/> un punto di rilascio per prefab e cartelle.</summary>
    private void DropTarget(Rect rect, Action<List<Object>> onDrop)
    {
        Event current = Event.current;
        if ((current.type != EventType.DragUpdated && current.type != EventType.DragPerform) || !rect.Contains(current.mousePosition)) return;
        List<Object> prefabs = DraggedPrefabs();
        if (prefabs.Count == 0) return;
        bool move = DragAndDrop.GetGenericData(DragKey) is TileDrag;
        DragAndDrop.visualMode = move ? DragAndDropVisualMode.Move : DragAndDropVisualMode.Copy;
        if (current.type == EventType.DragPerform)
        {
            DragAndDrop.AcceptDrag();
            onDrop(prefabs);
            GUI.changed = true;
            Repaint();
        }
        current.Use();
    }

    private static List<Object> DraggedPrefabs()
    {
        var result = new List<Object>();
        foreach (Object dragged in DragAndDrop.objectReferences)
        {
            if (dragged is GameObject go)
            {
                Object prefab = EditorUtility.IsPersistent(go) ? go.transform.root.gameObject : PrefabUtility.GetCorrespondingObjectFromSource(go);
                if (prefab != null && EditorUtility.IsPersistent(prefab) && !result.Contains(prefab)) result.Add(prefab);
                continue;
            }
            if (dragged is ModularBuildingKit kit)
            {
                if (!result.Contains(kit)) result.Add(kit);
                continue;
            }
            string path = AssetDatabase.GetAssetPath(dragged);
            if (string.IsNullOrEmpty(path) || !AssetDatabase.IsValidFolder(path)) continue;
            foreach (Object prefab in CityStylePrefabUtility.PrefabsInFolder(path))
                if (!result.Contains(prefab)) result.Add(prefab);
            foreach (string guid in AssetDatabase.FindAssets("t:ModularBuildingKit", new[] { path }))
            {
                var folderKit = AssetDatabase.LoadAssetAtPath<ModularBuildingKit>(AssetDatabase.GUIDToAssetPath(guid));
                if (folderKit != null && !result.Contains(folderKit)) result.Add(folderKit);
            }
        }
        return result;
    }

    /// <summary>Nome della cartella trascinata (per dare il nome a un nuovo gruppo), null se non è una cartella.</summary>
    private static string DroppedFolderName()
    {
        foreach (Object dragged in DragAndDrop.objectReferences)
        {
            string path = AssetDatabase.GetAssetPath(dragged);
            if (!string.IsNullOrEmpty(path) && AssetDatabase.IsValidFolder(path)) return System.IO.Path.GetFileName(path);
        }
        return null;
    }

    // ── Stili grafici ────────────────────────────────────────────────────────

    private static readonly Color Highlight = new Color(0.24f, 0.49f, 0.9f, 0.35f);

    private static void DrawDashed(Rect rect, bool active)
    {
        EditorGUI.DrawRect(rect, active ? Highlight : new Color(0.5f, 0.5f, 0.5f, 0.08f));
        var border = new Color(0.5f, 0.5f, 0.5f, active ? 0.9f : 0.45f);
        const float dash = 6f, gap = 4f;
        for (float x = rect.x; x < rect.xMax; x += dash + gap)
        {
            float w = Mathf.Min(dash, rect.xMax - x);
            EditorGUI.DrawRect(new Rect(x, rect.y, w, 1f), border);
            EditorGUI.DrawRect(new Rect(x, rect.yMax - 1f, w, 1f), border);
        }
        for (float y = rect.y; y < rect.yMax; y += dash + gap)
        {
            float h = Mathf.Min(dash, rect.yMax - y);
            EditorGUI.DrawRect(new Rect(rect.x, y, 1f, h), border);
            EditorGUI.DrawRect(new Rect(rect.xMax - 1f, y, 1f, h), border);
        }
    }

    private static GUIStyle titleStyle, tileLabel, addLabel, closeButton, rightMini, disabledLabel, disabledBold, ribbonLabel;
    private static GUIStyle tileWeight, tileWeightStrong;
    private static GUIStyle TileWeight => tileWeight ??= new GUIStyle(EditorStyles.centeredGreyMiniLabel) { clipping = TextClipping.Clip };
    private static GUIStyle TileWeightStrong => tileWeightStrong ??= new GUIStyle(EditorStyles.miniBoldLabel)
        { alignment = TextAnchor.UpperCenter, clipping = TextClipping.Clip };
    private static GUIStyle RibbonLabel => ribbonLabel ??= new GUIStyle(EditorStyles.miniBoldLabel)
        { alignment = TextAnchor.MiddleCenter, fontSize = 9, normal = { textColor = Color.white } };
    private static GUIStyle TitleStyle => titleStyle ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 15, fixedHeight = 24f };
    private static GUIStyle TileLabel => tileLabel ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.UpperCenter, clipping = TextClipping.Clip };
    private static GUIStyle AddLabel => addLabel ??= new GUIStyle(EditorStyles.centeredGreyMiniLabel) { wordWrap = true, alignment = TextAnchor.MiddleCenter };
    private static GUIStyle CloseButton => closeButton ??= new GUIStyle(EditorStyles.miniButton)
        { padding = new RectOffset(0, 0, 0, 1), fontSize = 12, alignment = TextAnchor.MiddleCenter, fixedHeight = 16f };
    private static GUIStyle RightMini => rightMini ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight };
    private static GUIStyle DisabledLabel => disabledLabel ??= new GUIStyle(EditorStyles.label) { normal = { textColor = new Color(0.5f, 0.5f, 0.5f) } };
    private static GUIStyle DisabledBold => disabledBold ??= new GUIStyle(EditorStyles.boldLabel) { normal = { textColor = new Color(0.5f, 0.5f, 0.5f) } };
}
}
