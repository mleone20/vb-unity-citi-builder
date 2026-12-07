using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Components;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Plugins;
using BSCCityBuilder.Editor.Tools;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Importazione in blocco degli edifici con <see cref="CityBuilderPrefab"/> nella tavolozza dello stile.
/// Cerca i prefab nel progetto (o in una cartella), propone la zona di ognuno dai tag di zona
/// (o dall'altezza, se non ha tag), mostra l'anteprima per zona e importa solo ciò che resta selezionato.
/// </summary>
public sealed class CityStyleBulkImportWindow : EditorWindow
{
    private sealed class Item
    {
        public GameObject prefab;
        public CityBuilderPrefab metadata;
        public float height;
        public string folder;
    }

    private sealed class Entry
    {
        public Item item;
        public bool on;
        public bool already;
    }

    /// <summary>Una zona proposta, con gli edifici che ci andrebbero.</summary>
    private sealed class Section
    {
        public string key;
        public string reason;
        /// <summary>Zona esistente di destinazione; null = nuova zona <see cref="newName"/>.</summary>
        public ZoneType target;
        public string newName;
        public bool skip;
        public bool fold = true;
        public readonly List<Entry> entries = new List<Entry>();
        public Color color;
    }

    private static readonly string[][] Aliases =
    {
        new[] { "center", "centre", "centro", "downtown", "cbd", "citycore" },
        new[] { "commercial", "commerciale", "commercio", "business", "shop", "negozi" },
        new[] { "residential", "residenziale", "residenze", "abitazioni", "apartment" },
        new[] { "suburban", "suburbano", "periferia", "suburb" },
        new[] { "rural", "rurale", "campagna", "countryside", "country" },
        new[] { "industrial", "industriale", "industria", "factory" },
    };

    private static readonly Color[] NewZoneColors =
    {
        new Color(1f, 0.42f, 0.21f), new Color(0.29f, 0.56f, 0.85f), new Color(0.3f, 0.68f, 0.31f),
        new Color(0.55f, 0.76f, 0.29f), new Color(0.8f, 0.73f, 0.56f), new Color(0.7f, 0.45f, 0.8f),
        new Color(0.9f, 0.8f, 0.3f), new Color(0.45f, 0.8f, 0.8f)
    };

    private CityStyle style;
    private DefaultAsset scope;
    private bool excludeExamples = true;
    private bool hideAlready = true;
    private bool addBands = true;
    private string search = string.Empty;
    private float tileSize = 84f;
    private Vector2 scroll;
    private readonly List<Item> items = new List<Item>();
    private readonly List<Section> sections = new List<Section>();
    private bool scanned;
    private bool cancelled;

    public static void Open(CityStyle style)
    {
        if (style == null) return;
        var window = CreateInstance<CityStyleBulkImportWindow>();
        window.style = style;
        window.titleContent = new GUIContent("Importa edifici");
        window.minSize = new Vector2(620f, 460f);
        window.position = new Rect(120f, 120f, 900f, 640f);
        window.ShowUtility();
        EditorApplication.delayCall += window.Scan;
    }

    private void OnEnable() => AssetPreview.SetPreviewTextureCacheSize(1024);

    // ── Ricerca ──────────────────────────────────────────────────────────────

    private void Scan()
    {
        if (this == null || style == null) return;
        items.Clear();
        cancelled = false;
        string root = scope != null ? AssetDatabase.GetAssetPath(scope) : "Assets";
        if (!AssetDatabase.IsValidFolder(root)) root = "Assets";
        string examples = CityBuilderAssetPaths.DataFolder + "/";
        string styles = CityStyleUtility.StylesRoot + "/";
        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { root });
        try
        {
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (i % 40 == 0 && EditorUtility.DisplayCancelableProgressBar("Cerco gli edifici",
                        $"{i}/{guids.Length}  {Path.GetFileName(path)}", i / (float)guids.Length))
                {
                    cancelled = true;
                    break;
                }
                if (excludeExamples && path.StartsWith(examples, StringComparison.Ordinal)) continue;
                // Le varianti create dagli stili per altri stili non sono "nuovi" edifici del progetto.
                if (path.StartsWith(styles, StringComparison.Ordinal) && !path.StartsWith(CityStyleUtility.FolderOf(style) + "/", StringComparison.Ordinal))
                    continue;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;
                var metadata = prefab.GetComponent<CityBuilderPrefab>();
                if (metadata == null) continue;
                items.Add(new Item
                {
                    prefab = prefab, metadata = metadata, height = metadata.GetBuildingHeight(),
                    folder = Path.GetFileName(Path.GetDirectoryName(path))
                });
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        items.Sort((a, b) => string.Compare(a.prefab.name, b.prefab.name, StringComparison.OrdinalIgnoreCase));
        scanned = true;
        Propose();
        Repaint();
    }

    /// <summary>Raggruppa gli edifici per zona proposta: dai tag di zona, altrimenti dall'altezza.</summary>
    private void Propose()
    {
        sections.Clear();
        var zones = new List<ZoneType>();
        foreach (ZoneType zone in style.ZoneTypes)
            if (zone != null && !zone.IsOpenSpace) zones.Add(zone);

        foreach (Item item in items)
        {
            var tags = new List<string>();
            if (item.metadata.zoneTypeTags != null)
                foreach (string tag in item.metadata.zoneTypeTags)
                    if (!string.IsNullOrWhiteSpace(tag)) tags.Add(tag.Trim());

            if (tags.Count > 0)
            {
                foreach (string tag in tags)
                {
                    ZoneType match = zones.Find(z => SameZone(z.GetDisplayName(), tag) || SameZone(z.name, tag));
                    Section section = match != null
                        ? SectionFor("zone:" + ZoneKey(match), match, null, "dai tag di zona")
                        : SectionFor("tag:" + (AliasOf(Normalize(tag)) ?? Normalize(tag)), null, tag, "dai tag di zona (zona nuova)");
                    Add(section, item);
                }
            }
            else if (zones.Count > 0)
            {
                ZoneType nearest = zones[0];
                foreach (ZoneType zone in zones)
                    if (Mathf.Abs(zone.buildingHeight - item.height) < Mathf.Abs(nearest.buildingHeight - item.height)) nearest = zone;
                Add(SectionFor("height:" + ZoneKey(nearest), nearest, null, "senza tag: zona con l'altezza più vicina"), item);
            }
            else
            {
                Add(SectionFor("folder:" + item.folder, null, item.folder, "senza tag: dalla cartella"), item);
            }
        }

        // Prima le zone esistenti nell'ordine dello stile, poi le nuove dalla più alta.
        sections.Sort((a, b) =>
        {
            if ((a.target != null) != (b.target != null)) return a.target != null ? -1 : 1;
            if (a.target != null) return IndexOfZone(a.target).CompareTo(IndexOfZone(b.target));
            return MedianHeight(b).CompareTo(MedianHeight(a));
        });
        int colorIndex = 0;
        foreach (Section section in sections)
            section.color = section.target != null ? section.target.zoneColor : NewZoneColors[colorIndex++ % NewZoneColors.Length];
    }

    private Section SectionFor(string key, ZoneType target, string newName, string reason)
    {
        Section section = sections.Find(s => s.key == key);
        if (section != null) return section;
        section = new Section { key = key, target = target, newName = newName ?? "Nuova zona", reason = reason };
        sections.Add(section);
        return section;
    }

    private static void Add(Section section, Item item)
    {
        if (section.entries.Exists(e => e.item == item)) return;
        bool already = section.target != null && section.target.ContainsPrefab(item.prefab);
        section.entries.Add(new Entry { item = item, on = !already, already = already });
    }

    private int IndexOfZone(ZoneType zone)
    {
        for (int i = 0; i < style.ZoneTypes.Count; i++) if (style.ZoneTypes[i] == zone) return i;
        return int.MaxValue;
    }

    private static float MedianHeight(Section section)
    {
        var heights = new List<float>();
        foreach (Entry entry in section.entries) if (entry.item.height > 0f) heights.Add(entry.item.height);
        if (heights.Count == 0) return 0f;
        heights.Sort();
        return heights[heights.Count / 2];
    }

    private static string Normalize(string text) => Regex.Replace((text ?? string.Empty).ToLowerInvariant(), "[^a-z]", string.Empty);

    private static string AliasOf(string normalized)
    {
        if (string.IsNullOrEmpty(normalized)) return null;
        foreach (string[] group in Aliases)
            foreach (string word in group)
                if (normalized.Contains(word)) return group[0];
        return null;
    }

    private static bool SameZone(string a, string b)
    {
        string na = Normalize(a), nb = Normalize(b);
        if (na.Length == 0 || nb.Length == 0) return false;
        if (na == nb) return true;
        string aa = AliasOf(na);
        return aa != null && aa == AliasOf(nb);
    }

    // ── Pagina ───────────────────────────────────────────────────────────────

    private void OnGUI()
    {
        if (style == null)
        {
            EditorGUILayout.HelpBox("Lo stile non esiste più.", MessageType.Warning);
            if (GUILayout.Button("Chiudi")) Close();
            return;
        }

        DrawHeader();
        scroll = EditorGUILayout.BeginScrollView(scroll);
        if (!scanned) EditorGUILayout.LabelField("Ricerca in corso…", EditorStyles.centeredGreyMiniLabel);
        else if (items.Count == 0)
            EditorGUILayout.HelpBox("Nessun prefab con il componente CityBuilderPrefab " + (scope != null ? "in questa cartella." : "nel progetto.") +
                                    (cancelled ? " (ricerca interrotta)" : string.Empty), MessageType.Info);
        foreach (Section section in sections) DrawSection(section);
        GUILayout.Space(10);
        EditorGUILayout.EndScrollView();
        DrawFooter();
        if (AssetPreview.IsLoadingAssetPreviews()) Repaint();
    }

    private void DrawHeader()
    {
        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Importa gli edifici nello stile '" + style.name + "'", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Ogni edificio è proposto nelle zone dei suoi tag (anche più di una); senza tag, nella zona con l'altezza " +
                                   "più vicina. Togli la spunta a ciò che non vuoi, cambia la destinazione di una zona dal suo menu, " +
                                   "sposta un edificio con il clic destro. Niente cambia finché non premi Importa.", EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.Space(2);

        EditorGUILayout.BeginHorizontal();
        EditorGUI.BeginChangeCheck();
        scope = (DefaultAsset)EditorGUILayout.ObjectField(new GUIContent("Cerca in", "Vuoto = tutto il progetto. Trascina qui una cartella per limitare la ricerca."),
            scope, typeof(DefaultAsset), false);
        bool rescan = EditorGUI.EndChangeCheck();
        if (GUILayout.Button(new GUIContent("Cerca di nuovo", "Rifà la ricerca (le scelte fatte vanno perse)"), GUILayout.Width(100))) rescan = true;
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.BeginHorizontal();
        EditorGUI.BeginChangeCheck();
        excludeExamples = EditorGUILayout.ToggleLeft(new GUIContent("Escludi i segnaposto di esempio", "Ignora i prefab di esempio del City Builder"),
            excludeExamples, GUILayout.Width(210));
        if (EditorGUI.EndChangeCheck()) rescan = true;
        hideAlready = EditorGUILayout.ToggleLeft(new GUIContent("Nascondi quelli già nello stile"), hideAlready, GUILayout.Width(200));
        GUILayout.FlexibleSpace();
        search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField, GUILayout.Width(160));
        tileSize = GUILayout.HorizontalSlider(tileSize, 56f, 160f, GUILayout.Width(80));
        EditorGUILayout.EndHorizontal();

        if (rescan && (scope == null || AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(scope))))
        {
            EditorApplication.delayCall += Scan;
            scanned = false;
        }
        EditorGUILayout.Space(2);
    }

    private void DrawSection(Section section)
    {
        EditorGUILayout.Space(4);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.BeginHorizontal();
        Rect swatch = GUILayoutUtility.GetRect(14f, 18f, GUILayout.Width(14f));
        EditorGUI.DrawRect(new Rect(swatch.x, swatch.y + 3f, 12f, 12f), section.skip ? Color.gray : section.color);
        section.fold = GUILayout.Toggle(section.fold, section.fold ? "▾" : "▸", EditorStyles.label, GUILayout.Width(14));

        // Destinazione: nuova zona (con nome), una zona esistente, oppure niente.
        var zones = new List<ZoneType>();
        foreach (ZoneType zone in style.ZoneTypes) if (zone != null && !zone.IsOpenSpace) zones.Add(zone);
        var options = new List<string> { "Nuova zona" };
        foreach (ZoneType zone in zones) options.Add("Zona " + zone.GetDisplayName());
        options.Add("Non importare");
        int current = section.skip ? options.Count - 1 : section.target != null ? zones.IndexOf(section.target) + 1 : 0;
        int picked = EditorGUILayout.Popup(current, options.ToArray(), GUILayout.Width(190));
        if (picked != current)
        {
            section.skip = picked == options.Count - 1;
            section.target = picked > 0 && !section.skip ? zones[picked - 1] : null;
            foreach (Entry entry in section.entries)
            {
                entry.already = section.target != null && section.target.ContainsPrefab(entry.item.prefab);
                if (entry.already) entry.on = false;
            }
        }
        if (!section.skip && section.target == null)
            section.newName = EditorGUILayout.TextField(section.newName, GUILayout.Width(160));

        int on = section.entries.FindAll(e => e.on).Count;
        GUILayout.Label($"{on}/{section.entries.Count}  ·  ~{MedianHeight(section):0} m  ·  {section.reason}", EditorStyles.miniLabel);
        GUILayout.FlexibleSpace();
        using (new EditorGUI.DisabledScope(section.skip))
        {
            if (GUILayout.Button("Tutti", EditorStyles.miniButtonLeft, GUILayout.Width(40)))
                foreach (Entry entry in section.entries) entry.on = !entry.already;
            if (GUILayout.Button("Nessuno", EditorStyles.miniButtonRight, GUILayout.Width(54)))
                foreach (Entry entry in section.entries) entry.on = false;
        }
        EditorGUILayout.EndHorizontal();

        if (section.fold && !section.skip) DrawGrid(section);
        EditorGUILayout.EndVertical();
    }

    private void DrawGrid(Section section)
    {
        var shown = section.entries.FindAll(e =>
            (!hideAlready || !e.already) &&
            (string.IsNullOrEmpty(search) || e.item.prefab.name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0));
        int hidden = section.entries.Count - shown.Count;
        if (shown.Count == 0)
        {
            EditorGUILayout.LabelField(hidden > 0 ? $"{hidden} nascosti (già nello stile o filtrati)" : "Vuota", EditorStyles.centeredGreyMiniLabel);
            return;
        }
        float size = tileSize, tileHeight = size + 30f;
        float width = Mathf.Max(size + 8f, position.width - 40f);
        int columns = Mathf.Max(1, Mathf.FloorToInt((width + 6f) / (size + 6f)));
        int rows = Mathf.CeilToInt(shown.Count / (float)columns);
        Rect area = GUILayoutUtility.GetRect(width, rows * (tileHeight + 6f));
        for (int i = 0; i < shown.Count; i++)
        {
            var rect = new Rect(area.x + (i % columns) * (size + 6f), area.y + (i / columns) * (tileHeight + 6f), size, tileHeight);
            DrawTile(section, shown[i], rect);
        }
        if (hidden > 0) EditorGUILayout.LabelField($"+ {hidden} nascosti (già nello stile o filtrati)", EditorStyles.miniLabel);
    }

    private void DrawTile(Section section, Entry entry, Rect rect)
    {
        Event current = Event.current;
        var image = new Rect(rect.x, rect.y, rect.width, rect.width);
        EditorGUI.DrawRect(image, entry.on ? new Color(0.24f, 0.49f, 0.9f, 0.3f) : new Color(0f, 0f, 0f, 0.18f));
        Texture preview = AssetPreview.GetAssetPreview(entry.item.prefab);
        if (preview == null) preview = AssetPreview.GetMiniThumbnail(entry.item.prefab);
        Color previous = GUI.color;
        if (!entry.on) GUI.color = new Color(1f, 1f, 1f, 0.45f);
        if (preview != null) GUI.DrawTexture(new RectOffset(3, 3, 3, 3).Remove(image), preview, ScaleMode.ScaleToFit);
        GUI.color = previous;

        string tooltip = AssetDatabase.GetAssetPath(entry.item.prefab);
        if (entry.item.metadata.zoneTypeTags != null && entry.item.metadata.zoneTypeTags.Count > 0)
            tooltip += "\nTag: " + string.Join(", ", entry.item.metadata.zoneTypeTags);
        GUI.Label(new Rect(rect.x, image.yMax + 1f, rect.width, 14f), new GUIContent(entry.item.prefab.name, tooltip), TileLabel);
        GUI.Label(new Rect(rect.x, image.yMax + 14f, rect.width, 14f),
            entry.already ? "già nella zona" : $"{entry.item.height:0} m · {entry.item.folder}", TileSub);

        using (new EditorGUI.DisabledScope(entry.already))
            entry.on = GUI.Toggle(new Rect(image.x + 3f, image.y + 3f, 16f, 16f), entry.on, GUIContent.none);

        if (current.type == EventType.MouseDown && image.Contains(current.mousePosition))
        {
            if (current.button == 0)
            {
                if (current.clickCount == 2) EditorGUIUtility.PingObject(entry.item.prefab);
                else if (!entry.already) entry.on = !entry.on;
                current.Use();
            }
            else if (current.button == 1)
            {
                var menu = new GenericMenu();
                foreach (Section other in sections)
                {
                    if (other == section || other.skip) continue;
                    Section target = other;
                    menu.AddItem(new GUIContent("Sposta in/" + Title(other)), false, () => MoveEntry(section, target, entry, false));
                    menu.AddItem(new GUIContent("Aggiungi anche a/" + Title(other)), false, () => MoveEntry(section, target, entry, true));
                }
                menu.AddSeparator(string.Empty);
                menu.AddItem(new GUIContent("Mostra nel Project"), false, () => EditorGUIUtility.PingObject(entry.item.prefab));
                menu.ShowAsContext();
                current.Use();
            }
        }
    }

    private static string ZoneKey(ZoneType zone) => AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(zone)) + zone.name;

    private static string Title(Section section) => section.target != null ? section.target.GetDisplayName() : section.newName + " (nuova)";

    private void MoveEntry(Section from, Section to, Entry entry, bool copy)
    {
        if (!to.entries.Exists(e => e.item == entry.item))
        {
            bool already = to.target != null && to.target.ContainsPrefab(entry.item.prefab);
            to.entries.Add(new Entry { item = entry.item, on = !already, already = already });
        }
        if (!copy) from.entries.Remove(entry);
        Repaint();
    }

    private void DrawFooter()
    {
        int count = 0;
        var zones = new HashSet<string>();
        int created = 0;
        foreach (Section section in sections)
        {
            if (section.skip) continue;
            int on = section.entries.FindAll(e => e.on).Count;
            if (on == 0) continue;
            count += on;
            string key = DestinationKey(section);
            if (zones.Add(key) && section.target == null) created++;
        }

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label(count == 0 ? "Nessun edificio selezionato."
            : $"Verranno aggiunti {count} edifici a {zones.Count} zone" + (created > 0 ? $" ({created} nuove)." : "."), EditorStyles.boldLabel);
        GUILayout.FlexibleSpace();
        using (new EditorGUI.DisabledScope(created == 0 || !style.zoning.enabled))
            addBands = EditorGUILayout.ToggleLeft(new GUIContent("Aggiungi le nuove zone alle fasce dal centro",
                "Le nuove zone diventano fasce esterne delle regole automatiche, dalla più alta alla più bassa"), addBands, GUILayout.Width(270));
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Annulla", GUILayout.Width(100), GUILayout.Height(26))) Close();
        using (new EditorGUI.DisabledScope(count == 0))
        {
            if (GUILayout.Button("Importa", GUILayout.Width(120), GUILayout.Height(26)))
            {
                Import();
                Close();
                GUIUtility.ExitGUI();
            }
        }
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.EndVertical();
    }

    private static string DestinationKey(Section section) =>
        section.target != null ? "zone:" + ZoneKey(section.target) : "new:" + section.newName.Trim().ToLowerInvariant();

    // ── Importazione ─────────────────────────────────────────────────────────

    private void Import()
    {
        // Edifici per destinazione: le sezioni con la stessa zona (o lo stesso nome di zona nuova) si uniscono.
        var order = new List<string>();
        var targets = new Dictionary<string, Section>();
        var prefabs = new Dictionary<string, List<GameObject>>();
        foreach (Section section in sections)
        {
            if (section.skip) continue;
            string key = DestinationKey(section);
            foreach (Entry entry in section.entries)
            {
                if (!entry.on) continue;
                if (!prefabs.TryGetValue(key, out List<GameObject> list))
                {
                    prefabs[key] = list = new List<GameObject>();
                    targets[key] = section;
                    order.Add(key);
                }
                if (!list.Contains(entry.item.prefab)) list.Add(entry.item.prefab);
            }
        }

        Undo.SetCurrentGroupName("Importa edifici");
        int undoGroup = Undo.GetCurrentGroup();
        var newZones = new List<ZoneType>();
        foreach (string key in order)
        {
            Section section = targets[key];
            ZoneType zone = section.target;
            if (zone == null)
            {
                string name = string.IsNullOrWhiteSpace(section.newName) ? "Nuova zona" : section.newName.Trim();
                zone = FindZone(name);
                if (zone == null)
                {
                    zone = CreateInstance<ZoneType>();
                    zone.displayName = name;
                    zone.zoneColor = section.color;
                    zone.buildingHeight = Mathf.Max(3f, Mathf.Round(MedianHeight(prefabs[key])));
                    AssetDatabase.CreateAsset(zone, CityStyleUtility.NewAssetPath(style, typeof(ZoneType), name));
                    Undo.RegisterCreatedObjectUndo(zone, "Nuova zona");
                    Undo.RecordObject(style, "Nuova zona");
                    style.AddZoneType(zone);
                    EditorUtility.SetDirty(style);
                    newZones.Add(zone);
                }
            }
            Undo.RecordObject(zone, "Importa edifici");
            foreach (GameObject prefab in prefabs[key]) zone.TryAddPrefab(prefab);
            EditorUtility.SetDirty(zone);
        }

        if (addBands && style.zoning.enabled && newZones.Count > 0)
        {
            newZones.Sort((a, b) => b.buildingHeight.CompareTo(a.buildingHeight));
            foreach (ZoneType zone in newZones) CityStyleUtility.AppendBand(style, zone);
        }
        Undo.CollapseUndoOperations(undoGroup);
        AssetDatabase.SaveAssets();

        foreach (CityStylePaletteWindow palette in Resources.FindObjectsOfTypeAll<CityStylePaletteWindow>()) palette.Repaint();
    }

    private ZoneType FindZone(string name)
    {
        foreach (ZoneType zone in style.ZoneTypes)
            if (zone != null && string.Equals(zone.GetDisplayName(), name, StringComparison.OrdinalIgnoreCase)) return zone;
        return null;
    }

    private static float MedianHeight(List<GameObject> prefabs)
    {
        var heights = new List<float>();
        foreach (GameObject prefab in prefabs)
        {
            var metadata = prefab.GetComponent<CityBuilderPrefab>();
            float h = metadata != null ? metadata.GetBuildingHeight() : 0f;
            if (h > 0f) heights.Add(h);
        }
        if (heights.Count == 0) return 10f;
        heights.Sort();
        return heights[heights.Count / 2];
    }

    private static GUIStyle tileLabel, tileSub;
    private static GUIStyle TileLabel => tileLabel ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.UpperCenter, clipping = TextClipping.Clip };
    private static GUIStyle TileSub => tileSub ??= new GUIStyle(EditorStyles.centeredGreyMiniLabel) { clipping = TextClipping.Clip };
}
}
